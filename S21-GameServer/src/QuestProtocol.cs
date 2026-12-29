namespace MuServer.GameServer;

/// <summary>
/// ★ 第一百零七轮（2026-09-26）：CG <c>0xA0</c> 任务信息查询 + CG <c>0xA2</c> 任务状态设置
/// —— 帧层 + 门禁链 + 任务状态位图原语 + 两个回帧构造器。
///
/// <para><b>取证来源（一手 IDA 伪码全文）</b>：</para>
/// <list type="bullet">
/// <item>0xA0 Kin:QuestInfo = <c>sub_1404227B0</c>（<b>173 B</b>，<c>.ida-mcp/_r107_quest.c</c> 全文）；</item>
/// <item>0xA2 Kin:QuestState = <c>sub_140422860</c>（<b>786 B</b>，同档）；</item>
/// <item>分发器 <c>sub_1404162C0</c>：<c>case 160LL → sub_1404227B0(&amp;off_144340C70, n0x658F, v9)</c> ·
///   <c>case 162LL → sub_140422860(&amp;off_144340C70, p_n5057, n0x658F)</c>
///   （★ <b>签名差异</b>：0xA0 <b>不接包</b>，客户端请求载荷被忽略）；</item>
/// <item>位掩码表 <c>byte_1407B12B8</c> @ <c>0x1407B12B8</c> 实读 = <c>FC FC F3 F3 CF CF 3F 3F</c>
///   （按 <c>2*(id%4)</c> 取偶下标 ⇒ FC/F3/CF/3F）；</item>
/// <item>文档：<c>docs/Quest状态位图_0xA0_0xA2取证_2026-09-26.md</c>。</item>
/// </list>
///
/// <para><b>任务状态位图（两码共用，本刀最强一环 = 双向印证）</b>：
/// 基址 <c>sess+1816</c> · <b>2 bit/任务</b> · 字节 <c>id/4</c> · 位偏移 <c>2*(id%4)</c> ·
/// 值域 <c>{0,1,2,3}</c> · 上界 <c>0xC8</c>=200 ⇒ <b>50 B</b>（<c>sess+1816..1865</c>）。
/// ★ 0xA0（只读）拷的 50 B 与 0xA2（写侧）的位图宽度<b>逐字节吻合</b> —— 两码由独立路径取证却指向同一段状态。
/// ★ 旁证：属性表里 <c>LoadWarehouse</c>@1812(I32) 与 <c>SendQuestInfo</c>@1866(Bool) 之间正好 50 B 空隙。</para>
///
/// <para><b>已知偏差（全部登记，不得当作已验收）</b>：</para>
/// <list type="bullet">
/// <item><b>① ✅ 两张全局任务表 —— 已结案</b>（第一百零七轮续二）：定义表 <c>unk_144340C78</c>（92 B/条）
///   → <see cref="QuestTable"/>（<c>Quest.xml</c> 的 <c>&lt;QuestData&gt;</c>）· 需求表 <c>unk_14434C038</c>
///   （124 B/条）→ <see cref="QuestObjectiveTable"/>（<c>QuestObjective.txt</c>）。
///   路径链 = <c>Path.dat[PathInfo] Quest / QuestObjective</c>（编排器 <c>sub_14043EE40</c>），
///   三份部署件已入库并随 csproj 拷进输出目录。
///   <para>★ <b>代别陷阱</b>：<c>Quest.xml</c> 职业列 <b>S20 15 个 / S21 16 个</b>（多 <c>CS</c>）
///   ⇒ 记录 <b>88 B vs 92 B</b>；装错代不报错、不空表，只让职业门静默错位（同第七十二轮脚本代别）。
///   自检 <c>VerifyRound108QuestTables</c> 钉住 <c>CS</c> 列存在。</para></item>
/// <item><b>② ✅ 已结案（第一百零七轮续三/续四，本行 108 轮回补登记）</b>：
///   <c>sub_1404222B0</c> 的四道门（等级 <c>MasterLevel+Level</c> / 重置 <c>Reset</c> /
///   职业 <c>Class[Class]</c> / 「表项登记」门）与 <c>sub_140429B90</c> 的 124 B 需求判定
///   <b>均已全文实装</b>（<see cref="TryResolveQuestRecord"/> / <see cref="CheckQuestRequirement"/>）。
///   ⚠ 残留：<c>sub_1404E2140(&amp;qword_14468BC40, 95)</c> 的表语义未取证 —— 已被证明在 S21 数据下
///   是死代码（总账 §一百一十六），<b>不等于</b>两代皆死。</item>
/// <item><b>③ 部分结案（107 续五~续八 + 108；★ 2026-10-31 E46 补 Type 1）</b>：写侧 <c>sub_140429CD0</c>(263 B) ✅ 全；
///   <c>sub_140429DE0</c>(361 B) ⇒ Type 1 扣物品 / Type 2 扣钱 / Type 4 清进度 ✅
///   （Type 1 = <c>sub_140393C30</c> 逐支：五档槽域 + 叠加扣减 + 5B/8B 两帧，清槽等价
///   ReleaseByRecord+ClearInPlace）；
///   <c>sub_14042B990</c>(2556 B) ⇒ Type 1/2/4/8/16/32/64/128 ✅（含 0xA3 通知与两支同形 11 B
///   技能帧；★ 2026-11-04 收口 Type4 与 Type128，<b>仅剩 Type 5</b> 物品支 —— 分派输入已定案为
///   <c>ItemTable</c>（544B/项）的 <c>ItemGroup</c>（+4）与 <c>KindA</c>（+8），本仓<b>已有这些数据</b>；
///   缺的是两支给物品体（<c>sub_140390F50</c> / <c>sub_14035AEA0</c>）的字段面、一张运行期 56B 号表
///   （基址算得 <c>0x149FDF2E8</c>，无符号名）与 obj+1320 容器（G-42），
///   自检 r207-t41 锁住「不许误接」）。</item>
/// <item><b>④ ✅ 已结案（107 续四升 L5 · 108 接满足支）</b>：6 B 回帧可达；
///   ⚠ 但「奖励帧与 6 B 回帧的相对先后」只按 §118.3 的行为序排，<b>未逐字节对拍</b>（L6 仍 0）。</item>
/// <item><b>⑤ 0xA0 入包形态未取证</b>：handler 不接包 ⇒ 载荷被忽略，但请求帧长/合法性校验未见；
///   本刀只做「≥1 字节」的裸门（读 <c>packet[3]</c> 的是 0xA2）。</item>
/// </list>
/// </summary>
internal static class QuestProtocol
{
    /// <summary>CG 任务信息查询（原版名映射器 <c>sub_140280270</c>；分发器 <c>case 160LL</c>）。</summary>
    public const byte CgQuestInfo = 0xA0;

    /// <summary>CG 任务状态设置（分发器 <c>case 162LL</c>）。</summary>
    public const byte CgQuestState = 0xA2;

    /// <summary>任务状态位图基址（<c>obj+1816</c>；无 Lua 绑定 ⇒ 影子直读）。</summary>
    public const int BitfieldOffset = 1816;

    /// <summary>位图字节数（2 bit × 200 任务 ÷ 8 = 50）⇒ <c>obj+1816..1865</c>。</summary>
    public const int BitfieldBytes = 50;

