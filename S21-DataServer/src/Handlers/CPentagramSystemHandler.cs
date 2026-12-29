using System.Buffers.Binary;
using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using System.Globalization;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CPentagramSystem（0x23）—— 2026-10-24 按原版分发器拆 **四支精确键**（旧实现是 head 级通配：
/// 任何 sub 都执行 0x31 的 UPSERT，并回一帧 0x23/00 的"请求回显"）。
///
/// <para><b>一手依据</b>：分发器 <c>sub_1400296E0</c> case 0x23（<c>ds_decomp.json</c>，offset 87137）：
/// <code>
/// v164 = byte[6]; if (v164 != 0) {
///   v165 = v164 - 48;
///   if (v165 == 0)             → FUN_14005EE50   // 0x30
///   else if (v165 - 1 == 0)    → FUN_14005F200   // 0x31
///   else if (v165 - 1 == 1)    → inline DELETE   // 0x32
///   else                       → return 1        // 丢帧
/// } else                       → FUN_14005E4E0   // 0x00（读）
/// </code>
/// 0x00 读支还要注意：<b>没有行也回 48B 空帧</b>（<c>SQLFetch == 100</c> 时 <c>cVar20 = 0</c> 照建帧）；
/// SELECT 本身失败（<c>cVar8 == '\0'</c>）则直接跳到建帧标签 <c>LAB_14005eae2</c>，同样回空帧。</para>
///
/// <para><b>四条路的包偏移互不相同</b>（以伪码为准，勿把一支的偏移套到另一支）：</para>
/// <list type="bullet">
/// <item><b>0x00</b> <c>FUN_14005E4E0</c>（ds_all_functions.c:61612）：
/// SELECT * WHERE Account=<b>@12</b> AND Name=<b>@32</b> AND Type=mode；mode = <b>b[43]</b>（0 带 Name / 1 只按 Account）。</item>
/// <item><b>0x30</b> <c>FUN_14005EE50</c>（:62016）：行数 <b>b[34]</b>，行区 <b>@36</b>、<b>步长 18</b>；
/// 每行 = Type@0, Index@1, Attribute@2, ItemSection@3, ItemType(u16)@4, ItemLevel@6, 10 个 Option 字节@7..16, Mastery@17；
/// 键 = Account@12 + Name@<b>23</b> + 行内 Type/Index。</item>
/// <item><b>0x31</b> <c>FUN_14005F200</c>（:62105）：mode/Type = <b>b[34]</b>（只 0/1），Index = <b>b[35]</b>，
/// 15 个值 = <b>16 字节</b>布局 b[36],b[37],u16@38,b[40..51]（<see cref="BuildBindValues"/>）；
/// mode=0 走 Account+Name+Type=0+Index，mode=1 走 Account+Type=1+Index；mode≥2 ⇒ 原版 return（无 SQL）。</item>
/// <item><b>0x32</b> inline DELETE（分发器 case 内）：Type = <b>b[34]</b>，Index = <b>b[35]</b>；
/// Type=0 ⇒ Account+Name+Type+Index；Type=1 ⇒ Account+Type+Index；其它 ⇒ 日志
/// <c>[GDPentagramJewelDeleteSaveRecv] Error Jewel Type Unk [%d]</c> 且不执行 SQL。</item>
/// </list>
///
/// <para><b>回帧</b>：只有 0x00 回帧。原版 48B 头 + 每行 18B —— 头是请求 [10..42] 的逐字节带回
/// （[23] 是唯一空洞，原版未写，本实现定 0；[45..47] 原版为未初始化栈值，本实现定 0），
/// 再写 [44]=行数；<b>[43]=mode 是回显</b>。[6]=sub=0x00, [8]=head=0x23, [5]=0xF9, [0]=0x38,
/// [1..4]=总长（与原版 <c>*(u32*)(buf+6)=0x230000</c> 完全一致，故交给
/// <see cref="ServerConnection.SendFrameAsDevsAsync"/> 统一重写帧头）。
/// 写/删三支**无回帧**。</para>
/// </summary>
internal sealed class CPentagramSystemHandler : IDataHandler
{
    // ── 包偏移（逐项回伪码核过） ──────────────────────────────────────────────
    /// <summary>Account 串起点（四支共用）。</summary>
    internal const int AccountOffset = 12;
    /// <summary>Account 槽长（11B = 10 字符 + NUL）。</summary>
    internal const int AccountMax = 11;
    /// <summary>0x30/0x31/0x32 的 Name 串起点。</summary>
    internal const int NameOffset = 23;
    /// <summary>Name 槽长（23..33，避开 0x31 的 b[34] 计数位）。</summary>
    internal const int NameMax = 11;
    /// <summary>0x30 行数 / 0x31 mode / 0x32 Type。</summary>
    internal const int TypeOffset = 34;
    /// <summary>0x31 / 0x32 的 Index。</summary>
    internal const int IndexOffset = 35;
    /// <summary>0x30 行区起点 / 0x31 十六字节值的起点。</summary>
    internal const int ValueOffset = 36;
    /// <summary>0x30 每行的字节步长（= 回帧每行长度 0x12）。</summary>
    internal const int SaveRowStride = 18;
    /// <summary>0x00 的 mode 字节。</summary>
    internal const int ReadModeOffset = 43;
    /// <summary>0x00 的 Name 串起点（**与写支的 @23 不同**）。</summary>
    internal const int ReadNameOffset = 32;
    /// <summary>0x00 的 Name 槽长（32..42）。</summary>
    internal const int ReadNameMax = 11;
    /// <summary>0x00 读支最短请求长度（最高读 b[43]）。</summary>
    internal const int ReadMinLength = ReadModeOffset + 1;
    /// <summary>回帧头长（原版 iVar21 初值 0x30）。</summary>
    internal const int FrameHeaderSize = 0x30;
    /// <summary>回帧每行长度（原版 iVar21 += 0x12）。</summary>
    internal const int FrameRowSize = 0x12;
    /// <summary>原版读缓冲 <c>thunk_FUN_14007f5fc(0x200000)</c>。</summary>
    internal const int FrameBufferLimit = 0x200000;

