namespace MuServer.GameServer;

/// <summary>
/// ★ 交易三件套② —— <b>确认瞬间 AntiDup</b>（复制拦截）。
///
/// <para><b>★ 2026-10-27 接线状态</b>：<c>GameServerHost.Trade.HandleTradeOkButton</c> 在
/// 0x3C 置确认位之前调用 <see cref="Check"/>；命中时本仓降级为「回滚 + 拒绝成交 + 红字日志」，
/// <b>不</b>主动断线（原版 <c>sub_1404B4AD0</c> 是强制断线，登记为偏差）。0x3D 取消支只查
/// 原版 <c>+5360</c> 标志，本仓未建模该标志 ⇒ 不拦取消（取消本就是安全方向）。</para>
///
/// <para><b>★ 落点</b>：原版在 <c>0x3C</c>（CGTradeOkButtonRecv）与 <c>0x3D</c>（CGTradeCancelButtonRecv）
/// 两条路径上都先看 <b>AntiDup 标志</b>，命中即中止 + 落 AntiDup 日志。
/// 本类把「命中 ⇒ <b>不完成交易</b> + 双人红字公告 + 双账号处置记录」这套判据抽成
/// <b>纯函数</b>（无 IO、无发帧），供接线方在确认瞬间调用。</para>
///
/// <para><b>★ 原版（S21 真机）AntiDup 判据 —— 一手伪码</b>：
/// <c>ida_pseudo/GameServer_pseudo/shard_019.json</c> <c>sub_1404E7C40</c>（0x3C 确认按钮）：
/// <code>
/// if ( *(_QWORD *)(p_n0x658F_2 + 5360) &amp;&amp; (v24 = **(_BYTE **)(p_n0x658F_2 + 5360), v24 == 1) )
/// {
///   sub_1404B48B0(1, "[AntiDup][rev:69914][Account:%s][Name:%s][HWID:%s]",
///                (const char *)(p_n0x658F_2 + 131),   // Account
///                (const char *)(p_n0x658F_2 + 142),   // Name
///                (const char *)(p_n0x658F_2 + 3778)); // HWID
///   sub_1404B4AD0(*(_DWORD *)p_n0x658F_2, "CTrade::CGTradeOkButtonRecv", 0x30Cu, 0);
/// }
/// else if ( *(_QWORD *)(p_n0x658F_3 + 5360) &amp;&amp; **(_BYTE **)(p_n0x658F_3 + 5360) == 1 )
/// { /* 同上，[AntiDup][rev:69915] */ }
/// else if ( n0x658F == n0x658F_1 ) { /* [AntiDup][Error Code 545491] */ }
/// else if ( *(_BYTE *)(p_n0x658F_2 + 2236) ) { /* [AntiDup][Error Code 61] */ }
/// else if ( *(_BYTE *)(p_n0x658F_3 + 2236) ) { /* [AntiDup][Error Code 56] */ }
/// </code>
/// ★ <b>要点</b>：原版的确认瞬间是 <b>「读预置标志」</b>（<c>+5360</c> 指向一个 byte，
/// 为 1 即命中）⇒ <b>日志 + 强制断线</b>（<c>sub_1404B4AD0</c> = <c>[CloseClient]</c>），
/// <b>不进入物品交换段</b>。同一标志在 5 个交易码（0x36/0x37/0x3A/0x3C/0x3D）入口处都被查。</para>
///
/// <para><b>★ 老季「双人红字公告 + 双账号封禁」语义 —— S16 一手源码</b>：
/// <c>参考-S16-Legend/Game/PlayerInterface.cpp:41</c> <c>Player::TransactionSharedSerialCheck</c>：
/// <code>
/// use_inventory_loop(i) {                     // 玩家甲背包
///   use_inventory_loop(h) {                   // × 玩家乙背包  ⇒ O(n²)
///     if ( pItem01->GetSerial()      == pItem02->GetSerial() &amp;&amp;
///          pItem01->GetSerialServer() == pItem02->GetSerialServer() )
///     { ...; duplicated_founded = true; }
///   }
/// }
/// if ( duplicated_founded )
/// {
///   pPlayer01->SendNotice(CUSTOM_MESSAGE_ID_RED, "Duplicated Item Serial Founded. Contact Administrators.");
///   pPlayer02->SendNotice(CUSTOM_MESSAGE_ID_RED, "Duplicated Item Serial Founded. Contact Administrators.");
///   sAuthServer->AccountCompleteBan(pPlayer01->GetAccountData()->GetIP(),
///                                  pPlayer01->GetAccountData()->GetMac(),
///                                  pPlayer01->GetAccountData()->GetDiskSerial(), 4);
///   sAuthServer->AccountCompleteBan(pPlayer02->... , 5);   // 原因码 5（区别于甲的 4）
/// }
/// </code>
/// ★ <b>调用点</b>：<c>Game/PlayerTrade.cpp:290</c>（<b>交易确认瞬间</b>，交易串 <c>"TRADE"</c>）；
/// 同一函数也被个人商店调用（<c>Game/PlayerPersonalStore.cpp:529</c>，串 <c>"PERSONAL SHOP"</c>）。
/// ★ <b>「序列号唯一性」的判定键是 <c>Serial + SerialServer</c> 两段</b>（不是只看 32 位）。</para>
///
/// <para><b>★ 本类的判定面（三层，逐层对应上面的两条证据）</b>：
/// <list type="number">
/// <item><b>S21 原生标志</b>（<c>+5360</c> 指向的 byte）—— 接线方把该标志喂进来；
///   任一方为 1 ⇒ 立即中止（对应原版 <c>[AntiDup][rev:69914/69915]</c> 支）；</item>
/// <item><b>跨方共享序列号</b>（O(n²)）—— 双方「容器 ∪ 背包」范围内出现
///   <b>同一 (Serial, SerialServer)</b> ⇒ 复制铁证（对应 S16 <c>TransactionSharedSerialCheck</c>）；</item>
/// <item><b>方内重复</b> —— 同一方的「容器 ∪ 背包」里同一 (Serial, SerialServer) 出现
///   <b>两次</b> ⇒ 复制铁证（对应 S16 <c>TransactionSerialFind</c>，
///   <c>Game/PlayerInterface.cpp:211</c>，其 <c>count &gt; 1</c> 判据）。</item>
/// </list></para>
///
/// <para><b>★ 处置强度（诚实登记，勿读成「已封禁」）</b>：
/// S16 的封禁调用是 <c>sAuthServer-&gt;AccountCompleteBan(IP, Mac, DiskSerial, 原因码)</c>，
/// 依赖<b>账号的 IP / MAC / DiskSerial 三元组</b>。本重写版 GS 侧
/// <b>只采到 HWID</b>（<c>ClientSession.HardwareId</c>，原版 <c>+3778</c>），
/// <b>IP / MAC / DiskSerial 采集面未接</b> ⇒ 本类做到：
/// <list type="bullet">
/// <item>① <b>拒绝</b>（<see cref="TradeAntiDupResult.AllowCompletion"/> = false ⇒ 交易不完成）；</item>
/// <item>② <b>双人红字公告</b>（<see cref="TradeAntiDupResult.Notices"/>，文案语义照 S16）；</item>
/// <item>③ <b>处置记录</b>（<see cref="TradeAntiDupResult.BanRecords"/>，含原因码 4/5 与三方身份）；
///   <b>真正封禁待取证</b>（IP/MAC/DiskSerial 采集面接上后由接线方落 AuthServer）—— <b>不静默放行</b>。</item>
/// </list></para>
/// </summary>
internal static class TradeAntiDup
{
    // ================================================================
    //  常量 —— 原版 / 老季坐标
    // ================================================================

