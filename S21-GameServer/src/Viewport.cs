using System.Buffers.Binary;
using System.Collections.Concurrent;

namespace MuServer.GameServer;

/// <summary>
/// 视口槽 —— 原版 <b>6 B/槽</b>的最小像（第五十四轮取证、第五十五轮实装）：
/// <c>[0]</c> state · <c>[1]</c> type · <c>[2..5]</c> number。
/// ★ S12 的 <c>VIEWPORT_STRUCT</c> 是 <b>12 B</b>（<c>char state; short number; unsigned char type;
/// short index; int dis;</c>，<c>user.h:468</c>）⇒ S21 已压缩，砍掉了 <c>index</c>/<c>dis</c>。
/// </summary>
internal struct ViewportSlot
{
    /// <summary><c>[0]</c> —— <c>0</c> = 空 · <c>1</c> = 已入队待发（入队原语置此值）。</summary>
    public byte State;

    /// <summary><c>[1]</c> —— 条目类型：<c>1</c> 玩家 · <c>6</c> 机器人 · <c>5</c> 地面物品 · <c>2</c> 怪物 · <c>3</c> NPC。</summary>
    public byte Type;

    /// <summary><c>[2..5]</c> —— 对象槽号（玩家数组）或<b>地面物品槽号 0..299</b>（物品数组）。</summary>
    public int Number;

    /// <summary>
    /// 托管侧附加：非玩家条目的<b>同槽再生代别</b>（<see cref="MonsterWorld"/> 的 Resident.Generation）。
    /// 原版 6B 槽里没有这个字段 —— 原版同槽复用不换代别，迟到攻击由战斗侧的 Live/DeathAt 门拦；
    /// 本仓把代别挂在 A 侧条目上，让「成员关系里的怪」与「客户端实际看到的那一代」可对账。
    /// 只影响托管判据，不改任何帧布局。
    /// </summary>
    public int Generation;

    /// <summary>槽是否被占用（原版判据一律是 <c>[0] != 0</c> 或 <c>== 1</c>，不是判 <c>Number</c>）。</summary>
    public readonly bool Occupied => State != 0;
}

/// <summary>单个对象的三个视口数组 + 三个计数（obj 上 <c>+1112/+1120/+1128</c> 与 <c>+1136/+1140/+1144</c>）。</summary>
internal sealed class Viewport
{
    /// <summary><c>+1112</c> <b>VpPlayer</b> —— 我看到的对象（<c>sub_1404B5420</c> 写）。</summary>
    public readonly ViewportSlot[] Mine = new ViewportSlot[ViewportTables.SlotCount];

    /// <summary><c>+1120</c> <b>VpPlayer2</b> —— 看到我的对象（<c>sub_1404B5550</c> 写；广播读它）。</summary>
    public readonly ViewportSlot[] SeenBy = new ViewportSlot[ViewportTables.SlotCount];

    /// <summary><c>+1128</c> <b>VpItem</b> —— 我视野内的地面物品（<c>sub_1404B63C0</c> 写）。</summary>
    public readonly ViewportSlot[] Items = new ViewportSlot[ViewportTables.SlotCount];

    /// <summary><c>+1136</c> <c>VPCount</c>（数组 A）。</summary>
    public int Count;

    /// <summary><c>+1140</c> <c>VPCount2</c>（数组 B）。</summary>
    public int Count2;

    /// <summary><c>+1144</c> <c>VPCountItem</c>（数组 C）。</summary>
    public int CountItem;
}

/// <summary>
/// 地面物品详情帧（<c>C2 … 20 …</c>）的单条 19B 记录源 —— 对应
/// <c>MapGroundItems</c> 的 <c>Meta(slot)</c>（X/Y/State）与 <c>Record(slot).EncodeAppearance15()</c>。
/// </summary>
/// <param name="Slot">地面物品槽号（<c>0..299</c>）。</param>
/// <param name="X">落地 X（原版 <c>record+368</c>）。</param>
/// <param name="Y">落地 Y（原版 <c>record+369</c>）。</param>
/// <param name="State">状态机（原版 <c>record+372</c>；<c>1</c> 时槽号高字节带 <c>0x80</c> 位）。</param>
/// <param name="Appearance15">15B 物品外观（<c>sub_140392DA0</c> ⇒ <c>ItemSlot.EncodeAppearance15()</c>）。</param>
internal readonly record struct GroundItemDetail(
    int Slot, byte X, byte Y, int State, byte[] Appearance15, ushort ItemIndex = 0, int GoldAmount = 0);

/// <summary>
/// <b>视口子系统</b>（第五十四轮取证 / 第五十五轮实装第一刀）—— 原版 <c>obj+1112/+1120/+1128</c>
/// 三数组 + <c>+1136/+1140/+1144</c> 三计数。
///
/// <para><b>★ 结构一手锚点</b>：三指针连续（<c>+1112 → +1120 → +1128</c>，各 +8）后紧跟三计数
/// （<c>+1136/+1140/+1144</c>，各 +4）—— 这个算术本身就是结构假设的独立验证。
/// 三计数的名字取自<b>二进制自带的 Lua 属性名册</b>（<c>.ida-mcp/_gs_lua_prop_offsets.tsv</c>：
/// <c>VPCount 0x470</c> / <c>VPCount2 0x474</c> / <c>VPCountItem 0x478</c>）；
/// 三指针槽未注册（既不在字段表、也不在名册）⇒ 纯内部结构。</para>
///
/// <para><b>★ 本轮实装的（全部一手）</b>：</para>
/// <list type="bullet">
/// <item><b>入队 A</b> <c>sub_1404B5420(owner, target, targetType)</c> → 写 <b>数组 A</b>：
///   去重（同 <c>Number</c> + 同 <c>Type</c> ⇒ 不重复入队）· 取<b>第一个空槽</b> ·
///   写 <c>State = 1</c> · <c>++VPCount</c> · ★ <b>玩家看非玩家（<c>targetType ∉ {1,6}</c>）时
///   <c>VPCount ≥ 50</c> 即拒</b>（<c>0x1404b5440</c>）· ★ <c>targetType == 2</c>（怪物）且
///   <c>target.Class ∈ {523, 603}</c> 时不入队（<c>0x1404b54b0</c>）。</item>
/// <item><b>入队 B</b> <c>sub_1404B5550(target, owner, ownerType)</c> → 写 <b>数组 B</b>：
///   同款去重/空槽/上限（上限判的是 <c>VPCount2</c>）。<b>双向登记</b> —— A 记「我看到他」、
///   B 记「他看到我」。</item>
/// <item><b>入队 C</b> <c>sub_1404B63C0(owner, range)</c> → 写 <b>数组 C</b>：扫 <b>300</b> 个地面物品槽
///   （<c>MapGroundItems.SlotCount</c>），同图 + 切比雪夫 ≤ range + 槽 <c>State ∈ {1,2}</c>，
///   写 <c>*(WORD*)slot = 1281</c>（= <c>0x0501</c> ⇒ <c>[0]=1</c> · <c>[1]=5</c>）·
///   <c>Number = 物品槽号</c> · <c>++VPCountItem</c>。</item>
/// <item><b>广播</b> <c>sub_1404B8150(owner, frame)</c> —— 遍历<b>数组 B</b>，对
///   <c>State != 0 ∧ Type ∈ {1,6}</c> 的条目发帧。★ <b>只发玩家/机器人</b>：怪物/NPC 是客户端本地态，
///   不需包（这解释了为何判据里有 <c>{1,6}</c>）。</item>
/// <item><b>清空</b> <c>sub_1404A9980</c>（三数组 + 三计数）vs <c>sub_1404A9F90</c>（<b>只</b>数组 A + <c>VPCount</c>）；
///   移除原语 = <c>[0] = 0; [2..5] = -1</c>。</item>
/// <item><b>人口规则</b> <c>gObjViewportListCreate</c>（<c>sub_1404AB220</c>）：同图 ∧
///   <b>切比雪夫距离 ≤ 15</b>（<c>|dx| ≤ 15 ∧ |dy| ≤ 15</c>）∧ 目标 <c>+24 Connected == 3</c> ∧
///   目标 <c>+540 State ∈ {1,2}</c> ∧ 非自身 ⇒ 双向入队；收尾调 <c>sub_1404B63C0(owner, 15)</c> 扫物品。</item>
/// </list>
///
/// <para><b>⚠ 半建模登记（本刀不做 / 未解，计数见下）</b>：</para>
/// <list type="number">
/// <item><b>出队序列化 8 件里 7 件未建模</b>：<c>sub_1404AA8A0</c>（<c>gObjViewportListProtocol</c>，522 行）每 tick 调
///   <c>sub_1404B65D0</c>（<c>C2 &lt;len:2&gt; 21 &lt;count&gt; &lt;slot:2&gt;…</c> 地面物撤销帧 —— ★ G-41 已落码：
///   <see cref="BuildItemRemovalFrame"/> / <see cref="FlushItemRemovals"/>）
///   + <c>sub_1404B67E0/6D00/7050/7400/75C0/7A80/7FE0</c>（仅玩家）。余下这些是<b>下行打包</b>，
///   本实装<b>只维护数组、不发这些帧</b>（计数 <see cref="SerializersSkipped"/>）。</item>
/// <item><b>协议层 7 件未建模</b>：<c>gObjViewportListProtocolCreate</c>（<c>sub_1404AA840</c>，按 <c>Type</c>
///   分派到 <c>sub_1404B81D0/8CF0/9180/93C0</c> 玩家/机器人 与 <c>sub_1404B86D0/89D0</c> 怪物/NPC）。</item>
/// <item><b>★ 普通图的入口触发点未找到</b>：<c>gObjViewportListCreate</c> 有一道
///   <b>副本图门</b>（<c>map ∈ [5000,5999] ∪ [6000,6999] ∪ [7000,10999]</c>）—— 只有这些图才走那条
///   全扫。普通图（0..244）的视口人口<b>路径未定位</b>。本实装把<b>同一套成员判据</b>（同图 + 15 格 +
///   <c>State∈{1,2}</c>）用于全部地图，并把「触发点」交给宿主 —— <b>这是可辩护的推广，但触发点本身
///   仍是登记项</b>。</item>
/// <item><b>数组 C 的 <c>State = 3</c> 写者未定位</b>：全伪码库搜遍，数组 C 只有 <c>State = 1</c> 的写
///   （<c>sub_1404B63C0</c>）与两处清空；<c>sub_1404B65D0</c> 与 S12 <c>user.cpp:19789</c> 都判 <c>== 3</c>。
///   ⇒ 要么 3 由未反编译的区段写、要么是 S12 遗留语义。本实装的 A 数组标记有原生锚
///   （<c>sub_1404B5600</c> / <c>sub_1404A9810</c>）；<b>C 数组的标记腿按入队判据镜像补齐</b>
///   （<see cref="MarkOutOfViewItems"/>，已登记为重构腿，不冒充原生）。</item>
/// <item><b>怪物专属表 <c>+3592</c>（20×8B，值 <c>1000</c>）与 <c>+3556 CurrentAI</c> 门</b>：
///   <c>sub_1404B5420</c> 里怪物看玩家时会写它 —— 语义未取证，未复刻。</item>
/// <item><b>内存形态差异</b>：原版是 <c>malloc</c> 出来的指针数组；本实装用<b>按 owner 惰性分配的托管侧表</b>
///   （<see cref="ViewportTables"/>），并把「释放」接到对象槽回收上。</item>
/// </list>
/// </summary>
internal static class ViewportTables
{
    /// <summary><c>#define MAX_VIEWPORT 75</c>（S12 <c>user.h:245</c>）。</summary>
    public const int SlotCount = 75;

    /// <summary>槽字节宽（S21；S12 是 12）。</summary>
    public const int SlotSize = 6;

    /// <summary>视野半径 —— <b>切比雪夫距离 ≤ 15</b>（<c>gObjViewportListCreate</c> 的 <c>n15 = 15</c>）。</summary>
    public const int Range = 15;

    /// <summary>玩家看<b>非玩家</b>对象的视口容量上限（<c>sub_1404B5420</c> / <c>sub_1404B5550</c> 的 <c>&gt;= 50</c>）。</summary>
    public const int NonPlayerCap = 50;

    /// <summary>地面物品槽数（<c>MapGroundItems.SlotCount</c>；<c>sub_1404B63C0</c> 的 <c>i &lt; 300</c>）。</summary>
    public const int ItemSlotCount = 300;

    /// <summary>槽 <c>[0]</c> 空。</summary>
    public const byte StateEmpty = 0;

    /// <summary>槽 <c>[0]</c> 已入队待发（入队原语写的唯一值）。</summary>
    public const byte StatePending = 1;

