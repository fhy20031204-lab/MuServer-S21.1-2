using System.Buffers.Binary;
using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// 登录链 builder 族公共工具(2026-09-06 批次⑥,证据:分发器 sub_1400296E0 各 case + golden 抓包逐字段校准)。
/// 回显区布局(sub_14001F010 家族通用模板): resp[10..22]=req[10..22], [23]=0(原版未写,栈垃圾),
/// resp[24..42]=req[24..42]。
/// </summary>
internal static class LoginChainUtil
{
    public static void WriteEcho(byte[] req, byte[] resp)
    {
        Array.Copy(req, 10, resp, 10, 13); // [10..22]
        Array.Copy(req, 24, resp, 24, 19); // [24..42]
    }

    /// <summary>
    /// payload 版回显（配合 <see cref="ServerConnection.SendFrameAsync"/> 使用）。
    ///
    /// 帧绝对偏移 → payload 相对偏移：整体 −10。
    ///   resp[10..22] = req[10..22]  →  payload[0..12]  = req[10..22]
    ///   resp[24..42] = req[24..42]  →  payload[14..32] = req[24..42]
    /// 换算依据：SendFrameAsync 会把 payload 放到帧的 [10..]，故 payload[N] == frame[10+N]。
    /// ★2026-10-24（H1 修 8 核对）：H1 修复后本仓**已无调用方**——0x17/0x24/0x26/0x27 四个读侧
    ///   全部改用 <see cref="WriteEcho"/> 绝对偏移 + SendFrameAsDevsAsync。保留本 helper 仅供
    ///   真正走 SendFrameAsync(payload) 语义的新代码使用，勿再喂给 SendFrameAsDevsAsync。
    /// </summary>
    public static void WriteEchoToPayload(byte[] req, byte[] payload)
    {
        if (req.Length >= 23 && payload.Length >= 13)
        {
            Array.Copy(req, 10, payload, 0, 13);   // → frame[10..22]
        }
        if (req.Length >= 43 && payload.Length >= 33)
        {
            Array.Copy(req, 24, payload, 14, 19);  // → frame[24..42]
        }
    }

    public static string ReadStr(byte[] buf, int off, int max)
    {
        int end = off;
        while (end < buf.Length && end < off + max && buf[end] != 0) end++;
        // ★ 2026-10-24（P1-1/G3 根因 1）：account/charName/guild 是 GBK 玩家文本 —— 原版 sub_140008130
        //   等按原始 char[] 绑定；ASCII 解码把中文变 '?' ⇒ 10+ 个 handler 的 SQL 匹配/落库全线失真。
        //   与 CharacterCore.ReadStr（GBK）对齐；GBK 对纯 ASCII 前向兼容。
        GbkInit.Ensure();
        return System.Text.Encoding.GetEncoding("GBK").GetString(buf, off, end - off);
    }

    public static byte[]? ScalarBytes(DbCommand cmd)
    {
        object? v = cmd.ExecuteScalar();
        if (v is DBNull or null) return null;
        if (v is byte[] b) return b;
        throw new InvalidCastException($"scalar type {v.GetType().Name}");
    }
}

/// <summary>
/// CHelperData 查询(批次⑥ 0x17/-- ,端到端对拍)。IDA: 分发器 case 0x17 sub0 →
///   SELECT Data FROM HelperData WHERE CharacterIndex=req[48..55](i64)。
/// 回包 560B: 回显区 + [43]=result(0=有行,1=无行/SQL失败) + [44..555]=Data 512B(无行时 FF×512) + 尾 4B=0。
/// </summary>
internal sealed class CHelperDataQueryHandler : IDataHandler
{
    public byte Head => 0x17;
    public byte? SubHead => 0x00;
    public string Name => "CHelperDataQuery(0x17/00)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CHelperDataQueryHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 56) { _log.Warn($"[{Name}] too short"); return; }
        long charIndex = BitConverter.ToInt64(req, 48);

        // ★2026-10-24（H1 修 1）：原版 case 0x17/0 内联（.ida-mcp/_disp_1400296e0.c L1713-1742，回帧常量
        //   1507328=0x00170000、总长 560）——result@BYTE11(v558[2])=帧[43]、Data 512B@(&v558[2]+12)=帧[44..555]
        //   （无行/失败: result=1+memset 0xFF）。旧实现按 payload 相对偏移写 resp[33]/[34..545] 却走绝对语义
        //   SendFrameAsDevsAsync ⇒ 整体提前 10 字节上线。改为全长帧 + WriteEcho 绝对偏移。
        var resp = new byte[560];
        LoginChainUtil.WriteEcho(req, resp);
        resp[43] = 1;                          // result(无行/SQL失败)
        resp.AsSpan(44, 512).Fill(0xFF);       // Data 512B
        try
        {
            using var conn = _db.Create();
            using var cmd = (DbCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT Data FROM HelperData WHERE CharacterIndex=?";
            cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = charIndex });
            byte[]? data = LoginChainUtil.ScalarBytes(cmd);
            if (data is not null)
            {
                resp[43] = 0;
                resp.AsSpan(44, 512).Clear();
                data.AsSpan(0, Math.Min(512, data.Length)).CopyTo(resp.AsSpan(44));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
        await connection.SendFrameAsDevsAsync(resp, 0x17, 0x00, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] charIdx={charIndex} result={resp[43]}");
    }
}

/// <summary>
/// CSNS 查询(批次⑥ 0x24/--)。IDA: case 0x24 → SELECT Data FROM SNSData WHERE Name=req[32..]。
/// 回包 304B: 回显区 + [43]=result + [44..299]=Data 256B(无行时原版 memset 255×256，是真写点)；
///   [23] 与 [300..303] 是原版栈空档 ⇒ 保持 0（旧注释「恰为 FF 栈值,照抄 golden」已被 2026-11-04 的
///   `24-row`/`24-norow` 真库对拍反证：原版那四位是 `00 00 00 00`）。
/// head 级注册(非 0x24/00)：原版 case 0x24 整段不读 sub 字节([6])，任意 sub 走同一条查询与同一个回帧；
/// 回帧 sub 由常量 2359296=0x00240000 钉成 0x00，与请求 sub 无关。
/// </summary>
internal sealed class CSNSDataQueryHandler : IDataHandler
{
    public byte Head => 0x24;
    public byte? SubHead => null;
    public string Name => "CSNSQuery(0x24/--)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CSNSDataQueryHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 44) { _log.Warn($"[{Name}] too short"); return; }
        string name = LoginChainUtil.ReadStr(req, 32, 20);

