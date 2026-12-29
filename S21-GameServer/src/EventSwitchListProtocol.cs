using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// ★ <c>GameServerInfo - Event.dat</c> / <c>- Common.dat</c> 里那批「活动开关」的<b>生产消费者</b>：
/// 把开着的开关逐个推成客户端帧 <c>C1 08 A7 36 ⟨类型⟩ 00 00 00</c>。
///
/// <para><b>一手出处</b>：<c>sub_14035C4C0</c>（<c>shard_014.json</c> 键 <c>0x14035c4c0</c>，
/// 源文件名直证 = <c>CEventInventory::DGEventInventoryRecv</c>），被 DG 分发器
/// <c>sub_1403423F0</c>（同 shard，<c>DGSNSDataRecv</c>）的 <c>case 0x26</c> 调用：</p>
/// <code>
/// case 0x26:
///   if ( !*(_BYTE *)(frame + 6) )          // DEVS 封套的 [6]（本仓 Header.SubHead）必须为 0
///     sub_14035C4C0(frame, frame);
///   return;
/// </code>
///
/// <para><b>身份五重门</b>（<c>sub_14035C4C0</c> L52-58，逐条照抄，不宽松化）：</para>
/// <list type="number">
/// <item><c>u16 [10] &lt; 0x6590</c>（对象槽号上界 26000）。</item>
/// <item>该槽位的 gObj 存在，且 <c>v4[6] != 0</c>（dword 6 = 字节 <c>+24</c>：该槽「已占用」标记）。</item>
/// <item>封套 <c>[12] != 0</c>（账号名首字节非 0 —— 空名不放行）。</item>
/// <item><c>strcmp(gObj + 131 dword（= 字节 +524）, 封套 [12]) == 0</c>（账号名必须与对象上存的一致）。</item>
/// <item>对象的 socket（dword 1 = 字节 <c>+8</c>，i64）<c>!= -1</c>，且封套 <c>[24]</c> 的 i64
///   要么等于 <c>-2</c>（通配），要么与该 socket 全等。</item>
/// </list>
/// <para>任一条不过 ⇒ 原版打 <c>[DGEventInventoryRecv] Invalid Account [%d](%s)(%I64d)</c>
/// 并 <c>closesocket</c> 掉这个连接（<c>CloseClient</c>，源名 + 行号 1226）。
/// ★ 本仓<strong>不在这里断客户端连接</strong>：DS 侧回帧没有「谁该被踢」的权威语义，
/// 误踢是现网事故；这里落 <see cref="RejectedFrames"/> 计数 + Warn，行为差异登记在总账。</para>
///
/// <para><b>一次性</b>：<c>if ( !v4[321] ) { v4[321] = 1; … }</c> —— dword <c>321</c> = 字节
/// <c>+1284</c> 那个「本会话已经推过」的标记。本仓把它挂在 <see cref="ClientSession"/> 上
/// （会话对象随连接销毁 ⇒ 与原生 per-gObj 标记同生命周期），<b>不</b>去写裸对象偏移。</para>
///
/// <para><b>主开关串起来的链</b>（这是最容易抄错的地方）：</para>
/// <code>
/// v27 = dword_1444D4A7C;                                  // Common.dat EventInventorySwitch
/// if ( dword_1444D4A7C ) { send(0x00); v27 = dword_1444D4A7C; }
/// if ( dword_1444D4AAC && v27 ) { send(0x08); … }         // 之后每一支都再 && v27
/// </code>
/// ⇒ 主开关为 0 时<b>一帧都不发</b>（连它自己那帧 0x00 也不发）；
/// 主开关非 0 时按表序逐个 <c>if (自己的槽 != 0) send(类型)</c>。
/// 十三支全是「非零即真」形状，<b>没有</b>一个是 <c>== 1</c>。</para>
///
/// <para><b>十三支全表</b>（顺序 = <c>sub_14035C4C0</c> 里的出现次序，<b>不是</b>类型号序也不是槽号序；
/// 类型号是从每支那个 8 字节常量的小端第 5 字节直读的字面量）：</para>
/// <code>
/// 槽     键                          表        类型  常量
/// 15715  EventInventorySwitch        Common    0x00  916916417
/// 15727  BombHuntSwitch              Common    0x08  0x836A708C1
/// 15726  JewelBingoSwitch            Common    0x09  0x936A708C1
/// 15728  BallsAndCowsSwitch          Common    0x0B  0xB36A708C1
/// 15738  MapleLeafSwitch             Event     0x13  0x1336A708C1
/// 15739  20THAnniversarySwitch       Event     0x15  0x1536A708C1
/// 15740  MonsterEggSwitch            Event     0x02  0x236A708C1
/// 15741  LunarNewYearSwitch          Event     0x04  0x436A708C1
/// 15742  MerryChristmasSwitch        Event     0x05  0x536A708C1
/// 15743  NewYearSwitch               Event     0x06  0x636A708C1
/// 15744  CherryBlossomSwitch         Event     0x0A  0xA36A708C1
/// 15745  ChickenSwitch               Event     0x0C  0xC36A708C1
/// 15746  BlessingBoxSwitch           Event     0x16  0x1636A708C1
/// </code>
/// <para>★ 槽号→全局的线性映射已用 <c>EventInfoTable</c> 反查钉死：
/// <c>addr = 0x1444D4AD8 + (slot - 15738) * 4</c>（血堡 <c>15857 → dword_1444D4CB4</c>、
/// BossBattle <c>15945 → dword_1444D4E14</c> 两处交叉验证一致）；
/// 四支 Common 侧则由装载器 <c>sub_1444FB10</c> 的字节偏移反查
/// （<c>a1+62860 → 15715</c>、<c>+62908 → 15727</c>、<c>+62904 → 15726</c>、<c>+62912 → 15728</c>）。</para>
///
/// <para><b>部署件现值</b>（本仓 <c>Data\</c>，与厂商两份逐字节全等，见两张表的类注）：
/// Common 侧四键<b>全 = 1</b>（<c>Common.dat:566/585/590/595</c>），Event 侧只有
/// <c>MapleLeafSwitch = 1</c> 与 <c>20THAnniversarySwitch = 1</c>（其余七个键为 0）。
/// ⇒ <b>原样部署时这套推送会发满 6 帧</b>：<c>00 08 09 0B 13 15</c>。
/// 这是本仓第一次让 <c>Event.dat</c> 的字节决定发给客户端什么。</para>
/// </summary>
internal static class EventSwitchListProtocol
{
    /// <summary>DG（DataServer→GameServer）方向的触发码 = <c>sub_1403423F0</c> 的 <c>case 0x26</c>。</summary>
    public const byte DgHeadEventInventory = 0x26;

