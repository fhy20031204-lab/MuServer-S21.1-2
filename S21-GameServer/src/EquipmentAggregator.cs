using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// ★ 装备合计聚合器 —— 复刻原版 <c>sub_140354C90</c>（<b>卸</b>）与 <c>sub_1403537F0</c>（<b>穿</b>）。
///
/// <para><b>取证</b>：2026-09-23 第七十一轮。两侧独立复算后对账：
/// ① IDA <c>disasm</c> 全量（卸 793 / 穿 815 条指令，<c>.ida-mcp/_agg_disasm_off.json</c>）；
/// ② Hex-Rays 伪码解析（<c>.ida-mcp/_gs_140354C90.c</c>）。两侧按「(目标索引, 算子)」逐 case 比对，
/// <b>真分歧 0</b>（残余差异全部是各自解析器的形态缺口，互补而非矛盾）。</para>
///
/// <para><b>★ 订正一条旧账</b>：旧机读表 <c>_gs_equip_type_table_fragment.md</c>（237 case / 96 组）
/// 的生成器正则写死 <c>case (0x…)</c> ⇒ <b>漏掉 Hex-Rays 印成十进制的 <c>case 1:</c>..<c>case 9:</c></b>；
/// 且「ops 赋值后清 pending」会让紧随其后的 <c>goto</c> 失去归属。本轮两侧各修齐后为
/// <b>254 case</b>（扣掉不入表的 3 个 case 后 = 本表 <b>251</b> 条 —— ★ 2026-09-23 第七十七轮订正：
/// 原写「扣掉 4 个空 case 与 1 个纯日志 case 后 = 本表 <b>250</b> 条」，<b>两处都错</b>：
/// 4+1=5 而 254−5=249≠250（**自加不符**），且 <c>SelfTest</c> 断言的是 <c>TableCaseCount == 251</c>
/// （总账 §八十三 亦载「254 → 表内 251」）⇒ 扣的是 3 个，其「空 case / 纯日志 case」的拆分数**未逐项复验**，
/// 故此处只写总数不写拆分）。</para>
///
/// <para><b>结构</b>：<c>switch (槽 +8 的类型码)</c>（u16，1..458）→ 每 case 若干
/// <c>合计区[目标索引] ±= 槽[+23/+25/+27/+29/+31]</c>。合计区 = 对象 dword 数组，
/// <b>索引 ×4 = 字节偏移</b>（本类按索引寻址）。</para>
///
/// <para><b>方向</b>：表内 <see cref="Op.Sign"/> 是<b>「卸」向</b>（取证源 = <c>sub_140354C90</c>）；
/// <b>穿 = 取反</b>。</para>
///
/// <para><b>公式族</b>：17 个站点全部解出 —— 条目 = <c>qword_148AAF2B0</c> 的
/// <b>type 7（<c>//Character</c>，<c>Formula.txt</c> 段头实测）</b>空间，下标由
/// <c>(条目指针 − 基址 − 8) / 40</c> 反推。⚠ 缺表或缺对象 ⇒ <b>计 0 并计入
/// <see cref="AggregateStats.FormulaMissed"/></b>，不冒猜。</para>
///
/// <para>★ <b>实参一侧的原文订正（第一百零四轮 §四-44③）</b>：本段原写「实参是对象字段读
/// （<c>Level/MasterLevel/Strength/Dexterity/Energy/Leadership</c>，<b>逐站点反汇编核过</b>）」——
/// 那句<b>与伪码不符</b>，「核过」二字是超售。实况分三档（地址 = <c>.ida-mcp/_gs_140354C90.c</c>）：
/// ① 传 <c>a2[58]</c> = 字节 <b>232</b> = <b>基础力量</b>（424/425 的 44/45/46 三式，:680/:692/:704）
///    —— 曾被喂成 <c>Dexterity</c>；
/// ② 走<b>无参</b>助手 <c>sub_140309360</c>（48/55/56，:721/:748）—— 曾被硬喂
///    <c>Leadership</c>/<c>Strength</c>；
/// ③ 传 <c>a2[233]</c> = 字节 <b>932</b>（47，:716）—— 本仓<b>未建模</b>该字段，
///    现记 <see cref="Arg.Unmodeled"/> ⇒ 计缺，不再冒充 Strength。
/// ⇒ 引用本段时<b>不要</b>再说「实参都是对象字段读」；逐站点账见总账 §一百一十。</para>
/// </summary>
internal static class EquipmentAggregator
{
    /// <summary>合计区容量（原版索引最大 1427 + 1）。</summary>
    public const int TotalsCapacity = 1428;

    /// <summary>五维合计基索引（Str/Dex/Vit/Ene/Ldr = 629..633 → 字节 0x9D4..0x9E4）。</summary>
    public const int FiveStatBase = 629;

    /// <summary>类型码上界（<c>dec eax; switch 458 cases</c> ⇒ 1..458）。</summary>
    public const int TypeCodeMax = 458;

    /// <summary>公式空间：type 7 = <c>//Character</c>。</summary>
    public const int CharacterFormulaType = 7;

    /// <summary>槽内 option 字偏移（原版 <c>a3 + 23/25/27/29/31</c>，5 枚裸 u16）。</summary>
    public static readonly int[] OptionWordOffsets = [23, 25, 27, 29, 31];

    /// <summary>源值种类。</summary>
    internal enum Src : byte
    {
        /// <summary>槽 <c>+A</c> 的裸 u16。</summary>
        Word = 0,

        /// <summary>公式族 type 7 下标 <c>A</c>，实参掩码 <c>B</c>（见 <see cref="Arg"/>）。</summary>
        Formula = 1,

        /// <summary>结构特例，编号 <c>A</c>（见 <see cref="Special"/>），参数 <c>B</c>。</summary>
        Special = 2,
    }