        // ★2026-10-24（H1 修 2）：原版 case 0x24 内联（_disp L2521-2562，回帧常量 2359296=0x00240000、总长 304）
        //   ——result@[43]、Data 256B@[44..299]（无行: result=1+FF×256，那 256 个 0xFF 是原版的真写点）。
        //   [300..303] 与 [23] 是原版的**栈空档**（分发器里最后一条写止于 `(char*)&v558[2]+12` 的 0x100 字节）⇒ 保持 0。
        //   ★2026-11-04 撤销旧「golden 恒 FF 照抄」：NativeAB `24-row`/`24-norow` 真库对拍里**原版给的是 `00 00 00 00`**
        //   （`build/ds-native-ab/20261104-024646_a8bf46/`）⇒ 那两位段的值随进程前序流量走，不是契约（同 D-10 族）。
        //   旧实现整体 −10。改为 WriteEcho 绝对偏移。
        var resp = new byte[304];
        LoginChainUtil.WriteEcho(req, resp);
        resp[43] = 1;
        resp.AsSpan(44, 256).Fill(0xFF);
        try
        {
            using var conn = _db.Create();
            using var cmd = (DbCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT Data FROM SNSData WHERE Name=?";
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar, 21) { Value = name });
            byte[]? data = LoginChainUtil.ScalarBytes(cmd);
            if (data is not null)
            {
                resp[43] = 0;
                resp.AsSpan(44, 256).Clear();
                data.AsSpan(0, Math.Min(256, data.Length)).CopyTo(resp.AsSpan(44));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
        await connection.SendFrameAsDevsAsync(resp, 0x24, 0x00, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] name={name} result={resp[43]}");
    }
}

/// <summary>
/// CEventInventory 查询(批次⑥ 0x26/-- ,sub≠0 的写路径不在本批)。IDA: case 0x26 sub0 →
///   SELECT Items FROM EventInventory WHERE CharacterIndex=req[48..55]。
/// 回包 848B: 回显区(含 [43],无 result 字节) + Items 800B 于 [43..842](无行 FF×800) + 尾 [843..847]=0。
/// </summary>
internal sealed class CEventInventoryQueryHandler : IDataHandler
{
    public byte Head => 0x26;
    public byte? SubHead => 0x00;
    public string Name => "CEventInvenQuery(0x26/00)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CEventInventoryQueryHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 56) { _log.Warn($"[{Name}] too short"); return; }
        long charIndex = BitConverter.ToInt64(req, 48);

        // ★2026-10-24（H1 修 3）：原版 case 0x26/0 内联（_disp L2566-2620，总长 848）——Items 800B@v574
        //   （rsp+1E0B=帧+0x2B=[43..842]，无行 memset 0xFF；列缺失 memset 0）。旧实现 resp[33..832] 整体 −10。
        var resp = new byte[848];
        LoginChainUtil.WriteEcho(req, resp);
        resp.AsSpan(43, 800).Fill(0xFF);
        try
        {
            using var conn = _db.Create();
            using var cmd = (DbCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT Items FROM EventInventory WHERE CharacterIndex=?";
            cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = charIndex });
            byte[]? data = LoginChainUtil.ScalarBytes(cmd);
            if (data is not null)
            {
                resp.AsSpan(43, 800).Clear();
                data.AsSpan(0, Math.Min(800, data.Length)).CopyTo(resp.AsSpan(43));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
        await connection.SendFrameAsDevsAsync(resp, 0x26, 0x00, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] charIdx={charIndex}");
    }
}

/// <summary>
/// CEventInventory 存盘(0x26/0x30)。IDA: 主分发器 0x1400296E0 内联 case 0x26，
///   读 sub=pkt[6]：==0 走 <c>CEventInventoryQueryHandler</c> 查询；==0x30(48) 走本写路径；其余 return 1 忽略。
/// 写语义(逐字对齐原版)：SELECT Name FROM EventInventory WHERE CharacterIndex=pkt[840..847](i64)
///   → 无行(查询失败或 SQLFetch==100) 则 INSERT INTO EventInventory (Name,Items,CharacterIndex)
///     VALUES('&lt;pkt[23..33] 名&gt;', ?, pkt[840..847])；有行则 UPDATE EventInventory SET Items=? WHERE CharacterIndex=?。
///   Items 绑定为 SQL_C_BINARY 0x320=800B，取自 pkt[34..833]。**不回包**(原版 goto 清理，仅 return 1)。
/// 帧最小长 848B(=34+800 与 840..848 的 CharacterIndex 对齐)。
/// 2026-09-12 真帧对拍暴露：现网 0x26 有 51 个 sub=0x30 存盘请求，此前只注册了 0x00 → 全掉 Census，
///   EventInventory 永不落库。本 handler 补这条写侧。
/// </summary>
internal sealed class CEventInventorySaveHandler : IDataHandler
{
    public byte Head => 0x26;
    public byte? SubHead => 0x30;
    public string Name => "CEventInvenSave(0x26/30)";

    private const int NameOff = 23, ItemsOff = 34, ItemsLen = 800, CiOff = 840, MinLen = 848;

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CEventInventorySaveHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < MinLen) { _log.Warn($"[{Name}] too short ({req.Length}<{MinLen})"); return; }

        string name = LoginChainUtil.ReadStr(req, NameOff, 11);
        byte[] items = new byte[ItemsLen];
        Array.Copy(req, ItemsOff, items, 0, ItemsLen);
        long charIndex = BitConverter.ToInt64(req, CiOff);

        try
        {
            using var conn = _db.Create();
            bool exists;
            using (var chk = (OdbcCommand)conn.CreateCommand())
            {
                chk.CommandText = "SELECT Name FROM EventInventory WHERE CharacterIndex=?";
                chk.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = charIndex });
                using var rdr = await chk.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                exists = await rdr.ReadAsync(cancellationToken).ConfigureAwait(false);  // 对齐原版 SQLFetch != 100
            }

            using var cmd = (OdbcCommand)conn.CreateCommand();
            if (exists)
            {
                cmd.CommandText = "UPDATE EventInventory SET Items=? WHERE CharacterIndex=?";
                cmd.Parameters.Add(new OdbcParameter("@items", OdbcType.VarBinary, ItemsLen) { Value = items });
                cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = charIndex });
            }
            else
            {
                cmd.CommandText = "INSERT INTO EventInventory (Name,Items,CharacterIndex) VALUES (?,?,?)";
                cmd.Parameters.Add(new OdbcParameter("@name", OdbcType.VarChar, 11) { Value = name });
                cmd.Parameters.Add(new OdbcParameter("@items", OdbcType.VarBinary, ItemsLen) { Value = items });
                cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = charIndex });
            }
            int rows = await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] charIdx={charIndex} name={name} {(exists ? "UPDATE" : "INSERT")} rows={rows}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
        // 不回包（原版写侧仅 return 1）
    }
}


