using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// 角色属性模型（GS 侧）—— 对齐原版会话对象的**「基础 + 装备加成」双段**结构。
///
/// <para><b>取证（2026-09-17，IDA MCP :13338 反汇编级）</b></para>
///
/// <para><b>1. 双段结构</b>（来源：<c>sub_1404018B0</c> =
/// <c>ObjectManager::CharacterCalcAttribute</c>，函数名取自其自身日志串
/// <c>"[ObjectManager][CharacterCalcAttribute]"</c> @ <c>0x140401f57</c>）：</para>
/// <code>
/// 语义  基础段        装备/加成段
/// Str   sess+0x0E8   sess+0x12C
/// Dex   sess+0x0EC   sess+0x130
/// Vit   sess+0x0F0   sess+0x134
/// Ene   sess+0x0F4   sess+0x138
/// Ldr   sess+0x0F8   sess+0x13C
/// </code>
///
/// <para><b>2. 合计原语</b>（来源：选角回帧构造器 <c>sub_140347EB0</c> 的原始反汇编）：
/// <c>mov eax,[rdi+12Ch]</c> / <c>add eax,[rdi+0E8h]</c>
/// → 输出帧里的是**两段之和**。</para>
///
/// <para><b>3. 迭代骨架</b>：<c>sub_1404018B0</c> 是一个**固定点迭代**
/// （<c>cmp r12d,3E8h / jg</c>，最多 1000 轮）。每轮先做
/// <c>[+0x9D4..9E4] 装备合计 → [+0x118..128] 镜像</c>，再清 <c>12C/134/13C</c>，
/// 然后跑 ~15+ 个 <c>(session, 1)</c> 签名的贡献 pass，直到收敛。</para>
///
    /// <para><b>4. clamp 语义</b>：帧槽 = <c>(u16)min(合计, 65000)</c>。
    /// 常量 <c>0x0FDE8 = 65000</c>，溢出时写入的就是 65000。
    /// <c>u16</c> 在帧里**逐字节写、高字节在前**。三次独立确认：
    /// <para><b>★ 2026-09-17 范围订正</b>：下面这条「高字节在前」**只适用于 <c>sub_1404018B0</c> 的 <c>C1 10 27 FE</c>（16B）帧**，**不可外推**！140B 选角帧与 52B 帧都是 <c>mov word ptr [...], ax</c> = 16 位存储 = **小端**（<c>14034866a</c> / <c>14041e78c</c>）。重写版曾把本结论误推到 140B 帧，已订正 —— 见 GS 总账第十一节。</para>
    /// ① 消费者帧 <c>sub_140347EB0</c>；② 重算引擎 <c>sub_1404018B0</c>；
    /// ③ 加点回帧 <c>sub_140324AC0</c>（其中 <c>dword_14083FA00</c> 实读
    /// <c>00 E8 7D 47</c> = <c>65000.0f</c>）。
    /// 旧的 <c>0x190 = 400</c> 说法是等级阈值 <c>sess+0xB8 &gt;= 400</c>，从不写入帧。</para>
    ///
    /// <para><b>5. 溢出判据是 32 位和</b>（见
    /// <c>sub_140324AC0</c> @ <c>0x14041E79C</c>）：
    /// <c>lea r8d,[rcx+rax] / cmp r8d,0FDE8h / jle</c> —— 先按 32 位相加再判，
    /// 所以 <c>40000+40000</c> 判为溢出写 65000，**不是** wrap 成 14464。
    /// 重写版必须用 <c>int</c> 求和再判，不可先截成 <c>ushort</c>。</para>
    ///
/// <para><b>数据来源</b>：DS 选角回包 9152B 的
/// <c>[64..83]</c> 五维（i32 LE，<c>Strength/Dexterity/Vitality/Energy/Leadership</c>）、
/// <c>[84..115]</c> 派生八项（i32 截断的 float：<c>Life/MaxLife/Mana/MaxMana/BP/MaxBP/Shield/MaxShield</c>）、
/// <c>[52]</c> 可用加点数（<c>LevelUpPoint</c>）。</para>
///
/// <para><b>与选角帧槽的映射</b>（权威槽表见
/// <c>docs/选角回帧_140B权威布局.md</c> §三）：</para>
/// <code>
/// [28..29] min(Str合计, 65000)        [36..37] Life      (clamp)
/// [30..31] min(Dex合计, 65000)        [38..39] 生命量派生（浮点求和）
/// [32..33] min(Vit合计, 65000)        [40..41] Mana      (clamp)
/// [34..35] min(Ene合计, 65000)        [42..43] 魔力派生（浮点求和）
/// [44..45] min(BP, 65000)             [46..47] min(MaxBP, 65000)
/// [48..49] min(Shield, 65000)         [50..51] min(MaxShield, 65000)
/// [62..63] min(Ldr合计, 65000)
/// </code>
/// </summary>
internal sealed class CharacterAttributes
{
    /// <summary>属性槽的 clamp 上限 —— <c>0x0FDE8 = 65000</c>。</summary>
    public const ushort ClampCeiling = 65000;

    /// <summary>五维索引（与加点链路用的属性号 0..4 一致：
    /// 0=Str 1=Dex 2=Vit 3=Ene 4=Ldr，对应原版 <c>sess+0xE8/EC/F0/F4/F8</c>）。</summary>
    public const int StatStrength = 0;
    public const int StatDexterity = 1;
    public const int StatVitality = 2;
    public const int StatEnergy = 3;
    public const int StatLeadership = 4;
    public const int StatCount = 5;

    /// <summary>五点五维的**基础段**（原版 <c>sess+0xE8/EC/F0/F4/F8</c>）。</summary>
    public readonly int[] Base = new int[StatCount];

    /// <summary>五维的**装备/加成段**（原版 <c>sess+0x12C/130/134/138/13C</c>）。</summary>
    public readonly int[] Bonus = new int[StatCount];

    /// <summary>
    /// 五维的**镜像 Add 段**（原版 <c>sess+0x118..0x128</c> = <c>AddStrength..AddLeadership</c>）。
    /// 每轮重算先从装备合计 <c>0x9D4</c> 刷入，再由各 pass 累加。
    /// </summary>
    public readonly int[] Add = new int[StatCount];

    /// <summary>选项 id 11 → AddLife（+360）直写累计。</summary>
    public int DirectAddLife { get; set; }