    /// <summary>公式实参掩码（位或）。</summary>
    [Flags]
    internal enum Arg
    {
        None = 0,
        Level = 1,
        MasterLevel = 2,
        Strength = 4,
        Dexterity = 8,
        Energy = 16,
        Leadership = 32,

        /// <summary>
        /// ★ 第一百零四轮修 §四-44③ —— 原版在该站点读的是**本仓未建模的对象字段**
        /// （47 号公式传 <c>a2[233]</c> = 字节 <b>932</b>；<c>.ida-mcp/_gs_140354C90.c:716</c>）。
        /// <para>为什么不塞 <see cref="None"/>：那等于宣称「这题无参」，求值器会拿<b>零操作数</b>去喂
        /// <c>%d*(…)</c> 里的 <c>%d</c> ⇒ 按「缺操作数 ⇒ 0」静默出一个<b>看着像结果</b>的值。
        /// 为什么不冒充别的字段：那正是本条缺陷的原形（一直喂 Dexterity/Strength）。
        /// ⇒ 显式记 <see cref="AggregateStats.FormulaMissed"/> 并返 0 —— <b>响亮地缺</b>。</para>
        /// </summary>
        Unmodeled = 64,
    }

    /// <summary>结构特例（本类内 switch 分派）。</summary>
    internal enum Special : byte
    {
        /// <summary>56/86/141：<c>合计[150] = 0</c>（清标志，非加减）。</summary>
        Clear150 = 1,

        /// <summary>443（卸独有）：<c>合计[1427] = -1</c>（赋值）。</summary>
        Assign1427Minus1 = 2,

        /// <summary>428：按 <c>槽+37</c> 三分支 → <c>[660/661/662] ±= @23</c> 且 <c>[609/610/611] ±= @25</c>。</summary>
        NestedSwitch37 = 3,

        /// <summary>427：<c>v34 = 公式(7,48) + @23</c> → <c>[629..632]</c>；<c>[633]</c> 仅当 <c>obj word@180 == 4</c>。</summary>
        FormulaV34 = 4,

        /// <summary>411/413：<c>(@23 &lt;&lt; 16) | @25</c>。</summary>
        Compose32 = 5,

        /// <summary>412：<c>((@23 &lt;&lt; 16) | @25) / 1000</c>，同时写 <c>[641]</c> 与 <c>[642]</c>。</summary>
        Compose32Div1000 = 6,

        /// <summary>448/449：<c>@23 + @25</c> → <c>[692]</c>。</summary>
        Add2Word = 7,

        /// <summary>409（卸独有）：召唤物清理，<b>不写合计区</b>（原版只记日志 + 调 <c>gObjSummonKill</c>）。</summary>
        SummonKill = 8,

        /// <summary>424/425 的 <c>[609]</c>：<c>@23 − 公式(7,B)</c>（唯一「字减公式」形态）。</summary>
        WordMinusFormula = 9,

        /// <summary>436/437 的 <c>[700]</c>：<c>公式(7,B) + @23</c>。</summary>
        FormulaPlusWord = 10,
    }

    /// <summary>一条聚合写入：<c>合计[Target] ±= 值</c>。<c>Sign</c> 为「卸」向。</summary>
    internal readonly record struct Op(int Target, int Sign, Src Kind, int A, int B);

    /// <summary>本轮聚合的计数（供自检钉住，不参与判定）。</summary>
    internal sealed class AggregateStats
    {
        /// <summary>命中表并执行的 case 数。</summary>
        public int CasesHit { get; set; }

        /// <summary>执行的写入条数（含公式与特例）。</summary>
        public int OpsApplied { get; set; }

        /// <summary>公式族：表缺该 (7, index) 或未传对象 ⇒ 计 0 的条数。</summary>
        public int FormulaMissed { get; set; }

        /// <summary>公式族：成功求值的条数。</summary>
        public int FormulaEvaluated { get; set; }

        /// <summary>表外的类型码（原版 default 同形，不改合计）。</summary>
        public int UnknownTypeCode { get; set; }
    }