    /// <summary>
    /// 槽 <c>[0]</c> = <c>2</c> —— 过渡态。★ <b>全伪码库未见写者</b>，但判据一律写成
    /// <c>(state - 1) &lt;= 1</c>（即「活跃 = <c>1 或 2</c>」）⇒ 本实装把它算作活跃并保留该常量。
    /// </summary>
    public const byte StateTransient = 2;

    /// <summary>
    /// 槽 <c>[0]</c> = <c>3</c> —— <b>待移除</b>。写者只有两处：
    /// <c>sub_1404B5600</c>（离场扫描）与 <c>gObjViewportClose</c>（<c>sub_1404A9810</c>）。
    /// 下一拍由 <c>sub_1404AA8A0</c> 的移除段发帧并置 0。
    /// </summary>
    public const byte StateToRemove = 3;

    /// <summary>移除帧单批条数上限（原版 <c>n0x7D &gt;= 0x7Du</c> ⇒ 满 125 条 flush）。</summary>
    public const int RemovalBatchMax = 125;

    /// <summary>
    /// 物品详情帧单批条数上限 —— 原版缓冲 <c>_BYTE v15[8192]</c>、头 5 B、每条 19 B
    /// ⇒ <c>(8192 − 5) / 19 = 430</c>。
    /// </summary>
    public const int DetailBatchMax = 430;

    /// <summary>地面物槽号上限（<c>sub_1404B65D0</c> 的 <c>n0x12B &lt;= 0x12B</c> 门）。</summary>
    public const int ItemSlotIndexMax = 0x12B;

    /// <summary>物品移除帧单批上限 —— 原版扫满 <b>75</b> 个视口槽（<c>sub_1404B65D0</c>），
    /// 缓冲 <c>v15[1024]</c>、<c>n5 &gt;= 0x3FE</c> 即停 ⇒ 75×2 B 远未触顶。</summary>
    public const int ItemRemovalBatchMax = SlotCount;

    /// <summary>
    /// 玩家出现帧的记录宽基数（<c>0x44 = 68</c>）；实际宽 = <c>0x44 + 8·al</c>。
    /// ★ 本实装一律发 <c>al = 0</c>（<c>sub_1403560E0</c> 未建模）⇒ 恒 68 B。
    /// </summary>
    public const int PlayerAppearRecordBase = 0x44;

    /// <summary>玩家出现帧单批条数上限（与移除帧同取 <c>125</c>；原版缓冲 8192 B 可容纳 68×125）。</summary>
    public const int PlayerAppearBatchMax = 125;

    // ---- 玩家出现记录里的对象偏移（★ 名册已命名者标 ✅，未命名者按原始偏移直读影子缓冲） ----

    /// <summary><c>[4..19]</c> 源：<c>obj+1077</c>（16B 装备外观区，<c>movups</c>）。</summary>
    public const int ObjectOffsetAppearBlock = 1077;

    /// <summary><c>[20..23]</c> 源：<c>obj+1093</c>（4B）。</summary>
    public const int ObjectOffsetAppearFlags = 1093;

    /// <summary><c>[24..25]</c> / <c>[62..63]</c> 源：<c>obj+150</c>（2B）。</summary>
    public const int ObjectOffsetAppearWord0 = 150;

    /// <summary><c>[26..33]</c> 源：<c>obj+142</c>（8B；字符串区 ⇒ 角色名前 8 字符）。</summary>
    public const int ObjectOffsetName8 = 142;

    /// <summary><c>[37]</c> 源：<c>obj+944</c> —— ★ Lua 属性名册：<c>ElementalAttribute</c>。</summary>
    public const int ObjectOffsetElementalAttribute = 944;

    /// <summary><c>[47]</c> 源：<c>obj+1364</c> —— ★ Lua 属性名册：<c>MuunViewSlot</c>。</summary>
    public const int ObjectOffsetMuunViewSlot = 1364;

    /// <summary><c>[48..49]</c> 源：<c>obj+1344</c>（dword）。</summary>
    public const int ObjectOffsetMuunRide = 1344;

    /// <summary><c>[66]</c> 源：<c>obj+2460</c>（1B）。</summary>
    public const int ObjectOffsetAppearTail = 2460;

    /// <summary><c>[36]</c> 的 PK 等级源：<c>obj+344</c>（★ <c>sub_14032A7D0</c> 未建模 ⇒ 直接取该偏移 &amp; 0x0F）。</summary>
    public const int ObjectOffsetPkLevel = 344;

    // ---- sub_14037A350 的档位表（物品号 → 档位）----
    // ★ 这五个码**同时是调用方的白名单门**（一手 `_dis_1404B67E0.txt`:1404b6ac9..1404b6af4：
    //   `mov eax,1A05h; cmp cx,ax; jz 命中` / `sub ax,28F8h; cmp ax,2; jbe 命中` / `cmp cx,2900h`）
    //   ⇒ 表内外都只认这五码，别处若出现"表返 0"是**正常**而非缺陷。

    /// <summary><c>0x1A05</c> —— 按 <c>item+240</c> 分档（1..3）。</summary>
    public const ushort ItemCodeTiered = 0x1A05;

    /// <summary><c>0x28F8</c> → 档位 10。</summary>
    public const ushort ItemCodeTier10 = 0x28F8;

    /// <summary><c>0x28F9</c> → 档位 11。</summary>
    public const ushort ItemCodeTier11 = 0x28F9;

    /// <summary><c>0x28FA</c> → 档位 12。</summary>
    public const ushort ItemCodeTier12 = 0x28FA;

    /// <summary><c>0x2900</c> → 档位 13。</summary>
    public const ushort ItemCodeTier13 = 0x2900;

    // ---- 记录 [50] 的四道门（一手 `_dis_1404B67E0.txt`:151-184 = 1404b6a9b..1404b6b1a）----
    // ★★ 2026-09-23 翻案：门③的容器 `obj+0x498` 不是「宠物结构」，0x498 = **1176** = 本仓早已
    //   实装的**背包基址**（InventoryLedger，239 槽 × 312 B）—— 与 GameObject.GetMountIndex
    //   用的是同一个容器、同一个 [12,238] 槽域、同一个 `+6` 主码。详见
    //   docs/宠物结构翻案_obj0x498身份定案_2026-09-23.md。

    /// <summary>门②的槽号源：<c>obj+1365</c> = Lua 名册 <c>DarkSpiritPos</c>（U8；无会话镜像 ⇒ 影子直读）。</summary>
    public const int ObjectOffsetDarkSpiritPos = 1365;

    /// <summary>
    /// 门①：<c>word[obj+0xB4]</c>（= 名册 <c>Class</c>@180）须等于 4。
    /// ★ 4 = <b>DL（Dark Lord）</b> —— 与门②取 <c>DarkSpiritPos</c>（暗黑之魂）**两个独立信号互证**；
    /// 职业索引依据 = 技能表生产数据源取证的 <c>sub_1404B5130</c> 名表（0=DW…4=DL…15=CS）。
    /// ⚠ 「4 = DL」这层**命名**是推定，门值 4 本身是实证。
    /// </summary>
    public const int DarkSpiritClass = 4;

    /// <summary>门②槽域下沿（含）—— 一手 <c>lea eax,[rcx-0Ch]</c>。</summary>
    public const int DarkSpiritSlotMin = 12;

    /// <summary>
    /// 门②槽域宽 —— 一手 <c>cmp al,0E2h; ja</c> ⇒ 上沿（含）= 12+226 = 238。
    /// ★ 与 <see cref="GameObject.MountSlotMin"/> / <see cref="GameObject.MountSlotRangeMax"/>
    /// **同窗同值** —— 两处独立取证撞出同一个域，是「<c>obj+0x498</c> = 背包基址」的第二重印证。
    /// </summary>
    public const int DarkSpiritSlotRangeMax = 0xE2;

    /// <summary>门④排除图号区间下沿（含）—— 一手 <c>lea eax,[rdx-12h]; cmp ax,5; jbe</c>。</summary>
    public const int DarkSpiritMapMin = 18;

    /// <summary>门④排除图号区间上沿（含）= 18+5。</summary>
    public const int DarkSpiritMapMax = 23;

    /// <summary>门④排除图号（一手 <c>cmp dx,35h</c>）。</summary>
    public const int DarkSpiritMapExclude1 = 53;

    /// <summary>门④排除图号（一手 <c>cmp dx,61h</c>）。</summary>
    public const int DarkSpiritMapExclude2 = 97;

    /// <summary>312B 槽记录里 <c>sub_14037A350</c> 读作分档依据的 dword（原版局部名 <c>n40</c>）。</summary>
    public const int ItemRecordOffsetTierLevel = 240;

    /// <summary><c>gObjViewportClose</c> 对 <c>Type == 2</c>（怪物）的扫描上界（原版 <c>n20 = 20</c>）。</summary>
    public const int MonsterViewportLimit = 20;

    /// <summary>离场扫描的例外 NPC <c>Class</c>（<c>sub_1404B5600</c> 的 <c>746</c>）。</summary>
    public const int SpecialNpcClass = 746;

    /// <summary>离场扫描例外所在图号（<c>sub_1404B5600</c> 的 <c>113</c>）。</summary>
    public const int SpecialNpcMap = 113;

    /// <summary>槽 <c>[1]</c> 玩家。</summary>
    public const byte EntryPlayer = 1;

    /// <summary>槽 <c>[1]</c> 怪物。</summary>
    public const byte EntryMonster = 2;

    /// <summary>槽 <c>[1]</c> NPC。</summary>
    public const byte EntryNpc = 3;

    /// <summary>槽 <c>[1]</c> 地面物品。</summary>
    public const byte EntryItem = 5;

    /// <summary>槽 <c>[1]</c> 机器人（<c>+128 Type == 6</c>）。</summary>
    public const byte EntryBot = 6;

    /// <summary><c>sub_1404B5420</c> 排除的怪物 <c>Class</c> 值（<c>0x1404b54b0</c>）。</summary>
    private static readonly int[] ExcludedMonsterClasses = [523, 603];

    // ★ 第一百零三轮修 §四-40③：普通静态 Dictionary → 并发字典。三线程同进此表：
    //   tick 线程 GetOrCreate 写（本类）、会话线程 BroadcastSeenBy 读（本类）、
    //   Lua 线程 ClearViewport 写（MapMoveEngine.cs 的两处调用点，已过 Lua 执行门但**不换线程**）。
    //   并发写 Dictionary 会桶损坏并抛 InvalidOperationException，而它落在 §四-6 那条
    //   无围栏读循环的 catch 过滤器之外 ⇒ 打死会话。
    private static readonly ConcurrentDictionary<int, Viewport> Slots = new();

    // ★ 2026-10-25 统一视口轮：单张 Viewport 内部三个数组的读-改-写串行化（第一百零三轮登记的剩余项）。
    //   原版视口维护跑在单线程主 tick 里；本仓有四个入口并发进来（地面 tick 的收割/人口/序列化、
    //   怪物 tick 的死亡关闭、会话线程的普攻可见性读、Lua/移动引擎的清空）。
    //   取<b>单一全局门</b>而不是每张表一把锁：ViewportClose 会同时改「自己的 B」与「对方的 A/B」，
    //   按对象配锁在双向关闭对撞时必然构成锁序环（A: lock(a)→lock(b) vs B: lock(b)→lock(a)）。
    //   门内只有 75 槽数组操作，临界区极短；锁序图：Session.ActionSync → Gate → 对象表锁，无环。
    private static readonly object Gate = new();

    // ==================== 计数（自检锚点） ====================

    /// <summary>数组 A 入队成功次数。</summary>
    public static int EnqueuedMine { get; private set; }

    /// <summary>数组 B 入队成功次数。</summary>
    public static int EnqueuedSeenBy { get; private set; }

    /// <summary>数组 C（地面物品）入队成功次数。</summary>
    public static int EnqueuedItem { get; private set; }

    /// <summary>因「同槽已存在同 idx + 同 type」而未重复入队的次数。</summary>
    public static int DuplicateSkips { get; private set; }

    /// <summary>因无空槽（75 满）而未入队的次数。</summary>
    public static int FullSkips { get; private set; }

    /// <summary>因「玩家看非玩家 ∧ 计数 ≥ 50」而未入队的次数。</summary>
    public static int NonPlayerCapSkips { get; private set; }

    /// <summary>因特殊怪物 <c>Class ∈ {523, 603}</c> 而未入队的次数。</summary>
    public static int SpecialMonsterSkips { get; private set; }

    /// <summary>广播实际发出的帧数。</summary>
    public static int BroadcastFramesSent { get; private set; }

    /// <summary>广播因回帧出口未接线而扣发的次数。</summary>
    public static int BroadcastSkippedNoHost { get; private set; }

    /// <summary>人口扫描评估过的候选对象数。</summary>
    public static int PopulateCandidatesScanned { get; private set; }