    /// <summary>选项 id 12 → AddMana（+364）直写累计。</summary>
    public int DirectAddMana { get; set; }

    /// <summary>选项 id 13 → AddMaxBP（+328）直写累计。</summary>
    public int DirectAddMaxBp { get; set; }

    /// <summary>未映射选项 id 计数（不编造目标，只记账）。</summary>
    public int UnmappedOptionCount { get; set; }

    /// <summary>可用加点数（原版 <c>sess+0xBC</c>）。</summary>
    public int LevelUpPoints;

    /// <summary>
    /// 派生八项（原版 <c>sess+0xFC/0x100/0x108/0x10C/0x170..0x178/0x140..0x148</c>）。
    /// 顺序：Life, MaxLife, Mana, MaxMana, BP, MaxBP, Shield, MaxShield。
    ///
    /// <para><b>★ 2026-11-03 容器订正（高/危报告 <c>GameObjectStorage.cs:75</c>）</b>：
    /// 原版这八槽是 <b>f32</b>（<c>+0xFC</c> 等），而本仓此前用 <c>int[]</c> 拉平 ⇒ 脚本经
    /// <c>SET_NUMBER</c> 写 <c>1000.9</c> 生命后容器只剩 <c>1000</c>，读回值与原版 f32 槽不等值，
    /// 且百分比类加成的 0.x 残量逐轮被抹平（长期累积偏差）。现改为 <c>float[]</c>，
    /// <b>与原生同宽</b>。</para>
    ///
    /// <para><b>整数消费点</b>（帧写出、装载器、镜像 i32 面）一律显式截断 ——
    /// 原版这些位置本来就是 <c>(int)</c> / <c>WriteClampedU16</c> 语义，故截断处即原生截断处。</para>
    /// </summary>
    public readonly float[] Derived = new float[8];

    public const int DerivedLife = 0;
    public const int DerivedMaxLife = 1;
    public const int DerivedMana = 2;
    public const int DerivedMaxMana = 3;
    public const int DerivedBp = 4;
    public const int DerivedMaxBp = 5;
    public const int DerivedShield = 6;
    public const int DerivedMaxShield = 7;

    /// <summary>
    /// 从 DS 选角回包（9152B）装载属性。
    /// 只读确实存在的字段；缺失时留 0（**不臆造**）。
    /// </summary>
    public static CharacterAttributes FromDataServerSelectReply(ReadOnlySpan<byte> dgReply)
    {
        if (dgReply.Length < 116)
        {
            throw new ArgumentException(
                "DG select reply shorter than the attribute block (needs >= 116 bytes)",
                nameof(dgReply));
        }

        var attrs = new CharacterAttributes();
        attrs.LevelUpPoints = ReadI32(dgReply, 52);

        // [64..83] 五维基础 —— DS 侧 Strength/Dexterity/Vitality/Energy/Leadership
        for (int i = 0; i < StatCount; i++)
        {
            attrs.Base[i] = ReadI32(dgReply, 64 + i * 4);
        }

        // [84..115] 派生八项（i32 截断的 float）
        for (int i = 0; i < 8; i++)
        {
            attrs.Derived[i] = ReadI32(dgReply, 84 + i * 4);   // i32 截断的 float（原版 DS 侧 (float)DWORD）
        }

        // ---- 这八项里有 4 项**同时**落到另一批会话偏移，而那批才是 52B 加点帧读的字段 ----
        // 装载器 sub_140405210 第 2779-2789 行逐条给死（p_n0x658F 是 int*，索引 ×4 = 字节偏移）：
        //   +0x100 ←(float)reply+88    +0x10C ←(float)reply+96
        //   +0x144 ←clamp(reply+104, 1000)   +0x174 ←reply+112
        // 另四项（+0x148/+0x168/+0x16C/+0x178）装载器**无写点** ⇒ 保持默认 0，
        // 真实写者未仲裁（见 GS 总账 §14.3-①），不要拿 0 当原版结论。
        attrs.SessFloat100 = attrs.Derived[1];
        attrs.SessFloat10C = attrs.Derived[3];
        attrs.SessInt144 = Math.Min((int)attrs.Derived[5], Sess144LoaderClamp);
        attrs.SessInt174 = (int)attrs.Derived[7];

        // ---- §四-27 原版 sub_140405210 同族字段装载 ----
        attrs.DBClass = dgReply[44];
        attrs.Class = (ushort)(dgReply[44] >> 4);
        attrs.ChangeUp = (byte)(dgReply[44] & 0x0F);
        attrs.Experience = BinaryPrimitives.ReadUInt32LittleEndian(dgReply.Slice(56, 4));
        attrs.Money = BinaryPrimitives.ReadUInt32LittleEndian(dgReply.Slice(60, 4));
        if (dgReply.Length >= 6412)
        {
            attrs.FruitAddPoint = BinaryPrimitives.ReadUInt16LittleEndian(dgReply.Slice(6408, 2));
            attrs.FruitSubPoint = BinaryPrimitives.ReadUInt16LittleEndian(dgReply.Slice(6410, 2));
        }

        // ---- ★ 第一百零七轮续四补齐：等级 / 大师等级（原版 sub_140405210 一手）----
        // 伪码逐字（同一段，与上三行相邻）：
        //   *((_WORD *)p_n0x658F + 92)  = *(_WORD *)(raw + 46);   // +184 = Level
        //   p_n0x658F[481]              = *(u16*)(raw + 48);       // +1924 = MasterLevel
        // ⚠ 本条是**真缺口补刀**：此前两处均无写者 ⇒ `sess+184 == 0` 恒成立 ⇒
        //   `0xA2` 的等级门（`RequireMinLevel` 全部 ≥ 150）**在生产恒拒**，任务系统整链不可达。
        //   发现路径 = 0xA2 集成用例超时 → 诊断日志 `class=1 changeUp=0 mlv=0 lv=0`。
        attrs.Level = BinaryPrimitives.ReadUInt16LittleEndian(dgReply.Slice(46, 2));
        attrs.MasterLevel = BinaryPrimitives.ReadUInt16LittleEndian(dgReply.Slice(48, 2));

        if (dgReply.Length >= 6343)
        {
            attrs.MapNumber = BinaryPrimitives.ReadUInt16LittleEndian(dgReply.Slice(6338, 2));
            attrs.PositionX = dgReply[6340];
            attrs.PositionY = dgReply[6341];
            attrs.Dir = dgReply[6342];
        }

        // ★ 2026-10-31 修 C3：重置计数域 —— 原生装载器 sub_140405210 一手：
        //   `p_n0x658F[580] = *(_DWORD *)(raw + 7428)`（580*4 = 2320 = 0x910）。
        if (dgReply.Length >= 7432)
        {
            attrs.LevelProgression = ReadI32(dgReply, 7428);
        }

        if (dgReply.Length >= 7428)
        {
            attrs.ExtInventory = dgReply[7420];
            attrs.ExtWarehouse = dgReply[7421];
            attrs.RuudMoney = BinaryPrimitives.ReadUInt32LittleEndian(dgReply.Slice(MuServer.Protocol.CharacterWireLayout.Ruud, 4));
        }

        return attrs;
    }

