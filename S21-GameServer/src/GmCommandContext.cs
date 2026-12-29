namespace MuServer.GameServer;

/// <summary>
/// GM 命令族 —— 分派上下文、命令设置（开关 / GM 等级 / 按账号等级的启用与花费）
/// 与原版通知文案号（<c>sub_1403BBE00</c> 的第二参数）。
/// </summary>
internal sealed class GmCommandContext
{
    // ================================================================
    //  一、命令设置
    // ================================================================

    /// <summary>
    /// 单条命令的运行期设置 —— 对应原版 GameServerInfo 的
    /// <c>CommandXxxSwitch</c> / <c>CommandXxxGameMasterLevel</c> /
    /// <c>CommandXxxEnable_ALn</c> / <c>CommandXxxMoney_ALn</c> 四类键。
    ///
    /// <para><b>★ 原版的键 ⇒ 全局量的一一对应（取证）</b>：</para>
    /// <list type="bullet">
    /// <item><c>CommandXxxSwitch</c> ⇒ <c>dword_1444D6xxx</c>（handler 里的
    /// <c>if ( dword_… ) { … }</c> 外层门，<b>关 ⇒ 整个 handler 直接 return，不回帧</b>）。</item>
    /// <item><c>CommandXxxGameMasterLevel</c> ⇒ <c>dword_1444D6xxx+4</c>
    /// （<c>sub_14035F280(a1, a2, dword_…)</c> 的第三参数）。</item>
    /// <item><c>CommandXxxEnable_ALn</c> ⇒ <c>off_1444C54F0 + form*4 + 17954</c> 一族
    /// （按 <c>obj[503]</c>（账号等级）索引的启用位）。</item>
    /// <item><c>CommandXxxMoney_ALn</c> ⇒ <c>off_1444C54F0 + form*4 + 17958</c> 一族
    /// （同索引的花费，扣的是 <c>obj+216</c> 的钱）。</item>
    /// </list>
    /// </summary>
    public sealed class GmCommandSettings
    {
        /// <summary>命令总开关（原版 <c>CommandXxxSwitch</c>）。默认开。</summary>
        public bool Switch { get; init; } = true;

        /// <summary>要求的 GM 等级（原版 <c>CommandXxxGameMasterLevel</c>）。</summary>
        public int GameMasterLevel { get; init; }

        /// <summary>
        /// 按账号等级（<c>obj[503]</c>）的启用位（原版 <c>CommandXxxEnable_ALn</c>）。
        /// 为空 ⇒ 一律启用（原版表缺项时的退化行为）。
        /// </summary>
        public int[] FormEnabled { get; init; } = Array.Empty<int>();

        /// <summary>
        /// 按账号等级的花费（原版 <c>CommandXxxMoney_ALn</c>）。为空 ⇒ 花费 0。
        /// </summary>
        public int[] FormCost { get; init; } = Array.Empty<int>();

        /// <summary>
        /// 大师等级上限基数 —— 原版 <c>dword_1444D4980</c>（<c>/setmasterlvl</c> 用）。
        /// </summary>
        public int MasterLevelCap { get; init; }

        /// <summary>
        /// 大师等级上限加项 —— 原版 <c>dword_1444D498C</c>
        /// （上限 = <c>dword_1444D4980 + dword_1444D498C</c>）。
        /// </summary>
        public int MasterLevelCapBonus { get; init; }

        /// <summary>
        /// 每级大师点数 —— 原版 <c>dword_1444D497C</c>
        /// （<c>obj[+1928] = dword_1444D497C * 等级</c>）。
        /// </summary>
        public int MasterPointPerLevel { get; init; }

        /// <summary>该账号等级下是否启用。</summary>
        public bool IsFormEnabled(int form)
        {
            if (FormEnabled.Length == 0)
            {
                return true;
            }

            return form >= 0
                && form < FormEnabled.Length
                && FormEnabled[form] != 0;
        }

