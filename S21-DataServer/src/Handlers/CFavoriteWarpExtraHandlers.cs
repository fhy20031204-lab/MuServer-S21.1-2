using System.Buffers.Binary;

namespace MuServer.DataServer.Handlers;

/// <summary>20 槽广播委托（由 DataServerHost 注入，对应 BroadcastDevsFrameAsync）。</summary>
internal delegate Task BroadcastDevsDelegate(byte[] frame, byte head, byte sub, CancellationToken cancellationToken);

/// <summary>
/// 0xF0 缺失三支（2026-10-24 F 轮 P1-7 收口）：原版主分发器 case 0xF0（<c>.ida-mcp/_disp_1400296e0.c</c>）
/// 除 0x00 读 / 0x01 写外还有三条通知支，主侧此前未注册（落 Census 兜底）。帧头常量三连：
/// 15728688=0x00F00030 / 15728689=0x00F00031 / 15728690=0x00F00032。
/// 原版用 <c>strcpy(_80,"80")/"8,"</code> 编码帧长（'0'=0x30=48、','=0x2C=44）——回帧 [1..4] 即长度。
/// </summary>

/// <summary>
/// 0xF0/0x30 —— 14B 广播（0x00F00030）：[10..13]=req[10..13]，遍历 20 槽广播（原版 L5303-5316）。
/// </summary>
internal sealed class CFavoriteWarpMulticastHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly DataServerOptions _options;
    private readonly BroadcastDevsDelegate _broadcast;

    public CFavoriteWarpMulticastHandler(ServerLog log, DataServerOptions options, BroadcastDevsDelegate broadcast)
    { _log = log; _options = options; _broadcast = broadcast; }

    public byte Head => 0xF0;
    public byte? SubHead => 0x30;
    public string Name => "CFavoriteWarpMulticast(0xF0/30)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 14) { _log.Warn($"[{Name}] too short ({req.Length} < 14)"); return; }
        var frame = new byte[14];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), 14);
        frame[5] = 0xF9;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(6, 4), 0x00F00030);
        Array.Copy(req, 10, frame, 10, 4);                       // [10..13]=req[10..13]
        await _broadcast(frame, 0xF0, 0x30, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] 14B broadcast sent (conn={connection.Id})");
    }
}

/// <summary>
/// 0xF0/0x31 —— 48B 广播（0x00F00031，原版 L5270-5300）：
/// [12..15]=req[12..15]、[16..19]=发送方槽号（原版 a1+536，宿主反查）、[20..27]=req[16..23]、
/// [27..30]=req[23..26]（重叠拷贝）、[31..38]=req[27..34]、[38..41]=req[34..37]、
/// [42]=req[38]、[44..45]=req[40..41]；[3..4]/[10..11]=0。
/// </summary>
internal sealed class CFavoriteWarpNotifyHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly DataServerOptions _options;
    private readonly BroadcastDevsDelegate _broadcast;
    private readonly Func<int, int?> _slotOfConnection;

    public CFavoriteWarpNotifyHandler(ServerLog log, DataServerOptions options, BroadcastDevsDelegate broadcast,
                                      Func<int, int?> slotOfConnection)
    { _log = log; _options = options; _broadcast = broadcast; _slotOfConnection = slotOfConnection; }

    public byte Head => 0xF0;
    public byte? SubHead => 0x31;
    public string Name => "CFavoriteWarpNotify(0xF0/31)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 42) { _log.Warn($"[{Name}] too short ({req.Length} < 42)"); return; }
        var frame = new byte[48];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), 48);
        frame[5] = 0xF9;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(6, 4), 0x00F00031);
        Array.Copy(req, 12, frame, 12, 4);                       // [12..15]=req[12..15]
        int senderSlot = _slotOfConnection(connection.Id) ?? 0;  // 原版 a1+536 = 本连接槽号
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(16, 4), senderSlot);
        Array.Copy(req, 16, frame, 20, 8);                       // [20..27]=req[16..23]
        Array.Copy(req, 23, frame, 27, 4);                       // [27..30]=req[23..26]（原版重叠拷贝区）
        Array.Copy(req, 27, frame, 31, 8);                       // [31..38]=req[27..34]
        Array.Copy(req, 34, frame, 38, 4);                       // [38..41]=req[34..37]
        frame[42] = req[38];                                     // [42]=req[38]
        Array.Copy(req, 40, frame, 44, 2);                       // [44..45]=req[40..41]
        await _broadcast(frame, 0xF0, 0x31, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] 48B broadcast sent (conn={connection.Id} slot={senderSlot})");
    }
}

/// <summary>
/// 0xF0/0x32 —— 44B 定向（0x00F00032，原版 L5251-5269）：
/// [12..15]=req[12..15]、[16..23]=req[20..27]、[23..26]=req[27..30]（重叠拷贝）、
/// [27..34]=req[31..38]、[34..37]=req[38..41]、[38..39]=req[42..43]、[40]=req[44]；
/// 发送对象 = 槽号 req[16..19]（原版 <c>qword_142E71C30[15*slot]</c>），槽无效则不发。
/// </summary>
internal sealed class CFavoriteWarpDirectedHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly DataServerOptions _options;
    private readonly SendToSlotDelegate _sendToSlot;

    public delegate Task<bool> SendToSlotDelegate(byte[] frame, byte head, byte sub, ushort slot, CancellationToken ct);

    public CFavoriteWarpDirectedHandler(ServerLog log, DataServerOptions options, SendToSlotDelegate sendToSlot)
    { _log = log; _options = options; _sendToSlot = sendToSlot; }

    public byte Head => 0xF0;
    public byte? SubHead => 0x32;
    public string Name => "CFavoriteWarpDirected(0xF0/32)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 45) { _log.Warn($"[{Name}] too short ({req.Length} < 45)"); return; }
        var frame = new byte[44];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), 44);
        frame[5] = 0xF9;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(6, 4), 0x00F00032);
        Array.Copy(req, 12, frame, 12, 4);                       // [12..15]=req[12..15]
        Array.Copy(req, 20, frame, 16, 8);                       // [16..23]=req[20..27]
        Array.Copy(req, 27, frame, 23, 4);                       // [23..26]=req[27..30]（原版重叠拷贝区）
        Array.Copy(req, 31, frame, 27, 8);                       // [27..34]=req[31..38]
        Array.Copy(req, 38, frame, 34, 4);                       // [34..37]=req[38..41]
        Array.Copy(req, 42, frame, 38, 2);                       // [38..39]=req[42..43]
        frame[40] = req[44];                                     // [40]=req[44]
        int slot = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(16, 4));
        if (slot < 0 || slot > ushort.MaxValue) { _log.Warn($"[{Name}] invalid slot {slot}, drop"); return; }
        bool sent = await _sendToSlot(frame, 0xF0, 0x32, (ushort)slot, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] 44B directed slot={slot} sent={sent} (conn={connection.Id})");
    }
}