    /// <summary>基础 + 加成段（0x12C）—— 供 140B <c>[120..139]</c> 与 52B 帧。</summary>
    public int Total(int stat) => Base[stat] + Bonus[stat];

    /// <summary>
    /// ★ 取证档 §五.1 订正：140B <c>[28..35]/[62]</c> 是**基础单值 clamp**，
    /// 不是 base+bonus。带装备角色该组槽与原版一致地只读 <c>Base</c>。
    /// </summary>
    public ushort ClampedBase(int stat) => Clamp(Base[stat]);

    /// <summary>基础 + 加成段，clamp 到 65000（供 [120..139] 等两段之和槽）。</summary>
    public ushort ClampedTotal(int stat) => Clamp(Total(stat));

    /// <summary><c>min(value, 65000)</c> 的 u16 形态；<b>负值按 u16 回绕</b>（原生
    /// <c>140348668 cmp eax, esi / jg</c> 是有符号上限比较，仅超上限才写 <c>si=65000</c>，
    /// 否则直接 <c>mov [..], ax</c> ⇒ 不钳下限）。</summary>
    public static ushort Clamp(int value)
    {
        return value > ClampCeiling ? ClampCeiling : unchecked((ushort)value);
    }

    /// <summary>
    /// 加点 —— 复刻原版核心 <c>sub_1403FCC60(a1=帧, a2=会话, a3=属性下标, a4=点数)</c>。
    ///
    /// <para><b>★ 2026-09-17 晚终审定名</b>：加点链路是 <c>F3 06</c>
    /// （入口 <c>sub_14041E6C0</c>，CG 一级 <c>case 6</c>），
    /// 而 <c>0x0F 00</c> 是<b>洗点</b>（<c>CCommandManager::DGCommandResetRecv</c>）。
    /// 两者共用同一个 52B <c>C1 34 A0 11</c> 回帧 —— 见铁律 17。</para>
    ///
    /// <para><b>原版语义（逐条对应）</b>：</para>
    /// <list type="number">
    /// <item>守卫 <c>*(u16*)(sess+0x80)==1 &amp;&amp; *(i32*)(sess+0xBC) &gt;= 点数</c>，
    ///   否则返 0（不扣点、不加属性）。</item>
    /// <item>上限 <c>dword_1444D46E4[sess+0x7DC]</c>；判据是
    ///   <c>旧值 + 点数 &lt;= 上限</c>（32 位和，<b>不是</b>先截 u16）。</item>
    /// <item>成功：<c>属性 += 点数</c>、<c>sess+0xBC -= 点数</c>、调
    ///   <c>sub_1404018B0</c> 重算派生属性，返回 1。</item>
    /// <item>失败：仅打日志（<c>sub_1403EB490</c> + 资源串 268），<b>不改任何状态</b>，返回 0。</item>
    /// </list>
    ///
    /// <para>上限取 <see cref="TierTables.StatCeiling"/> —— 原版按 <c>sess+0x7DC</c> 取表
    /// （<c>dword_1444D46E4[*(int*)(sess+0x7DC)]</c>），五个属性共用同一个值；
    /// 该索引实测 <c>[0..3]</c> 同为 65000（字段语义未定，见 <see cref="FormIndex"/>）。</para>
    /// </summary>
    /// <param name="stat">属性下标 0..4（基础五维）。</param>
    /// <param name="points">本次加点数（原版调用点恒传 1）。</param>
    /// <param name="appliedPoints">成功时实际加上的点数。</param>
    /// <returns>是否加点成功（对应原版核心的返回值）。</returns>
    public bool TryAllocate(int stat, int points, out int appliedPoints)
    {
        appliedPoints = 0;
        if (stat < 0 || stat >= StatCount || points <= 0)
        {
            return false;
        }

        // 核心守卫：+0x80 == 1 且 可用点数 >= 本次点数（原版 0x1403FCC66）。
        if (!AddPointProtocol.CoreStatGuard(UsageWord, LevelUpPoints, points))
        {
            return false;
        }

        // 溢出判据是 32 位和再比对（原版 `v11 = a4 + *v9` / `v12 = dword_1444D46E4[v10]` /
        // `v11 <= v12`，其中 v10 = *(int*)(sess+0x7DC) = 档位表行索引，语义未定）。
        // 原版**没有**「上限为 0 就放行」的短路。
        int ceiling = TierTables.StatCeiling(FormIndex);
        if (Base[stat] + points > ceiling)
        {
            return false;
        }

        Base[stat] += points;
        LevelUpPoints -= points;
        appliedPoints = points;
        return true;
    }

    /// <summary>
    /// 洗点 —— 把五维的**已分配点**全部回收进 <see cref="LevelUpPoints"/>。
    ///
    /// <para>对应当前已实装的 <c>0x0F</c>/<c>0x00</c> 链路（<c>DGCommandResetRecv</c>）
    /// 的业务效果。原版不做「逐项归零」而是**扣额度 + 调 <c>sub_14041FAD0</c> 重算**；
    /// 本重写版把「重算」建模为「基础段归零、点数回收」。</para>
    /// </summary>
    /// <param name="pointsReclaimed">回收到的总点数。</param>
    /// <returns>是否发生了洗点（无可回收点时返回 false）。</returns>
    public bool ResetAllocatedPoints(out int pointsReclaimed)
    {
        pointsReclaimed = 0;
        for (int stat = 0; stat < StatCount; stat++)
        {
            // 只回收基础段（装备加成不属于「已分配点」，原版也不归还）。
            if (Base[stat] > 0)
            {
                pointsReclaimed += Base[stat];
                Base[stat] = 0;
            }
        }

        if (pointsReclaimed == 0)
        {
            return false;
        }

        LevelUpPoints += pointsReclaimed;
        return true;
    }

