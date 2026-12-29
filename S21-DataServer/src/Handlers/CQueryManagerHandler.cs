using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// 0x28 QueryManager 名字注册表（head 级内部分支 — 2026-10-24 H3 轮按原版 case 体逐支重写回包与分支；
/// 2026-10-25 W 轮：F 轮 5 条疑留逐条取证定案 + 0x280009 漏拷修复 + 0x28/07 归位到 map B）。
///
/// <para><b>一、三张表</b>（进程内 std::map，CriticalSection 串行化；case 0x28 全族<b>零 SQL</b>）：
/// map A = <c>DAT_1400b2428</c>（value 224B=0xE0，键 = 记录 +0x34 的名字3 小写）；
/// map B = <c>DAT_1400b2438</c>（value 36B=0x24，键 = recB[0..10] 的名字1 小写）；
/// map C = <c>DAT_1400b23a8</c>（value 40B=0x28，键 = 名字1 小写）。
/// 键小写证据：a7c0 <c>ds_all_functions.c</c> L46736-46745 / b090 L47478-47486 / b2c0 L19217-19222（逐字节 tolower 后再查表）。</para>
///
/// <para><b>二、F 轮 5 条疑留 → 定案 → 依据</b></para>
///
/// <para><b>① 0x03 b710 的“寄存器丢失” → 定案：死参数，无来源可恢复。</b>
/// 原版 <c>FUN_14004b710(param_1=rcx, param_2)</c>（L47741-47782）函数体内<b>从不读 param_1</b>；
/// 它只把 rcx 原样透传给 c0d0 的首参，而 <c>FUN_14004c0d0</c> 首参（L48403 param_1）也只透传给
/// <c>FUN_14001b2c0</c> 的首参（L19172），b2c0 同样不读 —— 一路死到底。
/// 反汇编 <c>dump\DataServerU.exe</c>：调用点 0x14002DAB1 只有 <c>lea rdx,[rbp+0x2E0]</c>，
/// <b>rcx 根本没装载</b>（残留 = 上一条 send 调用的 rcx）；b710 内部 0x14004B754-0x14004B762 也没设 rcx。
/// ⇒ 该值<b>不是</b> map 基址、<b>不是</b>请求偏移、<b>不是</b>全局表，恢复它没有语义收益。
/// 真正被硬钉的是 b710 → c0d0 的另外三个实参（0x14004B754 起）：arg2 = recB 基址（名字1，map C 键）、
/// arg3 = recB+0x0B（名字3' 9B，通知载荷）、arg4 = 常量 2。原实现当时按 type=1 且载荷取 recA 发，
/// 属猜测，本轮机纠正为 <see cref="B710NotifyType"/>=2 + <see cref="B710NotifySrcOffset"/>=11。</para>
///
/// <para><b>② 0xE4 行 [224..227] → 定案：Guild 记录 <c>+0x84</c> = 公会成员等级均值；主侧生产者 = <c>GuildRegistry</c>。</b>
/// b7f0 L47942-47953：<c>lVar15 = DAT_1400b23d0 .. DAT_1400b23d8</c> 按 <c>0x6C8</c> 步长扫，
/// 命中条件 <c>*(char*)(elem+0x11) == (char)req 名字3首字节</c> 且 <c>stricmp(elem+0x11, &amp;recA[0x34])==0</c>，
/// 命中则 <c>local_48 = *(u32*)(elem+0x84)</c>（反汇编 0x14004B992-0x14004B9C9 同形）—— 是 <b>Guild 内存表</b>，不是角色表。
/// ★ <b>2026-10-31 订正（旧注判据错，本轮一手伪码推翻）</b>：旧注写「加载流程 <c>FUN_1400481E0</c> 全程不写 +0x84
/// ⇒ 原版有表也恒 0」。实情是 <c>FUN_1400481E0</c> 的 GuildMember 腿（L45232 / L45659）对每个公会收尾调
/// <c>FUN_14004A0D0</c>，而它正是 <c>+0x84</c> 的<b>唯一</b>写点：
/// <c>*(int*)(record+0x84) = (int)((double)sum / (double)count)</c>（L46492），
/// sum/count 由 L46403-46470 扫 80 个成员槽（<c>uVar7 &lt; 0x50</c>，槽首字节非 0 才计）的 <c>slot+0x10</c> 得；
/// <c>slot+0x10</c> 由 <c>FUN_140049F00</c> 累加 <c>SELECT cLevel FROM Character</c> 与
/// <c>SELECT MasterLevel FROM MasterSkillTree</c>（L46260-46300，<b>取不到行不累加</b>）
/// ⇒ <b>+0x84 = 前 80 名成员「等级 + 大师等级」之和 ÷ 成员数（向零截断）</b>。
/// 记录初始化确实归零（<c>FUN_140047EB0</c> L44960），但归零后就被上面那条腿改写；
/// 0 名成员 ⇒ <c>0.0/0.0 = NaN</c> ⇒ <c>cvttsd2si</c> 给 <c>0x8000000000000000</c> ⇒ 截断落 <b>0</b>。
/// 主侧取值路径 = <see cref="GuildExtraDword"/>（由 <see cref="LookupBrowseTailDword"/> 查），
/// 生产者 = <c>GuildRegistry</c> 装载公会表后逐公会发布（算法 = <c>GuildRegistry.ComputeAverageLevel</c>）；
/// 未装载（无库 / 装载失败）⇒ 表无项 ⇒ 确定性落 0。⚠ 该 dword 的<b>字段名语义</b>（为何浏览行要带均值）未取证，
/// 已取证的是「它是什么值、由谁写、什么时候写」。</para>
///
/// <para><b>③ 0x28000A [12..18] “反编译乱序” → 定案：现实现字节等价，映射表如下（已用反汇编钉死）；
/// 同时查出 0x280009 帧 [12..18] <b>原先整段漏写</b>（真 P1 bug），本轮机补上。</b>
/// 0x28000A（<c>FUN_14004be90</c> L48274，帧体 0x14004BFE4-0x14004C042）：
/// [10..11]=recC[32..33] · [12..19]=recC[11..18] · [19..22]=recC[18..21] · [24..31]=recC[24..31] ·
/// [32..39]=recC[0..7] · [39..42]=recC[7..10] · [44..47]=0；目的 ServerCode = recC[34..35]
/// （0x14004BFEF <c>movzx r9d,word[rsp+0x72]</c> → 0x14004C072 <c>cmp word[slot+0x6c], r9w</c>）。
/// 所谓“乱序”只是 [19]/[39] 这两个字节被<b>两次写同值</b>（recC[18]、recC[7]）—— 先 8B 再 4B，重叠位相等，
/// 故旧实现“7B+4B 分片”在字节上也等价；本轮机改成与二进制同形的 8B+4B，并把映射写成注释 + 断言。
/// 0x280009（<c>FUN_14004c0d0</c> L48403，帧体 0x14004C0F8-0x14004C170）同形：
/// [12..19]=recC[11..18] <b>旧实现整段缺失</b>（只写了 [10..11]/[19..]/[24..]/[39..]），
/// ⇒ 通知帧 payload 少了 7 字节，GS 侧会收到 [12..18] 全 0 的名字3。已补。</para>
///
/// <para><b>④ 0x30 零扩展 → 定案：零扩展，现实现正确。</b>
/// 反汇编 0x14002DF6F-0x14002DF73：<c>movzx eax, word ptr [rsi+0x2c]</c>（req[44..45]，<b>无符号</b>）
/// + <c>mov dword ptr [rbp+0x408], eax</c>（写 recA[72..75] 四字节）⇒ 高 2 字节恒 0；
/// 既不是 movsx（符号扩展）也不是字宽写。同支其余三笔对照：req[43]→recA[61]、req[46]→recA[62]、
/// req[47]→recA[84] 均为 <c>movzx + mov byte</c>（0x14002DF5B/0x14002DF65/0x14002DF79）。
/// 另：recB[32..35]（be90 0x14004BF97-0x14004BFA5）同样是 <c>movzx word→mov dword</c> 零扩展。</para>
///
/// <para><b>⑤ 满表行为 → 定案：三张表都<b>没有</b>“满表”态 —— 同键覆盖、新键追加，无拒写、无错误码。</b>
/// 原版全是 std::map 的 operator[] / _Insert 语义：map A upsert = <c>FUN_14004aa20</c>（同键走覆盖分支
/// L46972-47005，新键走 <c>FUN_14007f5fc(0x120)</c> 分配 + 插入 L47006-47022）；map B upsert =
/// <c>FUN_14004b240</c>（同键覆盖 L47585-47597，新键 L47525-47566）。唯一的“上界”是
/// <c>if (DAT_1400b2430 == 0xE38E38E38E38E3) _Xlength_error()</c>（L47012-47015）/ 
/// <c>if (DAT_1400b2440 == 0x276276276276276) _Xlength_error()</c>（L47531-47534）=
/// std::map 的 max_size 门（≈1.0e18 / 1.6e17 个节点，不可达），越过即抛 C++ 异常、与回包无关。
/// 因此 0x28/02 的“重名”是<b>业务级</b> -1（a7c0 命中就不插），不是“表满”。
/// map C 更极端：0x28 全族只读，写腿在<b>同一条分发器的 head 0x70 那一支</b>（_disp L3679-3693 →
/// <c>sub_14001B470</c>，插入前先按小写键查、命中就<b>只覆盖 40B 载荷不新增节点</b>；查找键同样先小写化，
/// <c>sub_14001B2C0</c> 与插入侧同式 ⇒ 与主侧 <c>OrdinalIgnoreCase</c> 等价）。
/// ⚠ 2026-11-02 更正：本行旧措辞是「主侧压根没有生产者 ⇒ “满”不可达」，与代码不一致 ——
/// <see cref="CLoginNotifyHandler"/> 的 0x70 支已经把<b>同一条 40B 记录</b>同时喂进
/// <see cref="ServerDirectory"/>（见 CLoginChainHandlers.cs 的 OfflineMapInsert），生产者一直在。
/// 仅伪码级（含 ds_all_functions.c + 反汇编双证），未做真机压测填充。</para>
///
/// <para><b>三、顺带定案（本机新发现，非 F 轮登记项）：0x28/07 检索的是 map B，不是 map A。</b>
/// 证据：case 7 循环体的表头 0x14002DD2B <c>mov rax,[rip+0x84706]</c> → 0x1400B2438 = map B；
/// 过滤 0x14002DD40-0x14002DD4E <c>stricmp([rbx+0x4b], [rsi+0x2b])</c> = recB[11..19]（名字3'）vs req[43..]；
/// 行体 0x14002DD52-0x14002DD81 = recB[0..10] + recB[31] + recB[32..35]（36B 记录刚好读到头，+0x63 是末字节）。
/// 旧实现按“map A + 名字2”实现（类头旧措辞“遍历 map A / stricmp(node+0x4B=recA 名字2)”），属错挂；本轮机归位。</para>
///
/// <para><b>四、回包法则</b>：帧头常量 0x002800XX → [6]=sub、[8]=0x28（回包与请求同码；两个定向通知例外：
/// 0x280009 = 64B（c0d0）、0x28000A = 48B（be90 成功支第二帧））。
/// 载荷一律绝对偏移组装，<c>SendFrameAsDevsAsync</c> 发送前仅重写 [0..9]（0x38/len/0xF9/sub/0/head/0）。
/// 原版回显洞（各 case 不写的 [23]/[43]/[52..55] 等）为未初始化栈残留 → 主侧清零 = 合规漂移（F1 判定口径）。</para>
///
/// recA 记录块布局（0xE0 = 224B，存于 map A value；块仍保留旧 0x6C8 粒度）：
///   [0x00..0x0A] 名字1（map B/C 键）· [0x0B..] 名字2（0x01 排除键）· [0x34..0x43] 名字3（map A 键）
///   · [0xBA..0xBB]/[0xBC..0xBD] u16 下/上限门（0x04 擦除门，be90 local_4e/4c）。
/// recB 记录块布局（0x24 = 36B）：[0..10] 名字1 · [11..19] 名字3'（9B，b710 匹配键、c0d0 载荷源）·
///   [20..30] 名字1 副本 · [31]=req[52] · [32..33]=u16（be90 零扩展自 req[54..55]）· [34..35]=0。
/// </summary>
internal sealed class CQueryManagerHandler : IDataHandler
{
    /// <summary>map A（DAT_1400b2428）：名字注册主表。key = 小写名字3。</summary>
    internal static readonly ConcurrentDictionary<string, byte[]> NameRegistry = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>map B（DAT_1400b2438）：占用登记表。key = 小写名字1。</summary>
    internal static readonly ConcurrentDictionary<string, byte[]> EntryRegistry = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>map C（DAT_1400b23a8）：名字1→ServerCode 目录。0x28 只读；写腿在同一条分发器的 head 0x70（<c>sub_14001B470</c>，见 CLoginChainHandlers.OfflineMapInsert）。</summary>
    internal static readonly ConcurrentDictionary<string, byte[]> ServerDirectory = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 0xE4 行尾 dword 的取值表（原版公会记录 <c>+0x84</c>，见类头 §②）。
    /// <b>生产者 = <c>GuildRegistry</c></b>：装载公会内存表后逐公会发布成员等级均值
    /// （<c>FUN_14004A0D0</c> 同式）；未装载 / 该公会不在表内 ⇒ 无项 ⇒ 取值路径确定性落 0。
    /// </summary>
    internal static readonly ConcurrentDictionary<string, uint> GuildExtraDword = new(StringComparer.OrdinalIgnoreCase);

