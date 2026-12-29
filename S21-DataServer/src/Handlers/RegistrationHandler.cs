using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// 注册处理(实装 2026-09-05 DEVS 格式;09-06 补 ACK ItemCount 与注册后推送三连帧;
/// 2026-09-25 按代码审查订正 DEVS 字段布局)。
///
/// <para><b>DEVS 注册字段布局</b>（原版 <c>sub_14001F010</c> 一手伪码 + 实测抓包双证）：</para>
/// <code>
/// [0]=0x38 [1..4]=len(LE) [5]=F9 [6]=sub [8]=head=0x00
/// [12..13] u16 Port        （实测 55901 = GS 监听口）
/// [14..63] Name            （GBK；原版 strcpy_s(..., 0x32, a1+14) ⇒ 上限 50B；实测 "神罚一区"）
/// [64..65] u16 ServerCode  （实测 20）
/// [66..67] u16 Extra       （实测 0）
/// </code>
/// <para>原版日志格式 <c>"[ServerManager][%d] ServerInfo (%s) (%d) (%d) (%d)"</c>
/// 依次打 name / Port / ServerCode / Extra。</para>
///
/// <para><b>原版 sub_14001F010 行为</b>：SELECT GameServerInfo.ItemCount(Number=0,缺行补 INSERT)
/// → 记 ServerInfo → 回 16B ACK([12..15]=ItemCount)
/// → 推 0xF2(112B MSC 周任务) / 0xF3(32B IG 周信息) / 0x90(40B BattlePass)。</para>
///
/// <para><b>⚠ 2026-10-25（P2-1 取证）</b>：注册链**只有**上述 4 个发送动作。
/// 文档 24 §五 P2-1 所称「注册后另发 0x05/01(32B)+0xF8/3A(112B)」经一手伪码推翻 ——
/// 前者属 0x05/0x00 开仓应答（<see cref="WarehouseHandler"/>），后者属 0xF8/0x38 胜方战盟广播
/// （<see cref="CArcaWinGuildInsertHandler"/>），均**不得**在此接线。
/// 证据清单见 <see cref="RegistrationPushFrames"/> 的「P2-1 取证结论」段。</para>
/// </summary>
internal sealed class RegistrationHandler : IDataHandler
{
    public byte Head => 0x00;
    public byte? SubHead => null;
    public string Name => "Registration(DEVS 0x00)";

    private readonly ConcurrentDictionary<int, GameServerEntry> _servers;
    private readonly GameServerSlotTable _slots;
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;
    private readonly BattlePassSchedule _battlePass;
    /// <summary>周状态首拍门（<see cref="WeeklyRollLoops.EnsureInitAsync"/>）；null = 不等待（台架/旧装配）。</summary>
    private readonly Func<Task>? _ensureWeeklyInit;