    /// <summary>任务 ID 上界（<b>读门</b>，伪码 <c>if (v9 &lt;= 0xC8)</c>）。</summary>
    public const int MaxQuestId = 0xC8;

    /// <summary>
    /// 任务 ID 上界（<b>写门</b>，伪码三处写点均为 <c>if (*v8 &lt;= 0xC7)</c>）。
    /// <para>★ 原版读门/写门<b>不对称</b>（0xC8 vs 0xC7）：50 B 位图只装 id 0..199，
    /// id=200 的下标 50 会落到 <c>obj+1866</c>（= <c>SendQuestInfo</c>）⇒ 原版写侧显式挡掉它。
    /// 本仓按原版照办（写门 0xC7），读侧越界一律回填 0（与伪码越界支一致）。</para>
    /// </summary>
    public const int MaxWritableQuestId = 0xC7;

    /// <summary>「发送任务信息」一次性闸门偏移（<c>obj+1866</c>；属性名 <c>SendQuestInfo</c>）。</summary>
    public const int SendQuestInfoOffset = 1866;

    /// <summary>0xA0 回帧长度（<c>[1] = 0x36 = 54</c>，与实发长度相等）。</summary>
    public const int QuestInfoReplyLength = 54;

    /// <summary>0xA2 回帧长度（<c>[1] = 0x06 = 6</c>，与实发长度相等）。</summary>
    public const int QuestStateReplyLength = 6;

    /// <summary>0xA2 解析的最小帧长（读 <c>packet[3]</c> 需 4 字节；短帧裸丢，对齐 88/100 轮先例）。</summary>
    public const int QuestStateFrameMinLength = 4;

    /// <summary>
    /// 0xA0 帧头 dword 常量 —— 伪码 <c>v8 = -926927167</c>，32 位补码 = <c>0xC8C036C1</c>，
    /// 小端字节序 ⇒ <c>C1 36 C0 C8</c>（<c>[1] = 0x36 = 54</c> 即实发长度）。
    /// </summary>
    public const uint QuestInfoHeader = 0xC8C036C1;

    /// <summary>
    /// 0xA2 帧头常量 —— 伪码 <c>LOWORD(v22) = 1729 = 0x06C1</c>（⇒ <c>[0]=C1 [1]=06</c>）·
    /// <c>BYTE2(v22) = -122 = 0x86</c>。
    /// </summary>
    public const ushort QuestStateHeaderLo = 0x06C1;

    /// <summary>0xA2 帧第 3 字节（伪码 <c>BYTE2(v22) = -122</c> ⇒ <c>0x86</c>）。</summary>
    public const byte QuestStateHeaderByte2 = 0x86;

    /// <summary>本族码集（0xA0 查询 + 0xA2 设置；分发器 case 160/162）。</summary>
    public static bool IsQuestFamilyCode(byte code) => code is CgQuestInfo or CgQuestState;

    /// <summary>
    /// 2-bit 清除掩码（原版 <c>byte_1407B12B8[2*(id%4)]</c>，实读 = <c>FC FC F3 F3 CF CF 3F 3F</c>，
    /// 取偶下标 ⇒ 本表）。下标 = <c>id % 4</c>。
    /// </summary>
    private static readonly byte[] ClearMask = [0xFC, 0xF3, 0xCF, 0x3F];

    /// <summary>任务 ID 是否在伪码的位图域内（<c>0 .. 0xC8</c>；越界侧原版回填 0）。</summary>
    public static bool IsValidQuestId(int questId) => questId >= 0 && questId <= MaxQuestId;

    /// <summary>位图字节下标（伪码 <c>id / 4</c>）。</summary>
    public static int ByteIndexOf(int questId) => questId >> 2;

    /// <summary>位图位偏移（伪码 <c>2 * (id % 4)</c>）。</summary>
    public static int BitShiftOf(int questId) => 2 * (questId & 3);

    /// <summary>
    /// 读任务状态（伪码 <c>(*(_BYTE *)(id/4 + v4 + 1816) &gt;&gt; 2*(id%4)) &amp; 3</c>）。
    /// 越界或位图过短 ⇒ <c>0</c>（原版越界侧同样回填 0）。
    /// </summary>
    public static byte GetState(ReadOnlySpan<byte> bitfield, int questId)
    {
        if (!IsValidQuestId(questId))
        {
            return 0;
        }

        int index = ByteIndexOf(questId);
        return index >= bitfield.Length ? (byte)0 : (byte)((bitfield[index] >> BitShiftOf(questId)) & 0x03);
    }

    /// <summary>
    /// 写任务状态（伪码 <c>field = (value &lt;&lt; shift) | (old &amp; byte_1407B12B8[2*(id%4)])</c>）。
    /// <para>★ 原版三处写入的 value 各有出处：状态 1 ⇒ <c>2</c> · 状态 2 ⇒ <c>2</c> · 其余 ⇒ <c>1</c>
    /// （<c>2 &lt;&lt; shift</c> / <c>1 &lt;&lt; shift</c>）；本原语只做位运算，取值由调用方决定。</para>
    /// 越界或位图过短 ⇒ false（不写、不静默截断）。
    /// </summary>
    public static bool TrySetState(Span<byte> bitfield, int questId, byte value)
    {
        // ★ 写门用 0xC7（原版三处写点皆然），不是读门的 0xC8 —— 见 MaxWritableQuestId。
        if (questId < 0 || questId > MaxWritableQuestId || value > 0x03)
        {
            return false;
        }

        int index = ByteIndexOf(questId);
        if (index >= bitfield.Length)
        {
            return false;
        }

        int shift = BitShiftOf(questId);
        bitfield[index] = (byte)((value << shift) | (bitfield[index] & ClearMask[questId & 3]));
        return true;
    }

    /// <summary>
    /// 0xA0 回帧（伪码 <c>v8 = 0xC8C036C1</c> + 三段 OWORD 与一个 word 原样拷贝，<c>sub_14048E280(..., 54)</c>）：
    /// <b>54 B <c>C1 36 C0 C8</c> + <c>obj+1816..1865</c> 共 50 B</b>。
    /// </summary>
    public static byte[] BuildQuestInfoReply(ReadOnlySpan<byte> bitfield)
    {
        var frame = new byte[QuestInfoReplyLength];
        frame[0] = (byte)(QuestInfoHeader & 0xFF);          // 0xC1
        frame[1] = (byte)((QuestInfoHeader >> 8) & 0xFF);   // 0x36 = 54
        frame[2] = (byte)((QuestInfoHeader >> 16) & 0xFF);  // 0xC0
        frame[3] = (byte)((QuestInfoHeader >> 24) & 0xFF);  // 0xC8
        bitfield[..Math.Min(bitfield.Length, BitfieldBytes)].CopyTo(frame.AsSpan(4));
        return frame;
    }

    // ------------------------------------------------------------------
    //  读侧 · 任务记录查找（原版 sub_1404222B0，300 B 全文）
    // ------------------------------------------------------------------

    /// <summary>职业列索引的例外判定用的职业号（伪码 <c>(_DWORD)v12 != 7</c>）。</summary>
    public const int ExceptionClassIndex = 7;

    /// <summary>职业 7 例外所限的任务 ID 下界（伪码 <c>(unsigned int)(*v7 - 4) &gt; 1</c>）。</summary>
    public const int ExceptionQuestLo = 4;

    /// <summary>职业 7 例外所限的任务 ID 上界（含）。</summary>
    public const int ExceptionQuestHi = 5;

