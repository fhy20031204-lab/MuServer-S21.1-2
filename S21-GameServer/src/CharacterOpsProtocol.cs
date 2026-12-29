using System.Buffers.Binary;
using System.Text;

namespace MuServer.GameServer;

/// <summary>
/// Slice-3 续：角色操作族（0xF3 子码 01/02/03）的三个 CG ↔ DG 链路。
///
/// <para><b>取证（2026-09-16/17，IDA MCP 反编译 + 逐字节解包）</b></para>
///
/// <para>帧族总览（客户端帧恒为 <c>C1 &lt;size&gt; F3 &lt;sub&gt; …</c>）：</para>
/// <code>
/// sub 0x01 建角  CGCharacterCreateRecv  sub_14041DCA0 → sub_140347C40 回程
/// sub 0x02 删角  CGCharacterDeleteRecv  sub_14041E180 → (DS CCharacterDeleteHandler)
/// sub 0x03 选角  CGCharacterInfoRecv    sub_14041E360 → sub_14034CEA0 → (DS CCharacterSelectHandler)
/// </code>
///
/// <para><b>G2DS 请求（DEVS，<c>[0]=0x38 [1..4]=总长 LE32 [5]=0xF9 [6]=sub [8]=head</c>）</b></para>
/// <code>
/// 建角 head=0x02 sub=0x00 48B:  [10..11]=会话 [12..22]=账号11B [23]=0
///                              [24..31]=句柄 [32..39]=角色名8B [40..41]=回显u16
///                              [42]=0 [43]=职业码(type)
/// 删角 head=0x03 sub=0x00 56B:  [10..11]=会话 [12..22]=账号11B [23]=0
///                              [24..31]=句柄 [32..39]=角色名8B [40..41]=回显u16
///                              [42..43]=校验结果(hi=(nameCmp!=0)+1) [44..51]=角色记录指针字段
///                              [52]=标志字节
/// 选角 head=0x04 sub=0x00 48B:  [10..11]=会话 [12..22]=账号11B [23]=0
///                              [24..31]=句柄 [32..39]=角色名8B [39..42]=名字尾4B
/// </code>
///
/// <para><b>★ 2026-09-18 订正：账号字段是 11B，不是「8B 账号 + [19..22] AccountIndex」。</b>
/// 旧读法把 <c>[19]</c> 既当账号第 8 个字节又当 i32 索引的起点，两块字段重叠自相矛盾；
/// 它之所以一直没暴露，是因为对拍夹具的账号都是 4~5 字符，<c>[19]</c> 恰好是 NUL。
/// 三处一手依据支持 11B：DS 侧 <c>CCharacterSelectHandler</c>（报文级对拍过）读
/// <c>req.AsSpan(12, 11)</c>；本仓列表链 <c>CharacterListProtocol</c> 写 11B / 读 11B；
/// 原版回程核对是 <c>j_strcmp(sess+131, reply+12)</c> 的<b>全串</b>比较。
/// 会话对象 <c>+138</c> 的真实身份（<c>memb_guid</c>？）仍未仲裁 —— 它不在 <c>[19..22]</c> 上；
/// DS 的 <c>AccountIndex</c> 是<b>数据库列</b>，与 GS 发出的字节无关。</para>
///
/// <para><b>回程（DS→GS→客户端）</b> —— 三条链全部收口（2026-09-17）</para>
/// <code>
/// 建角回程 sub_140347C40: 46B CG 帧 C1 2E A0 34
///   [4]=result(=DG回包[43])  [5..12]=DG回包[32..39](slot qword)  [13..14]=DG回包[40..41]
///   [15]=DG回包[44](slot)    [16..17]=DG回包[70..71]  [18]=type(编码后)  [19..34]=DG回包[46..61]
///   [35..42]=DG回包[62..69]  [43]=全局标志  [44]=会话+84
///   当 DG 回包[43]==1 时另调 sub_140363CA0 发 36B DS 帧（head=0xE2，账号+名+slot）。
/// 建角受理 ACK:  46B C1 2E A0 34 [4]=0（sub_14041DCA0 转发前无条件先发）
/// 删角回程 sub_1403423F0 的 case 3（**就地处理，没有单独函数**）: 5B C1 05 A0 23
///   [4] = DG回包[32]（透传 DS 的结果码）
/// 选角回程 sub_140347EB0 的 140B 链: C3 8C A0 07
///   [4..10]=会话名字串区(源自 sess+0x160/0x164/0x166) [14]=CtlCode(sess+0xCA)
///   [52..55]=cLevel+MasterLevel(sess+0xD8) …
///   **2026-09-17 订正**：早先这里标 [6..7]=MapNumber / [8]=MapDir 是**语义错标**。
///   反汇编证明 [4..9] 由 sess+0x160(1B)/+0x162(1B)/+0x166(2B)/+0x164(1B) 拼成，
///   且读取顺序非单调（162→166→164），是**串搬运**而非坐标搬运；同函数的
///   兄弟分支把它们送进 sub_1403A3870，该函数按 %s 打印 sess+0x83 的账号串。
///   → 该区是**连接身份/名字串**，MapNumber 真实来源待定。
///   详见 docs/选角回帧_140B权威布局.md。
///   （坐标/聚合字段依赖未建模的会话属性 → 留 0）
/// </code>
///
/// <para><b>DG 主分发器 <c>sub_1403423F0</c> 的 head 映射</b>（switch 打在 <c>a1+8</c>）：
/// <c>1</c>→<c>sub_1403469C0</c> 列表 · <c>2</c>→<c>sub_140347C40</c> 建角 ·
/// <c>3</c>→**就地**删角 · <c>4</c>→<c>sub_140347EB0</c> 选角。</para>
///
/// <para><b>与 DataServer 现有实装的对齐</b>：DS 侧
/// <c>CCharacterCreateHandler</c>(head 0x02, 回包 80B, <c>[43]=result [44]=slot [45]=type</c>)、
/// <c>CCharacterDeleteHandler</c>(head 0x03, 回包 40B, <c>[32]=result</c>)、
/// <c>CCharacterSelectHandler</c>(head 0x04, 回包 9152B, <c>[6356]=CtlCode [9140..9147]=CharacterIndex</c>)
/// 的 head 与本链路取证**完全一致**，故只需 GS 侧转发 + 回帧。
/// </para>
/// </summary>
internal static class CharacterOpsProtocol
{
    // ---- CG 子码（复用 GameProtocol 的常量定义处） ----
    public const byte CgSubCreate = GameProtocol.CgSubCharacterCreate; // 0x01
    public const byte CgSubDelete = GameProtocol.CgSubCharacterDelete; // 0x02
    public const byte CgSubInfo = GameProtocol.CgSubCharacterInfo;     // 0x03
    /// <summary>F3/15 —— 角色名检查（原生 <c>sub_14041E9C0</c>，仅 LoggedIn 支回 15B）。</summary>
    public const byte CgSubNameCheck = 0x15;
    /// <summary>F3/31 —— ClientSecurityBreach 上报（原生 <c>sub_14041EDA0</c>，只写日志不回帧）。</summary>
    public const byte CgSubSecurityBreach = 0x31;

    /// <summary>
    /// F3/26 —— BattleCore 公告配置查询（原生 <c>sub_14041EC20</c>，jpt_14041995A case <c>0x26</c>）。
    /// <para><b>门</b>：<c>*(int*)(sess+24) == 3</c>；<b>回帧</b> 8B <c>C1 08 A0 40</c> +
    /// <c>i32(dword_1444D42AC)</c> = Common.dat <c>BattleCoreNotice</c>。
    /// 立即数 <c>1084229825 = 0x40A008C1</c>（一手 <c>sub_14041EC20</c>）。</para>
    /// </summary>
    public const byte CgSubBattleCoreNotice = 0x26;