    /// <summary>人口扫描因超距（切比雪夫 &gt; 15）跳过的次数。</summary>
    public static int PopulateOutOfRange { get; private set; }

    /// <summary>未建模的出队序列化被跳过的次数（每 tick 每对象 1 次）。</summary>
    public static int SerializersSkipped { get; private set; }

    /// <summary>被标记为 <c>State = 3</c>（待移除）的条目累计数（离场扫描 + 双向关闭）。</summary>
    public static int MarkedForRemoval { get; private set; }

    /// <summary>移除段实际落地的条目累计数（发帧 + 置 0）。</summary>
    public static int RemovalsFlushed { get; private set; }

    /// <summary>物品详情帧累计发出的记录条数。</summary>
    public static int ItemDetailsSent { get; private set; }

    /// <summary>数组 C 条目被离场标记为 <c>State = 3</c> 的累计数（G-41 的撤销腿）。</summary>
    public static int ItemRemovalsMarked { get; private set; }

    /// <summary>物品移除帧（<c>C2 … 21 …</c>）实际发出的帧数。</summary>
    public static int ItemRemovalFramesSent { get; private set; }

    /// <summary>数组 C 移除段实际落地的条目累计数（发帧 + 置 0）。</summary>
    public static int ItemRemovalsFlushed { get; private set; }

    /// <summary>玩家出现帧累计发出的记录条数。</summary>
    public static int PlayerAppearancesSent { get; private set; }

    /// <summary>
    /// 玩家出现帧里的<b>半建模空档</b>累计计数 —— 每条记录 <b>2</b> 处（武器物品记录 <c>[38..46]</c> ·
    /// 额外外观块数 <c>[67]</c> ⇒ 一律发 0）。★ 只计数不假装已建模。
    /// <para>⚠ 原为 3 处：<c>[50]</c> 外观档位已于 2026-09-23 <b>真接线</b>
    /// （见 <see cref="DarkSpiritAppearanceTier"/>）⇒ 不再计入。</para>
    /// </summary>
    public static int PlayerAppearGaps { get; private set; }

    /// <summary>
    /// 记录 <c>[50]</c> 取到<b>非零档位</b>的累计次数 —— ★ 专为「实装 ≠ 可达」那条铁律设的观测点：
    /// 生产长跑若恒 0，说明四道门里有一道在当前数据下永不成立（最可能是门① <c>Class != 4</c>），
    /// 而<b>不是</b>这条线没接。
    /// </summary>
    public static int DarkSpiritTiersApplied { get; private set; }

    // ---- 2026-10-25 统一视口轮新增计数 ----

    /// <summary>A 数组怪物/NPC 条目被离场收割标记的累计数（<c>sub_1404B5BF0</c> 子集）。</summary>
    public static int NonPlayerEntriesMarked { get; private set; }

    /// <summary>怪物/NPC 出现帧累计发出的记录条数（<c>sub_1404B6D00/B7050</c> 同族序列化）。</summary>
    public static int MonsterAppearancesSent { get; private set; }

    /// <summary>B 数组失效观察者被就地移除的累计数（<c>sub_1404B5930/B5E30</c> 子集）。</summary>
    public static int SeerEntriesPruned { get; private set; }

    /// <summary>入队命中同槽同型但<b>代别已变</b>而刷新并重发出现的次数（同槽再生边界）。</summary>
    public static int GenerationRefreshes { get; private set; }

    /// <summary>重置全部计数（自检用）。</summary>
    public static void ResetCounters()
    {
        EnqueuedMine = 0;
        EnqueuedSeenBy = 0;
        EnqueuedItem = 0;
        DuplicateSkips = 0;
        FullSkips = 0;
        NonPlayerCapSkips = 0;
        SpecialMonsterSkips = 0;
        BroadcastFramesSent = 0;
        BroadcastSkippedNoHost = 0;
        PopulateCandidatesScanned = 0;
        PopulateOutOfRange = 0;
        SerializersSkipped = 0;
        MarkedForRemoval = 0;
        RemovalsFlushed = 0;
        ItemDetailsSent = 0;
        ItemRemovalsMarked = 0;
        ItemRemovalFramesSent = 0;
        ItemRemovalsFlushed = 0;
        PlayerAppearancesSent = 0;
        PlayerAppearGaps = 0;
        DarkSpiritTiersApplied = 0;
        NonPlayerEntriesMarked = 0;
        MonsterAppearancesSent = 0;
        SeerEntriesPruned = 0;
        GenerationRefreshes = 0;
    }

    /// <summary>回帧出口 —— 与 <see cref="MapMoveEngine.SendFrame"/> 同型同源，由宿主一并接线。</summary>
    internal static LuaCalcHostApi.FrameSender? SendFrame { get; set; }

    /// <summary>当前持有视口表的对象数（自检/状态报告用）。</summary>
    public static int OwnerCount => Slots.Count;

    public static Viewport? TryGet(int ownerIndex) =>
        Slots.TryGetValue(ownerIndex, out Viewport? viewport) ? viewport : null;

    /// <summary>
    /// 取或建（惰性）—— 对应原版的 <c>malloc</c> 出来的三个数组。
    /// <para>★ <b>为什么不能用 <c>GetOrAdd(key, factory)</c> 那一步到位的写法</b>：
    /// 工厂重载在并发首触时<b>不保证把「已入表的那个值」返给每个调用方</b>（MSDN 明写工厂结果可能被丢弃，
    /// 而返回值也可能就是自己被丢弃的那份）。本轮第一版正是这么写的，
    /// 于是新加的 <c>vp-slots</c> 断言在**产品码**上当场报红：8 个线程拿到 8 个不同实例。
    /// 现按第一百零二轮 <see cref="GameObjectTable.GetUser"/> 的同款形状写：
    /// 快路径查表 + 未命中用<b>值重载</b> <c>GetOrAdd(key, candidate)</c> ⇒ 该重载保证返回值就是表内胜者。
    /// ★ 教训同族登记：这条正是「文档说保证过的，要在自己的调用形状上重验」。</para>
    /// </summary>
    public static Viewport GetOrCreate(int ownerIndex)
    {
        if (Slots.TryGetValue(ownerIndex, out Viewport? existing))
        {
            return existing;
        }

        return Slots.GetOrAdd(ownerIndex, new Viewport());
    }

    /// <summary>对象槽回收时释放（接到宿主/自检的释放点）。</summary>
    public static void Release(int ownerIndex) => Slots.TryRemove(ownerIndex, out _);

    public static void Clear() => Slots.Clear();

    // ==================== 清空（两件，语义不同） ====================

    /// <summary>
    /// <c>gObjClearViewport</c>（<c>sub_1404A9980</c>）—— 清<b>三个数组 + 三个计数</b>。
    /// </summary>
    public static void ClearViewport(int ownerIndex)
    {
        if (!Slots.TryGetValue(ownerIndex, out Viewport? viewport))
        {
            return;
        }

        lock (Gate)
        {
            Wipe(viewport.Mine);
            Wipe(viewport.SeenBy);
            Wipe(viewport.Items);
            viewport.Count = 0;
            viewport.Count2 = 0;
            viewport.CountItem = 0;
        }
    }

    /// <summary>
    /// <c>gObjClearViewportOfMine</c>（<c>sub_1404A9F90</c>）—— <b>只</b>清数组 A + <c>VPCount</c>。
    /// ★ 与 <see cref="ClearViewport"/> 的差别是第五十四轮取证定案的。
    /// </summary>
    public static void ClearViewportOfMine(int ownerIndex)
    {
        if (!Slots.TryGetValue(ownerIndex, out Viewport? viewport))
        {
            return;
        }

        lock (Gate)
        {
            Wipe(viewport.Mine);
            viewport.Count = 0;
        }
    }

    /// <summary>移除原语：<c>[0] = 0; [2..5] = -1</c>（<c>Type</c> 不重置 —— 照抄原版）。</summary>
    private static void Wipe(ViewportSlot[] array)
    {
        for (int i = 0; i < array.Length; i++)
        {
            array[i].State = StateEmpty;
            array[i].Number = -1;
        }
    }

    // ==================== 入队 A / B（对象，双向登记） ====================

    /// <summary>
    /// <c>sub_1404B5420</c> —— 把 <paramref name="targetIndex"/> 加进
    /// <paramref name="ownerIndex"/> 的<b>数组 A</b>（我看到的对象）。
    /// </summary>
    /// <param name="ownerType">owner 的 <c>+128 Type</c>（用于「玩家看非玩家」的上限判）。</param>
    /// <param name="targetIndex">target 的 <c>+128 Type</c>（条目 type）。</param>
    /// <param name="targetClass">target 的 <c>+180 Class</c>（怪物排除判；非怪物传 <c>-1</c>）。</param>
    /// <param name="generation">非玩家目标的同槽再生代别（玩家/机器人传 <c>0</c>）。</param>
    /// <returns>是否入队（含「代别刷新重发」）。</returns>
    public static bool EnqueueMine(int ownerIndex, int ownerType, int targetIndex, int targetType, int targetClass,
        int generation = 0)
    {
        Viewport viewport = GetOrCreate(ownerIndex);

        // 玩家看非玩家 ⇒ 容量上限 50（原版 0x1404b5440）
        if (ownerType == MapMoveEngine.ObjectTypeUser
            && targetType != EntryPlayer && targetType != EntryBot
            && viewport.Count >= NonPlayerCap)
        {
            NonPlayerCapSkips++;
            return false;
        }

        // 怪物目标排除（原版 0x1404b54b0：Class ∈ {523, 603}）
        if (targetType == EntryMonster && Array.IndexOf(ExcludedMonsterClasses, targetClass) >= 0)
        {
            SpecialMonsterSkips++;
            return false;
        }

        lock (Gate)
        {
            return Insert(viewport.Mine, viewport.Count, targetIndex, (byte)targetType, generation,
                () => viewport.Count++, () => EnqueuedMine++);
        }
    }

    /// <summary>
    /// <c>sub_1404B5550</c> —— 把 <paramref name="ownerIndex"/> 加进
    /// <paramref name="targetIndex"/> 的<b>数组 B</b>（看到我的对象）。
    /// </summary>
    public static bool EnqueueSeenBy(int targetIndex, int targetType, int ownerIndex, int ownerType)
    {
        Viewport viewport = GetOrCreate(targetIndex);

        if (targetType == MapMoveEngine.ObjectTypeUser
            && ownerType != EntryPlayer && ownerType != EntryBot
            && viewport.Count2 >= NonPlayerCap)
        {
            NonPlayerCapSkips++;
            return false;
        }

        lock (Gate)
        {
            return Insert(viewport.SeenBy, viewport.Count2, ownerIndex, (byte)ownerType, 0,
                () => viewport.Count2++, () => EnqueuedSeenBy++);
        }
    }

    /// <summary>
    /// <c>sub_1404B63C0</c> —— 扫 <b>300</b> 个地面物品槽，把范围内的加进 <b>数组 C</b>。
    /// 判据：槽占用 ∧ 槽 <c>State ∈ {1,2}</c>（<c>MapGroundItems.StateLanding/StatePlaying</c>）∧
    /// 同图 ∧ 切比雪夫 ≤ <paramref name="range"/>。
    /// </summary>
    /// <param name="candidates">地面物品候选：<c>(槽号, 地图, X, Y, State)</c>。</param>
    /// <returns>本次新入队的物品数。</returns>
    public static int EnqueueItems(
        int ownerIndex, int ownerMap, int ownerX, int ownerY, int range,
        IEnumerable<(int Slot, int Map, int X, int Y, int State)> candidates)
    {
        Viewport viewport = GetOrCreate(ownerIndex);
        int added = 0;
        lock (Gate)
        {
            foreach ((int slot, int map, int x, int y, int state) in candidates)
            {
                // 槽 State ∈ {1,2}（原版 (slot[+372] - 1) <= 1）
                if (state is not (MapGroundItems.StateLanding or MapGroundItems.StatePlaying))
                {
                    continue;
                }

                if (map != ownerMap || Math.Abs(x - ownerX) > range || Math.Abs(y - ownerY) > range)
                {
                    continue;
                }

                if (Insert(viewport.Items, viewport.CountItem, slot, EntryItem, 0,
                        () => viewport.CountItem++, () => EnqueuedItem++))
                {
                    added++;
                }
            }
        }

        return added;
    }

