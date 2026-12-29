using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// 强化被动树 CG <c>0x7E</c> 码族帧层 + 记账（第四十五轮）。
///
/// <para><b>一手取证（伪码 <c>.ida-mcp/_passive_cghandler.c</c> / <c>_passive_next.c</c> /
/// <c>_slot_find.c</c> / <c>_slot_insert.c</c> / <c>_slot_write.c</c> / <c>_passive_mult.c</c>）</b>：</para>
/// <list type="bullet">
/// <item><b>分派</b>（<c>sub_1404162C0</c> case 126 → 二级 switch 帧[3]）：<c>0x7E 01</c> 主树
///   （<c>sub_14028DD50</c>，本轮未实装）· <c>0x7E 05</c> 加点（<c>sub_14028E230</c>）·
///   <c>0x7E 07</c> 属性确认（<c>sub_14028E880</c>）。</item>
/// <item><b>0x7E 05 入帧</b>：<c>[4]=Group [5]=Index [6]=LvlUp</c>（日志串
///   <c>[Group:%d][Index:%d][LvlUp:%d]</c> 一手）；Class 取自会话 <c>+180</c>(u16)。</item>
///   <item><b>0x7E 07 入帧</b>：<c>[4..13] = 5×u16</c> 属性分配（a2[2..6]）。</item>
/// <item><b>18B 回帧</b>（<c>n92148417 = 0x057E12C1</c> ⇒ <c>C1 12 7E 05</c>）：
///   <c>[4]</c>=结果（1 成功 / 4 无效 / 7 点数不足）· <c>[5]</c>=原版<b>未初始化栈字节</b>（本实装补 0 并登记）·
///   <c>[6..7]</c>=剩余点数（<c>+4372</c> 低 16 位）· <c>[8]</c>=新等级（槽 <c>+8</c>+1）·
///   <c>[9]</c>=Index（被动记录 <c>+8</c>）· <c>[10..13]/[14..17]</c>=值块
///   <c>[lv]/[lv+1]</c> 两槽的<b>原始 4 字节</b>（float 位型原样）。<c>lv+1 = 41</c> 越槽读取原版为
///   越界读（段 1 时越过记录尾）⇒ 本实装补 0 并登记。</item>
/// <item><b>两段式</b>：05 成功后**只有四个特殊技能**（1138/1143/1241/1242）置
///   <c>+4392</c> 待定旗 + <c>+4394</c> 技能号；07 携带 5×u16 分配来确认，
///   <b>服务器校验</b> <c>(int)值块[slotLevel] × (slotLevel+1) == Σ(客户端5值 + 实例基值5)</c>
///   （<c>sub_14028B8C0</c> 返回 float、调用方数值截断 —— Hex-Rays 的位转换显示是烟雾弹），
///   相等 ⇒ 落 buff（<c>sub_140352EE0</c>，本仓未建模）并清旗；不等 ⇒ 只清旗。<b>07 任何路径都不回帧</b>。</item>
/// <item><b>槽位</b>：40 槽 × 32B（会话 <c>+4384</c>）。占位判据 = 标记
///   <c>+16 != 0xFFFF</c> ∨（<c>+12</c> 技能 &lt; 0xBB8 ∧ 大师头自索引 ≤ 0xBB7 ∧
///   <c>+340</c> SkillUseType ∈ [7,11]）。写入器 <c>sub_14045D970</c>：
///   <c>+8</c>=等级 · <c>+10</c>=MatchIndex（大师 <c>+116</c> → 强化表 <c>+196</c> RelatedSkill → 技能号，
///   ★ 大师 +116 无名未建模，跳过该级）· <c>+12</c>=技能 · <c>+14</c>=Group ·
///   <c>+20/+24</c>=派生值（无读者，未建模）· <c>+16</c>=标记（插入时写 0xFFFF ——
///   与空槽同值，靠「有效大师头」第二判据区分占位）。</item>
/// </list>
///
/// <para>阶段选择（<c>0x14028e4b6..0x14028e4d3</c>）按原生顺序：
/// <c>PC0 ≤ total &lt; PC1 ⇒ 0；PC1 ≤ total &lt; PC2 ⇒ 1；total ≥ PC2 ⇒ 2</c>；
/// 均不命中 ⇒ <c>LABEL_74</c> 回结果 4（<c>0x14028e85e</c>）。不排序阈值；
/// 递增阈值下 <c>total &lt; PC0</c> 拒绝，乱序时仍可能命中后续分支。</para>
/// </summary>
internal static class EnhanceSkillPassiveProtocol
{
    public const byte CgEnhanceSkillTree = 0x7E;
    public const byte SubMainTree = 0x01;
    public const byte SubPassiveLevelUp = 0x05;
    public const byte SubStatsConfirm = 0x07;