/// <summary>
/// CMuunInventory 查询(批次⑥ 0x27/-- ,sub1/2/3/48 的写路径不在本批)。IDA: case 0x27 sub0 →
///   SELECT Items FROM MuunInventory WHERE CharacterIndex=req[48..55]。
/// 回包 2624B: 回显区 + Items 2575B 于 [43..2617](无行 FF) + 尾 6B=0。
/// </summary>
internal sealed class CMuunInventoryQueryHandler : IDataHandler
{
    public byte Head => 0x27;
    public byte? SubHead => 0x00;
    public string Name => "CMuunInvenQuery(0x27/00)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CMuunInventoryQueryHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 56) { _log.Warn($"[{Name}] too short"); return; }
        long charIndex = BitConverter.ToInt64(req, 48);

        // ★2026-10-24（H1 修 4）：原版 case 0x27/0 内联（_disp L2669-2726，总长 2624）——Items 2575B@v581
        //   （rsp+21AB=帧+0x2B=[43..2617]，无行 memset 0xFF；列缺失 memset 0）。旧实现 resp[33..2607] 整体 −10。
        var resp = new byte[2624];
        LoginChainUtil.WriteEcho(req, resp);
        resp.AsSpan(43, 2575).Fill(0xFF);
        try
        {
            using var conn = _db.Create();
            using var cmd = (DbCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT Items FROM MuunInventory WHERE CharacterIndex=?";
            cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = charIndex });
            byte[]? data = LoginChainUtil.ScalarBytes(cmd);
            if (data is not null)
            {
                resp.AsSpan(43, 2575).Clear();
                data.AsSpan(0, Math.Min(2575, data.Length)).CopyTo(resp.AsSpan(43));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
        await connection.SendFrameAsDevsAsync(resp, 0x27, 0x00, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] charIdx={charIndex}");
    }
}

/// <summary>
/// CRestoreItemInv 查询(批次⑥ 0x6F/00;0x6F/01 写路径同 case 内,暂不在本批)。IDA: case 0x6F sub0 → sub_140064680:
///   SELECT RestoreInven FROM T_RestoreItem_Inventory WHERE AccountID=req[16..26] AND Name=req[27..37]。
/// 回包 264B: [12..15]=req[12..15] 回显, [16]=状态(0=有行,4=无行/失败), [24..263]=240B blob(有行=数据;无行=模板 FF 块+零块,
///   ★2026-10-24 FF 块订正为绝对偏移 [40..64]/[88..112]/[136..160]/[184..208]/[232..256]（+48k 步进）；
///   其余原版未写/显式 0（[24..39][65..87][113..135][161..183][209..231][257..263]）→ 置 0 并在对拍掩码)。
/// </summary>
internal sealed class CRestoreInvenQueryHandler : IDataHandler
{
    public byte Head => 0x6F;
    public byte? SubHead => 0x00;
    public string Name => "CRestoreInvenQuery(0x6F/00)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CRestoreInvenQueryHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 40) { _log.Warn($"[{Name}] too short"); return; }
        string acct = LoginChainUtil.ReadStr(req, 16, 11);
        string charName = LoginChainUtil.ReadStr(req, 27, 11);

        var resp = new byte[264];
        Array.Copy(req, 12, resp, 12, 4); // [12..15] 回显

        bool found = false;
        byte[] blob = new byte[240];
        try
        {
            using var conn = _db.Create();
            using var cmd = (DbCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT RestoreInven FROM T_RestoreItem_Inventory WHERE AccountID=? AND Name=?";
            cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar, 11) { Value = acct });
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar, 11) { Value = charName });
            byte[]? data = LoginChainUtil.ScalarBytes(cmd);
            if (data is not null)
            {
                found = true;
                data.AsSpan(0, Math.Min(240, data.Length)).CopyTo(blob);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        if (found)
        {
            // ★2026-10-24（F 轮 P1-2）：原版 FUN_140064680 状态 dword 在帧[16..19]（有行=0/无行=4，frame[0x10]=local_138）；
            //   旧实现写 resp.AsSpan(6,4) 落进帧头区被 SendFrameAsDevsAsync 重写吞掉 ⇒ GS 恒读 0=有行。
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(16, 4), 0);
            blob.CopyTo(resp, 24);
        }
        else
        {
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(16, 4), 4);
            // 模板 FF 块:★2026-10-24 绝对偏移订正 [40+48k..+16) 与 [49+48k..+16)(k=0..4)，
            // 即 FF[40..64]/[88..112]/[136..160]/[184..208]/[232..256]（原版 local_120/uStack_118… 栈模板展开）
            for (int k = 0; k < 5; k++)
            {
                resp.AsSpan(40 + 48 * k, 16).Fill(0xFF);
                resp.AsSpan(49 + 48 * k, 16).Fill(0xFF);
            }
        }
        await connection.SendFrameAsDevsAsync(resp, 0x6F, 0x00, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] acct={acct} name={charName} state={resp[16]}");
    }
}

/// <summary>
/// CGremoryCaseList(批次⑥ 0xE5/02)。IDA: case 0xE5 sub2 → sub_1400475F0:
///   EXEC GremoryCaseGetItemList req[40..47](i64), req[48..55](i64)。
/// 回包 动态 len=20+56n: [12..15]=req[12..15] 回显, [16]=result(1=EXEC失败), [17]=行数;
/// 记录 56B@20+56k: {StorageType byte, RewardSource byte, ItemGUID byte, ItemInfo 25B 双拷贝 [+3..18]=info[0..15] [+12..27]=info[9..24],
///   [+28]=ItemPeriodicTime i32, [+32]=AuthCode i32, [+36]=原版未写(v43 垃圾→0 掩码), [+40]=ReceiveDate i64, [+48]=ExpireDate i64}。
/// [10..11]/[18..19] 原版未写→0。
/// </summary>
internal sealed class CGremoryCaseListHandler : IDataHandler
{
    public byte Head => 0xE5;
    public byte? SubHead => 0x02;
    public string Name => "CGremoryCaseList(0xE5/02)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CGremoryCaseListHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 56) { _log.Warn($"[{Name}] too short"); return; }
        long a = BitConverter.ToInt64(req, 40);
        long b = BitConverter.ToInt64(req, 48);