    /// <summary>
    /// ★ G-41：数组 C 的<b>离场标记</b> —— 与 <see cref="EnqueueItems"/> 判据镜像：
    /// 已在数组 C 里、但对应地面槽**不再可见**（已释放 / 已进消失序列 / 异图 / 切比雪夫超距）的条目
    /// 置 <c>State = 3</c>，由 <see cref="FlushItemRemovals"/> 发 <c>C2 … 21 …</c> 撤销帧后清槽。
    /// <para>⚠ <b>原生写者未定位</b>：2026-09-05 伪码库里只有 5 个函数引用数组 C 偏移（入队 / 详情帧 /
    /// 列表帧 / 两处清空），没有「把 C 槽置 3」的写者 —— 与 <c>State == 3 无写者</c> 那条旧登记同源。
    /// 本方法按<b>入队判据的镜像</b>补齐；撤销帧的构造与「发后清 3」顺序是一手
    /// （<c>sub_1404B65D0</c> + <c>sub_1404AA8A0</c> 的清理段）。</para>
    /// </summary>
    /// <param name="candidates">与 <see cref="EnqueueItems"/> 同一份地面候选。</param>
    /// <returns>本次新标记的条目数。</returns>
    public static int MarkOutOfViewItems(
        int ownerIndex, int ownerMap, int ownerX, int ownerY, int range,
        IEnumerable<(int Slot, int Map, int X, int Y, int State)> candidates)
    {
        if (!Slots.TryGetValue(ownerIndex, out Viewport? viewport))
        {
            return 0;
        }

        var visible = new HashSet<int>();
        foreach ((int slot, int map, int x, int y, int state) in candidates)
        {
            if (state is MapGroundItems.StateLanding or MapGroundItems.StatePlaying
                && map == ownerMap
                && Math.Abs(x - ownerX) <= range && Math.Abs(y - ownerY) <= range)
            {
                _ = visible.Add(slot);
            }
        }

        int marked = 0;
        lock (Gate)
        {
            for (int i = 0; i < SlotCount; i++)
            {
                ref ViewportSlot slot = ref viewport.Items[i];
                if (slot.Occupied && slot.Type == EntryItem && slot.State != StateToRemove
                    && !visible.Contains(slot.Number))
                {
                    slot.State = StateToRemove;
                    marked++;
                }
            }
        }

        if (marked > 0)
        {
            ItemRemovalsMarked += marked;
            MarkedForRemoval += marked;
        }

        return marked;
    }

    /// <summary>数组插入的公共段：去重 → 找第一个空槽 → 写 <c>State = 1</c> / <c>Type</c> / <c>Number</c> → 计数 +1。</summary>
    /// <remarks>
    /// ★ 2026-10-25 统一视口轮：去重命中<b>同槽同型但代别已变</b>的非玩家条目时，刷新代别并把
    /// <c>State</c> 重置为 1（重新走出现序列化）—— 对应同槽再生在「双向关闭漏拍」时的自愈路径。
    /// 调用方必须已持有 <see cref="Gate"/>。
    /// </remarks>
    private static bool Insert(
        ViewportSlot[] array, int _, int number, byte type, int generation, Action bumpCount, Action bumpStat)
    {
        int free = -1;
        for (int i = 0; i < array.Length; i++)
        {
            if (array[i].Occupied)
            {
                if (array[i].Number == number && array[i].Type == type)
                {
                    if (generation != 0 && array[i].Generation != generation)
                    {
                        array[i].Generation = generation;
                        array[i].State = StatePending;
                        GenerationRefreshes++;
                        bumpStat();
                        return true;
                    }

                    DuplicateSkips++;
                    return false;
                }
            }
            else if (free < 0)
            {
                free = i;
            }
        }

        if (free < 0)
        {
            FullSkips++;
            return false;
        }

        array[free].State = StatePending;
        array[free].Type = type;
        array[free].Number = number;
        array[free].Generation = generation;
        bumpCount();
        bumpStat();
        return true;
    }

    // ==================== 广播（MsgSendV2 的最小像） ====================

    /// <summary>
    /// 枚举 <b>数组 B</b>（obj+1120 VpPlayer2 =「看到我的对象」）的在用条目 ——
    /// 第九十四轮为爆炸引擎的目标循环加的只读访问器（原版引擎直接读 <c>obj+1120</c> 75 项）。
    /// 返回（entryType, objIdx）对；类型 = 条目 <c>[+1]</c> 原样（含怪物 2 / NPC 3，由过滤侧判）。
    /// </summary>
    public static IReadOnlyList<(byte Type, int Number)> GetSeenByEntries(int ownerIndex)
    {
        if (!Slots.TryGetValue(ownerIndex, out Viewport? viewport))
        {
            return [];
        }

        lock (Gate)
        {
            List<(byte Type, int Number)> entries = [];
            foreach (ViewportSlot slot in viewport.SeenBy)
            {
                if (slot.Occupied)
                {
                    entries.Add((slot.Type, slot.Number));
                }
            }

            return entries;
        }
    }

    /// <summary>
    /// <c>sub_1404B8150</c> —— 把一帧发给<b>数组 B</b> 里所有 <c>State != 0 ∧ Type ∈ {1,6}</c> 的条目。
    /// ★ <b>只发玩家/机器人</b>（怪物/NPC 是客户端本地态，不需包）。
    /// </summary>
    /// <returns>实际发出的帧数。</returns>
    public static int BroadcastSeenBy(int ownerIndex, ReadOnlySpan<byte> frame)
    {
        if (!Slots.TryGetValue(ownerIndex, out Viewport? viewport))
        {
            return 0;
        }

        List<int> recipients;
        lock (Gate)
        {
            // 快照收件人后再发帧：SendFrame 走会话路径，不能捏着视口门进网络栈。
            recipients = [];
            foreach (ViewportSlot slot in viewport.SeenBy)
            {
                if (slot.Occupied && slot.Type is EntryPlayer or EntryBot)
                {
                    recipients.Add(slot.Number);
                }
            }
        }

        int sent = 0;
        foreach (int recipient in recipients)
        {
            if (SendFrame is null)
            {
                BroadcastSkippedNoHost++;
                continue;
            }

            if (SendFrame(recipient, frame))
            {
                sent++;
                BroadcastFramesSent++;
            }
        }

        return sent;
    }

    /// <summary>
    /// <c>sub_1404B8150</c> 内置的销毁帧 —— <b>6 B</b>：
    /// <c>C1 06 14 01 &lt;idxHi&gt; &lt;idxLo&gt;</c>
    /// （原版 <c>n18089665 = 18089665 = 0x011406C1</c> 小端 ⇒ <c>C1 06 14 01</c>，
    /// 随后 <c>[4] = BYTE1(objIdx)</c> · <c>[5] = (BYTE)objIdx</c> —— <b>高字节在前</b>，照抄）。
    /// </summary>
    public static byte[] BuildDestroyFrame(int objectIndex) => BuildRemovalFrame([objectIndex]);

    /// <summary>
    /// <b>地面物品详情帧</b> —— 复刻 <c>sub_1404B7400</c>（<c>sub_1404AA8A0</c> 对玩家的第 4 支）：
    /// <c>C2 &lt;len:2BE&gt; 20 &lt;count&gt; &lt;19B 记录&gt;…</c>。
    ///
    /// <para><b>19B 记录（逐字段一手）</b>：</para>
    /// <code>
    /// [0..1] 槽号（原版：LOBYTE = 槽号&gt;&gt;8 | (State==1 ? 0x80 : 0)，BYTE1 = 槽号低字节）
    /// [2..3] X/Y（原版读 record+368 的 WORD ⇒ X 低字节 + Y 高字节）
    /// [4..18] 15B 物品外观 = sub_140392DA0 ⇒ 本仓 ItemSlot.EncodeAppearance15()
    /// </code>
    /// ★ <b>偏移闭环</b>：CMapClass 的 <c>record = base + 56 + 344·i</c>，故
    /// <c>record + 312 = base + 368</c> 正是 <see cref="GroundItemMeta"/> 的 <c>+368 X</c>/<c>+369 Y</c>/
    /// <c>+370 LiveGive</c>/<c>+372 State</c>；<c>record + 0</c> 正是外观编码器的源。
    /// ★ <b>例外</b>：物品号 <c>7183</c> 走固定模式（原版直写常量）—— 一手
    /// <c>sub_1404B7400:35..45</c>：<c>[4]=15</c> · <c>[5]=BYTE2(金额)</c> · <c>[6]=BYTE1(金额)</c> ·
    /// <c>[8]=BYTE0(金额)</c> · <c>[9]=0xE0</c> · <c>[10]=BYTE3(金额)</c> · <c>[11..18]=0xFF</c>，
    /// 金额 = <c>(int)*(float*)(record+136)</c>。<c>[7]</c> 为 0（<c>WORD3</c> 写 16 位）。
    /// </summary>
    public static byte[] BuildItemDetailFrame(IReadOnlyList<GroundItemDetail> items)
    {
        int count = Math.Min(items.Count, DetailBatchMax);
        var frame = new byte[5 + (count * 19)];
        frame[0] = 0xC2;
        frame[1] = (byte)(frame.Length >> 8);
        frame[2] = (byte)frame.Length;
        frame[3] = 0x20;
        frame[4] = (byte)count;
        for (int i = 0; i < count; i++)
        {
            GroundItemDetail item = items[i];
            int at = 5 + (i * 19);
            frame[at] = (byte)((item.Slot >> 8) | (item.State == MapGroundItems.StateLanding ? 0x80 : 0));
            frame[at + 1] = (byte)item.Slot;
            frame[at + 2] = item.X;
            frame[at + 3] = item.Y;
            if (item.ItemIndex == ItemFamilyProtocol.GoldBagItemIndex)
            {
                FillGoldPileAppearance(frame.AsSpan(at + 4, 15), item.GoldAmount);
            }
            else
            {
                item.Appearance15.CopyTo(frame, at + 4);
            }
        }

        return frame;
    }

    /// <summary>7183 金币堆 15B 外观定值（一手 <c>sub_1404B7400</c>，见 <see cref="BuildItemDetailFrame"/>）。</summary>
    private static void FillGoldPileAppearance(Span<byte> appearance, int amount)
    {
        appearance.Clear();
        appearance[0] = 15;
        appearance[1] = (byte)(amount >> 16);
        appearance[2] = (byte)(amount >> 8);
        appearance[4] = (byte)amount;
        appearance[5] = 0xE0;
        appearance[6] = (byte)(amount >> 24);
        appearance[7..].Fill(0xFF);
    }

    /// <summary>
    /// ★ G-41：<b>地面物撤销帧</b> —— <c>sub_1404B65D0</c> 逐字节：
    /// <c>C2 &lt;len:2 BE&gt; 21 &lt;count&gt; &lt;slot:2 BE&gt;…</c>。
    ///
    /// <para>原版只打包 <c>State == 3 ∧ Type == 5 ∧ slot &lt;= 0x12B</c> 的数组 C 条目，
    /// <c>count == 0</c> 时<b>不发帧</b>；本方法只负责构帧，过滤与空集由调用方
    /// （<see cref="FlushItemRemovals"/>）保证。长度字段是 2 字节<b>大端</b>
    /// （<c>v15[1]=BYTE1(n5) · v15[2]=n5</c>），与 <c>C1</c> 族的 1 字节长度不同族。</para>
    /// </summary>
    public static byte[] BuildItemRemovalFrame(IReadOnlyList<int> slots)
    {
        int count = 0;
        var body = new byte[ItemRemovalBatchMax * 2];
        for (int i = 0; i < slots.Count && count < ItemRemovalBatchMax; i++)
        {
            int slot = slots[i];
            if ((uint)slot > ItemSlotIndexMax)
            {
                continue;
            }

            body[count * 2] = (byte)(slot >> 8);
            body[(count * 2) + 1] = (byte)slot;
            count++;
        }

        var frame = new byte[5 + (count * 2)];
        frame[0] = 0xC2;
        frame[1] = (byte)(frame.Length >> 8);
        frame[2] = (byte)frame.Length;
        frame[3] = 0x21;
        frame[4] = (byte)count;
        body.AsSpan(0, count * 2).CopyTo(frame.AsSpan(5));
        return frame;
    }

    /// <summary>
    /// <c>C1 &lt;len:1&gt; 14 &lt;count:1&gt; &lt;idxHi&gt; &lt;idxLo&gt;…</c>（每条约 2 B，<b>大端</b>）。
    /// ★ <b>与 <see cref="BuildDestroyFrame"/> 同族</b>：后者是 <c>count = 1</c> 的单条形态
    /// （<c>C1 06 14 01 &lt;hi&gt; &lt;lo&gt;</c>）。
    /// ★ 子码 <c>0x14</c> 与 S12 <c>gObjViewportListProtocolDestroy</c> 的
    /// <c>pCount.h.headcode = 0x14</c> 逐字一致（**双锚**）。
    /// ★ 原版每满 <b>125</b> 条（<c>0x7D</c>）flush 一次并重置缓冲；本实现按需分批（每批 ≤ 125）。
    /// </summary>
    public static byte[] BuildRemovalFrame(IReadOnlyList<int> objectIndices)
    {
        int count = Math.Min(objectIndices.Count, RemovalBatchMax);
        var frame = new byte[4 + (count * 2)];
        frame[0] = 0xC1;
        frame[1] = (byte)frame.Length;
        frame[2] = 0x14;
        frame[3] = (byte)count;
        for (int i = 0; i < count; i++)
        {
            frame[4 + (i * 2)] = (byte)(objectIndices[i] >> 8);
            frame[5 + (i * 2)] = (byte)objectIndices[i];
        }

        return frame;
    }