    /// <summary>例外里对位图的要求值（伪码 <c>(bitfield[0] &amp; 0xC0) == 0x80</c> ⇒ 任务 3 的状态 == 2）。</summary>
    public const byte ExceptionQuest3State = 2;

    /// <summary>
    /// ★ 原版门 <c>!sub_1404E2140(&amp;qword_14468BC40, 95)</c> ——「怪物 95 已登记」。
    ///
    /// <para>⚠ <b>该表语义未取证</b>：<c>sub_1404E2140</c> 本身已读全（115 B，通用「表项是否登记」：
    /// <c>n ∈ [0,0xC7) ∧ *(u32*)(a1 + 60n + 1048792) == n</c>，调用点 20+ 处、散布在怪物 AI 里），
    /// 但 <c>qword_14468BC40</c> 那张 <b>199 项 × 60 B 自索引表</b>是什么、95 号项何时登记
    /// <b>未定</b> ⇒ 本仓取 <c>false</c>（未登记 ⇒ 短路跳过重置门）。</para>
    ///
    /// <para>★ 但该分支在 <b>S21 数据下是死代码</b>：15 个任务的 <c>RequireMinReset/MaxReset</c>
    /// <b>全为 -1</b> ⇒ <c>||</c> 的右操作数恒真 ⇒ <b>本常量取任何值结果相同</b>。
    /// 自检 <c>VerifyRound109QuestLookup</c> 钉住「全 -1」这条前提 —— 一旦数据变了，那条断言会红。</para>
    /// </summary>
    public const bool Monster95Registered = false;

    /// <summary>
    /// 任务记录查找（原版 <c>sub_1404222B0</c>，300 B 全文）—— 遍历 92 B 定义表，
    /// 对 <c>Index == questId</c> 的条目过四道门，命中即返回该记录；否则 <c>null</c>。
    ///
    /// <para><b>四道门（逐条对应伪码）</b>：</para>
    /// <list type="number">
    /// <item><b>等级下界</b>：<c>RequireMinLevel == -1 || RequireMinLevel &lt;= MasterLevel + Level</c>；</item>
    /// <item><b>等级上界</b>：<c>RequireMaxLevel == -1 || RequireMaxLevel &gt;= MasterLevel + Level</c>；</item>
    /// <item><b>重置门</b>：<c>!Monster95Registered || (RequireMinReset/MaxReset 对 Reset 成立)</c> ——
    ///   见 <see cref="Monster95Registered"/>；</item>
    /// <item><b>职业门</b>：<c>ClassRequirement[Class] &gt;= 1</c> 且 <c>== ChangeUp + 1</c>；
    ///   例外：<c>Class == 7 ∧ questId ∈ {4,5}</c> 时，改为要求
    ///   <b>任务 3 的位图状态 == 2</b>（<c>(bitfield[0] &amp; 0xC0) == 0x80</c>）。</item>
    /// </list>
    /// </summary>
    /// <param name="bitfield">任务状态位图（<c>obj+1816</c>，≥1 字节即可 —— 例外只看 <c>[0]</c>）。</param>
    public static bool TryResolveQuestRecord(
        QuestTable table,
        int questId,
        int masterLevel,
        int level,
        int reset,
        int classIndex,
        int changeUp,
        ReadOnlySpan<byte> bitfield,
        out QuestTable.QuestRecord? record)
    {
        record = null;
        QuestTable.QuestRecord? candidate = table.Find(questId);
        if (candidate is null)
        {
            return false;
        }

        int effectiveLevel = masterLevel + level;

        // 门① 等级下界（-1 = 无门）
        if (candidate.RequireMinLevel != -1 && candidate.RequireMinLevel > effectiveLevel)
        {
            return false;
        }

        // 门② 等级上界（-1 = 无门）
        if (candidate.RequireMaxLevel != -1 && candidate.RequireMaxLevel < effectiveLevel)
        {
            return false;
        }

        // 门③ 重置门（Monster95Registered 未取证 ⇒ 取 false 短路；S21 数据下为死代码）
        bool resetGate = !Monster95Registered
            || ((candidate.RequireMinReset == -1 || candidate.RequireMinReset <= reset)
                && (candidate.RequireMaxReset == -1 || candidate.RequireMaxReset >= reset));
        if (!resetGate)
        {
            return false;
        }

        // 门④ 职业门
        int required = candidate.ClassRequirementOf(classIndex);
        if (required < 1)
        {
            return false;
        }

        bool classException = classIndex == ExceptionClassIndex
            && questId >= ExceptionQuestLo && questId <= ExceptionQuestHi;
        if (classException)
        {
            // 例外支：改判「任务 3 的位图状态 == 2」（bitfield[0] 的 bit6..7）。
            byte packed = bitfield.Length > 0 ? bitfield[0] : (byte)0;
            if ((packed & 0xC0) != (ExceptionQuest3State << 6))
            {
                return false;
            }
        }
        else if (required != changeUp + 1)
        {
            return false;
        }

        record = candidate;
        return true;
    }

    // ------------------------------------------------------------------
    //  读侧 · 124 B 需求判定（原版 sub_140429B90，316 B 全文）
    // ------------------------------------------------------------------

    /// <summary>物品主码域上界（伪码 <c>(u16)v &lt;= 0x2BFF</c>）。</summary>
    public const int ItemIndexMax = 0x2BFF;

    /// <summary>背包槽域上界的等级步长（伪码五档起点 73/105/137/169/201，步长 32）。</summary>
    public const int InventorySlotStep = 32;

    /// <summary>槽域起点基准（等级 0 的起点 <c>73</c> = 12 装备槽 + 8 行×8 − 3）。</summary>
    public const int InventorySlotBase = 73;

    /// <summary>
    /// 背包槽域上界（原版 <c>sub_14038FE90</c> 的五档：等级 0→<c>[0,76)</c> · 1→<c>[0,108)</c> ·
    /// 2→<c>[0,140)</c> · 3→<c>[0,172)</c> · 其他→<c>[0,204)</c>）。
    /// <para>五档 = <b>12 装备槽 + 行数×8</b>（行数 8/12/16/20/24，与 <c>ExtInventory</c> 的
    /// 0→8/1→12/2→16/3→20/其他→24 映射<b>逐位吻合</b>）。</para>
    /// </summary>
    public static int InventorySlotLimit(int inventoryLevel)
    {
        // 伪码五档 = 起点 73 + 32×level（level 0..3），其余固定 201；再 +3 得「已覆盖的上界」。
        int level = inventoryLevel is >= 0 and <= 3 ? inventoryLevel : 4;
        return InventorySlotBase + (InventorySlotStep * level) + 3;
    }