    /// <summary>
    /// F3/E3 —— 主技能选择（原生 <c>sub_14041EEA0</c>，jpt_14041995A case <c>0xE3</c>）。
    /// <para><b>门</b>：<c>*(int*)(sess+24) == 3</c>；<b>请求</b> <c>[4..5]</c> = 技能号 <b>大端 u16</b>
    /// （反汇编 <c>movzx eax,[rcx+5]; movzx r11d,[rcx+4]; shl r11d,8; or r11d,eax</c>）。</para>
    /// <para><b>语义</b>：与 <c>obj+5288 MainSkillSelected</c> 相同 ⇒ 直接返回；否则过
    /// <c>sub_140464860</c>（已学技能，本仓 = <see cref="ObjectSkillList.FindSlotIndex"/>）⇒ 写
    /// <b>原值</b>到 5288 · 重算 <c>obj+4416 EnhancedSkillSpeed</c>（选 1008 号强化值 + 该技能槽 Group）·
    /// 清 5290/5292 · 写 5296 时刻 · 回 12B <c>C1 0C 55 94 &lt;physi+enh&gt; &lt;magic+enh&gt;</c>。</para>
    /// </summary>
    public const byte CgSubMainSkillSelect = 0xE3;

    /// <summary>F3/E3 的强化值选择子（反汇编 <c>mov r8d, 3F0h</c>）—— 与 <c>CheckSkillRadio</c> 的 1009 同族。</summary>
    public const int MainSkillEnhanceSelector = 1008;

    /// <summary>
    /// F3/60 —— effect 摘除态查询（原生 <c>sub_14041EE20</c>，jpt_14041995A case <c>0x60</c>）。
    /// <para><b>门</b>：<c>*(int*)(sess+24) == 3</c>；<b>回帧</b> 5B <c>C1 05 A0 51 &lt;bool&gt;</c>，
    /// bool = 「effect <see cref="EffectRemovalProbeIndex"/> 的实例槽 <c>+35</c> == 1」，
    /// 反查表哨兵（pos ≥ 0x38）也回 1（一手 <c>sub_14041EE20</c>）。</para>
    /// </summary>
    public const byte CgSubEffectRemovalState = 0x60;

    /// <summary>
    /// F3/60 的固定探针 Index = <b>292</b> —— 一手 <c>sub_14041EE20</c>：
    /// <c>n0x38 = *(u8*)(*(QWORD*)(obj+1968) + 876)</c>，而反查表是 <b>3B/项</b> ⇒ <c>876 / 3 = 292</c>。
    /// <para>Effect.txt 该行 = <c>"Switch Mode"</c>（Group 284 / Item 7621 / Save 1 / Type 1 / Flag 0）。</para>
    /// </summary>
    public const int EffectRemovalProbeIndex = 292;
    /// <summary>F3/E6 —— 语言 / 欢迎文案下标（原生 <c>sub_14041EFD0</c>，无回帧）。</summary>
    public const byte CgSubLanguageSelect = 0xE6;
    public const int CgLanguageIndexOffset = 4;
    public const byte CgLanguageIndexMax = 9;

    /// <summary>
    /// F3/16 —— 角色改名（原生 <c>sub_14041EA60</c>，jpt_14041995A case 22）。
    /// <para><b>门</b>：<c>*(int*)(sess+24) == 2</c>（<see cref="SessionState.LoggedIn"/>）。</para>
    /// <para><b>客户端帧</b>：两个 <b>10B</b> 名字槽 —— <c>[4..13]</c> 与 <c>[14..23]</c>
    /// （反编译里是 QWORD+WORD 两段拷贝，末尾由服务端补 NUL ⇒ 名字上限 10 字节，
    /// 与 MU 角色名上限一致；11B 是 DEVS 线上槽宽，不是客户端槽宽）。</para>
    /// </summary>
    public const byte CgSubRename = 0x16;

    /// <summary>
    /// F3/30 —— 游戏选项（快捷键/窗口）存档（原生 <c>sub_14041EC70</c>，case 48）。
    /// <para><b>门</b>：<c>*(int*)(sess+24) == 3</c>（<see cref="SessionState.InGame"/>）。</para>
    /// <para><b>客户端帧</b>：<c>[4..23]</c> = 20B SkillKey、<c>[24..29]</c> = 六字节选项、
    /// <c>[30..33]</c> = QWERLevel（dword，客户端小端）。截断帧按 0 补，不拒收（原生直读栈缓冲）。</para>
    /// </summary>
    public const byte CgSubOptionSave = 0x30;

    /// <summary>
    /// 原生 <c>sub_14041EFD0</c>：<c>i = *(int*)(pkt+4)</c>，
    /// 门 = <c>i &lt;= 9 &amp;&amp; dword_14421A198[46*i] &lt;= 9 &amp;&amp;
    /// LOBYTE(dword_14421A198[46*i+17]) != 0</c>，通过写 <c>sess+3776 = i</c>，否则写 0。
    /// <para>★ <b>本仓只复刻第一道门</b>：<c>dword_14421A198</c> 那张 46B 步长的语言表在脱壳镜像
    /// 的已初始化数据段里 <b>10 行全 0</b>（.bss 形态 / 运行期装载），而实机必然有非 0 行
    /// （否则公告取不到 "Welcome to Server"）⇒ 装载源未定位前不伪造表值。
    /// 取单字节 + <c>&lt;=9</c> 与原生读 4 字节判 <c>(unsigned)&lt;=9</c> 等价。</para>
    /// <para>该值不是死字段：<see cref="CharacterListProtocol.BuildWelcomeNotice"/> 按它取帧②文案。</para>
    /// </summary>
    public static byte ResolveLanguageIndex(ReadOnlySpan<byte> packet)
    {
        if (packet.Length <= CgLanguageIndexOffset)
        {
            return 0;
        }
        byte index = packet[CgLanguageIndexOffset];
        return index <= CgLanguageIndexMax ? index : (byte)0;
    }

    // ---- DG（DEVS）请求 ----
    public const byte DgHeadCreate = 0x02;
    public const byte DgHeadDelete = 0x03;
    public const byte DgHeadSelect = 0x04;

    /// <summary>
    /// DG 改名（head <c>0x0B</c> / sub <c>0x00</c>）—— 原生 <c>sub_14041EA60</c> 的 56B 出站帧；
    /// 消费方 = DS <c>CRenameHandler</c>（自 2026-09-14 在位），回包同 head 56B。
    /// </summary>
    public const byte DgHeadRename = 0x0B;

    /// <summary>
    /// DG 选项存档（head <c>0x33</c> / sub <c>0x00</c>）—— 原生 <c>sub_14041EC70</c> 的 80B 出站帧；
    /// 消费方 = DS <c>COptionDataSaveHandler</c>。<b>无回包</b> ⇒ 不走待答记账（否则超时会把会话踢掉）。
    /// </summary>
    public const byte DgHeadOptionSave = 0x33;

    public const byte DgSub = 0x00;

    public const int DgOffsetSession = 10;      // u16 LE
    public const int DgOffsetAccount = 12;      // 11B，NUL 终止（与列表链同宽；DS 侧按 req[12..22] 取账号）
    public const int DgOffsetHandle = 24;       // i64 LE
    public const int DgOffsetName = 32;         // 8B（角色名前 8 字节）
    public const int DgOffsetEcho = 40;         // u16 回显（建角=请求+12；删角=请求+12）
    public const int DgOffsetCreateClass = 43;  // 建角专用：职业码（请求帧 [14]）

    public const int DgCreateRequestLength = 48;
    public const int DgDeleteRequestLength = 56;
    public const int DgSelectRequestLength = 48;
    public const int DgRenameRequestLength = 56;
    public const int DgOptionSaveRequestLength = 80;

    // 改名帧（56B）：[32..41]=旧名 10B + [42]=NUL、[43..52]=新名 10B + [53]=NUL。
    // 原生用 `*(QWORD*)(pkt+4)` + `*(WORD*)(pkt+12)` 两段拼出 10B，再显式写 NUL。
    public const int DgOffsetRenameOld = 32;
    public const int DgOffsetRenameNew = 43;
    public const int DgRenameNameBytes = 10;
    public const int DgOffsetRenameResult = 54;