    /// <summary>
    /// 「我走了」广播 —— <c>sub_1404B8150</c> 的语义入口（构销毁帧 + 发给数组 B 的玩家条目）。
    /// ★ <b>必须在清空视口之前调</b>：清空会抹掉收件人名单。
    /// </summary>
    public static int BroadcastDestroy(int ownerIndex) =>
        BroadcastSeenBy(ownerIndex, BuildDestroyFrame(ownerIndex));

    // ==================== 离场标记 / 双向关闭 / 移除落地（第五十六轮第二刀） ====================

    /// <summary>
    /// <c>sub_1404B5600(ownerIdx, owner, range)</c> —— <b>离场扫描</b>：
    /// 扫<b>数组 A</b>，对 <c>State ∈ {1,2} ∧ Type ∈ {1,6}</c> 的条目判「是否还合格」，
    /// 不合格 ⇒ <b><c>State = 3</c>（待移除）</b>。判据与入队（<c>gObjViewportListCreate</c>）<b>镜像对称</b>：
    /// <list type="bullet">
    /// <item>目标 <c>State == 1 ∧ Live == 0</c> ⇒ 标记（半途掉线）；</item>
    /// <item>目标 <c>Connected != 3</c> ∨ <c>Teleport != 0</c> ∨ <c>State ∈ {8, 32}</c> ⇒ 标记
    ///   （不在游戏中 / 传送中 / 墓碑或走门相位）；</item>
    /// <item>切比雪夫距离 <c>&gt; range</c> ⇒ 标记；★ 例外 = 图 <b>113</b> 的 NPC <c>Class 746</c>
    ///   的特定矩形（<c>x ∈ [14,47] ∧ y ∈ [202,236]</c>）；</item>
    /// <item>以上都不满足 ⇒ <b>保留</b>（<c>State</c> 不变）。</item>
    /// </list>
    /// ★ 只判 <c>Type ∈ {1,6}</c>（玩家/机器人）—— 怪物/NPC 条目不参与离场标记，照抄原版。
    /// ★ 原版用 <c>(state - 1) &lt;= 1</c> 判「活跃」，即 <c>State ∈ {1,2}</c>。
    /// </summary>
    /// <returns>本次新标记的条目数。</returns>
    public static int MarkOutOfRange(GameObject owner, Func<int, GameObject?> resolve)
    {
        ArgumentNullException.ThrowIfNull(owner);

        if (!Slots.TryGetValue(owner.Index, out Viewport? viewport))
        {
            return 0;
        }

        int ownerX = Read(owner, "X");
        int ownerY = Read(owner, "Y");
        int marked = 0;
        // 解析在门内进行但按 number 去重缓存；锁序恒为 Gate → 对象表锁（反向无环），见 Gate 的登记。
        Dictionary<int, GameObject?> resolved = [];
        lock (Gate)
        {
            for (int i = 0; i < SlotCount; i++)
            {
                ViewportSlot slot = viewport.Mine[i];
                if (slot.State is not (StatePending or StateTransient)
                    || slot.Type is not (EntryPlayer or EntryBot))
                {
                    continue;
                }

                if (!resolved.TryGetValue(slot.Number, out GameObject? target))
                {
                    target = resolve(slot.Number);
                    resolved[slot.Number] = target;
                }

                if (target is not null && IsStillInRange(owner, ownerX, ownerY, target, Range))
                {
                    continue;
                }

                viewport.Mine[i].State = StateToRemove;
                marked++;
                MarkedForRemoval++;
            }
        }

        return marked;
    }

    /// <summary>单条「是否仍合格」判据（<c>sub_1404B5600</c> 的内层）—— 含图 113 的 NPC 746 例外。</summary>
    private static bool IsStillInRange(GameObject owner, int ownerX, int ownerY, GameObject target, int range)
    {
        int targetState = Read(target, "State");

        // ① 半途掉线（State == 1 ∧ Live == 0）⇒ 不合格
        if (targetState == 1 && Read(target, "Live") == 0)
        {
            return false;
        }

        // ② 不在游戏中 / 传送中 / 墓碑或走门相位 ⇒ 不合格
        if (Read(target, "Connected") != MapMoveEngine.ConnectedInGame
            || Read(target, "Teleport") != 0
            || targetState is MapMoveEngine.StateNormal + 6 or MapMoveEngine.StateAfterGateMove)
        {
            return false;
        }

        // ★ 2026-10-25 统一视口轮补的防御判：跨图即不合格。原版收割只查状态与距离、靠走门相位的
        //   State 32 窗口让旧图条目失效；本仓维护节拍是 1s，短于握手窗口时会漏拍留下跨图幽灵条目，
        //   故显式加图判（跨图条目按定义不可见，不存在误杀合法成员的情形）。
        if (Read(target, "Map") != Read(owner, "Map"))
        {
            return false;
        }

        // ③ 切比雪夫超距 ⇒ 不合格（除非图 113 的 NPC 746 例外）
        int dx = Math.Abs(ownerX - Read(target, "X"));
        int dy = Math.Abs(ownerY - Read(target, "Y"));
        if (dx <= range && dy <= range)
        {
            return true;
        }

        // ★ 例外：owner 是玩家 ∧ 图 113 ∧ 目标 Class == 746 ∧ 目标在 x∈[14,47] ∧ y∈[202,236]
        return Read(target, "Class") == SpecialNpcClass
            && Read(owner, "Type") == MapMoveEngine.ObjectTypeUser
            && Read(owner, "Map") == SpecialNpcMap
            && ownerX is >= 14 and <= 47
            && ownerY is >= 202 and <= 236;
    }

    /// <summary>
    /// <c>gObjViewportClose</c>（<c>sub_1404A9810</c>）—— <b>对象离场时的双向关闭</b>：
    /// 遍历<b>数组 B</b>（看到我的），对每个 <c>State != 0 ∧ Type != 5</c> 的条目，
    /// 在<b>对方</b>的两个数组里做**不同**的事 ——
    /// <list type="bullet">
    /// <item>对方的<b>数组 A</b>（他看到我）里命中 ⇒ 标 <c>State = 3</c>（<b>他会自己发移除帧</b>）；</item>
    /// <item>对方的<b>数组 B</b>（我看到他）里命中 ⇒ <b>直接移除</b>（<c>[0]=0 · [2..5]=-1 · --VPCount2</c>）。</item>
    /// </list>
    /// 最后清自己的三数组（<c>sub_1404A9980</c>）。
    /// ★ 原版扫描上界按 <c>Type</c> 分档：<c>Type == 2</c>（怪物）只扫 <b>20</b> 条，其余扫 <b>75</b>。
    /// ★ 2026-10-25 统一视口轮：全程持 <see cref="Gate"/> —— 双向关闭同时改两张表，
    ///   不持同一把门会在「A 关闭时 B 也在关闭」的对撞下互相踩对方数组的读-改-写。
    /// </summary>
    /// <returns>在对方数组 A 里标记的条目数。</returns>
    public static int ViewportClose(GameObject owner, Func<int, GameObject?> resolve)
    {
        ArgumentNullException.ThrowIfNull(owner);
        _ = resolve;

        int ownerType = Read(owner, "Type");
        int marked = 0;
        lock (Gate)
        {
            if (Slots.TryGetValue(owner.Index, out Viewport? mine))
            {
                int limit = ownerType == EntryMonster ? MonsterViewportLimit : SlotCount;
                for (int i = 0; i < limit; i++)
                {
                    ViewportSlot slot = mine.SeenBy[i];
                    if (!slot.Occupied || slot.Type == EntryItem)
                    {
                        continue;
                    }

                    if (!Slots.TryGetValue(slot.Number, out Viewport? theirs))
                    {
                        continue;
                    }

                    // 对方的数组 A：标记待移除（他会自己发移除帧）
                    for (int j = 0; j < SlotCount; j++)
                    {
                        if (theirs.Mine[j].Number == owner.Index && theirs.Mine[j].Type == (byte)ownerType)
                        {
                            theirs.Mine[j].State = StateToRemove;
                            marked++;
                            MarkedForRemoval++;
                            break;
                        }
                    }

                    // 对方的数组 B：直接移除
                    for (int j = 0; j < SlotCount; j++)
                    {
                        if (theirs.SeenBy[j].Number == owner.Index && theirs.SeenBy[j].Type == (byte)ownerType)
                        {
                            theirs.SeenBy[j].State = StateEmpty;
                            theirs.SeenBy[j].Number = -1;
                            theirs.Count2--;
                            break;
                        }
                    }
                }
            }

            // 清自己的三数组在门内完成（原版收尾调 sub_1404A9980）。
            if (Slots.TryGetValue(owner.Index, out Viewport? own))
            {
                Wipe(own.Mine);
                Wipe(own.SeenBy);
                Wipe(own.Items);
                own.Count = 0;
                own.Count2 = 0;
                own.CountItem = 0;
            }
        }

        return marked;
    }

    /// <summary>
    /// <c>sub_1404AA8A0</c> 的<b>移除段</b> —— 把 <c>State == 3</c>（待移除）的条目打包成
    /// <b>移除帧发给「自己」</b>（数组 A = 「我看到的」⇒ 通知的是我自己的客户端），再置 0。
    /// ★ 原版此段对 <c>Type ∈ {1,2,3,6}</c> 一并打包（含怪物/NPC —— 2026-10-25 统一视口轮
    ///   从 <c>_vp_proto.c</c> 的 <c>(type - 1) &lt;= 2 || type == 6</c> 判据钉死）。
    /// ★ 数组 C（地面物品）走另一族帧（<c>C2 &lt;len:2&gt; 21 …</c>）：见
    ///   <see cref="FlushItemRemovals"/> / <see cref="BuildItemRemovalFrame"/>（G-41 已落码）。
    /// </summary>
    /// <returns>本次落地的移除条数。</returns>
    public static int FlushRemovals(int ownerIndex)
    {
        if (!Slots.TryGetValue(ownerIndex, out Viewport? viewport))
        {
            return 0;
        }

        List<int>? pending;
        lock (Gate)
        {
            pending = null;
            for (int i = 0; i < SlotCount; i++)
            {
                if (viewport.Mine[i].State == StateToRemove)
                {
                    (pending ??= []).Add(viewport.Mine[i].Number);
                }
            }

            if (pending is null)
            {
                return 0;
            }
        }

        if (SendFrame is null)
        {
            BroadcastSkippedNoHost++;
        }
        else if (SendFrame(ownerIndex, BuildRemovalFrame(pending)))
        {
            BroadcastFramesSent++;
        }

        // 落地：置 0 + number = -1 + --VPCount
        int removed = 0;
        lock (Gate)
        {
            for (int i = 0; i < SlotCount; i++)
            {
                if (viewport.Mine[i].State == StateToRemove)
                {
                    viewport.Mine[i].State = StateEmpty;
                    viewport.Mine[i].Number = -1;
                    viewport.Count--;
                    removed++;
                }
            }
        }

        RemovalsFlushed += removed;
        return removed;
    }

    /// <summary>
    /// <b>视口一拍</b> —— 组合 <c>gObjViewportListDestroy</c>（<c>sub_1404AB170</c> 的收割族：
    /// <c>sub_1404B5600</c> 玩家条目 + <c>sub_1404B5BF0</c> 怪物/NPC 条目）
    /// + <c>sub_1404AA8A0</c> 的移除段。
    /// ⚠ 原版同一拍还含<b>详情帧</b>（<c>State == 1</c> → <c>C2 … 20 …</c> / <c>C2 … F8 05 …</c>），
    /// 其记录体依赖<b>未解析字段与外观编码器</b> ⇒ <b>第三刀</b>（登记，见 <see cref="SerializersSkipped"/>）。
    /// ★ 2026-10-25 统一视口轮：怪物/NPC 条目并入本拍收割（此前只收玩家条目 —— 基于当时的
    ///   <c>sub_1404B5600</c> 单函数取证；本轮已从 <c>sub_1404AB170</c> 的五连调补齐怪物/NPC 侧）。
    /// </summary>
    public static void Tick(int ownerIndex, GameObject owner, Func<int, GameObject?> resolve)
    {
        _ = MarkOutOfRange(owner, resolve);
        _ = MarkNonPlayerEntries(owner, resolve);
        _ = FlushRemovals(ownerIndex);
        SerializersSkipped++;
    }