        /// <summary>该账号等级下的花费。</summary>
        public int CostOf(int form)
            => (form >= 0 && form < FormCost.Length) ? FormCost[form] : 0;
    }

    // ================================================================
    //  二、目标角色
    // ================================================================

    /// <summary>
    /// 命令作用目标 —— 原版的「扫 <c>n0x658F_30[23000..26000)</c> 按角色名找对象」
    /// 在本仓的等价物（会话 + 其对象镜像）。
    /// </summary>
    public sealed class GmCommandTarget
    {
        /// <summary>目标会话。</summary>
        public ClientSession Session { get; init; } = null!;

        /// <summary>目标对象镜像（可空 —— 会话未建对象时原版同样找不到）。</summary>
        public GameObject? Object { get; init; }
    }

    // ================================================================
    //  三、上下文
    // ================================================================

    /// <summary>
    /// 分派上下文 —— 把「发起会话 / 目标查找 / 回帧发送 / GM 表 / 命令设置」交给分派器。
    ///
    /// <para><b>★ 默认值刻意保守</b>：GM 表为空 ⇒ <see cref="GmCommandProtocol.CheckGameMaster"/>
    /// 一律拒 ⇒ <b>默认关闭</b>；未接线 <see cref="ResolveTarget"/> ⇒ 目标类命令一律
    /// <see cref="GmCommandProtocol.GmOutcome.TargetNotFound"/>。</para>
    /// </summary>
    /// <param name="issuer">发起会话（原版 <c>a2</c>）。</param>
    public GmCommandContext(ClientSession issuer)
    {
        Issuer = issuer;
    }

    /// <summary>发起会话（原版 <c>a2</c>）。</summary>
    public ClientSession Issuer { get; init; }

    /// <summary>发起者对象镜像（可空）。</summary>
    public GameObject? IssuerObject { get; init; }

    /// <summary>发起者账号（原版 <c>obj+131</c>）。</summary>
    public string IssuerAccount => Issuer.AccountId ?? string.Empty;

    /// <summary>发起者角色名（原版 <c>obj+142</c>）。</summary>
    public string IssuerName => Issuer.CharacterName ?? string.Empty;

    /// <summary>发起者账号等级（原版 <c>obj[503]</c>，用于按等级取启用位与花费）。</summary>
    public int IssuerForm => Issuer.Attributes?.FormIndex ?? 0;

    /// <summary>按角色名找目标（原版：扫对象表按 <c>obj+142</c> 比对）。</summary>
    public Func<string, GmCommandTarget?>? ResolveTarget { get; init; }

    /// <summary>按会话取对象镜像（供目标类命令改写对象字段）。</summary>
    public Func<ClientSession, GameObject?>? ResolveObject { get; init; }

    /// <summary>回帧发送（原版 <c>sub_14048E280</c>）。</summary>
    public Action<ClientSession, byte[]>? SendFrame { get; init; }
    public Func<int, string, string, bool>? SendAnnouncement { get; init; }

    /// <summary>日志（原版 <c>sub_1403AA500</c>）。</summary>
    public Action<string>? Log { get; init; }

    /// <summary>
    /// 往 DataServer 投一帧 DEVS 上行（<c>/kick</c> 的 72B 校验帧用）。
    /// 原版落在 GS→DS 的队列投递，未接线 ⇒ 不发帧。
    /// </summary>
    public Action<byte[]>? SendToDataServer { get; init; }

    /// <summary>断开一个会话（<c>/kick</c> / <c>/disconnect</c> 用）。
    /// 未提供 ⇒ 退化为设置本仓的关闭信号位（<c>ClosePendingSign = -1</c> + <c>CloseSetFlag = true</c>）。
    /// </summary>
    public Action<ClientSession>? CloseSession { get; init; }

    /// <summary>GM 账号表（原版 <c>byte_140BD4578</c> 起 23B/条）。</summary>
    public IReadOnlyList<GmCommandProtocol.GmAccountEntry> GameMasters { get; init; }
        = Array.Empty<GmCommandProtocol.GmAccountEntry>();