    public RegistrationHandler(ConcurrentDictionary<int, GameServerEntry> servers, GameServerSlotTable slots,
                               ServerLog log, IDbConnectionFactory db,
                               DataServerOptions options, BattlePassSchedule battlePass,
                               Func<Task>? ensureWeeklyInit = null)
    {
        _servers = servers;
        _slots = slots;
        _log = log;
        _db = db;
        _options = options;
        _battlePass = battlePass;
        _ensureWeeklyInit = ensureWeeklyInit;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        byte[] rb = packet.ToArray();
        bool isDevs = rb.Length >= 68 && rb[0] == 0x38;
        if (isDevs)
        {
            GbkInit.Ensure();
            (ushort port, string name, ushort serverCode, ushort extra) = ParseDevsRegistration(rb);

            // 20 槽注册表（P1-5，2026-10-24）：原版 sub_1400291A0 —— 上限 20、死槽 10s 顶替、
            // 满槽拒连（"User connection refused due to no slot available"）后断开。
            if (!_slots.TryAdd(connection.Id, name, serverCode, out int slot))
            {
                _log.Warn($"[ServerManager] User connection refused due to no slot available ({connection.RemoteEndPoint})");
                connection.Client.Dispose();
                return;
            }
            _log.Info($"[ServerManager][{slot}] AddServer ({name})");
            _log.Info($"[OK] Refresh connection successfully [IP:{connection.RemoteAddress}][uID:{connection.Id}] [ServerIndex:{slot}]");

            _servers[connection.Id] = new GameServerEntry(connection.Id, (byte)slot, port, name, serverCode, extra);
            _log.Info($"[ServerManager][{connection.Id}] ServerInfo ({name}) ({port}) ({serverCode}) ({extra})");
            // 原版回 16B: 38 10 00 00 00 F9 00 00 00 01 00 <slot垃圾> <ItemCount i32>;[11] 为原版未初始化栈字节,保持 0
            int itemCount = _options.CaptureOnly ? 0 : await RegistrationPushFrames.ReadItemCountAsync(_db, cancellationToken).ConfigureAwait(false);
            var ack = new byte[16];
            ack[0] = 0x38; ack[1] = 16; ack[5] = 0xF9; ack[10] = 1;
            BinaryPrimitives.WriteInt32LittleEndian(ack.AsSpan(12, 4), itemCount);
            await connection.SendFrameAsDevsAsync(ack, 0x00, 0x00, cancellationToken).ConfigureAwait(false);
            _log.Info($"[ServerManager][{connection.Id}] DEVS ACK sent (16 bytes, ItemCount={itemCount})");
            // 注册后三连推送（P1-6，2026-10-24 解禁；P2-4 于 2026-10-25 重构为「先产序列、再按序写流」）：
            // 原版 sub_14001F010 无条件发 0xF2/0xF3/0x90（伪码 :110-130），不受 capture 门约束 ——
            // 默认交付态 GS 也要拿到周任务/守护/BattlePass 状态。顺序不可换：GS 侧按此序建立三块周状态。
            // 推送失败**不得**中断注册（槽已入表、ACK 已发出），只 WARN 后继续。
            //
            // ⚠ 2026-10-25 P2-1 复核：文档所称「注册后另两记主动推送 0x05/01(32B)+0xF8/3A(112B)」
            //   经一手伪码推翻 —— 前者是 0x05/0x00 开仓应答（WarehouseHandler），后者是 0xF8/0x38
            //   胜方战盟广播（CArcaBattleF8Handlers），**都不属于注册链**，故此处不接。
            //   证据清单见 RegistrationPushFrames.cs 的「P2-1 取证结论」段。
            try
            {
                // 冷启动首拍门（2026-10-31）：空库首启时两张周表还没有行，直接产帧会落到
                // RegistrationPushFrames 的 (0,-1)/(0,1) 兜底 —— 原版读的是调度器已经维护好的进程内
                // 全局，没有这个窗口。这里先等首拍落库（幂等单飞；CaptureOnly 下立即完成）再读表。
                if (_ensureWeeklyInit is not null)
                {
                    await _ensureWeeklyInit().ConfigureAwait(false);
                }
                (List<byte[]> frames, BattlePassState bp) = await RegistrationPushFrames
                    .BuildPushSequenceAsync(_db, _log, _battlePass, cancellationToken).ConfigureAwait(false);
                await RegistrationPushFrames.WriteSequenceAsync(connection, frames, cancellationToken).ConfigureAwait(false);
                _log.Info($"[PushFrames][{connection.Id}] 0xF2/00({frames[0].Length}B)+0xF3/00({frames[1].Length}B)+" +
                          $"0x90/02({frames[2].Length}B) sent (BattlePass id={bp.Id} start={bp.StartDate} " +
                          $"end={bp.EndDate} event={bp.EventNumber} scheduleEntries={_battlePass.EntryCount}" +
                          $"{(_battlePass.LoadError is null ? "" : $" loadError={_battlePass.LoadError}")})");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.Warn($"[ServerManager][{connection.Id}] registration push frames failed (registration kept): {ex.Message}");
            }
            return;
        }

        if (!DataProtocol.TryParseRegistration(rb, out var reg))
        {
            _log.Warn($"[ServerManager][{connection.Id}] malformed registration");
            return;
        }

        if (!_slots.TryAdd(connection.Id, reg.Name, reg.ServerCode, out int slot1))
        {
            _log.Warn($"[ServerManager] User connection refused due to no slot available ({connection.RemoteEndPoint})");
            connection.Client.Dispose();
            return;
        }
        _servers[connection.Id] = new GameServerEntry(connection.Id, (byte)slot1, reg.Port, reg.Name, reg.ServerCode, reg.Extra);
        _log.Info($"[ServerManager][{connection.Id}] ServerInfo ({reg.Name}) ({reg.Port}) ({reg.ServerCode}) ({reg.Extra})");
        try
        {
            // 旧季 C1 注册应答（S12 DSprotocol.cpp:1347-1363 · S13 DataServerProtocol.cpp:785-810）：
            // 不回显请求，而是新帧 SDHP_RESULT / SDHP_SERVER_INFO_SEND =
            //   PBMSG_HEAD 3B(C1 08 00) + result 1B(=1) + DWORD ItemCount(LE) ⇒ 8B。
            // S12 源码注释即带真实抓包 c1 08 00 01 bb 0b 00 00（ItemCount=3003）。
            // C1 路径不推 F2/F3/90（那三帧是 S21 DEVS 注册链的行为）。
            int itemCount = _options.CaptureOnly
                ? 0
                : await RegistrationPushFrames.ReadItemCountAsync(_db, cancellationToken).ConfigureAwait(false);
            var ack = new byte[8];
            ack[0] = 0xC1; ack[1] = 8; ack[2] = 0x00; ack[3] = 0x01;
            BinaryPrimitives.WriteUInt32LittleEndian(ack.AsSpan(4, 4), unchecked((uint)itemCount));
            await connection.SendRawAsync(ack, cancellationToken).ConfigureAwait(false);
            _log.Info($"[ServerManager][{connection.Id}] legacy C1 ACK sent (8 bytes, ItemCount={itemCount})");
        }
        catch (Exception ex)
        {
            _log.Warn($"[ServerManager][{connection.Id}] ACK send failed: {ex.Message}");
        }
    }