        var records = new List<byte[]>();
        int result = 0;
        try
        {
            using var conn = _db.Create();
            using var cmd = (DbCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC GremoryCaseGetItemList ?, ?";
            cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.BigInt) { Value = a });
            cmd.Parameters.Add(new OdbcParameter("@b", OdbcType.BigInt) { Value = b });
            using var rdr = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await rdr.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var rec = new byte[56];
                rec[0] = ColByte(rdr, "StorageType");
                rec[1] = ColByte(rdr, "RewardSource");
                rec[2] = ColByte(rdr, "ItemGUID");
                var info = ColBytes(rdr, "ItemInfo", 25);
                Array.Copy(info, 0, rec, 3, 16);   // v40[0..15] → +3..18
                Array.Copy(info, 9, rec, 12, 16);  // v40[9..24] → +12..27(覆盖,与原版两次 oword 拷贝一致)
                BinaryPrimitives.WriteInt32LittleEndian(rec.AsSpan(28, 4), ColInt(rdr, "ItemPeriodicTime"));
                BinaryPrimitives.WriteInt32LittleEndian(rec.AsSpan(32, 4), ColInt(rdr, "AuthCode"));
                // +36 原版未初始化垃圾 → 0
                BinaryPrimitives.WriteInt64LittleEndian(rec.AsSpan(40, 8), ColInt(rdr, "ReceiveDate"));
                BinaryPrimitives.WriteInt64LittleEndian(rec.AsSpan(48, 8), ColInt(rdr, "ExpireDate"));
                records.Add(rec);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
            result = 1;
        }

        int len = 20 + 56 * Math.Min(records.Count, 255);
        var resp = new byte[len];
        Array.Copy(req, 12, resp, 12, 4);
        // ★2026-10-24（F 轮 P0-1）：原版 case 0xE5/02（sub_1400475F0，15007744=0x00E50000）—
        //   result@[16]（SQL 失败=1）、行数@[17]（原版 local_b8 低字节每行 +1）、行 56B@[20+56k]；
        //   旧实现写 resp[6]/resp[7] 落进帧头区被 SendFrameAsDevsAsync 重写吞掉、行@10+56i 整体 −10。
        resp[16] = (byte)result;
        resp[17] = (byte)records.Count;
        for (int i = 0; i < records.Count && i < 255; i++)
        {
            records[i].CopyTo(resp, 20 + 56 * i);
        }
        await connection.SendFrameAsDevsAsync(resp, 0xE5, 0x02, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] idxA={a} idxB={b} result={result} rows={records.Count}");
    }

    private static int ColInt(IDataReader r, string col)
    {
        try { int i = r.GetOrdinal(col); return r.IsDBNull(i) ? -1 : Convert.ToInt32(r.GetValue(i)); }
        catch (IndexOutOfRangeException) { return -1; }
    }

    private static byte ColByte(IDataReader r, string col) => (byte)(ColInt(r, col) & 0xFF);

    private static byte[] ColBytes(IDataReader r, string col, int size)
    {
        var buf = new byte[size];
        try
        {
            int i = r.GetOrdinal(col);
            if (!r.IsDBNull(i) && r.GetValue(i) is byte[] b) b.AsSpan(0, Math.Min(size, b.Length)).CopyTo(buf);
        }
        catch (IndexOutOfRangeException) { }
        return buf;
    }
}

/// <summary>
/// CFavoriteWarpList(批次⑥ 0xF0/00;F0/01 保存写路径不在本批)。IDA: case 0xF0 sub0 → sub_140046380:
///   SELECT * FROM FavoriteWarpList WHERE CharacterIndex=req[32..39](i64)。
/// 回包 动态 len=20+4n: [12..15]=req[24..27] 回显, [16..19]=行数(★2026-10-24 绝对偏移订正);
/// 记录 {u16 WarpSlot(&0xFF,原版高位清零), u16 WarpIndex} @[20+4k]。
/// [10..11] 原版未写(golden 为 ffff 栈值)→0+掩码;SELECT 失败→**不回包**(与原版一致)。
/// </summary>
internal sealed class CFavoriteWarpListHandler : IDataHandler
{
    public byte Head => 0xF0;
    public byte? SubHead => 0x00;
    public string Name => "CFavWarpList(0xF0/00)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CFavoriteWarpListHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 40) { _log.Warn($"[{Name}] too short"); return; }
        long charIndex = BitConverter.ToInt64(req, 32);

        var pairs = new List<(ushort Slot, ushort Index)>();
        bool ok = false;
        try
        {
            using var conn = _db.Create();
            using var cmd = (DbCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT WarpSlot, WarpIndex FROM FavoriteWarpList WHERE CharacterIndex=?";
            cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = charIndex });
            using var rdr = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            ok = true;
            while (await rdr.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                ushort slot = rdr.IsDBNull(0) ? (ushort)0xFFFF : Convert.ToUInt16(rdr.GetValue(0));
                ushort index = rdr.IsDBNull(1) ? (ushort)0xFFFF : Convert.ToUInt16(rdr.GetValue(1));
                pairs.Add((slot, index));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
        if (!ok) return; // 原版 SELECT 失败直接 return 不回包

        int len = 20 + 4 * pairs.Count;
        var resp = new byte[len];
        Array.Copy(req, 24, resp, 12, 4);
        // ★2026-10-24（F 轮 P0-1）：原版 sub_140046380 — 行数 i32@[16..19]（iVar11）、行 4B@[20+4k]；
        //   旧实现 count 写 resp.AsSpan(6,4) 被帧头重写吞掉、行@10+4i 整体 −10。
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(16, 4), pairs.Count);
        for (int i = 0; i < pairs.Count; i++)
        {
            // 原版行[0..1] = WarpSlot & 0xFF（u16 存储但高位清零）、行[2..3] = WarpIndex
            BinaryPrimitives.WriteUInt16LittleEndian(resp.AsSpan(20 + 4 * i, 2), (ushort)(pairs[i].Slot & 0xFF));
            BinaryPrimitives.WriteUInt16LittleEndian(resp.AsSpan(22 + 4 * i, 2), pairs[i].Index);
        }
        await connection.SendFrameAsDevsAsync(resp, 0xF0, 0x00, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] charIdx={charIndex} rows={pairs.Count}");
    }
}

