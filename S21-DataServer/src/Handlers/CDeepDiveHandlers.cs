using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Data.Odbc;
using System.Text;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// 深挖批（2026-09-15，剩余缺口收尾）：0xFD/20·21、0x17/34、0x18/33、0x0A、0x72。
/// 证据：主分发器 case 0xFD/0x17/0x18/0x0A/0x72 全文 + sub_1400458E0/45970/59D30/26430
/// （底稿 .ida-mcp/_fd2072_subs.c、_h17_34.c）。全部无 SQL（除 0x18/33 一条 DELETE）。
/// </summary>

/// <summary>
/// 0xFD/0x20 GS 定向转发中继（sub_1400458E0）。**无 SQL**。
///   ★ 2026-10-24（P1-8，G4+IDA 双证）按原版逐字段重写：
///   帧 20B：<c>[12..15]=req[12..15]</c>(i32)、<c>[16..17]=请求方自己的槽号</c>(param_3)、
///   <c>[18..19]=req[16..17]</c>(目标 GS 的 ServerCode)。
///   发送对象：在 20 槽里找 <c>ServerCode == req[16..17]</c> 的**一台** GS，找不到则**完全不发**
///   （原版遍历完 20 槽直接 return）。旧实现 body 整体位移 −2 且退化为全广播。
/// </summary>
internal sealed class CNotifyServerRelayHandler : IDataHandler
{
    /// <summary>定向发送委托：按 ServerCode 找单台 GS（false = 未找到/发送失败，原版静默）。</summary>
    internal delegate Task<bool> SendToServerCodeDelegate(byte[] frame, byte head, byte sub, ushort serverCode, CancellationToken cancellationToken);

    private readonly ServerLog _log;
    private readonly DataServerOptions _options;
    private readonly SendToServerCodeDelegate _send;
    private readonly Func<int, int?> _slotOfConnection;

    public CNotifyServerRelayHandler(ServerLog log, DataServerOptions options,
        SendToServerCodeDelegate send, Func<int, int?> slotOfConnection)
    { _log = log; _options = options; _send = send; _slotOfConnection = slotOfConnection; }

    public byte Head => 0xFD;
    public byte? SubHead => 0x20;
    public string Name => "CNotifyServerRelay(0xFD/20)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 20) { _log.Warn($"[{Name}] too short ({req.Length} < 20)"); return; }

        ushort targetServerCode = BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(16, 2));
        int? senderSlot = _slotOfConnection(connection.Id);
        var frame = new byte[20];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), 20);
        frame[5] = 0xF9; frame[6] = 0x20; frame[8] = 0xFD;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(12, 4), BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(12, 4)));
        BinaryPrimitives.WriteInt16LittleEndian(frame.AsSpan(16, 2), (short)(senderSlot ?? -1));   // 请求方槽号
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(18, 2), targetServerCode);           // 目标 GS ServerCode

        bool sent = await _send(frame, 0xFD, 0x20, targetServerCode, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] relay 20B → ServerCode={targetServerCode} senderSlot={senderSlot} sent={sent}");
    }
}

/// <summary>
/// 0xFD/0x21 GS 定向大帧转发（sub_140045970）。**无 SQL**。
///   ★ 2026-10-24（P1-9，G4+IDA 双证）按原版逐字段重写：
///   帧 4224B：<c>[12..15]=req[12..15]</c>、<c>[16..17]=req[18..19]</c>、
///   <c>[18..4217]=req[20..4219]</c>(0x1068B)、<c>[4218..4219]=0</c>(原版栈残留)、
///   <c>[4220..4223]=req[4220..4223]</c>（旧实现尾 dword 丢 + 位移 −2）。
///   发送对象：<c>req[16..17]</c> 直接作**槽位索引**取连接（单台）；槽位无效不发。
/// </summary>
internal sealed class CNotifyServerBigRelayHandler : IDataHandler
{
    /// <summary>定向发送委托：按槽位索引找单台 GS（false = 槽位无效/发送失败）。</summary>
    internal delegate Task<bool> SendToSlotDelegate(byte[] frame, byte head, byte sub, ushort slot, CancellationToken cancellationToken);

    private readonly ServerLog _log;
    private readonly DataServerOptions _options;
    private readonly SendToSlotDelegate _send;

    public CNotifyServerBigRelayHandler(ServerLog log, DataServerOptions options, SendToSlotDelegate send)
    { _log = log; _options = options; _send = send; }

    public byte Head => 0xFD;
    public byte? SubHead => 0x21;
    public string Name => "CNotifyServerBigRelay(0xFD/21)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 4224) { _log.Warn($"[{Name}] too short ({req.Length} < 4224)"); return; }