    /// <summary>
    /// <c>sub_1404B5BF0</c> 子集 —— A 数组<b>怪物/NPC 条目</b>（<c>Type ∈ {2,3}</c>）的离场收割：
    /// <list type="bullet">
    /// <item>目标解析失败（对象已释放/不在游戏中）⇒ 标 3；</item>
    /// <item>目标 <c>State == 1 ∧ Live == 0</c>（死亡）⇒ 标 3；</item>
    /// <item>目标 <c>Connected != 3</c> ∨ <c>Teleport != 0</c> ∨ <c>State ∈ {8,32}</c> ⇒ 标 3；</item>
    /// <item>跨图（防御判，见 <see cref="IsStillInRange"/> 同款登记）或切比雪夫超距 ⇒ 标 3；</item>
    /// <item><c>State == 2</c>（移动中）等其余在状态上合法的目标 ⇒ 距离判后保留。</item>
    /// </list>
    /// ★ <b>两处登记的偏差</b>：① 原版 else 支把「State==1 ∧ Live≠0 的健康待机怪」标 3 并清
    /// <c>+3592</c> AI 表 —— 该支只在<b>怪物 owner</b> 的怪物↔怪物视口语境里有意义（本仓不填怪物
    /// 的 A 数组，无消费者），照抄到玩家侧会让健康怪每拍被移除再重入 ⇒ 不采纳；② 原版
    /// <c>+3556 CurrentAI</c>/<c>+3592</c> 20 槽 AI 观察表未建模（既有半建模登记 #5），连带跳过。
    /// </summary>
    /// <returns>本次新标记的条目数。</returns>
    public static int MarkNonPlayerEntries(GameObject owner, Func<int, GameObject?> resolve)
    {
        ArgumentNullException.ThrowIfNull(owner);

        if (!Slots.TryGetValue(owner.Index, out Viewport? viewport))
        {
            return 0;
        }

        int ownerMap = Read(owner, "Map");
        int ownerX = Read(owner, "X");
        int ownerY = Read(owner, "Y");
        int marked = 0;
        Dictionary<int, GameObject?> resolved = [];
        lock (Gate)
        {
            for (int i = 0; i < SlotCount; i++)
            {
                ViewportSlot slot = viewport.Mine[i];
                if (slot.State is not (StatePending or StateTransient)
                    || slot.Type is not (EntryMonster or EntryNpc))
                {
                    continue;
                }

                if (!resolved.TryGetValue(slot.Number, out GameObject? target))
                {
                    target = resolve(slot.Number);
                    resolved[slot.Number] = target;
                }

                if (target is not null && IsNonPlayerStillInRange(ownerMap, ownerX, ownerY, target))
                {
                    continue;
                }

                viewport.Mine[i].State = StateToRemove;
                marked++;
                MarkedForRemoval++;
            }
        }

        NonPlayerEntriesMarked += marked;
        return marked;
    }

    /// <summary><c>sub_1404B5BF0</c> 内层的怪物/NPC 判据（不含 AI 表特例）。</summary>
    private static bool IsNonPlayerStillInRange(int ownerMap, int ownerX, int ownerY, GameObject target)
    {
        int targetState = Read(target, "State");

        // ① 死亡（State == 1 ∧ Live == 0）⇒ 不合格
        if (targetState == 1 && Read(target, "Live") == 0)
        {
            return false;
        }

        // ② 不在游戏中 / 传送中 / 再生等待或走门相位 ⇒ 不合格
        //    （State 4「濒死」是本仓防御性追加：原版死亡路径必经 0x1403C7150 的关闭两连，
        //      但本仓 MonsterWorld.Tick 的自检死亡支不发事件 —— 无关闭 ⇒ A 条目会悬挂成幽灵，
        //      故濒死也判不合格；正常死亡在结算里同步关闭，此判据不改变其时序。）
        if (Read(target, "Connected") != MapMoveEngine.ConnectedInGame
            || Read(target, "Teleport") != 0
            || targetState is MapMoveEngine.StateNormal + 6 or MapMoveEngine.StateAfterGateMove
            || targetState == 4)
        {
            return false;
        }

        // ③ 跨图 / 切比雪夫超距 ⇒ 不合格（跨图为本仓防御判，同 IsStillInRange 登记）
        return Read(target, "Map") == ownerMap
            && Math.Abs(ownerX - Read(target, "X")) <= Range
            && Math.Abs(ownerY - Read(target, "Y")) <= Range;
    }

    /// <summary>
    /// B 数组（看到我的）玩家条目修剪 —— <c>sub_1404B5930</c>/<c>sub_1404B5E30</c> 子集。
    /// 观察者已离场/断线/走门/跨图/超距 ⇒ <b>就地移除</b>该 B 条目。
    /// ★ 登记的偏差：原版对 B 条目标 <c>State = 3</c>（与 A 同一套标记），但原版把帧推给
    /// B 条目时只判 <c>state != 0</c> —— 3 也照发；本仓 B 条目的唯一消费是「谁该收到我的推送」，
    /// 失效者本就不该收 ⇒ 直接移除，语义等价且免去无人清理的 3 态悬挂。
    /// </summary>
    /// <returns>本次修剪的条目数。</returns>
    public static int PruneSeers(GameObject owner, Func<int, GameObject?> resolve)
    {
        ArgumentNullException.ThrowIfNull(owner);

        if (!Slots.TryGetValue(owner.Index, out Viewport? viewport))
        {
            return 0;
        }

        int ownerMap = Read(owner, "Map");
        int ownerX = Read(owner, "X");
        int ownerY = Read(owner, "Y");
        int pruned = 0;
        Dictionary<int, GameObject?> resolved = [];
        lock (Gate)
        {
            for (int i = 0; i < SlotCount; i++)
            {
                ViewportSlot slot = viewport.SeenBy[i];
                if (!slot.Occupied || slot.Type is not (EntryPlayer or EntryBot))
                {
                    continue;
                }

                if (!resolved.TryGetValue(slot.Number, out GameObject? seer))
                {
                    seer = resolve(slot.Number);
                    resolved[slot.Number] = seer;
                }

                bool keep = seer is not null
                    && Read(seer, "Connected") == MapMoveEngine.ConnectedInGame
                    && Read(seer, "Teleport") == 0
                    && Read(seer, "State") is not (MapMoveEngine.StateNormal + 6 or MapMoveEngine.StateAfterGateMove)
                    && Read(seer, "Map") == ownerMap
                    && Math.Abs(ownerX - Read(seer, "X")) <= Range
                    && Math.Abs(ownerY - Read(seer, "Y")) <= Range;
                if (keep)
                {
                    continue;
                }

                viewport.SeenBy[i].State = StateEmpty;
                viewport.SeenBy[i].Number = -1;
                viewport.Count2--;
                pruned++;
            }
        }

        SeerEntriesPruned += pruned;
        return pruned;
    }

    /// <summary>
    /// 怪物/NPC 出现帧序列化 —— <c>sub_1404B6D00</c>/<c>sub_1404B7050</c> 的同族
    /// （A 数组 <c>State == 1 ∧ Type ∈ {2,3}</c> 的待发条目，逐条构帧发给<b>自己</b>）。
    /// 发送成功后置 <c>State = 2</c>（活跃/已发，原版活跃判据 <c>(state-1) ≤ 1</c> 涵盖此值）。
    /// ★ 批量布局登记：B6D00/B7050 的多记录帧头与计数布局<b>未取证</b> ⇒ 沿用既有的
    /// 单记录帧（<see cref="MonsterProtocol.BuildAppearance"/>，<c>C2 … 13 01 …</c>）逐条发送。
    /// </summary>
    /// <param name="generationOf">目标槽号 → 当前代别（<see cref="MonsterWorld"/> 侧权威）；
    /// 与条目代别不一致时以权威为准刷新条目 —— 保证「客户端看到的那一代」与攻击校验一致。</param>
    /// <returns>本次发出的记录条数。</returns>
    public static int FlushMonsterAppearances(
        int ownerIndex, Func<int, GameObject?> resolve, Func<int, int> generationOf)
    {
        ArgumentNullException.ThrowIfNull(resolve);
        ArgumentNullException.ThrowIfNull(generationOf);

        if (!Slots.TryGetValue(ownerIndex, out Viewport? viewport))
        {
            return 0;
        }

        List<(GameObject Entity, int Slot)>? pending = null;
        lock (Gate)
        {
            for (int i = 0; i < SlotCount; i++)
            {
                ViewportSlot slot = viewport.Mine[i];
                if (slot.State != StatePending || slot.Type is not (EntryMonster or EntryNpc))
                {
                    continue;
                }

                GameObject? other = resolve(slot.Number);
                if (other is not null)
                {
                    (pending ??= []).Add((other, i));
                }
            }
        }

        if (pending is null)
        {
            return 0;
        }

        if (SendFrame is null)
        {
            BroadcastSkippedNoHost++;
            return 0;
        }

        int sent = 0;
        foreach ((GameObject entity, int slotIndex) in pending)
        {
            if (!SendFrame(ownerIndex, MonsterProtocol.BuildAppearance(entity)))
            {
                continue;
            }

            sent++;
            lock (Gate)
            {
                viewport.Mine[slotIndex].State = StateTransient;
                viewport.Mine[slotIndex].Generation = generationOf(entity.Index);
            }
        }

        BroadcastFramesSent += sent;
        MonsterAppearancesSent += sent;
        return sent;
    }