    /// <summary>
    /// 原版 AntiDup 标志所在会话偏移 —— <c>*(QWORD *)(sess + 5360)</c>（<b>指向一个 byte</b>，
    /// 该 byte 为 1 即命中）。一手伪码 <c>sub_1404E7C40</c> / <c>sub_1404E72C0</c> / <c>sub_1404E77A0</c>。
    /// </summary>
    public const int AntiDupFlagOffset = 5360;

    /// <summary>原版日志串里的账号偏移（<c>(const char *)(sess + 131)</c>）。</summary>
    public const int AccountNameOffset = 131;

    /// <summary>原版日志串里的角色名偏移（<c>(const char *)(sess + 142)</c>）。</summary>
    public const int CharacterNameOffset = 142;

    /// <summary>原版日志串里的 HWID 偏移（<c>(const char *)(sess + 3778)</c>）。</summary>
    public const int HardwareIdOffset = 3778;

    /// <summary>
    /// 原版日志前缀 —— <c>"[AntiDup][rev:69914][Account:%s][Name:%s][HWID:%s]"</c>
    /// （甲侧命中）或 <c>"[AntiDup][rev:69915]…"</c>（乙侧命中）。
    /// </summary>
    public const string LogFormatFirstParty = "[AntiDup][rev:69914][Account:{0}][Name:{1}][HWID:{2}]";