        ushort targetSlot = BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(16, 2));
        var frame = new byte[4224];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), 4224);
        frame[5] = 0xF9; frame[6] = 0x21; frame[8] = 0xFD;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(12, 4), BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(12, 4)));
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(16, 2), BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(18, 2)));
        Array.Copy(req, 20, frame, 18, 0x1068);          // [18..4217] = req[20..4219]
        // [4218..4219] 原版栈残留 ⇒ 置 0（合规）；[4220..4223] = req 尾 dword（旧实现丢失）。
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4220, 4), BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(4220, 4)));

        bool sent = await _send(frame, 0xFD, 0x21, targetSlot, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] relay 4224B → slot={targetSlot} sent={sent}");
    }
}

/// <summary>
/// 0x17/0x34 敏感名内存 map 写删（sub_140059D30）。**无 SQL、纯内存**。
///   flag=req[10]：0 → 插入 key=req[11..]（插入带 GetTickCount 时间戳 + i32@32）；
///   非 0 → 删除 key。**恒回包 20B**（常量 1507380 = 0x00170034 → [6]=0x34 同码）：
///   [10]=flag，[12..15]=req[28..31](i32)，[16..19]=req[32..35](i32)。
///   重写版以进程内 ConcurrentDictionary 承载（敏感名字单，BanChat/BanPost 内存伴生）。
/// </summary>
internal sealed class CBadNameMapHandler : IDataHandler
{
    internal static readonly ConcurrentDictionary<string, (int Param, long Tick)> BadNameMap = new(StringComparer.OrdinalIgnoreCase);

    private readonly ServerLog _log;
    private readonly DataServerOptions _options;

    public CBadNameMapHandler(ServerLog log, DataServerOptions options)
    { _log = log; _options = options; }

    public byte Head => 0x17;
    public byte? SubHead => 0x34;
    public string Name => "CBadNameMap(0x17/34)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 36) { _log.Warn($"[{Name}] too short ({req.Length} < 36)"); return; }

        byte flag = req[10];
        string key = CharacterCore.ReadStr(req, 11, 22);
        int param1 = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(28, 4));
        int param2 = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(32, 4));

        if (flag == 0)
        {
            BadNameMap[key] = (param2, Environment.TickCount64);
            _log.Info($"[{Name}] insert key={key} p1={param1} p2={param2}");
        }
        else
        {
            BadNameMap.TryRemove(key, out _);
            _log.Info($"[{Name}] remove key={key}");
        }

        var payload = new byte[10];
        payload[0] = flag;
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(2, 4), param1);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(6, 4), param2);
        await connection.SendFrameAsync(0x17, 0x34, payload, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] → 0x17/34 20B");
    }
}

/// <summary>
/// 0x18/0x33 商城库存删除（内联 case）。DELETE FROM CashShopInventory WHERE BaseItemCode=%d(dword@36)。
/// **不回包**（goto LABEL_182 清理路径）。
/// </summary>
internal sealed class CCashShopInvDeleteHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CCashShopInvDeleteHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public byte Head => 0x18;
    public byte? SubHead => 0x33;
    public string Name => "CCashShopInvDelete(0x18/33)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 40) { _log.Warn($"[{Name}] too short ({req.Length} < 40)"); return; }

        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "DELETE FROM CashShopInventory WHERE BaseItemCode=?";
            cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.Int) { Value = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(36, 4)) });
            int n = await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] deleted {n} row(s), no reply");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}