    internal const int RecordSize = 1736;     // 保留旧存储粒度 0x6C8；recA 记录占块前 0xE0B
    internal const int RecASize = 0xE0;       // 224B map A 记录（a7c0/aa20 拷贝粒度）
    internal const int RecBSize = 36;         // map B 记录（b090/b240 拷贝粒度 0x24B）
    internal const int RecCSize = 40;         // map C 记录（b2c0 拷贝粒度 0x28B）
    internal const int PageSize = 9;          // 0x00/0x01 每页 9 条（b7f0：page*9-9 <= idx < page*9）
    internal const int BrowseRowSize = 0xE4;  // 0x00/0x01 每行 228B

    // recA 字段偏移（0xE0 记录内，2026-10-24 自 helper 拷贝式钉死）
    internal const int RA_Name1 = 0x00;       // [0..10]  名字1（11B NUL 结尾；0x04 的 map B 键源、map C 键源）
    internal const int RA_Name2 = 0x0B;       // [11..]   名字2（0x01 排除 / 0x07 旧键；stricmp 源 node+0x4B）
    internal const int RA_Name3 = 0x34;       // [52..67] 名字3（16B；map A 键，aa20 以记录 +0x34 建键）
    internal const int RA_Name3Len = 16;      // 名字3 读取上限（0x34..0x43）
    internal const int RA_GateMin = 186;      // [0xBA] u16 擦除下限门（be90 local_4e）
    internal const int RA_GateMax = 188;      // [0xBC] u16 擦除上限门（be90 local_4c）

