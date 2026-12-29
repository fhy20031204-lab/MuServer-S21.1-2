using System.Buffers.Binary;
using System.Text;

namespace MuServer.GameServer;

/// <summary>
/// ★ G-29「入场限次」的 GS 侧 —— DS <c>0xEC/00</c>（读）与 <c>0xEC/01</c>（写）的构帧与消费。
///
/// <para>DS 侧早已实现（<c>S21-DataServer/src/Handlers/CEventEntryLimitHandler.cs</c>，一手
/// <c>sub_140045170</c>/<c>sub_140045650</c>），<b>缺的正是 GS 这一腿</b>：没有构造器、没有调用点
/// ⇒「所有 8 类活动共用的入场限次」在 GS 侧恒为「没查过」。见
/// <c>_功能面对照/impl/GS-功能面补完-2026-10-24/C-活动事件副本与BossZone.md</c> §2-3。</para>
///
/// <para><b>帧形逐字节按 DS 侧已钉死的布局反推</b>（两侧必须同形，否则 0xEC 永远是丢帧）：
/// 请求 40B —— <c>[0]=0x38 [1..4]=40(LE) [5]=0xF9 [8]=0xEC [9]=sub</c>，
/// 读支回显槽 <c>[12..15]</c>、角色号 <c>i64 LE @[32..39]</c>；
/// 写支另有 <c>Name</c> GBK 11B @16、<c>EventType</c> u8 @27、<c>Count</c> u8 @28。
/// 回帧 28B —— <c>[8]=0xEC [9]=0</c>、回显 @<c>[12..15]</c>、有无行标志 @<c>[16]</c>、
/// 八列 Entry @<c>[17..24]</c>。</para>
///
/// <para><b>消费口径照原版</b>（GS 侧 <c>FUN_1402ffc80</c>，见 DS 侧注释引 616345-616351）：
/// <c>[16] == 0</c> ⇒ 八列<b>根本不读</b>，一律按 0 入账（新角色 / 日清后无行都走这支，
/// 所以「查无此角色」绝不拦入场）。这一条很反直觉，写错就会把全服新角色挡在门外。</para>
/// </summary>
internal static class EventEntryLimitProtocol
{
    /// <summary>请求帧长（DS 侧 <c>MinLength = 40</c>，短于此直接丢）。</summary>
    public const int RequestLength = 40;

    /// <summary>回程帧长（原版 <c>FUN_1400772f0(..., &amp;local_48, 0x1c)</c>）。</summary>
    public const int ReplyLength = 28;

    public const byte Head = 0xEC;
    public const byte SubRead = 0x00;
    public const byte SubSave = 0x01;

    /// <summary>
    /// 原版 <c>switch(EventType)</c> 的 0..7 —— 顺序就是 DS 侧 <c>EntryColumns</c> 的列序，
    /// 两侧任何一侧换序都会把次数记到别的活动列上。
    /// </summary>
    internal const int EventTypeCount = 8;

    /// <summary>请求里给 DS 回显的挂起槽（原版 <c>local_3c = *(DWORD*)(a2+0xc)</c>）。</summary>
    internal const int EchoOffset = 12;
    private const int NameOffset = 16;
    private const int NameLength = 11;
    private const int EventTypeOffset = 27;
    internal const int CountOffset = 28;
    private const int CharacterIndexOffset = 32;
    private const int FoundFlagOffset = 16;
    private const int EntriesOffset = 17;