/// <summary>
/// 0x0A 名字合法性校验回显（case 0x0A，44 行）。**无 SQL**。恒回包 48B（常量 655360 = 0x000A0000 → [6]=0x00、[8]=0x0A 同码）。
///   请求: [10..11]=UserIndex 回显，[12..19]、[24..39] 回显，[32..42]=名字(11B)。
///   校验: 任一字节 ≤0x27 且位图 0x8500000000 命中（bit32/34/39 = 空格/双引号/单引号）→ result=1；
///         否则扫 BadSyntax 屏蔽表（原版本部署为空表）→ 命中 result=1；通过 result=0。
///   回包: 整帧 48B —— [0..9] 头、[10..42] 请求回显、[43]=result（原版 `sub_1400772F0(conn,_80,48)`）。
/// </summary>
internal sealed class CCheckTextSyntaxHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly DataServerOptions _options;

    public CCheckTextSyntaxHandler(ServerLog log, DataServerOptions options)
    { _log = log; _options = options; }

    public byte Head => 0x0A;
    public byte? SubHead => null;
    public string Name => "CCheckTextSyntax(0x0A)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 43) { _log.Warn($"[{Name}] too short ({req.Length} < 43)"); return; }

        var frame = new byte[48];
        Array.Copy(req, 10, frame, 10, Math.Min(33, req.Length - 10));   // [10..42] 回显（UserIndex + 各回显字段 + 名字）
        string name = CharacterCore.ReadStr(req, 32, 11);
        // 原版分发器 `case 0xA` 的位图门扫**定宽 11 字节裸槽**（while 跑满 11 次，不在 NUL 收口），
        // 其后 BadSyntax 子串表用 strstr、ASCII 白名单按 NUL 截断后的名字判 —— 两种宽度不可互换。
        bool bad = CharacterCore.HasForbiddenNameSlotByte(req.AsSpan(32, 11))
                   || CRenameHandler.IsBlockedByList(name)
                   || (!_options.EnableSymbolsOnName && !CharacterCore.IsAsciiAlnumName(name));
        frame[43] = bad ? (byte)1 : (byte)0;
        // ⚠ 这里的数组是**整帧**布局（[0..9] 头 + [10..42] 回显 + [43] 结果），必须走
        //   `SendFrameAsDevsAsync`（原地盖头、发 frame.Length 字节）。原版 `case 0xA` 是
        //   `sub_1400772F0(conn, _80, 48)` ⇒ 整帧 48B、结果在 [43]。
        //   ★ 2026-11-02 修：旧代码走 `SendFrameAsync(0x0A, 0x00, frame)`，而那个重载会**自己再拼
        //     10 字节头并把数组当 payload** ⇒ 上线变成 58B 双头帧，回显落在 [20..52]、结果落在 [53]，
        //     整帧比原版多 10 字节且每个业务字段都错位 10。`BuildFrame` 类站点用的是 payload 基址
        //     （`payload 基 = 帧[10]`），本件不是，所以只有这一处中招。
        await connection.SendFrameAsDevsAsync(frame, 0x0A, 0x00, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] name={name} result={frame[43]} → 0x0A 48B");
    }
}

