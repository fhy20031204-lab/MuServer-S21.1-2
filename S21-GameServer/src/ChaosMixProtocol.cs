namespace MuServer.GameServer;

/// <summary>
/// S21 <b>混沌合成机</b>（<c>CChaosBox::CGChaosMixRecv</c>）—— 原版 <c>sub_1402F4730</c>
/// （412 行伪码）。客户端入口 = <b>CG <c>0x86</c> / 子码 <c>0x91</c></b>
/// （分发器 <c>sub_1404162C0</c> @<c>0x140417E65</c>；覆盖账里长期是「L1 有名」）。
///
/// <para><b>本类交付什么</b>：① 帧形（合成序号 u16 @帧[3]、子码 u8 @帧[6]）；
/// ② **完整的分派表**（35 个合成序号 → 原生执行体地址，逐条取自 switch 的 case 标签）；
/// ③ **12 道门的前 7 道**（全部落在本仓已建模的对象字段上）。</para>
///
/// <para><b>★ 本类不交付什么（如实登记）</b>：35 个合成执行体<b>一个都没接</b>；
/// 门 8~12 依赖三个**未建模的指针域**（<c>obj+5696</c> 的合成箱主、<c>obj+5192</c> 的账号门、
/// <c>obj+5360</c> 的反重复旗），原版对它们的第一判据都是「指针为空 ⇒ 静默 return」，
/// 本仓同样按「空」处理 ⇒ 门链目前停在门 8。<b>所以接上之后的对外可观测行为与接线前一致</b>，
/// 这一步是「表 + 门序」落地，不是可用功能 —— 别把它读成 0x86/0x91 已闭环。</para>
///
/// <para><b>门序（照抄 <c>sub_1402F4730</c> 开头的 12 个 if）</b>：
/// ① <c>obj[6] == 3</c>（连接态）· ② <c>obj+128</c>(Type) ∈ {1,6} · ③ <c>obj+30</c>(CloseCount) ≤ 0 ·
/// ④ <c>obj+3432</c>(MapServerMoveQuit) == 0 · ⑤ <c>obj+1276</c>(ChaosLock) == 0 ·
/// ⑥ <c>obj+1396</c>(PShopOpen) == 0 · ⑦ <c>(InterfaceWord &amp; 3) != 0 ∧ (InterfaceWord &amp; 0xFFC0) == 0x1C0</c>
/// （= 混沌机界面已开）· ⑧~⑫ 三个未建模指针域 + 其探针。</para>
/// </summary>
internal static class ChaosMixProtocol
{
    /// <summary>CG 一级码 —— <c>CGChaosMixRecv</c>。</summary>
    public const byte CgChaosMix = 0x86;

    /// <summary>CG 子码 —— 原版 <c>case 0x91</c>。</summary>
    public const byte CgChaosMixSub = 0x91;

    /// <summary>合成序号在帧里的偏移（<b>u16 LE</b>，原版 <c>*(_WORD *)(a2 + 3)</c>）。</summary>
    public const int MixIndexOffset = 3;

    /// <summary>子码在帧里的偏移（u8，原版 <c>*(_BYTE *)(a2 + 6)</c>）；<c>&gt; 1</c> 走另一条路。</summary>
    public const int SubCodeOffset = 6;

    /// <summary>混沌机界面已开时 <see cref="ClientSession.InterfaceWord"/> 的高位形态（<c>&amp; 0xFFC0 == 0x1C0</c>）。</summary>
    public const uint ChaosInterfacePattern = 0x1C0;

    /// <summary>门判决。</summary>
    internal enum GateVerdict
    {
        /// <summary>前 7 道门全过，进入分派（原版随后还要过 5 道未建模门）。</summary>
        Pass,
        /// <summary>① 连接态不是 3。</summary>
        NotConnected,
        /// <summary>② <c>Type</c> 不是 1 / 6。</summary>
        WrongType,
        /// <summary>③ <c>CloseCount &gt; 0</c>。</summary>
        Closing,
        /// <summary>④ <c>MapServerMoveQuit</c> 置位。</summary>
        MapServerMoveQuit,
        /// <summary>⑤ <c>ChaosLock</c> 非 0（上一次合成还没收尾）。</summary>
        BoxLocked,
        /// <summary>⑥ <c>PShopOpen</c> 置位（个人商店开着）。</summary>
        PersonalShopOpen,
        /// <summary>⑦ 界面字不是「混沌机已开」形态。</summary>
        InterfaceClosed,
        /// <summary>⑧ 合成箱主指针为空（未建模域；原版同样静默 return）。</summary>
        NoBoxOwner,
        /// <summary>⑨ 箱主探针 <c>sub_14001E680(…, 7)</c> 未过（未建模域）。</summary>
        BoxOwnerProbeFailed,
        /// <summary>⑩ 账号门指针为空或 <c>+1 == 1</c>（未建模域）。</summary>
        AccountGateClosed,
        /// <summary>⑪ 反重复旗为 1 ⇒ 原版打 <c>[AntiDup][rev:6699362814]</c> 并 <c>CloseClient</c>。</summary>
        AntiDuplicate,
    }

    /// <summary>
    /// 门链输入 —— 全部来自本仓已建模的对象字段（门 1~7）+ 三个未建模指针域的**布尔投影**（门 8~11）。
    /// </summary>
    internal readonly record struct GateState(
        int ConnectedState,
        int Type,
        sbyte CloseCount,
        bool MapServerMoveQuit,
        bool BoxLocked,
        bool PersonalShopOpen,
        uint InterfaceWord,
        bool HasBoxOwner,
        bool BoxOwnerProbe,
        bool HasAccountGate,
        int AccountGateFlag,
        bool AntiDuplicateFlag);