    /// <summary>原版日志前缀（乙侧命中）—— <c>rev:69915</c>。</summary>
    public const string LogFormatSecondParty = "[AntiDup][rev:69915][Account:{0}][Name:{1}][HWID:{2}]";

    /// <summary>
    /// 老季 S16 的红字公告类型 —— <c>CustomMessageID</c> 枚举里的 <c>CUSTOM_MESSAGE_ID_RED</c>。
    /// 取值 <b>4</b>（<c>Common/Common.h:1019</c>：NONE=0 · NORMAL=1 · WHISPER=2 · BLUE=3 · <b>RED=4</b>）。
    /// </summary>
    public const int NoticeTypeRed = 4;

    /// <summary>
    /// 老季 S16 的红字公告文案 —— <c>PlayerInterface.cpp:82</c>：
    /// <c>"Duplicated Item Serial Founded. Contact Administrators."</c>
    /// ★ 按任务要求「照原版文案语义，不必逐字」—— 本类保留原义，措辞按本仓中文风格。
    /// </summary>
    public const string RedNoticeText = "检测到重复的物品序列号。请联系管理员处理。";

    /// <summary>
    /// 老季 S16 <c>AccountCompleteBan</c> 的<b>甲侧</b>原因码（<c>PlayerInterface.cpp:83</c> 的 <c>4</c>）。
    /// </summary>
    public const int BanReasonFirstParty = 4;

    /// <summary>
    /// 老季 S16 <c>AccountCompleteBan</c> 的<b>乙侧</b>原因码（<c>PlayerInterface.cpp:84</c> 的 <c>5</c>）。
    /// </summary>
    public const int BanReasonSecondParty = 5;

    /// <summary>
    /// 交易确认瞬间的 AntiDup 事务串 —— 老季 S16 <c>Game/PlayerTrade.cpp:290</c> 传的 <c>"TRADE"</c>。
    /// </summary>
    public const string TransactionTagTrade = "TRADE";

    /// <summary>
    /// 背包扫描槽数 —— 老季 S16 <c>use_inventory_loop</c> 上界 <c>use_inventory_size = 204</c>
    /// （<c>Game/CommonDef.h:146</c>）；★ 本重写版背包账本是 <b>239 槽</b>（<see cref="InventoryLedger.SlotCount"/>），
    /// 以本仓账本为准（多扫不漏）。
    /// </summary>
    public const int ScannedSlotCount = InventoryLedger.SlotCount;

    /// <summary>
    /// 槽有效门 —— 原版 <c>*(_WORD *)(槽 + 6) &lt;= 0x2BFF</c>（同 <see cref="DuplicateItemGuard.ItemIndexMax"/>）。
    /// 空槽主码 <c>0xFFFF</c> 自然被排除。
    /// </summary>
    public const ushort ItemIndexMax = DuplicateItemGuard.ItemIndexMax;

    // ================================================================
    //  结果模型
    // ================================================================

    /// <summary>
    /// 一条序列号冲突记录 —— 对应老季 S16 <c>TransactionSharedSerialCheck</c> 里那条
    /// <c>outError(LOG_ITEMS, "[ %s SERIAL ] … Founded same item serial …")</c> 日志的内容。
    /// </summary>
    internal sealed class SerialConflict
    {
        /// <summary>32 位序列号（老季 <c>GetSerial()</c>）。</summary>
        public uint Serial { get; init; }

