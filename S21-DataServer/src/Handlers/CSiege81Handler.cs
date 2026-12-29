using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using System.Text;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// <b>0x81 攻城战"总信息 + NPC 列表"合体查询</b>（原版分发器 <c>sub_1400296E0</c> 的
/// <c>case 0x81</c>，位于 <c>_dispatcher_296e0.txt</c> L4182 起）。
///
/// <para><b>为什么它不能直接用 <c>0x80/00</c> 或 <c>0x82</c> 的 handler</b>：
/// 三个 head 用的是<b>同一批存储过程</b>（<c>WZ_CS_GetCastleTotalInfo</c> /
/// <c>WZ_CS_GetCastleNpcInfo</c>），但 <b>0x81 是两者合体</b>，且帧布局自成一套：</para>
/// <code>
/// [0]=0x38 [1..4]=总长 [5]=0xF9 [6]=0x00 [7]=0x00 [8]=0x81 [9]=0x00
/// [10..11] = 回显 req[10..11]
/// [12..15] = result (1=成功 / 0=SQL 失败或无行)
/// [16..17] = MapSvrGroup
/// [18..36] = 城堡总信息结构（与 0x80/00 的 StructBase=18 段同布局）
/// [37..39] = 填充 0            ← ★ 实测：`0x80/00` 这里也是同一段（两个 head 共用一份结构块）
/// [40..47] = MONEY (i64)       ← ★ 2026-11-01 A/B 已证：本 head 与 `0x80/00` 的 MONEY 都在 [40..47]
///                                  （旧文本写「0x80/00 把 MONEY 放 [42..49]，本 head 早 2 字节」——那是
///                                  `0x80` 侧的抄录错，已由 `80-00-row` 实测纠正，不是两个 head 不同）
/// [48..63] = 4×i32（税率三项 + FIRST_CREATE）
/// [64..67] = NPC 条数 n
/// [68..71] = 0
/// [72..]   = NPC 记录 28B × n（与 0x82 同映射，上限 200）
/// </code>
///
/// <para><b>原版流程</b>（照 <c>case 0x81</c> 逐句抄）：</para>
/// <list type="number">
///   <item>调 <c>WZ_CS_GetCastleTotalInfo(MapSvrGroup, req[12..15])</c>；失败 → result=0，回 <b>72B</b> 结束。</item>
///   <item>调 <c>WZ_CS_GetCastleNpcInfo(MapSvrGroup)</c>；失败 → result=0，回 <b>72B</b> 结束。</item>
///   <item>成功 → result=1，NPC 条数写 <c>[64..67]</c>，总长写 <c>[1..4] = 72 + 28n</c>，回整帧。</item>
/// </list>
///
/// <para><b>★ 验收状态（2026-11-01 更新）：本 head 已进真库 A/B</b>（<c>81-00-row</c> 128B / <c>81-00-first</c> 72B）。
/// 真实流量从未观测（<c>ds_dispatcher_profile.tsv</c> 里 <c>observed=False</c>），但「合体帧 + 未定尾部」这件事
/// 已被真库对拍判掉：</para>
/// <list type="bullet">
///   <item>结构块 [18..63]、NPC 记录 28B、count@[64..67] 与 [68..71]=0 <b>与原版逐字节相同</b>
///         （<c>81-00-row</c> 首跑 128 位里只差过 [10]（回显，已改码）与 [40]（<c>money</c> 取整方向，已改码））；</item>
///   <item>自建支的 [30..36] 是<b>上一帧公会名的残留</b>（同进程先跑带名字的行 ⇒ 这里给 "BSiegeA"；
///         单独跑本条 ⇒ 全 00）⇒ 未初始化，对拍收出窗口，本实现保持 0；</item>
///   <item>首跑还顺带纠正了 <c>0x80/00</c> 的整段尾部抄录偏移 —— 两个 head 用的是<b>同一份结构块</b>，
///         细节见 <see cref="CSiegeCastleTotalInfoHandler"/> 的类头。</item>
/// </list>
/// </summary>
internal sealed class CSiege81Handler : IDataHandler
{
    private const int HeaderSize = 72;
    private const int RecordSize = 28;
    private const int MaxRows = 200;
    private const int StructBase = 18;