/// <summary>
/// CEvolutionMonsterLoad(批次⑥ 0xF1/00;F1/01 保存在 case 内,不在本批)。IDA: case 0xF1 sub0 → sub_140045A00:
///   EXEC WZ_EvolutionMonsterInfoLoad req[16..26], req[27..37]。
/// 回包 96B: [12..15]=req[12..15] 回显;5 组 {MonsterIndex,MonsterLevel,KillCount} i32 @[16..75],默认 MI_k=-1,ML/KC=0;
///   [80..87]=AccumDmg i64(默认0);[88]=result(0=有行,1=EXEC失败,2=无行);
///   [10..11]/[76..79]/[89..95] 原版未写(栈垃圾,golden [76..79] 恰为序列号残影)→0+掩码;
///   [92..95] 上轮金标实拍恒 FF → ★2026-10-24 保留 FF(原版函数体未见显式写点,F2 未列缺口,对拍掩码)。
/// </summary>
internal sealed class CEvolutionMonsterLoadHandler : IDataHandler
{
    public byte Head => 0xF1;
    public byte? SubHead => 0x00;
    public string Name => "CEvoMonLoad(0xF1/00)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CEvolutionMonsterLoadHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 40) { _log.Warn($"[{Name}] too short"); return; }
        string acct = LoginChainUtil.ReadStr(req, 16, 11);
        string charName = LoginChainUtil.ReadStr(req, 27, 11);

        var resp = new byte[96];
        Array.Copy(req, 12, resp, 12, 4);
        // 默认:每组 MI=-1
        // ★2026-10-24（F 轮 P0-1）：原版 sub_140045A00 — 5 组 i32@[16..75]（si128/v60/v61/v62/v63 拼装，
        //   MI1@16/ML1@20/KC1@24…）、AccumDmg i64@[80..87]（v64）、result@[88]（n2）；
        //   旧实现组@6+12m（m=0 组落帧头区被吞）、AccumDmg@70、result@78 整体 −10。
        for (int m = 0; m < 5; m++) BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(16 + 12 * m, 4), -1);
        resp.AsSpan(92, 4).Fill(0xFF);    // 尾部 [92..95]=-1（金标残迹，上轮实拍恒 FF；Ghidra/IDA 未见解写点，F2 未列缺口）

        int state = 2; // EXEC 成功但无行
        try
        {
            using var conn = _db.Create();
            using var cmd = (DbCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC WZ_EvolutionMonsterInfoLoad ?, ?";
            cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar, 11) { Value = acct });
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar, 11) { Value = charName });
            using var rdr = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await rdr.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                state = 0;
                string[] cols = { "MonsterIndex1", "MonsterLevel1", "KillCount1", "MonsterIndex2", "MonsterLevel2", "KillCount2", "MonsterIndex3", "MonsterLevel3", "KillCount3", "MonsterIndex4", "MonsterLevel4", "KillCount4", "MonsterIndex5", "MonsterLevel5", "KillCount5" };
                for (int i = 0; i < cols.Length; i++)
                {
                    BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(16 + 4 * i, 4), ColInt(rdr, cols[i]));   // ★2026-10-24 [16..75]
                }
                try
                {
                    int ai = rdr.GetOrdinal("AccumDmg");
                    if (!rdr.IsDBNull(ai)) BinaryPrimitives.WriteInt64LittleEndian(resp.AsSpan(80, 8), Convert.ToInt64(rdr.GetValue(ai)));   // ★2026-10-24 [80..87]
                }
                catch (IndexOutOfRangeException) { }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
            state = 1;
        }
        resp[88] = (byte)state;   // ★2026-10-24 result@[88]（旧 resp[78] −10）
        await connection.SendFrameAsDevsAsync(resp, 0xF1, 0x00, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] acct={acct} name={charName} state={state}");
    }

    private static int ColInt(IDataReader r, string col)
    {
        try { int i = r.GetOrdinal(col); return r.IsDBNull(i) ? -1 : Convert.ToInt32(r.GetValue(i)); }
        catch (IndexOutOfRangeException) { return -1; }
    }
}

/// <summary>
/// CBombHuntSetSelect(批次⑥ 0x12/20)。IDA: 分发器 case 0x12 sub 0x20 → sub_140013AA0:
///   EXEC WZ_BombHuntSetSelect req[10..20], req[21..31];回显 [10..11]=req[32..33]。
/// 回包 66B: 有行 → [12]=0, [13..14]=Score(i16), [15]=GameState(byte, 默认-1), [16..63]=TileState 48B(strncpy n=0x2F);
///   无行/失败 → [12]=1, [13..65] 原版未写(栈指针垃圾)→0+掩码。
/// </summary>
internal sealed class CBombHuntSetSelectHandler : IDataHandler
{
    public byte Head => 0x12;
    public byte? SubHead => 0x20;
    public string Name => "CBombHuntSel(0x12/20)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CBombHuntSetSelectHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 34) { _log.Warn($"[{Name}] too short"); return; }
        string acct = LoginChainUtil.ReadStr(req, 10, 11);
        string charName = LoginChainUtil.ReadStr(req, 21, 11);

        var resp = new byte[66];
        Array.Copy(req, 32, resp, 10, 2); // serial 回显 [10..11]
        // ★2026-10-24（H1 修 5）：原版 sub_140013AA0（回帧常量 0x00120020 → [6]=0x20；总长 0x42=66）——
        //   result@[12]、Score u16@[14..15]（列缺失=0xFFFF）、GameState@[16]（列缺失=0xFF）、TileState 48B@[17..64]。
        //   旧实现写 resp[2]/[4..5]/[6] 落帧头区被 SendFrameAsDevsAsync 重写吞掉、回帧 sub 误发 0x00。
        resp[12] = 1;                     // 默认无行(原版此路径 [13..65] 为栈垃圾→0)
        try
        {
            using var conn = _db.Create();
            using var cmd = (DbCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC WZ_BombHuntSetSelect ?, ?";
            cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar, 11) { Value = acct });
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar, 11) { Value = charName });
            using var rdr = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await rdr.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                resp[12] = 0;            // result=有行
                resp[13] = 0;            // [13] 原版未写,置 0
                ushort score = 0xFFFF;   // 原版列缺失默认 0xFFFF（atoi 结果截 u16）
                try { int i = rdr.GetOrdinal("Score"); if (!rdr.IsDBNull(i)) score = (ushort)(Convert.ToInt32(rdr.GetValue(i)) & 0xFFFF); } catch (IndexOutOfRangeException) { }
                BinaryPrimitives.WriteUInt16LittleEndian(resp.AsSpan(14, 2), score);
                byte gameState = 0xFF;   // 原版列缺失默认 0xFF
                try { int i = rdr.GetOrdinal("GameState"); if (!rdr.IsDBNull(i)) gameState = (byte)(Convert.ToInt32(rdr.GetValue(i)) & 0xFF); } catch (IndexOutOfRangeException) { }
                resp[16] = gameState;
                try
                {
                    int i = rdr.GetOrdinal("TileState");
                    if (!rdr.IsDBNull(i))
                    {
                        byte[] tile = rdr.GetValue(i) as byte[] ?? System.Text.Encoding.ASCII.GetBytes(rdr.GetValue(i).ToString() ?? "");
                        // strncpy_s(dst,0x30,src,0x2F): 最多拷 47 字节到帧[17..64],并保证 NUL 结尾
                        int n = Math.Min(47, tile.Length);
                        resp.AsSpan(17, 48).Clear();
                        Array.Copy(tile, 0, resp, 17, n);
                        resp[17 + n] = 0; // 终止符
                    }
                }
                catch (IndexOutOfRangeException) { }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
            resp[12] = 1;
        }
        await connection.SendFrameAsDevsAsync(resp, 0x12, 0x20, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] acct={acct} name={charName} result={resp[12]}");
    }
}