        /// <summary>16 位服务器段序列号（老季 <c>GetSerialServer()</c>）。</summary>
        public ushort SerialServer { get; init; }

        /// <summary>
        /// 冲突性质 —— <c>Shared</c> = 跨方共享（复制铁证，S16 <c>TransactionSharedSerialCheck</c>）；
        /// <c>WithinParty</c> = 方内重复（S16 <c>TransactionSerialFind</c>）。
        /// </summary>
        public ConflictKind Kind { get; init; }

        /// <summary>命中位置描述（用于日志，可读）。</summary>
        public string Location { get; init; } = string.Empty;

        /// <summary>冲突性质枚举。</summary>
        public enum ConflictKind
        {
            /// <summary>跨方共享同一序列号。</summary>
            Shared,

            /// <summary>同一方的容器/背包里重复出现。</summary>
            WithinParty,
        }
    }

    /// <summary>
    /// 一条红字公告 —— 对应老季 S16 <c>pPlayer->SendNotice(CUSTOM_MESSAGE_ID_RED, "…")</c>。
    /// </summary>
    internal sealed class Notice
    {
        /// <summary>接收方会话索引。</summary>
        public int SessionIndex { get; init; }

        /// <summary>公告类型（本类恒 <see cref="NoticeTypeRed"/>）。</summary>
        public int Type { get; init; } = TradeAntiDup.NoticeTypeRed;

        /// <summary>公告正文。</summary>
        public string Text { get; init; } = TradeAntiDup.RedNoticeText;
    }

    /// <summary>
    /// 一条处置记录 —— 对应老季 S16 的 <c>sAuthServer->AccountCompleteBan(IP, Mac, DiskSerial, 原因码)</c>。
    ///
    /// <para>★ <b>本仓的强度边界</b>：S16 那条调用依赖 <b>IP / MAC / DiskSerial</b> 三元组，
    /// 本重写版 GS 侧<b>只采到 HWID</b> ⇒ <see cref="MissingBanInputs"/> 如实列出缺口，
    /// 由接线方在采集面接上后补齐并真正落 AuthServer。<b>命中绝不静默放行。</b></para>
    /// </summary>
    internal sealed class BanRecord
    {
        /// <summary>受处置方的会话索引。</summary>
        public int SessionIndex { get; init; }

        /// <summary>账号（原版 <c>+131</c> / 老季 <c>GetAccountData()->GetAccount()</c>）。</summary>
        public string Account { get; init; } = string.Empty;

        /// <summary>角色名（原版 <c>+142</c>）。</summary>
        public string CharacterName { get; init; } = string.Empty;

        /// <summary>硬件指纹（原版 <c>+3778</c> 的 HWID；老季封禁三元组不含此项，故仅作日志辅助）。</summary>
        public string HardwareId { get; init; } = string.Empty;

        /// <summary>封禁原因码（甲 <see cref="BanReasonFirstParty"/> / 乙 <see cref="BanReasonSecondParty"/>）。</summary>
        public int Reason { get; init; }

        /// <summary>
        /// 尚缺的封禁输入项（<c>IP</c> / <c>MAC</c> / <c>DiskSerial</c>）—— 本仓未采集 ⇒ 非空即
        /// <b>「处置强度待取证」</b>。
        /// </summary>
        public IReadOnlyList<string> MissingBanInputs { get; init; } = Array.Empty<string>();
    }

    /// <summary>
    /// AntiDup 判定结果 —— 接线方在确认瞬间拿它决定「是否完成交易」。
    /// </summary>
    internal sealed class TradeAntiDupResult
    {
        /// <summary>
        /// <b>是否允许完成交易</b> —— <c>false</c> ⇒ <b>不完成交易</b>（原版 AntiDup 命中即中止，
        /// 不进入物品交换段）。
        /// </summary>
        public bool AllowCompletion { get; init; } = true;

        /// <summary>命中的原因（无命中为 <c>null</c>）。</summary>
        public string? Reason { get; init; }

