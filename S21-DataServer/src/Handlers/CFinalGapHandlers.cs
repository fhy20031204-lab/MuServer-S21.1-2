using System.Buffers.Binary;
using System.Data.Odbc;
using System.Text;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// 收官批（2026-09-15）：0x1E、0x20、0x21、0x86、0xE8/05 —— 最后 6 个有真实行为的未覆盖项。
/// 证据：主分发器 case 0x1E/0x20/0x21/0x86/0xE8 全文 + sub_140026430/14001A1C0
/// （底稿 .ida-mcp/_dig_final6.py 输出、_fd2072_subs.c）。
/// </summary>

/// <summary>
/// 0x1E 全服广播中继（case 0x1E，21 行）。**无 SQL**。回包头常量 1966080 = 0x001E0000 → [6]=0x00、[8]=0x1E 同码。
///   载荷 20B：[10..11]=req[10..11](u16)，[12..15]=req[12..15](i32)，[16..19]=req[16..19](i32)。
///   遍历 20 槽位全发（原版同款循环）。
/// </summary>
internal sealed class CGlobalBroadcast1EHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly DataServerOptions _options;
    private readonly CSiegeBroadcastDelegate _broadcast;

    public CGlobalBroadcast1EHandler(ServerLog log, DataServerOptions options, CSiegeBroadcastDelegate broadcast)
    { _log = log; _options = options; _broadcast = broadcast; }

    public byte Head => 0x1E;
    public byte? SubHead => null;
    public string Name => "CGlobalBroadcast1E(0x1E)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 20) { _log.Warn($"[{Name}] too short ({req.Length} < 20)"); return; }

        var payload = new byte[10];
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0, 2), BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(10, 2)));
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(2, 4), BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(12, 4)));
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(6, 4), BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(16, 4)));
        var frame = new byte[20];
        payload.CopyTo(frame, 10);
        await _broadcast(frame, 0x1E, 0x00, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] broadcast 20B → 0x1E/00");
    }
}

/// <summary>
/// 0x20 全服广播中继（case 0x20，28 行）。**无 SQL**。回包头常量 0x00200000 → [6]=0x00、[8]=0x20 同码。
///   载荷 120B：[10..13]=req[10..13](i32)，[14..29]=req[14..29](16B)，[30..45]=req[30..45](16B)，
///   [46..47]=req[46..47]，[48..55]=req[48..55]，[55..58]=req[55..58]，[59..74]/[75..90]/[91..106]，
///   [103..118]=req[103..118](16B) —— ★ 2026-11-06 按一手分发器（<c>_dispatcher_296e0.txt:2319-2341</c>）
///   订正：净回显窗 = <b>[10..118] 共 109B</b>（最后一块 16B 拷到 [118] 收口），旧实现只到 [114] ⇒
///   GS 入站文本区 [59..118] 的末 4 字节被清零（本轮 DS 修复轮，见联动台账 §13.7 0x20 行）。
///   原版 case 体无长度门（短请求读 req 缓冲外邻域）；本仓保留收窄门但按窗宽提到 119（有意强于原版，
///   与 handler 族其余「格式不良拒收」口径一致）。
/// </summary>
internal sealed class CGlobalBroadcast20Handler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly DataServerOptions _options;
    private readonly CSiegeBroadcastDelegate _broadcast;

    public CGlobalBroadcast20Handler(ServerLog log, DataServerOptions options, CSiegeBroadcastDelegate broadcast)
    { _log = log; _options = options; _broadcast = broadcast; }

    public byte Head => 0x20;
    public byte? SubHead => null;
    public string Name => "CGlobalBroadcast20(0x20)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 119) { _log.Warn($"[{Name}] too short ({req.Length} < 119)"); return; }

        var frame = new byte[120];
        Array.Copy(req, 10, frame, 10, 109);   // [10..118] 整段回显（case 体逐字段拷贝的净效果，一手订正）
        await _broadcast(frame, 0x20, 0x00, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] broadcast 120B → 0x20/00");
    }
}