    /// <summary>
    /// 解析 DEVS 注册帧的四个业务字段。原版 <c>sub_14001F010</c> 逐个读：
    /// <c>v11=*(u16*)(a1+12)</c>（Port）· <c>strcpy_s(..., 0x32, a1+14)</c>（Name，上限 50B）·
    /// <c>v10=*(u16*)(a1+64)</c>（ServerCode）· <c>v9=*(u16*)(a1+66)</c>（Extra）。
    /// 实测抓包佐证：<c>55901 / "神罚一区" / 20 / 0</c>。
    /// ⚠ 旧实现只读 [14..24) 10 字节名字、并把 [64..67] 当一个 i32 切位 —— 长名截断、三字段合并。
    /// </summary>
    internal static (ushort Port, string Name, ushort ServerCode, ushort Extra) ParseDevsRegistration(byte[] rb)
    {
        ushort port = BinaryPrimitives.ReadUInt16LittleEndian(rb.AsSpan(12, 2));
        string name = ReadDevsName(rb);
        ushort serverCode = BinaryPrimitives.ReadUInt16LittleEndian(rb.AsSpan(64, 2));
        ushort extra = BinaryPrimitives.ReadUInt16LittleEndian(rb.AsSpan(66, 2));
        return (port, name, serverCode, extra);
    }

    /// <summary>
    /// 读 DEVS 注册名（帧 [14..64)，上限 50 字节，遇 NUL 截断）。
    /// 原版 <c>strcpy_s((char*)&amp;qword_142E71C30[15*v2+1], 0x32u, (const char*)(a1+14))</c>
    /// —— 上限 0x32=50，正是 <see cref="DataProtocol.ServerNameLength"/>。
    /// ⚠ 旧实现只扫 [14..24) 10 字节，长度 ≥11 的名字会被硬截断（实测名 "神罚一区" 8B 侥幸未触发）。
    /// </summary>
    internal static string ReadDevsName(byte[] rb)
    {
        const int start = 14;
        int limit = Math.Min(start + DataProtocol.ServerNameLength, rb.Length);
        int end = start;
        while (end < limit && rb[end] != 0) end++;
        return end == start ? string.Empty : Encoding.GetEncoding("GBK").GetString(rb, start, end - start);
    }
}


/// <summary>GBK 编码一次注册(.NET Core 默认无代码页)。</summary>
internal static class GbkInit
{
    public static bool Registered;
    public static void Ensure()
    {
        if (Registered) return;
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Registered = true;
    }
}