    public byte Head => 0x81;
    public byte? SubHead => null;
    // ⚠ 这里刻意用字符串拼接而不是字面量 "0x81/*"：字面量里的 `/*` 会被
    //   按正则剥离注释的工具（如 semantic_reconcile.py 的旧实现）当成块注释起点，
    //   一路吃到文件尾，把整个类体抹掉 → 该类被判成"无 SQL"。
    //   2026-09-13 实测踩到（工具已修，改为 strip_comments 跳过字符串字面量），
    //   此处仍保持拼接写法以对同类朴素工具免疫。同类 handler 亦用此写法。
    public string Name => "CSiege81(0x81/" + (SubHead is null ? "*" : $"0x{SubHead:X2}") + ")";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CSiege81Handler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection,
                                  CancellationToken cancellationToken)
    {
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 16) { _log.Warn($"[{Name}] too short ({req.Length})"); return; }

        ushort mapSvrGroup = (ushort)(req[10] | (req[11] << 8));
        int castleEventCycle = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(12, 4));

        byte[]? structBlock = null;
        int result = 0;
        try
        {
            using var conn = _db.Create();
            structBlock = LoadTotalInfo(conn, mapSvrGroup, castleEventCycle);
            if (structBlock is null)
            {
                await ReplyAsync(connection, req, mapSvrGroup, result: 0, structBlock: null, records: null, ct: cancellationToken)
                    .ConfigureAwait(false);
                _log.Info($"[{Name}] mapSvr={mapSvrGroup} cycle={castleEventCycle} 总信息无行 → 72B result=0");
                return;
            }

            var records = LoadNpcList(conn, mapSvrGroup);
            if (records is null)
            {
                // NPC 查询失败时原生仍带着已读到的城堡总信息发 72B（result=0），不连 struct 一起丢。
                await ReplyAsync(connection, req, mapSvrGroup, result: 0, structBlock: structBlock, records: null, ct: cancellationToken)
                    .ConfigureAwait(false);
                _log.Info($"[{Name}] mapSvr={mapSvrGroup} NPC 列表失败 → 72B result=0（保留总信息）");
                return;
            }

            result = 1;
            await ReplyAsync(connection, req, mapSvrGroup, result, structBlock, records, cancellationToken)
                .ConfigureAwait(false);
            _log.Info($"[{Name}] mapSvr={mapSvrGroup} cycle={castleEventCycle} result=1 npc={records.Count} " +
                      $"len={HeaderSize + records.Count * RecordSize}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    /// <summary>第 1 步：<c>WZ_CS_GetCastleTotalInfo(MapSvrGroup, CastleEventCycle)</c> → 48B 结构块（[18..65] 口径中的 [18..63]）。</summary>
    private byte[]? LoadTotalInfo(System.Data.IDbConnection conn, ushort mapSvrGroup, int cycle)
    {
        using var cmd = (OdbcCommand)conn.CreateCommand();
        cmd.CommandText = "{ CALL WZ_CS_GetCastleTotalInfo(?,?) }";
        cmd.Parameters.Add(new OdbcParameter("@g", OdbcType.Int) { Value = (int)mapSvrGroup });
        cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.Int) { Value = cycle });
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;

        var b = new byte[HeaderSize];                    // 复用整帧缓冲的前 72B 作为结构块载体
        int sYear = ReadInt(r, "SYEAR"), sMonth = ReadInt(r, "SMONTH"), sDay = ReadInt(r, "SDAY");
        int eYear = ReadInt(r, "EYEAR"), eMonth = ReadInt(r, "EMONTH"), eDay = ReadInt(r, "EDAY");
        int listSetted = ReadInt(r, "SIEGE_GUILDLIST_SETTED");
        int siegeEnded = ReadInt(r, "SIEGE_ENDED");
        int castleOccupy = ReadInt(r, "CASTLE_OCCUPY");
        long money = ReadInt64(r, "MONEY");
        int taxChaos = ReadInt(r, "TAX_RATE_CHAOS");
        int taxStore = ReadInt(r, "TAX_RATE_STORE");
        int taxHunt = ReadInt(r, "TAX_HUNT_ZONE");
        int firstCreate = ReadInt(r, "FIRST_CREATE");

        // [18..36]：与 0x80/00 同布局（该段已被 A/B 验证）
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(StructBase + 0, 2), (ushort)sYear);
        b[StructBase + 2] = (byte)sMonth;
        b[StructBase + 3] = (byte)sDay;
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(StructBase + 4, 2), (ushort)eYear);
        b[StructBase + 6] = (byte)eMonth;
        b[StructBase + 7] = (byte)eDay;
        b[StructBase + 8] = (byte)listSetted;
        b[StructBase + 9] = (byte)siegeEnded;
        b[StructBase + 10] = (byte)castleOccupy;
        WriteGuild8(b, StructBase + 11, ReadText(r, "OWNER_GUILD"));   // [29..36]
        b[StructBase + 19] = 0;                                        // [37] 终止位

        // [40..47]/[48..63]：⚠ 仅来自反编译抄录，未对拍（0x80/00 此处为 [42..49]）
        BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(40, 8), money);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(48, 4), taxChaos);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(52, 4), taxStore);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(56, 4), taxHunt);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(60, 4), firstCreate);
        return b;
    }

    /// <summary>第 2 步：<c>WZ_CS_GetCastleNpcInfo(MapSvrGroup)</c> → 28B/条，上限 200（与 0x82 同映射）。</summary>
    private List<byte[]>? LoadNpcList(System.Data.IDbConnection conn, ushort mapSvrGroup)
    {
        var list = new List<byte[]>();
        using var cmd = (OdbcCommand)conn.CreateCommand();
        cmd.CommandText = "{ CALL WZ_CS_GetCastleNpcInfo(?) }";
        cmd.Parameters.Add(new OdbcParameter("@g", OdbcType.Int) { Value = (int)mapSvrGroup });
        try
        {
            using var r = cmd.ExecuteReader();
            while (list.Count < MaxRows && r.Read())
            {
                var rec = new byte[RecordSize];
                WriteI32(rec, 0, ReadInt(r, "NPC_NUMBER"));
                WriteI32(rec, 4, ReadInt(r, "NPC_INDEX"));
                WriteI32(rec, 8, ReadInt(r, "NPC_DF_LEVEL"));
                WriteI32(rec, 12, ReadInt(r, "NPC_RG_LEVEL"));
                WriteI32(rec, 16, ReadInt(r, "NPC_MAXHP"));
                WriteI32(rec, 20, ReadInt(r, "NPC_HP"));
                rec[24] = (byte)ReadInt(r, "NPC_X");
                rec[25] = (byte)ReadInt(r, "NPC_Y");
                rec[26] = (byte)ReadInt(r, "NPC_DIR");
                list.Add(rec);
            }
            return list;
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] NPC 列表 SQL 失败: {ex.Message}");
            return null;
        }
    }

    private async Task ReplyAsync(ServerConnection connection, byte[] req, ushort mapSvrGroup,
                                  int result, byte[]? structBlock, List<byte[]>? records,
                                  CancellationToken ct)
    {
        int n = records?.Count ?? 0;
        int total = HeaderSize + n * RecordSize;
        var resp = new byte[total];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), total);
        resp[5] = 0xF9;
        resp[8] = Head;
        // ★ 2026-11-01 真库 A/B（`81-00-row`/`81-00-first`）：原版回帧 **[10..11] 不回显** req[10..11]，那里恒是 0
        //   （组号只出现在 [16..17]）⇒ 旧实现多写的这份回显是整帧里唯一的不同位。同族的 `0x82` 实测同形。
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(12, 4), result);
        BinaryPrimitives.WriteUInt16LittleEndian(resp.AsSpan(16, 2), mapSvrGroup);
        if (structBlock is not null) Array.Copy(structBlock, StructBase, resp, StructBase, 48);  // [18..65]
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(64, 4), n);
        for (int i = 0; i < n; i++) records![i].CopyTo(resp, HeaderSize + i * RecordSize);
        await connection.SendFrameAsDevsAsync(resp, Head, 0x00, ct).ConfigureAwait(false);
    }

    // ---------------- 列读取 / 小工具（口径与 CSiegeWriteHandlerBase 一致：缺列 -1，列存在但 NULL 读 0） ----------------

    internal static int ReadInt(IDataRecord r, string col)
    {
        try
        {
            int i = r.GetOrdinal(col);
            return r.IsDBNull(i) ? 0 : Convert.ToInt32(r[i]);
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException)
        {
            return -1;
        }
    }

    private static long ReadInt64(IDataRecord r, string col)
    {
        try
        {
            int i = r.GetOrdinal(col);
            return r.IsDBNull(i) ? 0L : CSiegeWriteHandlerBase.TruncateToInteger(r[i], 0L);
        }
        catch (IndexOutOfRangeException) { return -1L; }
    }

    private static string ReadText(IDataRecord r, string col)
    {
        try
        {
            int i = r.GetOrdinal(col);
            return r.IsDBNull(i) ? string.Empty : Convert.ToString(r[i]) ?? string.Empty;
        }
        catch (IndexOutOfRangeException) { return string.Empty; }
    }

    private static void WriteI32(byte[] b, int off, int v)
        => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(off, 4), v);

    private static void WriteGuild8(byte[] b, int off, string name)
    {
        if (string.IsNullOrEmpty(name)) return;
        try
        {
            GbkInit.Ensure();
            byte[] enc = Encoding.GetEncoding("GBK").GetBytes(name);
            Array.Copy(enc, 0, b, off, Math.Min(8, enc.Length));
        }
        catch (Exception) { /* 编码不可用时保持全 0，与原版空串一致 */ }
    }
}
