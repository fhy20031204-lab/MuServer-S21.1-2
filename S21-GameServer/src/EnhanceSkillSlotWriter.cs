namespace MuServer.GameServer;

/// <summary>
/// 强化 / 被动技能 <b>槽写器</b> —— 原版 <c>sub_14045D970</c>（73 行伪码），
/// 即 <c>CSkillManager::AddEnhanceSkill</c> / <c>AddEnhancePassiveSkill</c> 的最后一步。
///
/// <para><b>★ 32B 槽的真实字段（本仓只建模前五个）</b>：</para>
/// <list type="bullet">
/// <item><c>+8</c> u8 <b>等级</b> ← <c>a4</c> ⇒ <see cref="GameObjectEnhanceSkillSlot.Level"/></item>
/// <item><c>+10</c> u16 <b>映射技能号</b> ← 表查结果 ⇒ <see cref="GameObjectEnhanceSkillSlot.MatchIndex"/></item>
/// <item><c>+12</c> u16 <b>技能号</b> ← <c>n300</c> ⇒ <see cref="GameObjectEnhanceSkillSlot.SkillIndex"/></item>
/// <item><c>+14</c> u8 <b>组</b> ← <c>a5</c> ⇒ <see cref="GameObjectEnhanceSkillSlot.Group"/></item>
/// <item><c>+16</c> u16 <b>定义标记</b> ← <c>n0xBB7</c>（<c>0xFFFF</c> = 空槽）
/// ⇒ <see cref="GameObjectEnhanceSkillSlot.DefinitionMarker"/></item>
/// <item><c>+20</c> i32 定义号 ← 技能表 <c>+260</c>（越界 ⇒ <c>-1</c>）—— <b>未建模</b></item>
/// <item><c>+24</c> i32 = <c>定义号 + 定义号/2</c> —— <b>未建模</b></item>
/// </list>
///
/// <para><b>覆盖门（照抄）</b>：<c>*(u16*)(slot+12) != 0xFFFF ∧ key &lt; 300 ⇒ return 0</c>
/// —— 已占用的槽只允许 <c>key ≥ 300</c> 的技能覆盖。</para>
///
/// <para><b>★ 未取证边界</b>：映射技能号在原版要走两级表查
/// （<c>sub_1403B39C0(slot, key, class)</c> 取 <c>+116</c>；失败再走
/// <c>sub_14028B6F0(qword_147122940, key, class, group)</c> 取 <c>+196</c>），
/// 两表都不在伪码快照的可解析范围内 ⇒ 本仓按原版**最后一条兜底支**取 <c>mappedIndex = key</c>。
/// 定义号两字段（<c>+20</c>/<c>+24</c>）依赖同一张技能表，同样未建模。</para>
/// </summary>
internal static class EnhanceSkillSlotWriter
{
    /// <summary>技能号上界（原版 <c>0xBB8</c>）；越界的记录不查表。</summary>
    public const int SkillIndexCeiling = 0xBB8;

    /// <summary>覆盖门的下界 —— 已占用槽只接受 <c>key ≥ 300</c>（原版 <c>n300 &lt; 300</c> 才拦）。</summary>
    public const int OverwriteKeyFloor = 300;

    /// <summary>空槽形态（原版初始化：三个 <c>-1</c> + 等级 0 + 标记 <c>0xFFFF</c>）。</summary>
    public static GameObjectEnhanceSkillSlot EmptySlot { get; } = new(
        GameObjectEnhanceSkillSlot.Empty,
        GameObjectEnhanceSkillSlot.Empty,
        GameObjectEnhanceSkillSlot.Empty,
        0,
        GameObjectEnhanceSkillSlot.DefinitionFree);

    /// <summary>
    /// 槽写 —— 原版 <c>sub_14045D970</c> 的前五字段 + 覆盖门。
    /// </summary>
    /// <param name="slot">目标槽（值语义，返回新槽）。</param>
    /// <param name="skillIndex">技能号（原版 <c>n300</c> / 槽 <c>+12</c>）。</param>
    /// <param name="level">等级（槽 <c>+8</c>）。</param>
    /// <param name="group">组（槽 <c>+14</c>）。</param>
    /// <param name="definitionMarker">定义标记（槽 <c>+16</c>；<c>0xFFFF</c> = 空）。</param>
    /// <param name="mappedIndex">映射技能号（槽 <c>+10</c>）；传 <c>null</c> = <paramref name="skillIndex"/>（原版兜底支）。</param>
    /// <returns>写入后的槽；覆盖门命中 ⇒ 原样返回 <paramref name="slot"/>，<paramref name="written"/> 为 false。</returns>
    public static GameObjectEnhanceSkillSlot Write(
        GameObjectEnhanceSkillSlot slot,
        int skillIndex,
        int level,
        int group,
        int definitionMarker,
        int? mappedIndex,
        out bool written)
    {
        // 原版：`if (*(WORD*)(slot+12) != 0xFFFF && n300 < 300) return 0;`
        if (slot.SkillIndex != GameObjectEnhanceSkillSlot.Empty && skillIndex < OverwriteKeyFloor)
        {
            written = false;
            return slot;
        }

        written = true;
        return slot with
        {
            Level = level,
            MatchIndex = mappedIndex ?? skillIndex,
            SkillIndex = skillIndex,
            Group = group,
            DefinitionMarker = definitionMarker,
        };
    }

    /// <summary>
    /// 装载时的去重门 —— 原版 <c>AddEnhanceSkill</c> 的 <c>#5 GetSkill error</c>：
    /// <c>sub_140465260</c> 在 120/40 槽里按「<c>SkillIndex</c> 或 <c>MatchIndex</c> 命中 ∧ 组命中」
    /// 找到同一条就拒写。本仓复用 <see cref="EnhanceSkillPassiveProtocol.FindSlot"/>（同一算法）。
    /// </summary>
    public static bool AlreadyPresent(
        GameObjectEnhanceSkillSlot[] slots, int skillIndex, int group,
        EnhanceSkillPassiveProtocol.MasterHeaderProbe isValidMasterHeader)
        => EnhanceSkillPassiveProtocol.FindSlot(slots, skillIndex, group, isValidMasterHeader) >= 0;
}