/// <summary>
/// 0x21 全服广播中继·变长附件（case 0x21，67 行）。**无 SQL**。回包头常量 2162688 = 0x00210000 → [6]=0x00、[8]=0x21 同码。
///   头 164B：[10..13]=req[10..13]，[14]=req[14]，[16..17]=req[16..17]，[20..23]=req[20..23]，[24]=req[24]，
///   [25..152]=req[25..152]（8×16B），[153]=req[153]，[156..159]=req[156..159]（Index）。
///   附件：n2048=req[160..163](i32)，≤2048 → 从 req[164] 拷贝 n2048 字节，总长 = 164+n2048；
///         n2048==0 → 纯 164B；>2048 → 原版记 "[GDGlobalNoticeRecv] CompleteArg length overflow" 且不广播。
///   回包 [10..13]=总长（载荷内），[164..167]=n2048 原样。
/// </summary>
internal sealed class CGlobalNoticeHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly DataServerOptions _options;
    private readonly CSiegeBroadcastDelegate _broadcast;

    public CGlobalNoticeHandler(ServerLog log, DataServerOptions options, CSiegeBroadcastDelegate broadcast)
    { _log = log; _options = options; _broadcast = broadcast; }

    public byte Head => 0x21;
    public byte? SubHead => null;
    public string Name => "CGlobalNotice(0x21)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 164) { _log.Warn($"[{Name}] too short ({req.Length} < 164)"); return; }

        int argLen = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(160, 4));
        if (argLen < 0 || argLen >= 2048 || req.Length != 164 + argLen)
        {
            _log.Warn($"[{Name}] CompleteArg length overflow [Index:{BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(156, 4))}][max:2048/len:{argLen}] → 不广播（原版同款守卫）");
            return;
        }

        int total = 164 + argLen;
        var frame = new byte[total];
        // BroadcastDevsFrameAsync writes only the 10B envelope. Keep server/type
        // @10..13 and the argument count @160 in their native absolute positions.
        // The old payload-relative total write overran a zero-argument notice.
        req.AsSpan(10).CopyTo(frame.AsSpan(10));
        await _broadcast(frame, 0x21, 0x00, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] broadcast {total}B (arg={argLen}) → 0x21/00");
    }
}