/// <summary>
/// 登录链通知类(批次⑥ 顺带)。这些 head 原版**均不回包**:
///   0xE2 → UPDATE Character SET GiftNewbiesStatus=req[32] WHERE AccountID=req[10] AND Name=req[21](分发器 case 0xE2 逐字抄);
///   0xE0/0xFE·02 → 原版有内存态/写库副作用,**吞帧占位仅落日志**;
///   ★2026-10-24（H1 修 6/7）：0x70 与 0xBC·12 已从"吞帧占位"升级为真实现——
///     0x70 = 离线数据 map 插入（sub_14001B470,写 COfflineDataMapHandler.OfflineMap,无 SQL 无回包）;
///     0xBC/12 = WZ_HuntingRecordInfoUserOpenLoad 读（有行回 20B,无行/失败不回包）;
///   **0xE8/03 已于 2026-09-12 从本占位撤下** —— 真实实现是 CPeriodBuffSelectHandler
///   （WZ_PeriodBuffSelect，且一个请求可回多帧），见 CPeriodBuffSelectHandler.cs;
///   掩码策略与差异清单见 DataServer_登录链缺包补齐_2026-09-06.md。
/// </summary>
internal sealed class CLoginNotifyHandler : IDataHandler
{
    public byte Head { get; }
    public byte? SubHead { get; }
    public string Name => $"CLoginNotify(0x{Head:X2}{(SubHead is null ? "" : "/" + SubHead.Value.ToString("X2"))})";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;
    private readonly bool _execGiftUpdate;

    /// <summary>0xE0 服务器信息广播：把帧发给【所有已连接连接】（由 DataServerHost 注入）。</summary>
    public delegate Task BroadcastDelegate(byte[] frame, CancellationToken ct);

    private readonly BroadcastDelegate? _broadcast;

    /// <summary>连接→ServerCode 反查（0x70 记录 [34..35] 用；由 DataServerHost 注入，未注入暂存 0）。</summary>
    public delegate ushort? ServerCodeLookup(int connectionId);

    private readonly ServerCodeLookup? _serverCodeOf;