        /// <summary>序列号冲突明细。</summary>
        public IReadOnlyList<SerialConflict> Conflicts { get; init; } = Array.Empty<SerialConflict>();

        /// <summary>应发给双方的红字公告（命中才有）。</summary>
        public IReadOnlyList<Notice> Notices { get; init; } = Array.Empty<Notice>();

        /// <summary>应记的处置记录（命中才有；甲乙各一条，原因码 4 / 5）。</summary>
        public IReadOnlyList<BanRecord> BanRecords { get; init; } = Array.Empty<BanRecord>();

        /// <summary>
        /// 原版日志串（命中才有）—— 照 <c>sub_1404E7C40</c> 的
        /// <c>"[AntiDup][rev:69914][Account:%s][Name:%s][HWID:%s]"</c> 语义拼装。
        /// </summary>
        public string? LogLine { get; init; }
    }

    // ================================================================
    //  主判定
    // ================================================================

    /// <summary>
    /// ★ <b>确认瞬间的主判定</b> —— 三个判定面依次查（见类注释的三层）。
    ///
    /// <para><b>调用时机</b>：原版在 <c>0x3C</c>（<c>sub_1404E7C40</c>）与 <c>0x3D</c>（<c>sub_1404E72C0</c>）
    /// 的<b>双方状态位门通过之后</b>、<b>物品交换之前</b>。⇒ 本方法返回
    /// <c>AllowCompletion == false</c> 时，接线方<b>必须</b>跳过交换与扣钱，走中止路径。</para>
    /// </summary>
    /// <param name="session">交易会话（提供双方的容器与确认位）。</param>
    /// <param name="initiatorInventory">发起方背包账本（<c>ItemSlot[239]</c>）；<c>null</c> ⇒ 视为未装载，跳过该方背包面。</param>
    /// <param name="partnerInventory">对方背包账本；<c>null</c> ⇒ 同上。</param>
    /// <param name="initiatorAntiDupFlag">
    /// 发起方的原版 AntiDup 标志（<c>+5360</c> 指向的 byte 值）—— <c>true</c> 即命中。
    /// ★ 该标志的<b>写入者</b>（谁把 <c>+5360</c> 的 byte 置 1）在 S21 原版是另一条链
    /// （<c>shard_017.json</c> <c>sub_1404A4230</c> 处 <c>*(_BYTE *)v236 = 0</c> 是<b>清零</b>侧），
    /// 本轮<b>未取证</b> ⇒ 接线方若尚未接入该标志，喂 <c>false</c>，但<b>不得</b>因此跳过第 2/3 层
    /// （序列号比对是本重写版自己能独立做完的）。
    /// </param>
    /// <param name="partnerAntiDupFlag">对方的同名标志。</param>
    /// <param name="initiatorIdentity">发起方身份（账号 / 角色名 / HWID），用于日志与处置记录。</param>
    /// <param name="partnerIdentity">对方身份。</param>
    public static TradeAntiDupResult Check(
        TradeSession session,
        ItemSlot[]? initiatorInventory,
        ItemSlot[]? partnerInventory,
        bool initiatorAntiDupFlag,
        bool partnerAntiDupFlag,
        PartyIdentity initiatorIdentity,
        PartyIdentity partnerIdentity)
    {
        ArgumentNullException.ThrowIfNull(session);

        // ---- ① 原版原生标志（S21 +5360）----
        if (initiatorAntiDupFlag || partnerAntiDupFlag)
        {
            bool firstPartyHit = initiatorAntiDupFlag;
            return BuildHit(
                reason: firstPartyHit
                    ? "原版 AntiDup 标志命中（sess+5360 → 1），对应 [AntiDup][rev:69914]"
                    : "原版 AntiDup 标志命中（sess+5360 → 1），对应 [AntiDup][rev:69915]",
                conflicts: Array.Empty<SerialConflict>(),
                session: session,
                initiatorIdentity: initiatorIdentity,
                partnerIdentity: partnerIdentity,
                firstPartyHit: firstPartyHit);
        }

        // ---- ② 跨方共享序列号（S16 TransactionSharedSerialCheck）----
        List<SerialConflict> shared = FindSharedSerials(session, initiatorInventory, partnerInventory);
        if (shared.Count > 0)
        {
            return BuildHit(
                reason: "跨方共享同一物品序列号（老季 S16 TransactionSharedSerialCheck 语义）",
                conflicts: shared,
                session: session,
                initiatorIdentity: initiatorIdentity,
                partnerIdentity: partnerIdentity,
                firstPartyHit: true);
        }

        // ---- ③ 方内重复（S16 TransactionSerialFind 的 count>1 判据）----
        List<SerialConflict> within = new();
        within.AddRange(FindWithinPartyDuplicates(session.InitiatorBox, initiatorInventory, "发起方"));
        within.AddRange(FindWithinPartyDuplicates(session.PartnerBox, partnerInventory, "对方"));
        if (within.Count > 0)
        {
            return BuildHit(
                reason: "同一方的交易容器与背包内出现重复序列号（老季 S16 TransactionSerialFind 语义）",
                conflicts: within,
                session: session,
                initiatorIdentity: initiatorIdentity,
                partnerIdentity: partnerIdentity,
                firstPartyHit: true);
        }

        return new TradeAntiDupResult { AllowCompletion = true };
    }