    /// <summary>
    /// <c>GDEventEntryLimitLoadRecv</c> —— 0xEC/00 读请求。
    /// <paramref name="echo"/> 由调用方发号并在回程按同一值配对（跨会话/跨角色不得复用）。
    /// </summary>
    internal static byte[] BuildReadRequest(long characterIndex, int echo)
    {
        byte[] frame = NewRequest(SubRead);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(EchoOffset, 4), echo);
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(CharacterIndexOffset, 8), characterIndex);
        return frame;
    }

    /// <summary>
    /// <c>GDEventEntryLimitSaveRecv</c> —— 0xEC/01 写请求。DS 无回帧（ fire-and-forget ），
    /// 所以 GS 侧必须自己留住「已提交但未被 DB 确认」的语义，不能把发出当成落库成功。
    /// </summary>
    /// <param name="characterName">GBK 11B 定长槽；超 10 字节由调用方先夹，别在这里静默截半字。</param>
    internal static byte[] BuildSaveRequest(
        long characterIndex, string characterName, byte eventType, byte count, int echo)
    {
        if ((uint)eventType >= EventTypeCount)
        {
            throw new ArgumentOutOfRangeException(nameof(eventType),
                $"EventType 只允许 0..{EventTypeCount - 1}（DS 侧未知类型只记「EventType Unk」日志，不落列）");
        }

        byte[] frame = NewRequest(SubSave);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(EchoOffset, 4), echo);
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        // 原版按 GBK 定长拷进 11B 槽（末位留 0 终止符）。名字只是 DS 那行的键，不参与限次判定，
        // 但超槽必须夹住，别把半字符写进去。
        byte[] nameBytes = Encoding.GetEncoding("GBK").GetBytes(characterName);
        nameBytes.AsSpan(0, Math.Min(nameBytes.Length, NameLength - 1)).CopyTo(frame.AsSpan(NameOffset));
        frame[EventTypeOffset] = eventType;
        frame[CountOffset] = count;
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(CharacterIndexOffset, 8), characterIndex);
        return frame;
    }

    private static byte[] NewRequest(byte sub)
    {
        byte[] frame = new byte[RequestLength];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), RequestLength);
        frame[5] = 0xF9;
        frame[8] = Head;
        frame[9] = sub;
        return frame;
    }

    /// <summary>
    /// 消费 0xEC/00 回程：按 <paramref name="expectedEcho"/> 配对，<b>对不上 ⇒ null</b>
    /// （迟到/重复/串号回包不得覆盖新状态 —— 总账 §三 的读腿约束）。
    /// <para>返回八列次数：帧 <c>[16] == 0</c> 时按原版<b>不读</b>数据字节，全 0。</para>
    /// </summary>
    internal static byte[]? TryReadReply(ReadOnlySpan<byte> frame, int expectedEcho)
    {
        if (frame.Length < ReplyLength || frame[0] != 0x38 || frame[5] != 0xF9
            || frame[8] != Head || frame[9] != SubRead)
        {
            return null;
        }

        if (BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(EchoOffset, 4)) != expectedEcho)
        {
            return null;
        }

        var counts = new byte[EventTypeCount];
        // 原版：if (*(char*)(frame+0x10) == 0) uVar3 = 0; else uVar3 = *(u8*)(frame+0x11);
        // ⇒ 无行支连八列都不取，直接 0。这里同一口径。
        if (frame[FoundFlagOffset] != 0)
        {
            frame.Slice(EntriesOffset, EventTypeCount).CopyTo(counts);
        }

        return counts;
    }

    /// <summary>回程里的回显号（用于把挂起请求 retire 掉；不校验合法性）。</summary>
    internal static int ReplyEcho(ReadOnlySpan<byte> frame)
        => frame.Length >= ReplyLength ? BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(EchoOffset, 4)) : -1;

    /// <summary>回程是否这一族的 0xEC/00（先按族筛，再按 echo 配对）。</summary>
    internal static bool IsReadReply(ReadOnlySpan<byte> frame)
        => frame.Length >= ReplyLength && frame[0] == 0x38 && frame[5] == 0xF9
            && frame[8] == Head && frame[9] == SubRead;

    // ================================================================
    //  客户端入场码 CG 0x9A（wire 0x81）—— sub_1402D35C0 的帧层
    // ================================================================

    /// <summary>CG 单码 0x9A（wire <c>0x81</c>，<c>ClientCodeRemap.Map[0x81]=0x9A</c>；帧 = <c>C1 05 81 ⟨type⟩ ⟨slot⟩</c>）。</summary>
    public const byte CgEventEntry = 0x9A;

    /// <summary>实现体读 <c>[3]</c>（活动类型）与 <c>[4]</c>（背包槽）⇒ 下限 5B。</summary>
    public const int ClientEntryMinLength = 5;

    /// <summary><c>n8 = *(u8*)(a2+3)</c>，<c>n8 &gt;= 8</c> ⇒ 拒（0..7 对应 DS 的八列）。</summary>
    public const int ClientEntryEventTypeCount = 8;

    /// <summary>BC 入场券的两代主码（实现体逐字：<c>!= 6674 &amp;&amp; != 6703</c> ⇒ 拒）。</summary>
    public const int ClientEntryTicketLegacy = 6674;
    public const int ClientEntryTicket = 6703;

    /// <summary>
    /// 槽号域（实现体两条拒绝支合起来的补集）：
    /// <c>(u8)(slot+52) &lt;= 0x1F ⇒ 拒</c>（= 204..235）且 <c>slot &gt;= 0xEF ⇒ 拒</c>（= 239..255）
    /// ⇒ 只放 <c>[0,203] ∪ [236,238]</c>，与物品族槽域 <c>[0,0xCB] ∪ [0xEC,0xEE]</c> 同值。
    /// </summary>
    public static bool IsClientEntrySlotAllowed(int slot)
        => slot is >= 0 and <= 0xFF && ((slot + 52) & 0xFF) > 0x1F && slot < 0xEF;

    /// <summary>
    /// 入场结果帧（4B）。字面量 <c>LODWORD(v37) = 12780737</c> 的 LE 展开 = <c>C1 04 C3 00</c>，
    /// 随后 <c>BYTE3(v37) = code</c> 覆盖第 4 字节 ⇒ <c>C1 04 C3 ⟨code⟩</c>；
    /// 发送走 <c>sub_14048E280(_, idx, &amp;v37, 4)</c>（目标 = 该会话）。
    /// </summary>
    public static byte[] BuildClientEntryResult(byte code) => [0xC1, 0x04, 0xC3, code];

    /// <summary>结果码（伪码逐个赋值点）。</summary>
    public const byte ClientEntryCodeBadSlotOrTicket = 1;
    public const byte ClientEntryCodeLimit = 11;

    // ---- 实例服分支的结果码（sub_1402D35C0 LABEL_97 各 BYTE3 赋值点）----
    public const byte ClientEntryCodeSuccess = 0;
    public const byte ClientEntryCodeNotOpen = 2;
    public const byte ClientEntryCodeTierTooLow = 3;
    public const byte ClientEntryCodeTierTooHigh = 4;
    public const byte ClientEntryCodeFull = 5;
    public const byte ClientEntryCodeWindow = 7;

    /// <summary>档数 —— client <c>[3]</c> 的合法域 <c>0..7</c>（BC1..BC8）。</summary>
    public const int ClientEntryTierCount = 8;

    /// <summary>
    /// client <c>[3]</c> → <c>Gate.xml</c> 门号（<c>sub_1402D35C0</c> 实例服 switch 逐字）：
    /// <c>0..5 → 66..71</c>（BC 地图 11..16）· <c>6 → 80</c>（17）· <c>7 → 271</c>（52。
    /// 地图 52 在 <c>MapManager.txt</c> 是 <b>Blood Castle 8</b>，不是 Devil Square）。
    /// </summary>
    public static int ClientEntryGateForTier(int tier) => tier switch
    {
        0 => 66,
        1 => 67,
        2 => 68,
        3 => 69,
        4 => 70,
        5 => 71,
        6 => 80,
        7 => 271,
        _ => -1,
    };

    /// <summary>
    /// 0x9A 的 L53 件开关门（逐字）：<c>if ( !BloodCastleEvent &amp;&amp; dword_1444D42C0 == 1 ) return;</c>。
    /// <c>dword_1444D42C0</c> = <c>[GameServerInfo] IsInstanceServer</c>（装载器 <c>sub_14044FB10</c>
    /// <c>a1+60880</c> 一手；部署件 = 0）⇒ 只有「实例服且血堡关」才整支静默；
    /// 普通 GS（IsInstanceServer=0）即使血堡关也照常走门序。
    /// </summary>
    public static bool ClientEntrySwitchSilences(bool bloodCastleOn, bool instanceServer)
        => !bloodCastleOn && instanceServer;

    /// <summary>0x9A 腿的观测计数（每个解析帧恰好落一个出口）。</summary>
    public static int ClientEntriesParsed { get; private set; }
    public static int ClientEntryParseFailures { get; private set; }
    public static int ClientEntrySwitchOff { get; private set; }
    public static int ClientEntryPrefixRejects { get; private set; }
    public static int ClientEntryBusyReplies { get; private set; }
    public static int ClientEntryMalformedReplies { get; private set; }
    public static int ClientEntryNoTicketReplies { get; private set; }
    public static int ClientEntryLimitGateSkipped { get; private set; }
    public static int ClientEntryStoppedAtAssembly { get; private set; }
    public static int ClientEntryReplies { get; private set; }

    /// <summary>进入实例服真入场腿（档位→扣券→成功帧→Gate 传送→CommitEntry）的帧数。</summary>
    public static int ClientEntryInstanceHandled { get; private set; }

    /// <summary>入场腿交给控制器的最后一次裁决（诊断；G-40 的键同源验收要看它）。</summary>
    public static EventEntryReject LastClientEntryVerdict { get; private set; }

    /// <summary>入场腿取不到选角回帧 <c>CharacterIndex</c> 的次数（此时不得拿 <c>session.Id</c> 冒充角色键）。</summary>
    public static int ClientEntryKeyUnavailable { get; private set; }

    internal static void CountClientEntryParsed() => ClientEntriesParsed++;
    internal static void CountClientEntryParseFailure() => ClientEntryParseFailures++;
    internal static void CountClientEntrySwitchOff() => ClientEntrySwitchOff++;
    internal static void CountClientEntryPrefixReject() => ClientEntryPrefixRejects++;
    internal static void CountClientEntryBusyReply() => ClientEntryBusyReplies++;
    internal static void CountClientEntryMalformedReply() => ClientEntryMalformedReplies++;
    internal static void CountClientEntryNoTicketReply() => ClientEntryNoTicketReplies++;
    internal static void CountClientEntryLimitGateSkipped() => ClientEntryLimitGateSkipped++;
    internal static void CountClientEntryStoppedAtAssembly() => ClientEntryStoppedAtAssembly++;
    internal static void CountClientEntryReply() => ClientEntryReplies++;
    internal static void CountClientEntryInstanceHandled() => ClientEntryInstanceHandled++;
    internal static void RecordClientEntryVerdict(EventEntryReject verdict) => LastClientEntryVerdict = verdict;
    internal static void CountClientEntryKeyUnavailable() => ClientEntryKeyUnavailable++;

    internal static void ResetClientEntryCountersForTest()
    {
        ClientEntriesParsed = ClientEntryParseFailures = ClientEntrySwitchOff = 0;
        ClientEntryPrefixRejects = ClientEntryBusyReplies = ClientEntryMalformedReplies = 0;
        ClientEntryNoTicketReplies = ClientEntryLimitGateSkipped = 0;
        ClientEntryStoppedAtAssembly = ClientEntryReplies = 0;
        ClientEntryInstanceHandled = 0;
        LastClientEntryVerdict = EventEntryReject.None;
        ClientEntryKeyUnavailable = 0;
    }
}