/// <summary>
/// 0x86 攻城联合战盟名单查询（case 0x86 → sub_140026430 + sub_14001A1C0）。
///   请求：[10..11]=MapSvrGroup(u16)，[12..15]=Count(i32，<0 置 0)，[16+12i..]=Count 条 12B 记录
///         （[0..8]=公会名 9B，0xCC 截断，[8..11]=某 i32 参数）。
///   逐条 EXEC WZ_CS_GetCsGuildUnionInfo '%s'：fetch 循环取 GUILD_NAME 列（≤100 行）组 12B 结果记录；
///   成功 → 回包 24+12n（★2026-10-24 按 FUN_140026430 绝对偏移订正）：
///     [12..15]=1（成功旗标 i32，失败支恒 0）、[16..17]=req[10..11]（MapSvrGroup 回显）、
///     [18..19] 原版未写→0、[20..23]=结果行数(i32)、行 12B@[24+12i]；
///   任一 exec 失败 → 回 24B 空帧：[12..15]=0、[16..17]=req[10..11]、[20..23]=0、无记录段。
/// </summary>
internal sealed class CSiegeGuildUnionInfoHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CSiegeGuildUnionInfoHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public byte Head => 0x86;
    public byte? SubHead => null;
    public string Name => "CSiegeGuildUnionInfo(0x86)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 16) { _log.Warn($"[{Name}] too short ({req.Length} < 16)"); return; }

        int count = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(12, 4));
        if (count < 0) count = 0;

        var results = new List<byte[]>();
        bool failed = false;
        try
        {
            using var conn = _db.Create();
            for (int i = 0; i < count && !failed; i++)
            {
                int off = 16 + 12 * i;
                if (off + 12 > req.Length) { _log.Warn($"[{Name}] record {i} beyond packet"); break; }
                string guildName = CharacterCore.ReadStr(req, off, 9);
                int csGuildId = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(off + 8, 4));
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "EXEC WZ_CS_GetCsGuildUnionInfo ?";
                cmd.Parameters.Add(new OdbcParameter("@g", OdbcType.VarChar) { Value = guildName });
                using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                bool any = false;
                // 原版 FUN_14001A1C0 :18512 的门是 `iVar6 < 0x65` ⇒ 最多写 101 行。
                while (results.Count < 101 && await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    results.Add(BuildUnionRow(ArcaF8Util.ColName(reader, "GUILD_NAME", 8), csGuildId));
                    any = true;
                }
                if (!any)
                {
                    _log.Warn($"[{Name}] guild={guildName} no union rows");
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error → 24B 空帧: {ex.Message}");
            failed = true;
        }

        // ★2026-10-24（F 轮 P0-3）：原版 FUN_140026430 成功帧 = [12..15]=1、[16..17]=req[10..11]、
        //   [20..23]=行数 i32、行 12B@24+12i；失败帧 24B 仅 [12..15]=0 + [16..17] 回显。
        //   旧实现 payload 组包后 CopyTo(frame,20) 再走 SendFrameAsync 又整体 +10，行区双重位移且旗标恒 0。
        var frame = new byte[failed ? 24 : 24 + 12 * results.Count];   // 失败支恒 24B（原版丢弃已收集行）
        Buffer.BlockCopy(req, 10, frame, 16, 2);                        // [16..17]=req[10..11] 回显（成败两支同）
        if (!failed)
        {
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(12, 4), 1);            // 成功旗标
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(20, 4), results.Count); // 行数 i32
            for (int i = 0; i < results.Count; i++)
            {
                results[i].CopyTo(frame, 24 + 12 * i);
            }
        }
        await connection.SendFrameAsDevsAsync(frame, 0x86, 0x00, cancellationToken).ConfigureAwait(false);   // 绝对偏移整帧上线
        _log.Info($"[{Name}] groups={count} rows={results.Count} failed={failed} → 0x86/00 {frame.Length}B");
    }

    /// <summary>
    /// 结果行 12B：原版 <c>FUN_14001A1C0</c> :18535-18536 只写两段 ——
    /// <c>[0..7]=GUILD_NAME 前 8 字节</c>、<c>[8..11]=调用方传入的 a4</c>（本请求记录 [off+8..11] 的 i32）。
    /// 旧实现写 9B 名字、后 3B 恒零，GS 读到的是被截断且缺 ID 的行。
    /// </summary>
    internal static byte[] BuildUnionRow(string guildName, int csGuildId)
    {
        var row = new byte[12];
        byte[] nb = Encoding.GetEncoding("GBK").GetBytes(guildName);
        Array.Copy(nb, row, Math.Min(nb.Length, 8));
        BinaryPrimitives.WriteInt32LittleEndian(row.AsSpan(8, 4), csGuildId);
        return row;
    }
}

/// <summary>
/// 0xE8/0x05 公会成员 Buff 清除（case 0xE8 内层 5）。**有真 SQL**。
///   n5 = req[10]（≤5，否则记 "Error!! GuildCnt %d" 并 return）；
///   循环 n5 次：EXEC WZ_GuildMemberBuffDelete %d —— 参数 = req[12+2i..13+2i]（u16）。
///   **不回包**（case 尾 break → return 1）。
///   依赖说明：参数是 GS 传来的服务器编号/组号列表（u16 数组），非内存名册——原"缓办"结论就此翻案。
/// </summary>
internal sealed class CGuildMemberBuffDeleteHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CGuildMemberBuffDeleteHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public byte Head => 0xE8;
    public byte? SubHead => 0x05;
    public string Name => "CGuildMemberBuffDelete(0xE8/05)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        int n5 = req.Length > 10 ? req[10] : 0;
        if (n5 > 5)
        {
            _log.Warn($"[{Name}] Error!! GuildCnt {n5} → return（原版同款守卫）");
            return;
        }
        if (req.Length < 12 + 2 * n5) { _log.Warn($"[{Name}] too short ({req.Length} < {12 + 2 * n5})"); return; }
        if (n5 == 0) return;   // 无条目：不空开连接

        try
        {
            using var conn = _db.Create();
            for (int i = 0; i < n5; i++)
            {
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "EXEC WZ_GuildMemberBuffDelete ?";
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.Int) { Value = BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(12 + 2 * i, 2)) });
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            _log.Info($"[{Name}] guildCnt={n5} ok, no reply");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}