    /// <summary>命令设置表（键 = 命令词）。</summary>
    public IReadOnlyDictionary<string, GmCommandSettings> Settings { get; init; }
        = new Dictionary<string, GmCommandSettings>(StringComparer.Ordinal);

    /// <summary>未在 <see cref="Settings"/> 命中的命令所用的缺省设置。</summary>
    public GmCommandSettings DefaultSettings { get; init; } = new();

    /// <summary>
    /// 墨冥背包（100 槽）—— 本仓<b>尚无独立模型</b>，由宿主提供；未提供 ⇒
    /// <c>/clearmuuninvent</c> 回 <see cref="GmCommandProtocol.GmOutcome.NotModeled"/>。
    /// </summary>
    public Func<ClientSession, ItemSlot[]?>? MuunInventory { get; init; }

    /// <summary>取某条命令的设置。</summary>
    public GmCommandSettings SettingsOf(GmCommandProtocol.GmCommandSpec spec)
        => Settings.TryGetValue(spec.Word, out GmCommandSettings? s) ? s : DefaultSettings;

    /// <summary>记一条日志。</summary>
    public void Write(string message) => Log?.Invoke(message);

    /// <summary>给某会话发一帧。</summary>
    public void Send(ClientSession session, byte[] frame) => SendFrame?.Invoke(session, frame);

    /// <summary>给发起者发一帧。</summary>
    public void SendToIssuer(byte[] frame) => Send(Issuer, frame);

    /// <summary>投一帧 DEVS 上行到 DataServer；宿主未接线时静默不发（台架可据此断言）。</summary>
    public void SendToDs(byte[] frame) => SendToDataServer?.Invoke(frame);

    /// <summary>
    /// 给发起者回一条通知（原版 <c>sub_1403EB490</c> 的调用形态：
    /// 目标 = 发起会话，正文 = 本地化文案）。
    /// </summary>
    /// <param name="id">文案号（编号已取证，正文为自拟）。</param>
    /// <param name="args">文案参数。</param>
    public void ReplyToIssuer(GmMessageId id, params object?[] args)
    {
        SendToIssuer(GmCommandProtocol.BuildNoticeFrame(GmMessageCatalog.Text(id, args)));
    }

    /// <summary>
    /// 按角色名找目标 —— 照抄原版的<b>四重门</b>：
    /// 对象状态 = 3、类型 ∈ {1,6}、关闭计数 ≤ 0、非 MapServerMoveQuit。
    /// </summary>
    /// <remarks>
    /// 本仓的对象镜像用 <see cref="GameObjectProperties"/> 的偏移登记表达这四重门：
    /// <c>Connected(+24) == 3</c> / <c>Type(+128) ∈ {1,6}</c> /
    /// <c>CloseCount(+30) ≤ 0</c> / <c>MapServerMoveQuit(+3432) == 0</c>。
    /// 缺对象镜像时只用会话态（<c>SessionState.InGame</c>）近似。
    /// </remarks>
    public GmCommandTarget? FindTarget(string characterName)
    {
        if (string.IsNullOrEmpty(characterName) || ResolveTarget is null)
        {
            return null;
        }

        GmCommandTarget? target = ResolveTarget(characterName);
        if (target is null)
        {
            return null;
        }

        GameObject? go = target.Object ?? ResolveObject?.Invoke(target.Session);
        if (go is not null)
        {
            if (go.TryGet("Connected", out object? connected)
                && connected is int conn
                && conn != 3)
            {
                return null;
            }

            if (go.TryGet("Type", out object? type)
                && type is ushort objType
                && objType != 1
                && objType != 6)
            {
                return null;
            }

            if (go.CheckBounds(GameObjectProperties.CloseCount, 1)
                && (sbyte)go.Shadow(GameObjectProperties.CloseCount)[0] > 0)
            {
                return null;
            }

            if (go.TryGet("MapServerMoveQuit", out object? moving)
                && moving is bool mv
                && mv)
            {
                return null;
            }
        }
        else if (target.Session.State != SessionState.InGame)
        {
            return null;
        }

        return new GmCommandTarget { Session = target.Session, Object = go };
    }
}