    public CLoginNotifyHandler(byte head, byte? sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options,
                               bool execGiftUpdate = false, BroadcastDelegate? broadcast = null,
                               ServerCodeLookup? serverCodeOf = null)
    {
        Head = head; SubHead = sub; _log = log; _db = db; _options = options;
        _execGiftUpdate = execGiftUpdate; _broadcast = broadcast; _serverCodeOf = serverCodeOf;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        _log.Info($"[{Name}] conn={connection.Id} size={req.Length} (notify)");
        try
        {
            if (Head == 0xE0)
            {
                // 原版 FUN_140042ed0 (L40520)：服务器信息广播
                //   帧 31B: [0]=0x38 [1..4]=31 [5]=0xF9 [6]=0x00 [7]=0x02 [8]=0xE0 [9]=0x00
                //   载荷 = 请求 [10..] 起 21 字节（含发起方标识），遍历 20 个服务器槽位广播
                if (_broadcast is null) return;
                var f31 = new byte[31];
                int n = Math.Min(req.Length - 10, 21);
                if (n > 0) Array.Copy(req, 10, f31, 10, n);
                f31[28] = 0; f31[29] = 0; f31[30] = 0;
                // ⚠ 这里原本有一句 await _broadcast(...) 被字面化的 \`r\`n 转义粘进了注释，
                // 导致广播**从未执行**且编译不报错（整行都是注释）。2026-09-12 修复。
                await _broadcast(f31, cancellationToken).ConfigureAwait(false);
                _log.Info($"[{Name}] broadcast 0xE0/00 (31B) to all peers");
            }
            else if (Head == 0xFE && SubHead == 0x02)
            {
                await RestoreOfflineDeleteAsync(req, cancellationToken).ConfigureAwait(false);
            }
            else if (Head == 0xFE && SubHead == 0x00)
            {
                await RestoreOfflineUpsertAsync(req, cancellationToken).ConfigureAwait(false);
            }
            else if (Head == 0xBC && SubHead == 0x11)
            {
                await HuntingRecordSaveAsync(req, cancellationToken).ConfigureAwait(false);
            }
            else if (Head == 0xBC && SubHead == 0x12)
            {
                // ★2026-10-24（H1 修 6）：原版 case 0xBC/12 内联有条件回包，不再是吞帧占位。
                await HuntingRecordUserOpenLoadAsync(req, connection, cancellationToken).ConfigureAwait(false);
            }
            else if (Head == 0x70)
            {
                // ★2026-10-24（H1 修 7）：原版 case 0x70 = 离线数据 map 插入（sub_14001B470），不再是吞帧占位。
                OfflineMapInsert(req, connection.Id);
            }
            else if (_execGiftUpdate)
            {
                if (req.Length < 36) return;
                using var conn = _db.Create();
                using var cmd = (DbCommand)conn.CreateCommand();
                cmd.CommandText = "UPDATE Character SET GiftNewbiesStatus=? WHERE AccountID=? AND Name=?";
                cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = BitConverter.ToInt32(req, 32) });
                cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar, 11) { Value = LoginChainUtil.ReadStr(req, 10, 11) });
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar, 11) { Value = LoginChainUtil.ReadStr(req, 21, 11) });
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    // 批7: 0xFE/02 上线清离线挂机登记(实测帧 Account@req[10..20] 11B)
    private async Task RestoreOfflineDeleteAsync(byte[] req, CancellationToken ct)
    {
        string account = LoginChainUtil.ReadStr(req, 10, 11);
        using var conn = _db.Create();
        using var cmd = (DbCommand)conn.CreateCommand();
        cmd.CommandText = "DELETE RestoreOffline WHERE Account=?";
        cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar, 11) { Value = account });
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        _log.Info($"[{Name}] RestoreOffline delete Account={account}");
    }

    // 批7: 0xFE/00 离线挂机登记 upsert(底稿: Type@[10] 1B, ServerCode@[12] 4B, Account@[16], Name@[27])
    private async Task RestoreOfflineUpsertAsync(byte[] req, CancellationToken ct)
    {
        if (req.Length < 38) { _log.Warn($"[{Name}] RestoreOffline too short {req.Length}"); return; }
        byte type = req[10];
        int serverCode = BitConverter.ToInt32(req, 12);
        string account = LoginChainUtil.ReadStr(req, 16, 11);
        string name = LoginChainUtil.ReadStr(req, 27, 11);
        using var conn = _db.Create();
        bool exists;
        using (var cmd = (DbCommand)conn.CreateCommand())
        {
            cmd.CommandText = "SELECT 1 FROM RestoreOffline WHERE Account=?";
            cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar, 11) { Value = account });
            var v = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            exists = v is not null && v is not DBNull;
        }
        using (var cmd = (DbCommand)conn.CreateCommand())
        {
            if (exists)
            {
                cmd.CommandText = "UPDATE RestoreOffline SET Type=?,ServerCode=?,Status=1,Name=?,PShopText='None',Data=getdate() WHERE Account=?";
                cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.Int) { Value = (int)type });
                cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = serverCode });
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar, 11) { Value = name });
                cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar, 11) { Value = account });
            }
            else
            {
                cmd.CommandText = "INSERT INTO RestoreOffline (Type,ServerCode,Account,Name,Status,PShopText,Data) VALUES (?,?,?,?,1,'None',getdate())";
                cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.Int) { Value = (int)type });
                cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = serverCode });
                cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar, 11) { Value = account });
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar, 11) { Value = name });
            }
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        _log.Info($"[{Name}] RestoreOffline upsert Account={account} Type={type} Svr={serverCode} exists={exists}");
    }

    // 批7: 0xBC/11 狩猎记录批量写(底稿: Count@[10] 1B, Account@[11], Name@[22], 尾参@[40](i64),
    //        记录区自 [48] 起每条 88B; SP WZ_HuntingRecordInfoSave 21 参, 字段映射见底稿)
    private async Task HuntingRecordSaveAsync(byte[] req, CancellationToken ct)
    {
        if (req.Length < 49) { _log.Warn($"[{Name}] Hunting too short {req.Length}"); return; }
        byte count = req[10];
        string account = LoginChainUtil.ReadStr(req, 11, 11);
        string name = LoginChainUtil.ReadStr(req, 22, 11);
        long characterIndex = BitConverter.ToInt64(req, 40);
        using var conn = _db.Create();
        int pos = 48;
        for (int i = 0; i < count && pos + 88 <= req.Length; i++, pos += 88)
        {
            using var cmd = (DbCommand)conn.CreateCommand();
            cmd.CommandText = "{call WZ_HuntingRecordInfoSave (?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)}";
            cmd.Parameters.Add(new OdbcParameter("@p1", OdbcType.VarChar, 10) { Value = account });
            cmd.Parameters.Add(new OdbcParameter("@p2", OdbcType.VarChar, 10) { Value = name });
            cmd.Parameters.Add(new OdbcParameter("@p3", OdbcType.Int) { Value = (int)BitConverter.ToUInt16(req, pos + 0) });     // MapIndex
            cmd.Parameters.Add(new OdbcParameter("@p4", OdbcType.Int) { Value = BitConverter.ToInt32(req, pos + 4) });          // mYear
            cmd.Parameters.Add(new OdbcParameter("@p5", OdbcType.Int) { Value = (int)req[pos + 8] });                            // mMonth
            cmd.Parameters.Add(new OdbcParameter("@p6", OdbcType.Int) { Value = (int)req[pos + 9] });                            // mDay
            cmd.Parameters.Add(new OdbcParameter("@p7", OdbcType.Int) { Value = BitConverter.ToInt32(req, pos + 12) });          // CurrentLevel
            cmd.Parameters.Add(new OdbcParameter("@p8", OdbcType.Int) { Value = BitConverter.ToInt32(req, pos + 16) });          // HuntingAccrueSecond
            cmd.Parameters.Add(new OdbcParameter("@p9", OdbcType.BigInt) { Value = BitConverter.ToInt64(req, pos + 24) });       // NormalAccrueDamage
            cmd.Parameters.Add(new OdbcParameter("@p10", OdbcType.BigInt) { Value = BitConverter.ToInt64(req, pos + 32) });      // PentagramAccrueDamage
            cmd.Parameters.Add(new OdbcParameter("@p11", OdbcType.Int) { Value = BitConverter.ToInt32(req, pos + 40) });         // HealAccrueValue
            cmd.Parameters.Add(new OdbcParameter("@p12", OdbcType.Int) { Value = BitConverter.ToInt32(req, pos + 44) });         // MonsterKillCount
            cmd.Parameters.Add(new OdbcParameter("@p13", OdbcType.BigInt) { Value = BitConverter.ToInt64(req, pos + 48) });      // AccrueExp
            cmd.Parameters.Add(new OdbcParameter("@p14", OdbcType.Int) { Value = BitConverter.ToInt32(req, pos + 56) });         // Class
            cmd.Parameters.Add(new OdbcParameter("@p15", OdbcType.Int) { Value = BitConverter.ToInt32(req, pos + 60) });         // MaxNormalDamage
            cmd.Parameters.Add(new OdbcParameter("@p16", OdbcType.Int) { Value = BitConverter.ToInt32(req, pos + 64) });         // MinNormalDamage
            cmd.Parameters.Add(new OdbcParameter("@p17", OdbcType.Int) { Value = BitConverter.ToInt32(req, pos + 68) });         // MaxPentagramDamage
            cmd.Parameters.Add(new OdbcParameter("@p18", OdbcType.Int) { Value = BitConverter.ToInt32(req, pos + 72) });         // MinPentagramDamage
            cmd.Parameters.Add(new OdbcParameter("@p19", OdbcType.Int) { Value = BitConverter.ToInt32(req, pos + 76) });         // GetNormalAccrueDamage
            cmd.Parameters.Add(new OdbcParameter("@p20", OdbcType.BigInt) { Value = BitConverter.ToInt64(req, pos + 80) });      // GetPentagramAccrueDamage
            cmd.Parameters.Add(new OdbcParameter("@p21", OdbcType.BigInt) { Value = characterIndex });                          // CharacterIndex 尾参
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        _log.Info($"[{Name}] HuntingRecord save Account={account} Name={name} Count={count}");
    }

    // ★2026-10-24（H1 修 6）：0xBC/12 WZ_HuntingRecordInfoUserOpenLoad 读（原版 case 0xBC/12 内联，
    //   .ida-mcp/_disp_1400296e0.c L4578-4614，回帧常量 12320786=0x00BC0012、总长 20，LABEL_669 单播回请求方）：
    //   EXEC 后 SQLFetch 命中 ⇒ 回 20B——[10]=1、[12..15]=req[32..35]（_8_[12]=*(v3+32)）、
    //   [16]=(byte)atoi(UserOpen 列字符串)（列名搜索失败=-1→0xFF；_8_[16]=v405 只落低字节）；
    //   EXEC 失败/无行(SQLFetch==100) → 不回包（原版 break）。[11]/[17..19] 原版未写→0。
    private async Task HuntingRecordUserOpenLoadAsync(byte[] req, ServerConnection connection, CancellationToken ct)
    {
        if (req.Length < 48) { _log.Warn($"[{Name}] UserOpenLoad too short {req.Length}"); return; }
        long characterIndex = BitConverter.ToInt64(req, 40);
        try
        {
            using var conn = _db.Create();
            using var cmd = (DbCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC WZ_HuntingRecordInfoUserOpenLoad ?";
            cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = characterIndex });
            using var rdr = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (await rdr.ReadAsync(ct).ConfigureAwait(false))   // 对齐原版 SQLFetch != 100
            {
                int value;   // atoi 语义：列缺失=-1；NULL/非数字=0（原版绑定的字符串缓冲 atoi）
                try
                {
                    int i = rdr.GetOrdinal("UserOpen");   // GetOrdinal 大小写不敏感,同原版 stricmp
                    value = rdr.IsDBNull(i) ? 0
                          : (int.TryParse(rdr.GetValue(i)?.ToString(), out int parsed) ? parsed : 0);
                }
                catch (IndexOutOfRangeException) { value = -1; }   // 原版列名搜索走完 → LABEL_834 v405=-1
                var resp = new byte[20];
                BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(12, 4), BitConverter.ToInt32(req, 32));
                resp[10] = 1;
                resp[16] = (byte)value;   // 原版只写低字节(-1→0xFF)
                await connection.SendFrameAsDevsAsync(resp, 0xBC, 0x12, ct).ConfigureAwait(false);
                _log.Info($"[{Name}] UserOpenLoad ci={characterIndex} value={value}");
            }
            else
            {
                _log.Info($"[{Name}] UserOpenLoad ci={characterIndex} 无行 → 不回包(原版 break)");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");   // 原版 EXEC 失败不回包
        }
    }

    // ★2026-10-24（H1 修 7）：0x70 离线数据 map 写入（原版 case 0x70 内联 _disp L3679-3693 +
    //   sub_14001B470 插入 / sub_14001B2C0 查找，ds_all_functions.c FUN_14001b470）：
    //   key = req[32..] 起 C 字符串（strcpy_s 11B,原版键再小写化——OfflineMap 用 OrdinalIgnoreCase 等价）；
    //   仅当查找 miss 才插入（ConcurrentDictionary.TryAdd 同构）。值 40B（map 节点 0x68=32 树头+32 string+40 值;
    //   sub_14001B2C0 命中拷出 0x28 字节同证；F2 报告"48B"系估计,以函数体为准）：
    //     [0..10]=Name(req[32..42],strcpy_s 11B 余量清零) · [11..21]=Account(req[12..22],11B) ·
    //     [22..23]=原版栈垃圾→0 · [24..31]=req[24..31] · [32..33]=req[10..11](userIndex) ·
    //     [34..35]=发送方 ServerCode(原版 WORD2(conn[7])) · [36..39]=原版栈垃圾→0。
    //   ★2026-10-25（P1-3）：本写侧自 [34..35] 起注入真值 ServerCode 后，0x71 读侧已把删除判据
    //     从"只比低字 value[32..33]"升级为原版全 dword `value[32..35] == (ServerCode<<16|req[10..11])`
    //     （见 COfflineDataMapHandler.BuildExpectedKey / ReadRecordKey），两侧口径现已闭合。
    private static void CopyFixedStr(byte[] dst, int dstOff, byte[] src, int srcOff, int fieldLen)
    {
        int i = 0;
        for (; i < fieldLen - 1 && srcOff + i < src.Length && src[srcOff + i] != 0; i++)
        {
            dst[dstOff + i] = src[srcOff + i];
        }
        for (; i < fieldLen; i++) dst[dstOff + i] = 0;   // strcpy_s 余量清零
    }

    private void OfflineMapInsert(byte[] req, int connectionId)
    {
        if (req.Length < 43) { _log.Warn($"[{Name}] OfflineMap too short {req.Length}"); return; }
        var rec = new byte[40];
        CopyFixedStr(rec, 0, req, 32, 11);    // Name
        CopyFixedStr(rec, 11, req, 12, 11);   // Account
        Array.Copy(req, 24, rec, 24, 8);
        BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(32, 2), BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(10, 2)));
        // ★2026-10-24（H 接线）：发送方 ServerCode（原版 WORD2(conn[7])）由宿主反查注入；
        //   同一条 40B 记录同步喂 0x28 的 ServerDirectory（map C，L3 定案其生产者即 FUN_14001B470）
        //   ⇒ 0x28/04 的 0x0028000A 二帧与 0x28/06 的 64B 定向通知才有查找源。
        ushort serverCode = _serverCodeOf?.Invoke(connectionId) ?? 0;
        BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(34, 2), serverCode);
        string key = LoginChainUtil.ReadStr(req, 32, 11);
        // 原版:查找 miss 才插。两张表（主侧拆出来的 OfflineMap 与 0x28 的 ServerDirectory）**必须同一寿命**：
        // 都记归属连接、断连时一起由 CQueryManagerHandler.DropSession 收回。2026-11-02 `73-directed` 量出的
        // 缺陷就是「只给 ServerDirectory 配了收回」——OfflineMap 里那份旧记录的 ServerCode 停在死连接上
        // ⇒ 0x72 判命中却定向不出帧乙（原版此时发 120B head 0x73）。
        bool added = CQueryManagerHandler.TryAddOwned(COfflineDataMapHandler.OfflineMap,
            COfflineDataMapHandler.OfflineMapOwner, key, rec, connectionId);
        // map C 同一形状：查找 miss 才插，且随本会话收回（2026-11-02 `28-notify-mapc` 量出旧条目不回收
        // 会让定向通知永远发不出去 ⇒ 归属连接 + DropSession 收回，与 map A/B 同口径）。
        bool addedC = CQueryManagerHandler.TryAddOwned(
            CQueryManagerHandler.ServerDirectory, CQueryManagerHandler.DirectoryOwner, key, rec, connectionId);
        _log.Info($"[{Name}] OfflineMap insert key={key} added={added} addedMapC={addedC} serverCode={serverCode}");
    }
}