    /// <summary>
    /// 统计背包（含装备区）中「主码 == <paramref name="itemIndex"/>」且
    /// （<paramref name="subFilter"/> == <c>-1</c> 或 槽 <c>+8</c> == <paramref name="subFilter"/>）的物品总数
    /// —— 原版 <c>sub_14038FE90</c>（621 B）逐条复刻。
    ///
    /// <para><b>计数规则</b>：该物品<b>有耐久上限</b>（<c>dword_142C43D88[136*n] != 0</c>，
    /// 本仓 = <see cref="ItemDurability.ProbeHasDurability"/>）⇒ 累加槽 <c>+36</c>（f32）的整数值
    /// （可叠加物品的耐久槽被复用为**堆叠数**，MU 经典约定）；否则每格计 <b>1</b>。</para>
    ///
    /// <para>★ <b>调用实参由反汇编定案</b>（<c>0x140429C56..C61</c>）：
    /// <c>a2 = sess</c> · <c>a3 = v7[2]</c>（XML <c>Index</c> = 物品主码）·
    /// <c>a4 = v7[4]</c>（XML <c>Level</c> = 子码过滤，<c>-1</c> = 不限）。</para>
    /// </summary>
    public static int CountInventoryItem(
        ItemTable items, ItemSlot[]? inventory, int inventoryLevel, int itemIndex, int subFilter)
    {
        if (inventory is null || itemIndex < 0 || itemIndex > ItemIndexMax)
        {
            return 0;
        }

        int limit = InventorySlotLimit(inventoryLevel);
        bool hasDurability = ItemDurability.ProbeHasDurability(items, itemIndex) != 0;
        int count = 0;
        for (int slot = 0; slot < limit && slot < inventory.Length; slot++)
        {
            ItemSlot entry = inventory[slot];
            if (entry.IsEmpty || entry.ItemIndex > ItemIndexMax || entry.ItemIndex != itemIndex)
            {
                continue;
            }

            if (subFilter != -1 && entry.Level != subFilter)
            {
                continue;
            }

            count += hasDurability ? (int)entry.Durability : 1;
        }

        return count;
    }