/// <summary>
/// 原版通知文案号 —— 即 <c>sub_1403BBE00(&amp;off_14421A090, 语言, 编号)</c> 的<b>第三参数</b>
/// （原版文案正文在运行期语言文件里，<b>未取证</b>；编号本身已取证）。
/// </summary>
internal enum GmMessageId
{
    /// <summary>
    /// 编号 0 —— <b>通用退场文案</b>（原版各命令各有自己的编号，见其余成员）。
    /// 原版文案正文在运行期语言文件里（未取证），本条是自拟退场文案。
    /// </summary>
    PermissionDenied = 0,

    /// <summary>编号 72 —— AddPoint 点数不足。</summary>
    AddPointNotEnough = 72,

    /// <summary>编号 73 —— AddPoint 费用不足。</summary>
    AddPointNotEnoughMoney = 73,

    /// <summary>编号 74 —— AddPoint 成功。</summary>
    AddPointDone = 74,

    /// <summary>编号 75 —— PKClear 未开启。</summary>
    PkClearDisabled = 75,

    /// <summary>编号 76 —— PKClear 条件不满足（PK 等级 ≤ 3）。</summary>
    PkClearBadState = 76,

    /// <summary>编号 77 —— PKClear 费用不足。</summary>
    PkClearNotEnoughMoney = 77,

    /// <summary>编号 78 —— PKClear 成功。</summary>
    PkClearDone = 78,

    /// <summary>编号 79 —— Money 未开启。</summary>
    MoneyDisabled = 79,

    /// <summary>编号 80 —— Money 参数非法。</summary>
    MoneyBadArgument = 80,

    /// <summary>编号 103 —— Disconnect 权限不足。</summary>
    DisconnectPermission = 103,

    /// <summary>编号 104 —— Disconnect 找不到目标。</summary>
    DisconnectTargetNotFound = 104,

    /// <summary>编号 110 —— SetMoney 权限不足。</summary>
    SetMoneyPermission = 110,

    /// <summary>编号 111 —— SetMoney 找不到目标。</summary>
    SetMoneyTargetNotFound = 111,

    /// <summary>编号 112 —— SetMoney 参数非法。</summary>
    SetMoneyBadArgument = 112,

    /// <summary>编号 519 —— ClearInvent 未开启。</summary>
    ClearInventDisabled = 519,

    /// <summary>编号 520 —— ClearInvent 费用不足。</summary>
    ClearInventNotEnoughMoney = 520,

    /// <summary>编号 521 —— ClearInvent 成功。</summary>
    ClearInventDone = 521,

    /// <summary>编号 523 —— ClearExtInvent 未开启。</summary>
    ClearExtInventDisabled = 523,

    /// <summary>编号 524 —— ClearExtInvent 费用不足。</summary>
    ClearExtInventNotEnoughMoney = 524,

    /// <summary>编号 525 —— ClearExtInvent 成功。</summary>
    ClearExtInventDone = 525,

    /// <summary>编号 527 —— PkSet 权限不足。</summary>
    PkSetPermission = 527,

    /// <summary>编号 528 —— PkSet 找不到目标。</summary>
    PkSetTargetNotFound = 528,

    /// <summary>编号 529 —— PkSet 参数非法。</summary>
    PkSetBadArgument = 529,

    /// <summary>编号 530 —— PkSet 成功。</summary>
    PkSetDone = 530,

    /// <summary>编号 532 —— Setlvl 权限不足。</summary>
    SetLevelPermission = 532,

    /// <summary>编号 533 —— Setlvl 找不到目标。</summary>
    SetLevelTargetNotFound = 533,