    /// <summary>
    /// 普攻可见性校验 —— 「我是否看得到目标，且看到的是哪一代」。
    /// 取代旧 <c>MonsterVisibility.TryGetGeneration</c>（2026-10-25 统一视口轮）：
    /// 权威从距离排序侧表换成 A 数组成员关系；返回的代别供战斗侧与
    /// <see cref="MonsterWorld"/> 权威代别比对（迟到旧代攻击由那边拒绝）。
    /// </summary>
    public static bool TryGetMineGeneration(int ownerIndex, int targetIndex, out int generation)
    {
        generation = 0;
        if (!Slots.TryGetValue(ownerIndex, out Viewport? viewport))
        {
            return false;
        }

        lock (Gate)
        {
            foreach (ViewportSlot slot in viewport.Mine)
            {
                if (slot.Number == targetIndex && slot.Type is EntryMonster or EntryNpc
                    && slot.State is StatePending or StateTransient)
                {
                    generation = slot.Generation;
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// 「谁看得到我」的玩家观察者快照 —— 取代旧 <c>MonsterVisibility.Observers</c>。
    /// 供广播路径取收件人；代别门由调用方用 <see cref="TryGetMineGeneration"/> 反查
    /// （观察者 A 条目里记录的代别 ≠ 事件代别 ⇒ 该观察者看到的是另一代，不发）。
    /// </summary>
    public static IReadOnlyList<int> PlayerObservers(int ownerIndex)
    {
        if (!Slots.TryGetValue(ownerIndex, out Viewport? viewport))
        {
            return [];
        }

        lock (Gate)
        {
            List<int> observers = [];
            foreach (ViewportSlot slot in viewport.SeenBy)
            {
                if (slot.Occupied && slot.Type is EntryPlayer or EntryBot)
                {
                    observers.Add(slot.Number);
                }
            }

            return observers;
        }
    }

    /// <summary>「target 是否看得到我」（B 数组含该玩家）—— 怪物侧攻击目标可见性门。</summary>
    public static bool IsSeenByPlayer(int ownerIndex, int playerIndex)
    {
        if (!Slots.TryGetValue(ownerIndex, out Viewport? viewport))
        {
            return false;
        }

        lock (Gate)
        {
            foreach (ViewportSlot slot in viewport.SeenBy)
            {
                if (slot.Number == playerIndex && slot.Type is EntryPlayer or EntryBot && slot.Occupied)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// <b>玩家出现帧</b> —— 复刻 <c>sub_1404B67E0</c>（<c>sub_1404AA8A0</c> 对玩家的第 1 支）：
    /// <c>C2 &lt;len:2BE&gt; 12 &lt;count&gt; &lt;记录&gt;…</c>，记录宽 <c>0x44 + 8·al</c>。
    ///
    /// <para><b>68B 记录逐字段（全部一手，见取证档 §3.1）</b>：</para>
    /// <code>
    /// [0..1]  槽号（高字节在 <c>State==1 ∧ Teleport==0</c> 时带 <c>0x80</c> 位）
    /// [2][3]  X(+352) · Y(+354)
    /// [4..19] 16B ← obj+1077（movups 装备外观区）
    /// [20..23] 4B ← obj+1093
    /// [24..25] 2B ← obj+150（变身支 obj+3891）
    /// [26..33] 8B ← obj+142（变身支 obj+3893，字符串区 ⇒ 角色名前 8 字符）
    /// [34][35] TX(+386) · TY(+388)
    /// [36]    (PK &amp; 0x0F) | (Dir(+356) &lt;&lt; 4)
    /// [37]    1B ← obj+944
    /// [38..46] 9B ← 武器物品记录（obj+1320 指向的记录：+6/+8/+318/+320/+630/+632）
    /// [47]    1B ← obj+1364
    /// [48..49] obj+1344 的 dword 高/低字节
    /// [50]    外观档位（★ 四道门 + sub_14037A350 —— 见 DarkSpiritAppearanceTier）
    /// [51..52] Level(+184) 高/低字节
    /// [53..56] (AddLife(+360) + MaxLife(+256)) 拆 4B 大端
    /// [57..60] Life(+252) 拆 4B 大端
    /// [61]    ★ 原版未写（栈残留）⇒ 本实装补 0
    /// [62..63] 2B ← obj+150（变身支 obj+3888）
    /// [64]    (GiantMountType(+5504) &amp; 0x3F) | (GiantMountStatus(+5505) &lt;&lt; 7) | (TeleportCarriageStatus(+4660) &amp; 1)
    /// [65]    <c>0xFF</c>
    /// [66]    1B ← obj+2460
    /// [67]    额外外观块数（sub_1403560E0）
    /// </code>
    ///
    /// <para>⚠ <b>半建模登记（计入 <see cref="PlayerAppearGaps"/>，每条记录 2 处）</b>：
    /// ① <c>[38..46]</c> 的<b>武器物品记录</b>（obj+1320 指向的记录）本仓未建模 ⇒ 补 0；
    /// ② <b>可变长外观段</b>（<c>+8B × al</c>）未建模 ⇒ 一律发 <c>al = 0</c>（68B 定长）。</para>
    ///
    /// <para>另有三处<b>偏差但不计数</b>（发的是原版同一字节位，属"取值来源未建模"而非"补 0 顶缺"）：
    /// ③ <c>sub_14032A7D0</c>（PK 等级选择）未建模 ⇒ <c>[36]</c> 取 <c>obj+344 &amp; 0x0F</c>；
    /// ④ <c>[61]</c> 原版是栈残留 ⇒ 补 0；⑤ <c>[62..63]</c> 的变身支 <c>obj+3888</c> 未建模 ⇒ 仍取 <c>obj+150</c>。
    /// ⚠ 原载「以上五条均计入 <c>PlayerAppearGaps</c>」<b>与代码不符</b>（历来只自增 3 次）⇒ 2026-09-23 订正为
    /// 逐条标明计不计数。</para>
    ///
    /// <para>★ <c>[50]</c> 已于 2026-09-23 <b>真接线</b>（此前是第 3 处空档，故计数由 3 → <b>2</b>）：
    /// 四道门全过才查 <see cref="ItemAppearanceTier"/>。⚠ 其中 <c>0x1A05</c> 那一支依赖槽记录 <c>+240</c>，
    /// 该字段<b>写入者离线零命中</b> ⇒ 生产恒读到清空值 <c>1</c>、档位恒 1；
    /// 其余四码（<c>0x28F8/9/A</c> · <c>0x2900</c>）<b>不读 +240</b> ⇒ 已是确定真值。</para>
    /// </summary>
    /// <param name="others">要出现在帧里的对象（各自的视口条目已由入队原语登记）。</param>
    public static byte[] BuildPlayerAppearFrame(IReadOnlyList<GameObject> others)
    {
        int count = Math.Min(others.Count, PlayerAppearBatchMax);
        var frame = new byte[5 + (count * PlayerAppearRecordBase)];
        frame[0] = 0xC2;
        frame[1] = (byte)(frame.Length >> 8);
        frame[2] = (byte)frame.Length;
        frame[3] = 0x12;
        frame[4] = (byte)count;
        for (int i = 0; i < count; i++)
        {
            WritePlayerAppearRecord(frame.AsSpan(5 + (i * PlayerAppearRecordBase)), others[i]);
        }

        return frame;
    }

    /// <summary>单条 68B 玩家出现记录（偏移见 <see cref="BuildPlayerAppearFrame"/> 的字段表）。</summary>
    internal static void WritePlayerAppearRecord(Span<byte> at, GameObject go)
    {
        int index = go.Index;

        // [0..1] 槽号；State == 1 ∧ Teleport == 0 ⇒ 高字节 |= 0x80
        byte high = (byte)(index >> 8);
        if (Read(go, "State") == 1 && Read(go, "Teleport") == 0)
        {
            high |= 0x80;
        }

        at[0] = high;
        at[1] = (byte)index;

        // [2][3] X / Y
        at[2] = (byte)Read(go, "X");
        at[3] = (byte)Read(go, "Y");

        // [4..19] 16B ← obj+1077
        CopyShadow(at[4..20], go, ObjectOffsetAppearBlock);
        // [20..23] 4B ← obj+1093
        CopyShadow(at[20..24], go, ObjectOffsetAppearFlags);
        // [24..25] 2B ← obj+150
        CopyShadow(at[24..26], go, ObjectOffsetAppearWord0);
        // [26..33] 8B ← obj+142（角色名）
        CopyShadow(at[26..34], go, ObjectOffsetName8);

        // [34][35] TX / TY
        at[34] = (byte)Read(go, "TX");
        at[35] = (byte)Read(go, "TY");

        // [36] (PK & 0x0F) | (Dir << 4)   ★ sub_14032A7D0 未建模 ⇒ 取 obj+344 & 0x0F
        byte pk = (byte)(ReadShadowU32(go, ObjectOffsetPkLevel) & 0x0F);
        at[36] = (byte)(pk | ((Read(go, "Dir") & 0x0F) << 4));

        // [37] obj+944
        at[37] = ReadShadowByte(go, ObjectOffsetElementalAttribute);

        // [38..46] 武器物品记录 —— 未建模 ⇒ 补 0
        at[38..47].Clear();
        PlayerAppearGaps++;

        // [47] obj+1364
        at[47] = ReadShadowByte(go, ObjectOffsetMuunViewSlot);

        // [48..49] obj+1344 dword 高/低字节
        uint ride = ReadShadowU32(go, ObjectOffsetMuunRide);
        at[48] = (byte)(ride >> 8);
        at[49] = (byte)ride;

        // [50] 外观档位 —— ★ 2026-09-23 真接线：四道门全过才调 sub_14037A350，否则原版预置的 0
        at[50] = DarkSpiritAppearanceTier(go);

        // [51..52] Level
        at[51] = (byte)(Read(go, "Level") >> 8);
        at[52] = (byte)Read(go, "Level");

        // [53..56] (AddLife + MaxLife) 4B 大端
        WriteBigEndian4(at[53..57], Read(go, "AddLife") + Read(go, "MaxLife"));
        // [57..60] Life 4B 大端
        WriteBigEndian4(at[57..61], Read(go, "Life"));

        // [61] 原版未写（栈残留）⇒ 补 0
        at[61] = 0;

        // [62..63] 2B ← obj+150（变身支 obj+3888 未建模 ⇒ 仍取 obj+150）
        CopyShadow(at[62..64], go, ObjectOffsetAppearWord0);

        // [64] 坐骑/马车
        byte mountType = (byte)(Read(go, "GiantMountType") & 0x3F);
        byte mountStatus = (byte)(Read(go, "GiantMountStatus") << 7);
        byte carriage = (byte)(Read(go, "TeleportCarriageStatus") & 1);
        at[64] = (byte)(mountType | mountStatus | carriage);

        // [65] 恒 0xFF
        at[65] = 0xFF;

        // [66] obj+2460
        at[66] = ReadShadowByte(go, ObjectOffsetAppearTail);

        // [67] 额外外观块数 —— 原版 al = sub_1403560E0(obj)，★ 本仓仍恒发 0（68B 定长）。
        // ⚠ 2026-09-22 改判：该函数扫的**不是装备表**，而是 **effect 实例数组**
        //   （`+1960` 起、56 槽 × 40 B、空哨兵 `槽+8 == 0xFFFF`、`+35` 摘除旗、`+19` 到期 u32
        //    —— 六坐标全等于本仓已定名的 EffectInstances）。上一版按「装备表」建了 216 行，
        //    **已整体退回**（备份 `.ida-mcp/_parked_round62/`）。且 `al` 上界取证档记 0..4、
        //    伪码循环是 56 ⇒ **两处互斥未定案**，补全前不冒猜。照计数，不假装已建模。
        at[67] = 0;
        PlayerAppearGaps++;
    }

    /// <summary>
    /// <c>sub_14037A350</c> —— <b>物品外观档位</b>（记录 <c>[50]</c>）。按<b>物品号</b> <c>*(WORD*)(item+6)</c> 查表：
    /// <code>
    /// 0x1A05 → optionLevel &lt; 1 ? 3 : (optionLevel &gt;= 20 ? (optionLevel &gt;= 40 ? 3 : 2) : 1)
    /// 0x28F8 → 10   0x28F9 → 11   0x28FA → 12   0x2900 → 13
    /// 其余   → 0
    /// </code>
    /// 其中 <c>optionLevel</c> = 物品记录的 <c>+240</c> dword（原版 <c>n40</c>）。
    /// ★ 32 行小函数，已逐字核过 <c>ida_pseudo/GameServer_pseudo/shard_014.json@0x14037a350</c>
    ///   （含退化的 <c>n40 &lt; 1 ⇒ 3</c> 那支）⇒ **函数本身的语义已定案**。
    /// <para>★ <b>调用者已于 2026-09-23 接上</b> = <see cref="DarkSpiritAppearanceTier"/>（四道门）。
    /// 本函数保持<b>纯查表</b>，不含任何门 —— 原版把五码白名单在<b>调用点和被查函数里各写一遍</b>，
    /// 本仓照抄这道冗余（见门③），不靠这里的 <c>default</c> 兜。</para>
    /// <para>⚠ 原挂的「接线前置 = <c>obj+0x498</c> 那个 312 B/槽从属容器<b>未建模</b>」
    /// <b>已翻案作废</b>：<c>0x498</c> = <b>1176</b> = 本仓早已实装的背包基址
    /// （<see cref="InventoryLedger"/>）⇒ 从来就没有这个前置。同批作废的还有
    /// 「与两个 <c>GetFormula*</c> 是同一个前置」那句 —— 那两条另有真前置（物品表 <c>+312</c> ·
    /// 槽 <c>+32/+220</c> 尚无写入链（<c>+228</c> 已在 DS 装载与现有清槽路径接入），详见
    /// <c>docs/宠物结构翻案_obj0x498身份定案_2026-09-23.md</c>。</para>
    /// </summary>
    public static byte ItemAppearanceTier(ushort itemCode, int optionLevel)
    {
        switch (itemCode)
        {
            case ItemCodeTiered:
                if (optionLevel < 1)
                {
                    return 3;
                }

                if (optionLevel >= 20)
                {
                    return (byte)(optionLevel >= 40 ? 3 : 2);
                }

                return 1;
            case ItemCodeTier10:
                return 10;
            case ItemCodeTier11:
                return 11;
            case ItemCodeTier12:
                return 12;
            case ItemCodeTier13:
                return 13;
            default:
                return 0;
        }
    }

    /// <summary>门③的五码白名单判（一手 <c>1404b6ac9..1404b6af4</c> 的三段比较）。</summary>
    private static bool IsTierCode(ushort code) =>
        code == ItemCodeTiered
        || unchecked((ushort)(code - ItemCodeTier10)) <= 2      // [28F8..28FA]，u16 回绕拦下表外
        || code == ItemCodeTier13;

    /// <summary>
    /// 记录 <c>[50]</c> 的<b>四道门 + 档位查表</b> —— 一手
    /// <c>.ida-mcp/_dis_1404B67E0.txt:151-184</c>（<c>1404b6a9b..1404b6b1a</c>）逐条转录：
    /// <code>
    /// ① 1404b6a9b  cmp word [rbx+0B4h], 4        ≠ 4 ⇒ 跳过（[50] 已预置 0）
    /// ② 1404b6aaa  movzx ecx, byte [rbx+555h]    lea eax,[rcx-0Ch] / cmp al,0E2h / ja ⇒ 跳过
    /// ③ 1404b6ab8  mov r8,[rbx+498h]             imul rcx,rax,138h / add r8,rcx
    ///    1404b6ad1  movzx ecx, word [r8+6]       ∉ {1A05} ∪ [28F8..28FA] ∪ {2900} ⇒ 跳过
    /// ④ 1404b6af6  movzx edx, word [rbx+166h]    lea eax,[rdx-12h]/cmp ax,5/jbe · cmp 35h · cmp 61h ⇒ 跳过
    ///    1404b6b15  call sub_14037A350(r8)       返回值写 [50]
    /// </code>
    ///
    /// <para>★★ <b>2026-09-23 翻案</b>：门③的 <c>[rbx+498h]</c> <b>不是</b>什么「宠物结构」——
    /// <c>0x498</c> = <b>1176</b>，就是本仓早已实装的<b>背包基址</b>（<see cref="InventoryLedger"/>，
    /// 239 槽 × 312 B）。三源吻合：槽长 <c>0x138</c>=312 · 槽内 <c>+6</c> = 主码 ·
    /// 槽域 <c>[12,238]</c> 与 <see cref="GameObject.GetMountIndex"/> <b>同窗同值</b>。
    /// ⇒ 本方法<b>零新前置</b>，直接复用 <c>Session.Inventory</c>。</para>
    ///
    /// <para>★ 语义自洽：门① <c>Class == 4</c>（DL）与门② 槽号取自 <c>DarkSpiritPos</c>（暗黑之魂）
    /// 是两个<b>独立</b>信号 ⇒ <c>[50]</c> = 「旁观者看到的<b>暗黑之魂外观档位</b>」。
    /// 此前被当成「宠物结构」，源头是隔壁那个 <c>MuunViewSlot</c>(1364) —— 门读的是 <b>1365</b>。</para>
    ///
    /// <para>⚠ <b>诚实登记</b>：<c>optionLevel</c> 取槽记录 <c>+240</c>，而该字段的<b>写入者离线零命中</b>
    /// （按铁律「离线零命中 ≠ 静态不可达」，不下不可达结论）；<see cref="ItemSlot.ClearInPlace"/>
    /// 把它清成 <c>qword 1</c> 且展开器不写 ⇒ 生产上 <c>0x1A05</c> 那一支恒读到 1 ⇒ 档位恒 1。
    /// 其余四码（<c>0x28F8/9/A</c> · <c>0x2900</c>）<b>不读 +240</b> ⇒ 已是确定真值。</para>
    /// </summary>
    /// <returns>档位；四道门任一不过 ⇒ <c>0</c>（原版预置值，<b>不是</b>缺陷）。</returns>
    public static byte DarkSpiritAppearanceTier(GameObject go)
    {
        // ① Class(obj+180) == 4
        if (Read(go, "Class") != DarkSpiritClass)
        {
            return 0;
        }

        // ② 槽号 = byte[obj+1365]；(u8)(slot-12) > 0xE2 ⇒ 域外（u8 回绕天然拦下 slot < 12）
        int slot = ReadShadowByte(go, ObjectOffsetDarkSpiritPos);
        if (unchecked((byte)(slot - DarkSpiritSlotMin)) > DarkSpiritSlotRangeMax)
        {
            return 0;
        }

        // ③ 容器 = 背包（原版 *(obj+0x498)）；未装载 ⇒ 对应原版空基址支
        ItemSlot[]? inventory = go.Session?.Inventory;
        if (inventory is null || slot >= inventory.Length)
        {
            return 0;
        }

        ushort code = inventory[slot].ItemIndex;
        if (!IsTierCode(code))
        {
            return 0;
        }

        // ④ Map(obj+358) ∈ [18,23] ∪ {53,97} ⇒ 跳过
        int map = Read(go, "Map");
        if ((map >= DarkSpiritMapMin && map <= DarkSpiritMapMax)
            || map == DarkSpiritMapExclude1
            || map == DarkSpiritMapExclude2)
        {
            return 0;
        }

        byte tier = ItemAppearanceTier(code, (int)inventory[slot].GetDword(ItemRecordOffsetTierLevel));
        if (tier != 0)
        {
            DarkSpiritTiersApplied++;
        }

        return tier;
    }

    /// <summary>
    /// <c>sub_1404AA8A0</c> 对玩家的第 1 支 —— <b>玩家出现帧</b>：把<b>数组 A</b> 里
    /// <c>State ∈ {1,2} ∧ Type ∈ {1,6}</c> 的条目按 <c>C2 … 12 …</c> 发给<b>自己</b>。
    /// </summary>
    /// <returns>本次发出的记录条数。</returns>
    public static int FlushPlayerAppearances(int ownerIndex, Func<int, GameObject?> resolve)
    {
        ArgumentNullException.ThrowIfNull(resolve);

        if (!Slots.TryGetValue(ownerIndex, out Viewport? viewport))
        {
            return 0;
        }

        List<GameObject>? others = null;
        lock (Gate)
        {
            for (int i = 0; i < SlotCount; i++)
            {
                ViewportSlot slot = viewport.Mine[i];
                if (slot.State is not (StatePending or StateTransient) || slot.Type is not (EntryPlayer or EntryBot))
                {
                    continue;
                }

                GameObject? other = resolve(slot.Number);
                // ★ 2026-10-31 修 B28（子集）：原生 sub_1404B67E0 用 `!sub_14034FC50(...)` 过滤
                //   决斗观战者（PVP Observer continue）；Authority&0x20 的隐身门仍登记未建模。
                if (other is not null && other.Session?.IsDuelSpectator != true)
                {
                    (others ??= []).Add(other);
                }
            }
        }

        if (others is null)
        {
            return 0;
        }

        if (SendFrame is null)
        {
            BroadcastSkippedNoHost++;
            return 0;
        }

        _ = SendFrame(ownerIndex, BuildPlayerAppearFrame(others));
        BroadcastFramesSent++;
        PlayerAppearancesSent += others.Count;
        return others.Count;
    }

    private static void WriteBigEndian4(Span<byte> at, int value)
    {
        at[0] = (byte)(value >> 24);
        at[1] = (byte)(value >> 16);
        at[2] = (byte)(value >> 8);
        at[3] = (byte)value;
    }

    private static void CopyShadow(Span<byte> at, GameObject go, int offset)
    {
        if (!go.CheckBounds(offset, at.Length))
        {
            at.Clear();
            return;
        }

        go.Shadow(offset)[..at.Length].CopyTo(at);
    }

    private static byte ReadShadowByte(GameObject go, int offset)
    {
        if (!go.CheckBounds(offset, 1))
        {
            return 0;
        }

        return go.Shadow(offset)[0];
    }

    private static uint ReadShadowU32(GameObject go, int offset)
    {
        if (!go.CheckBounds(offset, 4))
        {
            return 0;
        }

        return BinaryPrimitives.ReadUInt32LittleEndian(go.Shadow(offset));
    }
    ///
    /// <para>★ 记录体一手（见 <see cref="BuildItemDetailFrame"/>）；<paramref name="lookup"/> 由调用方
    /// 从 <c>MapGroundItems</c> 供数据（<c>Meta(slot)</c> + <c>Record(slot).EncodeAppearance15()</c>）。</para>
    /// <para>⚠ 原版对 <c>State == 1</c> 的条目<b>每拍重发</b>（本实装照抄）—— 这是 MU 视口同步的常态；
    /// 若日后证实原版有「只发一次」的置位，再收紧。</para>
    /// </summary>
    /// <returns>本次发出的记录条数。</returns>
    public static int FlushItemDetails(int ownerIndex, Func<int, GroundItemDetail?> lookup)
    {
        ArgumentNullException.ThrowIfNull(lookup);

        if (!Slots.TryGetValue(ownerIndex, out Viewport? viewport))
        {
            return 0;
        }

        List<GroundItemDetail>? details = null;
        lock (Gate)
        {
            for (int i = 0; i < SlotCount; i++)
            {
                ViewportSlot slot = viewport.Items[i];
                if (slot.State is not (StatePending or StateTransient) || slot.Type != EntryItem)
                {
                    continue;
                }

                GroundItemDetail? detail = lookup(slot.Number);
                if (detail is not null)
                {
                    (details ??= []).Add(detail.Value);
                }
            }
        }

        if (details is null)
        {
            return 0;
        }

        if (SendFrame is null)
        {
            BroadcastSkippedNoHost++;
            return 0;
        }

        _ = SendFrame(ownerIndex, BuildItemDetailFrame(details));
        BroadcastFramesSent++;
        ItemDetailsSent += details.Count;
        return details.Count;
    }

    /// <summary>
    /// ★ G-41：数组 C 的<b>撤销段</b> —— <c>sub_1404AA8A0</c> 在玩家分支里的第二帧
    /// （先 <c>C1 14</c> 数组 A 移除帧，再 <c>sub_1404B65D0</c> 的 <c>C2 21</c>），发完即把
    /// <c>State == 3</c> 的条目<b>置 0 / number = -1 / --VPCountItem</b>（原生清理段逐字）。
    /// </summary>
    /// <returns>本次落地的撤销条数。</returns>
    public static int FlushItemRemovals(int ownerIndex)
    {
        if (!Slots.TryGetValue(ownerIndex, out Viewport? viewport))
        {
            return 0;
        }

        List<int>? pending;
        lock (Gate)
        {
            pending = null;
            for (int i = 0; i < SlotCount; i++)
            {
                if (viewport.Items[i].State == StateToRemove)
                {
                    (pending ??= []).Add(viewport.Items[i].Number);
                }
            }

            if (pending is null)
            {
                return 0;
            }
        }

        if (SendFrame is null)
        {
            BroadcastSkippedNoHost++;
        }
        else if (SendFrame(ownerIndex, BuildItemRemovalFrame(pending)))
        {
            BroadcastFramesSent++;
            ItemRemovalFramesSent++;
        }

        int removed = 0;
        lock (Gate)
        {
            for (int i = 0; i < SlotCount; i++)
            {
                if (viewport.Items[i].State == StateToRemove)
                {
                    viewport.Items[i].State = StateEmpty;
                    viewport.Items[i].Number = -1;
                    viewport.CountItem--;
                    removed++;
                }
            }
        }

        ItemRemovalsFlushed += removed;
        return removed;
    }

    /// <summary>
    /// <c>gObjViewportListCreate</c>（<c>sub_1404AB220</c>）的成员判据 ——
    /// <b>同图 ∧ 切比雪夫 ≤ 15 ∧ 目标 <c>Connected == 3</c> ∧ 目标 <c>State ∈ {1,2}</c> ∧ 非自身</b>。
    /// ★ 原版对每个候选都跑一遍；本仓由宿主提供<b>候选集</b>（原版扫全部 26,000 槽）。
    /// ★ 2026-10-25 统一视口轮：候选集并入<b>非玩家对象</b>（原版玩家的全槽扫描天然包含
    /// 怪物/NPC 槽 0..19999；本仓此前只喂会话号，怪物/NPC 因此被挡在成员关系之外）。
    /// </summary>
    /// <param name="generationOf">非玩家槽号 → 当前代别；怪物条目入队时随 A 条目登记。</param>
    /// <returns>本次新建立的双向登记对数。</returns>
    public static int PopulateNearby(
        GameObject owner, IEnumerable<int> candidateIndices, Func<int, GameObject?> resolve,
        Func<int, int>? generationOf = null)
    {
        ArgumentNullException.ThrowIfNull(owner);

        if (!TryRead(owner, "Connected", out int ownerConnected) || ownerConnected != MapMoveEngine.ConnectedInGame)
        {
            return 0;
        }

        int ownerMap = Read(owner, "Map");
        int ownerX = Read(owner, "X");
        int ownerY = Read(owner, "Y");
        int ownerType = Read(owner, "Type");

        int paired = 0;
        foreach (int index in candidateIndices)
        {
            if (index == owner.Index)
            {
                continue;
            }

            GameObject? other = resolve(index);
            if (other is null)
            {
                continue;
            }

            PopulateCandidatesScanned++;

            if (Read(other, "Connected") != MapMoveEngine.ConnectedInGame
                || Read(other, "Map") != ownerMap)
            {
                continue;
            }

            // 目标 State ∈ {1,2}（原版 (*(_DWORD*)(v6 + 540) - 1) <= 1）
            int otherState = Read(other, "State");
            if (otherState is not (1 or 2))
            {
                continue;
            }

            int dx = Math.Abs(Read(other, "X") - ownerX);
            int dy = Math.Abs(Read(other, "Y") - ownerY);
            if (dx > Range || dy > Range)
            {
                PopulateOutOfRange++;
                continue;
            }

            int otherType = Read(other, "Type");
            int generation = otherType is EntryMonster or EntryNpc ? generationOf?.Invoke(index) ?? 0 : 0;
            bool mine = EnqueueMine(owner.Index, ownerType, other.Index, otherType, Read(other, "Class"), generation);
            bool seen = EnqueueSeenBy(other.Index, otherType, owner.Index, ownerType);
            if (mine && seen)
            {
                paired++;
            }
        }

        // 收尾：原版 gObjViewportListCreate 末句 sub_1404B63C0(owner, 15) —— 物品入队由调用方供给候选。
        SerializersSkipped++;
        return paired;
    }

    private static int Read(GameObject go, string name) =>
        go.TryGet(name, out object? value) && value is not null
            ? (value is string text ? GameObjectStorage.ToCharByte(text) : GameObjectStorage.ToInt(value))
            : 0;

    private static bool TryRead(GameObject go, string name, out int value)
    {
        value = Read(go, name);
        return go.TryGet(name, out _);
    }
}
