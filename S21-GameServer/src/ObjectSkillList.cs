using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// 每对象技能表 —— 原版 <c>obj+1000</c> 指向的 <b>82 槽 × 32 B</b> CSkill 记录数组的托管实装。
///
/// <para><b>一手判据</b>（三段对照，全部来自 <c>ida_pseudo/GameServer_pseudo</c>）：</para>
/// <list type="bullet">
/// <item><c>sub_1404644B0</c> = <c>[CSkillManager][AddSkill]</c>（117 行）—— 四道需求门 + 查重 +
///   找空槽（<c>while (*(WORD*)(rec+12) != 0xFFFF) { if (++i &gt;= 82) return -1; }</c>）
///   + 写记录（<c>sub_14045D970</c>）；</item>
/// <item><c>sub_140464780</c> = RemoveSkill（55 行）—— 清 <c>+8/+10/+12/+14/+16/+20</c> 六个字段，
///   空槽哨兵是 <c>+12 == 0xFFFF</c>；</item>
/// <item><c>sub_140464860</c> = GetSkill（52 行）—— <b>本类走的是它的「map 为空」兜底支</b>：
///   <c>for (i=0; i&lt;82; i++) if ((WORD*)(arr+32i+12) != 0xFFFF &amp;&amp; (该值 == 目标 ‖ *(WORD*)(…+10) == 目标))</c>。</item>
/// </list>
///
/// <para><b>为什么不建 <c>obj+1008</c> 那张 3 B/技能号的索引图</b>：原生两读一写都写成
/// 「图存在就用图，否则扫 82 槽」两支（<c>sub_140464780:24</c>、<c>sub_140464860:29</c>），
/// 兜底支与图支**结果同集**（图只是把槽号缓存下来，AddSkill 同时维护两者
/// —— <c>sub_1404644B0:108..114</c>）。本仓只建权威侧（82 槽数组），少一份可漂移的副本。</para>
///
/// <para><b>32 B 记录里已证的列</b>（写者 <c>sub_14045D970</c>、清者 <c>sub_140464780</c>、
/// 装载初始化 <c>sub_140405210:2867..2895</c>）：<c>+8</c> u8 = <b>等级</b>（AddSkill 的第 4 参，
/// 装载腿传 MagicList 的 <c>[1]</c>；Remove 置 0）· <c>+10</c> u16 <b>技能族归并号</b>（由
/// <c>sub_1403B39C0</c> / 职业序表 <c>qword_147122940[49]</c> 解析，两格都查不到时<b>兜底 = 自号</b>）·
/// <c>+12</c> u16 <b>自号</b>（空槽哨兵 0xFFFF，Remove 是靠 <c>*(_DWORD*)(rec+10) = -1</c>
/// 一次盖掉 <c>+10/+12</c> 两列）· <c>+14</c> u8（AddSkill 的第 5 参，装载腿恒传 <b>255</b>，
/// Remove 置 0xFF ⇒ 这一列是「未设」语义，<strong>不是</strong>等级）· <c>+16</c> u16（AddSkill
/// 从职业序表 <c>qword_14482EE58</c> 带的组号，Remove 置 0xFFFF）· <c>+20</c> dword =
/// 族技能 2584 B 记录的 <c>+260</c> · <c>+24</c> = 其 1.5 倍。
/// ⇒ 本模型落 <c>+12</c>（自号）、<c>+10</c>（族归并号，第九轮按 <c>sub_1403B39C0</c> +
/// <c>sub_14028B6F0</c> + 兜底自号三级解析）与 <c>+8</c>（等级）三列。<c>GetSkill</c> 比「自号 OR 族号」，
/// 而 <c>RemoveSkill</c> <b>只比自号</b> —— 两条匹配式在原版就不等价，本仓照抄不等价。</para>
///
/// <para>★ <b>装载腿的需求门是有条件的</b>：原生 <c>sub_1404644B0</c> 的四道需求门整段包在
/// <c>obj+128 == 1</c> 里，而选角装载循环<b>紧接着</b>就读 <c>*(_WORD*)(obj+128) == 1</c>
/// （<c>sub_140405210:2896</c>）⇒ 本仓按「装载时 obj+128 == 1」处理（在图玩家态），
/// 差异登记在案，不当成已证的无条件门。</para>
///
/// <para><b>生产者</b>：DS 选角回包的 <b>MagicList</b>（<c>sub_140405210:2892</c> 逐槽调 AddSkill）。
/// 一手布局 = 3 B/槽：<c>[0] = 技能号低字节</c>、<c>[1] = 等级</c>、<c>[2] = 技能号高字节</c>，
/// 空哨兵是「低字节 == 0xFF 且高字节 == 0」（此时原生把高字节当 -1 ⇒ 拼出 0xFFFF ⇒ 跳过）。</para>
///
/// <para><b>需求门对玩家恒适用（不是保守假设，是证出来的）</b>：整段需求判定包在
/// <c>if (*(WORD*)(obj+128) == 1 && !dword_1444D73D4)</c> 里，而
/// <c>dword_1444D73D4</c> 在全库<b>只有 4 个读者、零个写者</b> ⇒ 运行期恒 0。</para>
/// </summary>
internal sealed class ObjectSkillList
{
    /// <summary>原生数组长度（<c>sub_1404644B0:99</c> 的 82 与装载尾 <c>:3036</c> 的 <c>mm != 82</c>）。</summary>
    public const int SlotCount = 82;