    // 选项存档帧（80B）：账号仍占 [12..22]，角色名在 [23..33]（原生 obj+142 的 11B 裸槽）。
    public const int DgOffsetOptionName = 23;
    public const int DgOffsetOptionSkillKey = 34;   // 20B（客户端 [4..23]）
    public const int DgOffsetOptionGameOption = 54; // 6B：GameOption/Q/W/E/ChatWindow/R
    public const int DgOptionTogglesBytes = 6;
    public const int DgOffsetOptionQwerLevel = 60;  // u32 **大端**（原生 htonl，DS 侧原样读 dword）
    public const int DgOffsetOptionChangeSkin = 64; // 1B（原生 obj+2332 的低字节）
    public const int DgOffsetOptionCharacterIndex = 72; // i64 LE（原生 obj+16）

    public const int CgOptionPayloadOffset = 4;   // SkillKey 20B 起（改名/存档共用同一客户端载荷起点）
    public const int CgQwerLevelOffset = 30;
    public const int CgOptionTogglesOffset = 24;

    // ---- CG 回帧 ----
    /// <summary>建角应答/ACK：<c>C1 2E A0 34</c>（46B）。</summary>
    public const byte CgCreateMarker0 = 0xC1;
    public const byte CgCreateLen = 0x2E;
    public const byte CgCreateHead = 0xA0;
    public const byte CgCreateSub = 0x34;
    public const int CgCreateReplyLength = 46;

    /// <summary>删角应答（同一帧兼作失败前置帧）：<c>C1 05 A0 23</c>（5B，<c>[4]</c>=结果码）。</summary>
    public const byte CgDeleteMarker0 = 0xC1;
    public const byte CgDeleteLen = 0x05;
    public const byte CgDeleteHead = 0xA0;
    public const byte CgDeleteSub = 0x23;
    public const int CgDeleteShortLength = 5;

    /// <summary>选角/进图应答：<c>C3 8C A0 07</c>（140B）。</summary>
    public const byte CgSelectMarker0 = 0xC3;
    public const byte CgSelectLen = 0x8C;   // 140
    public const byte CgSelectHead = 0xA0;
    public const byte CgSelectSub = 0x07;
    public const int CgSelectReplyLength = 140;

    /// <summary>
    /// 选角回帧属性槽的 clamp 上限：<c>65000</c>（<c>0xFDE8</c> 的 u16 形态）。
    ///
    /// <para><b>2026-09-17 二次订正</b>：本常量经两轮修正，当前结论如下。</para>
    ///
    /// <para>第 1 轮曾以为"原版在值 &gt;65000 时写 -536"。第 2 轮又误把
    /// <c>140348477 mov esi, 190h</c> 当成 clamp 上限 400 —— <b>那也是错的</b>。
    /// <c>190h</c> 只出现在 <c>cmp [rdi+0B8h], si</c> / <c>jl</c>，是
    /// <b>等级阈值</b>（<c>sess+0xB8 &gt;= 400</c> 的分支判据），<b>从不写入帧</b>。</para>
    ///
    /// <para>真正写入帧的 clamp 常量是
    /// <c>140348663 mov esi, 0FDE8h</c>（= 65000），形态为
    /// <c>cmp eax, esi / mov &lt;frame&gt;, si / jg skip / mov &lt;frame&gt;, ax</c>，
    /// 即 <c>min(value, 65000)</c>，<b>溢出时帧里是 65000</b>（不是 400、不是 -536）。
    /// 施加在帧 <c>[28..51]</c> / <c>[62..63]</c> 等属性槽上。
    /// 浮点路（<c>sess+0xFC/0x108</c> 等）的比较对象是运行时配置
    /// <c>cs:dword_14083FA00</c>，超限同样写 <c>si</c>(65000)。</para>
    ///
    /// <para><b>2026-09-17 第三次确认（生产侧）</b>：加点回帧 <c>sub_140324AC0</c> /
    /// 属性计算器 <c>sub_1404018B0</c> 的原始反汇编给出 byte-exact 形态：
    /// <code>
    /// mov  dword [var_170], 0FE2710C1h   ; 头 C1 10 27 FE
    /// cmp  r8d, 0FDE8h
    /// jle  short loc_140404BC1
    /// mov  byte [var_170+4], 0FDh        ; 溢出 ⇒ 高字节 0xFD
    /// mov  cl, 0E8h                      ;        低字节 0xE8
    /// jmp  short loc_140404BD0           ; ⇒ u16 0xFDE8 = 65000
    /// loc_140404BC1:
    /// movzx ecx, r8w / movzx eax, r8w / shr ax, 8
    /// mov  byte [var_170+4], al          ; 正常 ⇒ 高字节
    /// loc_140404BD0:
    /// mov  byte [var_170+5], cl          ; 低字节
    /// </code>
    /// → <b>u16 在帧里逐字节写、高字节在前</b>；溢出写 <b>65000</b>（不是 400、不是 -536）。
    /// <para><b>★ 2026-09-17 范围订正</b>：下面这条「高字节在前」**只适用于 <c>sub_1404018B0</c> 的 <c>C1 10 27 FE</c>（16B）帧**，**不可外推**！140B 选角帧与 52B 帧都是 <c>mov word ptr [...], ax</c> = 16 位存储 = **小端**（<c>14034866a</c> / <c>14041e78c</c>）。重写版曾把本结论误推到 140B 帧，已订正 —— 见 GS 总账第十一节。</para>
    /// 且判据是 <b>32 位和</b>（<c>lea r8d,[rcx+rax] / cmp r8d,0FDE8h</c>），
    /// 浮点路（<c>0x14041E77F</c>）的比较对象 <c>cs:dword_14083FA00</c> 实读
    /// <c>00 E8 7D 47</c> = <c>65000.0f</c>。</para>
    /// </summary>
    public const ushort CgSelectOverflow = 0xFDE8;

