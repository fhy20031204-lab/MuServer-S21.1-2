using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// ★ <b>建角上限表</b>（第九十九轮）—— 原版 <c>Data/Character/CharacterCreationLimit.xml</c> 的忠实装载器。
///
/// <para><b>取证</b>（一手伪码 + 运行期 RPM + 部署件三方对撞）：</para>
/// <list type="number">
/// <item>装载器 = <c>sub_1401D6800</c>（XML 手写 DOM）：属性 <c>Enable</c> → <c>byte_14089E0B8</c>、
///       属性 <c>MaxCharacterCreateLimit</c> → <c>dword_14089E0BC</c>（strtol，缺文件/缺属性 = 0）。</item>
/// <item>读点 ① 建角 handler <c>sub_14041DCA0</c>：<c>State==2 且 (!Enable || 当前角数 ≤ Limit)</c> 才受理建角；
///       ② 角色列表回帧构造 <c>sub_1403469C0</c> 一族：把 Limit 写进 <c>C4 A0 53</c> 的 <b>帧[11]</b>
///       （客户端用它渲染可建角数）。</item>
/// <item>★ 真机坐实：部署包 <c>CharacterCreationLimit.xml</c> = <c>Enable="1" MaxCharacterCreateLimit="5"</c>，
///       与运行中 GS 的只读 RPM（dword=5）及 S2C 解密金标列表帧的 <c>帧[11]=5</c> 三方一致
///       （第九十八轮第一场金标对拍由此抓出重写版硬编码 0 的真分歧）。</item>
/// </list>
///
/// <para><b>忠实边界</b>：文件缺席/属性缺席 ⇒ 0（原版 strtol 缺省路径同形）；Enable 只作用于建角门，
/// 列表帧 [11] 无论 Enable 与否都发 Limit 值（读点②不判 Enable）。</para>
/// </summary>
internal sealed class CharacterCreationLimitTable
{
    /// <summary>共享实例（<see cref="GameServerHost"/> 启动装载；金标台架按向量语义注入）。</summary>
    public static CharacterCreationLimitTable? Shared { get; private set; }

    /// <summary>Enable 属性（建角门开关；列表帧 [11] 不判它）。</summary>
    public bool Enable { get; }

    /// <summary>MaxCharacterCreateLimit（建角上限；缺文件/缺属性 = 0，与原版 strtol 缺省同形）。</summary>
    public byte MaxLimit { get; }

    internal CharacterCreationLimitTable(bool enable, byte maxLimit)
    {
        Enable = enable;
        MaxLimit = maxLimit;
    }

    public static void Install(CharacterCreationLimitTable? table) => Shared = table;

    /// <summary>装载部署件。解析失败/文件缺失 ⇒ Enable=false、Limit=0（与原版缺省同形），由调用方决定是否告警。</summary>
    public static CharacterCreationLimitTable Load(string path, ServerLog? log)
    {
        try
        {
            var root = XDocument.Load(path).Root
                ?? throw new InvalidDataException("missing root element");
            bool enable = (bool?)root.Attribute("Enable") ?? false;
            int limit = (int?)root.Attribute("MaxCharacterCreateLimit") ?? 0;
            if (limit is < 0 or > byte.MaxValue)
            {
                throw new InvalidDataException($"MaxCharacterCreateLimit out of byte range: {limit}");
            }

            var table = new CharacterCreationLimitTable(enable, (byte)limit);
            log?.Info($"[CharacterCreationLimit] loaded Enable={enable} MaxCharacterCreateLimit={limit} ({path})");
            return table;
        }
        catch (Exception ex)
        {
            log?.Warn($"[CharacterCreationLimit] load failed ({path}): {ex.Message} ⇒ Enable=false Limit=0");
            return new CharacterCreationLimitTable(false, 0);
        }
    }
}