    /// <summary>技能号上界（<c>n0xBB7 &gt; 0xBB7 ⇒ 拒</c>，即 3000 个技能记录）。</summary>
    public const int MaxSkillIndex = 0xBB7;

    /// <summary>空槽哨兵（记录 <c>+12</c> 的 u16）。</summary>
    public const ushort EmptySentinel = 0xFFFF;

    /// <summary>DS 选角回包里 MagicList 的起点与长度（一手：<c>n916916417 + 6091 + 3*k</c>）。</summary>
    public const int MagicListOffset = 6091;
    public const int MagicListBytes = 3 * SlotCount;

    // 2584 B 技能记录里参与 AddSkill 门的四列（一手 _DWORD 下标 ×4）。
    // ★ 296/344 两列**必须**与 CombatPipeline 的既有常量同值 ⇒ 直接引用，不留第二份真相。
    public const int RecordRequireLevel = 292;                            // v7[73]
    public const int RecordRequireEnergy = CombatPipeline.RecordRequireEnergy;   // v7[74] = 296
    public const int RecordRequireLeadership = 300;                       // v7[75]
    public const int RecordClassColumn = CombatPipeline.RecordClassRequireBase;  // v7[class + 86] = 344
    public const int RecordSkillUseType = 340;        // v7[85]：只有 3/4 才有大师族号

    private readonly ushort[] _index;
    private readonly ushort[] _group;
    private readonly byte[] _level;

    public ObjectSkillList()
    {
        _index = new ushort[SlotCount];
        _group = new ushort[SlotCount];
        Array.Fill(_index, EmptySentinel);
        Array.Fill(_group, EmptySentinel);
        _level = new byte[SlotCount];
    }

    public int UsedSlots
    {
        get
        {
            int n = 0;
            for (int i = 0; i < SlotCount; i++)
            {
                if (_index[i] != EmptySentinel) { n++; }
            }

            return n;
        }
    }

    /// <summary>AddSkill 的六种拒绝原因各自计数（装载腿与运行期共用一张压力表）。</summary>
    public int Added { get; private set; }
    public int RejectedRange { get; private set; }
    public int RejectedRequireLevel { get; private set; }
    public int RejectedRequireEnergy { get; private set; }
    public int RejectedRequireLeadership { get; private set; }
    public int RejectedRequireClass { get; private set; }
    public int RejectedDuplicate { get; private set; }
    public int RejectedNoFreeSlot { get; private set; }

    /// <summary>本会话是否存在 <c>obj+1000</c> 数组（有记录 ⇒ 非空表；原生 GetSkill 的返回 0 支即「不会」）。</summary>
    public bool KnowsAny => UsedSlots > 0;