    /// <summary><c>C1 len 7E 05 G I L</c>。</summary>
    public const int PassiveRecvMinimumLength = 7;

    /// <summary><c>C1 len 7E 07</c> + 5×u16。</summary>
    public const int StatsRecvMinimumLength = 14;

    public const int ReqOffsetGroup = 4;
    public const int ReqOffsetIndex = 5;
    public const int ReqOffsetLevelUp = 6;
    public const int StatsOffsetFirst = 4;
    public const int StatsCount = 5;

    public const int ReplyLength = 18;
    public const byte ResultSuccess = 1;
    public const byte ResultInvalid = 4;
    public const byte ResultPointsInsufficient = 7;

    /// <summary>原版 <c>GetTickCount() - *(+4396) &lt; 0xC8</c> ⇒ 静默丢弃。</summary>
    public const int RateLimitMilliseconds = 0xC8;

    public const int MaxSessionClass = 0x0F;

    /// <summary>被动槽位数（<c>sub_140465340</c> 上界 40）。</summary>
    public const int PassiveSlotCount = 40;

    /// <summary>双支特殊技能（handler <c>v37</c> 判据）。</summary>
    public static bool IsSpecialSkill(int skill) =>
        skill == 1138 || skill == 1143 || skill == 1241 || skill == 1242;

    /// <summary>特殊技能绑定的效果号（1138/1241 → 283；1143/1242 → 288；其余 -1）。</summary>
    public static int SpecialSkillEffect(int skill) =>
        (skill == 1138 || skill == 1241) ? 283
        : (skill == 1143 || skill == 1242) ? 288
        : -1;

    /// <summary>按原生分支顺序检查 PC0/PC1/PC2，不排序；没有可用阶段返回 -1（调用方回结果 4）。</summary>
    public static int SelectStage(int totalLevels, int pointCondition0, int pointCondition1, int pointCondition2)
    {
        if (totalLevels >= pointCondition0 && totalLevels < pointCondition1)
        {
            return 0;
        }

        if (totalLevels >= pointCondition1 && totalLevels < pointCondition2)
        {
            return 1;
        }

        return totalLevels >= pointCondition2 ? 2 : -1;
    }

    /// <summary>
    /// 总消耗 = <c>requested × NeedPoint[stage]</c>；已有槽再减
    /// <c>NeedPoint[stage] × (existingLevel + 1)</c>（<c>0x14028e505</c> / <c>0x14028e52a</c>）。
    /// 无槽传 <paramref name="existingLevel"/> = -1。
    /// </summary>
    public static int ComputeCost(int requested, int needPoint, int existingLevel) =>
        requested * needPoint - (existingLevel >= 0 ? needPoint * (existingLevel + 1) : 0);

    /// <summary>
    /// 点数不足时不运行技能槽提交；通过时先提交槽状态，再扣除点数。
    /// 回调是唯一状态写入口，保证拒绝路径不会留下已升级槽。
    /// </summary>
    internal static bool TryCommitWithPoints(int availablePoints, int cost, Action commit, out int remainingPoints)
    {
        ArgumentNullException.ThrowIfNull(commit);
        if (availablePoints < cost)
        {
            remainingPoints = availablePoints;
            return false;
        }

        commit();
        remainingPoints = availablePoints - cost;
        return true;
    }

    /// <summary>
    /// 新槽等级：特殊技能 = <c>requested − 1</c>（客户端目标）；
    /// 非特殊 = <c>NeedPoint[stage] − 1</c>（原版 <c>v28 = v36</c> 覆写 —— 首学恒落 NP−1）。
    /// </summary>
    public static int FreshSlotLevel(bool special, int requested, int needPointStage) =>
        special ? requested - 1 : needPointStage - 1;

    /// <summary>已有槽的新等级：特殊 = requested − 1；非特殊 = current + 1（恒 +1 步进）。</summary>
    public static int ExistingSlotNextLevel(bool special, int requested, int currentLevel) =>
        special ? requested - 1 : currentLevel + 1;

    /// <summary>0x7E 05 帧解析（<paramref name="packet"/> = 含 C1 头的完整帧）。</summary>
    public static bool TryParseLevelUp(
        ReadOnlySpan<byte> packet,
        out byte group,
        out byte index,
        out byte levelUp)
    {
        group = 0;
        index = 0;
        levelUp = 0;
        if (packet.Length < PassiveRecvMinimumLength
            || packet[2] != CgEnhanceSkillTree
            || packet[3] != SubPassiveLevelUp)
        {
            return false;
        }

        group = packet[ReqOffsetGroup];
        index = packet[ReqOffsetIndex];
        levelUp = packet[ReqOffsetLevelUp];
        return true;
    }