    // ── SQL（与伪码逐字对齐，值全部走参数） ──────────────────────────────────
    internal const string DeleteByNameSql =
        "DELETE FROM PentagramJewel WHERE Account=? AND Name=? AND Type=0 AND [Index]=?";
    internal const string DeleteByAccountSql =
        "DELETE FROM PentagramJewel WHERE Account=? AND Type=1 AND [Index]=?";

    private const string InsertSql =
        "INSERT INTO PentagramJewel (Account,Name,Type,[Index],Attribute,ItemSection,ItemType,ItemLevel," +
        "OptionIndexRank1,OptionLevelRank1,OptionIndexRank2,OptionLevelRank2,OptionIndexRank3,OptionLevelRank3," +
        "OptionIndexRank4,OptionLevelRank4,OptionIndexRank5,OptionLevelRank5,MasteryOptionIndex) " +
        "VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)";

    private const string UpdateByNameSql =
        "UPDATE PentagramJewel SET Attribute=?,ItemSection=?,ItemType=?,ItemLevel=?," +
        "OptionIndexRank1=?,OptionLevelRank1=?,OptionIndexRank2=?,OptionLevelRank2=?,OptionIndexRank3=?,OptionLevelRank3=?," +
        "OptionIndexRank4=?,OptionLevelRank4=?,OptionIndexRank5=?,OptionLevelRank5=?,MasteryOptionIndex=? " +
        "WHERE Account=? AND Name=? AND Type=? AND [Index]=?";

    private const string UpdateByAccountSql =
        "UPDATE PentagramJewel SET Attribute=?,ItemSection=?,ItemType=?,ItemLevel=?," +
        "OptionIndexRank1=?,OptionLevelRank1=?,OptionIndexRank2=?,OptionLevelRank2=?,OptionIndexRank3=?,OptionLevelRank3=?," +
        "OptionIndexRank4=?,OptionLevelRank4=?,OptionIndexRank5=?,OptionLevelRank5=?,MasteryOptionIndex=? " +
        "WHERE Account=? AND Type=? AND [Index]=?";

    private const string SelectByNameSql =
        "SELECT Name FROM PentagramJewel WHERE Account=? AND Name=? AND Type=? AND [Index]=?";
    private const string SelectByAccountSql =
        "SELECT Name FROM PentagramJewel WHERE Account=? AND Type=? AND [Index]=?";