    // ================================================================
    //  内部：序列号面采集与比对
    // ================================================================

    /// <summary>
    /// 一条「容器/背包里的物品」的序列号观测点。
    /// </summary>
    private readonly record struct Observation(uint Serial, ushort SerialServer, string Location);

    /// <summary>
    /// 采集一方「容器 ∪ 背包」的序列号观测点。
    /// </summary>
    private static List<Observation> Collect(TradeBox box, ItemSlot[]? inventory, string partyLabel)
    {
        var observations = new List<Observation>();

        TradeSession.TradeSlotItem[] snapshot = box.Snapshot();
        for (int i = 0; i < snapshot.Length; i++)
        {
            TradeSession.TradeSlotItem? item = snapshot[i];
            if (item is null)
            {
                continue;
            }

            observations.Add(new Observation(item.Serial, item.SerialServer, $"{partyLabel}·交易容器槽{i}"));
        }

        if (inventory is null)
        {
            return observations;
        }

        int limit = Math.Min(inventory.Length, ScannedSlotCount);
        for (int i = 0; i < limit; i++)
        {
            ItemSlot slot = inventory[i];
            if (slot.ItemIndex > ItemIndexMax)
            {
                continue;                        // 原版:(WORD)(槽+6) <= 0x2BFF 才进入比较
            }

            uint serial = slot.Serial;
            if (serial == 0)
            {
                continue;                        // 原版:if (v8) —— Serial==0 不算命中
            }

            observations.Add(new Observation(serial, 0, $"{partyLabel}·背包槽{i}"));
        }

        return observations;
    }

    /// <summary>
    /// 跨方共享序列号比对 —— 照老季 S16 <c>TransactionSharedSerialCheck</c> 的
    /// <b>O(n²) 双层循环 + (Serial &amp;&amp; SerialServer) 双键相等</b> 判据。
    /// </summary>
    private static List<SerialConflict> FindSharedSerials(
        TradeSession session,
        ItemSlot[]? initiatorInventory,
        ItemSlot[]? partnerInventory)
    {
        List<Observation> initiator = Collect(session.InitiatorBox, initiatorInventory, "发起方");
        List<Observation> partner = Collect(session.PartnerBox, partnerInventory, "对方");

        var conflicts = new List<SerialConflict>();
        foreach (Observation left in initiator)
        {
            foreach (Observation right in partner)
            {
                if (left.Serial == right.Serial && left.SerialServer == right.SerialServer)
                {
                    conflicts.Add(new SerialConflict
                    {
                        Serial = left.Serial,
                        SerialServer = left.SerialServer,
                        Kind = SerialConflict.ConflictKind.Shared,
                        Location = $"{left.Location} ⇄ {right.Location}",
                    });
                }
            }
        }

        return conflicts;
    }