    /// <summary>编号 534 —— Setlvl 参数非法。</summary>
    SetLevelBadArgument = 534,

    /// <summary>编号 535 —— Setlvl 通知目标。</summary>
    SetLevelNotifyTarget = 535,

    /// <summary>编号 536 —— Setlvl 回执。</summary>
    SetLevelDone = 536,

    /// <summary>编号 538 —— SetMasterlvl 权限不足。</summary>
    SetMasterLevelPermission = 538,

    /// <summary>编号 539 —— SetMasterlvl 找不到目标。</summary>
    SetMasterLevelTargetNotFound = 539,

    /// <summary>编号 540 —— SetMasterlvl 参数非法。</summary>
    SetMasterLevelBadArgument = 540,

    /// <summary>编号 541 —— SetMasterlvl 通知目标。</summary>
    SetMasterLevelNotifyTarget = 541,

    /// <summary>编号 542 —— SetMasterlvl 回执。</summary>
    SetMasterLevelDone = 542,

    /// <summary>编号 610 —— BlockChat 未开启。</summary>
    BlockChatDisabled = 610,

    /// <summary>编号 611 —— BlockChat 费用不足。</summary>
    BlockChatNotEnoughMoney = 611,

    /// <summary>编号 612 —— BlockChat 成功。</summary>
    BlockChatDone = 612,

    /// <summary>编号 613 —— UnBlockChat 未开启。</summary>
    UnBlockChatDisabled = 613,

    /// <summary>编号 614 —— UnBlockChat 费用不足。</summary>
    UnBlockChatNotEnoughMoney = 614,

    /// <summary>编号 615 —— UnBlockChat 成功。</summary>
    UnBlockChatDone = 615,

    /// <summary>编号 646 —— ClearMuunInvent 未开启。</summary>
    ClearMuunInventDisabled = 646,

    /// <summary>编号 647 —— ClearMuunInvent 费用不足。</summary>
    ClearMuunInventNotEnoughMoney = 647,

    /// <summary>编号 648 —— ClearMuunInvent 成功。</summary>
    ClearMuunInventDone = 648,

    /// <summary>编号 761 —— SetRuud 权限不足。</summary>
    SetRuudPermission = 761,

    /// <summary>编号 762 —— SetRuud 找不到目标。</summary>
    SetRuudTargetNotFound = 762,

    /// <summary>编号 763 —— SetRuud 参数非法。</summary>
    SetRuudBadArgument = 763,

    /// <summary>编号 869 —— Kick 未开启。</summary>
    KickDisabled = 869,

    /// <summary>编号 870 —— Kick 找不到目标。</summary>
    KickTargetNotFound = 870,

    /// <summary>编号 717 —— 账号被锁（发本命令时账号处于锁定态）。</summary>
    AccountLocked = 717,
}