/// <summary>
/// 0x72 离线数据 map 查询（case 0x72，_disp L3705-3766）。**无 SQL、纯内存**。
///   <para>★ <b>2026-10-24（F 轮 P1-3）按 case 0x72 体逐字节订正</b>（旧实现四处不等：
///   帧甲 sub 误 0x20、帧甲走 SendFrameAsync 载荷语义整体 +10、帧甲回显偏移错、帧乙广播）：</para>
///   key = req[43..] 起 C 字符串（sub_14001B2C0 小写化查找，本侧 OrdinalIgnoreCase 等价；
///   map 值 40B —— 与 0x70 写侧 CLoginNotifyHandler.OfflineMapInsert 布局一致：
///   Name[0..10]/Account[11..21]/req[24..31]@[24..31]/userIndex@[32..33]/ServerCode@[34..35]）：
///   miss → 只回**帧甲** 120B（常量 7471104 = 0x00720000 → 回帧 sub=0x00、head=0x72）：
///     [10..22]=req[10..22]（[23] 原版未写）· [24..42]=req[24..42] · [43]=0 · [44..114]=req[43..113]；
///   hit  → 帧甲 [43]=1，另发**帧乙** 120B（常量 7536640 = 0x0073**00**00 → [6]=0x00、[8]=0x73；
///     ★旧注写成的 0x00730020 是算错的：0x73<<16=7536640，全库 6445 个函数体里根本没有 7536672/0x00730020）：
///     [10..11]=值[32..33](userIndex) · [12..22]=值[11..21](Account) · [24..31]=值[24..31] ·
///     [32..42]=值[0..10](Name) · [43..53]=req[32..42] · [54..113]=req[54..113]（[23]/[114..119] 原版未写→0）；
///     帧乙按 ServerCode==值[34..35] **定向单 GS**（原版遍历 20 槽 `WORD2(conn[7])==_80[34..35]`，
///     找不到**不发**）；委托未注入（null）时退回广播并记日志。
///   ★ **发送顺序**：原版 L3743-3758 先定向发帧乙、L3766 才发帧甲（本侧 2026-10-30 同序对齐）。
///   ★ **帧乙 sub = 0x00（2026-10-30 三处同批改值收口）**：原版那条常量是 7536640 = 0x00730000 ⇒ `[6]=0x00`。
///     旧实现三处（DS 发送点 / GS `GameServerHost.Whisper.cs` 入站门 / `Common/CrossServer.Tests/GsFollowup.cs`
///     构造帧）沿用了换算错位的 `0x20`，属同批共用错值；单改任一侧会当场断离线私语投递。
///     见 文档/跨服联动缺陷台账_2026-10-26.md §13.8。
///   ⚠ 0x71/0x72 共用 map（qword_1400B23A8）；重写版承接 COfflineDataMapHandler.OfflineMap。
/// </summary>
internal sealed class COfflineDataQueryHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly DataServerOptions _options;
    private readonly CSiegeBroadcastDelegate _broadcast;
    private readonly CNotifyServerRelayHandler.SendToServerCodeDelegate? _sendToServerCode;

    public COfflineDataQueryHandler(ServerLog log, DataServerOptions options, CSiegeBroadcastDelegate broadcast,
        CNotifyServerRelayHandler.SendToServerCodeDelegate? sendToServerCode = null)
    { _log = log; _options = options; _broadcast = broadcast; _sendToServerCode = sendToServerCode; }

    public byte Head => 0x72;
    public byte? SubHead => null;
    public string Name => "COfflineDataQuery(0x72)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 97) { _log.Warn($"[{Name}] too short ({req.Length} < 97)"); return; }

        string key = CharacterCore.ReadStr(req, 43, Math.Max(0, req.Length - 43));

        // 40B 记录布局（0x70 写侧 OfflineMapInsert）：读 [32..35] 至少需 36B
        bool hit = COfflineDataMapHandler.OfflineMap.TryGetValue(key, out var value)
                   && value is not null && value.Length >= 36;

        // ── 帧甲：120B 回显应答，回请求方 GS（原版 _8P：[0]=0x38 [1..4]=120 [5]=0xF9 [6..9]=0x00720000）
        var frameA = new byte[120];
        Array.Copy(req, 10, frameA, 10, Math.Min(13, Math.Max(0, req.Length - 10)));   // [10..22]=req[10..22]（[23] 原版未写）
        Array.Copy(req, 24, frameA, 24, Math.Min(19, Math.Max(0, req.Length - 24)));   // [24..42]=req[24..42]
        frameA[43] = hit ? (byte)1 : (byte)0;                                          // 命中旗标@[43]
        Array.Copy(req, 43, frameA, 44, Math.Min(71, Math.Max(0, req.Length - 43)));   // [44..114]=req[43..113]

        if (hit && value is not null)
        {
            // ── 帧乙：120B GS 通知帧（原版 v558：[6..9]=0x00730000 ⇒ sub=0x00、head=0x73）
            var frameB = new byte[120];
            ushort targetServerCode = BinaryPrimitives.ReadUInt16LittleEndian(value.AsSpan(34, 2));   // 目标 = 记录[34..35]
            BinaryPrimitives.WriteUInt16LittleEndian(frameB.AsSpan(10, 2), BinaryPrimitives.ReadUInt16LittleEndian(value.AsSpan(32, 2)));  // [10..11]=值[32..33]
            Array.Copy(value, 11, frameB, 12, Math.Min(11, value.Length - 11));    // [12..22]=值[11..21](Account)
            Array.Copy(value, 24, frameB, 24, Math.Min(8, value.Length - 24));     // [24..31]=值[24..31]
            Array.Copy(value, 0, frameB, 32, Math.Min(11, value.Length));          // [32..42]=值[0..10](Name)
            Array.Copy(req, 32, frameB, 43, Math.Min(11, Math.Max(0, req.Length - 32)));   // [43..53]=req[32..42]
            Array.Copy(req, 54, frameB, 54, Math.Min(60, Math.Max(0, req.Length - 54)));   // [54..113]=req[54..113]

            // 原版顺序：先定向帧乙（L3758），后回帧甲（L3766）。
            if (_sendToServerCode is not null)
            {
                bool sent = await _sendToServerCode(frameB, 0x73, 0x00, targetServerCode, cancellationToken).ConfigureAwait(false);
                _log.Info($"[{Name}] key={key} hit → frameB 0x73/00 120B → ServerCode={targetServerCode} sent={sent}（原版找不到槽位不发）+ frameA 0x72/00 120B");
            }
            else
            {
                await _broadcast(frameB, 0x73, 0x00, cancellationToken).ConfigureAwait(false);
                _log.Info($"[{Name}] key={key} hit → frameB 0x73/00 120B 广播（定向委托未注入，退回广播）+ frameA 0x72/00 120B");
            }
        }
        else
        {
            _log.Info($"[{Name}] key={key} miss → frameA 0x72/00 120B only");
        }

        await connection.SendFrameAsDevsAsync(frameA, 0x72, 0x00, cancellationToken).ConfigureAwait(false);   // ★回帧 sub=0x00（原版常量 0x00720000）
    }
}