    /// <summary>
    /// 原生 <c>sub_1404644B0</c> 的门序逐条复刻：越界 → 记录自号 → 等级 → 能量 → 统率 → 职业列 → 查重 → 找空槽。
    /// <paramref name="recordField"/> 是 2584 B 记录的读取器（<c>(skill, byteOffset) → int</c>）；
    /// 表未装载（<c>null</c>）⇒ 一切需求值读 0 ⇒ 与原生「表没装 ⇒ 记录全 0」同形。
    /// </summary>
    public bool TryAdd(int skill, int level, CharacterAttributes attrs, Func<int, int, int>? recordField)
    {
        ArgumentNullException.ThrowIfNull(attrs);
        if (!PassesRequirementGates(skill, attrs, recordField))
        {
            return false;
        }

        if (IndexOf(skill) >= 0)
        {
            // 原生：sub_140464860 查到 ⇒ return -1（同一技能不占两槽）
            RejectedDuplicate++;
            return false;
        }

        int slot = FirstFreeSlot();
        if (slot < 0)
        {
            RejectedNoFreeSlot++;
            return false;
        }

        _index[slot] = (ushort)skill;
        _group[slot] = (ushort)ResolveFamilyGroup(skill, attrs.Class, recordField);
        _level[slot] = (byte)Math.Clamp(level, 0, byte.MaxValue);
        Added++;
        return true;
    }

    /// <summary>
    /// <c>sub_1404644B0</c>/<c>sub_140464BA0</c> 共用的四道需求门（越界/等级/能量/统率/职业列）。
    /// 0x7E 01 的 <c>AddEnhanceSkill</c> 腿只问门、不落 82 槽 ⇒ 单独暴露。
    /// </summary>
    public bool MeetsRequirements(int skill, CharacterAttributes attrs, Func<int, int, int>? recordField)
    {
        ArgumentNullException.ThrowIfNull(attrs);
        return PassesRequirementGates(skill, attrs, recordField);
    }

    private bool PassesRequirementGates(int skill, CharacterAttributes attrs, Func<int, int, int>? recordField)
    {
        int Read(int offset) => recordField is null ? 0 : recordField(skill, offset);

        // 原生把「技能号越界」与「记录自号 > 0xBB7」并进同一条 #1 日志；这里分两计数，语义不变。
        if (skill < 0 || skill > MaxSkillIndex)
        {
            RejectedRange++;
            return false;
        }

        if (Read(0) > MaxSkillIndex)
        {
            RejectedRange++;
            return false;
        }

        if (attrs.Level < Read(RecordRequireLevel))
        {
            RejectedRequireLevel++;
            return false;
        }

        int energy = attrs.Base[CharacterAttributes.StatEnergy] + attrs.Add[CharacterAttributes.StatEnergy];
        if (energy < Read(RecordRequireEnergy))
        {
            RejectedRequireEnergy++;
            return false;
        }

        int leadership = attrs.Base[CharacterAttributes.StatLeadership] + attrs.Add[CharacterAttributes.StatLeadership];
        if (leadership < Read(RecordRequireLeadership))
        {
            RejectedRequireLeadership++;
            return false;
        }

        // 原生：class 越出 [0,16) ⇒ 直接算「职业列为 0」→ #4 拒（sub_1404644B0:57..60）
        int classColumn = (uint)attrs.Class >= 16u
            ? 0 : Read(RecordClassColumn + 4 * (int)attrs.Class);
        if (classColumn == 0 || attrs.ChangeUp + 1 < classColumn)
        {
            RejectedRequireClass++;
            return false;
        }

        return true;
    }

    /// <summary><c>GetSkill</c> 的槽号（自号或族号命中）—— 0x7E 01 的 11B 关联帧取槽号用。</summary>
    public int FindSlotIndex(int skill) => IndexOf(skill);

    /// <summary>把已存在技能的等级改为 <paramref name="level"/>（0x7E 01 的 <c>sub_14028D1C0</c> 同步腿）。</summary>
    internal bool TrySetLevel(int skill, int level)
    {
        int slot = IndexOf(skill);
        if (slot < 0)
        {
            return false;
        }

        _level[slot] = (byte)Math.Clamp(level, 0, byte.MaxValue);
        return true;
    }