    /// <summary>
    /// 在帧里写一个 clamp 后的 u16 —— <b>小端</b>。
    ///
    /// <para><b>★ 2026-09-17 订正</b>：此前写的是「高字节在前」，那是把
    /// <c>sub_1404018B0</c> 的 <c>C1 10 27 FE</c>（16B 帧，逐字节写、高字节在前）
    /// 的结论**误推到了本帧**。本帧的原始反汇编是 16 位存储：
    /// <code>
    /// 140348668  cmp eax, esi
    /// 14034866a  mov word ptr [rsp+1240h+var_11CC+8], si   ; ← 16 位存储 = 小端
    /// 14034866f  jg  short loc_140348676
    /// 140348671  mov word ptr [rsp+1240h+var_11CC+8], ax
    /// </code>
    /// 且 <c>var_11CC = var_11E0 + 20</c>（帧基址 = <c>var_11E0</c>）⇒ <c>+8</c> 即帧 <c>[28]</c>。
    /// 同一形态在 <c>[30]/[32]/[34]</c> 上重复（源依次为 <c>sess+0xE8/EC/F0/F4</c>）。
    /// <b>52B 帧（<c>C1 34 A0 11</c>）同为小端</b>（<c>14041e78c mov [rbp+var_3A], ax</c>）。</para>
    /// </summary>
    private static void WriteClampedU16(Span<byte> frame, int offset, int value)
    {
        ushort v = CharacterAttributes.Clamp(value);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.Slice(offset, 2), v);
    }

    // ---- 结果码 ----
    /// <summary>建角结果码：1 成功。</summary>
    public const byte CgCreateResultOk = 1;

    /// <summary>删角失败前置帧的结果码：0 一般失败。</summary>
    public const byte CgDeleteResultFail = 0;

    /// <summary>删角失败前置帧的结果码：2 名字校验失败。</summary>
    public const byte CgDeleteResultBadName = 2;

    // ---- 客户端请求布局 ----
    public const int CgOffsetName = 4;   // 角色名起始（建角/删角/选角一致）
    public const int CgOffsetClass = 14; // 建角专用：职业码

    /// <summary>客户端操作请求解码结果。</summary>
    public readonly record struct ClientOp(byte Sub, string Name, byte ClassCode);

    /// <summary>
    /// 解码 <c>C1 &lt;size&gt; F3 01/02/03 …</c> 客户端帧。
    /// 原版三个 handler 都从 <c>a1+4</c> 取名字（8B）、建角另从 <c>a1+14</c> 取职业码。
    /// 名字块按 NUL 终止读取。
    /// </summary>
    public static bool TryParseClientOp(ReadOnlySpan<byte> packet, out ClientOp op)
    {
        op = default;
        if (packet.Length < 6 || packet[0] != 0xC1 || packet[2] != GameProtocol.CgCharacterFamily)
        {
            return false;
        }

        byte sub = packet[3];
        if (sub != CgSubCreate && sub != CgSubDelete && sub != CgSubInfo)
        {
            return false;
        }

        // 名字：从 [4] 起最多 11 字节，NUL 终止
        int end = CgOffsetName;
        int limit = Math.Min(packet.Length, CgOffsetName + 11);
        while (end < limit && packet[end] != 0)
        {
            end++;
        }

        byte cls = 0;
        if (sub == CgSubCreate && packet.Length > CgOffsetClass)
        {
            cls = packet[CgOffsetClass];
        }

        op = new ClientOp(sub, Encoding.ASCII.GetString(packet[CgOffsetName..end]), cls);
        return true;
    }

    // ================================================================
    //  请求构造（GS → DataServer）
    // ================================================================

    /// <summary>
    /// 建角请求（DEVS 48B，head=0x02）。
    /// 原版 <c>sub_14041DCA0</c>：<c>_80</c> 复用了发 ACK 的同一块缓冲，
    /// <c>strcpy(_80,"80")</c> 的 <c>'0'</c>(0x30) 即长度低字节 48，故是标准 LE32 长度。
    /// </summary>
    public static byte[] BuildCreateRequest(ushort session, string account, long handle, string name, byte classCode)
    {
        var body = new byte[DgCreateRequestLength - GameProtocol.DevsHeaderLength];
        WriteCommon(body, session, account, handle, name);
        body[DgOffsetEcho - GameProtocol.DevsHeaderLength] = 0; // 原版从请求 +12 抄，语义未定性（总账 §9.5.6）
        body[DgOffsetCreateClass - GameProtocol.DevsHeaderLength] = classCode;
        return GameProtocol.BuildDevsFrame(DgHeadCreate, DgSub, body);
    }

    /// <summary>删角请求（DEVS 56B，head=0x03）。</summary>
    public static byte[] BuildDeleteRequest(ushort session, string account, long handle, string name, byte echo)
    {
        var body = new byte[DgDeleteRequestLength - GameProtocol.DevsHeaderLength];
        WriteCommon(body, session, account, handle, name);
        body[DgOffsetEcho - GameProtocol.DevsHeaderLength] = echo;
        // [42..43] 原版为校验结果 (hi=(nameCmp!=0)+1)；本地部署无该全局表，按"通过"写 1
        body[(DgOffsetEcho + 2) - GameProtocol.DevsHeaderLength] = 0;
        body[(DgOffsetEcho + 3) - GameProtocol.DevsHeaderLength] = 1;
        return GameProtocol.BuildDevsFrame(DgHeadDelete, DgSub, body);
    }

    /// <summary>选角/角色信息请求（DEVS 48B，head=0x04）。</summary>
    public static byte[] BuildSelectRequest(ushort session, string account, long handle, string name)
    {
        var body = new byte[DgSelectRequestLength - GameProtocol.DevsHeaderLength];
        WriteCommon(body, session, account, handle, name);
        return GameProtocol.BuildDevsFrame(DgHeadSelect, DgSub, body);
    }

    /// <summary>
    /// 改名请求（DEVS 56B，head=0x0B）—— 一手 <c>sub_14041EA60</c> 逐字节复刻：
    /// <code>
    /// [10..11]=会话  [12..22]=账号 11B（原生 obj+131 的 QWORD+DWORD 两段）
    /// [23]=0（原生该格未写，取自栈；本仓固定 0，见类注）
    /// [24..31]=句柄 i64（原生 obj+8）
    /// [32..41]=旧名 10B + [42]=NUL      ← 客户端帧 [4..13]
    /// [43..52]=新名 10B + [53]=NUL      ← 客户端帧 [14..23]
    /// </code>
    /// <para>★ <b>2026-11-05 订正</b>：旧文档把这两格写成「11B 双名」，实际是 <b>10B + 显式 NUL</b>
    /// —— 反编译里第一段是 <c>*(QWORD*)(pkt+4)</c>（8B）+ <c>*(WORD*)(pkt+12)</c>（2B）共 10B，
    /// 第 11 字节被 <c>v8</c> 的高字节显式写 0。DS 侧 <c>CRenameHandler</c> 按 11B 槽读，读到 NUL 即止 ⇒ 两侧相容。</para>
    /// </summary>
    public static byte[] BuildRenameRequest(ushort session, string account, long handle, string oldName, string newName)
    {
        var body = new byte[DgRenameRequestLength - GameProtocol.DevsHeaderLength];
        int h = GameProtocol.DevsHeaderLength;
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(DgOffsetSession - h, 2), session);
        GameProtocol.WriteFixedString(body.AsSpan(DgOffsetAccount - h, 11), account);
        BinaryPrimitives.WriteInt64LittleEndian(body.AsSpan(DgOffsetHandle - h, 8), handle);
        GameProtocol.WriteFixedString(body.AsSpan(DgOffsetRenameOld - h, DgRenameNameBytes), oldName);
        GameProtocol.WriteFixedString(body.AsSpan(DgOffsetRenameNew - h, DgRenameNameBytes), newName);
        return GameProtocol.BuildDevsFrame(DgHeadRename, DgSub, body);
    }

    /// <summary>
    /// 选项存档请求（DEVS 80B，head=0x33）—— 一手 <c>sub_14041EC70</c>：
    /// <code>
    /// [12..22]=账号 11B   [23..33]=角色名 11B（原生 obj+142）
    /// [34..53]=SkillKey 20B ← 客户端 [4..23]
    /// [54..59]=GameOption/Q/W/E/ChatWindow/R ← 客户端 [24..29]
    /// [60..63]=htonl(QWERLevel) ← 客户端 [30..33]
    /// [64]=ChangeSkin（原生 obj+2332 低字节）  [72..79]=CharacterIndex i64（原生 obj+16）
    /// </code>
    /// <para>★ <b>字节序事实（不是笔误）</b>：原生对 QWERLevel 做 <c>htonl</c>，而原生 DS
    /// （<c>sub_140023F30</c>）把 <c>*(DWORD*)(req+60)</c> 直接当主机序绑进 SQL ⇒ 厂商这一格
    /// 在库里是字节反的。本仓两侧照抄同形（GS 发大端、DS 原样读），
    /// 见联动台账「0x33 QWERLevel 字节序」条 —— 不擅自「修好」，否则与原生对拍会不一致。</para>
    /// <para>[65..71] 原生取自栈（未初始化）；本仓固定 0。</para>
    /// </summary>
    public static byte[] BuildOptionSaveRequest(
        ushort session,
        string account,
        string character,
        ReadOnlySpan<byte> clientFrame,
        int changeSkin,
        long characterIndex)
    {
        var body = new byte[DgOptionSaveRequestLength - GameProtocol.DevsHeaderLength];
        int h = GameProtocol.DevsHeaderLength;
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(DgOffsetSession - h, 2), session);
        GameProtocol.WriteFixedString(body.AsSpan(DgOffsetAccount - h, 11), account);
        GameProtocol.WriteFixedString(body.AsSpan(DgOffsetOptionName - h, 11), character);

        // SkillKey 20B —— 客户端 [4..23]
        CopyClientBytes(clientFrame, CgOptionPayloadOffset, body, DgOffsetOptionSkillKey - h, 20);
        // 六字节选项 —— 客户端 [24..29]
        CopyClientBytes(clientFrame, CgOptionTogglesOffset, body, DgOffsetOptionGameOption - h, DgOptionTogglesBytes);
        // QWERLevel —— 客户端 [30..33] 小端读，线上写大端（原生 htonl）
        uint qwer = clientFrame.Length >= CgQwerLevelOffset + 4
            ? BinaryPrimitives.ReadUInt32LittleEndian(clientFrame.Slice(CgQwerLevelOffset, 4))
            : 0;
        BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(DgOffsetOptionQwerLevel - h, 4), qwer);
        body[DgOffsetOptionChangeSkin - h] = (byte)(changeSkin & 0xFF);
        BinaryPrimitives.WriteInt64LittleEndian(body.AsSpan(DgOffsetOptionCharacterIndex - h, 8), characterIndex);
        return GameProtocol.BuildDevsFrame(DgHeadOptionSave, DgSub, body);
    }

    private static void CopyClientBytes(ReadOnlySpan<byte> source, int offset, Span<byte> destination, int destinationOffset, int count)
    {
        if (source.Length <= offset) return;                       // 截断帧 ⇒ 余下留 0（原生直读栈缓冲）
        int available = Math.Min(count, source.Length - offset);
        source.Slice(offset, available).CopyTo(destination.Slice(destinationOffset));
    }

    private static void WriteCommon(Span<byte> body, ushort session, string account, long handle, string name)
    {
        int h = GameProtocol.DevsHeaderLength;
        BinaryPrimitives.WriteUInt16LittleEndian(body.Slice(DgOffsetSession - h, 2), session);
        GameProtocol.WriteFixedString(body.Slice(DgOffsetAccount - h, 11), account);
        BinaryPrimitives.WriteInt64LittleEndian(body.Slice(DgOffsetHandle - h, 8), handle);
        GameProtocol.WriteFixedString(body.Slice(DgOffsetName - h, 8), name);
    }

    // ================================================================
    //  回程：DG 回包 → CG 帧
    // ================================================================

    /// <summary>DG 回包身份字段（用于核对会话/账号/句柄，不符即断链）。</summary>
    public readonly record struct DgIdentity(byte Head, byte Sub, ushort Session, string Account, long Handle);

    /// <summary>从任意 DEVS 回包里抽身份字段（[10]/[12]/[24]，与原版核对点一致）。</summary>
    public static bool TryParseDgIdentity(ReadOnlySpan<byte> frame, out DgIdentity identity)
    {
        identity = default;
        if (frame.Length < 32 || frame[0] != GameProtocol.DevsMarker)
        {
            return false;
        }

        identity = new DgIdentity(
            frame[8],
            frame[6],
            BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(DgOffsetSession, 2)),
            GameProtocol.ReadFixedString(frame.Slice(DgOffsetAccount, 11)),
            BinaryPrimitives.ReadInt64LittleEndian(frame.Slice(DgOffsetHandle, 8)));
        return true;
    }

    /// <summary>
    /// 建角失败/受理 ACK：<c>C1 2E A0 34</c>，<c>[4]</c> 为结果码。
    /// 原版 <c>sub_14041DCA0</c> 在转发 DEVS 之前**无条件**先发这一帧（<c>_80[4]=0</c>）。
    /// </summary>
    public static byte[] BuildCreateAck()
    {
        var frame = new byte[CgCreateReplyLength];
        frame[0] = CgCreateMarker0;
        frame[1] = CgCreateLen;
        frame[2] = CgCreateHead;
        frame[3] = CgCreateSub;
        frame[4] = 0;
        return frame;
    }

    /// <summary>
    /// 删角失败前置帧：<c>C1 05 A0 23</c>（5B），<c>[4]</c>=结果码（0 一般 / 2 名字校验失败）。
    /// </summary>
    public static byte[] BuildDeleteShortReply(byte result)
    {
        var frame = new byte[CgDeleteShortLength];
        frame[0] = CgDeleteMarker0;
        frame[1] = CgDeleteLen;
        frame[2] = CgDeleteHead;
        frame[3] = CgDeleteSub;
        frame[4] = result;
        return frame;
    }

    /// <summary>DG 建角回包 → CG 46B 应答（<c>sub_140347C40</c> 的机械映射）。</summary>
    public static byte[] BuildCreateReply(ReadOnlySpan<byte> dgReply)
    {
        if (dgReply.Length < CgCreateReplyLength)
        {
            throw new ArgumentException("DG create reply shorter than the CG frame it feeds", nameof(dgReply));
        }

        var frame = new byte[CgCreateReplyLength];
        frame[0] = CgCreateMarker0;
        frame[1] = CgCreateLen;
        frame[2] = CgCreateHead;
        frame[3] = CgCreateSub;
        frame[4] = dgReply[43];                                     // result
        dgReply.Slice(32, 8).CopyTo(frame.AsSpan(5, 8));            // slot payload qword
        dgReply.Slice(40, 2).CopyTo(frame.AsSpan(13, 2));           // u16
        frame[15] = dgReply[44];                                    // slot
        dgReply.Slice(70, 2).CopyTo(frame.AsSpan(16, 2));
        frame[18] = EncodeCreateType(dgReply[45], dgReply[45]);     // type（原版 switch (v6 & 7) 编码）
        dgReply.Slice(46, 16).CopyTo(frame.AsSpan(19, 16));
        dgReply.Slice(62, 8).CopyTo(frame.AsSpan(35, 8));
        frame[43] = 0;                                              // 全局 dword_14089E0BC（本部署 0）
        frame[44] = 0;                                              // 会话 +84（帧计数），由 host 填
        return frame;
    }

    /// <summary>
    /// 原版 <c>v9 = v6 &amp; 0xF0 | (mapping)</c>：低 3 位 1..4 映射到 8/C/E/F，其余清 0。
    /// </summary>
    private static byte EncodeCreateType(byte raw, byte _)
    {
        byte hi = (byte)(raw & 0xF0);
        return (raw & 7) switch
        {
            1 => (byte)(hi | 0x8),
            2 => (byte)(hi | 0xC),
            3 => (byte)(hi | 0xE),
            4 => (byte)(raw | 0xF),
            _ => hi,
        };
    }

    // ================================================================
    //  删角回程（DG head 0x03 → CG 5B）
    // ================================================================

    /// <summary>
    /// 删角回程：<c>C1 05 A0 23</c>（5B），<c>[4] = DG 回包[32]</c>。
    ///
    /// <para><b>证据</b>（DG 主分发器 <c>sub_1403423F0</c> 的 <c>case 3</c>，2026-09-17）：
    /// <code>
    /// LODWORD(v358) = 597689793;            // C1 05 A0 23
    /// BYTE4(v358)  = *(_BYTE *)(v4 + 32);   // v4 = DG 回包 = a1
    /// sub_14048E280(v7, session, &amp;v358, 5); // 5 字节发给客户端
    /// </code>
    /// 写死码 <c>0</c> 与 <c>2</c>（名字校验失败）只出现在 **客户端请求** 侧的前置拒绝
    /// （<c>sub_14041E180</c>），回程一律透传 DS 的结果码 —— 即 <c>BuildDeleteShortReply</c>
    /// 同时服务两个场景。</para>
    /// </summary>
    public static byte[] BuildDeleteReply(ReadOnlySpan<byte> dgReply)
    {
        if (dgReply.Length < 33)
        {
            throw new ArgumentException("DG delete reply shorter than 33 bytes", nameof(dgReply));
        }

        return BuildDeleteShortReply(dgReply[32]);
    }

    // ================================================================
    //  选角回程（DG head 0x04 → CG 140B）
    // ================================================================

    /// <summary>
    /// 选角/进图回程：<c>C3 8C A0 07</c>（140B）。
    ///
    /// <para><b>证据</b>（<c>sub_140347EB0</c> 的原始反汇编，2286 条；
    /// 帧基 = <c>var_11E0</c> 绝对 0x60，由 <c>mov r9d,8Ch</c> +
    /// <c>lea r8,[rsp+1240h+var_11E0]</c> 双重确定）。
    /// <c>p</c> = GS 会话对象（<c>rdi</c>，入参），<c>dg</c> = DS 的 9152B 回包。</para>
    ///
    /// <para><b>2026-09-17 语义订正</b>：早先本文档把 <c>[6..7]</c> 标为
    /// <c>MapNumber</c>、<c>[8]</c> 标为 <c>MapDir</c>，并把
    /// <c>[87..90]/[99..102]</c> 标为 cLevel/MasterLevel 镜像 —— **三处均系语义错标**
    /// （偏移本身是对的）。反汇编显示：
    /// <list type="bullet">
    /// <item><c>[4..9]</c> 由 <c>sess+0x160(1B)/+0x162(1B)/+0x166(2B)/+0x164(1B)</c>
    /// 拼成，**读取顺序非单调**（162→166→164）→ 是串搬运，不是坐标搬运；
    /// 同函数兄弟分支把它们交给 <c>sub_1403A3870</c>，该函数按 <c>%s</c>
    /// 打印 <c>sess+0x83</c> 的账号串 → 该区是**连接身份/名字串**。</item>
    /// <item><c>[84..87]</c> ← <c>sess+0xBC</c>（u32 直搬）；
    /// <c>[96..99]</c> ← <c>(int)((float)sess+0x168 + (float)sess+0x100)</c>；
    /// <c>[100..103]</c> ← <c>(int)((float)sess+0x16C + (float)sess+0x10C)</c>
    /// → **浮点求和取整**，不是等级镜像。</item>
    /// <item>cLevel+MasterLevel 只在 <c>[52..55]</c> 一处（<c>sess+0xD8</c>）。</item>
    /// </list>
    /// 详见 <c>docs/选角回帧_140B权威布局.md</c>。</para>
    ///
    /// <para><b>2026-09-17 二次订正（clamp 上限）</b>：第一版文档曾把
    /// <c>esi = 0x190 = 400</c> 当作帧属性槽的 clamp 上限 —— **错**。
    /// <c>190h</c> 只出现在 <c>cmp [rdi+0B8h], si</c> / <c>jl</c>，
    /// 是<b>等级阈值</b>判据，<b>从不写入帧</b>。真正写入帧的是
    /// <c>140348663 mov esi, 0FDE8h</c>（65000），形态
    /// <c>min(value, 65000)</c>，作用在帧 <c>[28..51]</c>/<c>[62..63]</c>。</para>
    ///
    /// <para><b>MapNumber 结案</b>：GS 的 140B 回帧<b>不携带地图信息</b>。
    /// 全量伪码中检索 <c>a1+6338/6339/6340</c>（DS 回包地图字段）<b>命中 0 次</b>；
    /// GS 只读 <c>a1+9144</c>（CharacterIndex）与 <c>a1+6356</c>（CtlCode）。
    /// DS 侧写的 <c>[6338..6342]</c> 是 GS 侧未使用的协议留白。
    /// 客户端进图坐标走选角后的独立 DEVS/GS 帧。</para>
    ///
    /// <para><b>已实装（2026-09-17 下午）</b>：属性聚合槽现在由
    /// <see cref="CharacterAttributes"/> 提供（源 = DS 选角回包
    /// <c>[52]</c> 加点数、<c>[64..83]</c> 五维、<c>[84..115]</c> 派生八项）：</para>
    /// <code>
    /// [28..29] min(Str合计, 65000)   [62..63] min(Ldr合计, 65000)
    /// [30..31] min(Dex合计, 65000)   [36..37] min(Life, 65000)
    /// [32..33] min(Vit合计, 65000)   [40..41] min(Mana, 65000)
    /// [34..35] min(Ene合计, 65000)   [44..45] min(BP, 65000)
    /// [26..27] 可用加点数             [46..47] min(MaxBP, 65000)
    /// [48..49] min(Shield, 65000)    [50..51] min(MaxShield, 65000)
    /// [104..107] reply+0x64 纯搬运    [112..115] reply+0x6c 纯搬运    [56] reply+0x18cc 纯搬运（见 §十二.3）
    /// </code>
    /// <para>仍留 0 的槽：位切片区 <c>[9..13]/[15..25]</c>、聚合区高段 <c>[72..103]</c>（★ 复核：
    /// 本方法对这些下标<b>确无写点</b>，源字段仍未建模），以及
    /// <c>[116]</c>=<c>obj+0x174+obj+0x178</c>、<c>[108]</c>=<c>obj+0x144+obj+0x148</c> 两支求和的
    /// <b>第二项</b> —— ★ 2026-11-04 用「obj 写点整表抽 91 处」（总账 G-49／§五.1c）复核过：
    /// 装载器对字节 <b>376(AddShield)</b> 与 <b>328(AddBP)</b> <b>确无写点</b>（两种下标形态都扫过），
    /// 而这两格在本仓是复活支的<b>读者</b>（<c>GameServerHost.Respawn.cs</c> 里
    /// <c>Shield = MaxShield + AddShield</c> / <c>BP = MaxBP + AddBP</c>）⇒ 它们的真写者属装备聚合族（G-43），
    /// 不是装载腿漏搬。★ 订正：本段原写「帧 [36..51] 浮点求和仍留 0」已过时 ——
    /// 现在 [26]/[28..35]/[36..37]/[40..41]/[44..51]/[62] 都由下面的 clamp/求和段实写。
    /// ⚠ 帧号以反汇编校准（旧会话映射表差 16，§十.7）：<c>obj+0x140→[104]、0x170→[112]、
    /// 0x158→[56]</c>。</para>
    /// </summary>
    /// <summary>
    /// 「带伤上线」判据（一手 <c>sub_140405210</c> 行 3046..3051）——
    /// 装载进 obj+252 的 Life（f32，源 = DS <c>[84]</c>）为 <b>0.0</b> 时，原生同一段里连着写三格：
    /// <c>obj+540 (State) = 4</c>、<c>obj+562 (DieRegen) = 1</c>、<c>obj+568 (RegenTime) = GetTickCount()</c>，
    /// 即「上线即处于死亡待复活态」，直到复活支（<c>GameServerHost.Respawn.cs</c> 尾部清
    /// <c>DieRegen=0</c> + <c>State=1</c>）把它解开。
    /// </summary>
    internal static bool ArrivesDying(float loadedLife) => loadedLife == 0f;

    /// <summary>
    /// DS 选角回包 <c>[6356]</c>=CtlCode → 原生 obj 三格的派生
    /// （一手 <c>sub_140405210</c> 尾部块，伪码行 3051..3104；该函数内这<b>三格唯一的写点</b>）。
    /// <para>原生按 dword 下标写 <c>obj[129]/[130]/[131]</c> = 字节 <b>516 Authority /
    /// 520 AuthorityCode / 524 Penalty</b>（本仓名分见 <c>GameObjectProperties.cs:197-199</c>，
    /// 三者皆 <c>Kind.U32</c>，且不在 <c>GameObjectStorage.Mirrors</c> 内 ⇒ 落实体影子缓冲）。</para>
    /// <para>顺序敏感：<c>&amp;8 ⇒ Authority=2</c> 先写、<c>&amp;0x20 ⇒ 32</c> 后写 ⇒ 两位置同时为真时
    /// <b>32 覆盖 2</b>；AuthorityCode 只在 <c>(Authority &amp; 1) == 0</c> 时才动，且是 <c>|=</c>
    /// —— 原生此处对象刚被装载器清零，故等价于从 0 起算。</para>
    /// </summary>
    internal static (uint Authority, uint AuthorityCode, uint Penalty) DeriveAuthorityPenalty(byte ctlCode)
    {
        // obj[129]：1 → (&8) 2 → (&0x20) 32，逐条覆盖（不是 else-if）。
        uint authority = 1;
        if ((ctlCode & 8) != 0)
        {
            authority = 2;
        }

        if ((ctlCode & 0x20) != 0)
        {
            authority = 32;
        }

        // obj[131]：只认 bit1，置的是 4（bit2）⇒ 原生 Penalty 永远取不到 0x2 ⇒
        // GameServerHost.Chat.cs 的 `Penalty & 2` 聊天门原生不可达（不复活，见总账 §五.1b）。
        uint penalty = (ctlCode & 2) != 0 ? 4u : 0u;

        uint authorityCode = 0;
        if ((authority & 1) == 0)
        {
            if ((authority & 2) != 0)
            {
                authorityCode = 0xFFFFFFFF;      // 原生写 -1
            }
            else if ((authority & 4) == 0 && ((authority & 8) != 0 || ((authority & 0x10) == 0 && (authority & 0x20) != 0)))
            {
                authorityCode |= 0x3F;
            }
        }

        return (authority, authorityCode, penalty);
    }

    public static byte[] BuildSelectReply(ReadOnlySpan<byte> dgReply)
        => BuildSelectReplyWith(dgReply, CharacterAttributes.FromDataServerSelectReply(dgReply));

    /// <summary>
    /// ★ 同上，但**显式传入**会话属性（供自检注入会话字段，验证读取路径）。
    /// <para>存在理由：本帧有若干槽读的是<b>装载器不写</b>的会话字段
    /// （<c>+0x168/+0x16C/+0x148/+0x178</c>，写者未仲裁）。若只能走
    /// <see cref="BuildSelectReply"/>，那些槽恒为 0，**无法区分**
    /// 「读了正确的字段但字段是 0」与「读了错误的字段」——正是本轮要修的缺陷类型。</para>
    /// </summary>
    public static byte[] BuildSelectReplyWith(ReadOnlySpan<byte> dgReply, CharacterAttributes attrs)
    {
        if (dgReply.Length < 6357)
        {
            throw new ArgumentException(
                "DG select reply shorter than the fields the CG reply projects (needs >= 6357 bytes)",
                nameof(dgReply));
        }

        ArgumentNullException.ThrowIfNull(attrs);

        var frame = new byte[CgSelectReplyLength];
        frame[0] = CgSelectMarker0;
        frame[1] = CgSelectLen;
        frame[2] = CgSelectHead;
        frame[3] = CgSelectSub;

        // 由 DS 回包机械投影的字段
        // 注意：[6..7]/[8] 原是 MapNumber/MapDir 的落点，但 2026-09-17 反汇编
        // 证明那是会话名字串区（源 sess+0x160..0x166），无 DS 回包对应字段
        // → 不再凭空填 MapNumber，留 0（由会话建模补齐）。
        frame[14] = dgReply[6356];                   // CtlCode（原版取 sess+0xCA，同源）
        dgReply.Slice(46, 4).CopyTo(frame.AsSpan(52, 4));  // cLevel + MasterLevel（原版 sess+0xD8 同源）

        // ---- 属性聚合槽（原版 = min(基础 + 装备加成, 65000)，u16 **小端**） ----
        // attrs 由调用方注入（见 BuildSelectReplyWith 的说明）。

        WriteClampedU16(frame, 26, attrs.LevelUpPoints);              // 可用加点数（sess+0xBC）
        // ★ 取证档 §五.1：[28..35]/[62] = **基础单值** clamp（14034865d 只读 +0xE8，无 add）
        WriteClampedU16(frame, 28, attrs.ClampedBase(CharacterAttributes.StatStrength));
        WriteClampedU16(frame, 30, attrs.ClampedBase(CharacterAttributes.StatDexterity));
        WriteClampedU16(frame, 32, attrs.ClampedBase(CharacterAttributes.StatVitality));
        WriteClampedU16(frame, 34, attrs.ClampedBase(CharacterAttributes.StatEnergy));
        // ---- 帧 [36..37] / [40..41]：**float 槽**，源是 sess+0xFC / +0x108 ----
        // 文档取证：`1403486ae movss xmm0,[rdi+0FCh]` ⇒ [36..37] 是 **f32 读取**，不是 i32。
        // 但装载器把 reply+84（i32）**转成 f32** 后存 +0xFC（见选角回帧文档第 886 行
        // 「reply+0x54(84) 转 f32」）。⇒ 值域相同、只是容器位宽不同，
        // `Derived[0]` 在 2026-11-03 已改为 **f32 容器**（与原生 +0xFC 同宽）⇒ 帧侧照旧 `(int)` 截断。
        // 保留 Derived：它是这两个槽的**已建模**来源，且原版取整行为与 i32 容器一致。
        WriteClampedU16(frame, 36, (int)attrs.Derived[CharacterAttributes.DerivedLife]);
        WriteClampedU16(frame, 40, (int)attrs.Derived[CharacterAttributes.DerivedMana]);
        // ---- 帧 [44..51]：反汇编仲裁于 2026-09-18 订正（此前两组对调）----
        // 构建器 0x140348738 / 0x14034874a+0x140348750 / 0x14034876a / 0x140348782+0x14034877c
        // 依次写 [44]=min(sess+0x170)、[46]=min(sess+0x174+sess+0x178)、
        //        [48]=min(sess+0x140)、[50]=min(sess+0x144+sess+0x148)
        // —— **0x170 组在前、0x140 组在后**。装载器 sub_140405210 第 2783/2787/2788/2789 行给出
        // 其中四项的 DS 来源：obj+0x140←reply+100、obj+0x144←clamp(reply+104,1000)、
        // obj+0x170←reply+108、obj+0x174←reply+112。
        // 求和的第二项 obj+0x178 / obj+0x148 在装载器 sub_140405210 里**没有写点**
        // （字节偏移式与 4 字节索引式两种形态都扫过）⇒ 此处按 0 计，是登记过的假设；
        // 其真实写者未仲裁，全库按字节偏移的命中全是别的对象，不能当证据。
        WriteClampedU16(frame, 44, (int)attrs.Derived[CharacterAttributes.DerivedShield]);    // obj+0x170 ← reply+108
        WriteClampedU16(frame, 46, attrs.SessInt174 + attrs.SessInt178);                  // obj+0x174(+0x178 未建模)
        WriteClampedU16(frame, 48, (int)attrs.Derived[CharacterAttributes.DerivedBp]);         // obj+0x140 ← reply+100
        WriteClampedU16(frame, 50, attrs.SessInt144 + attrs.SessInt148);                  // obj+0x144(装载期已 clamp 1000)(+0x148 未建模)
        WriteClampedU16(frame, 62, attrs.ClampedBase(CharacterAttributes.StatLeadership));

        // ★ [120..139] = 五对 base+bonus（u32）—— 取证档 §五.3 / CharacterRecalc
        CharacterRecalc.WriteSelectBonusPairs(frame, attrs);

        // 属性聚合区的**纯搬运**槽（与 clamp/求和段不同，反编译 §十二.3 坐实）：
        //   装载器 sub_140405210: obj+0x140 ← reply+0x64、obj+0x170 ← reply+0x6c（各单条 mov）
        //   构建器 sub_140347EB0: 140348891 `mov eax,[rdi+140h]`→frame[104]、
        //                          1403488a9 `mov eax,[rdi+170h]`→frame[112]（各单条 mov，无 clamp/无 add）
        //   ⇒ 装载与写出都是逐条原样搬，首尾字节等价 → 直接裸字节搬运，不经 Derived 语义。
        //   （注：obj+0x174 不是纯搬运——它与 obj+0x178 求和后才写 frame[116]，见 §十二.6 订正。）
        dgReply.Slice(0x64, 4).CopyTo(frame.AsSpan(104, 4));
        dgReply.Slice(0x6c, 4).CopyTo(frame.AsSpan(112, 4));

        // 同族第 3 条纯搬运（单字节）：装载器 v4[86]=*(DWORD*)(a2+6348)→obj+0x158；
        // 构建器 1403487a5 `movzx eax, byte [rdi+158h]` → frame[56]（取低字节）。
        frame[56] = dgReply[0x18cc];

        // ---- 帧 [38..39] / [42..43]：**权威浮点求和**（2026-09-19 订正）----
        // 原版：`(int)(i32[sess+0x168] + f32[sess+0x100])` / `(int)(i32[sess+0x16C] + f32[sess+0x10C])`，
        // 指令见选角回帧文档 141-144 行与 `addss [rdi+100h]`。
        //
        // ★ 此前这里写的是 `Derived[0] + (Derived[1] - Derived[0])` 这类**自造近似**，
        //   代码注释也自认「本重写版没有那对浮点源字段」——**该说法已过时**：
        //   `SessInt168/SessFloat100/SessInt16C/SessFloat10C` 四个字段早已按真实位宽建好
        //   并被 `AddPointProtocol` 正确使用（见该文件 [0x10..0x13]/[0x14..0x17] 槽）。
        //   ⇒ 两个协议帧读的是**同一批会话字段**，此处对齐到权威公式，不再近似。
        //   `Derived[i] + (Derived[i+1]-Derived[i])` 恒等于 `Derived[i+1]`，是恒等退化，
        //   **不是**原版语义：它读到的是 reply+88/reply+96 的**原始 i32**，
        //   而原版读的是 `i32[0x168] + f32[0x100]` 两个**不同的会话偏移**之和。
        WriteClampedU16(frame, 38, (int)(attrs.SessInt168 + attrs.SessFloat100));
        WriteClampedU16(frame, 42, (int)(attrs.SessInt16C + attrs.SessFloat10C));

        // 早先把 cLevel/MasterLevel 镜像进 [87..102] 是误读，已移除。
        // 早先把 clamp 上限写成 0x190=400 也是误读（那是 sess+0xB8 的等级阈值），
        // 真正上限是 0xFDE8=65000。
        return frame;
    }

    /// <summary>
    /// F3/15 角色名检查回帧（15B）—— 原生 <c>sub_14041E9C0</c> 逐字：
    /// 常量 <c>614469569 = 0x24A00FC1</c> ⇒ <c>C1 0F A0 24</c>；随后
    /// 名 8B（帧 <c>[4..11]</c> 原样回显）、word（帧 <c>[12..13]</c>）、末字节 =
    /// <c>strchr(name, '_') != null</c>。仅会话状态 <c>+24 == 2</c>（LoggedIn）支发。
    /// </summary>
    public static byte[] BuildNameCheckReply(ReadOnlySpan<byte> packet)
    {
        var frame = new byte[15];
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(0, 4), 0x24A00FC1);
        if (packet.Length >= 12)
        {
            packet.Slice(4, 8).CopyTo(frame.AsSpan(4));
        }

        if (packet.Length >= 14)
        {
            packet.Slice(12, 2).CopyTo(frame.AsSpan(12));
        }

        frame[14] = (byte)(frame.AsSpan(4, 10).IndexOf((byte)'_') >= 0 ? 1 : 0);
        return frame;
    }

    /// <summary>
    /// F3/26 回帧（8B）—— 原生 <c>sub_14041EC20</c>：立即数
    /// <c>1084229825 = 0x40A008C1</c>（LE ⇒ <c>C1 08 A0 40</c>）+ <c>i32(dword_1444D42AC)</c>。
    /// <para>数据源 = Common.dat <c>[GameServerInfo] BattleCoreNotice</c>
    /// （装载器 <c>sub_14043FB70</c> 的 <c>*(a1+60860)</c>，cfg_disp <c>0xEDBC</c>）；无门、无二次加工。</para>
    /// </summary>
    public static byte[] BuildBattleCoreNoticeReply(int notice)
    {
        var frame = new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(0, 4), 0x40A008C1);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4, 4), notice);
        return frame;
    }

    /// <summary>
    /// F3/60 回帧（5B）—— 原生 <c>sub_14041EE20</c>：立即数
    /// <c>1369441729 = 0x51A005C1</c>（LE ⇒ <c>C1 05 A0 51</c>）+ 1B bool。
    /// <para>bool 的取法见 <see cref="EffectRemovalProbeIndex"/> 与
    /// <see cref="EffectInstances.IsEffectRemovalPending"/>；两处必须同源，避免把「未挂」写成 0。</para>
    /// </summary>
    public static byte[] BuildEffectRemovalStateReply(bool pending)
    {
        var frame = new byte[5];
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(0, 4), 0x51A005C1);
        frame[4] = pending ? (byte)1 : (byte)0;
        return frame;
    }

    /// <summary>
    /// F3/E3 回帧（12B）—— 原生 <c>sub_14041EEA0</c>：
    /// 立即数 <c>94550CC1 = 0x94550CC1</c>（LE ⇒ <c>C1 0C 55 94</c>）+
    /// <c>[4..7] = EnhancedSkillSpeed(4416) + PhysiSpeed(924)</c> +
    /// <c>[8..11] = EnhancedSkillSpeed + MagicSpeed(928)</c>，两格均 i32 小端直写。
    /// </summary>
    public static byte[] BuildMainSkillSelectedReply(int physiSpeed, int magicSpeed)
    {
        var frame = new byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(0, 4), 0x94550CC1);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4, 4), physiSpeed);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(8, 4), magicSpeed);
        return frame;
    }

    /// <summary>
    /// F3/16 改名回帧（25B）—— 原生 <c>sub_1403423F0</c> 的 <c>case 0xB</c>（就地构造，没有单独函数）：
    /// 常量 <c>933239233 = 0x37A019C1</c> ⇒ <c>C1 19 A0 37</c>，随后
    /// 旧名 <b>10B</b>（DG 回包 <c>[32..41]</c>）、新名 <b>10B</b>（<c>[43..52]</c>）、结果码 <c>[54]</c>。
    /// <para><b>门</b>（原生逐条）：会话槽 <c>u16(帧+10) &lt; 0x6590</c>、<c>obj+24 != 0</c>、
    /// <c>帧+12</c> 非空且 <c>strcmp(obj+131, 帧+12)==0</c>、<c>obj+8 != -1</c>、
    /// <c>u64(帧+24) == -2 || == obj+8</c>；<b>门失败 ⇒ 记日志 + CloseClient</b>，
    /// 与本仓 <c>TryResolveCharacterOpSession</c> 的账号/句柄核对同一判据。</para>
    /// </summary>
    public static byte[] BuildRenameReply(ReadOnlySpan<byte> dgReply)
    {
        var frame = new byte[25];
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(0, 4), 0x37A019C1);
        if (dgReply.Length >= DgOffsetRenameOld + DgRenameNameBytes)
        {
            dgReply.Slice(DgOffsetRenameOld, DgRenameNameBytes).CopyTo(frame.AsSpan(4));
        }

        if (dgReply.Length >= DgOffsetRenameNew + DgRenameNameBytes)
        {
            dgReply.Slice(DgOffsetRenameNew, DgRenameNameBytes).CopyTo(frame.AsSpan(14));
        }

        frame[24] = dgReply.Length > DgOffsetRenameResult ? dgReply[DgOffsetRenameResult] : (byte)0;
        return frame;
    }

    /// <summary>F3/31 ClientSecurityBreach 的 4B 大端码（原生 <c>p[7] | p[6]&lt;&lt;8 | ((p[5] | p[4]&lt;&lt;8)&lt;&lt;16)</c>）。</summary>
    public static uint ReadSecurityBreachCode(ReadOnlySpan<byte> packet) =>
        packet.Length >= 8
            ? (uint)(packet[7] | (packet[6] << 8) | ((packet[5] | (packet[4] << 8)) << 16))
            : 0;
}