    // recB 字段偏移（0x24 记录内）
    internal const int RB_Name1 = 0;          // [0..10] 名字1（map B/C 键）
    internal const int RB_Name3 = 11;         // [11..19] 名字3' 副本（b710 匹配键 / c0d0 载荷源）
    internal const int RB_Flag = 31;          // [31] = req[52]
    internal const int RB_Level = 32;         // [32..33] u16 零扩展自 req[54..55]

    // recC 字段偏移（0x28 记录内）
    internal const int RC_ServerCode = 34;    // [34..35] 定向发送目标 ServerCode（c0d0/be90 slot 匹配键 +0x6C）

    /// <summary>
    /// 0x03 扫尾 b710 → c0d0 的定向通知 type：原版<b>常量 2</b>
    /// （反汇编 0x14004B758 <c>mov r9d,2</c>）。0x06 支的 type 才是 2-(req[43]!=0)。
    /// </summary>
    internal const int B710NotifyType = 2;

    /// <summary>0x03 扫尾通知载荷源偏移：recB+0x0B（名字3' 9B；反汇编 0x14004B75E <c>lea r8,[rbx+0x4b]</c>）。</summary>
    internal const int B710NotifySrcOffset = RB_Name3;

    private readonly ServerLog _log;
    private readonly DataServerOptions _options;
    /// <summary>按 ServerCode 定向发送委托（原版 GS 槽表匹配；null 时跳过定向支并记日志）。</summary>
    private readonly CNotifyServerRelayHandler.SendToServerCodeDelegate? _sendToServerCode;

    public CQueryManagerHandler(ServerLog log, DataServerOptions options,
        CNotifyServerRelayHandler.SendToServerCodeDelegate? sendToServerCode = null)
    {
        _log = log;
        _options = options;
        _sendToServerCode = sendToServerCode;
    }

    public byte Head => 0x28;
    public byte? SubHead => null;   // head 级注册，内部分支（10 个 sub + default）

    public string Name => "CQueryManager(0x28)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 24) { _log.Warn($"[{Name}] too short ({req.Length} < 24)"); return; }

