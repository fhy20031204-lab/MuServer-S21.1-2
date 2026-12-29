namespace MuServer.GameServer;

/// <summary>
/// ★ <b>CG 内码 <c>0x59</c> 的子码族</b>（分发器 <c>sub_1404162C0</c> 第 465-481 行
/// <c>case 89LL: switch (帧[3])</c>）里的 <c>/03 = PlayGuide 确认</c>
/// （实现体 <c>sub_1404160F0</c>，25 行；底稿 <c>build/gs-gap-20261030/0x1404160F0.txt</c>）。
///
/// <para><b>实现体全文语义</b>：</para>
/// <code>
/// if ( index &lt;= 0x658F )
///   obj = 对象表[index];
///   if ( obj+24 == 3 )                       // 玩家
///     if ( (BYTE)word_14A07BF40 != 0 )       // 引导表开关（表本身是 u16 数组，byte[0] = 开关）
///     {
///       level = *(u16*)(pkt + 4);
///       if ( *(u16*)(obj + 4064) == level )  // PlayGuideLevel
///         *(BYTE*)(obj + 4066) = 1;          // PlayGuideCheck ← 确认位
///     }
/// </code>
///
/// <para><b>两个字段本仓早有</b>（`GameObjectProperties` 的 <c>PlayGuideLevel</c>(4064, U16) /
/// <c>PlayGuideCheck</c>(4066, Bool)）—— 此前**没有任何读写者**，本轮起由本 handler 成为它们的第一对
/// 生产读写点。</para>
///
/// <para><b>★ 开关为什么默认 false 而不是猜 1</b>：<c>word_14A07BF40</c> 由 XML 装载器
/// <c>sub_140415C20(a1, FileName)</c> 解析后置 <c>LOBYTE(word_14A07BF40) = v16</c>（该函数 304 行，是
/// 「解析失败 ⇒ 0」的形状；编排器 <c>0x14043B140</c> L43 用配置路径调它）。而**部署树 <c>Data/</c> 下没有
/// 这份 PlayGuide XML**（全树搜 <c>*guide*</c> 无命中）⇒ 同一份件喂给原版，开关也是 0 ⇒ **本仓默认 false
/// 与现网件同行为**（不是「本仓没做所以关」，是「这份件里它就是关的」）。要打开它得先把那份 XML 补进
/// <c>Data/</c> 并实现装载器 —— 那是一件独立的工作，登记在总账里。</para>
/// </summary>
internal static class PlayGuideProtocol
{
    /// <summary>子码：引导确认（<c>sub_1404160F0</c>）。</summary>
    public const byte SubGuideConfirm = 0x03;

    /// <summary>子码：技能动作校验（<c>sub_140483F40</c>；<c>v7</c> 分支值未定案 ⇒ 只登记）。</summary>
    public const byte SubSkillActionCheck = 0x01;

    /// <summary>
    /// 引导表开关（原版 <c>word_14A07BF40[0]</c>，由 <c>sub_140415C20</c> 从 PlayGuide XML 置位）。
    /// 部署树没有那份 XML ⇒ 现网为 false；给了件再打开（见类型注释）。
    /// </summary>
    public static bool Enabled { get; set; }

    /// <summary>确认帧的最短长度：要摸到 <c>[4..5]</c> 的回显等级。</summary>
    public const int ConfirmMinFrameLength = 6;

    /// <summary>回显等级 = <c>[4] | [5] &lt;&lt; 8</c>（一手：<c>*(u16*)(pkt + 4)</c>）。</summary>
    public static bool TryParseConfirm(ReadOnlySpan<byte> frame, out int echoedLevel)
    {
        echoedLevel = 0;
        if (frame.Length < ConfirmMinFrameLength)
        {
            return false;
        }

        echoedLevel = frame[4] | (frame[5] << 8);
        return true;
    }

    /// <summary>确认判据：开关开 <b>且</b> 回显等级 == <c>obj+4064</c>（一手：两个条件的合取）。</summary>
    public static bool ShouldConfirm(bool enabled, int objectGuideLevel, int echoedLevel)
        => enabled && objectGuideLevel == echoedLevel;

    // ---- 观测计数 ----

    /// <summary>0x59 各子码被分发进来的次数（按子码记账另计见下）。</summary>
    public static int FramesParsed { get; internal set; }

    /// <summary>子码 03 解析成功的次数（帧长够、回显等级取到）。</summary>
    public static int ConfirmParsed { get; internal set; }

    /// <summary>子码 03 真的把 <c>PlayGuideCheck</c> 置 1 的次数。</summary>
    public static int ConfirmApplied { get; internal set; }

    /// <summary>子码 03 因「开关关 / 等级不符 / 玩家像缺失」未落笔的次数（原生同形：静默）。</summary>
    public static int ConfirmIgnored { get; internal set; }

    /// <summary>子码 01/04 落在未建模件上的次数（v7 分支值 / DS 保存帧）。</summary>
    public static int StalledOnModel { get; internal set; }

    /// <summary>未知子码（原生打 <c>[PackUnk] - Head[0x59] Sub[%X]</c>）的次数。</summary>
    public static int UnknownSubCodes { get; internal set; }

    /// <summary>帧太短（连子码/回显等级都摸不到）的次数。</summary>
    public static int ParseFailures { get; internal set; }

    public static void ResetCounters()
    {
        FramesParsed = 0;
        ConfirmParsed = 0;
        ConfirmApplied = 0;
        ConfirmIgnored = 0;
        StalledOnModel = 0;
        UnknownSubCodes = 0;
        ParseFailures = 0;
    }
}