    /// <summary>
    /// 方内重复比对 —— 照老季 S16 <c>TransactionSerialFind</c>（<c>Game/PlayerInterface.cpp:211</c>）
    /// 的 <c>count &gt; 1</c> 判据：同一方的容器 ∪ 背包内同一 (Serial, SerialServer) 出现两次即命中。
    /// </summary>
    private static List<SerialConflict> FindWithinPartyDuplicates(
        TradeBox box,
        ItemSlot[]? inventory,
        string partyLabel)
    {
        List<Observation> observations = Collect(box, inventory, partyLabel);

        var conflicts = new List<SerialConflict>();
        for (int i = 0; i < observations.Count; i++)
        {
            for (int j = i + 1; j < observations.Count; j++)
            {
                Observation left = observations[i];
                Observation right = observations[j];
                if (left.Serial == right.Serial && left.SerialServer == right.SerialServer)
                {
                    conflicts.Add(new SerialConflict
                    {
                        Serial = left.Serial,
                        SerialServer = right.SerialServer,
                        Kind = SerialConflict.ConflictKind.WithinParty,
                        Location = $"{left.Location} ⇄ {right.Location}",
                    });
                }
            }
        }

        return conflicts;
    }

    // ================================================================
    //  内部：命中处置
    // ================================================================

    /// <summary>
    /// 组装命中结果 —— 照老季 S16 <c>PlayerInterface.cpp:80-84</c> 的三件事：
    /// 双人红字公告 + 双账号封禁（甲原因码 4 / 乙原因码 5）。
    /// </summary>
    private static TradeAntiDupResult BuildHit(
        string reason,
        IReadOnlyList<SerialConflict> conflicts,
        TradeSession session,
        PartyIdentity initiatorIdentity,
        PartyIdentity partnerIdentity,
        bool firstPartyHit)
    {
        // ★ S16 的封禁输入是 (IP, Mac, DiskSerial)；本仓 GS 侧只采到 HWID ⇒ 逐项登记缺口。
        string[] missingInputs = { "IP", "MAC", "DiskSerial" };

        var notices = new List<Notice>
        {
            new() { SessionIndex = session.InitiatorSessionIndex },
            new() { SessionIndex = session.PartnerSessionIndex },
        };

        var banRecords = new List<BanRecord>
        {
            new()
            {
                SessionIndex = session.InitiatorSessionIndex,
                Account = initiatorIdentity.Account,
                CharacterName = initiatorIdentity.CharacterName,
                HardwareId = initiatorIdentity.HardwareId,
                Reason = BanReasonFirstParty,
                MissingBanInputs = missingInputs,
            },
            new()
            {
                SessionIndex = session.PartnerSessionIndex,
                Account = partnerIdentity.Account,
                CharacterName = partnerIdentity.CharacterName,
                HardwareId = partnerIdentity.HardwareId,
                Reason = BanReasonSecondParty,
                MissingBanInputs = missingInputs,
            },
        };

        // 原版日志串：命中方在先（甲命中 → rev:69914；仅乙命中 → rev:69915）。
        PartyIdentity hitIdentity = firstPartyHit ? initiatorIdentity : partnerIdentity;
        string logLine = string.Format(
            firstPartyHit ? LogFormatFirstParty : LogFormatSecondParty,
            hitIdentity.Account,
            hitIdentity.CharacterName,
            hitIdentity.HardwareId);

        return new TradeAntiDupResult
        {
            AllowCompletion = false,
            Reason = reason,
            Conflicts = conflicts,
            Notices = notices,
            BanRecords = banRecords,
            LogLine = logLine,
        };
    }

    // ================================================================
    //  身份
    // ================================================================

    /// <summary>
    /// 一方的身份 —— 对应原版日志串里的三个字段
    /// （<c>Account</c> = <c>+131</c> / <c>Name</c> = <c>+142</c> / <c>HWID</c> = <c>+3778</c>）。
    /// </summary>
    internal readonly record struct PartyIdentity(string Account, string CharacterName, string HardwareId)
    {
        /// <summary>空身份（未装载 / 缺字段时的占位；<b>不</b>代表采集成功）。</summary>
        public static PartyIdentity Empty => new(string.Empty, string.Empty, string.Empty);
    }
}