        byte sub = obs.SubHead ?? 0xFF;
        try
        {
            switch (sub)
            {
                case 0x00: await BrowsePageAsync(req, sub, pageOff: 44, excludeName2: false, connection, cancellationToken).ConfigureAwait(false); break;
                case 0x01: await BrowsePageAsync(req, sub, pageOff: 48, excludeName2: true, connection, cancellationToken).ConfigureAwait(false); break;
                case 0x02: await RegisterAsync(req, sub, connection, cancellationToken).ConfigureAwait(false); break;
                case 0x03: await UnregisterCharAsync(req, sub, connection, cancellationToken).ConfigureAwait(false); break;
                case 0x04: await EraseKickAsync(req, sub, connection, cancellationToken).ConfigureAwait(false); break;
                case 0x05: await UnregisterEntryAsync(req, sub, connection, cancellationToken).ConfigureAwait(false); break;
                case 0x06: await VerifyEntryAsync(req, sub, connection, cancellationToken).ConfigureAwait(false); break;
                case 0x07: await FindEntryByName3Async(req, sub, connection, cancellationToken).ConfigureAwait(false); break;
                case 0x08: await QueryEntryAsync(req, sub, connection, cancellationToken).ConfigureAwait(false); break;
                case 0x30: PatchRecord(req, sub); break;
                default:
                    _log.Warn($"[{Name}] sub=0x{sub:X2} 未在原版 case 内 → 静默（原版 default return 1）");
                    return;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] error: {ex.Message}");
        }
    }

    // ---------- 字节读取助手：req 越界按 0（原版栈残留的确定性等价） ----------

    private static byte Get(byte[] b, int i) => (uint)i < (uint)b.Length ? b[i] : (byte)0;

    private static ushort GetU16(byte[] b, int i) => (ushort)(Get(b, i) | Get(b, i + 1) << 8);

    private static uint GetU32(byte[] b, int i) =>
        Get(b, i) | (uint)Get(b, i + 1) << 8 | (uint)Get(b, i + 2) << 16 | (uint)Get(b, i + 3) << 24;

    /// <summary>定长拷贝：源越界补 0（对应原版把请求缓冲当定长结构读的语义）。</summary>
    private static void Put(byte[] dst, int dstOff, byte[] src, int srcOff, int len)
    {
        for (int i = 0; i < len; i++) dst[dstOff + i] = Get(src, srcOff + i);
    }

    /// <summary>NUL 结尾串（对应原版 strlen + GBK 文本）。</summary>
    private static string StrAt(byte[] b, int off, int maxLen) => CharacterCore.ReadStr(b, off, Math.Max(0, Math.Min(maxLen, b.Length - off)));

    /// <summary>
    /// 标准回显（case 0x28/0·2·3·5·6·7·8 公共段）：frame[10..22]=req[10..22]、[24..42]=req[24..42]；
    /// [23]/[43] 原版不写（栈残留）→ 0（合规漂移）。反汇编形：0x14002D8DB 起 movzx/movsd 逐段。
    /// ★2026-11-02 量清：单次注册的会话里原版这三处（[23]、[43]、[60..63]）也是 0
    ///   （`28-browse-one` 全帧逐字节 MATCH）；4 轮双注册老证据里的 [23]=06/[43]=05/[60..63]=01 02 06 00
    ///   是**复用发送缓冲**带出来的前序流量残值，不是记录字节的别名 ⇒ 不建模、也不收窗冒充。
    /// </summary>
    private static void EchoHeader(byte[] frame, byte[] req)
    {
        for (int i = 10; i <= 22; i++) frame[i] = Get(req, i);
        for (int i = 24; i <= 42; i++) frame[i] = Get(req, i);
    }

    // ---------- 纯函数（SelfTestBatchW 断言入口；不连 DB、不连网） ----------

    /// <summary>
    /// 0x28/02 结果码定案：命中 ⇒ -1（“重名”，业务级拒绝），未命中 ⇒ 0。
    /// 原版 case 2（_disp L2906-2966）只有这两态，**没有“表满”第三态**（见类头 §⑤）。
    /// </summary>
    internal static int RegisterResultCode(bool name3Exists) => name3Exists ? -1 : 0;

    /// <summary>
    /// map A/B/C 的 upsert 语义（类头 §⑤）：同键覆盖、新键追加、无容量上限、无“表满”错误码
    /// —— 与 std::map::operator[] 一致（aa20 L46972-47005 / b240 L47585-47597 覆盖分支）。
    /// </summary>
    internal static void Upsert(ConcurrentDictionary<string, byte[]> map, string key, byte[] value) => map[key] = value;

    /// <summary>
    /// ★2026-11-02（`28-browse-one` A/B 量出）：map A/B 的**寿命 = 写入它的那条 GS 会话**。
    ///   原版两处独立观测：① 同一会话内注册两次，第二次回 [44..47]=-1（条目在）；
    ///   ② 换一个会话浏览，上一个会话注册的条目**查不到**（原版 1 行 / 我方 2 行）。
    ///   旧实现把两张表当进程级全局，条目永不过期 ⇒ GS 重启/掉线后拿着陈旧名字判「重名」、
    ///   并让浏览页多出行 ⇒ 写入时记归属连接，连接关闭时由 <see cref="DropSession"/> 收回。
    ///   ★2026-11-02 同一口径扩到 map C：`28-notify-mapc` 量出**换会话后原版能重新插入并发出定向通知**，
    ///   而我方留着上一条会话的陈旧 ServerCode ⇒ 定向帧发不出去（原版那支 0x70 是「查找 miss 才插」，
    ///   能重插只可能是旧条目随会话一起没了）⇒ 它记的是「这个名字1 在哪个 GS 上」，那个 GS 掉线后
    ///   这条目录本身就是废的。生产者 = 分发器 head 0x70（`sub_14001B470`，见类头 §⑤更正）。
    /// </summary>
    internal static readonly ConcurrentDictionary<string, int> NameOwner = new(StringComparer.OrdinalIgnoreCase);
    internal static readonly ConcurrentDictionary<string, int> EntryOwner = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>map C 的归属表（与 <see cref="ServerDirectory"/> 成对，随 GS 会话收回）。</summary>
    internal static readonly ConcurrentDictionary<string, int> DirectoryOwner = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>带归属的 upsert：写表与记归属同序（原版没有“半条记录”这种状态）。</summary>
    internal static void UpsertOwned(ConcurrentDictionary<string, byte[]> map,
        ConcurrentDictionary<string, int> owner, string key, byte[] value, int connectionId)
    {
        map[key] = value;
        owner[key] = connectionId;
    }

    /// <summary>
    /// 带归属的**只插不改**（0x70 那一支的形状：原版分发器先 `sub_14001B2C0` 查找，命中就整段跳过，
    /// 所以同名第二会话改不了已存在的记录）；返回是否真的插入。
    /// </summary>
    internal static bool TryAddOwned(ConcurrentDictionary<string, byte[]> map,
        ConcurrentDictionary<string, int> owner, string key, byte[] value, int connectionId)
    {
        if (map.ContainsKey(key)) return false;
        map[key] = value;
        owner[key] = connectionId;
        return true;
    }

    /// <summary>带归属的擦除：与 <see cref="UpsertOwned"/> 成对，避免留下无主归属项。</summary>
    internal static bool RemoveOwned(ConcurrentDictionary<string, byte[]> map,
        ConcurrentDictionary<string, int> owner, string key)
    {
        bool removed = map.TryRemove(key, out _);
        owner.TryRemove(key, out _);
        return removed;
    }

    /// <summary>
    /// GS 连接关闭时收回它注册的名字（由 <c>ServerManager</c> 的 DelServer 出口调用）。
    /// 返回被收回的条数，仅供日志/自检断言。
    /// </summary>
    internal static int DropSession(int connectionId)
    {
        int dropped = 0;
        var tables = new (ConcurrentDictionary<string, byte[]> Map, ConcurrentDictionary<string, int> Owner)[]
        {
            (NameRegistry, NameOwner), (EntryRegistry, EntryOwner), (ServerDirectory, DirectoryOwner),
            (COfflineDataMapHandler.OfflineMap, COfflineDataMapHandler.OfflineMapOwner)
        };
        foreach ((ConcurrentDictionary<string, byte[]> map, ConcurrentDictionary<string, int> owner) in tables)
        {
            foreach (var kv in owner.ToArray())
            {
                if (kv.Value != connectionId) continue;
                if (!owner.TryRemove(kv.Key, out _)) continue;
                map.TryRemove(kv.Key, out _);
                dropped++;
            }
        }
        return dropped;
    }

    /// <summary>
    /// 0xE4 行 [224..227]（类头 §②）：按名字3 在 Guild 内存表（G_Name@+0x11）匹配取 +0x84；
    /// 表里没有这个公会 ⇒ 原版那条扫描分支整体跳过、local_48 不被赋值 ⇒ 主侧确定性落 0。
    /// </summary>
    internal static uint LookupBrowseTailDword(string name3, IReadOnlyDictionary<string, uint> guildTable)
    {
        if (guildTable.Count == 0) return 0u;
        return guildTable.TryGetValue(name3, out uint v) ? v : 0u;
    }

    /// <summary>0xE4 行 [224..227]：本进程 Guild 表视图（无生产者 ⇒ 恒 0）。</summary>
    internal static uint ResolveBrowseTailDword(byte[] recA) =>
        LookupBrowseTailDword(StrAt(recA, RA_Name3, RA_Name3Len), GuildExtraDword);

    /// <summary>
    /// 两帧（0x280009 / 0x28000A）共用的 map C 载荷块（类头 §③，反汇编 0x14004BFE4-0x14004C01C 与
    /// 0x14004C0F8-0x14004C141 完全同形）：
    ///   [10..11] = recC[32..33] · [12..19] = recC[11..18]（8B）· [19..22] = recC[18..21]（4B，[19] 与上行重叠同值）
    ///   [24..31] = recC[24..31]（8B）· [32..39] = recC[0..7]（8B）· [39..42] = recC[7..10]（4B，[39] 重叠同值）
    /// “乱序”即 [19]/[39] 被两次写同值；按二进制形状照抄（8B 后 4B），字节结果与旧“7B+4B 分片”一致。
    /// </summary>
    private static void PutDirectoryPayload(byte[] frame, byte[] recC)
    {
        Put(frame, 10, recC, 32, 2);
        Put(frame, 12, recC, 11, 8);   // 8B：[12..19]
        Put(frame, 19, recC, 18, 4);   // 4B：[19..22]（[19] 与上行同值重写）
        Put(frame, 24, recC, 24, 8);
        Put(frame, 32, recC, 0, 8);    // 8B：[32..39]
        Put(frame, 39, recC, 7, 4);    // 4B：[39..42]（[39] 与上行同值重写）
    }

    /// <summary>0x280009 定向通知帧（64B，c0d0 L48403 / 0x14004C0D0）：[44..47]=type、[48..55]=*(u64*)src+off、[56]=src[off+8]。</summary>
    internal static void BuildFrame280009(byte[] frame, byte[] recC, int notifyType, byte[] src, int srcOff)
    {
        if (frame.Length < Frame280009Size) throw new InvalidOperationException($"0x280009 帧缓冲 < {Frame280009Size}");
        PutDirectoryPayload(frame, recC);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(44), notifyType);
        Put(frame, 48, src, srcOff, 8);
        frame[56] = Get(src, srcOff + 8);
        // [57..63] 原版不写（栈残留）→ 0
    }

    /// <summary>
    /// 0x28000A 定向通知帧（48B，be90 L48274 / 0x14004BE90 第二帧）：载荷块与 0x280009 同形，
    /// [44..47]=0（0x14004C042 <c>mov dword[...+0x4c],0</c>），帧到 [47] 为止（共 0x30=48B，无 [48..56]）。
    /// </summary>
    internal static void BuildFrame28000A(byte[] frame, byte[] recC)
    {
        if (frame.Length < Frame28000ASize) throw new InvalidOperationException($"0x28000A 帧缓冲 < {Frame28000ASize}");
        PutDirectoryPayload(frame, recC);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(44), 0);
    }

    internal const int Frame280009Size = 64;
    internal const int Frame28000ASize = 48;

    /// <summary>
    /// 0x28/0x30 字段补丁（类头 §④，反汇编 0x14002DF5B-0x14002DF7D）：
    /// recA[61]=req[43] · recA[62]=req[46] · recA[72..75]=<b>u16 零扩展</b>自 req[44..45] · recA[84]=req[47]。
    /// 高位两字节恒 0 —— movzx + 4B 存，不是符号扩展也不是 2B 存。
    /// </summary>
    internal static void ApplyPatch30(byte[] recA, byte[] req)
    {
        ushort v = GetU16(req, 44);
        recA[61] = Get(req, 43);
        recA[62] = Get(req, 46);
        recA[72] = (byte)(v & 0xFF);
        recA[73] = (byte)((v >> 8) & 0xFF);
        recA[74] = 0;
        recA[75] = 0;
        recA[84] = Get(req, 47);
    }

    /// <summary>0x28/07 的 16B 行体（反汇编 0x14002DD52-0x14002DD81）：recB[0..10] + recB[31] + recB[32..35]。</summary>
    internal static byte[] BuildFindRow(byte[] recB)
    {
        var row = new byte[16];
        Array.Copy(recB, RB_Name1, row, 0, 11);   // 名字1
        row[11] = recB[RB_Flag];                  // recB[31] = req[52]
        Array.Copy(recB, RB_Level, row, 12, 4);   // recB[32..35]（u16 零扩展 + 0000）
        return row;
    }

    // ---------- sub 0x00 / 0x01：变长分页浏览（64 + 228n） ----------

    /// <summary>
    /// 原版 case 0x28/0（_disp L2829-2869）+ sub_14004B7F0（@14004b7f0，查 <b>map A</b>：0x14004B81C 后
    /// <c>mov rax,[rip+...]</c> → DAT_1400b2428）；
    /// case 0x28/1（L2870-2905）+ sub_14004BB30（@14004bb30，**只保留** `strstr(recA+0x0B, req+52)` 命中的记录
    /// —— GBK 子串包含、非“精确相等排除”；分页窗口作用于过滤后下标；表同为 map A：0x14004BB66
    /// <c>mov rax,[rip+0x668bb]</c> → DAT_1400b2428）。
    /// 恒回变长帧（**两支都回子码 0x00**，见方法内 2026-11-02 注）：[44..47]=0、[48..51]=页号（0x00 取 req[44..47]、0x01 取 req[48..51]）、
    /// [52..55]=总页数（helper 回写，空表=1）、[56..59]=本页行数、[60..63]=0（残留）、行区自 [64] 每行 0xE4=228B。
    /// </summary>
    private async Task BrowsePageAsync(byte[] req, byte sub, int pageOff, bool excludeName2, ServerConnection connection, CancellationToken ct)
    {
        int page = unchecked((int)GetU32(req, pageOff));
        // 0x01 的过滤不是“排除”：原版 sub_14004BB30 是 `if (!strstr(recA+0x0B, req+52)) 跳过`
        // ⇒ **只保留 name2 包含该子串的记录**，分页窗口作用于过滤后下标（v9）。空串 ⇒ strstr 命中全部。
        byte[] search = excludeName2 ? RawCString(req, 52) : Array.Empty<byte>();

        var rows = new List<byte[]>();
        uint filtered = 0;   // 0x00：全量下标（b7f0 uVar14）；0x01：过滤后下标（bb30 uVar13）
        // ★2026-10-25（P2-4）：原版 map A 的键在插入时已小写化（sub_14004AA20 的 tolower 循环，
        //   伪码 :70-79），std::map<string> 按键字节序遍历 ⇒ 分页序 = **小写键的 Ordinal 序**。
        //   旧实现按原始大小写键 Ordinal 排序，含大写字母的名字整体后移 ⇒ 分页内容与原版不一致。
        //   字典本身是 OrdinalIgnoreCase（键存原始大小写），故这里显式 ToLowerInvariant 后按 Ordinal 排。
        foreach (var kv in NameRegistry.ToArray().OrderBy(kv => kv.Key.ToLowerInvariant(), StringComparer.Ordinal))
        {
            byte[] rec = kv.Value;
            if (rec.Length < RecASize) continue;
            if (excludeName2 && !BrowseFilterMatches(rec, search)) continue;
            uint idx = filtered;
            filtered++;
            uint lo = unchecked((uint)(page * PageSize)) - 9u;   // page*9-9U（原版无符号比较）
            uint hi = unchecked((uint)(page * PageSize));
            if (lo <= idx && idx < hi) rows.Add(BuildBrowseRow(rec));
        }
        uint totalPages = filtered == 0 ? 1u : (filtered - 1) / (uint)PageSize + 1;

        var frame = new byte[64 + BrowseRowSize * rows.Count];
        EchoHeader(frame, req);
        if (excludeName2)
        {
            // case 0x28/1 特例回显（L2882-2884）：[24..31]=req[40..47]、[32..42]=req[23..33]
            for (int i = 24; i <= 31; i++) frame[i] = Get(req, i + 16);
            for (int i = 32; i <= 42; i++) frame[i] = Get(req, i - 9);
        }
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(48), unchecked((uint)page));
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(52), totalPages);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(56), (uint)rows.Count);
        // [44..47]=0、[60..63]=0（数组默认清零；[60..63] 原版为 _8P[60..63] 残留）
        int off = 64;
        foreach (var row in rows) { Array.Copy(row, 0, frame, off, BrowseRowSize); off += BrowseRowSize; }
        // ★2026-11-02（`28-browse-hit` A/B 量出）：两支浏览（sub 0x00 与 0x01）**都回子码 0x00**。
        //   原版 case 0 与 case 1 的回帧标签 dword 同为 2621440=0x280000（_disp L2835/L2874），
        //   而 0x02/0x03/0x05/0x06/0x08 才各自回 0x280002…0x280008。旧实现按请求子码回显 ⇒
        //   `0x28/01` 被我方回成 `0x28/01`，原版回 `0x28/00` ⇒ GS 侧按 (head,sub) 投递时这条腿根本对不上号。
        await connection.SendFrameAsDevsAsync(frame, 0x28, 0x00, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] sub={sub:X2} page={page} rows={rows.Count} total={totalPages} → {frame.Length}B");
    }

    /// <summary>
    /// 0x28/01 过滤（sub_14004BB30）：`strstr(recA+0x0B, req[52..])` —— **逐字节**子串，空串命中全部。
    /// ★2026-11-02 按 A/B 改回字节级：旧实现把两边各「GBK 解码成 string 再编码回字节」，
    ///   整字子串两条路等价，但**半个 GBK 字**（例如名字2=`魔剑…`、搜索串只给尾字节 0xA7）就不等价 ——
    ///   原版 `strstr` 照样按字节命中（实测 `build/ds-native-ab/20261102-050148_3b2501`：原版 1 行、我方 0 行），
    ///   而我方那一路会把落单的 0xA7 先解成 `?` 再编回去 ⇒ 变成搜 0x3F ⇒ 漏掉。⇒ 直接比原始字节。
    /// </summary>
    internal static bool BrowseFilterMatches(byte[] recA, byte[] needle)
        => needle.Length == 0 || RawCString(recA, RA_Name2).AsSpan().IndexOf(needle) >= 0;

    /// <summary>取 <paramref name="off"/> 起、到首个 NUL 为止的原始字节（对应 C 的 `char*` 语义）。</summary>
    internal static byte[] RawCString(byte[] b, int off)
    {
        if (off >= b.Length) return Array.Empty<byte>();
        int end = Array.IndexOf(b, (byte)0, off);
        return b.AsSpan(off, (end < 0 ? b.Length : end) - off).ToArray();
    }

    /// <summary>
    /// 0xE4 浏览行（b7f0 行构造 L47879-47989 / 反汇编 0x14004B942-0x14004B9C9 逐段对）：
    /// row[0..40]=recA[0x0B..0x33]、row[41..51]=recA[0x00..0x0A]、row[52..67]=recA[0x34..0x43]（名字3）、
    /// row[68..223]=recA[0x44..0xDF]、
    /// row[224..227]=Guild 表按 G_Name(+0x11)==名字3 命中项 +0x84（类头 §②：原版 = 前 80 名成员
    /// 「等级+大师等级」的整除均值，主侧由 GuildRegistry 装载后发布；未装载 ⇒ 0）。
    /// </summary>
    internal static byte[] BuildBrowseRow(byte[] recA)    {
        var row = new byte[BrowseRowSize];
        Array.Copy(recA, 0x0B, row, 0, 0x29);
        Array.Copy(recA, 0x00, row, 41, 0x0B);
        Array.Copy(recA, 0x34, row, 52, 0x10);
        Array.Copy(recA, 0x44, row, 68, 0x9C);
        BinaryPrimitives.WriteUInt32LittleEndian(row.AsSpan(224), ResolveBrowseTailDword(recA));
        return row;
    }

    // ---------- sub 0x02：注册名字3（48B） ----------

    /// <summary>
    /// 原版 case 0x28/2（_disp L2906-2966）：按 req[84..]（名字3）查 map A —— 命中回 [44..47]=-1；
    /// 未命中按 case 体散布式建 0xE0 记录（L2925-2948）→ sub_14004AA20（@14004aa20）upsert → [44..47]=0。
    /// 恒回 48B，**无“表满”拒绝态**（类头 §⑤）。**纯注册，不落任何库**。
    /// </summary>
    private async Task RegisterAsync(byte[] req, byte sub, ServerConnection connection, CancellationToken ct)
    {
        string name3 = CharacterCore.ReadStr(req, 84, Math.Max(0, req.Length - 84));
        var frame = new byte[48];
        EchoHeader(frame, req);
        bool exists = NameRegistry.TryGetValue(name3, out _);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(44), RegisterResultCode(exists));
        if (!exists)
        {
            var rec = new byte[RecordSize];
            BuildRecAFromReq02(req, rec);
            UpsertOwned(NameRegistry, NameOwner, name3, rec, connection.Id);   // aa20 新键插入；归属=本会话（§⑤ + 2026-11-02 寿命定案）
        }
        await connection.SendFrameAsDevsAsync(frame, 0x28, sub, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] sub={sub:X2} name3={name3} registry={NameRegistry.Count} → 48B");
    }

    /// <summary>
    /// case 0x28/2 的 recA 散布式建块（IDA L2925-2948，后写覆盖先写；源越界补 0）。
    /// ★2026-11-02（`28-browse-one` 逐字节定案）：伪码 `HIWORD(v558[3]) = *(_WORD *)(v3 + 104)`
    ///   按「块内字节 2..3」读会落到 rec[50..51]，而那里是前一条
    ///   `*(_OWORD *)((char*)&amp;v558[2] + 4) = *(_OWORD *)(v3 + 68)`（rec[36..51] ← req[68..83]）的落点，
    ///   原版实测 rec[50..51] == req[82..83]、rec[62..63] == req[104..105]
    ///   （`build/ds-native-ab/20261102-023910_b88943`：标记 req[82..83]='A','B' 与
    ///   req[104..105]='Z','[' ⇒ 行[39..40]=41 42、行[62..63]=5A 5B）
    ///   ⇒ 这条半字写入的真落点是**块尾 rec[62..63]**，不是 rec[50..51]；旧实现按伪码字面落
    ///   rec[50..51]，既写错了落点、又被自己的 OWORD 覆盖成「伪码看似自洽但两侧不同」。
    /// </summary>
    internal static void BuildRecAFromReq02(byte[] req, byte[] rec)
    {
        Put(rec, 0, req, 32, 8);       // rec[0..7]=req[32..39]
        Put(rec, 7, req, 39, 4);       // rec[7..10]=req[39..42] → rec[0..10]=名字1
        Put(rec, 11, req, 43, 16);     // rec[11..26]=req[43..58]（名字2 区）
        Put(rec, 27, req, 59, 16);     // rec[27..42]=req[59..74]
        Put(rec, 36, req, 68, 16);     // rec[36..51]=req[68..83]（覆盖 36..42）
        Put(rec, 52, req, 84, 8);      // rec[52..59]=req[84..91]（名字3[0..7]）
        rec[60] = Get(req, 92);        // 名字3[8]
        rec[61] = Get(req, 100);
        Put(rec, 62, req, 104, 2);     // rec[62..63]=req[104..105]（伪码 HIWORD(v558[3])，真落点是块尾）
        rec[64] = Get(req, 106);
        Put(rec, 68, req, 108, 4);     // rec[68..71]=req[108..111]
        Put(rec, 72, req, 102, 2);     // rec[72..73]=req[102..103]
        Put(rec, 80, req, 96, 4);      // rec[80..83]=req[96..99]
        rec[84] = Get(req, 112);
        Put(rec, 85, req, 113, 16);    // rec[85..100]=req[113..128]
        Put(rec, 101, req, 129, 16);
        Put(rec, 117, req, 145, 16);
        Put(rec, 133, req, 161, 16);
        Put(rec, 149, req, 177, 16);
        Put(rec, 165, req, 193, 16);
        Put(rec, 178, req, 206, 8);    // rec[178..185]=req[206..213]（覆盖 178..180）
        Put(rec, 186, req, 214, 4);    // rec[186..189]=req[214..217]（含 0x04 的上/下限门）
        Put(rec, 190, req, 218, 16);
        Put(rec, 206, req, 234, 16);
    }

    // ---------- sub 0x03：注销名字3（56B） ----------

    /// <summary>
    /// 原版 case 0x28/3（_disp L2967-3030）：按 req[43..]（名字3）查 map A。命中 →
    /// sub_14004AEB0（@14004aeb0，按 recA+0x34 擦除 map A 节点）→ 回 56B（[44..47]=0）→
    /// sub_14004B710（@14004b710）**遍历 map B**，recB[11..19]==名字3 者逐条 c0d0 定向通知
    /// （type <b>常量 2</b>、载荷源 recB+11、map C 键 = recB 名字1；类头 §①）；
    /// 未命中 → [44..47]=-1。两支恒回 56B，[48]=req[52]、[49..55]=0（残留）。
    /// </summary>
    private async Task UnregisterCharAsync(byte[] req, byte sub, ServerConnection connection, CancellationToken ct)
    {
        string name3 = CharacterCore.ReadStr(req, 43, Math.Max(0, req.Length - 43));
        var frame = new byte[56];
        EchoHeader(frame, req);
        frame[48] = Get(req, 52);
        byte[]? recHit = null;
        if (NameRegistry.TryGetValue(name3, out var probe) && probe is { Length: >= RecASize })
        {
            recHit = probe;
            RemoveOwned(NameRegistry, NameOwner, name3);   // sub_14004AEB0：擦除键 = 命中记录的 recA[0x34]（同名）
        }
        if (recHit == null)
        {
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(44), -1);
        }
        await connection.SendFrameAsDevsAsync(frame, 0x28, sub, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] sub={sub:X2} name3={name3} removed={recHit != null} → 56B");

        if (recHit == null) return;

        // sub_14004B710 扫尾（反汇编 0x14004B710-0x14004B762）：
        //   map B 全表，stricmp(recB+0x0B, 名字3) != 0 跳过；命中 → c0d0(arg2=recB 名字1 键, arg3=recB+0x0B, arg4=2)。
        // ★2026-10-25（P2-4）：map B 键同样小写化（sub_14004B710/b530 同款 tolower），
        //   遍历序 = 小写键 std::map 序 ⇒ ToLowerInvariant + Ordinal。
        foreach (var kv in EntryRegistry.ToArray().OrderBy(kv => kv.Key.ToLowerInvariant(), StringComparer.Ordinal))
        {
            byte[] recB = kv.Value;
            if (recB.Length < RecBSize) continue;
            string bName3 = StrAt(recB, RB_Name3, 9);
            if (!string.Equals(bName3, name3, StringComparison.OrdinalIgnoreCase)) continue;
            await NotifyViaDirectoryAsync(kv.Key, B710NotifyType, recB, B710NotifySrcOffset, ct).ConfigureAwait(false);
        }
    }

    // ---------- sub 0x04：擦除/踢除（48B + 条件定向 0x28000A） ----------

    /// <summary>
    /// 原版 case 0x28/4 → sub_14004BE90（@14004be90，整函数即本 sub）。失败四门（任一命中 [44..47]=-1）：
    /// ① map A 无 req[43..]（名字3）；② map B 已有 req[32..]（名字1）；
    /// ③ recA[186..187]!=0 且 req[54..55]&lt;下限；④ recA[188..189]!=0 且 上限&lt;req[54..55]。
    /// 通过 → 建 36B map B 记录（recB[0..10]=req[32..42]、[11..19]=recA 名字3[0..8]、[20..30]=recA 名字1、
    /// [31]=req[52]、[32..33]=req[54..55] 零扩展）经 sub_14004B240（@14004b240）upsert → 回 48B 0x00280004（[44..47]=0）；
    /// 随后 map C 查 recA 名字1 → 命中则向 ServerCode=recC[34..35] 的 GS 发 48B 0x0028000A 第二帧
    /// （帧体映射见类头 §③ / <see cref="BuildFrame28000A"/>）。
    /// </summary>
    private async Task EraseKickAsync(byte[] req, byte sub, ServerConnection connection, CancellationToken ct)
    {
        string nameA = CharacterCore.ReadStr(req, 43, Math.Max(0, req.Length - 43));   // map A 键（名字3）
        string nameB = CharacterCore.ReadStr(req, 32, Math.Max(0, req.Length - 32));   // map B 键（名字1）
        ushort lvl = GetU16(req, 54);

        var frame = new byte[48];
        EchoHeader(frame, req);
        byte[]? recHit = null;
        if (NameRegistry.TryGetValue(nameA, out var probe) && probe is { Length: >= RecASize })
        {
            ushort gateMin = GetU16(probe, RA_GateMin);
            ushort gateMax = GetU16(probe, RA_GateMax);
            if (!EntryRegistry.ContainsKey(nameB) &&
                !(gateMin != 0 && lvl < gateMin) &&
                !(gateMax != 0 && gateMax < lvl))
            {
                recHit = probe;
            }
        }
        if (recHit == null) BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(44), -1);
        if (recHit != null)
        {
            // 成功支：先建 recB upsert 进 map B（b240 键 = recB[0..] = req[32..42]），再回帧（同原版序）
            byte[] recA = recHit;
            var recB = new byte[RecBSize];
            Put(recB, 0, req, 32, 8);        // recB[0..7]=req[32..39]
            Put(recB, 8, req, 40, 3);        // recB[8..10]=req[40..42] → 名字1'
            recB[11] = recA[52];             // recB[11..19]=recA 名字3[0..8]（b710 的 stricmp 匹配键）
            Put(recB, 12, recA, 53, 8);
            Put(recB, 20, recA, 0, 11);      // recB[20..30]=recA 名字1
            recB[31] = Get(req, 52);
            Put(recB, 32, req, 54, 2);       // recB[32..33]=req[54..55]；[34..35]=0（零扩展，be90 0x14004BF97）
            UpsertOwned(EntryRegistry, EntryOwner, nameB, recB, connection.Id);
        }
        await connection.SendFrameAsDevsAsync(frame, 0x28, sub, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] sub={sub:X2} nameA={nameA} nameB={nameB} ok={recHit != null} → 48B");
        if (recHit == null) return;

        // 第二帧（0x28000A）：仅当 map C 有 recA 名字1 的目录项（原版 b2c0 命中才继续，否则静默返回）
        byte[] recAOk = recHit;
        string recName1 = StrAt(recAOk, RA_Name1, 11);
        if (!ServerDirectory.TryGetValue(recName1, out var recC) || recC.Length < RecCSize) return;
        if (_sendToServerCode is null)
        {
            _log.Warn($"[{Name}] sub={sub:X2} 定向通知委托缺失 → 跳过 0x28000A（原版 sub_14004BE90 第二帧）");
            return;
        }
        var frame2 = new byte[Frame28000ASize];
        BuildFrame28000A(frame2, recC);
        ushort serverCode = GetU16(recC, RC_ServerCode);
        bool sent = await _sendToServerCode(frame2, 0x28, 0x0A, serverCode, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] sub={sub:X2} 0x28000A → serverCode={serverCode} sent={sent}");
    }

    // ---------- sub 0x05：注销占用登记（56B） ----------

    /// <summary>
    /// 原版 case 0x28/5（_disp L3034-3060）：按 req[32..]（名字1）查 map B —— 命中 →
    /// sub_14004B530（@14004b530，**擦除** map B 节点，非更新）+ [44..47]=0；未命中 → -1。
    /// 恒回 56B，[48]=req[43]、[49..55]=0（残留）。
    /// </summary>
    private async Task UnregisterEntryAsync(byte[] req, byte sub, ServerConnection connection, CancellationToken ct)
    {
        string name1 = CharacterCore.ReadStr(req, 32, Math.Max(0, req.Length - 32));
        var frame = new byte[56];
        EchoHeader(frame, req);
        frame[48] = Get(req, 43);
        bool hit = EntryRegistry.ContainsKey(name1) && RemoveOwned(EntryRegistry, EntryOwner, name1);
        if (!hit) BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(44), -1);
        await connection.SendFrameAsDevsAsync(frame, 0x28, sub, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] sub={sub:X2} name1={name1} removed={hit} → 56B");
    }

    // ---------- sub 0x06：占用校验（72B + 条件定向 64B 0x280009） ----------

    /// <summary>
    /// 原版 case 0x28/6（_disp L3061-3102 / 反汇编 0x14002DC7E-0x14002DCA1）：map A（键 req[44..]，名字3）与
    /// map B（键 req[53..]，名字1）双命中后：
    /// map C（键 req[53..]）命中 → [44..47]=0 + sub_14004C0D0（@14004c0d0）按 ServerCode 定向 64B 0x00280009
    /// （type = 2-(req[43]!=0)，即 req[43]==0→2 否则 1；反汇编 0x14002DC87 <c>neg al; sbb r9d,r9d; add r9d,2</c>）；
    /// map C 未命中 → [44..47]=1 + sub_14004B530 擦除 map B 该条；任一表未命中 → [44..47]=-1。
    /// 三支恒回 72B：[48]=req[43]、[52..59]=req[44..51]、[60]=req[52]、[61..67]=req[53..59]、[68..71]=req[60..63]。
    /// </summary>
    private async Task VerifyEntryAsync(byte[] req, byte sub, ServerConnection connection, CancellationToken ct)
    {
        string nameA = CharacterCore.ReadStr(req, 44, Math.Max(0, req.Length - 44));   // map A 键（名字3）
        string name1 = CharacterCore.ReadStr(req, 53, Math.Max(0, req.Length - 53));   // map B/C 键（名字1）

        var frame = new byte[72];
        EchoHeader(frame, req);
        frame[48] = Get(req, 43);
        Put(frame, 52, req, 44, 8);
        frame[60] = Get(req, 52);
        Put(frame, 61, req, 53, 7);      // [61..67]=req[53..59]（[68] 被下行覆盖）
        Put(frame, 68, req, 60, 4);      // [68..71]=req[60..63]

        bool both = NameRegistry.TryGetValue(nameA, out var _) &&
                    EntryRegistry.TryGetValue(name1, out var _);
        if (!both)
        {
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(44), -1);
        }
        else if (ServerDirectory.TryGetValue(name1, out var recC) && recC is { Length: >= RecCSize })
        {
            // [44..47]=0 + c0d0 定向通知
        }
        else
        {
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(44), 1);
            RemoveOwned(EntryRegistry, EntryOwner, name1);   // sub_14004B530：擦除键 = 命中 recB[0..]（同名）
        }
        await connection.SendFrameAsDevsAsync(frame, 0x28, sub, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] sub={sub:X2} nameA={nameA} name1={name1} → 72B result={BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(44))}");

        if (BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(44)) == 0)
        {
            int notifyType = Get(req, 43) != 0 ? 1 : 2;   // 2 - (req[43] != 0)
            await NotifyViaDirectoryAsync(name1, notifyType, src: req, srcOff: 44, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 原版 sub_14004C0D0（@14004c0d0）：按名字查 map C（FUN_14001B2C0）→ 64B 0x00280009 帧发给
    /// ServerCode = recC[34..35] 的 GS；map C 无此名 → 原版静默返回（不发送）。
    /// 帧布局见类头 §③ / <see cref="BuildFrame280009"/>（**旧实现漏写 [12..19]，已修**）。
    /// </summary>
    private async Task NotifyViaDirectoryAsync(string name1, int notifyType, byte[] src, int srcOff, CancellationToken ct)
    {
        if (!ServerDirectory.TryGetValue(name1, out var recC) || recC.Length < RecCSize) return;
        if (_sendToServerCode is null)
        {
            _log.Warn($"[{Name}] 定向通知委托缺失 → 跳过 0x280009（原版 sub_14004C0D0）");
            return;
        }
        var frame = new byte[Frame280009Size];
        BuildFrame280009(frame, recC, notifyType, src, srcOff);
        ushort serverCode = GetU16(recC, RC_ServerCode);
        bool sent = await _sendToServerCode(frame, 0x28, 0x09, serverCode, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] 0x280009 notify name1={name1} type={notifyType} serverCode={serverCode} sent={sent}");
    }

    // ---------- sub 0x07：按 recB 名字3' 检索（变长 56 + 16n） ----------

    /// <summary>
    /// 原版 case 0x28/7（_disp L3104-3169 / 反汇编 0x14002DD2B-0x14002DE53）：CriticalSection 下遍历
    /// <b>map B</b>（0x14002DD2B → 0x1400B2438），stricmp(recB+0x4B=recB[11..19] 名字3', req[43..])==0 者
    /// 逐条出 16B 行（row[0..10]=recB[0..10] 名字1、row[11]=recB[31]、row[12..15]=recB[32..35]）。
    /// 恒回变长帧：[44..47]=0、[48..51]=命中数、[52..55]=0（栈残留）、行区自 [56]。
    /// map B 键序 = std::map&lt;string&gt; 序 → 主侧按键 Ordinal 排序近似。
    /// 注：旧实现误按 map A + 名字2 过滤（类头 §三），本轮机归位。
    /// </summary>
    private async Task FindEntryByName3Async(byte[] req, byte sub, ServerConnection connection, CancellationToken ct)
    {
        string filter = CharacterCore.ReadStr(req, 43, Math.Max(0, req.Length - 43));
        var rows = new List<byte[]>();
        // ★2026-10-25（P2-4）：map B 键同样小写化（sub_14004B710/b530 同款 tolower），
        //   遍历序 = 小写键 std::map 序 ⇒ ToLowerInvariant + Ordinal。
        foreach (var kv in EntryRegistry.ToArray().OrderBy(kv => kv.Key.ToLowerInvariant(), StringComparer.Ordinal))
        {
            byte[] rec = kv.Value;
            if (rec.Length < RecBSize) continue;
            string name3 = StrAt(rec, RB_Name3, 9);
            if (!string.Equals(name3, filter, StringComparison.OrdinalIgnoreCase)) continue;
            rows.Add(BuildFindRow(rec));
        }

        var frame = new byte[56 + 16 * rows.Count];
        EchoHeader(frame, req);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(48), rows.Count);
        // [44..47]=0、[52..55]=0
        int off = 56;
        foreach (var row in rows) { Array.Copy(row, 0, frame, off, 16); off += 16; }
        await connection.SendFrameAsDevsAsync(frame, 0x28, sub, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] sub={sub:X2} name3={filter} rows={rows.Count} → {frame.Length}B");
    }

    // ---------- sub 0x08：查占用登记（72B） ----------

    /// <summary>
    /// 原版 case 0x28/8（_disp L3170-3195）：按 req[32..]（名字1）查 map B —— 命中 → [44..47]=0 且
    /// [48..67]=recB[11..30]（20B：名字3'[0..8] + recA 名字1[0..10]，b090 记录布局）；
    /// 未命中 → [44..47]=-2。恒回 72B（修前此支越界写 frame[72] 抛异常永不回帧，P0-1）。
    /// </summary>
    private async Task QueryEntryAsync(byte[] req, byte sub, ServerConnection connection, CancellationToken ct)
    {
        string name1 = CharacterCore.ReadStr(req, 32, Math.Max(0, req.Length - 32));
        var frame = new byte[72];
        EchoHeader(frame, req);
        if (EntryRegistry.TryGetValue(name1, out var recB) && recB is { Length: >= RecBSize })
        {
            Array.Copy(recB, 11, frame, 48, 20);   // [48..67]=recB[11..30]
        }
        else
        {
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(44), -2);
        }
        await connection.SendFrameAsDevsAsync(frame, 0x28, sub, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] sub={sub:X2} name1={name1} hit={BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(44)) == 0} → 72B");
    }

    // ---------- sub 0x30：注册表补丁（无回帧） ----------

    /// <summary>
    /// 原版 case 0x28/0x30（_disp L3196-3219 / 反汇编 0x14002DF43-0x14002DF7D）：按 req[34..]（名字3）查 map A，
    /// 命中改字段后 sub_14004AA20 回写 —— **无回帧**（修前误发 48B，P2-3）。
    /// 字段写入（<see cref="ApplyPatch30"/>，全 movzx 零扩展）：
    /// recA[61]=req[43]、recA[62]=req[46]、recA[72..75]=u16(req[44..45]) 零扩展 4B 写、recA[84]=req[47]。
    /// </summary>
    private void PatchRecord(byte[] req, byte sub)
    {
        string name3 = CharacterCore.ReadStr(req, 34, Math.Max(0, req.Length - 34));
        if (!NameRegistry.TryGetValue(name3, out var recA) || recA is not { Length: >= RecASize })
        {
            _log.Info($"[{Name}] sub={sub:X2} name3={name3} 未命中 → 无回帧（原版同）");
            return;
        }
        var patched = (byte[])recA.Clone();
        ApplyPatch30(patched, req);
        Upsert(NameRegistry, name3, patched);
        _log.Info($"[{Name}] sub={sub:X2} name3={name3} patched(recA[61,62,72..75,84]) → 无回帧");
    }
}