/// <summary>
/// 通知文案表 —— 把 <see cref="GmMessageId"/> 翻成可发出去的正文。
///
/// <para><b>★ 原版文案正文未取证</b>（在运行期语言文件里），本表是<b>自拟文案</b>；
/// <b>编号与触发分支是照抄原版的</b>。生产接线时应改为从语言表取原文。</para>
/// </summary>
internal static class GmMessageCatalog
{
    /// <summary>取文案。</summary>
    public static string Text(GmMessageId id, params object?[] args)
    {
        string template = id switch
        {
            GmMessageId.PermissionDenied => "[GM] Permission denied.",
            GmMessageId.AddPointNotEnough => "[GM] Not enough stat points.",
            GmMessageId.AddPointNotEnoughMoney => "[GM] Not enough money.",
            GmMessageId.AddPointDone => "[GM] Stat points added: {0}.",
            GmMessageId.PkClearDisabled => "[GM] PK clear is disabled.",
            GmMessageId.PkClearBadState => "[GM] PK state does not allow clearing.",
            GmMessageId.PkClearNotEnoughMoney => "[GM] Not enough money (need {0}).",
            GmMessageId.PkClearDone => "[GM] PK cleared.",
            GmMessageId.MoneyDisabled => "[GM] Money command is disabled.",
            GmMessageId.MoneyBadArgument => "[GM] Invalid money amount.",
            GmMessageId.DisconnectPermission => "[GM] Permission denied.",
            GmMessageId.DisconnectTargetNotFound => "[GM] Target not found.",
            GmMessageId.SetMoneyPermission => "[GM] Permission denied.",
            GmMessageId.SetMoneyTargetNotFound => "[GM] Target not found.",
            GmMessageId.SetMoneyBadArgument => "[GM] Invalid amount.",
            GmMessageId.ClearInventDisabled => "[GM] Clear inventory is disabled.",
            GmMessageId.ClearInventNotEnoughMoney => "[GM] Not enough money (need {0}).",
            GmMessageId.ClearInventDone => "[GM] Inventory cleared.",
            GmMessageId.ClearExtInventDisabled => "[GM] Clear extended inventory is disabled.",
            GmMessageId.ClearExtInventNotEnoughMoney => "[GM] Not enough money (need {0}).",
            GmMessageId.ClearExtInventDone => "[GM] Extended inventory cleared.",
            GmMessageId.PkSetPermission => "[GM] Permission denied.",
            GmMessageId.PkSetTargetNotFound => "[GM] Target not found.",
            GmMessageId.PkSetBadArgument => "[GM] Invalid PK level.",
            GmMessageId.PkSetDone => "[GM] PK level: {0}.",
            GmMessageId.SetLevelPermission => "[GM] Permission denied.",
            GmMessageId.SetLevelTargetNotFound => "[GM] Target not found.",
            GmMessageId.SetLevelBadArgument => "[GM] Invalid level.",
            GmMessageId.SetLevelNotifyTarget => "[GM] Your level has been changed.",
            GmMessageId.SetLevelDone => "[GM] Level set to {0}.",
            GmMessageId.SetMasterLevelPermission => "[GM] Permission denied.",
            GmMessageId.SetMasterLevelTargetNotFound => "[GM] Target not found.",
            GmMessageId.SetMasterLevelBadArgument => "[GM] Invalid master level.",
            GmMessageId.SetMasterLevelNotifyTarget => "[GM] Your master level has been changed.",
            GmMessageId.SetMasterLevelDone => "[GM] Master level set to {0}.",
            GmMessageId.BlockChatDisabled => "[GM] Block chat is disabled.",
            GmMessageId.BlockChatNotEnoughMoney => "[GM] Not enough money (need {0}).",
            GmMessageId.BlockChatDone => "[GM] Chat blocked: {0}.",
            GmMessageId.UnBlockChatDisabled => "[GM] Unblock chat is disabled.",
            GmMessageId.UnBlockChatNotEnoughMoney => "[GM] Not enough money (need {0}).",
            GmMessageId.UnBlockChatDone => "[GM] Chat unblocked: {0}.",
            GmMessageId.ClearMuunInventDisabled => "[GM] Clear muun inventory is disabled.",
            GmMessageId.ClearMuunInventNotEnoughMoney => "[GM] Not enough money (need {0}).",
            GmMessageId.ClearMuunInventDone => "[GM] Muun inventory cleared.",
            GmMessageId.SetRuudPermission => "[GM] Permission denied.",
            GmMessageId.SetRuudTargetNotFound => "[GM] Target not found.",
            GmMessageId.SetRuudBadArgument => "[GM] Invalid amount.",
            GmMessageId.KickDisabled => "[GM] Kick is disabled.",
            GmMessageId.KickTargetNotFound => "[GM] Target not found.",
            GmMessageId.AccountLocked => "[GM] Account is locked.",
            _ => "[GM] Command executed.",
        };

        if (args.Length == 0)
        {
            return template;
        }

        try
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, template, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }
}