    /// <summary>
    /// 技能族归并号（原生记录 <c>+10</c> 那一列）—— 写者 <c>sub_14045D970</c> 的三级解析逐字复刻：
    /// ① <c>sub_1403B39C0</c>：门 = <c>class &lt; 16 ∧ skill ≤ 0xBB7 ∧ 记录 +0 自号 ≤ 0xBB7 ∧（u16）自号 &lt; 0xBB8
    /// ∧ 自号那条记录的 +340（SkillUseType）∈ {3,4}</c>，取值 = 该记录 <c>class</c> 职业块的 dword #29
    /// = MasterSkillTree 的 <c>RelatedSkill</c>（块内偏移 <c>408 + 136·class + 116</c>）；
    /// ② ①拿不到（指针为 0 或值为 0）时问 <c>sub_14028B6F0(qword_147122940, skill, class, 255)</c>
    /// —— <c>255 = 通配组</c>，取记录 <c>+196</c> = EnhanceSkillTree 的 <c>RelatedSkill</c>；
    /// ③ 两格都查不到 ⇒ <b>兜底 = 自号</b>（原生那句 <c>LOWORD(n0xBB8) = n300</c>）。
    /// <para>★ 兜底值**不是伪造**：它就是原生在该技能没有族号时写进 <c>+10</c> 的内容，
    /// 所以 <c>GetSkill</c> 的 <c>+12 == t ‖ +10 == t</c> 在这一格里退化成只比自号。</para>
    /// </summary>
    internal static int ResolveFamilyGroup(int skill, int classIndex, Func<int, int, int>? recordField)
    {
        int Read(int target, int offset) => recordField is null ? -1 : recordField(target, offset);

        if (classIndex is < 0 or > 15 || skill is < 0 or > MaxSkillIndex)
        {
            return skill;
        }

        int self = Read(skill, 0);
        if (self is < 0 or > MaxSkillIndex || self >= 0xBB8)
        {
            return skill;
        }

        if (Read(self, 0) is < 0 or > MaxSkillIndex)
        {
            return skill;
        }

        // ① 的最后一道门：自号那条记录的 +340 必须是 3 或 4（大师族）。
        int useType = Read(self, RecordSkillUseType);
        if (useType is 3 or 4
            && GameObjectMasterSkillTable.TryGetDefinition(self, out GameObjectMasterSkillTable.Definition def)
            && def.Classes.TryGetValue(classIndex, out MasterSkillClassBlock block)
            && block.RelatedSkill != 0)
        {
            return block.RelatedSkill;
        }

        // ② 强化表：sub_14028B6F0 的第 4 参是 255 ⇒ 「组通配」，取该 (class, skill) 的第一条记录。
        if (GameObjectEnhanceSkillTable.TryGetFirstForSkill(skill, classIndex, out GameObjectEnhanceSkillTable.Definition enhance)
            && enhance.RelatedSkill != 0)
        {
            return enhance.RelatedSkill;
        }

        // ③ 两格都查不到 ⇒ 原生把族号写成自号。
        return skill;
    }

    /// <summary>取某槽位记录的 <c>+10</c>（族归并号）；技能不在表里 ⇒ −1（原生取不到记录项，调用方不得写对象字段）。</summary>
    public int GroupOf(int skill)
    {
        int slot = IndexOf(skill);
        return slot < 0 ? -1 : _group[slot];
    }

    /// <summary>
    /// 原生 <c>sub_140464860</c> 的「map 为空」兜底支：扫 82 槽取技能等级；查不到 ⇒ false
    /// （调用方即 0x1E  handler 的「取不到记录项 ⇒ 整支静默」）。
    /// </summary>
    public bool TryGetLevel(int skill, out int level)
    {
        int slot = IndexOf(skill);
        level = slot < 0 ? 0 : _level[slot];
        return slot >= 0;
    }

    /// <summary>原生 <c>sub_140464780</c>：清那一槽的六个字段（本模型即索引 + 等级两列）。</summary>
    public bool Remove(int skill)
    {
        int slot = IndexOfSelf(skill);
        if (slot < 0)
        {
            return false;
        }

        // 原生一次 dword 写盖掉 +10/+12 两列（*(_DWORD*)(rec+10) = -1），另清 +8/+14/+16/+20。
        _index[slot] = EmptySentinel;
        _group[slot] = EmptySentinel;
        _level[slot] = 0;
        return true;
    }