    /// <summary>GC 帧的一级码（回给客户端）。</summary>
    public const byte GcCode = 0xA7;

    /// <summary>GC 帧的二级码。</summary>
    public const byte GcSub = 0x36;

    /// <summary>整帧长度 —— 原版 <c>sub_14048E280(…, &amp;v23, 8)</c> 的第三实参恒为 8。</summary>
    public const int FrameLength = 8;

    /// <summary>封套 <c>[6]</c>（本仓 <c>Header.SubHead</c>）必须为 0 才进这一支。</summary>
    public const int DgSubHeadOffset = 6;

    /// <summary>主开关所在槽（<c>Common.dat</c> 的 <c>EventInventorySwitch</c> = <c>dword_1444D4A7C</c>）。</summary>
    public const int MasterSlot = 15715;

    /// <summary>一条开关：槽号 + 键名 + 该发出去的类型号 + 伪码出处。</summary>
    internal readonly record struct Entry(int Slot, string Key, byte EventType, string Evidence);

    /// <summary>十三支全表，<b>顺序即原版发送顺序</b>（主开关在最前，它自己也是第一帧）。</summary>
    internal static readonly Entry[] Entries =
    [
        new(MasterSlot, "EventInventorySwitch", 0x00, "sub_14035C4C0 L112-119（唯一不带 && v27 的一支）"),
        new(15727, "BombHuntSwitch", 0x08, "sub_14035C4C0 L120-126"),
        new(15726, "JewelBingoSwitch", 0x09, "sub_14035C4C0 L127-133"),
        new(15728, "BallsAndCowsSwitch", 0x0B, "sub_14035C4C0 L134-140"),
        new(15738, "MapleLeafSwitch", 0x13, "sub_14035C4C0 L141-147"),
        new(15739, "20THAnniversarySwitch", 0x15, "sub_14035C4C0 L148-154"),
        new(15740, "MonsterEggSwitch", 0x02, "sub_14035C4C0 L155-161"),
        new(15741, "LunarNewYearSwitch", 0x04, "sub_14035C4C0 L162-168"),
        new(15742, "MerryChristmasSwitch", 0x05, "sub_14035C4C0 L169-175"),
        new(15743, "NewYearSwitch", 0x06, "sub_14035C4C0 L176-182"),
        new(15744, "CherryBlossomSwitch", 0x0A, "sub_14035C4C0 L183-189"),
        new(15745, "ChickenSwitch", 0x0C, "sub_14035C4C0 L190-196"),
        new(15746, "BlessingBoxSwitch", 0x16, "sub_14035C4C0 L197-205（最后一支）"),
    ];