    /// <summary>档位表的行索引 —— 原版 <c>sess+0x7DC</c>。**语义未定**（早先叫「形态」是推断，
    /// 见总账 §十七）：已证的只有「它是 <c>dword_1444D46E4</c> 等档位表的行索引」；
    /// 界由 <c>dword_1444D4264</c> 把关（全库无写者），且它与 <c>sess+0x7E0</c> 处
    /// 一个 20B 字符串字段在 JG 侧三处**成对写入** ⇒ 不像四职业形态。
    /// 本重写版**不装载**此字段 ⇒ 恒 0、取表 <c>[0]</c>（与 0..3 同值 65000，行为一致）。</summary>
    public int FormIndex { get; set; }

    /// <summary>
    /// 用途字 —— 原版 <c>(u16)sess+0x80</c>。**不是职业/形态码**。
    ///
    /// <para>加点入口 <c>sub_14041E6C0</c> 放行 <c>{1,6}</c>，但核心
    /// <c>sub_1403FCC60</c> 只放行 <c>==1</c> ⇒ <c>6</c> 是死路径。
    /// 另一个 handler <c>sub_14029D460</c> 对 <c>!=1</c> 直接打
    /// <c>"[LABYRINTH][ERROR] … not use"</c> ⇒ 语义近「该槽位是否已启用」。</para>
    ///
    /// <para><b>默认 1</b>：重写版尚无该字段的写入者（原版由对象初始化路径设置），
    /// 按「玩家会话已启用」取值，保证加点链路可走通。</para>
    /// </summary>
    public int UsageWord { get; set; } = 1;

    /// <summary>等级域 —— 原版 <c>*(u16*)(sess+0xB8)</c>。加点推进时被改写。</summary>
    public int Level { get; set; }

    /// <summary><c>sess+1924</c>(i32)MasterLevel —— 原版装载器 <c>sub_140405210</c>：<c>p[481] = *(u16*)(raw + 48);</c>
    /// （第一百零七轮续四补齐；此前无写者）。</summary>
    public int MasterLevel { get; set; }

    /// <summary><c>sess+1928</c>(i32)MasterPoint —— 原生由 DS <c>0x0D/00</c> 回包 <c>[48..51]</c> 灌入
    /// （<c>sub_1403B75F0</c>：<c>v4[482] = *(_DWORD*)(rec + 48)</c>）。</summary>
    public int MasterPoint { get; set; }

    /// <summary><c>sess+1932</c>(i64)MasterExperience —— 原生由 DS <c>0x0D/00</c> 回包 <c>[56..63]</c> 灌入
    /// （<c>sub_1403B75F0</c>：<c>*(_QWORD*)(v4 + 483) = *(_QWORD*)(rec + 56)</c>）。</summary>
    public long MasterExperience { get; set; }

    /// <summary>重置计数域 —— 原版 <c>*(i32*)(sess+0x910)</c>。
    /// 洗点的 52B 回帧把它写在 <c>[0x0C]</c>，日志串里对应
    /// <c>"[CommandReset][%s][%s] - (Reset: %d)"</c> 的 <c>%d</c>。</summary>
    public int LevelProgression { get; set; }

    // ================================================================
    //  52B 属性快照帧（C1 34 A0 11）需要的会话字段
    //
    //  2026-09-17 由 sub_14041E6C0 全量反编译定案（完整槽表见 GS 总账第十三节）。
    //  原版这批字段是 **i32 / f32 混排** —— 这正是早先「Derived 八项统一 i32」
    //  模型对不上原版的原因；此处按**真实位宽**分开建模。命名沿用原版偏移，
    //  便于与反汇编逐条对照。
    // ================================================================

    /// <summary><c>sess+0x168</c>（<b>i32</b>）。帧里与 <see cref="SessFloat100"/> 相加后取整
    /// （请求[4]==2 时进 <c>[6..7]</c>；无条件进 <c>[0x10..0x13]</c>）。</summary>
    public int SessInt168 { get; set; }

    /// <summary><c>sess+0x16C</c>（<b>i32</b>）。与 <see cref="SessFloat10C"/> 配对
    /// （请求[4]==3 时进 <c>[6..7]</c>；无条件进 <c>[0x14..0x17]</c>）。</summary>
    public int SessInt16C { get; set; }

    // ---- 原生 sub_1404018B0 L2078/L2084/L2088/L2090 的四个派生槽输入项 ----
    // p[625..628] = +2500/+2504/+2508/+2512（常量项）
    // p[671..674] = +2684..2696（百分比加成）
    // p[686..689] = +2744..2756（百分比扣减）
    // p[698]     = +2792（HP 固定扣减）
    /// <summary><c>sess+0x9C4</c>（p[625]）—— MaxHP 重算常量项。</summary>
    public int SessInt2500 { get; set; }

    /// <summary><c>sess+0x9C8</c>（p[626]）—— MaxMP 重算常量项。</summary>
    public int SessInt2504 { get; set; }

    /// <summary><c>sess+0x9D0</c>（p[628]）—— SD 重算常量项。</summary>
    public int SessInt2512 { get; set; }

    /// <summary><c>sess+0xA7C</c>（p[671]）—— MaxHP 百分比加成。</summary>
    public int SessInt2684 { get; set; }

    /// <summary><c>sess+0xA80</c>（p[672]）—— MaxMP 百分比加成。</summary>
    public int SessInt2688 { get; set; }

    /// <summary><c>sess+0xA88</c>（p[674]）—— SD 百分比加成。</summary>
    public int SessInt2696 { get; set; }

    /// <summary><c>sess+0xAB8</c>（p[686]）—— MaxHP 百分比扣减。</summary>
    public int SessInt2744 { get; set; }

    /// <summary><c>sess+0xABC</c>（p[687]）—— MaxMP 百分比扣减。</summary>
    public int SessInt2748 { get; set; }

    /// <summary><c>sess+0xAC4</c>（p[689]）—— SD 百分比扣减。</summary>
    public int SessInt2756 { get; set; }