    private readonly byte _sub;
    public byte Head => 0x23;
    public byte? SubHead => _sub;
    public string Name => $"CPentagram(0x23/{_sub:X2})";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CPentagramSystemHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _sub = sub; _log = log; _db = db; _options = options;
    }

    public Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return Task.CompletedTask;

        byte[] b = packet.ToArray();
        return _sub switch
        {
            0x00 => ReadAsync(b, connection, cancellationToken),
            0x30 => SaveMultiAsync(b, cancellationToken),
            0x31 => SaveSingleAsync(b, cancellationToken),
            0x32 => DeleteAsync(b, cancellationToken),
            _ => DropAsync(),   // 分发器 default = return 1（丢帧）
        };
    }

    private Task DropAsync()
    {
        _log.Warn($"[{Name}] 未支持的 sub —— 原版 case 0x23 default = return 1（丢帧，无 SQL、无回帧）");
        return Task.CompletedTask;
    }

    // ══ 0x00 读支（FUN_14005E4E0） ═══════════════════════════════════════════

    private async Task ReadAsync(byte[] b, ServerConnection connection, CancellationToken cancellationToken)
    {
        if (b.Length < ReadMinLength)
        {
            _log.Warn($"[{Name}] 0x23/00 too short ({b.Length} < {ReadMinLength}) —— 原版要读 b[43]");
            return;
        }

        int mode = b[ReadModeOffset];
        if (mode != 0 && mode != 1)
        {
            // 原版：mode 既非 0 也非 1 时两条 SELECT 都不执行，随后对一个未执行过的语句 SQLFetch
            // （前一次操作残留的语句句柄）—— 未定义行为。这里不复制 UB，直接丢帧。
            _log.Warn($"[{Name}] 0x23/00 mode={mode} 非 0/1 —— 原版无有效 SELECT，丢帧");
            return;
        }

        string account = ReadCString(b, AccountOffset, AccountMax);
        string characterName = ReadCString(b, ReadNameOffset, ReadNameMax);
        var rows = new List<PentagramRow>();
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            // 原版两条语句：mode=0 带 Name 且 Type=0；mode=1 只有 Account 且 Type=1。
            cmd.CommandText = mode == 0
                ? "SELECT * FROM PentagramJewel WHERE Account=? AND Name=? AND Type=0"
                : "SELECT * FROM PentagramJewel WHERE Account=? AND Type=1";
            AddParam(cmd, account, OdbcType.VarChar);
            if (mode == 0) AddParam(cmd, characterName, OdbcType.VarChar);

            using DbDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rows.Add(PentagramRow.From(reader));
                if (rows.Count >= (FrameBufferLimit - FrameHeaderSize) / FrameRowSize) break;   // 原版 2MB 缓冲上限
            }
        }
        catch (Exception ex)
        {
            // 原版 SELECT 失败（cVar8 == '\0'）⇒ goto LAB_14005eae2，仍回 48B 空帧。
            _log.Warn($"[{Name}] 0x23/00 db error: {ex.Message} — 原版仍回空帧");
            rows.Clear();
        }

        byte[] frame = BuildReadFrame(b, rows);
        await connection.SendFrameAsDevsAsync(frame, 0x23, 0x00, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] 0x23/00 account={account} mode={mode} rows={rows.Count}");
    }

    /// <summary>
    /// 0x23/00 回帧（**纯函数**，台架逐字节钉住）：48B 头 + 18B×行。
    /// <para>头 = 请求 [10..42] 逐字节带回 + [43]（mode）回显；
    /// [23] 在原版是空洞（malloc 残留），[45..47] 是未初始化栈值 ⇒ 本实现一律 0；
    /// [44] = 行数（原版 <c>cVar20</c> 是 char，按字节截断）。</para>
    /// <para>行布局（按名称从结果集取列，缺列 = 0xFF、NULL = 0）：Type · Index · Attribute · ItemSection ·
    /// ItemType(u16 LE) · ItemLevel · OptIdxR1 · OptLvlR1 · OptIdxR2 · OptLvlR2 · OptIdxR3 · OptLvlR3 ·
    /// OptIdxR4 · OptLvlR4 · OptIdxR5 · OptLvlR5 · MasteryOptionIndex。</para>
    /// </summary>
    internal static byte[] BuildReadFrame(ReadOnlySpan<byte> request, IReadOnlyList<PentagramRow> rows)
    {
        int count = Math.Min(rows.Count, (FrameBufferLimit - FrameHeaderSize) / FrameRowSize);
        byte[] frame = new byte[FrameHeaderSize + FrameRowSize * count];

        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), frame.Length);
        frame[5] = 0xF9;
        frame[6] = 0x00;                                  // sub
        frame[7] = 0x00;
        frame[8] = 0x23;                                  // head
        frame[9] = 0x00;

        // 原版逐段拷贝：u16@10、8B@12（含 19..22 的 4B）、8B@24、7B@32、4B@39、byte@43。
        // 合并后就是 [10..42] + [43]，唯一例外是 [23] 从未被写。
        int echoEnd = Math.Min(request.Length, ReadModeOffset);   // 10..42
        for (int i = 10; i < echoEnd; i++) frame[i] = request[i];
        frame[23] = 0;                                    // 原版空洞（未写）
        if (request.Length > ReadModeOffset) frame[ReadModeOffset] = request[ReadModeOffset];
        frame[44] = unchecked((byte)count);
        frame[45] = 0; frame[46] = 0; frame[47] = 0;      // 原版未初始化栈值

        for (int i = 0; i < count; i++)
        {
            WriteRow(frame.AsSpan(FrameHeaderSize + FrameRowSize * i, FrameRowSize), rows[i]);
        }

        return frame;
    }

    private static void WriteRow(Span<byte> dst, in PentagramRow row)
    {
        dst[0] = row.Type;
        dst[1] = row.Index;
        dst[2] = row.Attribute;
        dst[3] = row.ItemSection;
        BinaryPrimitives.WriteUInt16LittleEndian(dst.Slice(4, 2), row.ItemType);
        dst[6] = row.ItemLevel;
        dst[7] = row.OptionIndexRank1;
        dst[8] = row.OptionLevelRank1;
        dst[9] = row.OptionIndexRank2;
        dst[10] = row.OptionLevelRank2;
        dst[11] = row.OptionIndexRank3;
        dst[12] = row.OptionLevelRank3;
        dst[13] = row.OptionIndexRank4;
        dst[14] = row.OptionLevelRank4;
        dst[15] = row.OptionIndexRank5;
        dst[16] = row.OptionLevelRank5;
        dst[17] = row.MasteryOptionIndex;
    }

    // ══ 0x30 多行 UPSERT（FUN_14005EE50）══════════════════════════════════════

    private async Task SaveMultiAsync(byte[] b, CancellationToken cancellationToken)
    {
        if (b.Length <= TypeOffset)
        {
            _log.Warn($"[{Name}] 0x23/30 too short ({b.Length}) —— 原版要读 b[34] 行数");
            return;
        }

        int count = b[TypeOffset];
        if (count == 0) return;                           // 原版 `if (a2[0x22] != 0)` 不成立 ⇒ 直接 return

        if (b.Length < ValueOffset + SaveRowStride * count)
        {
            _log.Warn($"[{Name}] 0x23/30 too short ({b.Length} < {ValueOffset + SaveRowStride * count})，" +
                      $"count={count} —— 原版会越界读，本实现拒绝");
            return;
        }

        PentagramRow[] rows = ParseMultiSaveRows(b);
        string account = ReadCString(b, AccountOffset, AccountMax);
        string characterName = ReadCString(b, NameOffset, NameMax);

        try
        {
            using var conn = _db.Create();
            foreach (PentagramRow row in rows)
            {
                bool exists = await ExistsAsync(conn, account, characterName, row.Type, row.Index, cancellationToken)
                    .ConfigureAwait(false);
                using var cmd = (OdbcCommand)conn.CreateCommand();
                if (exists)
                {
                    cmd.CommandText = UpdateByNameSql;
                    AddValues(cmd, row);
                    AddParam(cmd, account, OdbcType.VarChar);
                    AddParam(cmd, characterName, OdbcType.VarChar);
                    AddParam(cmd, row.Type, OdbcType.TinyInt);
                    AddParam(cmd, row.Index, OdbcType.TinyInt);
                }
                else
                {
                    cmd.CommandText = InsertSql;
                    AddParam(cmd, account, OdbcType.VarChar);
                    AddParam(cmd, characterName, OdbcType.VarChar);
                    AddParam(cmd, row.Type, OdbcType.TinyInt);
                    AddParam(cmd, row.Index, OdbcType.TinyInt);
                    AddValues(cmd, row);
                }

                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            // 原版 0x30 全程无回帧（每轮 SQL + CloseCursor/FreeStmt 后即返回）。
            _log.Info($"[{Name}] 0x23/30 account={account} name='{characterName}' rows={rows.Length}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] 0x23/30 db error: {ex.Message}");
        }
    }

    /// <summary>
    /// 0x30 行区解析（**纯函数**）：行数 b[34]，行区 @36、步长 18。
    /// 行内 = Type · Index · Attribute · ItemSection · ItemType(u16) · ItemLevel · 10 个 Option 字节 · Mastery。
    /// </summary>
    internal static PentagramRow[] ParseMultiSaveRows(ReadOnlySpan<byte> packet)
    {
        if (packet.Length <= TypeOffset) return [];
        int count = packet[TypeOffset];
        if (count == 0) return [];
        if (packet.Length < ValueOffset + SaveRowStride * count) return [];

        var rows = new PentagramRow[count];
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> s = packet.Slice(ValueOffset + SaveRowStride * i, SaveRowStride);
            rows[i] = new PentagramRow(
                s[0], s[1], s[2], s[3],
                BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(4, 2)),
                s[6], s[7], s[8], s[9], s[10], s[11], s[12], s[13], s[14], s[15], s[16], s[17]);
        }

        return rows;
    }

    // ══ 0x31 单条 UPSERT（FUN_14005F200）══════════════════════════════════════

    private async Task SaveSingleAsync(byte[] b, CancellationToken cancellationToken)
    {
        if (b.Length <= IndexOffset)
        {
            _log.Warn($"[{Name}] 0x23/31 too short ({b.Length}) —— 原版要读 b[34]/b[35]");
            return;
        }

        int mode = b[TypeOffset];
        if (mode > 1)
        {
            // 原版：count 既非 0 也非 1 时 bVar1=true 走进 LAB_14005f284，
            // 该块里 `if (b[0x22] != 1) return;` —— 不执行任何 SQL。
            _log.Warn($"[{Name}] 0x23/31 mode={mode} 非 0/1 —— 原版不执行 SQL（丢帧）");
            return;
        }

        string account = ReadCString(b, AccountOffset, AccountMax);
        string characterName = ReadCString(b, NameOffset, NameMax);
        int index = b[IndexOffset];
        int[] f = BuildBindValues(b);                     // 16B 布局：b[36],b[37],u16@38,b[40..51]

        try
        {
            using var conn = _db.Create();
            bool exists = mode == 0
                ? await ExistsAsync(conn, account, characterName, 0, index, cancellationToken).ConfigureAwait(false)
                : await ExistsAsync(conn, account, null, 1, index, cancellationToken).ConfigureAwait(false);

            using var cmd = (OdbcCommand)conn.CreateCommand();
            if (exists)
            {
                cmd.CommandText = mode == 0 ? UpdateByNameSql : UpdateByAccountSql;
                for (int i = 0; i < f.Length; i++) AddParam(cmd, f[i], OdbcType.Int);
                AddParam(cmd, account, OdbcType.VarChar);
                if (mode == 0) AddParam(cmd, characterName, OdbcType.VarChar);
                AddParam(cmd, mode, OdbcType.TinyInt);
                AddParam(cmd, index, OdbcType.TinyInt);
            }
            else
            {
                cmd.CommandText = InsertSql;
                AddParam(cmd, account, OdbcType.VarChar);
                AddParam(cmd, characterName, OdbcType.VarChar);
                AddParam(cmd, mode, OdbcType.TinyInt);
                AddParam(cmd, index, OdbcType.TinyInt);
                for (int i = 0; i < f.Length; i++) AddParam(cmd, f[i], OdbcType.Int);
            }

            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            // 原版 0x31 两条路都无回帧。
            _log.Info($"[{Name}] 0x23/31 account={account} name='{characterName}' mode={mode} index={index} " +
                      $"{(exists ? "UPDATE" : "INSERT")}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] 0x23/31 db error: {ex.Message}");
        }
    }

    // ══ 0x32 删除（分发器 case 内联）══════════════════════════════════════════

    private async Task DeleteAsync(byte[] b, CancellationToken cancellationToken)
    {
        DeletePlan plan = BuildDeletePlan(b);
        if (!plan.Executes)
        {
            // 原版：sub_140066D20(1, "[GDPentagramJewelDeleteSaveRecv] Error Jewel Type Unk [%d]", type)
            _log.Warn($"[{Name}] [GDPentagramJewelDeleteSaveRecv] Error Jewel Type Unk [{plan.Type}]");
            return;
        }

        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = plan.Sql;
            AddParam(cmd, plan.Account, OdbcType.VarChar);
            if (plan.Type == 0) AddParam(cmd, plan.CharacterName, OdbcType.VarChar);
            AddParam(cmd, plan.Index, OdbcType.TinyInt);

            int affected = await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] 0x23/32 account={plan.Account} name='{plan.CharacterName}' " +
                      $"type={plan.Type} index={plan.Index} affected={affected}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] 0x23/32 db error: {ex.Message}");
        }
    }

    /// <summary>0x32 的 SQL 选择结果（**纯函数**产物，台架直接锚定）。</summary>
    internal readonly record struct DeletePlan(
        bool Executes, string Sql, string Account, string CharacterName, int Type, int Index);

    /// <summary>
    /// 0x32 分支选择（**纯函数**）：b[34]=0 ⇒ Account+Name；b[34]=1 ⇒ 只 Account；
    /// 其它 ⇒ 不执行 SQL（原版只打一条 Error 日志）。
    /// </summary>
    internal static DeletePlan BuildDeletePlan(ReadOnlySpan<byte> packet)
    {
        if (packet.Length <= IndexOffset)
        {
            return new DeletePlan(false, string.Empty, string.Empty, string.Empty, -1, -1);
        }

        int type = packet[TypeOffset];
        int index = packet[IndexOffset];
        string account = ReadCString(packet, AccountOffset, AccountMax);

        return type switch
        {
            0 => new DeletePlan(true, DeleteByNameSql, account,
                ReadCString(packet, NameOffset, NameMax), type, index),
            1 => new DeletePlan(true, DeleteByAccountSql, account, string.Empty, type, index),
            _ => new DeletePlan(false, string.Empty, account, string.Empty, type, index),
        };
    }

    // ══ 共用 ═════════════════════════════════════════════════════════════════

    private static async Task<bool> ExistsAsync(
        IDbConnection conn, string account, string? characterName, int type, int index, CancellationToken cancellationToken)
    {
        using var cmd = (OdbcCommand)conn.CreateCommand();
        cmd.CommandText = characterName is null ? SelectByAccountSql : SelectByNameSql;
        AddParam(cmd, account, OdbcType.VarChar);
        if (characterName is not null) AddParam(cmd, characterName, OdbcType.VarChar);
        AddParam(cmd, type, OdbcType.TinyInt);
        AddParam(cmd, index, OdbcType.TinyInt);

        using DbDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 抽出 <c>PentagramJewel</c> 的 15 个绑定值（**纯函数**，台架逐值钉住）。
    ///
    /// <para><b>2026-10-17 按原版 <c>sub_14005F200</c> 伪码订正</b>：原版 15 个实参不是
    /// 「15 个连续字节」，而是 <b>16 字节</b>的一段：</para>
    /// <code>
    /// *(u8  *)(a2 + 36),
    /// *(u8  *)(a2 + 37),
    /// *(u16 *)(a2 + 38),   // ← ItemType 是 u16，占两个字节
    /// *(u8  *)(a2 + 40) … *(u8 *)(a2 + 51)   // 12 个
    /// </code>
    /// <para>⚠ 旧实现写的是 <c>f[i] = b[36 + i]</c>（15 个连续字节）⇒ 从第 3 个参数起**整体左移 1 字节**：
    /// <c>f[3]</c> 取到的是 ItemType 的高字节而不是 ItemLevel，<c>f[14]</c> 取到 <c>b[50]</c> 而
    /// <c>MasteryOptionIndex</c>（<c>b[51]</c>）**永远读不到**。</para>
    /// <para>⚠ 实测请求只有 **48B**（2026-09-11 真机），而原版要读到 <c>a2+51</c> ⇒
    /// <c>[48..51]</c> 在原版是**越界过读**（读到缓冲残留）。本实现按「越界即 0」处理并登记为未证，
    /// 不复制过读行为（复制的只是布局，不是 UB）。</para>
    /// </summary>
    internal static int[] BuildBindValues(ReadOnlySpan<byte> packet)
    {
        // 每个参数在原版里的取址：-1 表示 u16@38 这一项
        int[] offsets = { 36, 37, -1, 40, 41, 42, 43, 44, 45, 46, 47, 48, 49, 50, 51 };
        var values = new int[15];
        for (int i = 0; i < offsets.Length; i++)
        {
            if (offsets[i] < 0)
            {
                values[i] = packet.Length >= 40 ? packet[38] | (packet[39] << 8) : 0;
            }
            else
            {
                values[i] = packet.Length > offsets[i] ? packet[offsets[i]] : 0;
            }
        }
        return values;
    }

    internal static string ReadCString(ReadOnlySpan<byte> packet, int offset, int maxLength)
    {
        if (offset < 0 || offset >= packet.Length) return string.Empty;
        int limit = Math.Min(packet.Length, offset + maxLength);
        int end = offset;
        while (end < limit && packet[end] != 0) end++;
        return System.Text.Encoding.GetEncoding("GBK").GetString(packet.Slice(offset, end - offset));   // P1-1: Account/Name
    }

    private static void AddParam(OdbcCommand cmd, object value, OdbcType type) =>
        cmd.Parameters.Add(new OdbcParameter(
            "@p" + cmd.Parameters.Count.ToString(CultureInfo.InvariantCulture), type) { Value = value });

    private static void AddValues(OdbcCommand cmd, in PentagramRow row)
    {
        AddParam(cmd, row.Attribute, OdbcType.Int);
        AddParam(cmd, row.ItemSection, OdbcType.Int);
        AddParam(cmd, row.ItemType, OdbcType.Int);
        AddParam(cmd, row.ItemLevel, OdbcType.Int);
        AddParam(cmd, row.OptionIndexRank1, OdbcType.Int);
        AddParam(cmd, row.OptionLevelRank1, OdbcType.Int);
        AddParam(cmd, row.OptionIndexRank2, OdbcType.Int);
        AddParam(cmd, row.OptionLevelRank2, OdbcType.Int);
        AddParam(cmd, row.OptionIndexRank3, OdbcType.Int);
        AddParam(cmd, row.OptionLevelRank3, OdbcType.Int);
        AddParam(cmd, row.OptionIndexRank4, OdbcType.Int);
        AddParam(cmd, row.OptionLevelRank4, OdbcType.Int);
        AddParam(cmd, row.OptionIndexRank5, OdbcType.Int);
        AddParam(cmd, row.OptionLevelRank5, OdbcType.Int);
        AddParam(cmd, row.MasteryOptionIndex, OdbcType.Int);
    }

    /// <summary>一行 PentagramJewel 记录（读支回帧行 / 0x30 请求行共用同一 18B 布局）。</summary>
    internal readonly struct PentagramRow
    {
        public readonly byte Type;
        public readonly byte Index;
        public readonly byte Attribute;
        public readonly byte ItemSection;
        public readonly ushort ItemType;
        public readonly byte ItemLevel;
        public readonly byte OptionIndexRank1;
        public readonly byte OptionLevelRank1;
        public readonly byte OptionIndexRank2;
        public readonly byte OptionLevelRank2;
        public readonly byte OptionIndexRank3;
        public readonly byte OptionLevelRank3;
        public readonly byte OptionIndexRank4;
        public readonly byte OptionLevelRank4;
        public readonly byte OptionIndexRank5;
        public readonly byte OptionLevelRank5;
        public readonly byte MasteryOptionIndex;

        public PentagramRow(
            byte type, byte index, byte attribute, byte itemSection, ushort itemType, byte itemLevel,
            byte optionIndexRank1, byte optionLevelRank1, byte optionIndexRank2, byte optionLevelRank2,
            byte optionIndexRank3, byte optionLevelRank3, byte optionIndexRank4, byte optionLevelRank4,
            byte optionIndexRank5, byte optionLevelRank5, byte masteryOptionIndex)
        {
            Type = type;
            Index = index;
            Attribute = attribute;
            ItemSection = itemSection;
            ItemType = itemType;
            ItemLevel = itemLevel;
            OptionIndexRank1 = optionIndexRank1;
            OptionLevelRank1 = optionLevelRank1;
            OptionIndexRank2 = optionIndexRank2;
            OptionLevelRank2 = optionLevelRank2;
            OptionIndexRank3 = optionIndexRank3;
            OptionLevelRank3 = optionLevelRank3;
            OptionIndexRank4 = optionIndexRank4;
            OptionLevelRank4 = optionLevelRank4;
            OptionIndexRank5 = optionIndexRank5;
            OptionLevelRank5 = optionLevelRank5;
            MasteryOptionIndex = masteryOptionIndex;
        }

        /// <summary>
        /// 从结果集按**列名**取值（原版 <c>_stricmp</c> 找列）：缺列 ⇒ 0xFF（u16 为 0xFFFF），
        /// 列存在但 NULL ⇒ 0（原版取到空串 / atoi("") = 0）。
        /// </summary>
        internal static PentagramRow From(DbDataReader reader) => new(
            ColumnByte(reader, "Type", 0xFF),
            ColumnByte(reader, "Index", 0xFF),
            ColumnByte(reader, "Attribute", 0xFF),
            ColumnByte(reader, "ItemSection", 0xFF),
            ColumnUInt16(reader, "ItemType", 0xFFFF),
            ColumnByte(reader, "ItemLevel", 0xFF),
            ColumnByte(reader, "OptionIndexRank1", 0xFF),
            ColumnByte(reader, "OptionLevelRank1", 0xFF),
            ColumnByte(reader, "OptionIndexRank2", 0xFF),
            ColumnByte(reader, "OptionLevelRank2", 0xFF),
            ColumnByte(reader, "OptionIndexRank3", 0xFF),
            ColumnByte(reader, "OptionLevelRank3", 0xFF),
            ColumnByte(reader, "OptionIndexRank4", 0xFF),
            ColumnByte(reader, "OptionLevelRank4", 0xFF),
            ColumnByte(reader, "OptionIndexRank5", 0xFF),
            ColumnByte(reader, "OptionLevelRank5", 0xFF),
            ColumnByte(reader, "MasteryOptionIndex", 0xFF));

        private static byte ColumnByte(DbDataReader reader, string column, byte missing)
        {
            int ordinal = ColumnOrdinal(reader, column);
            if (ordinal < 0) return missing;
            if (reader.IsDBNull(ordinal)) return 0;
            return unchecked((byte)(ToInt64(reader.GetValue(ordinal)) & 0xFF));
        }

        private static ushort ColumnUInt16(DbDataReader reader, string column, ushort missing)
        {
            int ordinal = ColumnOrdinal(reader, column);
            if (ordinal < 0) return missing;
            if (reader.IsDBNull(ordinal)) return 0;
            return unchecked((ushort)(ToInt64(reader.GetValue(ordinal)) & 0xFFFF));
        }

        private static int ColumnOrdinal(DbDataReader reader, string column)
        {
            for (int i = 0; i < reader.FieldCount; i++)
            {
                string name = reader.GetName(i);
                if (string.Equals(name, column, StringComparison.OrdinalIgnoreCase)) return i;
            }

            // ODBC 可能把 `[Index]` 原样报成列名。
            string bracketed = "[" + column + "]";
            for (int i = 0; i < reader.FieldCount; i++)
            {
                if (string.Equals(reader.GetName(i), bracketed, StringComparison.OrdinalIgnoreCase)) return i;
            }

            return -1;
        }

        /// <summary>atoi 语义的容错取整（字符串列 / 二进制列 / 数值列都能吃）。</summary>
        private static long ToInt64(object value)
        {
            switch (value)
            {
                case null:
                case DBNull:
                    return 0;
                case byte[] raw:
                    value = System.Text.Encoding.ASCII.GetString(raw);
                    break;
            }

            if (value is string text)
            {
                return long.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed)
                    ? parsed
                    : 0;
            }

            try
            {
                return Convert.ToInt64(value, CultureInfo.InvariantCulture);
            }
            catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
            {
                return 0;
            }
        }
    }
}