    /// <summary>门链判决（纯函数，顺序不可换）。</summary>
    public static GateVerdict Evaluate(GateState s)
    {
        if (s.ConnectedState != 3) { return GateVerdict.NotConnected; }
        if (s.Type is not (1 or 6)) { return GateVerdict.WrongType; }
        if (s.CloseCount > 0) { return GateVerdict.Closing; }
        if (s.MapServerMoveQuit) { return GateVerdict.MapServerMoveQuit; }
        if (s.BoxLocked) { return GateVerdict.BoxLocked; }
        if (s.PersonalShopOpen) { return GateVerdict.PersonalShopOpen; }
        if ((s.InterfaceWord & 3u) == 0 || (s.InterfaceWord & 0xFFC0u) != ChaosInterfacePattern)
        {
            return GateVerdict.InterfaceClosed;
        }

        if (!s.HasBoxOwner) { return GateVerdict.NoBoxOwner; }
        if (!s.BoxOwnerProbe) { return GateVerdict.BoxOwnerProbeFailed; }
        if (!s.HasAccountGate || s.AccountGateFlag == 1) { return GateVerdict.AccountGateClosed; }
        if (s.AntiDuplicateFlag) { return GateVerdict.AntiDuplicate; }
        return GateVerdict.Pass;
    }

    /// <summary>合成序号 → 原生执行体（<see cref="Mode"/> 只在同一执行体按序号分工时非零）。</summary>
    internal readonly record struct MixHandler(int MixIndex, string NativeHandler, int Mode);

    /// <summary>
    /// <b>完整分派表</b> —— 逐条取自 <c>sub_1402F4730</c> 的 <c>switch (*(_WORD *)(a2 + 3))</c>。
    /// 序号 <c>0x1F6</c>(502)、<c>0xFA6</c>(4006)、<c>0xFA7</c>(4007) 是 switch 之外的三个特殊支，
    /// 一并列入（<see cref="Mode"/> 标出它们与主 switch 的差别）。
    /// </summary>
    public static readonly IReadOnlyList<MixHandler> Handlers = new MixHandler[]
    {
        new(0x02, "sub_1402E38E0", 0),
        new(0x06, "sub_1402E4780", 0),
        new(0x08, "sub_1402E5BC0", 0),
        new(0x0F, "sub_1402E6A60", 0),
        new(0x10, "sub_1402E6A60", 1),
        new(0x11, "sub_1402E73D0", 0),
        new(0x12, "sub_1402E7DE0", 0),
        new(0x18, "sub_1402E53F0", 0),
        new(0x19, "sub_1402E8460", 0),
        new(0x1A, "sub_1402E8AD0", 0),
        new(0x1B, "sub_1402E9110", 0),
        new(0x1C, "sub_1402E97F0", 0),
        new(0x1E, "sub_1402EA070", 0),
        new(0x1F, "sub_1402EA070", 1),
        new(0x20, "sub_1402EA070", 2),
        new(0x21, "sub_1402EACC0", 0),
        new(0x22, "sub_1402EB6F0", 0),
        new(0x23, "（内联：sub_14048E280 20B + ChaosLock=0）", 0),
        new(0x24, "sub_1402EBF00", 0),
        new(0x25, "sub_1402EC4A0", 0),
        new(0x26, "sub_1402ECB60", 0),
        new(0x29, "sub_1402ED4F0", 0),
        new(0x2E, "sub_1402EDA70", 0),
        new(0x2F, "sub_1402EDFC0", 0),
        new(0x30, "sub_1402EF100", 0),
        new(0x33, "sub_1402EF6A0", 0),
        new(0x34, "sub_1402EFF60", 0),
        new(0x36, "sub_1402F0540", 0),
        new(0x37, "sub_140195410", 0),
        new(0x39, "sub_1402F0AB0", 0),
        new(0x3C, "sub_1402F1340", 0),
        new(0x4C, "sub_1402F18B0", 0),
        new(0x86, "sub_1402F1D00", 0),
        new(0x87, "sub_1402F2260", 0),          // ★ Archangel 升级合成（R167 的表 = ArchangelUpgradeMixTable）
        new(0x1F6, "sub_1402A4A10", 1),         // 502：switch 之外的独立支
        new(0xFA6, "sub_1402EE860", 2),         // 4006：n502-4006 < 2 支
        new(0xFA7, "sub_1402EE860", 2),         // 4007：同上
    };

    /// <summary>按合成序号查执行体；未登记 ⇒ false（原版走 <c>default: goto LABEL_84</c>）。</summary>
    public static bool TryGetHandler(int mixIndex, out MixHandler handler)
    {
        foreach (MixHandler candidate in Handlers)
        {
            if (candidate.MixIndex == mixIndex)
            {
                handler = candidate;
                return true;
            }
        }

        handler = default;
        return false;
    }

    /// <summary>帧是否属于本族：<c>[2] == 0x86</c> ∧ <c>[3] == 0x91</c>。</summary>
    public static bool IsChaosMixFrame(ReadOnlySpan<byte> frame)
        => frame.Length > 3 && frame[2] == CgChaosMix && frame[3] == CgChaosMixSub;

    /// <summary>取合成序号（u16 LE @帧[3]）与子码（u8 @帧[6]）；帧过短 ⇒ false。</summary>
    public static bool TryParse(ReadOnlySpan<byte> frame, out int mixIndex, out int subCode)
    {
        mixIndex = 0;
        subCode = 0;
        if (frame.Length <= SubCodeOffset)
        {
            return false;
        }

        mixIndex = frame[MixIndexOffset] | (frame[MixIndexOffset + 1] << 8);
        subCode = frame[SubCodeOffset];
        return true;
    }
}