    /// <summary><c>sess+0xAE8</c>（p[698]）—— MaxHP 固定扣减。</summary>
    public int SessInt2792 { get; set; }

    /// <summary><c>sess+0x100</c>（<b>f32</b>，非 i32）。原版 <c>0x14041E826 cvtdq2ps + addss</c>。</summary>
    public float SessFloat100 { get; set; }

    /// <summary><c>sess+0x10C</c>（<b>f32</b>，非 i32）。</summary>
    public float SessFloat10C { get; set; }

    /// <summary><c>sess+0x144</c> 的**装载期**上限 —— 原版装载器
    /// <c>sub_140405210</c> 第 2785-2786 行 <c>if (n1000 &gt; 0x3E8) n1000 = 1000;</c>，
    /// 与帧里的 65000 clamp 无关，是另一条、更早的钳位。</summary>
    public const int Sess144LoaderClamp = 1000;

    /// <summary><c>sess+0x144</c>（i32）。与 <see cref="SessInt148"/> 成对：
    /// 和值 clamp 后进 <c>[0xA..0xB]</c>，裸和进 <c>[0x18..0x1B]</c>。</summary>
    public int SessInt144 { get; set; }

    /// <summary><c>sess+0x148</c>（i32）。</summary>
    public int SessInt148 { get; set; }

    /// <summary><c>sess+0x9CC</c>（i32，原生 <c>p_n0x658F[627]</c>）—— BP 重算常量项。</summary>
    public int SessInt2508 { get; set; }

    /// <summary><c>sess+0xA84</c>（i32，原生 <c>p_n0x658F[673]</c>）—— BP 百分比加成（‰? 原生按 /100）。</summary>
    public int SessInt2692 { get; set; }

    /// <summary><c>sess+0xAC0</c>（i32，原生 <c>p_n0x658F[688]</c>）—— BP 百分比扣减。</summary>
    public int SessInt2752 { get; set; }

    /// <summary><c>sess+0x174</c>（i32）。与 <see cref="SessInt178"/> 成对：
    /// 和值 clamp 后进 <c>[8..9]</c>，裸和进 <c>[0x1C..0x1F]</c>。</summary>
    public int SessInt174 { get; set; }

    /// <summary><c>sess+0x178</c>（i32）。</summary>
    public int SessInt178 { get; set; }

    /// <summary>
    /// ★ <c>sess+358</c>(u16)玩家地图号 —— 0x23 落地选 <c>MapGroundItems</c> 桶的键。
    /// 原版装载器 <c>sub_140405210</c>（第 475 行）：
    /// <c>*(_WORD *)(obj + 358) = *(_WORD *)(raw + 6338);</c>
    /// </summary>
    public const int MapNumberUnknown = 0;

    public int MapNumber { get; set; } = MapNumberUnknown;

    /// <summary><c>sess+352</c>(u16)玩家 X —— 原版装载器 <c>sub_140405210</c>：<c>*(_WORD *)(obj + 352) = (u8)raw[6340];</c></summary>
    public int PositionX { get; set; }

    /// <summary><c>sess+354</c>(u16)玩家 Y —— 原版装载器 <c>sub_140405210</c>：<c>*(_WORD *)(obj + 354) = (u8)raw[6341];</c></summary>
    public int PositionY { get; set; }

    /// <summary><c>sess+356</c>(u8)朝向 —— 原版装载器 <c>sub_140405210</c>：<c>*(_BYTE *)(obj + 356) = raw[6342];</c></summary>
    public byte Dir { get; set; }

    /// <summary><c>sess+182</c>(u8)DBClass —— 原版装载器 <c>sub_140405210</c>：<c>*(_BYTE *)(obj + 182) = raw[44];</c></summary>
    public byte DBClass { get; set; }

    // Native obj+192/+194; loaded by sub_140405210 and saved at DS 0x30 +6394/+6396.
    public ushort FruitAddPoint { get; set; }
    public ushort FruitSubPoint { get; set; }

    /// <summary><c>sess+180</c>(u16)Class —— 原版装载器 <c>sub_140405210</c>：<c>*(_WORD *)(obj + 180) = (u8)raw[44] &gt;&gt; 4;</c></summary>
    public ushort Class { get; set; }

    /// <summary><c>sess+183</c>(u8)ChangeUp —— 原版装载器 <c>sub_140405210</c>：<c>*(_BYTE *)(obj + 183) = raw[44] &amp; 0xF;</c></summary>
    public byte ChangeUp { get; set; }

    /// <summary><c>sess+200</c>(i64)Experience —— 原版装载器 <c>sub_140405210</c>：<c>*(_QWORD *)(obj + 200) = *(u32*)(raw + 56);</c></summary>
    public long Experience { get; set; }

    /// <summary><c>sess+216</c>(i64)Money —— 原版装载器 <c>sub_140405210</c>：<c>*(_QWORD *)(obj + 216) = *(u32*)(raw + 60);</c></summary>
    public long Money { get; set; }

    /// <summary><c>sess+2000</c>(i32)ExtInventory (InventoryLevel) —— 原版装载器 <c>sub_140405210</c>：<c>*(_DWORD *)(obj + 2000) = (u8)raw[7420];</c></summary>
    public int ExtInventory { get; set; }

    /// <summary><c>sess+2004</c>(i32)ExtWarehouse —— 原版装载器 <c>sub_140405210</c>：<c>*(_DWORD *)(obj + 2004) = (u8)raw[7421];</c></summary>
    public int ExtWarehouse { get; set; }

    /// <summary><c>sess+224</c>(i64)RuudMoney —— 原版装载器 <c>sub_140405210</c>：<c>*(_QWORD *)(obj + 224) = *(u32*)(raw + 7424);</c></summary>
    public long RuudMoney { get; set; }

    private static int ReadI32(ReadOnlySpan<byte> source, int offset) =>
        BinaryPrimitives.ReadInt32LittleEndian(source.Slice(offset, 4));
}