    /// <summary>类型号 ↔ 槽号反查（台架用来自证「发出去的那一帧确实是这个键」）。</summary>
    internal static Entry? ByEventType(byte eventType)
    {
        foreach (Entry entry in Entries)
        {
            if (entry.EventType == eventType)
            {
                return entry;
            }
        }

        return null;
    }

    /// <summary>
    /// 建一帧：<c>C1 08 A7 36 ⟨类型⟩ 00 00 00</c>。
    /// <para>★ 逐字节 = 原版那个 8 字节常量的<strong>小端展开</strong>（如
    /// <c>0x1336A708C1 → C1 08 A7 36 13 00 00 00</c>），不是本仓排的版式。</para>
    /// </summary>
    internal static byte[] BuildFrame(byte eventType)
    {
        var frame = new byte[FrameLength];
        frame[0] = 0xC1;
        frame[1] = FrameLength;
        frame[2] = GcCode;
        frame[3] = GcSub;
        frame[4] = eventType;
        // [5..7] 原版常量里就是三个 0 字节 ⇒ 保留，不拿来塞计数或填充。
        return frame;
    }

    /// <summary>
    /// 按原版顺序算出「这一拍该发哪些帧」。<paramref name="readSlot"/> 由宿主提供
    /// （Common 侧四槽走 <see cref="GameServerConfig"/>，其余走 <see cref="EventInfoTable.Current"/>）。
    /// <para>主开关为 0 ⇒ 空表，<b>一帧都不发</b>，连主开关自己那帧 0x00 也不发。</para>
    /// </summary>
    internal static IReadOnlyList<byte[]> BuildEnabledFrames(Func<int, int> readSlot)
    {
        ArgumentNullException.ThrowIfNull(readSlot);
        var frames = new List<byte[]>();
        if (readSlot(MasterSlot) == 0)
        {
            return frames;
        }

        foreach (Entry entry in Entries)
        {
            // 十三支全是「非零即真」：不做 == 1 收紧，也不把负数当假。
            if (readSlot(entry.Slot) != 0)
            {
                frames.Add(BuildFrame(entry.EventType));
            }
        }

        return frames;
    }

    /// <summary>
    /// 校验 DG 封套的<b>身份</b>（五重门里的第 3/4/5 条：账号名非空、与对象一致、socket 对齐）。
    /// 第 1/2 条（槽号上界、槽位已占用）由 <see cref="GameServerHost"/> 的会话解析顺带完成。
    /// </summary>
    /// <returns>通过 ⇒ true；任何一条不过 ⇒ false 并给出可日志的原因。</returns>
    internal static bool TryValidateEnvelope(ReadOnlySpan<byte> frame, string sessionAccount,
        long sessionSocket, out string reason)
    {
        reason = string.Empty;
        if (frame.Length < CharacterOpsProtocol.DgOffsetHandle + 8)
        {
            reason = $"封套只有 {frame.Length}B，取不到 [12] 账号名或 [24] socket ⇒ 拒";
            return false;
        }

        if (frame[CharacterOpsProtocol.DgOffsetAccount] == 0)
        {
            reason = $"封套 [12] 账号名首字节为 0（空名）⇒ 拒（原版同判据）";
            return false;
        }

        string envelopeAccount = GameProtocol.ReadFixedString(
            frame.Slice(CharacterOpsProtocol.DgOffsetAccount, 11));
        if (!string.Equals(envelopeAccount, sessionAccount, StringComparison.Ordinal))
        {
            reason = $"封套账号 \"{envelopeAccount}\" ≠ 会话账号 \"{sessionAccount}\" ⇒ 拒"
                + "（原版 strcmp 不等直接走 Invalid Account）";
            return false;
        }

        long envelopeSocket = BinaryPrimitives.ReadInt64LittleEndian(
            frame[CharacterOpsProtocol.DgOffsetHandle..(CharacterOpsProtocol.DgOffsetHandle + 8)]);
        // 原版：-2 是通配（DS 不带句柄时放行），否则必须与对象的 socket 全等。
        if (envelopeSocket != -2 && envelopeSocket != sessionSocket)
        {
            reason = $"封套 socket={envelopeSocket} 既不是 -2 通配、也不等于会话 socket={sessionSocket} ⇒ 拒";
            return false;
        }

        return true;
    }

    /// <summary>身份门拒掉的请求数（可观测：不能把「拒了」洗成「没这码」）。</summary>
    internal static int RejectedFrames;

    /// <summary>真的推出去过的帧数（跨会话累计，供门与台架对账）。</summary>
    internal static int PushedFrames;

    /// <summary>主开关为 0 而被整条跳过的请求数（部署件上应为 0 —— 那键是 1）。</summary>
    internal static int MasterOffSkips;

    internal static void ResetCountersForTest()
    {
        RejectedFrames = 0;
        PushedFrames = 0;
        MasterOffSkips = 0;
    }
}