    /// <summary>
    /// <c>GetSkill</c> 的匹配式：自号 <c>+12</c> 或族号 <c>+10</c> 命中都算（一手 <c>sub_140464860:41</c> 的
    /// <c>n40_1 == n40 ‖ *(WORD*)(rec+10) == n40</c>）⇒ AddSkill 的查重与 0x1E/0x4A 的「会不会」都走这一条。
    /// </summary>
    private int IndexOf(int skill)
    {
        if (skill < 0 || skill > ushort.MaxValue)
        {
            return -1;
        }

        for (int i = 0; i < SlotCount; i++)
        {
            if (_index[i] == (ushort)skill || _group[i] == (ushort)skill)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary><c>RemoveSkill</c> 的匹配式与 <c>GetSkill</c> <b>不同</b>：只比自号 <c>+12</c>（一手 <c>sub_140464780:44</c>）。</summary>
    private int IndexOfSelf(int skill)
    {
        if (skill < 0 || skill > ushort.MaxValue)
        {
            return -1;
        }

        for (int i = 0; i < SlotCount; i++)
        {
            if (_index[i] == (ushort)skill)
            {
                return i;
            }
        }

        return -1;
    }

    private int FirstFreeSlot()
    {
        for (int i = 0; i < SlotCount; i++)
        {
            if (_index[i] == EmptySentinel)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// DS 选角回包 → 技能表（一手 <c>sub_140405210:2878..2894</c>）：逐槽取
    /// <c>[0] | ([2] &lt;&lt; 8)</c> 为技能号、<c>[1]</c> 为等级，<b>每一槽都走一遍 AddSkill 的门</b>
    /// （所以「练过但如今不够需求」的技能在装载时就被丢掉 —— 原生行为，不修）。
    /// </summary>
    /// <summary>
    /// 82 槽技能列表帧（原版 <c>sub_1404850D0</c>）：<c>C2 ⟨len hi⟩ ⟨len lo⟩ A0 20 ⟨count⟩ ⟨flag⟩</c>
    /// + 每槽 4B <c>{slot, skill LE16, (8*level)|((skill/0xFF)&amp;7)}</c>。长度 = 7 + 4×count。
    /// </summary>
    internal byte[] BuildClientFrame(byte flag = 0)
    {
        int count = UsedSlots;
        int length = 7 + 4 * count;
        var frame = new byte[length];
        frame[0] = 0xC2;
        frame[1] = (byte)(length >> 8);
        frame[2] = (byte)length;
        frame[3] = 0xA0;
        frame[4] = 0x20;
        frame[5] = (byte)count;
        frame[6] = flag;
        int pos = 7;
        for (int i = 0; i < SlotCount; i++)
        {
            if (_index[i] == EmptySentinel) { continue; }
            frame[pos] = (byte)i;
            BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(pos + 1, 2), _index[i]);
            frame[pos + 3] = (byte)((8 * _level[i]) | ((_index[i] / 0xFF) & 7));
            pos += 4;
        }
        return frame;
    }

    public static ObjectSkillList FromDataServerMagicList(
        ReadOnlySpan<byte> selectReply, CharacterAttributes attrs, Func<int, int, int>? recordField)
    {
        ArgumentNullException.ThrowIfNull(attrs);
        var list = new ObjectSkillList();
        if (selectReply.Length < MagicListOffset + MagicListBytes)
        {
            return list;
        }

        for (int slot = 0; slot < SlotCount; slot++)
        {
            int base3 = MagicListOffset + 3 * slot;
            int low = selectReply[base3];
            int high = selectReply[base3 + 2];
            if (low == 0xFF && high == 0)
            {
                // 原生：high 取 -1 ⇒ 拼出 0xFFFF ⇒ 这一槽不入库
                continue;
            }

            int skill = low | (high << 8);
            if (skill == EmptySentinel)
            {
                continue;
            }

            list.TryAdd(skill, selectReply[base3 + 1], attrs, recordField);
        }

        return list;
    }
}