/// <summary>
/// 加点档位表 —— 复刻原版 <c>sub_140324AC0</c> 使用的四张常量表（行索引 = <c>sess+0x7DC</c>）。
///
/// <para><b>取证方式</b>：<c>ReadProcessMemory</c> 直读运行中的原版 GameServer
/// （PID 46584；未挂调试器，规避 Themida）。**不能静态读** —— 这些表在
/// <c>.data</c> 里运行前全为 0，由配置加载器改写（本项目铁律）。</para>
///
/// <para>下表是**实测真值**（索引 0..19；0..3 = 四职业形态，4..19 = 保留/扩展档）：</para>
/// <code>
/// StatCeiling (dword_1444D46E4)  [0..3]=65000  [4..19]=5,5,5,7,7,5,7,7,5,5,5,5,5,5,5,5
/// DefaultQuota(dword_1444D69CC)  [0..3]=0      [4..7]=1  [8..23]=10000
/// ShapeParamA (dword_1444D69FC)  [0..11]=10000 [12..15]=1 [16..19]=0 [20..35]=100 [36..41]={1,0,1,1,1,1} [58..61]=400 [62..63]=1000
/// ShapeParamB (dword_1444D6A0C)  [0..7]=10000  [8..11]=1  [12..15]=0 [16..31]=100 [32..37]={1,0,1,1,1,1} [54..57]=400 [58..61]=1000
/// ShapeParamC (dword_1444D6A1C)  [0..3]=10000  [4..7]=1   [8..11]=0 [12..27]=100 [28..33]={1,0,1,1,1,1} [50..53]=400 [54..57]=1000
/// </code>
/// <para>注：三张 ShapeParam 表是**同一横向序列的错位窗口**（起点各差 4 项），
/// 它们用于请求帧 <c>[0x2C]/[0x30]/[0x34]</c> 的「不足判」——
/// 客户端上报值小于表值即回错误码 <c>0x81/0x82/0x83</c>。</para>
///
/// <para>另有 <c>unk_1444D6A2C</c>（等级/增量域，<c>[0..3]=1,[4..7]=0,[8..23]=100</c>）
/// 与 <c>dword_1444D69DC</c>（<c>sub_1402D49C0</c> 第 4 参，<c>[0..3]=1,[4..19]=10000</c>）。</para>
///
/// <para>★ 2026-11-01 R144 再补一张同族门表 <c>dword_1444D699C</c>
/// （转职旗门，索引同上）：<c>[0..7]=0 [8..11]=400 [12..15]=0 [16..19]=1</c>
/// —— 四职业 <c>[0..3]</c> 门值恒 0 ⇒ 原码门后的 <c>obj+182 &amp;= 0xF0 / obj+183 = 0</c>
/// 在真实形态上永不执行。</para>
/// </summary>
internal static class TierTables
{
    /// <summary>形态档位数（原版循环按 <c>[0..19]</c> 使用；0..3 为四职业）。</summary>
    public const int FormCount = 20;

    /// <summary><c>dword_1444D46E4</c> —— 五维上限 + 每级上限，按形态索引。</summary>
    private static readonly int[] StatCeilings =
    [
        65000, 65000, 65000, 65000,   // [0..3] 五维总上限
        5, 5, 5, 7, 7, 5, 7, 7,       // [4..11]
        5, 5, 5, 5, 5, 5, 5, 5,       // [12..19]
    ];

    /// <summary><c>dword_1444D69CC</c> —— 缺省额度（容器为空时的回退值）。</summary>
    private static readonly int[] DefaultQuotas =
    [
        0, 0, 0, 0,                   // [0..3]
        1, 1, 1, 1,                   // [4..7]
        10000, 10000, 10000, 10000,   // [8..11]
        10000, 10000, 10000, 10000,   // [12..15]
        10000, 10000, 10000, 10000,   // [16..19]
    ];

    /// <summary>
    /// 属性总上限 —— 原版 <c>dword_1444D46E4[*(int*)(sess+0x7DC)]</c>：**按该会话字段取行**，
    /// 五个属性共用同一个值。实测 <c>[0..3]</c> 恒为 <c>65000</c>，<c>[4..19]</c> 是 5/7 一类小值。
    /// ⚠ 行索引字段的**语义未定**（见 <see cref="CharacterAttributes.FormIndex"/> 与总账 §十七），
    /// 本方法只保证「照表取值」，不解释那一行代表什么。越界返回 0（等价于「任何加点都判溢出」）。
    /// </summary>
    public static int StatCeiling(int tableIndex)
    {
        if (tableIndex < 0 || tableIndex >= StatCeilings.Length)
        {
            return 0;
        }

        return StatCeilings[tableIndex];
    }

    /// <summary>缺省额度 —— <c>dword_1444D69CC[form]</c>；越界返回 0。</summary>
    public static int DefaultQuota(int form)
    {
        if (form < 0 || form >= DefaultQuotas.Length)
        {
            return 0;
        }

        return DefaultQuotas[form];
    }

    /// <summary><c>unk_1444D6A2C</c> —— 等级域。实测 <c>[0..3]=1 [4..7]=0 [8..23]=100</c>。
    /// 原版读它：<c>== -1</c> 时改用 <c>sess[+0xB8] + 1</c>，否则直接取该值当新等级。</summary>
    private static readonly int[] LevelForForms =
    [
        1, 1, 1, 1,                 // [0..3]
        0, 0, 0, 0,                 // [4..7]
        100, 100, 100, 100,         // [8..11]
        100, 100, 100, 100,         // [12..15]
        100, 100, 100, 100,         // [16..19]
    ];

    /// <summary><c>dword_1444D69DC</c> —— 等级推进增量（也是 <c>sub_1402D49C0</c> 第 4 参）。
    /// 实测 <c>[0..3]=1 [4..19]=10000 [20..23]=1 [24..27]=0 [28..31]=100</c>。</summary>
    private static readonly int[] LevelIncrements =
    [
        1, 1, 1, 1,                             // [0..3]
        10000, 10000, 10000, 10000,             // [4..7]
        10000, 10000, 10000, 10000,             // [8..11]
        10000, 10000, 10000, 10000,             // [12..15]
        10000, 10000, 10000, 10000,             // [16..19]
        1, 1, 1, 1,                             // [20..23]
        0, 0, 0, 0,                             // [24..27]
        100, 100, 100, 100,                     // [28..31]
    ];

    /// <summary>等级域取值 —— <c>unk_1444D6A2C[form]</c>；越界返回 -1（走「+1」回退）。</summary>
    public static int LevelForForm(int form)
    {
        if (form < 0 || form >= LevelForForms.Length)
        {
            return -1;
        }

        return LevelForForms[form];
    }