    /// <summary>0x7E 07 帧解析：<c>[4..13]</c> 的 5×u16 属性分配。</summary>
    public static bool TryParseStatsConfirm(ReadOnlySpan<byte> packet, out StatsAllocation stats)
    {
        stats = default;
        if (packet.Length < StatsRecvMinimumLength
            || packet[2] != CgEnhanceSkillTree
            || packet[3] != SubStatsConfirm)
        {
            return false;
        }

        ushort[] values = new ushort[StatsCount];
        for (int i = 0; i < StatsCount; i++)
        {
            values[i] = BinaryPrimitives.ReadUInt16LittleEndian(packet[(StatsOffsetFirst + 2 * i)..]);
        }

        stats = new StatsAllocation(values[0], values[1], values[2], values[3], values[4]);
        return true;
    }

    /// <summary>0x7E 07 的 5×u16 属性分配。</summary>
    internal readonly record struct StatsAllocation(ushort V1, ushort V2, ushort V3, ushort V4, ushort V5)
    {
        public int Sum => V1 + V2 + V3 + V4 + V5;
    }

    /// <summary>
    /// 18B 回帧 <c>C1 12 7E 05</c>。<paramref name="valueBits"/> / <paramref name="nextValueBits"/>
    /// = 值块槽的 float 位型原样（调用方 <see cref="GetValueBits"/>）。
    /// </summary>
    public static byte[] BuildReply(
        byte result,
        ushort remainingPoints,
        byte newLevel,
        byte index,
        uint valueBits,
        uint nextValueBits)
    {
        var frame = new byte[ReplyLength];
        frame[0] = 0xC1;
        frame[1] = ReplyLength;
        frame[2] = CgEnhanceSkillTree;
        frame[3] = SubPassiveLevelUp;
        frame[4] = result;
        // [5] = 原版未初始化栈字节（0x14028e6ab 的 v48 无来源）⇒ 本实装补 0，登记为改进。
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(6, 2), remainingPoints);
        frame[8] = newLevel;
        frame[9] = index;
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(10, 4), valueBits);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(14, 4), nextValueBits);
        return frame;
    }

    /// <summary>
    /// 值块槽的原始 4 字节（原版 <c>*(i32*)(rec + 4*(44*seg + lv) + 60)</c>，
    /// <c>lv</c> = 1-based 等级；<see cref="SelectValueSegment"/> 定段）。
    /// ★ <c>lv = 41</c>（lv+1 越槽）时原版为越界读（段 1 越过记录尾）⇒ 本实装补 0 并登记。
    /// </summary>
    public static uint GetValueBits(GameObjectEnhanceSkillPassiveTable.Definition record, int segment, int oneBasedLevel)
    {
        if (oneBasedLevel < 1 || oneBasedLevel > GameObjectEnhanceSkillPassiveTable.ValueSlotCount
            || segment is < 0 or > 1)
        {
            return 0;
        }

        GameObjectEnhanceSkillPassiveTable.FormulaSegment seg =
            segment == 0 ? record.Segment0 : record.Segment1;
        // ★ 2026-09-24 第七十九轮修 §四-28：补长度门。被动装载器在公式缺失时 `return []`
        //   （EnhanceSkillTreePassiveXmlLoader 的降级支），而上面那道守卫只判 ValueSlotCount(40)
        //   ⇒ 空数组下 `Values[0]` 抛 IndexOutOfRangeException，并穿过 ClientListener 那条
        //   **无围栏**的读循环 = 玩家掉线。与同族 07 路的安全写法
        //   （GameObjectSkillTables.GetValue 判 `level >= seg.Values.Length`）对齐。
        //   ⚠ 当前部署件下不可达（实测「公式段已装 256 · 留空 0」）；触发条件是 Formula.txt
        //   缺席/不全 —— 而那是本仓**显式支持**的降级模式（每个装载器都有「缺件 ⇒ 空表 + WARN」）。
        if (oneBasedLevel > seg.Values.Length)
        {
            return 0;
        }

        return BitConverter.SingleToUInt32Bits(seg.Values[oneBasedLevel - 1]);
    }

    /// <summary>
    /// 值块定段（handler 尾部 <c>0x14028e6c2..0x14028e6d9</c>）：0-based 等级落在
    /// <c>[Start0, End0]</c>（含端点）⇒ 段 0；否则落在 <c>[Start1, End1]</c> ⇒ 段 1；再否则段 0。
    /// </summary>
    public static int SelectValueSegment(
        GameObjectEnhanceSkillPassiveTable.Definition record,
        int zeroBasedLevel)
    {
        bool inSeg0 = zeroBasedLevel >= record.Segment0.StartPoint && zeroBasedLevel <= record.Segment0.EndPoint;
        if (inSeg0)
        {
            return 0;
        }

        bool inSeg1 = zeroBasedLevel >= record.Segment1.StartPoint && zeroBasedLevel <= record.Segment1.EndPoint;
        return inSeg1 ? 1 : 0;
    }

    /// <summary>
    /// 大师头探针（槽位扫描谓词的第二支）：
    /// 自索引 ≤ 0xBB7 ∧ <c>SkillUseType ∈ [7,11]</c>（<c>0x140465396</c> 形状）。
    /// </summary>
    public delegate bool MasterHeaderProbe(int skillIndex);

    /// <summary>
    /// <c>sub_140465340</c>：40 槽线性找 <c>(skill, group)</c> —— 命中 =
    /// <c>+12 == skill ∨ +10 == skill</c> ∧（<c>+14 == group ∨ group == -1</c> 通配），
    /// 只检查「被检视」的槽（标记非空 ∨ 大师头有效）。
    /// </summary>
    /// <returns>槽号；未命中 -1。</returns>
    public static int FindSlot(
        GameObjectEnhanceSkillSlot[] slots,
        int skill,
        int group,
        MasterHeaderProbe isValidMasterHeader)
    {
        for (int i = 0; i < slots.Length; i++)
        {
            GameObjectEnhanceSkillSlot slot = slots[i];
            bool examined = slot.DefinitionMarker != GameObjectEnhanceSkillSlot.DefinitionFree
                || IsMasterValidSlot(slot, isValidMasterHeader);
            if (!examined)
            {
                continue;
            }

            if ((slot.SkillIndex == skill || slot.MatchIndex == skill)
                && (slot.Group == group || group == -1))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// <c>AddEnhancePassiveSkill</c> 的空槽扫描：标记 <c>== 0xFFFF</c>
    /// <b>且</b>残留技能不构成有效大师头 ⇒ 该槽可复用（插入过的被动槽靠第二判据保位）。
    /// </summary>
    public static int FindInsertIndex(
        GameObjectEnhanceSkillSlot[] slots,
        MasterHeaderProbe isValidMasterHeader)
    {
        for (int i = 0; i < slots.Length; i++)
        {
            GameObjectEnhanceSkillSlot slot = slots[i];
            if (slot.DefinitionMarker == GameObjectEnhanceSkillSlot.DefinitionFree
                && !IsMasterValidSlot(slot, isValidMasterHeader))
            {
                return i;
            }
        }

        return -1;
    }

    private static bool IsMasterValidSlot(GameObjectEnhanceSkillSlot slot, MasterHeaderProbe isValidMasterHeader) =>
        slot.SkillIndex is >= 0 and < 0xBB8
        && isValidMasterHeader(slot.SkillIndex);

    /// <summary>
    /// 计数环（<c>0x14028e3ff..0x14028e499</c>，120 槽 × 32B）：
    /// <c>total += slot.Level + 1</c>，对每个「<c>槽.Marker != 0xFFFF ∨ 大师头有效</c>」
    /// 且强化表命中（<c>TryGet(skill, class, group)</c>）且
    /// <c>强化记录 +16 (Color) == (被动Group != 0)</c> 的槽累加。
    /// </summary>
    public static int CountLinkedEnhanceLevels(
        GameObjectEnhanceSkillSlot[] enhanceSlots,
        int sessionClass,
        int passiveGroup,
        MasterHeaderProbe isValidMasterHeader)
    {
        int total = 0;
        foreach (GameObjectEnhanceSkillSlot slot in enhanceSlots)
        {
            bool examined = slot.DefinitionMarker != GameObjectEnhanceSkillSlot.DefinitionFree
                || IsMasterValidSlot(slot, isValidMasterHeader);
            if (!examined
                || !GameObjectEnhanceSkillTable.TryGet(slot.SkillIndex, sessionClass, slot.Group,
                    out GameObjectEnhanceSkillTable.Definition? definition))
            {
                continue;
            }

            // 原版：enhance_rec+16 == (passiveGroup != 0) —— Color 即强化树的被动组指示器。
            int expectedColor = passiveGroup != 0 ? 1 : 0;
            if (definition.Color != expectedColor)
            {
                continue;
            }

            total += slot.Level + 1;
        }

        return total;
    }
}