    /// <summary>类型码 → 写入序列（**251** 条，由 <see cref="TableCaseCount"/> 与自检钉住；
    /// 空 case 不入表，与原版 default 同形。★ 第七十七轮订正：原写 250。）。</summary>
    private static readonly Dictionary<int, Op[]> Table = new()
    {
        [1] = [new(609,-1,Src.Word,23,0), new(610,-1,Src.Word,23,0), new(611,-1,Src.Word,23,0)],
        [2] = [new(621,-1,Src.Word,23,0)],
        [3] = [new(609,-1,Src.Word,23,0), new(610,-1,Src.Word,23,0), new(611,-1,Src.Word,23,0), new(621,-1,Src.Word,25,0)],
        [4] = [new(635,-1,Src.Word,23,0)],
        [5] = [new(637,-1,Src.Word,23,0), new(639,-1,Src.Word,25,0)],
        [8] = [new(671,-1,Src.Word,23,0)],
        [9] = [new(672,-1,Src.Word,23,0)],
        [11] = [new(619,-1,Src.Word,23,0), new(620,-1,Src.Word,23,0), new(651,-1,Src.Word,25,0)],
        [29] = [new(641,-1,Src.Word,23,0)],
        [30] = [new(641,-1,Src.Word,23,0), new(648,-1,Src.Word,25,0)],
        [34] = [new(635,-1,Src.Word,23,0)],
        [35] = [new(619,-1,Src.Word,23,0), new(620,-1,Src.Word,23,0)],
        [36] = [new(609,-1,Src.Word,23,0), new(610,-1,Src.Word,23,0)],
        [37] = [new(621,-1,Src.Word,23,0)],
        [38] = [new(625,-1,Src.Word,23,0)],
        [39] = [new(626,-1,Src.Word,23,0)],
        [40] = [new(641,-1,Src.Word,23,0)],
        [41] = [new(641,-1,Src.Word,23,0), new(648,-1,Src.Word,25,0)],
        [44] = [new(619,-1,Src.Word,23,0), new(620,-1,Src.Word,23,0)],
        [45] = [new(621,-1,Src.Word,23,0)],
        [46] = [new(609,-1,Src.Word,23,0)],
        [47] = [new(610,-1,Src.Word,23,0)],
        [48] = [new(625,-1,Src.Word,23,0)],
        [49] = [new(626,-1,Src.Word,23,0)],
        [50] = [new(629,-1,Src.Word,23,0)],
        [51] = [new(630,-1,Src.Word,23,0)],
        [52] = [new(631,-1,Src.Word,23,0)],
        [53] = [new(632,-1,Src.Word,23,0)],
        [54] = [new(633,-1,Src.Word,23,0)],
        [56] = [new(0,-1,Src.Special,1,150)],
        [58] = [new(684,-1,Src.Word,23,0)],
        [71] = [new(636,-1,Src.Word,23,0)],
        [73] = [new(680,-1,Src.Word,23,0)],
        [76] = [new(677,-1,Src.Word,23,0), new(678,-1,Src.Word,23,0), new(679,-1,Src.Word,23,0)],
        [77] = [new(684,-1,Src.Word,23,0)],
        [78] = [new(626,-1,Src.Word,23,0)],
        [79] = [new(625,-1,Src.Word,23,0)],
        [80] = [new(609,-1,Src.Word,23,0), new(610,-1,Src.Word,23,0)],
        [81] = [new(610,-1,Src.Word,23,0), new(621,1,Src.Word,25,0), new(619,-1,Src.Word,27,0), new(620,-1,Src.Word,27,0), new(698,-1,Src.Word,29,0)],
        [82] = [new(614,-1,Src.Word,23,0)],
        [86] = [new(0,-1,Src.Special,1,150)],
        [87] = [new(641,-1,Src.Word,23,0), new(653,-1,Src.Word,25,0)],
        [88] = [new(648,-1,Src.Word,23,0), new(654,-1,Src.Word,25,0)],
        [89] = [new(637,-1,Src.Word,23,0)],
        [90] = [new(639,-1,Src.Word,23,0)],
        [91] = [new(609,-1,Src.Word,23,0), new(610,-1,Src.Word,23,0), new(611,-1,Src.Word,23,0), new(621,-1,Src.Word,25,0)],
        [92] = [new(625,-1,Src.Word,23,0)],
        [93] = [new(626,-1,Src.Word,23,0)],
        [94] = [new(609,-1,Src.Word,23,0), new(610,-1,Src.Word,23,0), new(611,-1,Src.Word,23,0)],
        [95] = [new(621,-1,Src.Word,23,0)],
        [96] = [new(619,-1,Src.Word,23,0), new(620,-1,Src.Word,23,0)],
        [101] = [new(642,-1,Src.Word,23,0)],
        [102] = [new(642,-1,Src.Word,23,0), new(648,-1,Src.Word,25,0)],
        [103] = [new(643,-1,Src.Word,23,0)],
        [112] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0), new(644,-1,Src.Word,25,0)],
        [113] = [new(627,-1,Src.Word,23,0)],
        [114] = [new(628,-1,Src.Word,23,0)],
        [121] = [new(653,-1,Src.Word,23,0), new(625,-1,Src.Word,25,0)],
        [122] = [new(637,-1,Src.Word,23,0)],
        [123] = [new(639,-1,Src.Word,23,0)],
        [124] = [new(625,-1,Src.Word,23,0)],
        [125] = [new(626,-1,Src.Word,23,0)],
        [126] = [new(625,-1,Src.Word,23,0), new(628,-1,Src.Word,25,0)],
        [127] = [new(626,-1,Src.Word,23,0), new(627,-1,Src.Word,23,0)],
        [128] = [new(648,-1,Src.Word,23,0)],
        [129] = [new(646,-1,Src.Word,23,0)],
        [130] = [new(631,-1,Src.Word,23,0)],
        [131] = [new(622,-1,Src.Word,23,0)],
        [132] = [new(622,1,Src.Word,23,0)],
        [134] = [new(625,-1,Src.Word,23,0), new(621,-1,Src.Word,25,0)],
        [135] = [new(671,-1,Src.Word,23,0), new(672,-1,Src.Word,25,0)],
        [136] = [new(671,-1,Src.Word,23,0), new(672,-1,Src.Word,25,0), new(673,-1,Src.Word,27,0)],
        [138] = [new(614,-1,Src.Word,23,0), new(615,-1,Src.Word,25,0)],
        [139] = [new(614,-1,Src.Word,23,0), new(615,-1,Src.Word,25,0), new(637,-1,Src.Word,27,0)],
        [140] = [new(635,-1,Src.Word,23,0), new(672,-1,Src.Word,25,0)],
        [141] = [new(0,-1,Src.Special,1,150)],
        [142] = [new(629,-1,Src.Word,23,0), new(630,-1,Src.Word,23,0), new(631,-1,Src.Word,23,0), new(632,-1,Src.Word,23,0)],
        [143] = [new(660,-1,Src.Word,23,0)],
        [144] = [new(680,-1,Src.Word,23,0)],
        [148] = [new(637,-1,Src.Word,23,0), new(639,-1,Src.Word,25,0)],
        [149] = [new(637,-1,Src.Word,23,0), new(639,-1,Src.Word,25,0)],
        [150] = [new(610,-1,Src.Word,23,0), new(621,1,Src.Word,25,0), new(619,-1,Src.Word,27,0), new(620,-1,Src.Word,27,0), new(698,-1,Src.Word,29,0)],
        [151] = [new(610,-1,Src.Word,23,0), new(621,1,Src.Word,25,0), new(619,-1,Src.Word,27,0), new(620,-1,Src.Word,27,0), new(698,-1,Src.Word,29,0)],
        [152] = [new(610,-1,Src.Word,23,0), new(619,-1,Src.Word,27,0), new(620,-1,Src.Word,27,0)],
        [153] = [new(622,-1,Src.Word,23,0)],
        [154] = [new(622,-1,Src.Word,23,0), new(621,-1,Src.Word,25,0)],
        [155] = [new(631,-1,Src.Word,23,0)],
        [161] = [new(629,-1,Src.Word,23,0), new(630,-1,Src.Word,23,0), new(631,-1,Src.Word,23,0), new(632,-1,Src.Word,23,0)],
        [162] = [new(677,-1,Src.Word,23,0), new(678,-1,Src.Word,23,0), new(679,-1,Src.Word,23,0)],
        [163] = [new(684,-1,Src.Word,23,0)],
        [164] = [new(684,-1,Src.Word,23,0)],
        [165] = [new(625,-1,Src.Word,23,0), new(621,-1,Src.Word,25,0)],
        [169] = [new(618,1,Src.Word,23,0)],
        [174] = [new(689,-1,Src.Word,23,0)],
        [175] = [new(687,-1,Src.Word,23,0)],
        [176] = [new(682,-1,Src.Word,23,0), new(683,-1,Src.Word,23,0)],
        [177] = [new(686,-1,Src.Word,23,0)],
        [179] = [new(609,-1,Src.Word,23,0), new(610,-1,Src.Word,23,0), new(611,-1,Src.Word,23,0)],
        [180] = [new(621,-1,Src.Word,23,0)],
        [181] = [new(637,-1,Src.Word,23,0)],
        [182] = [new(609,-1,Src.Word,23,0), new(610,-1,Src.Word,23,0), new(611,-1,Src.Word,23,0)],
        [183] = [new(634,-1,Src.Word,23,0)],
        [187] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [190] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [191] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [192] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [193] = [new(641,-1,Src.Word,23,0)],
        [194] = [new(642,-1,Src.Word,23,0)],
        [195] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [196] = [new(621,-1,Src.Word,23,0)],
        [197] = [new(610,-1,Src.Word,23,0)],
        [198] = [new(625,-1,Src.Word,23,0)],
        [199] = [new(626,-1,Src.Word,23,0)],
        [200] = [new(609,-1,Src.Word,23,0)],
        [201] = [new(653,-1,Src.Word,23,0), new(625,-1,Src.Word,25,0)],
        [202] = [new(637,-1,Src.Word,23,0)],
        [203] = [new(639,-1,Src.Word,23,0)],
        [204] = [new(619,-1,Src.Word,23,0), new(620,-1,Src.Word,23,0)],
        [212] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [213] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [217] = [new(692,-1,Src.Word,23,0)],
        [219] = [new(646,-1,Src.Word,23,0)],
        [220] = [new(692,-1,Src.Word,23,0)],
        [226] = [new(646,-1,Src.Word,23,0)],
        [242] = [new(681,-1,Src.Word,23,0)],
        [246] = [new(609,-1,Src.Word,23,0), new(610,-1,Src.Word,23,0), new(611,-1,Src.Word,23,0), new(692,-1,Src.Word,25,0)],
        [247] = [new(641,-1,Src.Word,23,0)],
        [253] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [254] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [255] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [256] = [new(625,-1,Src.Word,23,0)],
        [257] = [new(626,-1,Src.Word,23,0)],
        [258] = [new(619,-1,Src.Word,23,0), new(620,-1,Src.Word,23,0)],
        [259] = [new(609,-1,Src.Word,23,0)],
        [260] = [new(610,-1,Src.Word,23,0)],
        [261] = [new(621,-1,Src.Word,23,0)],
        [262] = [new(637,-1,Src.Word,23,0)],
        [263] = [new(639,-1,Src.Word,23,0)],
        [274] = [new(684,-1,Src.Word,23,0), new(684,-1,Src.Word,25,0)],
        [278] = [new(684,-1,Src.Word,23,0), new(684,-1,Src.Word,25,0), new(682,-1,Src.Word,27,0), new(682,-1,Src.Word,29,0)],
        [283] = [new(629,-1,Src.Word,23,0), new(630,-1,Src.Word,25,0), new(631,-1,Src.Word,27,0), new(632,-1,Src.Word,29,0), new(633,-1,Src.Word,31,0)],
        [288] = [new(629,-1,Src.Word,23,0), new(630,-1,Src.Word,25,0), new(631,-1,Src.Word,27,0), new(632,-1,Src.Word,29,0), new(633,-1,Src.Word,31,0)],
        [293] = [new(692,-1,Src.Word,23,0), new(695,-1,Src.Word,25,0)],
        [294] = [new(619,-1,Src.Word,23,0), new(620,-1,Src.Word,23,0), new(696,-1,Src.Word,25,0)],
        [295] = [new(692,-1,Src.Word,23,0), new(695,-1,Src.Word,25,0)],
        [296] = [new(692,-1,Src.Word,23,0), new(695,-1,Src.Word,25,0)],
        [298] = [new(619,-1,Src.Word,23,0), new(620,-1,Src.Word,23,0), new(696,-1,Src.Word,25,0)],
        [299] = [new(619,-1,Src.Word,23,0), new(620,-1,Src.Word,23,0), new(696,-1,Src.Word,25,0)],
        [301] = [new(611,-1,Src.Word,23,0), new(621,-1,Src.Word,25,0), new(619,-1,Src.Word,27,0), new(620,-1,Src.Word,27,0), new(698,-1,Src.Word,29,0)],
        [302] = [new(611,-1,Src.Word,23,0), new(621,-1,Src.Word,25,0), new(698,-1,Src.Word,29,0)],
        [303] = [new(611,-1,Src.Word,23,0), new(621,-1,Src.Word,25,0)],
        [304] = [new(677,-1,Src.Word,23,0), new(678,-1,Src.Word,23,0), new(679,-1,Src.Word,23,0), new(693,-1,Src.Word,25,0)],
        [305] = [new(684,-1,Src.Word,23,0), new(694,-1,Src.Word,25,0)],
        [311] = [new(677,-1,Src.Word,23,0), new(678,-1,Src.Word,23,0), new(679,-1,Src.Word,23,0)],
        [312] = [new(682,-1,Src.Word,23,0), new(683,-1,Src.Word,23,0)],
        [313] = [new(684,-1,Src.Word,23,0)],
        [317] = [new(647,-1,Src.Word,23,0), new(677,-1,Src.Word,25,0), new(678,-1,Src.Word,25,0), new(679,-1,Src.Word,25,0)],
        [319] = [new(647,-1,Src.Word,23,0), new(677,-1,Src.Word,25,0), new(678,-1,Src.Word,25,0), new(679,-1,Src.Word,25,0)],
        [320] = [new(647,-1,Src.Word,23,0), new(677,-1,Src.Word,25,0), new(678,-1,Src.Word,25,0), new(679,-1,Src.Word,25,0)],
        [325] = [new(691,-1,Src.Word,23,0), new(624,-1,Src.Word,25,0)],
        [326] = [new(609,-1,Src.Word,23,0), new(610,-1,Src.Word,23,0), new(611,-1,Src.Word,23,0), new(686,-1,Src.Word,25,0), new(621,-1,Src.Word,27,0), new(624,-1,Src.Word,29,0), new(625,-1,Src.Word,31,0)],
        [329] = [new(609,-1,Src.Word,23,0), new(610,-1,Src.Word,23,0), new(611,-1,Src.Word,23,0), new(686,-1,Src.Word,25,0), new(621,-1,Src.Word,27,0), new(624,-1,Src.Word,29,0), new(625,-1,Src.Word,31,0)],
        [330] = [new(609,-1,Src.Word,23,0), new(610,-1,Src.Word,23,0), new(611,-1,Src.Word,23,0), new(686,-1,Src.Word,25,0), new(621,-1,Src.Word,27,0), new(624,-1,Src.Word,29,0), new(625,-1,Src.Word,31,0)],
        [331] = [new(609,-1,Src.Word,23,0), new(610,-1,Src.Word,23,0), new(611,-1,Src.Word,23,0), new(686,-1,Src.Word,25,0), new(621,-1,Src.Word,27,0), new(624,-1,Src.Word,29,0), new(625,-1,Src.Word,31,0)],
        [332] = [new(609,-1,Src.Word,23,0), new(610,-1,Src.Word,23,0), new(611,-1,Src.Word,23,0), new(686,-1,Src.Word,25,0), new(621,-1,Src.Word,27,0), new(624,-1,Src.Word,29,0), new(625,-1,Src.Word,31,0)],
        [334] = [new(691,-1,Src.Word,23,0), new(624,-1,Src.Word,25,0)],
        [335] = [new(609,-1,Src.Word,23,0), new(610,-1,Src.Word,23,0), new(611,-1,Src.Word,23,0), new(686,-1,Src.Word,25,0), new(621,-1,Src.Word,27,0), new(624,-1,Src.Word,29,0), new(625,-1,Src.Word,31,0)],
        [336] = [new(691,-1,Src.Word,23,0), new(624,-1,Src.Word,25,0)],
        [340] = [new(663,-1,Src.Word,23,0), new(664,-1,Src.Word,23,0), new(665,-1,Src.Word,23,0)],
        [341] = [new(663,-1,Src.Word,23,0), new(664,-1,Src.Word,23,0), new(665,-1,Src.Word,23,0)],
        [345] = [new(672,-1,Src.Word,23,0)],
        [346] = [new(609,-1,Src.Word,23,0), new(610,-1,Src.Word,23,0), new(611,-1,Src.Word,23,0)],
        [347] = [new(621,-1,Src.Word,23,0)],
        [348] = [new(629,-1,Src.Word,23,0), new(630,-1,Src.Word,23,0), new(631,-1,Src.Word,23,0), new(632,-1,Src.Word,23,0)],
        [349] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [350] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [351] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [352] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [353] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [354] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [355] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [356] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [357] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [358] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [359] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [360] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [361] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [362] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [363] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [364] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [365] = [new(621,-1,Src.Formula,31,7), new(609,-1,Src.Formula,30,7)],
        [366] = [new(621,-1,Src.Formula,33,11), new(620,-1,Src.Formula,32,11), new(619,-1,Src.Formula,32,11)],
        [367] = [new(621,-1,Src.Formula,35,19), new(610,-1,Src.Formula,34,19)],
        [368] = [new(621,-1,Src.Formula,31,7), new(609,-1,Src.Formula,30,7)],
        [369] = [new(621,-1,Src.Formula,31,7), new(609,-1,Src.Formula,30,7)],
        [370] = [new(621,-1,Src.Formula,33,11), new(620,-1,Src.Formula,32,11), new(619,-1,Src.Formula,32,11)],
        [371] = [new(621,-1,Src.Formula,33,11), new(620,-1,Src.Formula,32,11), new(619,-1,Src.Formula,32,11)],
        [372] = [new(621,-1,Src.Formula,35,19), new(610,-1,Src.Formula,34,19)],
        [373] = [new(621,-1,Src.Formula,35,19), new(610,-1,Src.Formula,34,19)],
        [380] = [new(206,-1,Src.Word,23,0), new(207,-1,Src.Word,23,0), new(619,-1,Src.Word,25,0), new(620,-1,Src.Word,25,0)],
        [381] = [new(206,-1,Src.Word,23,0), new(207,-1,Src.Word,23,0), new(619,-1,Src.Word,25,0), new(620,-1,Src.Word,25,0)],
        [382] = [new(206,-1,Src.Word,23,0), new(207,-1,Src.Word,23,0), new(619,-1,Src.Word,25,0), new(620,-1,Src.Word,25,0)],
        [385] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [386] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [387] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [388] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [389] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [390] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [391] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [392] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [393] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [394] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0)],
        [395] = [new(620,-1,Src.Formula,40,0), new(619,-1,Src.Formula,40,0), new(618,-1,Src.Formula,41,0)],
        [396] = [new(690,-1,Src.Word,23,0)],
        [397] = [new(691,-1,Src.Word,23,0)],
        [398] = [new(690,-1,Src.Word,23,0)],
        [399] = [new(691,-1,Src.Word,23,0)],
        [400] = [new(609,-1,Src.Word,23,0), new(610,-1,Src.Word,23,0), new(611,-1,Src.Word,23,0)],
        [401] = [new(621,-1,Src.Word,23,0)],
        [402] = [new(629,-1,Src.Word,23,0), new(630,-1,Src.Word,23,0), new(631,-1,Src.Word,23,0), new(632,-1,Src.Word,23,0)],
        [405] = [new(675,-1,Src.Word,23,0), new(692,-1,Src.Word,25,0), new(619,-1,Src.Word,27,0), new(620,-1,Src.Word,27,0)],
        [406] = [new(675,-1,Src.Word,23,0), new(692,-1,Src.Word,25,0), new(619,-1,Src.Word,27,0), new(620,-1,Src.Word,27,0)],
        [407] = [new(675,-1,Src.Word,23,0), new(692,-1,Src.Word,25,0), new(619,-1,Src.Word,27,0), new(620,-1,Src.Word,27,0)],
        [408] = [new(675,-1,Src.Word,23,0), new(692,-1,Src.Word,25,0), new(619,-1,Src.Word,27,0), new(620,-1,Src.Word,27,0)],
        [409] = [new(0,-1,Src.Special,8,0)],
        [410] = [new(676,-1,Src.Word,23,0)],
        [411] = [new(625,-1,Src.Special,5,25)],
        [412] = [new(641,-1,Src.Special,6,0), new(642,-1,Src.Special,6,0)],
        [413] = [new(699,1,Src.Special,5,25)],
        [420] = [new(641,-1,Src.Word,23,0), new(642,-1,Src.Word,23,0), new(619,-1,Src.Word,25,0), new(620,-1,Src.Word,25,0)],
        [424] = [new(700,-1,Src.Word,25,0), new(659,-1,Src.Word,27,0), new(700,-1,Src.Formula,44,4), new(659,-1,Src.Formula,45,4), new(621,-1,Src.Formula,47,(int)Arg.Unmodeled), new(609,1,Src.Special,9,46)],
        [425] = [new(700,-1,Src.Word,25,0), new(659,-1,Src.Word,27,0), new(700,-1,Src.Formula,44,4), new(659,-1,Src.Formula,45,4), new(621,-1,Src.Formula,47,(int)Arg.Unmodeled), new(609,1,Src.Special,9,46)],
        [427] = [new(0,-1,Src.Special,4,48)],
        [428] = [new(0,-1,Src.Special,3,0)],
        [429] = [new(621,-1,Src.Word,23,0)],
        [436] = [new(609,-1,Src.Formula,56,0), new(700,-1,Src.Special,10,55)],
        [437] = [new(609,-1,Src.Formula,56,0), new(700,-1,Src.Special,10,55)],
        [443] = [new(0,-1,Src.Special,2,1427)],
        [446] = [new(684,-1,Src.Word,23,0)],
        [447] = [new(645,-1,Src.Word,23,0)],
        [448] = [new(692,-1,Src.Special,7,23)],
        [449] = [new(692,-1,Src.Special,7,23)],
        [450] = [new(660,-1,Src.Word,23,0), new(661,-1,Src.Word,23,0), new(662,-1,Src.Word,23,0)],
        [451] = [new(619,-1,Src.Word,23,0), new(620,-1,Src.Word,23,0)],
        [452] = [new(625,-1,Src.Word,23,0)],
        [453] = [new(626,-1,Src.Word,23,0)],
        [454] = [new(627,-1,Src.Word,23,0)],
        [455] = [new(660,-1,Src.Word,23,0), new(661,-1,Src.Word,23,0), new(662,-1,Src.Word,23,0)],
        [456] = [new(625,-1,Src.Word,23,0)],
        [457] = [new(626,-1,Src.Word,23,0)],
        [458] = [new(627,-1,Src.Word,23,0)],
    };

    /// <summary>表的 case 条数（自检钉住）。</summary>
    public static int TableCaseCount => Table.Count;

    /// <summary>表的写入总条数（自检钉住）。</summary>
    public static int TableOpCount => Table.Values.Sum(static v => v.Length);

    /// <summary>自检用：表内每条写入的目标索引都在容量内，且 <see cref="Src"/> 取值合法。</summary>
    public static bool AllTargetsWithinCapacity()
    {
        foreach (Op[] ops in Table.Values)
        {
            foreach (Op op in ops)
            {
                if (op.Target < 0 || op.Target >= TotalsCapacity)
                {
                    return false;
                }

                if (op.Kind is not (Src.Word or Src.Formula or Src.Special))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// 施加一件装备的全部 option 贡献到合计区。
    /// </summary>
    /// <param name="slot">装备槽（读 <c>+8</c> 类型码与 <c>+23..+31</c> option 字）。</param>
    /// <param name="totals">合计区（长度须 ≥ <see cref="TotalsCapacity"/>）。</param>
    /// <param name="equip"><c>true</c> = 穿（表内 Sign 取反）· <c>false</c> = 卸（照表内 Sign）。</param>
    /// <param name="go">对象（公式族实参来源；缺 ⇒ 公式计 0 并计数）。</param>
    /// <param name="stats">可选计数。</param>
    public static void Apply(
        ItemSlot slot,
        int[] totals,
        bool equip,
        GameObject? go = null,
        AggregateStats? stats = null)
    {
        ArgumentNullException.ThrowIfNull(slot);
        ArgumentNullException.ThrowIfNull(totals);
        if (totals.Length < TotalsCapacity)
        {
            throw new ArgumentException(
                $"合计区长度须 >= {TotalsCapacity}，实得 {totals.Length}", nameof(totals));
        }

        if (slot.IsEmpty)
        {
            return;
        }

        int typeCode = slot.GetUInt16(8);
        if (!Table.TryGetValue(typeCode, out Op[]? ops))
        {
            if (stats is not null)
            {
                stats.UnknownTypeCode++;
            }

            return;
        }

        if (stats is not null)
        {
            stats.CasesHit++;
        }

        foreach (Op op in ops)
        {
            // 表内 Sign 是「卸」向；穿 = 取反（见类注释「方向」）
            int sign = equip ? -op.Sign : op.Sign;

            if (op.Kind == Src.Special)
            {
                ApplySpecial(slot, totals, sign, (Special)op.A, op.B, op.Target, go, stats);
                if (stats is not null)
                {
                    stats.OpsApplied++;
                }

                continue;
            }

            int value = op.Kind switch
            {
                Src.Word => slot.GetUInt16(op.A),
                Src.Formula => (int)EvaluateFormula(op.A, (Arg)op.B, go, stats),
                _ => 0,
            };

            totals[op.Target] += sign * value;
            if (stats is not null)
            {
                stats.OpsApplied++;
            }
        }
    }

    /// <summary>
    /// 结构特例。目标索引 <paramref name="target"/> 取自表项（<paramref name="b"/> 的语义按特例而定）。
    /// </summary>
    private static void ApplySpecial(
        ItemSlot slot,
        int[] totals,
        int sign,
        Special sp,
        int b,
        int target,
        GameObject? go,
        AggregateStats? stats)
    {
        switch (sp)
        {
            case Special.Clear150:
                // 赋值型：目标索引由 B 承载（表内 Target 只占位）
                totals[b] = 0;
                break;

            case Special.Assign1427Minus1:
                totals[b] = -1;
                break;

            case Special.NestedSwitch37:
                switch (slot.GetByte(37))
                {
                    case 1:
                        totals[660] += sign * slot.GetUInt16(23);
                        totals[609] += sign * slot.GetUInt16(25);
                        break;
                    case 2:
                        totals[661] += sign * slot.GetUInt16(23);
                        totals[610] += sign * slot.GetUInt16(25);
                        break;
                    case 3:
                        totals[662] += sign * slot.GetUInt16(23);
                        totals[611] += sign * slot.GetUInt16(25);
                        break;
                }

                break;

            case Special.FormulaV34:
            {
                // ★ 第一百零四轮修 §四-44③：427 号站点（原版 <c>case 0x1AB</c>，:721）走的是
                //   **无参**助手 <c>sub_140309360(&unk,7,48)</c> ⇒ 掩码给 None。
                //   原先硬喂 Leadership 是凭 C# 侧臆造（本仓字段名恰有 Leadership，看着最像），
                //   数值影响面 = Formula.txt 的 48 号 "%d/100+%d*0"（第二实参被 ×0 吞，
                //   **第一实参值敏感**）⇒ 未接线时先记账，接线前必修（同 §四-23 那条红线）。
                int v34 = (int)EvaluateFormula(b, Arg.None, go, stats) + slot.GetUInt16(23);
                totals[629] += sign * v34;
                totals[630] += sign * v34;
                totals[631] += sign * v34;
                totals[632] += sign * v34;
                if (ReadObjectWord(go, 180) == 4)
                {
                    totals[633] += sign * v34;
                }

                break;
            }

            case Special.Compose32:
                // 411/413：movzx ecx,[r8+17h] ; movzx eax,[r8+19h] ; shl ecx,10h ; or ecx,eax
                totals[target] += sign * ((slot.GetUInt16(23) << 16) | slot.GetUInt16(25));
                break;

            case Special.Compose32Div1000:
                // 412：上式的组合值再 /1000。★ 第一百零四轮修 §四-44②：原版是**无符号**除
                //   （`.ida-mcp/_gs_140354C90.c:656` 的 `/ 0x3E8u`），而组合值是 32 位
                //   （@23 高 16 位 | @25 低 16 位）⇒ @23 ≥ 0x8000 时按 int 解读是**负数**，
                //   C# 整除向零取整会得到负商，与原版差一个数量级（原版恒 ≥0）。
                //   现按 uint 除再按位回写 int（两侧位型一致，只是除法换无符号域）。
                // ★ 只写**自己的 target**：表内 412 有 [641]/[642] 两条，各写各的（勿在此双写）
                totals[target] += sign
                    * (int)(((uint)slot.GetUInt16(23) << 16 | slot.GetUInt16(25)) / 1000u);
                break;

            case Special.Add2Word:
                totals[target] += sign * (slot.GetUInt16(23) + slot.GetUInt16(25));
                break;

            case Special.SummonKill:
                // 409：原版只调 gObjSummonKill 并记日志，不写合计区 ⇒ 如实空转
                break;

            case Special.WordMinusFormula:
                // 424/425 的 [609]：+= (@23 - 公式(7,46))
                // ★ 第一百零四轮修 §四-44③：实参 = **基础力量**，不是 Dexterity ——
                //   原版该站点传 <c>a2[58]</c>，而 <c>a2</c> 是 <c>unsigned int*</c>
                //   ⇒ 字节 <b>232</b>（同文件 :680/:692/:704 三式同此），而本仓自己的
                //   <c>AddPointProtocol.SessionOffsetFor</c> 与 <c>EvaluateFormula</c> 里
                //   「Strength ↔ ReadObjectI32(go, 232)」两侧都证明 232 = Str。
                totals[target] += sign
                    * (slot.GetUInt16(23) - (int)EvaluateFormula(b, Arg.Strength, go, stats));
                break;

            case Special.FormulaPlusWord:
                // 436/437 的 [700]：原版（**「卸」向函数** <c>sub_140354C90</c> :748）写
                //   <c>a2[700] -= (int)sub_140309360(&unk,7,55) + @23</c>
                // ★ 第一百零四轮修 §四-44①（**双重取反**）：原先写 <c>-=</c> 而表内 [700] 项
                //   又带 Sign=-1 ⇒ 负负得正 ⇒ 穿/卸两向**全反**。表内 Sign 已经是「卸」向系数
                //   （类注释与对照组 WordMinusFormula 同规），故此处必须与其他算子一样 <c>+= sign·X</c>。
                // ★ 第一百零四轮修 §四-44③（实参）：55 号走的是**无参**助手 <c>sub_140309360</c>
                //   （:748 同一行的 56 号亦然）⇒ 掩码给 None，不再冒充 Strength。
                totals[target] += sign
                    * ((int)EvaluateFormula(b, Arg.None, go, stats) + slot.GetUInt16(23));
                break;
        }
    }

    /// <summary>
    /// 公式族求值：<c>FormulaTable</c> 的 type 7（<c>//Character</c>）。
    /// 表缺项或缺对象 ⇒ 计 <see cref="AggregateStats.FormulaMissed"/> 并返回 0（不冒猜）。
    /// </summary>
    private static double EvaluateFormula(int index, Arg args, GameObject? go, AggregateStats? stats)
    {
        if (!FormulaTable.TryGetCurrent(CharacterFormulaType, index, out string format))
        {
            if (stats is not null)
            {
                stats.FormulaMissed++;
            }

            return 0.0;
        }

        // ★ 第一百零四轮修 §四-44③：实参是**未建模字段**的站点 ⇒ 记缺、返 0，绝不拿别的字段冒充。
        //   （47 号公式：原版传 a2[233] = 字节 932，本仓未建模；此前一直被喂 Strength。）
        if (args.HasFlag(Arg.Unmodeled))
        {
            if (stats is not null)
            {
                stats.FormulaMissed++;
            }

            return 0.0;
        }

        if (args != Arg.None && go is null)
        {
            if (stats is not null)
            {
                stats.FormulaMissed++;
            }

            return 0.0;
        }

        List<double> values = [];
        if (args.HasFlag(Arg.Level))
        {
            values.Add(ReadObjectWord(go, 184));
        }

        if (args.HasFlag(Arg.MasterLevel))
        {
            values.Add(ReadObjectI32(go, 1924));
        }

        if (args.HasFlag(Arg.Strength))
        {
            values.Add(ReadObjectI32(go, 232));
        }

        if (args.HasFlag(Arg.Dexterity))
        {
            values.Add(ReadObjectI32(go, 236));
        }

        if (args.HasFlag(Arg.Energy))
        {
            values.Add(ReadObjectI32(go, 244));
        }

        if (args.HasFlag(Arg.Leadership))
        {
            values.Add(ReadObjectI32(go, 248));
        }

        double result = FormulaEvaluator.Evaluate(format, values, out _, out _);
        if (stats is not null)
        {
            stats.FormulaEvaluated++;
        }

        return result;
    }

    /// <summary>
    /// 对象 u16 读 —— ★ 第一百零四轮改走<b>镜像感知</b>原语（见 <see cref="ReadObjectI32"/> 的说明）。
    /// </summary>
    private static int ReadObjectWord(GameObject? go, int byteOffset) =>
        go is not null && GameObjectStorage.TryGetU16(go, byteOffset, out ushort value) ? value : 0;

    /// <summary>
    /// 对象 i32 读 —— <b>必须走 <see cref="GameObjectStorage.TryGetI32"/>，不能直读影子缓冲</b>。
    ///
    /// <para>★ 第一百零四轮（§四-53，本轮由新增断言当场抓出）：本方法原写
    /// <c>BinaryPrimitives.ReadInt32LittleEndian(go.Shadow(off))</c> ——
    /// 而 <c>Str/Dex/Energy/Leadership/Level/MasterLevel</c> 这一族<b>全是会话镜像字段</b>：
    /// <c>GameObjectStorage.Write</c> 对镜像偏移「写入只落会话，影子缓冲<b>不写</b>」
    /// （该类注释原话），于是影子侧永远是零 ⇒ <b>聚合器所有公式的实参恒为 0</b>，
    /// 值敏感式（46/47/48/56…）算出来的都是「全零操作数」的结果。
    /// ⇒ §四-44③ 那条「实参错位」的账本位是<b>选错字段</b>，实况更深一层：<b>一个字段都没读到</b>。
    /// 现在改走镜像感知原语，读路径与写路径同源，实参才是真的。</para>
    /// </summary>
    private static int ReadObjectI32(GameObject? go, int byteOffset) =>
        go is not null && GameObjectStorage.TryGetI32(go, byteOffset, out int value) ? value : 0;
}