    /// <summary>等级推进增量 —— <c>dword_1444D69DC[form]</c>；越界返回 0。
    /// 实测 <c>[0..3] = 1</c>，即四职业每洗一次 <c>sess+0x910</c> 自增 1。</summary>
    public static int LevelIncrement(int form)
    {
        if (form < 0 || form >= LevelIncrements.Length)
        {
            return 0;
        }

        return LevelIncrements[form];
    }
}

/// <summary>
/// 等级 → 累计经验曲线 —— 复刻原版 <c>qword_14482BB78[]</c>（洗点写块 <c>obj+200</c> 的取值表，
/// 也即 <c>sub_140324AC0:285</c> 的 <c>*((_QWORD*)p+25) = qword_14482BB78[新等级]</c>）。
///
/// <para><b>取证方式（2026-11-01 R144）**live 只读**</b>：<c>ReadProcessMemory</c> 直读运行中的原版
/// GameServer（PID 19964），采样 <c>[0..2199]</c>（脚本 <c>.ida-mcp/read_exp_curve_table_live.ps1</c>，
/// 拟合校验 <c>.ida-mcp/_r144_expcurve_fit.py</c> ⇒ 输出 <c>_r144_expcurve_fit.txt</c>）。
/// 静态读不到：脱壳镜像里这段属 <c>.bss</c> 形态，PE 直读全 0 ⇒ 运行期由装载器构建。</para>
///
/// <para><b>实测结论</b>：有效定义域 <c>[0..401]</c>（<c>[0]=0</c> 未用，<c>[402]=0</c> 之后是邻表字节），
/// 域内 401 项与托管侧既有模型 <see cref="MonsterRewards.Threshold"/> **逐点相等**：
/// <c>qword_14482BB78[n] == MonsterRewards.Threshold(n - 1)</c>。
/// 该托管方法读 <c>Formula.txt</c> 型 17 的 row 0/1（判据 <c>level &lt;= 255</c>），
/// row 0 = <c>(9+L)·L·L·10</c>、row 1 = <c>row0 + (9+(L-255))·(L-255)³·1000</c> ——
/// 与实测的两段曲线是同一式子；row 2 里那个常量 <c>3892250000</c> 正是实测 <c>[401]</c> 的值。</para>
///
/// <para><b>装载器一手（2026-11-01 R145）**由值反推 ⇒ 升为一手**</b>：建表循环在启动初始化
/// <c>sub_14035DF70</c>（离线快照 <c>shard_014</c>；引用点是 PE 段内 RIP-relative 扫描定位的，
/// 脚本 <c>.ida-mcp/_r145_rip_xref.py</c>）：</para>
/// <code>
/// qword_14482BB80[0] = 0;                                        // 即表 [1] = 0
/// for ( i = 1; (int)i &lt;= 400; ++i ) {
///     qword_14482BB80[i] = sub_140309360(dword_148AAF2B0, 17, 0, i);     // 容器, 型 17, row 0
///     if ( i &gt; 0xFF )
///         qword_14482BB80[i] = sub_140309360(dword_148AAF2B0, 17, 1, i); // 256 档起改 row 1
/// }
/// </code>
/// <para><c>qword_14482BB80</c> = 表基址 + 8 ⇒ 写的其实是 <c>[i+1]</c> ⇒ 精确解释实测定义域
/// <c>[0..401]</c> 与「表下标 257 起换第二段」这两条观测；<c>sub_140309360</c> = 公式求值器
/// （托管侧 = <c>FormulaTable</c> + <c>FormulaEvaluator</c>），<c>dword_148AAF2B0</c> = 公式容器全局。
/// 紧随其后的 <c>sub_1403B4C20</c> 是大师经验表的同款建表循环（托管
/// <see cref="MonsterRewards.MasterCumulative"/> 早已按其口径实装 ⇒ 互证）。</para>
///
/// <para>⇒ 本类不再自带一份曲线常量，只做「表下标 → 托管调用」的换算与注释。</para>
/// </summary>
internal static class LevelExpCurve
{
    /// <summary>实测最后一项的下标（<c>[402] = 0</c>，再往后是邻表字节 ⇒ 域外不建模）。</summary>
    public const int MaxModeledLevel = 401;

    /// <summary>
    /// 取「在新等级 <paramref name="level"/> 上应有的累计经验」= 原版 <c>qword_14482BB78[level]</c>
    /// = <c>MonsterRewards.Threshold(level - 1)</c>（<c>Threshold</c> 的入参是**等级**，返回的是
    /// 「离开该等级所需的累计值」，故表下标比它大 1；<c>level &lt;= 0</c> 时 <c>Threshold</c> 自兜 0，
    /// 与实测 <c>[0]=[1]=0</c> 一致）。
    /// <para>越界（<c>&gt; 401</c>）或公式表缺席（宿主允许 <c>Formula.txt</c> 缺失只告警）
    /// 返回 <c>-1</c> = 「读不到」⇒ 调用方保持原值，不猜邻表字节。</para>
    /// </summary>
    public static long CumulativeExperience(int level)
    {
        if (level > MaxModeledLevel)
        {
            return -1;
        }

        // 原版没「公式表缺失」这个状态（启动即建表）；托管宿主允许 Formula.txt 缺席并只告警，
        // 故这里按「读不到」处理 —— 与上面越界同一出口：调用方保持原值。
        if (FormulaTable.Current is null)
        {
            return -1;
        }

        return MonsterRewards.Threshold(level - 1);
    }
}