    /// <summary>
    /// 需求判定（原版 <c>sub_140429B90</c>，316 B 全文）—— 遍历 124 B 需求表，
    /// <b>返回 true = 通过</b>（无匹配行，或匹配行全部满足），<b>false = 不满足</b>。
    ///
    /// <para><b>行匹配（逐条对应伪码）</b>：<c>RequireIndex == questId</c> ∧
    /// <c>GetState(bitfield, questId) == RequireState</c> ∧ 职业门
    /// （<c>Class[Class] != 0</c> ∧ <c>Class[Class] &lt;= ChangeUp + 1</c>）。</para>
    ///
    /// <para><b>按类型取持有量</b>（<c>v11</c>），不足（<c>v11 &lt; Quantity</c>）⇒ 不满足：</para>
    /// <list type="bullet">
    /// <item><c>0</c> ⇒ <c>0</c>（恒不足，除非 Quantity ≤ 0）—— 已实装；</item>
    /// <item><c>1</c> ⇒ <see cref="CountInventoryItem"/>（<c>sub_14038FE90</c>）—— 已实装；</item>
    /// <item><c>2</c> ⇒ <c>sess+216</c>（Money）—— 已实装；</item>
    /// <item><c>4</c> ⇒ 进度表（<c>sess+1900 == RequireIndex</c> ∧ <c>*(QWORD*)(sess+1904) + 8*Number</c> 的
    ///   <c>[0] == Index</c> ⇒ <c>v11 = [1]</c>）—— ⚠ <b>未建模</b>：<c>sess+1904</c> 是运行期指针数组、
    ///   属性表未登记 ⇒ <b>本行跳过</b>（登记偏差，见类注释 ②）。</item>
    /// </list>
    /// </summary>
    public static bool CheckQuestRequirement(
        QuestObjectiveTable objectives,
        ItemTable items,
        ClientSession session,
        int questId,
        int classIndex,
        int changeUp,
        ReadOnlySpan<byte> bitfield)
    {
        // 原版 `if (v3 <= 0) return 1` —— 空表 ⇒ 通过（与原版空表同形，不是「无需求」）。
        if (objectives.Count <= 0)
        {
            return true;
        }

        foreach (QuestObjectiveTable.QuestObjective row in objectives.Rows)
        {
            if (!MatchesRow(row, questId, classIndex, changeUp, bitfield))
            {
                continue;
            }

            int have;
            switch (row.Type)
            {
                case 0:
                    have = 0;
                    break;
                case 1:
                    // 物品主码 = XML Index（第 3 列）· 子码过滤 = XML Level（第 5 列）。
                    have = CountInventoryItem(
                        items, session.Inventory, session.InventoryLevel, row.Values[2], row.Values[4]);
                    break;
                case 2:
                    have = (int)(session.Attributes?.Money ?? 0);
                    break;
                case 4:
                    // 进度表（sess+1904）：`sess+1900 == RequireIndex ∧ [Number][0] == Index` ⇒ `[1]`。
                    // ★ 第一百零七轮续六起已建模（此前该行被跳过 ⇒ 7 个只有 Type4 行的任务恒「通过」）。
                    have = session.QuestProgress.ReadProgress(questId, row.Values[0], row.Values[2]);
                    break;
                default:
                    // 未知类型 ⇒ 跳过本行（不臆造）。
                    continue;
            }

            if (have < row.Quantity)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 124 B 需求表的**行匹配判据** —— 读侧 <c>sub_140429B90</c>、扣侧 <c>sub_140429DE0</c>、
    /// 初始化侧 <c>sub_140429CD0</c> <b>三者共用</b>（逐条对应伪码）：
    /// <c>RequireIndex == questId</c> ∧ <c>GetState(bitfield, questId) == RequireState</c> ∧
    /// 职业门（<c>Class[Class] != 0 ∧ &lt;= ChangeUp + 1</c>）。
    /// </summary>
    private static bool MatchesRow(
        QuestObjectiveTable.QuestObjective row,
        int questId,
        int classIndex,
        int changeUp,
        ReadOnlySpan<byte> bitfield)
    {
        if (row.RequireIndex != questId)
        {
            return false;
        }

        if (GetState(bitfield, row.RequireIndex) != row.RequireState)
        {
            return false;
        }

        int required = row.ClassRequirementOf(classIndex);
        return required != 0 && required <= changeUp + 1;
    }

    /// <summary>
    /// 进度表初始化（原版 <c>sub_140429CD0</c>，263 B 全文）—— 对匹配行中 <c>Type == 4</c> 的，
    /// 写 <c>sess+1900 = questId</c> · <c>progress[Number][0] = Index</c> · <c>[1] = 0</c>。
    /// <para>⚠ <b>当前无生产调用者</b>：它是 0xA2 **需求满足支**的一环，而该支未实装
    /// （写侧 <c>sub_14042B990</c> 等未取证，见取证档 §5.6）。本方法先就位，由自检覆盖。</para>
    /// </summary>
    public static void InitQuestProgress(
        QuestObjectiveTable objectives,
        QuestProgressTable progress,
        int questId,
        int classIndex,
        int changeUp,
        ReadOnlySpan<byte> bitfield)
    {
        foreach (QuestObjectiveTable.QuestObjective row in objectives.Rows)
        {
            if (row.Type != 4 || !MatchesRow(row, questId, classIndex, changeUp, bitfield))
            {
                continue;
            }

            progress.TryInit(questId, row.Values[0], row.Values[2]);
        }
    }

    /// <summary>
    /// 金币更新帧（原版 <c>sub_14041FAD0</c>，95 B 全文）—— <b>22 B</b>：
    /// <c>C3 16 95 FE</c>（dword 常量 <c>-23783741</c> = <c>0xFE9516C3</c>）+ <b>金币大端 u32</b> + 14 B 零。
    /// <para>★ 与 0x22 金币袋回帧同头（<c>C3 16 95 FE</c>）且**布局相同**：两者都把金币放 <c>[7..10]</c>
    /// （金币袋见 <see cref="ItemFamilyProtocol.BuildGetReplyGoldBag"/>）。
    /// ⚠ 2026-10-17 订正：本行原写「本帧放 [4..7]」并给出 <c>v3 = HIBYTE(a2) → [4]</c> 的依据 ——
    /// 那是把缓冲基址错认成 <c>rsp+24h</c>（实际帧基址 <c>rsp+20h</c>），四字节整体偏了 3。</para>
    /// </summary>
    public static byte[] BuildMoneyUpdateFrame(uint money)
    {
        var frame = new byte[MoneyUpdateFrameLength];
        frame[0] = (byte)(MoneyUpdateHeader & 0xFF);         // C3
        frame[1] = (byte)((MoneyUpdateHeader >> 8) & 0xFF);  // 16
        frame[2] = (byte)((MoneyUpdateHeader >> 16) & 0xFF); // 95
        frame[3] = (byte)((MoneyUpdateHeader >> 24) & 0xFF); // FE
        // ★ 2026-10-17 按伪码 sub_14041FAD0 全文订正：金额是**大端 u32，落在 [7..10]**
        //   （`v4@[7]=HIBYTE(a2)` · `v5@[8]=BYTE2(a2)` · `v6@[9]=BYTE1(a2)` · `v7@[10]=(u8)a2`）；
        //   同一形态在 sub_14039B160 被内联复制一次 ⇒ 双源一致。
        //   旧实现写在 [4..7]，整段偏 3 字节；[4..6] 在原版是未初始化的栈字节（本实现补 0）。
        frame[7] = (byte)(money >> 24);
        frame[8] = (byte)(money >> 16);
        frame[9] = (byte)(money >> 8);
        frame[10] = (byte)money;
        return frame;
    }

    /// <summary>金币更新帧长度（伪码 <c>sub_14048E280(..., 22)</c>）。</summary>
    public const int MoneyUpdateFrameLength = 22;

    /// <summary>金币更新帧头 dword 常量（伪码 <c>v2 = -23783741</c> ⇒ <c>0xFE9516C3</c> ⇒ LE <c>C3 16 95 FE</c>）。</summary>
    public const uint MoneyUpdateHeader = 0xFE9516C3;

    /// <summary>
    /// 需求扣除（原版 <c>sub_140429DE0</c>，361 B 全文）—— 对匹配行按 <c>Type</c> 消耗，
    /// 返回<b>需要发给客户端的帧</b>（调用方负责发送）。
    ///
    /// <list type="bullet">
    /// <item><c>Type 1</c> ⇒ 原版 <c>sub_140393C30</c>（494 B，扣物品）——
    ///   ★ <b>2026-10-31 已实装（E46）</b>：按 shard_015 伪码逐支 ——
    ///   槽域上界取 <c>sess+2000</c> 五档（与 <see cref="ItemFamilyProtocol.RepairAllSlotLimit"/> 同表），
    ///   逐槽匹配「<c>槽+6==Index ∧ 槽+8==Level</c>」；544B 表行已装载且
    ///   <c>ItemOverlap（对象基视角 qwords[68n+65] = 表项 +512）&gt; 0</c> ⇒ **叠加扣减**
    ///   （槽 +36 f32 当数量：≤ 需求整堆清槽发 5B、否则写余量发 8B），
    ///   表行未装载或 <c>ItemOverlap ≤ 0</c> ⇒ 每槽扣 1（清槽 + 5B）。清槽等价 =
    ///   <see cref="InventoryGrid.ReleaseByRecord"/> + <see cref="ItemSlot.ClearInPlace"/>（与
    ///   ShopPurchase 消耗链同款）；</item>
    /// <item><c>Type 2</c> ⇒ <b>扣钱</b>：<c>Money &gt;= Quantity</c> 才扣、clamp 到 0，
    ///   再发 <see cref="BuildMoneyUpdateFrame"/>（原版 <c>sub_14041FAD0</c>）—— <b>已实装</b>；</item>
    /// <item><c>Type 4</c> ⇒ 清进度（<c>sess+1900 = -1</c> · <c>progress[Number] = {-1, 0}</c>）—— <b>已实装</b>。</item>
    /// </list>
    /// </summary>
    public static List<byte[]> ConsumeQuestRequirement(
        QuestObjectiveTable objectives,
        QuestProgressTable progress,
        ClientSession session,
        int questId,
        int classIndex,
        int changeUp,
        ReadOnlySpan<byte> bitfield,
        ItemTable? itemTable = null)
    {
        var frames = new List<byte[]>();
        foreach (QuestObjectiveTable.QuestObjective row in objectives.Rows)
        {
            if (!MatchesRow(row, questId, classIndex, changeUp, bitfield))
            {
                continue;
            }

            switch (row.Type)
            {
                case 1:
                    // ★ 2026-10-31 实装：行列映射 = v6[2] Index / v6[3] Quantity / v6[4] Level
                    //   （sub_140429DE0 case 1 的调用实参直读）。
                    ConsumeQuestItems(session, itemTable, row.Values[2], row.Values[4], row.Quantity, frames);
                    break;
                case 2:
                    if (TryConsumeMoney(session, row.Quantity, out byte[]? moneyFrame))
                    {
                        frames.Add(moneyFrame!);
                    }

                    break;
                case 4:
                    progress.TryClear(row.Values[0]);
                    break;
                default:
                    break;
            }
        }

        return frames;
    }

    /// <summary>
    /// 扣钱（<c>sub_140429DE0</c> 的 <c>Type 2</c> 支）：<c>Money &gt;= Quantity</c> 才扣
    /// （不足则<b>不动</b>），余额取 <c>max(Money - Quantity, 0)</c>；成功 ⇒ 产出金币更新帧。
    /// </summary>
    private static bool TryConsumeMoney(ClientSession session, int quantity, out byte[]? frame)
    {
        frame = null;
        if (session.Attributes is not { } attrs)
        {
            return false;
        }

        long money = attrs.Money;
        if (money < quantity)
        {
            return false;
        }

        long rest = money - quantity;
        attrs.Money = rest >= 1 ? rest : 0;
        frame = BuildMoneyUpdateFrame((uint)attrs.Money);
        return true;
    }

    /// <summary>Type 1 扣物品 · 整堆/单件移除帧（5B <c>C1 05 28 ⟨槽⟩ 01</c>）——
    /// sub_140393C30 一手：<c>LOWORD(v32)=1473(0x05C1) · BYTE2=40(0x28) · BYTE3=槽 · BYTE4=1</c>。</summary>
    public static byte[] BuildQuestItemRemoveFrame(byte slot) => [0xC1, 0x05, 0x28, slot, 0x01];

    /// <summary>Type 1 扣物品 · 部分扣减帧（8B <c>C1 08 2A ⟨槽⟩ ⟨余量⟩ 00 00 00</c>）——
    /// sub_140393C30 一手：<c>n2241=2241(0x08C1) · n42=42(0x2A) · [3]=槽 · [4]=(u8)余量</c>
    /// （与修理落账帧同族 <c>C1 08 2A</c>，语义 = 槽内数量刷新）。</summary>
    public static byte[] BuildQuestItemPartialFrame(byte slot, byte remaining) =>
        [0xC1, 0x08, 0x2A, slot, remaining, 0, 0, 0];

    /// <summary>
    /// Type 1 扣物品本体（<c>sub_140393C30</c> 逐支，2026-10-31 E46）：
    /// 槽域上界 = <c>sess+2000</c> 五档（76/108/140/172/204），逐槽
    /// 「<c>+6==Index ∧ +8==Level</c>」匹配；表行装载 ∧ <c>ItemOverlap &gt; 0</c> ⇒ 叠加扣减
    /// （槽 +36 f32 = 数量），否则每槽扣 1。帧随扣随收，需求清零即停（原版 <c>while v12 &gt;= 1</c>）。
    /// </summary>
    private static void ConsumeQuestItems(
        ClientSession session,
        ItemTable? itemTable,
        int itemIndex,
        int itemLevel,
        int quantity,
        List<byte[]> frames)
    {
        if (session.Inventory is null || quantity < 1 || itemIndex < 0 || itemIndex > ItemTable.ItemIndexMax)
        {
            return;
        }

        int needed = quantity;
        int limit = Math.Min(
            ItemFamilyProtocol.RepairAllSlotLimit(session.InventoryLevel), session.Inventory.Length);
        for (int i = 0; i < limit && needed >= 1; i++)
        {
            ItemSlot slot = session.Inventory[i];
            if (slot.IsEmpty || slot.ItemIndex != (ushort)itemIndex || slot.Level != (ushort)itemLevel)
            {
                continue;
            }

            bool stackable = itemTable?.Find((ushort)itemIndex) is { } entry && entry.ItemOverlap > 0;
            if (stackable)
            {
                float held = slot.Durability;
                if (held <= needed)
                {
                    needed -= (int)held;
                    session.Grid.ReleaseByRecord(i, slot, itemTable ?? ItemTable.Empty);
                    slot.ClearInPlace();
                    frames.Add(BuildQuestItemRemoveFrame((byte)i));
                }
                else
                {
                    slot.Durability = held - needed;
                    frames.Add(BuildQuestItemPartialFrame((byte)i, (byte)(held - needed)));
                    needed = 0;
                }
            }
            else
            {
                // 原版表行未装载（LODWORD(qwords[68n+1]) > 0x2BFF）或 ItemOverlap ≤ 0 ⇒ 每槽扣 1。
                session.Grid.ReleaseByRecord(i, slot, itemTable ?? ItemTable.Empty);
                slot.ClearInPlace();
                frames.Add(BuildQuestItemRemoveFrame((byte)i));
                needed -= 1;
            }
        }
    }

    /// <summary>
    /// 进度表清空（原版 <c>sub_140429DE0</c> 的 <c>Type 4</c> 支）——
    /// <c>sess+1900 = -1</c> · <c>progress[Number] = {-1, 0}</c>。
    /// <para>★ 第一百零八轮：生产调用者已就位 = <c>GameServerHost.HandleQuestState</c> 的满足支第①步。</para>
    /// </summary>
    public static void ClearQuestProgress(
        QuestObjectiveTable objectives,
        QuestProgressTable progress,
        int questId,
        int classIndex,
        int changeUp,
        ReadOnlySpan<byte> bitfield)
    {
        foreach (QuestObjectiveTable.QuestObjective row in objectives.Rows)
        {
            if (row.Type != 4 || !MatchesRow(row, questId, classIndex, changeUp, bitfield))
            {
                continue;
            }

            progress.TryClear(row.Values[0]);
        }
    }

    /// <summary>
    /// 0xA3 任务状态通知帧（原版 <c>sub_140422FF0</c> 的栈布局逐字段）。
    /// ★ 2026-11-04 清陈旧注释：此处原写「本轮尚未实装 —— 占位返回全零，断言先跑 RED」，
    ///   但下方早已逐字段建帧（第一百零八轮之后落地，注释没跟着改）⇒ 以代码为准。
    ///   <b>唯一</b>真实缺口是 <c>frame[7]</c>：原版那一格从未被写（真机是脏栈字节），本仓固定发 0。
    /// </summary>
    public const int QuestNotifyFrameLength = 12;

    /// <summary>0xA3 通知帧的构造器（字段面已实装；仅 <c>[7]</c> 是原版本就不写的脏格，发 0）。</summary>
    public static byte[] BuildQuestNotifyFrame(int objIndex, byte notifyIndex, byte notifyArg, int levelUpPoints)
    {
        byte[] frame = new byte[QuestNotifyFrameLength];
        frame[0] = 0xC1;
        frame[1] = 0x0C;
        frame[2] = 0xA3;
        frame[3] = (byte)(objIndex >> 8);
        frame[4] = (byte)objIndex;
        frame[5] = notifyIndex;
        frame[6] = notifyArg;
        frame[7] = 0; // ★ 原版 [rsp+27h] 从未被写（v19@+26 与 v20@+28 之间空一格）⇒ 真机是脏栈字节；本仓发 0 并登记
        frame[8] = (byte)levelUpPoints;
        frame[9] = (byte)(levelUpPoints >> 8);
        frame[10] = (byte)(levelUpPoints >> 16);
        frame[11] = (byte)(levelUpPoints >> 24);
        return frame;
    }

    /// <summary>
    /// ★ 2026-11-04：任务奖励 <c>Type 4</c>（精灵 Class==2 晋升送技能 77）里那支**此前「布局未定案 ⇒ 不发」的
    /// 11B 帧**，布局已按栈帧定案（一手 <c>sub_14042B990</c> 行 198..209）。
    /// <para>原生把载荷铺在<b>相邻栈格</b>上一次性发 11 字节：<c>&amp;v99</c>@<c>rsp+170h</c>，
    /// 之后 <c>v100</c>@174h(<c>__int16</c>) · <c>v101</c>@176h(<c>char</c>) · <c>v102</c>@177h(<c>char</c>) ·
    /// <c>n77</c>@178h(<c>__int16</c> 技能号) · <c>v104</c>@17Ah(<c>char</c>) ⇒ 170h..17Ah 正好 11 字节。
    /// <c>v99 = -1609891646</c> 的 LE 四字节即 <c>C2 00 0B A0</c>（<b>C2 帧长是 [1..2] 的 BE u16 = 0x000B = 11</b>，
    /// 与 C1 的单字节长不同），<c>v100 = -480</c> 的 LE 两字节 = <c>20 FE</c>（[4]=子码 0x20，[5]=0xFE）。</para>
    /// </summary>
    public const int SkillAddNotifyFrameLength = 11;

    /// <param name="skillAddResult">原生 <c>v102 = sub_1404644B0(...)</c> 的返回（本仓取 <c>TryAdd</c> 的 bool ⇒ 1/0）。
    ///   ⚠ 原生该返回值的确切值域未逐支取证，本仓按「加成功=1 / 被需求门丢掉=0」投，未冒充多值语义。</param>
    /// <param name="skillId">原生 <c>n77</c>：Type 4 支恒 <b>77</b>。</param>
    /// <param name="flag">原生 <c>v104</c>：Type 4 支写 <b>0</b>（Type 8 的那一支写 1 且技能号是 272，本仓未接）。</param>
    public static byte[] BuildSkillAddNotifyFrame(byte skillAddResult, ushort skillId, byte flag)
    {
        byte[] frame = new byte[SkillAddNotifyFrameLength];
        frame[0] = 0xC2;
        frame[1] = 0;                                // C2 帧长是 [1..2] 的 BE u16
        frame[2] = (byte)SkillAddNotifyFrameLength;  // = 11
        frame[3] = 0xA0;
        frame[4] = 0x20;
        frame[5] = 0xFE;
        frame[6] = 0;                      // v101 原生置 0
        frame[7] = skillAddResult;         // v102
        frame[8] = (byte)skillId;          // n77 低字节（原生 __int16 直铺 ⇒ 小端）
        frame[9] = (byte)(skillId >> 8);   // n77 高字节
        frame[10] = flag;                  // v104
        return frame;
    }

    /// <summary>
    /// ★ <c>LABEL_74</c> 的通知实参半字节映射（一手：<c>LOBYTE(v41) = v41 &amp; 0xF0 | 8</c> 等五支）——
    /// 它只改<b>局部变量</b>当 <c>sub_140422FF0</c> 的 a1/a4 实参，<b>绝不写回 <c>sess+182</c></b>
    /// （写回只发生在 <c>LABEL_73</c> 的晋升赋值）。<c>case 4</c> 是 <c>v | 0xF</c>（不清高半字节），
    /// 其余连 <c>0/5/6/7</c> 一起 <c>&amp; 0xF0</c> 清零低半字节。
    /// </summary>
    public static byte Label74NotifyArg(byte state182) => (state182 & 7) switch
    {
        1 => (byte)((state182 & 0xF0) | 0x08),
        2 => (byte)((state182 & 0xF0) | 0x0C),
        3 => (byte)((state182 & 0xF0) | 0x0E),
        4 => (byte)(state182 | 0x0F),
        _ => (byte)(state182 & 0xF0),
    };

    /// <summary>
    /// 奖励施加（原版 <c>sub_14042B990</c>，2556 B）—— 本仓实装 <b>Type 1 / 2 / 8 / 16 / 32 / 64</b>，
    /// 并按原版形态<b>返回待发消息表</b>（调用方负责发送，含 0xA3 通知帧）。
    ///
    /// <para><b>行判据（逐条对应伪码）</b>：① <c>RequireIndex</c> 有效（<c>!= -1</c> 且 <c>&lt;= 0xC7</c>）时
    /// 要求 <c>state(RequireIndex) == RequireState</c>；② 职业门
    /// <c>Class[Class] != 0 ∧ &lt;= ChangeUp + 1</c>。</para>
    ///
    /// <para><b>★ 时序（一手）</b>：0xA2 的顺序是 <c>sub_140429DE0</c>（扣）→ <c>sub_14042B990</c>（奖）
    /// → <b>写状态</b> → <c>sub_140429CD0</c>（初始化进度）。⇒ 本函数读的是<b>旧状态</b>，
    /// 而 S21 数据的 <c>RequireState</c> 全为 <c>1</c> ⇒ <b>奖励只在 state 1→2（交付）那一步施加</b>
    /// —— 接任务（0→1）时不发奖，逻辑自洽。</para>
    ///
    /// <para><b>各类型的状态变更 + 通知实参</b>（一手 = 9 个 <c>sub_140422FF0</c> 调用点的实参向量）：
    /// <c>1</c> ⇒ <c>sess+188 += Value</c>，a4 = <c>Value</c>；
    /// <c>2/16/32/64</c> ⇒ 职业晋升到 <c>1/2/3/4</c>（仅当当前低 4 位未达；★ 写回只发生在
    /// <c>LABEL_73</c>），a4 = <see cref="Label74NotifyArg"/>（★ 该改写<b>不写回</b> <c>sess+182</c>）；
    /// <c>8</c> ⇒ <b>不改状态</b>，只通知，a4 = <c>Value</c>。三族一律 <c>a3 = 记录 Index 列</c>。</para>
    ///
    /// <para>⚠ <b>未实装并登记</b>：<c>Type 5</c>（物品支 —— 分派骨架本轮已读通，见总账 §五.9 下段：
    /// 行 Index 当 136 B 表的记录号，Kind 11/12 走 <c>sub_14035AEA0</c>、Kind 36..43 走 LABEL_47、
    /// 其余走 <c>sub_140390F50</c>，且 Kind12 还要扫 <c>obj+1320</c> 那个未建模容器）·
    /// <c>Type 16</c> 尾支的内部通道（开关 <c>byte_1494FA6E9</c> 静态 0 无写者 + <c>sub_1404CA2E0</c>）
    /// ⇒ 这些行<b>既不产帧也不改状态</b>，由自检 r114-t25..t27 锁住「不许被误接」。</para>
    ///
    /// <para>★ <c>Type 128</c> 已实装（2026-11-04）：写的是 <c>obj+5504/5505</c> = GiantMount 那一对，
    /// 语义由厂商行名坐实（部署件里唯一一行 128 的 <c>Name="5th Class Up - Giant Mount (2)"</c>、
    /// <c>Value="3"</c>）。两格都由 <paramref name="setGiantMount"/> 落到<b>实体</b>（不是 Attributes），
    /// 因为消费方 <c>Viewport</c> 的外观记录 [64] 读的就是实体；装载腿见总账 G-49／§五.1c。</para>
    /// </summary>
    public static List<byte[]> ApplyQuestReward(
        QuestRewardTable rewards,
        ClientSession session,
        int questId,
        int classIndex,
        int changeUp,
        ReadOnlySpan<byte> bitfield,
        int plusStatPoint = 1,
        Func<int, int, int>? recordField = null,
        Random? random = null,
        Action<byte, byte>? setGiantMount = null)
    {
        List<byte[]> frames = [];
        if (session.Attributes is not { } attrs)
        {
            return frames;
        }

        foreach (QuestRewardTable.QuestReward row in rewards.ForQuest(questId))
        {
            if (row.Type is not (1 or 2 or 4 or 8 or 16 or 32 or 64 or 128))
            {
                // Type 5（物品支）—— 未实装，登记（不臆造）。★ 2026-11-04 收窄：分派腿的数据本仓已有
                //   （表项 +4 ItemGroup 判 11/12 与 36..43、+8 KindA 判 0/67，见总账 §五.9 ②），
                //   真缺的是两支给物品体 + 一张运行期 56B 号表（0x149FDF2E8）+ obj+1320 容器。
                continue;
            }

            // ① 状态门（RequireIndex == -1 ⇒ 无条件）
            if (row.RequireIndex >= 0)
            {
                if (row.RequireIndex > MaxWritableQuestId)
                {
                    continue;
                }

                if (GetState(bitfield, row.RequireIndex) != row.RequireState)
                {
                    continue;
                }
            }

            // ② 职业门
            int required = row.ClassRequirementOf(classIndex);
            if (required == 0 || required > changeUp + 1)
            {
                continue;
            }

            // ③ 动作 + 通知。★ 通知实参 a3 = `v7[2]` = 记录的 Index 列（原版是 char ⇒ 超 255 自然截断）；
            //   a4 分两族：Type 1/8 传 `v7[4]` = Value，晋升族传 LABEL_74 的半字节映射值。
            byte notifyArg;
            switch (row.Type)
            {
                case 1:
                    attrs.LevelUpPoints += row.Value;      // sess+188
                    notifyArg = (byte)row.Value;
                    break;
                case 4:
                {
                    // ★ 2026-11-03 R206 实装（一手 `sub_14042B990` 的 `n2 == 4` 支）：
                    //   `v45 = (*(i16*)(obj+184) <= 220) ? 0 : *(i16*)(obj+184) - 220;`
                    //   `v46 = dword_1444D4734 * v45;`  ← 该全局 = Common.dat `PlusStatPoint`
                    //   `obj+188 += v46;` 然后 `sub_140422FF0(..., v7[2], v46)` 通知（a4 = 增量）。
                    //   另：`class == 2`（精灵）时先 `sub_1404644B0(obj, 77, 0, 255)` 加技能 77
                    //   （= 本仓 `ObjectSkillList.TryAdd(77, 0, …)`），并<b>紧接</b>发一支 11B 帧。
                    //   ★ 2026-11-04：该 11B 帧布局已按栈帧定案并落码，见 <see cref="BuildSkillAddNotifyFrame"/>。
                    int level = attrs.Level;                       // obj+184
                    int over = level <= 220 ? 0 : level - 220;
                    int gain = Math.Max(0, plusStatPoint) * over;
                    if (attrs.Class == 2)
                    {
                        // 原生 198..209：先加技能、<b>随即</b>发那支 11B 帧，再回到加点与 0xA3 通知
                        // ⇒ 帧序必须是 11B 在 0xA3 之前（客户端按序刷技能栏/属性栏）。
                        bool added = session.Skills?.TryAdd(77, 0, attrs, recordField) ?? false;
                        frames.Add(BuildSkillAddNotifyFrame(added ? (byte)1 : (byte)0, 77, 0));
                    }

                    attrs.LevelUpPoints += gain;
                    notifyArg = (byte)gain;
                    break;
                }
                case 8:
                    // ★ 2026-11-04 订正旧注释：此处原写「Type 8 只发通知（外加 obj+180==7 时一支 11B
                    //   <b>随机</b>帧，未建模）」—— 两处都不对：那支帧既非随机也非未定案，而是与 Type4
                    //   <b>同一布局</b>的 11B 帧（一手 sub_14042B990 行 220..235），且技能号是<b>常量 272</b>
                    //   （伪码里写成 `for ( j = 272; ; j = 272 )` 是 Hex-Rays 的回填假象，全文仅两处 j 赋值、都是 272）。
                    //   与 Type4 的两点差异：技能号 272、<b>v104 旗 = 1</b>（Type4 是 0）。
                    //   通知实参仍是 v7[4]=Value（本仓已对，不动）。
                    if (attrs.Class == 7)
                    {
                        bool added8 = session.Skills?.TryAdd(272, 0, attrs, recordField) ?? false;
                        frames.Add(BuildSkillAddNotifyFrame(added8 ? (byte)1 : (byte)0, 272, 1));
                    }

                    notifyArg = (byte)row.Value;
                    break;
                case 2:
                    PromoteClass(attrs, 1);
                    notifyArg = Label74NotifyArg(attrs.DBClass);
                    break;
                case 16:
                    PromoteClass(attrs, 2);
                    notifyArg = Label74NotifyArg(attrs.DBClass);
                    // ★ 尾支 `byte_1494FA6E9 == 1 ⇒ sub_1404CA2E0(qword_144829228, &n56, 7)`：
                    //   该开关静态为 0 且无写者（运行期数据采集清单 ①），内部通道实参亦未取证 ⇒ 不接。
                    break;
                case 32:
                    PromoteClass(attrs, 3);
                    notifyArg = Label74NotifyArg(attrs.DBClass);
                    break;
                case 128:
                    // ★ 2026-11-04 落码（一手行 295..302）：`obj+5505 = 0` → `obj+5504 = (v58 % Value) + 1`
                    //   → 通知 a4 取**同一个 pick**（不是 Value！）。两格都在<b>实体</b>上 ⇒ 走回调，
                    //   消费方是 Viewport 外观记录 [64]（装载腿见总账 G-49／§五.1c）。
                    //   取值域已证死：`sub_1404B46A0` 是 min/max 存在两枚全局（懒初始化成 0 与
                    //   0x7FFFFFFF，全库无人改写）的<b>全域</b>分布，924 个调用点各自再做 `% n`／`/ 100`
                    //   归约 ⇒ 它恒返 [0, INT_MAX]。厂商行名亦坐实语义：部署件里唯一一行 128 的
                    //   Name="5th Class Up - Giant Mount (2)"、Value=3 ⇒ 掷出 1..3 之一。
                    // ⚠ Value<=0 原生是 `% 0`（整数除零崩溃）⇒ 本仓<b>不复刻崩溃</b>，整行跳过并登记。
                    if (row.Value <= 0)
                    {
                        continue;
                    }

                    byte mount = (byte)((int)((random ?? Random.Shared).NextInt64(0, 0x8000_0000)
                        % (uint)row.Value) + 1);
                    setGiantMount?.Invoke(mount, 0);
                    notifyArg = mount;
                    break;
                default: // 64
                    PromoteClass(attrs, 4);
                    notifyArg = Label74NotifyArg(attrs.DBClass);
                    break;
            }

            // ★ LP 读在加点<b>之后</b>（原版在 sub_140422FF0 内部才读 obj+188）⇒ 帧内是**更新后**的值
            frames.Add(BuildQuestNotifyFrame((int)session.Id, (byte)row.Index, notifyArg, attrs.LevelUpPoints));
        }

        return frames;
    }

    /// <summary>
    /// 职业晋升（<c>Type 2/16/32/64</c> 共用，= 原版 <c>LABEL_73</c> 的存储段）——
    /// 仅当当前低 4 位<b>未达</b>目标才升：<c>sess+182 = (old &amp; 0xF0) + target</c>、
    /// <c>sess+183 = v40 &amp; 0xF</c>。
    /// ⚠ <b>不含</b> LABEL_74 的半字节改写 —— 那一改写只喂给通知实参，<b>不写回 +182</b>
    /// （一手：<c>LOBYTE(v41) = ...</c> 改的是局部，全函数无 <c>*(obj+182) = v41</c>）。
    /// </summary>
    private static void PromoteClass(CharacterAttributes attrs, int target)
    {
        byte db = attrs.DBClass;
        if ((db & 0x0F) < target)
        {
            byte v40 = (byte)((db & 0xF0) + target);
            attrs.DBClass = v40;
            attrs.ChangeUp = (byte)(v40 & 0x0F);
        }
    }

    /// <summary>
    /// 0xA2 回帧（伪码 <c>BYTE3 = 任务 ID · BYTE4 = 旗(0/0xFF) · BYTE5 = 位图字节</c>）：
    /// <b>6 B <c>C1 06 86 &lt;任务ID&gt; &lt;旗&gt; &lt;位图字节&gt;</c></b>。
    /// </summary>
    public static byte[] BuildQuestStateReply(int questId, byte flag, byte bitfieldByte)
    {
        // ★ 用 QuestStateReplyLength 定长（不写字面量 6）—— 让它承重：
        //   常量若被改错，帧长随之变，自检的 `qs.Length == 6` 立刻红（§四-39 诱饵常量的反面）。
        var frame = new byte[QuestStateReplyLength];
        frame[0] = (byte)(QuestStateHeaderLo & 0xFF);  // 0xC1
        frame[1] = (byte)(QuestStateHeaderLo >> 8);    // 0x06 = 6
        frame[2] = QuestStateHeaderByte2;              // 0x86
        frame[3] = (byte)questId;
        frame[4] = flag;
        frame[5] = bitfieldByte;
        return frame;
    }

}