/// <summary>
/// 洗点链路编排 —— 把原版 <c>DGCommandResetRecv</c>（<c>sub_140324AC0</c>）的
/// **步骤 1~5** 串成一个可测单元。
///
/// <para><b>原版步骤（2026-09-17 live 取证）</b></para>
/// <code>
/// 1. 守卫四关：帧[0xA] 会话号 &lt; 0x6590 / sess[+0x18] != 0
///              / strcmp(sess+0x83, 帧[0xC]) == 0
///              / (sess[+8] == 帧[0x18] 或 帧[0x18] == -2)
/// 2. 预算三校验：帧[0x2C]/[0x30]/[0x34] 与三张表比，**帧值 &gt;= 表值即拒**
///              → 错误码 0x81/0x82/0x83
/// 3. 金币判定与扣减：money(obj+216 = 0xD8) = max(money - 价, 0)；不足 ⇒ **整个写入块跳过**
///              → 扣成功后调 sub_14041FAD0(userIndex, money) 发 22B 金币刷新帧 C3 16 95 FE
///                （★ R143 订正：旧注把它记成「重算角色属性」，其实是金币帧发送器 ——
///                 dword 常量 -23783741 = C3 16 95 FE 与 ⟨金币 BE32⟩ 布局同 0x22 金币袋回帧）
/// 4. 等级/计数推进：obj+184 Level = unk_1444D6A2C[shape]（==-1 ⇒ Level+1）；
///                obj+200 经验 = qword_14482BB78[新等级]（★ R144 已复刻：live 实测 401 项与
///                  托管 Formula.txt 型 17 row0/1 逐点相等 ⇒ 表下标 n = Threshold(n-1)）；
///                obj+2320 Reset += dword_1444D69DC[shape]
/// 5. 三次 sub_1402D49C0 的返回值累加到**请求缓冲**的三个预算槽（不持久 ⇒ 不复刻）；
///                obj+4136.. 三 qword 清 0 与 dword_1444D699C[shape] 门后的
///                obj+182 &= 0xF0 / obj+183 = 0（转职旗）—— 未建模，登记
///                （★ R144 补门值实测 dword_1444D699C = [0×8,400×4,0×4,1×4] ⇒ 四职业 [0..3]
///                 门值恒 0 ⇒ 该支永不触发，不复刻不改变行为）
/// </code>
/// </summary>
internal static class CommandResetFlow
{
    /// <summary>洗点结果分类。</summary>
    public enum Outcome
    {
        /// <summary>洗点成功。</summary>
        Applied,

        /// <summary>预算超限 —— 回 0x81/0x82/0x83。</summary>
        BudgetRejected,

        /// <summary>额度不足 —— 原版 <c>jl</c> 跳过重置，静默返回。</summary>
        QuotaInsufficient,

        /// <summary>无可回收点数。</summary>
        NothingToReset,
    }

    /// <summary>
    /// 编排结果。
    /// <para><c>RemainingMoney</c> = 扣减后的<b>金币</b>（原版写 <c>obj+216</c>，sol2 名 <c>Money</c>；
    /// 2026-11-01 R143 定形：原码 <c>sub_140324AC0:255..277</c> 的「额度」槽
    /// <c>*((_QWORD*)p+27)</c> = 字节 <c>+216 = 0xD8</c> 就是金币槽，本仓此前另开一个
    /// <c>sess+0xD8</c> 影子「洗点额度」属同址双记账 ⇒ 删除影子，直接走 <c>session.Money</c>）。</para>
    /// <para><c>NewLevel</c> = 写块算出的新等级（原版 <c>*(WORD*)(obj+184)</c>；
    /// <c>unk_1444D6A2C[shape] == -1</c> 时取 <c>Level + 1</c>，否则取该表值）。</para>
    /// </summary>
    public readonly record struct Result(
        Outcome Outcome, int PointsReclaimed, byte ErrorCode, long RemainingMoney, int NewLevel);

    /// <summary>
    /// 执行一次洗点。调用方负责先把 <paramref name="attrs"/> 的
    /// <see cref="CharacterAttributes.FormIndex"/> 从会话对象装好，并把返回的
    /// <see cref="Result.RemainingMoney"/> 写回 <c>session.Money</c>（原版 <c>obj+216</c>）、
    /// 按 <see cref="ItemFamilyProtocol.BuildGoldUpdate"/> 发 22B 金币刷新帧
    /// （原码 <c>sub_14041FAD0</c> = **金币刷新帧发送器**，不是属性重算 —— 旧注释误名，R143 订正）。
    /// </summary>
    /// <param name="attrs">角色属性（会被就地改写：等级、<c>LevelProgression</c>、五维与剩余点）。</param>
    /// <param name="availableMoney">当前金币（原版 <c>obj+216</c>，判定与扣减都以它为准）。</param>
    /// <param name="request">已解析的请求帧（提供三个预算值）。</param>
    public static Result Execute(
        CharacterAttributes attrs,
        long availableMoney,
        in CommandResetProtocol.ResetRequest request)
    {
        // 步骤 2：预算三校验（先于一切改动，与原版顺序一致）。
        byte budgetError = CommandResetProtocol.ValidateBudgets(
            attrs.FormIndex, request.Budget1, request.Budget2, request.Budget3);
        if (budgetError != 0)
        {
            return new Result(Outcome.BudgetRejected, 0, budgetError, availableMoney, attrs.Level);
        }

        // 步骤 3：金币判定 + 扣减（原版 if (money >= cost) 才进整个写入块；不足 ⇒ 整块跳过）。
        if (!CommandResetProtocol.TryDeductMoney(availableMoney, attrs.FormIndex, out long remainingMoney))
        {
            return new Result(Outcome.QuotaInsufficient, 0, 0, availableMoney, attrs.Level);
        }

        // 步骤 4：等级/计数写回（原码顺序：先 Level，再经验，再 Reset 计数）。
        int levelDomain = TierTables.LevelForForm(attrs.FormIndex);
        int newLevel = levelDomain == -1 ? attrs.Level + 1 : levelDomain;
        attrs.Level = newLevel;

        // 经验写回（原码 sub_140324AC0:285 `*((_QWORD*)p+25) = qword_14482BB78[新等级]`，字节偏移 = obj+200）。
        // 曲线值 = 2026-11-01 R144 live 只读实测（定义域 [0..401]，见 LevelExpCurve）；
        // 该表由 Formula.txt 型 17 运行期构建，托管侧同一张表 = MonsterRewards.Threshold。
        // 域外（新等级 > 401）原版会读到邻表字节 ⇒ 不猜，保持原值并留此记录。
        long expAtNewLevel = LevelExpCurve.CumulativeExperience(newLevel);
        if (expAtNewLevel >= 0)
        {
            attrs.Experience = expAtNewLevel;
        }

        attrs.LevelProgression += TierTables.LevelIncrement(attrs.FormIndex);

        // 步骤 5：五维回收（原码 ⑤ 的 p[518..522] 循环；即便无可回收点，前面的写块也已执行）。
        if (!attrs.ResetAllocatedPoints(out int reclaimed))
        {
            return new Result(Outcome.NothingToReset, 0, 0, remainingMoney, newLevel);
        }

        return new Result(Outcome.Applied, reclaimed, 0, remainingMoney, newLevel);
    }
}

