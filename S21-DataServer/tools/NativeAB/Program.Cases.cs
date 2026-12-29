using System.Buffers.Binary;
using System.Data.Odbc;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

internal static partial class Program
{
    /// <summary>
    /// 一条对拍例的完整判据形状。
    /// <list type="bullet">
    /// <item><description><b>回帧例</b>（<see cref="ExpectReply"/> = true，默认）：按 <see cref="Windows"/>
    /// 逐字节比较回帧的已赋值窗口，再叠加 <see cref="Contract"/> 的语义断言。</description></item>
    /// <item><description><b>零回帧例</b>（<see cref="ExpectReply"/> = false）：原版该支根本不发发送汇点
    /// （如 <c>sub_14001A750</c> 的 <c>0x4C/00</c> 十槽重排），比对对象只能是 DB 终态 ——
    /// 此时必须同时声明 <see cref="State"/>（读什么）、<see cref="Initial"/>（夹具前置态）和
    /// <see cref="Post"/>（终态断言）。缺 <see cref="Post"/> 的零回帧例是假绿：两侧都「什么都没做」也 MATCH。
    /// 这条由 <see cref="ValidateCatalog"/> 在构造目录时就拦。</description></item>
    /// <item><description><b>广播腿</b>（<see cref="RequestSub"/> 非空）：请求子码与回帧子码<b>不同</b>的用例。
    /// 原版 0x11/01 与 0x11/03 在名次变化时发的是 <c>0x11/70</c> 通知，而不是本支的回帧 ——
    /// 此时 <see cref="Sub"/> 描述的是**要比较的那条帧**，请求自己的子码写在 <see cref="RequestSub"/>，
    /// 由 <see cref="VerifyCaseIsolation"/> 逐例校验（缺这条声明就会把「请求子码 == 回帧子码」的老不变量当成破口）。</description></item>
    /// </list>
    /// </summary>
    private sealed record NativeCase(string Id, string Label, byte Head, byte Sub, int Length,
        Func<ushort, byte[]> Request, (int Offset, int Count)[] Windows,
        Func<byte[], bool>? Contract, bool OtherPeer = false, bool Broadcast = false,
        Func<NativeCase, OdbcConnection, CancellationToken, Task<object?>>? State = null,
        Func<NativeCase, object?, bool>? Initial = null,
        Func<NativeCase, string?, bool>? Post = null,
        bool ExpectReply = true, byte? RequestSub = null,
        /// <summary>
        /// 请求自己的 head 码（2026-11-02 加，配合 **跨 head 的定向腿**）：原版 `0x72` 查询命中后会向
        /// `recC[34..35]` 那个 GS 号定向一条 **head 0x73** 的 120B 帧 ⇒ 要比较的帧与请求不是同一个 head，
        /// 光有 `RequestSub` 表达不了。与 `RequestSub` 同机制：`Head`/`Sub` 描述**要比较的那条帧**，
        /// `RequestHead`/`RequestSub` 描述请求自己。未声明 ⇒ 请求头就等于 `Head`（旧行为不变）。
        /// </summary>
        byte? RequestHead = null,
        /// <summary>
        /// 要比较的那条回帧的 <c>[7]</c> 子码（2026-11-04 加，配合**公会族**）：<c>0xE0</c> 全族回帧
        /// 共用 key <c>(head 0xE0, sub 0x00)</c>，只靠 <c>[7]</c> 分子码，而子码之间还会撞长度
        /// （op49 删会与 op53 的 <c>0x35</c> 成员帧同为 34B）⇒ 光按 (head, sub, 长度) 认领仍可能拿到
        /// 前置帧留下的同长推送。声明 <c>Tag7</c> 后，认领再加一道 `[7]` 相等 ⇒ 认领唯一。
        /// 未声明 ⇒ 不比较 <c>[7]</c>（旧行为不变）。
        /// </summary>
        byte? Tag7 = null,
        /// <summary>
        /// 前置帧序列（2026-11-02 新增，为总账 §三「P1 公会缓存对拍」造的例形）：
        /// 在**被测请求之前**由同一个 GS 侧连接依次发出，回帧一律只作证据、不参与判决。
        /// `0x28` 全族零 SQL、状态只活在进程内 ⇒ 「夹具在进程启动后准备」这条老限制对它并不成立，
        /// 真正缺的是这条能改内存状态的在途帧序列 —— 有了它，被测量才第一次是**非空缓存**。
        /// </summary>
        Func<ushort, byte[][]>? Prelude = null,
        /// <summary>
        /// 前置帧的**逐帧回帧预期**（2026-11-02 加，配合 `0x28/30` 这类「无回帧的写缓存帧」）：
        /// `false` 的帧发完**不读**（不拿超时去赌会话存活），多出来的帧会被主帧读取循环当 push 记进证据、
        /// 于是「原版其实回了帧」仍然判红。长度不足或整参数为 null ⇒ 一律按有回帧处理（旧行为）。
        /// </summary>
        bool[]? PreludeReplies = null)
    {
        /// <summary>本例带 DB 终态判据（旧 <c>DatabaseState</c> 旗标的泛化：由是否声明读取器决定）。</summary>
        public bool DatabaseState => State is not null;
    }

    private static List<NativeCase> ValidateCatalog(List<NativeCase> cases)
    {
        foreach (NativeCase item in cases)
        {
            if ((item.State is null) != (item.Initial is null) || (item.State is null) != (item.Post is null))
                throw new InvalidOperationException($"{item.Id}: State/Initial/Post must be declared together.");
            if (item.ExpectReply)
            {
                if (item.Contract is null || item.Windows.Length == 0 || item.Length <= 0)
                    throw new InvalidOperationException($"{item.Id}: a reply case needs Contract, windows and reply length.");
            }
            else
            {
                if (item.Contract is not null || item.Windows.Length != 0 || item.Length != 0)
                    throw new InvalidOperationException($"{item.Id}: a zero-reply case must not declare a frame contract or windows.");
                if (item.State is null || item.Post is null || item.Initial is null)
                    throw new InvalidOperationException($"{item.Id}: a zero-reply case needs a database state assertion on both sides.");
            }
        }
        string[] duplicated = cases.GroupBy(c => c.Id, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1).Select(g => $"{g.Key}x{g.Count()}").ToArray();
        if (duplicated.Length != 0)
            throw new InvalidOperationException("Duplicate case ID in catalog: " + string.Join(',', duplicated));
        return cases;
    }

    /// <summary>
    /// 「除实测不稳定位之外整帧全覆盖」的比较窗口生成器（2026-11-01 新增）。
    /// <para>旧写法是逐段手写「已赋值窗口」，把没写到的字节一律摘出比较 ⇒ 摘多少凭注释。
    /// 现在改成默认全覆盖，排除表必须由**跨进程重复实测**支撑：同一台架、同一个原版二进制，
    /// 取 14~21 个独立进程的原始回帧字节，只有「跨进程会变」的位置才允许排除
    /// （判据见总账 §三「原版未写窗口的口径」行）。</para>
    /// </summary>
    private static (int Offset, int Count)[] CoverAll(int length, params int[] excluded)
    {
        var skip = new HashSet<int>(excluded);
        var windows = new List<(int, int)>();
        int start = -1;
        for (int i = 0; i < length; i++)
        {
            if (!skip.Contains(i)) { if (start < 0) start = i; continue; }
            if (start >= 0) { windows.Add((start, i - start)); start = -1; }
        }
        if (start >= 0) windows.Add((start, length - start));
        return windows.ToArray();
    }

    /// <summary>
    /// `0x77/08` 回帧里**不复现、不进窗口**的位置（★ 2026-11-01 用 2 行与 5 行两种数据各测一遍）：
    /// 行首 3 字节 `[21]/[53]/[85]=F9 00 00` 与 `[117]/[149]/[181]=FF FF FF`、
    /// 以及 `[115..119]/[131..135]/[147..151]/[163..167]/[179..183]` 的 0xFF 段。
    /// <para>判据的关键不是「稳定」而是「稳定得与数据无关」：把排行填到 5 行（`77-08-five`，TOP 5 打满）
    /// 之后，第 4、5 行**有真实数据**（Dave/Eve 的名字与分数逐字节相同）却仍带 `FF FF FF` 行首 ⇒
    /// 这些字节按**槽位**分布而不是按数据分布 ⇒ 是原版栈上缓冲区的残留，不是它写的内容。
    /// 抄过来等于把别人构建的栈垃圾固化进我们的实现 ⇒ 按「不立项」处理：不改码、不比较、在此登记。
    /// （对照：`[17]=0x20` 记录步长在 zero/2/5 行三种数据下都稳定 ⇒ 判定为写入并已复现，已从此表移除。）</para>
    /// </summary>
    private static readonly int[] LabyrinthResidue =
        [21, 53, 85,
         115, 116, 117, 118, 119, 131, 132, 133, 134, 135,
         147, 148, 149, 150, 151, 163, 164, 165, 166, 167, 179, 180, 181, 182, 183];

    private static List<NativeCase> CaseCatalog()
    {
        static byte[] Echo(byte head, byte sub, int length)
        { byte[] f = Frame(head, sub, length); BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(12), 0x11223344); return f; }
        var cases = new List<NativeCase>();
        cases.Add(new("17-33", "directed relay, two GS", 0x17, 0x33, 40, target =>
        {
            byte[] f = Frame(0x17, 0x33, 38);
            for (int i = 10; i < f.Length; i++) f[i] = (byte)(i + 41);
            BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(28), target); return f;
        }, [(0, 7), (8, 1), (10, 12), (28, 10)], _ => true, OtherPeer: true));
        foreach (byte op in new byte[] { 0x50, 0x51 })
        {
            byte operation = op;
            cases.Add(new($"e0-{op:x2}", "guild broadcast, two GS", 0xE0, 0, 88, _ =>
            {
                byte[] f = Frame(0xE0, 0, 88); f[7] = operation;
                BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(12), 9270027);
                Text(f, 16, "NativeAB"); Text(f, 27, "native-original-AB"); return f;
            }, CoverAll(88, 10, 11), f => f[7] == operation, OtherPeer: true, Broadcast: true));
        }
        cases.Add(new("05-00", "existing warehouse", 5, 0, 6040, _ =>
        {
            byte[] f = Frame(5, 0, 40); Text(f, 12, "DSAB27"); BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(32), 9270027); return f;
        }, [(0, 7), (8, 1), (10, 13), (24, 6014)], _ => true));
        // 0xE0/0x32（pkt[7]=50）—— 入会**成功支**（原版分发器内联 `sub_140048FF0`；四种结果都回 36B、
        //   错误支只回请求方，成功支走 20 槽广播且请求方只从广播里收那一帧）。门序：公会不存在 ⇒ 0；
        //   成员已在会 ⇒ 3；否则 `INSERT INTO GuildMember (Name,G_Name,G_Level,G_Status) VALUES (?,?,1,0)`
        //   （**G_Level=1、G_Status=0 是字面量**）⇒ 成功 1 / 失败 4。
        // ★ 关键手法（2026-11-04 两轮实测才定下来）：
        //   ① 原版与我方的公会都是**启动期一次性装载**的进程内缓存，台架两侧进程整轮只起一次、夹具逐例施加
        //      ⇒ 夹具建的公会在两侧缓存里都不存在（首跑实测两侧一致回 0）⇒ 必须用**前置帧 `0xE0/48`** 在运行期建会。
        //   ② 前置帧建会后，夹具就**不能再 INSERT 同一支公会**：首版两处并存 ⇒ 前置帧的
        //      `WZ_GuildCreate` 撞 `PK_Guild`（`sql-events.xml` 里 error 2627 明确给出 `(ABGD32)`）⇒ SP 腿失败
        //      ⇒ 两侧又一致回 0。"夹具与前置帧抢同一行"是这类"运行期改状态"例形的通用坑，不是本例的偶发。
        //   ③ 成功支的 36B 入会帧与前置帧留下的 72B/0x36/0x35 推送**同 key** `(0xE0, sub 0)` ⇒ 读取循环必须
        //      按回帧长度认领（见 RunSide 的认领条件），否则前置尾巴会冒充被测回帧。
        //   `WZ_GuildCreate(@G_Name,@G_Master)` 只 INSERT `Guild` + `GuildMember(会长, G_Level=1)`、
        //   不校验角色存在（SP 原文已读，`PST_K/PST_M` 这种不存在的角色名也能返回 0）⇒ 两支都能干净地把公会
        //   写进各自的库与各自的内存缓存 ⇒ 被测量这一支才真的走 result=1。
        //   这条例因此同时验收三件事：36B 入会应答逐字节、成功支的双侧广播（`[10]=1` 两侧同；
        //   `[11]` origin 请求方 1 / 他槽 0 是**目标相关**字节，不进逐字节判决 —— 广播例的 Contract 对
        //   main/other 是同一个谓词，写死 1 会把 other 的合法广播副本判红，两帧都按证据落盘可比）、
        //   以及 11-02 那两刀的「槽 0 专属会长 + 入会当场重查 cLevel/MasterLevel」在原版对拍下不回归。
        static byte[] GuildCreateRequest(string guild, string master)
        {
            byte[] f = Frame(0xE0, 0, 72); f[7] = 0x30;                          // op48 = 建会（pkt[7]=48）
            Text(f, 10, guild); f[10 + guild.Length] = 0;                         // G_Name ≤8 + NUL
            f[17] = 0x41; f[18] = 0x42;                                           // 名字槽尾部两个独立回显位 → 帧[37]
            Text(f, 19, master); f[19 + master.Length] = 0;                        // G_Master ≤10 + NUL
            for (int i = 27; i < 30; i++) f[i] = (byte)(0x60 + i);                // → 帧[25..28]（[26] 留给名字 NUL）
            for (int i = 30; i < 62; i++) f[i] = (byte)(0x20 + i);                // G_Mark 32B → 帧[38..69]
            f[62] = 0x91; f[63] = 0x92;                                           // → 帧[16..17]
            f[64] = GuildCreateType;                                              // G_Type → 帧[70]
            return f;
        }
        static byte[] GuildDeleteRequest(string guild)
        {
            byte[] f = Frame(0xE0, 0, 34); f[7] = 0x31;                           // op49（tag7 0x31）
            Text(f, 12, guild); f[12 + guild.Length] = 0;                          // 公会名在 **req[12]**（与 op48/50 的 [10] 不同）
            f[10] = 0x61; f[11] = 0x62;                                            // → 帧[12..13]
            f[20] = 0x63;                                                          // → 帧[22]
            for (int i = 21; i < 32; i++) f[i] = (byte)(0x70 + i);                 // → 帧[23..33]
            return f;
        }
        static byte[] GuildScoreRequest(string guild, int score)
        {
            byte[] f = Frame(0xE0, 0, 24); f[7] = 0x37;                            // op55（tag7 0x37）
            Text(f, 10, guild); f[10 + guild.Length] = 0;                           // 公会名在 req[10]
            f[18] = 0x64;                                                           // → 帧[18]（[19] 原版未赋值 ⇒ 出窗）
            BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(20), score);            // → 帧[20..23]，并写 G_Score
            return f;
        }
        static byte[] GuildNoticeRequest(string guild, string notice)
        {
            byte[] f = Frame(0xE0, 0, 79); f[7] = 0x38;                             // op56（tag7 0x38）
            Text(f, 10, guild); f[10 + guild.Length] = 0;                            // 公会名在 req[10]
            Text(f, 19, notice); f[19 + notice.Length] = 0;                          // 公告 = req[19] 起的零结尾串
            for (int i = 20 + notice.Length; i < 44; i++) f[i] = (byte)('T');        // NUL 之后的"尾巴"：
            //   ★ 这条尾巴就是本例的探针。在位件按 `ReadCStrBytes(req,19)` 取**零结尾串**写 G_Notice，
            //     而 `sub_140042ED0 case 54` 的 `SQLBindParameter` 用的是**列宽 0x3C=60 的定长绑定**
            //     （GuildFrames 头注里那句"下一轮可直接改成定长 60B"）⇒ 两种取法只有在 NUL 之后还有字节时
            //     才会露出差别。帧是纯回显（两支都一样），所以判据落在 **DB 终态** 的 G_Notice 十六进制上。
            return f;
        }

        // ---- 公会族另外四支（2026-11-04 同一条手法批量抬进来，手法与三条坑见上面 `e0-32-join` 的注释块）----
        //   `e0-30` 建会（72B）/ `e0-31` 删会（34B）/ `e0-37` 写积分（24B）/ `e0-38` 写公告（79B）。
        //   每例各用**一支自己的公会**（ABGD30/31/37/38），原因有两条：① 两侧进程整轮只起一次，公会缓存
        //   跨例存活 ⇒ 撞名会让后一例的建会前置帧收到 result=3（内存表已有）而不是 1；② `Guild.Number` 是
        //   IDENTITY，跨例累加 ⇒ 只有"第一条建会例"能钉住 Number 的绝对值，其余例只做两侧逐字节比较。
        cases.Add(new("e0-30-create", "guild create (op 0x30) with the full follow-up legs", 0xE0, 0, 72,
            _ => GuildCreateRequest(GuildCreateName, GuildCreateMaster), CoverAll(72, 71),
            f => f[7] == 0x30 && f[8] == 0xE0 && f[10] == 1
                && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(12, 4)) >= 1   // Number：>0 而不是 ==1（受目录顺序影响）
                && f[16] == 0x91 && f[17] == 0x92 && f[37] == 0x42                // 回显位（帧[16..17]←req[62..63]、[37]←req[18]）
                && f[18] == (byte)'A' && f[70] == GuildCreateType,                 // 会长名首字节、G_Type 回显
            Tag7: 0x30, State: ReadGuildState,
            Initial: (_, state) => state?.ToString()?.Contains("G=NONE", StringComparison.Ordinal) == true,
            Post: (_, json) => json is not null
                && json.Contains("G=" + GuildCreateName + "," + GuildCreateMaster + ",", StringComparison.Ordinal)
                && json.Contains("," + GuildCreateType + ",", StringComparison.Ordinal)
                && json.Contains(GuildMarkHex, StringComparison.OrdinalIgnoreCase)
                && json.Contains("M=" + GuildCreateMaster + ",1,128;", StringComparison.OrdinalIgnoreCase),
            OtherPeer: true, Broadcast: true));
        //   72B 建会帧的**唯一无写点位是 [71]**：`FUN_140043D90` 构帧末位是 `local_32`（=帧[70]，G_Type 回显），
        //   帧长 0x48=72 ⇒ [71] 落在最后一个栈槽之后 ⇒ 按结构判据出窗、我方保持 0。
        //   终态三段各自验一条 SQL 腿：`G=ABGD30,ABGD30K,0,3,…` 验 `UPDATE Guild SET G_Mark,G_Type`（G_Score 仍是 SP 默认 0），
        //   会徽 hex 验那 32B 绑定没被截断/补零，`M=ABGD30K,1,128;` 验 SP 的 `G_Level=1` 字面量 + 后续的
        //   `UPDATE GuildMember SET G_Status=128`（⇒ 11-02 那刀「槽 0 专属会长」的库里形态第一次有原厂对照）。
        cases.Add(new("e0-31-delete", "guild delete (op 0x31) of a guild created in-round", 0xE0, 0, 34,
            _ => GuildDeleteRequest(GuildDeleteName), CoverAll(34),
            //   ★ 2026-11-04 收口：末条原为 `f[23] == 'A'` —— 从别的例抄来的**笔误**。夹具把
            //   req[21..31] 写成 `0x70+i`（req[21]=0x85 … req[31]=0x8F），回帧 [23..29]=req[21..27]、
            //   [30..33]=req[28..31] ⇒ 两侧给的都是 `85 86 … 8B` / `8C … 8F`。首轮 5 例轮因此单红在
            //   `contract=false` 而 `differences` 为空、两侧 main.bin **34B 逐字节相同** ⇒ 红的是契约不是实现。
            f => f[7] == 0x31 && f[8] == 0xE0 && f[10] == 1
                && f[12] == 0x61 && f[13] == 0x62 && f[22] == 0x63
                && f[14] == (byte)'A'
                && f[23] == 0x85 && f[29] == 0x8B && f[30] == 0x8C && f[33] == 0x8F,
            Tag7: 0x31, State: ReadGuildState,
            Initial: (_, state) => state?.ToString()?.Contains("G=NONE", StringComparison.Ordinal) == true,
            Post: (_, json) => json is not null && json.Contains("G=NONE", StringComparison.Ordinal)
                && json.Contains("M=NONE", StringComparison.Ordinal),
            Prelude: _ => [GuildCreateRequest(GuildDeleteName, GuildDeleteMaster)], PreludeReplies: [true],
            OtherPeer: true, Broadcast: true));
        //   ⚠ 本例是 `Tag7` 那条认领条件的**存在理由**：删会回帧 34B 与前置帧留下的 `0x35` 成员帧
        //   （`MemberGuildSize=0x22`）同 key、同长 ⇒ 只按 (head, sub, 长度) 认领会拿到前置帧的尾巴冒充回帧（假红）。
        //   终态 `G=NONE / M=NONE` 同时验两条 DELETE：本实现按"先 GuildMember 后 Guild"删（与伪码顺序相反，
        //   有意漂移，见 CGuildE0Handler 的注）⇒ 顺序看不见，但两支都真的删掉了才可能同为 NONE。
        cases.Add(new("e0-37-score", "guild score write (op 0x37)", 0xE0, 0, 24,
            _ => GuildScoreRequest(GuildScoreName, GuildScoreValue), CoverAll(24, 19),
            f => f[7] == 0x37 && f[8] == 0xE0
                && f[10] == (byte)'A' && f[18] == 0x64
                && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(20, 4)) == GuildScoreValue,
            Tag7: 0x37, State: ReadGuildState,
            Initial: (_, state) => state?.ToString()?.Contains("G=NONE", StringComparison.Ordinal) == true,
            Post: (_, json) => json is not null
                && json.Contains("G=" + GuildScoreName + "," + GuildScoreMaster + "," + GuildScoreValue + ",", StringComparison.Ordinal),
            Prelude: _ => [GuildCreateRequest(GuildScoreName, GuildScoreMaster)], PreludeReplies: [true],
            OtherPeer: true, Broadcast: true));
        //   24B 积分帧的唯一无写点位是 **[19]**（`v146[8]=req[18]` 之后直接是 `*(DWORD*)&v146[10]=req[20]`
        //   ⇒ [19] 没有语句经手）⇒ 结构出窗。本帧**没有 result、没有 origin**（两支都广播同一份）⇒ 例形照样开广播。
        cases.Add(new("e0-38-notice", "guild notice write (op 0x38) with bytes after the NUL", 0xE0, 0, 79,
            _ => GuildNoticeRequest(GuildNoticeName, GuildNoticeText), CoverAll(79),
            f => f[7] == 0x38 && f[8] == 0xE0 && f[10] == (byte)'A'
                && f[19] == (byte)'A' && f[26] == (byte)'T' && f[27] == 0 && f[28] == (byte)'T',
            Tag7: 0x38, State: ReadGuildState,
            Initial: (_, state) => state?.ToString()?.Contains("G=NONE", StringComparison.Ordinal) == true,
            Post: (_, json) => json is not null && json.Contains(GuildNoticeHex + ",", StringComparison.OrdinalIgnoreCase),
            Prelude: _ => [GuildCreateRequest(GuildNoticeName, GuildNoticeMaster)], PreludeReplies: [true],
            OtherPeer: true, Broadcast: true));
        //   ★ 本例的 Post 是一条**判决性探针**，不是在描述我方实现：库里 `G_Notice` 的 hex 必须正好等于
        //   `ABG38NOT` 那 8 字节（`GuildNoticeHex`）⇒ "零结尾串取法"成立。若原版那侧把 NUL 之后的
        //   `'T'×` 尾巴也写进列里，原版终态就不含 `4142…54,`，本例当场判红、两侧终态都落 `outcome.json`
        //   ⇒ 由证据决定是改取法（GuildFrames 头注里那条"下一轮可直接改成定长 60B"）还是登记为接受差异。
        cases.Add(new("e0-32-join", "guild join member (op 0x32) after an in-round create", 0xE0, 0, 36, _ =>
        {
            byte[] f = Frame(0xE0, 0, 32); f[7] = 0x32;
            Text(f, 10, GuildFixtureName);                 // req[10..] = 公会名（≤8）
            f[18] = 0x5A;                                  // 只进回帧 [22]，不参与 SQL
            Text(f, 19, GuildJoinMember);                   // req[19..] = 入会成员名
            for (int i = 27; i < 32; i++) f[i] = (byte)(0x70 + i);
            return f;
        }, CoverAll(36), f => f[7] == 0x32 && f[8] == 0xE0 && f[10] == 1
                && f[22] == 0x5A && f[14] == (byte)'A' && f[23] == (byte)'A'
                && BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(34)) == 0xFFFF,
            State: ReadGuildMemberState,
            Initial: (_, state) => state?.ToString()?.Contains("|NONE|", StringComparison.Ordinal) == true,
            Post: (_, json) => json is not null && json.Contains("|" + GuildFixtureName + "|1|0|", StringComparison.Ordinal),
            Prelude: _ => [GuildCreateRequest(GuildFixtureName, GuildMasterName)],
            PreludeReplies: [true],
            OtherPeer: true, Broadcast: true));
        cases.Add(new("18-07", "WCoinP", 0x18, 7, 280, _ =>
        {
            byte[] f = Frame(0x18, 7, 276); Text(f, 12, "DSAB27");
            for (int i = 24; i < 276; i++) f[i] = (byte)i; return f;
        }, CoverAll(280), f => BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(276)) == 7654321));
        // 0x18/01 —— 三币 + 商城背包计数（原版 `sub_140014180`；此前这条 96B 帧**一支例都没有**，
        // 而它正是总账 §3.3 新登记的「采样/金样当契约」残余位 `[33..35]`/`[60..63]` 的所在帧）。
        // 结构判据（伪码以 `local_88` 为帧基址逐偏移）：写点 = [0]/[1..4]/[5]/[6..9]/[10..11]/[12..18]/
        //   [19..22]/[24..31]/**[32]**（状态）/[36..39]/[40..43]/[44..47]/[48..49]/[52..55]/[56]/
        //   [64..71]=WCoinC/[72..79]=WCoinP/[80..87]=GoblinPoint/[88..91]=count
        //   ⇒ **未写位 = [23] [33..35] [50..51] [57..63] [92..95]**（全是相邻栈槽之间的对齐填充 ⇒ 一律收窗）。
        // ⚠ `norow` 支另收 [64..91]：伪码里那四段只在「取到行」的分支赋值，失败支根本不写 ⇒ 原版那是栈残值。
        //   两支都跑 ⇒ 一次钉住「状态 [32] 由计数查询决定」（不是由取币决定）+「无行时不自动建行」。
        int[] pad1801 = { 23, 33, 34, 35, 50, 51, 57, 58, 59, 60, 61, 62, 63, 92, 93, 94, 95 };
        foreach (var (suffix, seeded) in new (string, bool)[] { ("row", true), ("norow", false) })
        {
            bool hasRow = seeded;
            cases.Add(new("18-01-" + suffix, "cash shop currencies " + suffix, 0x18, 1, 96, _ =>
            {
                byte[] f = Frame(0x18, 1, 56);
                Text(f, 12, FixtureAccount); f[12 + FixtureAccount.Length] = 0;   // 账号窗口 [12..22] 必须干净
                for (int i = 24; i < 32; i++) f[i] = (byte)(0x60 + i);
                for (int i = 32; i < 44; i++) f[i] = (byte)(0x70 + i);
                f[44] = 0x81; f[45] = 0x82;
                for (int i = 48; i < 53; i++) f[i] = (byte)(0x90 + i);
                return f;
            }, CoverAll(96, hasRow ? pad1801 : pad1801.Concat(Enumerable.Range(64, 28)).ToArray()),
                f => hasRow
                    ? f[32] == 0 && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(88)) == CoinCountFixture
                    : f[32] == 1));
        }
        // 0xE5/03 —— Gremory 领物入册（原版 `sub_140047b90`，80B）。★ 2026-11-04 新建：这条帧此前**一支例都没有**，
        // 而在位件把 `[20..23]` 硬写成 0xFF（注释「原版栈区恒定值」）—— 伪码里 `local_87` 只占 `[17]`、
        // `local_80` 起于 `[24]` ⇒ `[18..23]` 一整段无写点（与 D-10 同族）；`[10..11]` 同样不写（`local_92` 止于 [9]）。
        // ⚠ `[56..59]` **必须出窗**：原厂 SP `GremoryCaseAddItem` 的 AuthCode = `ROUND((2000000000-2)*RAND()+1,0)`
        //   ⇒ 每次调用都不同，两侧**不可能**相等，那不是缺陷而是随机值。
        //   反过来说，ItemGUID 是「从 0 起找第一个空闲号」⇒ 空库存夹具下恒 0 ⇒ 可比，且它落在 `[26]`（一字节）。
        //   ⚠ `[60..63]` 同样出窗：`local_60`(AuthCode) 止于 [59]、`local_58`(ReceiveDate) 起于 [64] ⇒ 那也是填充，
        //     首跑实测原版在那里残 `FF FF FF FF`（与我方 0 不符 ⇒ 该红是残值红，不是契约差）。
        cases.Add(new("e5-03-add", "gremory case add item", 0xE5, 3, 80, _ =>
        {
            byte[] f = Frame(0xE5, 3, 120);
            BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(12), 0x11223344);   // [12..15] 回显 dword
            Text(f, 16, FixtureAccount); f[16 + FixtureAccount.Length] = 0;      // SP @szAccount varchar(10)
            Text(f, 27, GensCharacter); f[27 + GensCharacter.Length] = 0;        // SP @szName varchar(10)
            f[40] = 2; f[41] = 7;                                                // StorageType / RewardSource
            for (int i = 43; i < 68; i++) f[i] = (byte)(0x80 + (i & 0x1F));       // ItemInfo 25B（含 >0x7F ⇒ 走绑定不走文本）
            BinaryPrimitives.WriteInt16LittleEndian(f.AsSpan(68), 517);           // ItemID
            BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(72), 3600);          // ItemPeriodicTime
            BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(88), 20261104);      // ReceiveDate
            BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(96), 20271104);      // ExpireDate
            BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(104), GremoryAccountIndex);
            BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(112), GremoryCharacterIndex);
            return f;   // [38]=转换标志 保持 0 ⇒ 不走领新序列号那条腿
        }, CoverAll(80, 10, 11, 18, 19, 20, 21, 22, 23, 56, 57, 58, 59, 60, 61, 62, 63),
            f => f[16] == 0 && f[24] == 2 && f[25] == 7 && f[26] == 0
                && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(12)) == 0x11223344
                && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(52)) == 3600));
        // 0x24 —— CSNS 查询（原版分发器 `case 0x24` **内联**，304B，head 级不分 sub；
        //   一手出处 `.ida-mcp/_disp_1400296e0.c:2521-2562`，`v558` 的元素是 16 字节 ⇒ `BYTE11(v558[2])` 落 [43]、
        //   `(char*)&v558[2]+12` 落 [44..299]）。★ 2026-11-04 新建：这一族此前**零 A/B 覆盖**，而在位件把帧尾
        //   `[300..303]` 硬写 0xFF（注释「原版此 4B 恰为 FF 栈值,照抄 golden」）。
        // 结构判据（写点逐偏移）：[0]/[1..4]/[5]/[6..9]/[10..11]/[12..19]/[19..22]/[24..31]/[32..39]/[39..42]/
        //   [43]=result/[44..299]=Data（**无行支是 `memset(…,255,0x100)` ⇒ 那 256 个 0xFF 是真写点，不是残值**）
        //   ⇒ 空档只有 `[23]` 与 `[300..303]` ⇒ 两支都收这两段；在位件的 `[300..303]` 该不该留 0xFF 由本轮样本定。
        foreach (var (suffix, seeded) in new (string, bool)[] { ("row", true), ("norow", false) })
        {
            bool hasRow = seeded;
            cases.Add(new("24-" + suffix, "csns data query " + suffix, 0x24, 0, 304, _ =>
            {
                byte[] f = Frame(0x24, 0, 48);
                f[10] = 0x71; f[11] = 0x72;
                Text(f, 12, FixtureAccount);
                for (int i = 19; i < 24; i++) f[i] = (byte)(0xC0 + i);
                for (int i = 24; i < 32; i++) f[i] = (byte)(0xD0 + i);
                Text(f, 32, SnsName); f[32 + SnsName.Length] = 0;   // 原版取 req+32 这个 C 串当查询键
                return f;
            }, CoverAll(304, 23, 300, 301, 302, 303),
                f => f[43] == (hasRow ? (byte)0 : (byte)1)));
        }
        // 0x75/11 —— 神器存档**读**腿（原版 `sub_140005780`，3768B；`SELECT * FROM AbilityEnhancementCore
        //   WHERE CharacterIndex=?` 的绑定实参就是 `req[48..55]`）。★ 2026-11-04 新建：`75-01-*` 两支是零回帧的
        //   存档腿 ⇒ 这条读回帧此前**零 A/B 覆盖**，而在位件在两处「采样当契约」：`[43]=0xF1`（注释「原版常量
        //   (golden 实证)」）与尾字节 `[3767]=0xFF`（注释「原版栈残留, golden=FF」）。
        // 结构判据（`local_ef8` 为帧基址逐偏移）：写点 = [0]/[1..4]/[5]/[6..9]/[10..11]/[12..18]/[19..22]/
        //   [24..31]/[32..38]/[39..42]/[48..55]=(ulonglong)req[10..11]/[56]=行标志/[57..3766]=blob(0xE7E=3710)
        //   ⇒ **空档 = `[23]` 与 `[43..47]`**；而 `memset(…,0xFF,3710)` 只到 `[3766]` ⇒ **`[3767]` 也在空档里**
        //   （帧长 0xEB8=3768 比"头 57 + blob 3710"多出这一位）。窗口按此收，`[43]`/`[3767]` 的实测值由本轮给出。
        foreach (var (suffix, seeded) in new (string, bool)[] { ("row", true), ("norow", false) })
        {
            bool hasBlob = seeded;
            cases.Add(new("75-11-" + suffix, "artifact storage read " + suffix, 0x75, 0x11, ArtifactReplyLen, _ =>
            {
                byte[] f = Frame(0x75, 0x11, 64);
                f[10] = 0x31; f[11] = 0x32;
                for (int i = 12; i < 24; i++) f[i] = (byte)(0xE0 + i);
                for (int i = 24; i < 44; i++) f[i] = (byte)(0x40 + i);
                BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(48), ArtifactCharacterIndex);
                return f;
            }, CoverAll(ArtifactReplyLen, 23, 43, 44, 45, 46, 47, 3767),
                f => f[56] == (hasBlob ? (byte)0 : (byte)1)
                    && (!hasBlob || (f[57] == 0x00 && f[3766] == (byte)((ArtifactBlobSize - 1) & 0xFF)))));
        }
        cases.Add(new("0c-00", "quest kill count, absent row", 0x0C, 0, 88, _ =>
        {
            byte[] f = Frame(0x0C, 0, 56); Text(f, 12, "DSAB27");
            BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(48), 9270027); return f;
        }, CoverAll(88, 23, 43), f => BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(44)) == -1));
        foreach (string variant in new[] { "rows", "five", "negative", "missing-class", "failure" })
        {
            string kind = variant;
            // ★ 排除表 = 每条记录「名字 NUL 之后那个填充字节」（`[24+32i+11]`，i=0..4）+ `[10..11]`。
            //   证据是全证据目录里的**逐进程分布**（每条 31/28 个独立原版进程）：
            //     [67]  = 0x00 ×13、0x05 ×15、0x03 ×3      （一开始就看得出来会飘）
            //     [35]  = 0x00 ×30、0x6a ×1（`missing-class`）；[99] 同形
            //     [179] = 失败支同类的填充字节（原已排除）
            //   `[35]`/`[99]` 在 30 次里都是 0 ⇒ 曾被当成「稳定 ⇒ 是字段」放进窗口，
            //   2026-11-01 全量轮第 31 次跑出一对 `0x6a` 就把 `77-08-missing-class` 判红了 ——
            //   这正是判据①要的「跨进程变」，只是样本要够大才看得见 ⇒ 五支一律排除这三个位，
            //   不再按 kind 分叉（分叉本身就是「用观测当判据」）。`[131]`/`[163]` 由 `LabyrinthResidue` 的段覆盖。
            var unstable = kind == "failure"
                ? new int[] { 10, 11, 35, 67, 99, 179 }
                : new int[] { 10, 11, 35, 67, 99 };
            var windows = CoverAll(192, unstable.Concat(LabyrinthResidue).ToArray());
            cases.Add(new("77-08-" + kind, "ranking " + kind, 0x77, 8, 192, _ =>
            {
                byte[] f = Frame(0x77, 8, 44); BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(32), 0x11223344);
                BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(36), 0); BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(40), 1); return f;
            }, windows.ToArray(), f => kind == "failure" ? f[16] == 1
                : f[16] == 0 && f[184] == (kind == "negative" ? 0xFE : 7)
                    && f[50] == (kind == "missing-class" ? 0xFF : 2)
                    && BinaryPrimitives.ReadInt64LittleEndian(f.AsSpan(40)) == 900));
        }
        foreach (int count in new[] { 0, 2, 20, -1 })
        {
            int rowCount = count;
            int rowTotal = Math.Max(count, 0);
            // 排除表 = 2026-11-01 跨进程实测（14~21 个独立原版进程）：
            //   [10..11] 与每行「名字 NUL 之后到记录尾」跨进程变 ⇒ 未初始化（`strncpy_s` 不补零）；
            //   [16..26] 在 rowCount=0/20 时稳定给 0xFF 而在 2/-1 时跨进程变 ⇒ 既不能当一致，也还没改码复现，
            //   整段先排除并挂在 §三 的待改清单里（改完就从这张表划掉）。其余一律进窗口。
            var skip = new List<int> { 10, 11 };
            for (int i = 16; i <= 26; i++) skip.Add(i);
            for (int i = 0; i < rowTotal; i++)
                for (int j = 28 + 12 * i + 2 + $"Blocked{i}".Length; j < 28 + 12 * i + 12; j++) skip.Add(j);
            var windows = CoverAll(28 + rowTotal * 12, skip.ToArray());
            cases.Add(new(count < 0 ? "e9-00-failure" : $"e9-00-{count}", "block list " + count, 0xE9, 0,
                28 + Math.Max(count, 0) * 12, _ =>
                {
                    byte[] f = Echo(0xE9, 0, 40); BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(32), 9270027); return f;
                }, windows.ToArray(), f => f[27] == Math.Max(rowCount, 0)));
        }
        foreach (string kind in new[] { "hole1", "hole2" })
            cases.Add(new("03-" + kind, "delete with slot " + kind, 3, 0, 40, _ =>
            { byte[] f = Frame(3, 0, 48); Text(f, 12, "DSAB27"); Text(f, 32, "ABDelAA"); return f; },
                CoverAll(40, 33, 34, 35), f => f[32] == 1,
                State: async (_, db, ct) => (object?)await ReadDeleteState(db, ct),
                Initial: static (_, state) => state is DeleteState before
                    && before.charactersRemaining == 1 && before.names[0] == "ABDelAA",
                Post: static (item, json) => ValidateDeleteState(item, json)));
        // 0x22/00 —— LuckyItem 逐条读取并打包（40 + 12N）。
        // 比较窗口刻意避开三处原版非确定字节：每条记录 [1..3] 原版写的是 malloc 指针低位
        // （sub_1400567B0:84-85），帧 [23] 与 [33..35] 原版是未初始化栈残留（本实现写 0）。
        // 条目 777001 有行（dur=42）、777002 无行（原版 INSERT 后 dur=0）⇒ 两支都走得到。
        cases.Add(new("22-00", "lucky item read pack", 0x22, 0, 64, _ =>
        {
            byte[] f = Frame(0x22, 0, 56);
            f[32] = 2;
            f[40] = 0x11; BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(44), 777001);
            f[48] = 0x22; BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(52), 777002);
            return f;
        }, CoverAll(64, 23, 33, 34, 35, 36, 37, 38, 39, 41, 42, 43, 53, 54, 55),
            f => f[32] == 2 && f[40] == 0x11 && f[52] == 0x22
                && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(44)) == 777001
                && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(48)) == 42
                && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(56)) == 777002));
        // 0x4B/00 —— 账号物品快照（原生 sub_1400510B0 的短路 && 链）。
        //   4b-no-row        首条 AccountCharacter SELECT 无行 ⇒ result=1
        //   4b-char-missing  有账号行但 Character 缺该角色 ⇒ builder1 false ⇒ result=2
        //   4b-ghost-tables  把 EventInventory 与 warehouse 改名 ⇒ 两侧都 result=0
        //                    （2026-10-30 实测：原版 builder 对「表不存在」不敏感，SQL 错误在
        //                     builder 内部被吞、照发成功帧 ⇒ 伪码里的 3..7 支不能靠缺表触发）
        // 每条失败支原版都只发 40B 头（长度字段仍是 40）⇒ Length 固定 40。
        // ⚠ 比较窗口不含 [33..35]：原版这三字节是栈残留（同轮实测原样输出 8F 59 00），
        //   本实现写 0 —— 与 e9 的名字尾部同类，进了窗口就是假红。
        foreach (var (suffix, expected) in new (string, byte)[] { ("no-row", 1), ("char-missing", 2), ("ghost-tables", 0) })
        {
            byte result = expected;
            cases.Add(new("4b-" + suffix, "account snapshot result " + result, 0x4B, 0, 40, _ =>
            {
                byte[] f = Frame(0x4B, 0, 40); Text(f, 12, "DSAB27");
                BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(24), 9270027); return f;
            }, CoverAll(40, 33, 34),
                f => f[32] == result && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(36)) == 0));
        }
        // 0x4C/00 —— GameID 十槽重排写侧（原版 sub_14001A750；一手伪码 ds_all_functions.c:18723-18839）。
        // 原样语义：SELECT * FROM AccountCharacter WHERE Id='%s' → 把 GameID1..10 / CharacterIndex_1..10
        // 各读一次进快照数组（列名找不到 ⇒ 名字写空串、索引写 -1）→ 再按 req[21+d] 逐目标槽发 UPDATE：
        // 源序号 <10 走 `SET GameID{d+1}='快照名',CharacterIndex_{d+1}=快照索引`，>=10 走 `=NULL,-1`。
        // ★ 整条不碰发送汇点 sub_1400772F0 ⇒ 原版不回帧，我方 CGameIdReorderHandler 同样不回。
        //   这是台架第一种「零回帧 + DB 终态」例形：比较对象只有终态，所以 Initial/Post 必须齐备
        //   （见 ValidateCatalog），否则「两侧都什么都没做」也会 MATCH。
        // 请求做「交换 + 保留 + 置空」三件事，各有独立判据：
        //   · d0←1 / d1←0 的互换只有「先全量快照再写」才得到 AA2/AA1；逐槽读实时值会把两个都写成 AA2。
        //   · 末位源序号 10 走 >=10 的置空支，钉住 NULL/-1 而不是拿 10 当数组下标越界或原样写回。
        //   · 中间六支是恒等，防「整条不动」也能过（终态仍要逐位等于预期）。
        cases.Add(new("4c-00", "gameid reorder: zero reply frame plus AccountCharacter slot state",
            0x4C, 0, 0, _ =>
            {
                byte[] f = Frame(0x4C, 0, 40); Text(f, 10, "DSAB27");
                for (int d = 0; d < 10; d++) f[21 + d] = ReorderSource[d];
                return f;
            }, [], null,
            State: async (_, db, ct) => (object?)await ReadAccountSlots(db, FixtureAccount, ct),
            Initial: (_, state) => SameSlots(state, FixtureNames, FixtureIndices),
            Post: (_, json) => json is not null && SlotsMatch(json, ReorderNames, ReorderIndices),
            ExpectReply: false));
        // 0xF0/01 —— 收藏点（FavoriteWarpList）整表替换写侧。原版这条**不是独立函数**，而是内联在
        // 主分发器 sub_1400296E0 的 `case 0xF0` 里（一手伪码 _dispatcher_296e0.txt:5328-5345，
        // sub 门 = `v407 = sub-1` 为 0 那支；0xF0/00 才走 sub_140046380 的读腿）：
        //   DELETE FROM FavoriteWarpList WHERE CharacterIndex=%I64d      （键只用 [32..39]，不含 Name）
        //   for (i < *(DWORD*)(v3+24))                                   ★ 原版对 count **没有上限门**
        //       INSERT INTO FavoriteWarpList (Name,WarpSlot,WarpIndex,CharacterIndex)
        //       VALUES ('%s',%d,%d,%I64d)   Name=v3+10  WarpSlot=u16@(40+4i)  WarpIndex=u16@(42+4i)
        //   逐条 SQLCloseCursor+SQLFreeStmt ⇒ 自动提交、无事务；整条不碰 sub_1400772F0 ⇒ 不回帧。
        // 我方 CFavoriteWarpSaveHandler 的表/列/偏移与之逐一同形，另加 count 门与单事务（D-2 的有意加固），
        // 所以这条 A/B 立的是**成功支同形**；失败/溢出支是「比原版更严」，不进本例（见总账 §四）。
        cases.Add(new("f0-01", "favorite warp replace: zero reply plus row state",
            0xF0, 1, 0, _ =>
            {
                byte[] f = Frame(0xF0, 1, 40 + 4 * WarpEntries.Length);
                Text(f, 10, "ABWarpA");
                BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(24), WarpEntries.Length);
                BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(32), FixtureWarpIndex);
                for (int i = 0; i < WarpEntries.Length; i++)
                {
                    BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(40 + 4 * i), (ushort)WarpEntries[i].slot);
                    BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(42 + 4 * i), (ushort)WarpEntries[i].warp);
                }
                return f;
            }, [], null,
            State: ReadFavoriteWarpState,
            Initial: (_, state) => WarpRowsMatch(state, WarpStale),
            Post: (_, json) => json is not null && WarpRowsMatch(WarpRowsFrom(json), WarpEntries),
            ExpectReply: false));
        // 0xF2/02 —— 灵魂转换器购买落盘（D-3）。一手伪码 = 主分发器 sub_1400296E0 的 `case 0xF2` 内联支
        // （_dispatcher_296e0.txt:5389-5441）：
        //   UPDATE MonsterSoulConverterWeeklyPurchases SET CurrentlyPurchases=%d WHERE CharacterIndex=%I64d
        //        （值 [32..35] i32、键 [40..47] i64）
        //   DELETE FROM MonsterSoulConverterItem WHERE CharacterIndex=%I64d
        //   for (i < *(u16*)(v3+36))                   ★ count 是 u16@36，原版同样**没有上限门**
        //       INSERT INTO MonsterSoulConverterItem (…) VALUES ('%s','%s',%d,%d,%d,%d,?,%d,%d,%I64d)
        //       条目步长 64B：Level@+0 ItemIndex@+4 Slot@+8(u8) Serial@+12 MissionInfo@+16..47 State@+48(u8) Expire@+56(i64)
        //       MissionInfo 走 SQLBindParameter(SQL_C_BINARY, 显式长度 32) ⇒ 内含 0x00 也原样入库。
        //   逐条自动提交、无事务；不碰 sub_1400772F0 ⇒ 不回帧。
        // 探针刻意让任务位含 0x00/0x80/0xFF：我方现按 OdbcType.VarChar 绑同一个 varbinary(32) 列，
        // 若真按文本走就会被 0x00 截断、被代码页改写高位 —— 这条例形的作用是把这件事**判出来**而不是猜。
        cases.Add(new("f2-02", "monster soul purchases: zero reply plus item blob state",
            0xF2, 2, 0, _ =>
            {
                byte[] f = Frame(0xF2, 2, 48 + 64 * SoulWrite.Length);
                Text(f, 10, "ABMSellA"); Text(f, 21, "ABMSellN");
                BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(32), SoulPurchasesAfter);
                BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(36, 2), (ushort)SoulWrite.Length);
                BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(40), FixtureSoulIndex);
                for (int i = 0; i < SoulWrite.Length; i++)
                {
                    int o = 48 + 64 * i;
                    BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(o), SoulWrite[i].level);
                    BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(o + 4), SoulWrite[i].itemIndex);
                    f[o + 8] = (byte)SoulWrite[i].slot;
                    BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(o + 12), SoulWrite[i].serial);
                    SoulWrite[i].mission.CopyTo(f.AsSpan(o + 16));
                    f[o + 48] = (byte)SoulWrite[i].state;
                    BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(o + 56), SoulWrite[i].expire);
                }
                return f;
            }, [], null,
            State: ReadSoulState,
            Initial: (_, state) => SoulRowsMatch(state, SoulStaleRow, SoulPurchasesBefore),
            Post: (_, json) => json is not null && SoulStateMatches(json, SoulWrite, SoulPurchasesAfter),
            ExpectReply: false));
        // 0x07 —— 取号（原版 sub_140022D60 → EXEC WZ_GetItemSerial，回 80B）。
        // 掉率闸门两侧都不生效（发行包 DataServer 目录里没有 ItemDropLimit 的 XML，本实现的表也是缺文件⇒Disabled），
        // 所以这条测的是 80B 回帧的**整条回显布局**（[32..35]/[36..39]serial/[40..47]/…/[78]）。
        // ⚠ 窗口刻意跳过 [59] 与 [71] —— 原版这两个字节没有任何写入点，是缓冲区残留（本实现写 0）。
        // ★ 号值不断言绝对数：2026-10-30 首跑实测两侧都回 1（即便夹具把 GameServerInfo.ItemCount 钉成
        //   700000），⇒ 备份恢复库内那份过程**不读该列**，与线上 MuOnline 的过程不是同一实现（线上那份
        //   是 `update GameServerInfo set @v = ItemCount = ItemCount+1`）。可比性来自「两侧同一份备份」，
        //   不是来自基数钉死 —— 绝对号只在 --isolated-db-test 的并发用例里可比（那里显式 CREATE 了线上原文）。
        cases.Add(new("07-00", "item serial allocation", 0x07, 0, 80, _ =>
        {
            byte[] f = Frame(0x07, 0, 80);
            for (int i = 10; i < 80; i++) if (i != 36 && i != 37) f[i] = (byte)(i * 3 + 1);
            BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(36, 2), 511);   // Index = u16@36（非宠物类）
            f[38] = 5;                                                        // Level
            f[74] = 0;                                                        // DropType
            return f;
        }, CoverAll(80),
            f => f[78] == 0 && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(36, 4)) is (> 0 and not 0x7FFFFFFF)));
        // 0x7C 个人商店族（原版读 = sub_14005F670 · 登记物品 = sub_14005FFC0 · 删除物品 = sub_140060990，
        // 分发器 case 0x7C 按帧[6] 分三支）。总账把这三条记成「仅纯函数级证据、未进真库对拍」⇒ 这里补齐：
        //   7c-00 读支比 2968B 帧体（含 2880B 槽区逐字节）—— 同时钉住 D-4「Items 原始字节不再走 ASCII 中转」；
        //   7c-01 登记支零回帧 + 槽区终态 —— 这条是本栈**唯一按 byte[] 下发到真库**的生产写腿；
        //   7c-02 删除支比 32B 回帧（结果码）+ 槽区终态。
        // 读支比较窗口刻意不含 [7]/[9]/[21..23]/[45..81]/[83]/[2964..2967]。
        // ★ [45..81] 是 2026-11-01 首跑判出来的「原版从不写」区：原版 `strncpy_s(dst,0x2D,src,0x2C)`
        //   只落名字实长 + NUL，其后是缓冲区残留（同一例两轮可变 ⇒ 进窗口就是假红，与 22-00 的 [23]/[33..35]
        //   同类）。我方把这段确定性写 0 —— 长度与已赋值窗口对齐，残留内容不称逐字节一致。
        cases.Add(new("7c-00", "personal shop read frame", 0x7C, 0, 2968, _ =>
        {
            byte[] f = Frame(0x7C, 0, 56); Text(f, 10, ShopAccount); Text(f, 21, ShopCharacter);
            BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(44), 0x11223344);
            BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(48), FixtureShopIndex); return f;
        }, [(0, 7), (8, 1), (10, 11), (24, 8), (32, 4), (36, 1), (37, 8), (82, 1), (84, ShopBlobSize)],
            f => f[36] == 1 && f[82] == ShopStatusValue && f[37] == (byte)'A' && f[44] == 0
                && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(32)) == 0x11223344,
            State: ReadShopState,
            Initial: (_, state) => ShopRowsMatch(state, ShopBlobHex()),
            Post: (_, json) => ShopJsonMatches(json, ShopBlobHex())));
        cases.Add(new("7c-01", "personal shop item register: zero reply plus 2880B slot state",
            0x7C, 1, 0, _ =>
            {
                byte[] f = Frame(0x7C, 1, 184); Text(f, 10, ShopAccount); Text(f, 21, ShopCharacter);
                f[36] = 1;   // IsModify=1 ⇒ 走覆盖写支（=0 时原版与我都按「Item Slot In Used」拒绝）
                ShopWriteBlock(ShopWrittenSlot).AsSpan().CopyTo(f.AsSpan(40));
                return f;
            }, [], null,
            State: ReadShopState,
            Initial: (_, state) => ShopRowsMatch(state, ShopBlobHex()),
            Post: (_, json) => ShopJsonMatches(json, ShopBlobHex(writtenSlot: ShopWrittenSlot)),
            ExpectReply: false));
        // 删除支跑两个槽：槽 3 与槽 12 —— 后者证明「129FF + 3 不动 + 12 零」是槽内相对形状，
        // 不是恰好落在某个绝对偏移上（两个槽的夹具字节本来不同，任何「整槽 0xFF」都会当场红）。
        foreach (int slot in new[] { ShopClearedSlot, ShopClearedSlot2 })
        {
            int eraseSlot = slot;
            cases.Add(new("7c-02" + (eraseSlot == ShopClearedSlot ? "" : "b"), "personal shop item delete slot " + eraseSlot,
            0x7C, 2, 32, _ =>
            {
                byte[] f = Frame(0x7C, 2, 40); Text(f, 10, ShopAccount); Text(f, 21, ShopCharacter);
                BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(32), 0x55667788);
                f[36] = (byte)eraseSlot; return f;
            }, CoverAll(32),
                f => f[28] == 0 && f[29] == eraseSlot
                    && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(24)) == 0x55667788,
                State: ReadShopState,
                Initial: (_, state) => ShopRowsMatch(state, ShopBlobHex()),
                Post: (_, json) => ShopJsonMatches(json, ShopBlobHex(clearedSlot: eraseSlot))));
        }
        // 0x0F/04 —— WCoinP 扣减（原版 sub_14004F1A0；总账把这三条支记成「真机/真库未验」）。
        //   enough 1000-400 ⇒ result=0 且库里剩 600
        //   short  1000 扣 4000 ⇒ result=2 且库里一分不动
        //   norow  没有 CashShopData 行 ⇒ result=1
        // 回帧 40B：[10..22]、[24..31]、[36..39] 是请求回显，[32]=result；
        // **[23] 与 [33..35] = 原版栈填充**（伪码 FUN_14004f1a0 的 local_60 起于 [24]、local_54 起于 [36]，
        // 两处既不写也不回显；请求里 [23]=0xF7 从未出现在回帧）⇒ 出窗，两侧都应为 0。
        // ★ 判据演变：2026-11-01 首跑三支同差 [23]（原版 FF / 我方 0）⇒ 当时误判成契约、我方硬写 FF；
        //   2026-11-04 的 120 例轮里同一二进制同一 0f-04-norow 用例打成 00（同轮 enough/short 仍 FF），
        //   而 FF 在此前 50+ 轮三支全都出现 ⇒ 跨轮取值不同 = 栈残渣。按总账两档规则（稳定 ⇒ 复刻 /
        //   不稳定 ⇒ 归零并出窗）回收硬写、出窗，与 0F/03 的 D-10 同一裁定。
        foreach (var (suffix, before, deduct, expected) in new (string, int, int, int)[]
        { ("enough", CoinFixtureValue, 400, 0), ("short", CoinFixtureValue, 4000, 2), ("norow", CoinNoRowSentinel, 400, 1) })
        {
            int coinBefore = before, want = deduct, result = expected;
            int coinAfter = result == 0 ? coinBefore - want : coinBefore;
            cases.Add(new("0f-04-" + suffix, "WCoinP deduct " + suffix, 0x0F, 4, 40, _ =>
            {
                // 名字必须真的可解析：[12..18) 写账号 + NUL（先前把图案整段铺在 [10..24) 上，
                // 账号被图案盖掉 ⇒ 两侧都按「无行」回 result=1，这条例形什么也没测到）。
                byte[] f = Frame(0x0F, 4, 48);
                f[10] = 0x9C; f[11] = 0x9D;
                Text(f, 12, FixtureAccount); f[12 + FixtureAccount.Length] = 0;
                for (int i = 19; i < 24; i++) f[i] = (byte)(0xE0 + i);
                for (int i = 24; i < 32; i++) f[i] = (byte)(0xA0 + i);
                BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(44), want); return f;
            }, CoverAll(40, 23, 33, 34, 35),
                f => f[32] == result
                    && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(36)) == want
                    && Encoding.ASCII.GetString(f, 12, FixtureAccount.Length) == FixtureAccount,   // 回显由窗口逐字节比
                State: ReadCoinState,
                Initial: (_, state) => state is not null && Convert.ToInt32(state) == coinBefore,
                Post: (_, json) => CoinFrom(json) == coinAfter));
        }
        // 0x0F/03 —— 改名 + 扣两币（原版 sub_14001CA50；恒回 56B，状态在 [54]，[10..22] 与 [24..53] 是请求回显）。
        //   ★ 这一支此前只有一支**语义就错了**的死件实现（把 0x0F/03 当「查两币」，往 [10..17] 写币），
        //   派发表上的在位件 `CRenameCharacterPointsHandler` 从未进过真库对拍 ⇒ 本轮补面 + 死件已删。
        //   一手伪码的形状：SELECT WCoinP,WCoinC → **任一根 < 请求扣减额**（P@req[56] / C@req[60]）⇒ 状态 3；
        //   否则 EXEC WZ_RenameCharacter req[12],req[32],req[43] → SQL 失败/无行 ⇒ 状态 2 **不扣币**；
        //   结果列 ==1 ⇒ 状态 1 **不扣币**；其余 ⇒ 状态=该值**且照扣**。⇒ 「状态 2」有两条来路，
        //   只有扣币与否能分辨，所以 taken/short-* 之外还必须有 SP 那两条支各自的下库证据。
        //   ★ `0f-03-ok` 是本栈里**唯一真的会把名字改掉**的改名腿：0x0B 那条把三个 %s 传成
        //     (旧名,账号,新名)，而 SP 声明是 (@Account,@OldName,@NewName) ⇒ WHERE 永不命中；
        //     0x0F/03 传的是 (账号,旧名,新名) ⇒ 命中。同一个 SP 两条腿一局一败 ⇒ 终态必须分别钉：
        //     这里 Post 钉「P 行名字真变成了 ABRenCC」，而 0b-* 四支钉「名字没动」（见上面的 0x0B 注释）。
        foreach (var spec in new (string Suffix, int DecP, int DecC, string New, int Status,
                     int AfterP, int AfterC, string Name1, string Name2, bool SeededCoins)[]
                 {
                     ("ok", 400, 100, RenameFresh, 0, CoinFixtureValue - 400, PointCFixtureValue - 100,
                         RenameFresh, RenameTaken, true),
                     ("taken", 400, 100, RenameTaken, 1, CoinFixtureValue, PointCFixtureValue,
                         RenameOld, RenameTaken, true),
                     ("short-p", 4000, 100, RenameFresh, 3, CoinFixtureValue, PointCFixtureValue,
                         RenameOld, RenameTaken, true),
                     ("short-c", 400, 5000, RenameFresh, 3, CoinFixtureValue, PointCFixtureValue,
                         RenameOld, RenameTaken, true),
                     ("norow", 400, 100, RenameFresh, 3, CoinNoRowSentinel, CoinNoRowSentinel,
                         RenameOld, RenameTaken, false),
                 })
        {
            var s = spec;
            int beforeP = s.SeededCoins ? CoinFixtureValue : CoinNoRowSentinel;
            int beforeC = s.SeededCoins ? PointCFixtureValue : CoinNoRowSentinel;
            cases.Add(new("0f-03-" + s.Suffix, "rename with points " + s.Suffix, 0x0F, 0x03, 56, _ =>
            {
                // 先铺图案再写三个名字（顺序不能反）；三段的 NUL 由 NameAt 落，
                // 少一根就会把后一段的图案吃进名字里 ⇒ SP 走「无此角色」支，两支一起假绿。
                byte[] f = Frame(0x0F, 0x03, 64);
                for (int i = 10; i < 54; i++) f[i] = (byte)(0x30 + i % 11);
                NameAt(f, 12, FixtureAccount); NameAt(f, 32, RenameOld); NameAt(f, 43, s.New);
                BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(56), s.DecP);
                BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(60), s.DecC);
                return f;
            }, CoverAll(56, 23, 55), f => f[54] == s.Status,
                // ★ 2026-11-04：`[23]`/`[55]` 移出比较窗。伪码 `sub_14001CA50` 以 `local_88` 为帧基址逐偏移展开后，
                //   整帧写点里没有这两位 ⇒ 原版发的是栈残留。2026-11-01 的 25 张帧恒 `FF` 曾判「稳定⇒复现」，
                //   本轮整轮里同一支原版进程给 `00`（`0f-03-short-p` 是该轮唯一非币窗 FAIL）⇒ 按
                //   「稳定才复现、不稳定一律归零 + 收窗」改判；在位实现同步去 FF（`SelfTest.BatchX` X31 针已改）。
                //   ⚠ 同族 0F/04 的 `[23]`/`[33..35]` 本轮仍实测 `FF`、未被反证 ⇒ 暂不动（不得跨帧互套）。
                State: ReadRenamePointsState,
                Initial: (_, state) => RenamePointsMatches(state, beforeP, beforeC, RenameOld, RenameTaken),
                Post: (_, json) => RenamePointsJsonMatches(json, s.AfterP, s.AfterC, s.Name1, s.Name2)));
        }
        // 0x11/00 Gens 信息（原版 sub_140046610；总账记的是「仅纯函数级验证；真库未验」）。
        //   11-00-row     Gens_Rank 已有该 (CharacterIndex,Family) 行 ⇒ SELECT 命中，不发 INSERT
        //   11-00-insert  没有该行 ⇒ 走 INSERT (Name,Family,Contribution=0,CharacterIndex) 支
        // 请求：Name 11B@32 · Family u8@43 · CharacterIndex i64@48；回帧 56B。
        // ★ [23] 与 [45..47] **都不进窗口**（2026-11-04 改判）：两处都是原版的**栈填充** ——
        //   伪码里 uStack_65 止于 [22] 而 local_60 起于 [24]、local_4d 只占 [43..44] 而 local_48 起于 [48]，
        //   中间这几位原版一字节不写。实测翻转：`11-03-same` 的 [23] 在 2026-11-02 四轮给 FF/FF/FF/00，
        //   `0f-04-norow` 的 [23] 在 2026-11-04 整轮从历轮 FF 变 00（同轮 enough/short 仍 FF），
        //   [45..47] 在 2026-11-01 给 `FF FF FF` / `00 00 00` ⇒ 取值不是输入的函数 ⇒ 未初始化缓冲区。
        //    ⇒ 我方一律归 0 并登记为「不称逐字节一致」。本行旧判据「0x0F 与 0x11 同位置同值 ⇒ 复现」作废：
        //   同一栈槽当然同值，那正是残渣同源，不是契约。总账 §三「原版未写窗口的口径」行：稳定⇒复现，不稳定⇒归零+收窗。
        foreach (var (suffix, seeded) in new (string, bool)[] { ("row", true), ("insert", false) })
        {
            bool hasRow = seeded;
            cases.Add(new("11-00-" + suffix, "gens info " + suffix, 0x11, 0, 56, _ =>
            {
                byte[] f = Frame(0x11, 0, 56);
                f[10] = 0x9A; f[11] = 0x9B;
                for (int i = 12; i < 23; i++) f[i] = (byte)(0x40 + i);
                for (int i = 24; i < 32; i++) f[i] = (byte)(0x60 + i);
                Text(f, 32, GensCharacter); f[32 + GensCharacter.Length] = 0;
                f[43] = GensFamily;
                BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(48), FixtureGensIndex); return f;
            }, CoverAll(56, 23, 45, 46, 47),
                f => f[44] == GensFamily,
                State: ReadGensState,
                Initial: (_, state) => GensKeyMatches(state, hasRow ? 1 : 0),
                Post: (_, json) => GensKeyJsonMatches(json, 1)));
        }
        // 0x11 族余下四支（2026-11-01；总账 §三 旧账「本轮只测了 0x11/00 两支」）。
        //   11-01-row      DELETE FROM Gens_Rank ⇒ **48B** 回帧（比 56B 少 [44]=Family）；库里该行消失
        //   11-01-notify   同一条请求**无条件**广播的 24B 0x11/70（Family=req[43] · lo=req[44]+1 · hi=0xFFFFFFFF）
        //   11-03-same     UPDATE Contribution 后名次 == req[44] ⇒ 回 56B
        //   11-03-changed  名次 != req[44] ⇒ **不回 56B**，只广播 24B 0x11/70（lo=min · hi=max）
        //   11-04-row      SELECT Rank,Status FROM Gens_Reward 命中 ⇒ [43]=0 · [44]=Family
        //   11-04-norow    无行 ⇒ [43]=1 · [44]=0，仍回满 56B
        //   11-30-insert   0x11/30 无 Gens_Reward 行 ⇒ INSERT (Name,Rank,Status,CharacterIndex)，**零回帧**
        //   11-30-update   有行 ⇒ UPDATE Gens_Reward SET Status，**零回帧**
        // ★ 跨进程实测（2026-11-01，5 个独立原版进程：`20261101-015020_b612c3` + `015200_ae9571` +
        //   `015223_20100e` + `015245_9321c9` + `015307_16b6dd`）：
        //   `11-01-row` 的 48B 帧**逐位稳定且全 0**（含 [23] 与 [44..47]）⇒ 窗口不收任何位；
        //   `11-01-notify`/`11-03-changed` 的 24B 通知逐位稳定（hi=0xFFFFFFFF 那三字节就是 FF）⇒ 整帧比；
        //   `11-03-same`/`11-04-*` 的 56B 帧这 5 次里 [45..47] 都是 00，但同位置的 `11-00-*` 早前测到过
        //   `FF FF FF`×4 / `00 00 00`×1 ⇒ 该位在族内被判**跨进程不稳**，按判据①继续收窗（不是「这轮碰巧相等」）。
        byte[] GensInfoRequest(byte sub, int length, uint oldRank, int contribution)
        {
            byte[] f = Frame(0x11, sub, length);
            f[10] = 0x9A; f[11] = 0x9B;
            for (int i = 12; i < 23; i++) f[i] = (byte)(0x40 + i);
            for (int i = 24; i < 32; i++) f[i] = (byte)(0x60 + i);
            Text(f, 32, GensCharacter); f[32 + GensCharacter.Length] = 0;
            f[43] = GensFamily;
            BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(44), oldRank);
            BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(48), contribution);
            // 56B 请求的 CharacterIndex 就压在 [48..55]（0x11/00·01·04 的读法）；64B 的在 [56..63]（0x11/03 的读法）
            if (length > 56) BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(56), FixtureGensIndex);
            else BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(48), FixtureGensIndex);
            return f;
        }
        byte[] GensRewardSaveRequest(int rank, int status)
        {
            byte[] f = Frame(0x11, 0x30, 64);
            for (int i = 10; i < 23; i++) f[i] = (byte)(0x30 + i);
            Text(f, 23, GensCharacter); f[23 + GensCharacter.Length] = 0;   // Name@23（原版 INSERT 的第一参）
            BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(36), rank);
            BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(40), status);
            BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(48), FixtureGensIndex);
            return f;
        }
        bool IsRankNotify(byte[] f) =>
            BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(12)) == GensFamily
                && BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(16)) <= BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(20));
        cases.Add(new("11-01-row", "gens rank delete reply", 0x11, 0x01, 48,
            _ => GensInfoRequest(0x01, 56, 0, 0), CoverAll(48), f => f[43] == 0,
            State: ReadGensState,
            Initial: (_, state) => GensKeyMatches(state, 1),
            Post: (_, json) => GensKeyJsonMatches(json, 0)));
        cases.Add(new("11-01-notify", "gens rank delete broadcast", 0x11, 0x70, 24,
            _ => GensInfoRequest(0x01, 56, 0, 0), CoverAll(24), IsRankNotify,
            OtherPeer: true, Broadcast: true, RequestSub: 0x01));
        //   收窗补一位 `[23]`（★2026-11-02 四个独立原版进程实测）：同一条请求、同一个夹具，
        //   `20261102-052320_50aad6`/`061721_4aa19d`/`062608_64cac9` 三轮给 `FF`，
        //   `20261102-063613_f1e96e` 给 `00` ⇒ 该位**不是输入的函数**（本会话前序流量留下的残值），
        //   与我方稳定写的 `FF` 谁都不代表语义；上面那段旧注释早就把同族的 `[45..47]` 判成跨进程不稳，
        //   `[23]` 是同一类，只是前三轮碰巧采到了同一个值。收窗不是放宽：其余 52 位仍逐字节比。
        cases.Add(new("11-03-same", "gens contribution rank unchanged", 0x11, 0x03, 56,
            _ => GensInfoRequest(0x03, 64, GensRankSeeded, GensContributionAfter), CoverAll(56, 23, 45, 46, 47),
            f => f[43] == 0 && f[44] == GensFamily,
            State: ReadGensState,
            Initial: (_, state) => GensKeyMatches(state, 1),
            Post: (_, json) => GensKeyJsonMatches(json, 1)));
        cases.Add(new("11-03-changed", "gens contribution rank changed", 0x11, 0x70, 24,
            _ => GensInfoRequest(0x03, 64, GensRankSeeded + 8, GensContributionAfter), CoverAll(24), IsRankNotify,
            OtherPeer: true, Broadcast: true, RequestSub: 0x03));
        foreach (var (suffix, seeded) in new (string, bool)[] { ("row", true), ("norow", false) })
        {
            bool hasReward = seeded;
            cases.Add(new("11-04-" + suffix, "gens reward " + suffix, 0x11, 0x04, 56,
                _ => GensInfoRequest(0x04, 56, 0, 0), CoverAll(56, 23, 45, 46, 47),
                f => f[43] == (hasReward ? 0 : (byte)1) && f[44] == (hasReward ? GensFamily : (byte)0),
                State: ReadRewardState,
                Initial: (_, state) => RewardKeyMatches(state, hasReward ? 1 : 0),
                Post: (_, json) => RewardKeyJsonMatches(json, hasReward ? 1 : 0)));
        }
        foreach (var (suffix, seeded) in new (string, bool)[] { ("insert", false), ("update", true) })
        {
            bool hadRow = seeded;
            cases.Add(new("11-30-" + suffix, "gens reward save " + suffix, 0x11, 0x30, 0,
                _ => GensRewardSaveRequest(GensRewardRankSent, GensRewardStatus), Array.Empty<(int, int)>(), null,
                State: ReadRewardState,
                Initial: (_, state) => RewardKeyMatches(state, hadRow ? 1 : 0),
                Post: (_, json) => RewardSavedMatches(json, hadRow),
                ExpectReply: false));
        }
        // 0x0B 改名（原版主分发器 `case 0xB` 内联，`EXEC WZ_RenameCharacter '%s','%s','%s'`；无子码分流）。
        //   请求：旧名 11B@12 · 账号 11B@32 · 新名 11B@43；回帧恒 56B，[54]=atoi(SP 第一列)。
        //   0b-ok     新名没被占 ⇒ SP 给 0
        //   0b-taken  新名已被**另一个在盘角色**占 ⇒ SP 给 1（★ 首跑就是这支判出真缺陷：
        //             在位实现按列名 `QueryResult` 找结果，而 SP 是 `SELECT @Result` **无列名** ⇒ 找不到就落 0
        //             ⇒ 「被拒」也回成功；改成按列 0 读之后两侧同为 1）
        //   0b-nosuch 旧名不存在（新名仍空 ⇒ 0）
        //   0b-space  新名带空格 ⇒ 原版在拼 SQL **之前**就用禁字符位图（{32,34,39}）拒绝，两侧都不碰库
        // ★ 四支的 Post 一律是「库里名字没动」：原版把三个 %s 按 (旧名,账号,新名) 传给声明为
        //   (@Account,@OldName,@NewName) 的 SP ⇒ SP 的 WHERE 永不命中 ⇒ 这条腿在**原版**就改不动名字
        //   （2026-11-01 实测两侧同形）。若哪天有人「修好」了改名，这四支会一起判红 —— 那正是要的效果。
        foreach (var (suffix, from, to, code) in new (string, string, string, byte)[]
                 {
                     ("ok", RenameOld, RenameFresh, 0), ("taken", RenameOld, RenameTaken, 1),
                     ("nosuch", RenameGhost, RenameFresh, 0), ("space", RenameOld, RenameSpaced, 1),
                 })
        {
            string oldName = from, newName = to;
            byte wantCode = code;
            cases.Add(new("0b-" + suffix, "rename " + suffix, 0x0B, 0, 56, _ =>
            {
                byte[] f = Frame(0x0B, 0, 56);
                for (int i = 10; i < 56; i++) f[i] = (byte)(0x10 + i % 7);   // 先铺图案，再按偏移写三个名字（顺序不能反）
                NameAt(f, 12, oldName); NameAt(f, 32, FixtureAccount); NameAt(f, 43, newName);
                return f;
            }, CoverAll(56), f => f[54] == wantCode,
                State: ReadRenameState,
                Initial: (_, state) => RenameNames(state, RenameOld, RenameTaken),
                Post: (_, json) => RenameJsonNames(json, RenameOld, RenameTaken)));
        }
        // ★ 2026-11-02：`0x0B` 的名字槽门**追加一支**。分派器 `case 0xB:802-809` 是
        //   `do { 查位图 } while (n11 < 11)` 的**定宽 11 字节裸槽**扫描，不在 NUL 收口；
        //   而 `0b-space` 把空格写在名字**里面** ⇒ 旧实现（NUL 收口）与原版同判，量不出宽度差。
        //   这支把 `0x20` 补在 NUL(`[50]`) **之后**：新名本身合法且没被占 ⇒ 没有全宽门禁的实现
        //   会真的发 `EXEC WZ_RenameCharacter` 并回 `code=0`，有全宽门禁的实现回 `code=1` 且一腿 SQL 不发。
        cases.Add(new("0b-tailspace", "rename with 0x20 after the new-name terminator", 0x0B, 0, 56, _ =>
        {
            byte[] f = Frame(0x0B, 0, 56);
            for (int i = 10; i < 56; i++) f[i] = (byte)(0x10 + i % 7);
            NameAt(f, 12, RenameOld); NameAt(f, 32, FixtureAccount); NameAt(f, 43, RenameFresh);
            f[51] = 0x20;                       // [43..53] 槽内 NUL 之后的第一个尾字节
            return f;
        }, CoverAll(56), f => f[54] == 1 && f[51] == 0x20
                && System.Text.Encoding.ASCII.GetString(f, 43, RenameFresh.Length) == RenameFresh,
            State: ReadRenameState,
            Initial: (_, state) => RenameNames(state, RenameOld, RenameTaken),
            Post: (_, json) => RenameJsonNames(json, RenameOld, RenameTaken)));
        // 0xEE 事件筹码族（原版主分发器 `case 0xEE` 按 pkt[6] 分支，表 `T_MU2003_EVENT`）。
        //   ee-01-chips  Check_Code='0' ⇒ chips=atoi(EventChips)=5，且 **mutto 恒 -1**：原版按字符串
        //                "MuttonNumber" 找列，而真列名是 `MuttoNumber` ⇒ 永不命中。在位注释写
        //                「照抄勿修正，A/B 可证」⇒ 这条例就是那张证。
        //   ee-01-check  Check_Code='1' ⇒ 原版把 chips **归 0**（不是透传）
        //   ee-01-norow  库里没行 ⇒ 原版发 `INSERT INTO T_MU2003_EVENT (AccountID) VALUES ('%s')`；
        //                ★ 发行备份里这张表的其余 NOT NULL 列**带默认值**（线上脚本那份没有），所以建行
        //                真的成功 ⇒ 终态 1 行、chips=0、Check_Code 走默认 '0'，两侧同形。
        //   ee-02-inc    UPDATE EventChips+1 再 SELECT ⇒ 帧里 chips=6、库里也是 6（写腿真的落库）
        //   ee-20-clear  **零回帧**：SELECT 执行成功即 UPDATE EventChips=0（原版不查行数）⇒ 库里归 0
        // ★ `[10..11]` **不进窗口**（2026-11-01 按总账 §三 判据②定的）：5 个独立进程里原版这三条 36B 帧的
        //   `[10..11]` 恒 `FF FF`（且整帧再无第二个不稳定位），但「稳定」不足以复现 —— 一手伪码
        //   `sub_140047310` 里对应的那两个栈槽（`v21`=[rbp-3Ch]、`v22`=[rbp-38h]）**只在建行支被赋值 0**，
        //   查询命中支根本不经手它们 ⇒ 那是上一帧留在栈上的 `-1`，不是这一帧写的字段；
        //   同族 `ee-02`（32B）的 `[10..11]` 实测就是 `00 00`，也证明它不是「本帧的确定形状」。
        //   ⇒ 判残留：**我方保持 0、不改码、对拍不收位**（与 `0x77/08` 行首 `F9` 同一处置）。
        byte[] ChipsRequest(byte sub, int nameOffset)
        {
            byte[] f = Frame(0xEE, sub, 40);
            for (int i = 10; i < 40; i++) f[i] = (byte)(0x20 + i % 5);   // 先铺图案，再写账号（顺序不能反）
            NameAt(f, nameOffset, ChipsAccount);
            return f;
        }
        foreach (var (suffix, checkCode, chipsWanted) in new (string, string, int)[]
                 { ("chips", "0", ChipsSeeded), ("check", "1", 0) })
        {
            string code = checkCode; int expect = chipsWanted;
            cases.Add(new("ee-01-" + suffix, "event chips query code=" + code, 0xEE, 0x01, 36,
                _ => ChipsRequest(0x01, 16), CoverAll(36, 10, 11),
                f => f[27] == 1
                    && BinaryPrimitives.ReadInt16LittleEndian(f.AsSpan(28, 2)) == expect
                    && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(32, 4)) == -1,
                State: ReadChipsState,
                Initial: (_, state) => ChipsRowMatches(state, ChipsSeeded, code),
                Post: (_, json) => ChipsJsonMatches(json, ChipsSeeded, code)));
        }
        cases.Add(new("ee-01-norow", "event chips query without row", 0xEE, 0x01, 36,
            _ => ChipsRequest(0x01, 16), CoverAll(36, 10, 11),
            f => BinaryPrimitives.ReadInt16LittleEndian(f.AsSpan(28, 2)) == 0
                && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(32, 4)) == 0,
            State: ReadChipsState,
            Initial: (_, state) => ChipsRowCount(state) == 0,
            Post: (_, json) => ChipsJsonCount(json) == ChipsNoRowTerminal));
        cases.Add(new("ee-02-inc", "event chips increment", 0xEE, 0x02, 32,
            _ => ChipsRequest(0x02, 17), CoverAll(32),
            f => f[28] == 1 && BinaryPrimitives.ReadInt16LittleEndian(f.AsSpan(30, 2)) == ChipsSeeded + 1,
            State: ReadChipsState,
            Initial: (_, state) => ChipsRowMatches(state, ChipsSeeded, "0"),
            Post: (_, json) => ChipsJsonMatches(json, ChipsSeeded + 1, "0")));
        cases.Add(new("ee-20-clear", "event chips clear (no reply)", 0xEE, 0x20, 0,
            _ => ChipsRequest(0x20, 10), Array.Empty<(int, int)>(), null,
            State: ReadChipsState,
            Initial: (_, state) => ChipsRowMatches(state, ChipsSeeded, "0"),
            Post: (_, json) => ChipsJsonMatches(json, 0, "0"),
            ExpectReply: false));
        // 0xEE/06 血堡石自增（36B 恒发）——三支各钉一条路径（★ 前置问题已由探针答掉：发行备份恢复出的库里
        //   根本没有 `T_BLOOD_CASTLE`，`tableBefore` 实测 `BLOOD=0`，所以**本部署的真实路径是 missing 那支**）：
        //   missing  无表 ⇒ UPDATE/SELECT 全抛 ⇒ 钉「SQL 失败时原版到底回不回这 36B、[28]/[32..35] 给什么」
        //   norow    有表无行 ⇒ UPDATE 影响 0 行、SELECT 无行 ⇒ flag=0 count=0
        //   row      有表有行（夹具建表 ⇒ 不称原厂 DDL）⇒ UPDATE+1 再 SELECT ⇒ flag=1 count=4
        //   窗口先按 `CoverAll(36)` 整帧比，`[10..11]` 要不要收位由本轮实测的跨进程分布定，不沿用 ee-01 的结论。
        cases.Add(new("ee-06-missing", "blood stone increment without table", 0xEE, 0x06, 36,
            _ => ChipsRequest(0x06, 17), CoverAll(36),
            f => f[28] == 0 && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(32, 4)) == 0));
        cases.Add(new("ee-06-norow", "blood stone increment without row", 0xEE, 0x06, 36,
            _ => ChipsRequest(0x06, 17), CoverAll(36),
            f => f[28] == 0 && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(32, 4)) == 0,
            State: ReadBloodState,
            Initial: (_, state) => EntryValuesMatch(state, Array.Empty<int>()),
            Post: (_, json) => EntryJsonMatches(json, Array.Empty<int>())));
        cases.Add(new("ee-06-row", "blood stone increment on seeded row", 0xEE, 0x06, 36,
            _ => ChipsRequest(0x06, 17), CoverAll(36),
            f => f[28] == 1 && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(32, 4)) == BloodSeeded + 1,
            State: ReadBloodState,
            Initial: (_, state) => EntryValuesMatch(state, [BloodSeeded]),
            Post: (_, json) => EntryJsonMatches(json, [BloodSeeded + 1])));
        // 0xEC 活动入场限次（原版 `sub_140045170` 读 / `sub_140045650` 写，表 `EventEntryLimit`）。
        //   请求公共布局：`[12..15]` 回显位 · Name str@16 · EventType u8@27 · Count u8@28 · CharacterIndex i64@32
        //   ec-00-row     有行 ⇒ flag=1 + `[17..24]` 八列实测值。★ 这同时钉「按列名取值」的顺序：
        //                 夹具把七列写成 1..7 各不相同 ⇒ 只要有一列错位就当场红；而**第八列 `EntryMazeOfDimensions`
        //                 在线上 DDL 里不存在** ⇒ 我方 `ReadEntry` 走「缺列 ⇒ 0xFF」支，原版的列块尾部也有同一个
        //                 0xFF 兜底 ⇒ `[24]` 是不是 FF 就是这条兜底的判据。
        //   ec-00-norow   无行 ⇒ flag=0。★ 这是在**直接量测在位实现自己登记的那条「诚实边界」**：
        //                 注释写「原版此处是未初始化栈、全 0 只是与原版观测等价的确定性取值、不是字面字节」。
        //                 ★★ 2026-11-01 用 11 个独立进程把这句话证实了（见下面 ④）⇒ 列块不进窗口，
        //                 本支的判据只剩 `[16]=0` 与帧头/回显/长度。
        //   ec-01-insert  无行 + EventType=2 ⇒ 原版 INSERT（列名表里**带着那根不存在的 `EntryMazeOfDimensions`**）
        //                 再 UPDATE。⇒ 这条例量的正是「0xEC/01 的建行支在发行 schema 上是不是死支」，
        //                 与 `0x0B` 同性质；期望先按「能建行」钉，跑出来不是就把实测值写回账面。
        //   ec-01-update  有行 + EventType=0 Count=9 ⇒ UPDATE 单列，其余六列必须**原样保留**（这是本支的主判据）
        //   ec-01-unk     EventType=9（>7）⇒ 原版只记 `EventType Unk` 日志、不写库 ⇒ 库里一动不动
        // ★ 2026-11-01 首跑的三条实测（6 个独立进程，`20261101-031222_ec5013` + `031446_cac2b2` +
        //   `031506_3dac65` + `031526_752d8f` + `031548_217a08` + `031609_3ce966`）：
        //   ① 有行支 `[17..24]` 六进程**逐位稳定** = `01 02 03 04 05 06 07 FF` ⇒ 七列按列名取值全对，
        //      且第八列 `EntryMazeOfDimensions`（发行备份只有 7 根 `Entry%` 列，`fixture.json.tableBefore=7`）
        //      两侧都给 `0xFF` ⇒ 在位注释「缺列 ⇒ 0xFF 兜底」**由原版库证实**。
        //   ② `[25..27]` 与无行支的 `[24]` 是**指针残骸**：`[25]` 六进程给 `18/1A/1F/49/CB/D3`、
        //      `[26]` 给 `7A/99/B3/BA/C6/F8`、`[24]`（无行支）给 `70/80/90/90/C0/F0`，只有 `[27]` 恒 `05`
        //      ⇒ 典型的 ASLR 堆指针低四字节 ⇒ 判据①：**收窗**（有行支排 `[25..27]`，无行支再排 `[24]`）。
        //      ⚠ `[27]=05` 虽然六进程稳定，但它和前三字节同属一个指针 ⇒ 判据②不过自洽关 ⇒ 一并收，不复制。
        //   ③ `ec-01-insert` 两侧终态都是**空表**（`diffs` 为空、`stateEqual=true`）⇒ 原版那条 INSERT 的列名表里
        //      带着发行 schema **不存在的** `EntryMazeOfDimensions` ⇒ **建行支在原版就是死支**（与 `0x0B` 同性质）；
        //      我方写的是同一张列名表 ⇒ 同形。判据从「预期能建行」改成实测的「一动不动」，
        //      账面登记见总账 §四。有行支（`ec-01-update`）不受影响，照常落库。
        // ★ 2026-11-01 第二次取样（累计 **11 个独立原版进程**，到 `20261101-041148_9d5915` 为止）改了两处窗口：
        //   ④ `[10..11]`：有行支 11 进程里 **10 次 `00 00`、1 次 `D3 05`**（同一进程的无行支也同时拿到
        //      `D3 05` ⇒ 同一个未初始化槽被两条帧复用）⇒ 按判据①不稳定 = 未初始化 ⇒ 两支都收掉这两位。
        //      ⚠ 这和 `0xEE/01` 的 `[10..11]`（11 进程恒 `FF FF`，但判据②自洽关不过 ⇒ 判残留、我方保持 0、
        //      **入窗不收位** 的处置**不是同一类**：本支实测会跳，只能收。
        //   ⑤ 无行支的 `[17..23]` 列块：11 进程里 10 次全 0、1 次给出**上一行查询的值** `01..07`，
        //      而那一轮该进程的 `fixture.json` 终态是 `[]`（库里确实没有行）⇒ 原版无行支把**上一次结果集
        //      的缓冲**当本帧内容发出来了（`[16]` 仍写 0 表示无行）。⇒ 这几位是未初始化/残留，按判据①收窗；
        //      我方写确定性 0 不动，账面把「原版无行支会漏上一结果」记进总账 §四（客户端本来就不该读这几位）。
        foreach (var (suffix, sub, eventType, count, seeded) in new (string, byte, byte, byte, bool)[]
                 {
                     ("ec-00-row", 0x00, 0, 0, true), ("ec-00-norow", 0x00, 0, 0, false),
                     ("ec-01-insert", 0x01, 2, 6, false), ("ec-01-update", 0x01, 0, 9, true),
                     ("ec-01-unk", 0x01, 9, 5, true),
                 })
        {
            byte subHead = sub, type = eventType, val = count;
            bool hasRow = seeded;
            cases.Add(new(suffix, "entry limit " + suffix, 0xEC, subHead, subHead == 0 ? 28 : 0,
                _ =>
                {
                    byte[] f = Frame(0xEC, subHead, 40);
                    for (int i = 10; i < 40; i++) f[i] = (byte)(0x30 + i % 6);   // 先铺图案，再写字段
                    NameAt(f, 16, EntryName);
                    f[27] = type; f[28] = val;
                    BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(32), FixtureGensIndex);
                    return f;
                },
                subHead == 0
                    ? (hasRow ? CoverAll(28, 10, 11, 25, 26, 27)
                              : CoverAll(28, 10, 11, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27))
                    : Array.Empty<(int, int)>(),
                subHead == 0 ? (Func<byte[], bool>)(f => f[16] == (hasRow ? (byte)1 : (byte)0)) : null,
                State: ReadEntryState,
                Initial: (_, state) => EntryValuesMatch(state, hasRow ? EntrySeeded : Array.Empty<int>()),
                Post: subHead == 0
                    ? (_, json) => EntryJsonMatches(json, hasRow ? EntrySeeded : Array.Empty<int>())
                    : suffix switch
                    {
                        // 建行支：实测两侧都**没建成行**（原版 INSERT 点名不存在的 `EntryMazeOfDimensions`）⇒
                        // 判据钉的是实测的同形终态，不是「应该能建行」。
                        "ec-01-insert" => (_, json) => EntryJsonMatches(json, Array.Empty<int>()),
                        "ec-01-update" => (_, json) => EntryJsonMatches(json, new[] { 9, 2, 3, 4, 5, 6, 7 }),
                        "ec-01-unk" => (_, json) => EntryJsonMatches(json, EntrySeeded),
                        _ => (_, _) => false,
                    },
                ExpectReply: subHead == 0));
        }
        // 0x75/01 神器整表替换（**零回帧**，表 `ArtifactSystem`，PK = (CharacterIndex, Slot)）：
        //   请求 `Account str@12 · Name str@23 · count i32@36 · CharacterIndex i64@40`，
        //   行从 [48+29i] 起：`GroupIndex u8 · Slot u8 · Level u8 · Color u8 · ItemInfo 25B` ⇒ 行跨 29B。
        //   原版先 `DELETE … WHERE CharacterIndex`，再按 count 逐行 INSERT。
        //   75-01-two    3 行预置 → 下发 2 行（slot 5/6）⇒ 终态必须**恰好**是这两行，含 25B blob 逐字节
        //   75-01-empty  下发 count=0 ⇒ 纯 DELETE，终态零行（「清空」这条支最容易做成「不动」而看不出来）
        //   blob 里刻意放 0x00 / 0xFF / 0x80 / 0x27：文本绑定会把 0x27 当引号、0x00 当截断 ⇒ 这两字节是
        //   「假绿探测器」，与 `7c-*` 那族的槽区夹具同一手法。
        byte[] ArtifactSaveRequest(int count, params (int Group, int Slot, int Level, int Color)[] rows)
        {
            int len = count == 0 ? 52 : 52 + 29 * (count - 1) + 25;   // count=0 时不需要行体，52B 足够
            byte[] f = Frame(0x75, 0x01, len);
            for (int i = 10; i < len; i++) f[i] = (byte)(0x40 + i % 7);   // 先铺图案，再写字段与 blob
            NameAt(f, 12, FixtureAccount); NameAt(f, 23, ArtifactName);
            BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(36), count);
            BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(40), FixtureGensIndex);
            for (int i = 0; i < rows.Length; i++)
            {
                f[48 + 29 * i] = (byte)rows[i].Group;
                f[49 + 29 * i] = (byte)rows[i].Slot;
                f[50 + 29 * i] = (byte)rows[i].Level;
                f[51 + 29 * i] = (byte)rows[i].Color;
                ArtifactBlob(i).CopyTo(f, 52 + 29 * i);
            }
            return f;
        }
        cases.Add(new("75-01-two", "artifact save two rows", 0x75, 0x01, 0,
            _ => ArtifactSaveRequest(2, (1, 5, 3, 2), (2, 6, 4, 1)), Array.Empty<(int, int)>(), null,
            State: ReadArtifactState,
            Initial: (_, state) => ArtifactMatches(state, ArtifactSeededRows()),
            Post: (_, json) => ArtifactJsonMatches(json,
                new[] { ArtifactRowAt(5, 1, 3, 2, 0), ArtifactRowAt(6, 2, 4, 1, 1) }),
            ExpectReply: false));
        cases.Add(new("75-01-empty", "artifact save clears all", 0x75, 0x01, 0,
            _ => ArtifactSaveRequest(0), Array.Empty<(int, int)>(), null,
            State: ReadArtifactState,
            Initial: (_, state) => ArtifactMatches(state, ArtifactSeededRows()),
            Post: (_, json) => ArtifactJsonMatches(json, Array.Empty<ArtifactRow>()),
            ExpectReply: false));
        // ⚠ 本轮用一支**临时探针**量过 `count` 越界支（发 count=99 而帧只容得下 2 行；探针跑完即删，
        //   不留在目录里 —— 两侧终态必然不等，留着一支永远红的例不是判据）：
        //   原版 `DELETE` 之后照常跑 99 次循环，把**帧外的自身内存**当行写库 ⇒ 实测落 22 行
        //   （其余因 PK(CharacterIndex+Slot) 撞号失败），其中一行的 ItemInfo 里能看见 UTF-16 文本字节；
        //   我方 count 门整支不执行 ⇒ 库里三行原样未动。证据 `build/ds-native-ab/20261101-033948_ce8674/`。
        //   ⇒ 与 `0x07` 闸门、D-2/D-3 同一类：**有意强于原版，不进 A/B**，登记见总账 §四；
        //     我方这支的行为由 `SelfTest.BatchX` 的 X17（count 门 + 事务 + 25B 二进制绑定）钉住。
        // 0x18/34 与 0x27/02 —— 两张同构的周期道具表（`CashShopPeriodicItem` / `MuunPeriodItem`，
        // 列都是 `ItemSerial int PK + Time int NULL`），两支都是「**逐条 probe → 有行 UPDATE Time / 无行 INSERT**」
        // 的循环，`count = req[23]`、条目 8B 步长从 [24] 起（serial i32 · time i32），**不回包**。
        //   *-mixed  三条一次发：第 1 条库里已有（⇒ 走 UPDATE 支）、第 2/3 条没有（⇒ 走 INSERT 支）
        //            ⇒ 一支同时钉住两条分支 + 8B 步长（步长错一条就会把 time 当 serial 写）
        //   *-none   count=0 ⇒ 一条都不动（防「循环条件写成 <=」或「无条目也发一条」）
        byte[] PeriodicRequest(byte head, byte sub, params (int Serial, int Time)[] items)
        {
            byte[] f = Frame(head, sub, items.Length == 0 ? 32 : 24 + 8 * items.Length);
            for (int i = 10; i < f.Length; i++) f[i] = (byte)(0x20 + i % 8);   // 先铺图案，再写 count 与条目
            f[23] = (byte)items.Length;
            for (int i = 0; i < items.Length; i++)
            {
                BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(24 + 8 * i), items[i].Serial);
                BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(28 + 8 * i), items[i].Time);
            }
            return f;
        }
        (int, int)[] PeriodicSent = [(PeriodSerial1, 4000), (PeriodSerial2, 5000), (PeriodSerial3, 6000)];
        foreach (var (head, sub, table, idPrefix) in new (byte, byte, string, string)[]
                 { (0x18, 0x34, "CashShopPeriodicItem", "18-34"), (0x27, 0x02, "MuunPeriodItem", "27-02") })
        {
            byte h = head, s = sub; string prefix = idPrefix;
            cases.Add(new(prefix + "-mixed", "periodic upsert " + table, h, s, 0,
                _ => PeriodicRequest(h, s, PeriodicSent[0], PeriodicSent[1], PeriodicSent[2]),
                Array.Empty<(int, int)>(), null,
                State: (item, db, ct) => ReadPeriodicState(table, item, db, ct),
                Initial: (_, state) => PeriodicMatches(state, [(PeriodSerial1, PeriodicTimeSeeded)]),
                Post: (_, json) => PeriodicJsonMatches(json, PeriodicSent),
                ExpectReply: false));
            cases.Add(new(prefix + "-none", "periodic upsert zero count " + table, h, s, 0,
                _ => PeriodicRequest(h, s), Array.Empty<(int, int)>(), null,
                State: (item, db, ct) => ReadPeriodicState(table, item, db, ct),
                Initial: (_, state) => PeriodicMatches(state, [(PeriodSerial1, PeriodicTimeSeeded)]),
                Post: (_, json) => PeriodicJsonMatches(json, [(PeriodSerial1, PeriodicTimeSeeded)]),
                ExpectReply: false));
        }
        // 0x80/00 城堡总信息 · 0x82 NPC 列表 · 0x81 两者合体（★ 本族此前**一条真库对拍都没有**：
        //   旧账面那句「0x80/00 有行·无行 64B 逐字节一致」出自另一层证据，不是 NativeAB —— 目录里根本没有 80-/81-/82- 例）。
        //   请求公共布局：`MapSvrGroup u16@10 · CastleEventCycle i32@12`；两支 SP 与两张表都在发行备份里（探针定夺）。
        //   六支的形状：
        //     80-00-row    夹具用**固定日期**预置 97 组 ⇒ 帧里 6 个 DATEPART 字节是确定值，逐个钉；
        //                  MONEY 取 123456.78（带小数）⇒ 「money 原生存法 1234567800」与「Convert.ToInt64 截断 123456」
        //                  这两种读法在 [42..49] 上必然不同 ⇒ 该位**不进 Contract**、只由整帧窗口判，跑完再归类。
        //     80-00-first  SP 体内 `IF NOT EXISTS ⇒ INSERT 今天那行 + FIRST_CREATE=1` ⇒ 所谓「无行支」在原版**不存在**，
        //                  永远有行；本支钉 FIRST_CREATE 低 16 位（分发器只拷 46 字节 ⇒ 高 2 字节被 64B 截断）。
        //     82-00-rows   97 组预置两条 NPC（九个字段两两不同 ⇒ 列错位/步长错当场红），回 28+28×2=84B。
        //     82-00-norow  无行 ⇒ 28B 空头、`[24..27]`=0、`[12..15]`=1（查询成功本身才算 1，与行数无关）。
        //     81-00-row    合体帧 72+28×2=128B ⇒ ★ 本例的真正目的：把总账 §二 那条「`[37..63]` 尾部与 MONEY 在 [40]
        //                  而非 [42] 仅来自反编译抄录、未对拍」的未定项**直接量掉**。
        //     81-00-first  只有自建总信息、无 NPC ⇒ 72B、count=0、FIRST_CREATE=1。
        // ★ 首跑（`20261101-051611_f03aa7`）判出**三条我方缺陷**，均已改码：
        //   ① `0x80/00` 的**整段尾部偏移早了 2 字节**：旧抄录写 MONEY 在 [42..49]、税率在 [50/54/58]、
        //      FIRST_CREATE 只上线低 16 位 @ [62..63]；实测原版是 MONEY [40..47] · 税率 [48/52/56] ·
        //      FIRST_CREATE **完整 i32 @ [60..63]** ⇒ 与 `0x81` 用的就是同一份结构块，两个 head 归一。
        //   ② **`money` 列被四舍五入了**：库里 123456.78 ⇒ 原版发 123456（向零截断），`Convert.ToInt64(decimal)`
        //      给 123457 ⇒ 帧上逐位可见。改成 `TruncateToInteger`（`0x80` 与 `0x81` 两处读法一起）。
        //   ③ **回帧 [10..11] 不回显**：`0x81`/`0x82` 实测原版那里恒 0（组号只落 [16..17]），而旧实现把
        //      req[10..11] 抄了过去 ⇒ `82-*` 两支整帧 84/28 位里**只有 [10] 这一位不同**，其余逐字节相同
        //      （NPC 记录九个字段、28B 步长、count 位置一次全验过）。未实测的 0x83/0x84/0x85 保留原行为。
        // ★ `*-first` 两支排除 [30..36]（公会名区间的后 7 字节），证据是**同一条例两种跑法的对照**，不是注释：
        //      与 `80-00-row` 同进程按目录序跑（`20261101-051611_f03aa7`）⇒ 原版这里给 `42 53 69 65 67 65 41`
        //      = **上一帧公会名 "ABSiegeA" 去掉首字符**；单独只跑 first 支（`20261101-051955_f7cb7e`）⇒ 同一位全 `00`。
        //      ⇒ 值随「这个进程先前处理过什么」变 ⇒ 未初始化/残留，按判据①收窗（`[29]` 与 `[37]` 两种跑法都是
        //      `00` ⇒ 留在窗口里）。我方保持 0，不复制上一帧的名字。
        byte[] SiegeRequest(byte head, byte sub, int group, int cycle)
        {
            byte[] f = Frame(head, sub, 24);
            for (int i = 10; i < 24; i++) f[i] = (byte)(0x40 + i % 4);   // 先铺图案，再写组号与周期
            BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(10), (ushort)group);
            BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(12), cycle);
            return f;
        }
        static bool SiegeDates(byte[] f, int o) =>
            BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(o, 2)) == SiegeSYear
            && f[o + 2] == SiegeSMonth && f[o + 3] == SiegeSDay
            && BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(o + 4, 2)) == SiegeEYear
            && f[o + 6] == SiegeEMonth && f[o + 7] == SiegeEDay;
        static bool SiegeGuild(byte[] f, int o) =>
            System.Text.Encoding.ASCII.GetString(f, o, 8) == SiegeOwnerGuild;
        cases.Add(new("80-00-row", "siege total info with seeded row", 0x80, 0x00, 64,
            _ => SiegeRequest(0x80, 0x00, SiegeGroup, 14), CoverAll(64),
            f => BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(12)) == 1
                && BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(16)) == SiegeGroup
                && SiegeDates(f, 18) && f[26] == 1 && f[27] == 0 && f[28] == 1
                && SiegeGuild(f, 29) && f[37] == 0
                && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(48)) == SiegeTaxChaos
                && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(52)) == SiegeTaxStore
                && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(56)) == SiegeTaxHunt
                && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(60)) == 0));
        cases.Add(new("80-00-first", "siege total info self-created row", 0x80, 0x00, 64,
            _ => SiegeRequest(0x80, 0x00, SiegeGroupFresh, 14), CoverAll(64, 30, 31, 32, 33, 34, 35, 36),
            f => BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(12)) == 1
                && f[26] == 0 && f[27] == 0 && f[28] == 0 && f[29] == 0
                && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(48)) == 0
                && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(52)) == 0
                && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(56)) == 0
                && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(60)) == 1,
            State: ReadSiegeFreshRow,
            Initial: (_, state) => EntryValuesMatch(state, [0]),
            Post: (_, json) => EntryJsonMatches(json, [1])));
        cases.Add(new("82-00-rows", "siege npc list two rows", 0x82, 0x00, 84,
            _ => SiegeRequest(0x82, 0x00, SiegeGroup, 0), CoverAll(84),
            f => BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(12)) == 1
                && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(24)) == 2
                && SiegeNpcRows[0].Matches(f, 28) && SiegeNpcRows[1].Matches(f, 56)));
        cases.Add(new("82-00-norow", "siege npc list without rows", 0x82, 0x00, 28,
            _ => SiegeRequest(0x82, 0x00, SiegeGroupFresh, 0), CoverAll(28),
            f => BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(12)) == 1
                && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(24)) == 0));
        cases.Add(new("81-00-row", "siege combined total info and npc", 0x81, 0x00, 128,
            _ => SiegeRequest(0x81, 0x00, SiegeGroup, 14), CoverAll(128),
            f => BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(12)) == 1
                && SiegeDates(f, 18) && SiegeGuild(f, 29)
                && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(48)) == SiegeTaxChaos
                && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(52)) == SiegeTaxStore
                && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(56)) == SiegeTaxHunt
                && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(60)) == 0
                && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(64)) == 2
                && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(68)) == 0
                && SiegeNpcRows[0].Matches(f, 72) && SiegeNpcRows[1].Matches(f, 100)));
        cases.Add(new("81-00-first", "siege combined with self-created row only", 0x81, 0x00, 72,
            _ => SiegeRequest(0x81, 0x00, SiegeGroupFresh, 14), CoverAll(72, 30, 31, 32, 33, 34, 35, 36),
            f => BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(12)) == 1
                && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(60)) == 1
                && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(64)) == 0,
            State: ReadSiegeFreshRow,
            Initial: (_, state) => EntryValuesMatch(state, [0]),
            Post: (_, json) => EntryJsonMatches(json, [1])));
        // 0x80/06 税率信息（`EXEC WZ_CS_GetCastleTaxInfo`，辅助 `sub_140017FA0`）—— ★ 这一支是
        //   「money 列向零截断」那条缺陷的**第二个现场**：同一根 `MuCastle_DATA.MONEY`，夹具给 123456.78，
        //   原版 `atoi64(文本绑定)` ⇒ 123456，而共用读数 `CSiegeOwnerGuildMasterHandler.ReadInt64` 用的是
        //   `Convert.ToInt64(decimal)` ⇒ 123457（2026-11-01 按 §四「其余站点逐个量过」查出并改码：
        //   上一轮只在 0x80/00 与 0x81 两处改了截断方向，这个被 0x80/06 与 0x80/08 共用的助手漏在外面）。
        //   ⚠ 辅助在无行/SQL 失败时 **return 1 且一字节不写** ⇒ 帧 [24..43] 全是缓冲区状态：
        //      实测 [32..35] 与 [40..43] 在 5 个独立进程里给出**五个各不相同**的 `0x05??????`（指针残骸），
        //      [24..31] 5/5 恰好给 0 ⇒ 整段 [24..43] 收窗（不得称「原版此处写 0」），我方保持确定性 0。
        //   ⚠ [10..11] 与 [19] 两支都收出窗口（5 进程分布：tax 支 [10]=AB/80/00/A2 四值、[11]=05×3/00×2、
        //      [19]=40×3/00×2；norow 支 [10]=AB/80/AF/C5/A2 五值、[11] 恒 05、[19] 恒 40）⇒ 按判据①属未初始化；
        //      [11]/[19] 虽在 norow 支里稳定，但与同簇的 [10] 同属一个量（指针的高位字节），自洽关不过
        //      ⇒ 一并收窗不复制（与 `0xEC/00` 那条「`[27]` 六进程恒 05 却不该复制」同一处置）。
        cases.Add(new("80-06-tax", "siege tax info with seeded money row", 0x80, 0x06, 48,
            _ => SiegeRequest(0x80, 0x06, SiegeGroup, 14), CoverAll(48, 10, 11, 19),
            f => BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(12)) == 1
                && BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(16)) == SiegeGroup
                && BinaryPrimitives.ReadInt64LittleEndian(f.AsSpan(24)) == 123456L   // 向零截断，不是 123457
                && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(32)) == SiegeTaxChaos
                && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(36)) == SiegeTaxStore
                && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(40)) == SiegeTaxHunt));
        cases.Add(new("80-06-norow", "siege tax info without row", 0x80, 0x06, 48,
            _ => SiegeRequest(0x80, 0x06, SiegeGroupFresh, 14),
            CoverAll(48, 10, 11, 19, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43),
            f => BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(12)) == 0
                && BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(16)) == SiegeGroupFresh));
        // ── 0x04 选角名字槽门（原版 `sub_1400210D0:235-255`）────────────────────────
        //   请求 44B：账号 `str@12` · 名字槽 `[32..42]`（11B）。原版在主角色 SELECT **之前**
        //   对这个名字槽**全宽**逐字节查位图 0x8500000000（bit32/34/39 ⇒ 0x20/0x22/0x27），
        //   循环固定跑满 11 次、**不在 NUL 处收口**；命中即 :248 置 `[43]=0` 并 goto LABEL_303
        //   ⇒ 主 SELECT 不执行，但主帧照发、`feature37` 的 Ban 尾链照走。
        //   ★ 夹具把「库里真实存在的那个名字」NUL 收尾后再在槽尾补禁字节 ⇒ 无门禁的实现
        //     会命中角色并回 `[43]=1` + 写 `GameIDC`，有门禁的实现回 0 且不写库 ⇒ 例本身可判别。
        //   ★2026-11-02 窗口从 [0..43] 扩到**整帧**：四支 `04-*` 此前把 `[44..9151]`（36608 字节）
        //     整段挂着不比，是总账里最大的一块暗角。现在按 11 轮独立原版进程实测逐位定表：
        //     下标 i≥44 只要「11 轮取值不全相同」或「最新一轮两侧不同」就收进 `Residue9152`，
        //     其余每一位都真参与比较 ⇒ 成功支比 **8636 位**、三支拒绝支各比 7829~7994 位。
        //     收掉那两段能指名道姓：`[4000..4060]` 是原版把 DS 自己的日志行
        //     `[ServerManager][N] ServerInfo (NativeAB###) (port) (###) (0)` 写进了同一块发送缓冲；
        //     6328/7448 往后按 8 字节步长散布的位置按小端读是 0x7FFB… 的进程内指针。
        //     两类都不是列数据，任何不外泄内存的实现都写不出来 ⇒ 判不可模型化，表连证据一起进仓库
        //     （`Program.Residue9152.cs` + `residue_9152.json`），不是拿注释随手收窗。
        static byte[] SelectRequest(byte forbiddenAt, int slotIndex)
        {
            byte[] f = Frame(0x04, 0, 44);
            Text(f, 12, FixtureAccount); f[22] = 0;
            Text(f, 32, SelectCharacter); f[32 + SelectCharacter.Length] = 0;
            if (forbiddenAt != 0) f[slotIndex] = forbiddenAt;
            return f;
        }
        (string id, byte forbidden, int at)[] selectGates =
            [("04-space", 0x20, 40), ("04-dquote", 0x22, 41), ("04-squote", 0x27, 42)];
        foreach ((string id, byte forbidden, int at) in selectGates)
        {
            byte forbiddenByte = forbidden;
            int slotPos = at;
            cases.Add(new(id, $"0x04 name slot byte 0x{forbidden:X2} at [{at}] rejected", 0x04, 0, 9152,
                _ => SelectRequest(forbiddenByte, slotPos),
                CoverAll(9152, Residue9152(id)),
                f => f[43] == 0 && f[slotPos] == forbiddenByte
                     && System.Text.Encoding.ASCII.GetString(f, 32, SelectCharacter.Length) == SelectCharacter,
                State: ReadSelectGameIdc,
                Initial: (_, state) => GameIdcEmpty(state),
                Post: (_, json) => GameIdcEmpty(json)));
        }
        // 同一条夹具、槽里一字节不补 ⇒ 名字照旧命中（钉「门没有把正常名一并拒掉」）。
        // 与三支拒案唯一差别就是那个禁字节，所以两支合起来才是「门存在且只拒该拒的」。
        cases.Add(new("04-normal", "0x04 select with a clean name slot still loads", 0x04, 0, 9152,
            _ => SelectRequest(0, 0),
            CoverAll(9152, Residue9152("04-normal")),
            f => f[43] == 1 && System.Text.Encoding.ASCII.GetString(f, 32, SelectCharacter.Length) == SelectCharacter,
            State: ReadSelectGameIdc,
            Initial: (_, state) => GameIdcEmpty(state),
            Post: (_, json) => GameIdcNamed(json, SelectCharacter)));
        // ── 0x10/52·54 PlayTime（2026-11-04 新增，钉总账 D-08 的原版对拍档）─────────
        //   原版 `sub_140061560`(0x52, 56B) / `sub_140061870`(0x54, 40B) 的**发帧腿都在
        //   exec 失败/无行的 if/else 之外** ⇒ 三条路（有行/无行/库坏）都必须回帧；
        //   0x54 的第三条腿还先 `UPDATE rewardState=0` 再回 0，且**不判这条 UPDATE 的结果**。
        //   窗口只取伪码里确有写点的段：[10..20]/[32..35] 回显、[36] 状态、0x52 的
        //   [37]/[38]/[40..47]/[48] 四字段；[39] 与 [49..55] 原版不写 ⇒ 不入窗。
        static byte[] PlayTimeRequest(byte sub)
        {
            byte[] f = Frame(0x10, sub, 56);
            for (int i = 10; i < 36; i++) f[i] = (byte)(0x40 + i % 9);
            BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(40, 8), 9270027);
            return f;
        }
        cases.Add(new("10-52-row", "0x10/52 playtime row read (56B)", 0x10, 0x52, 56,
            _ => PlayTimeRequest(0x52),
            new[] { (10, 11), (32, 7), (40, 8), (48, 1) },
            f => f[36] == 0 && f[37] == 3 && f[38] == 1 && f[48] == 1
                 && BinaryPrimitives.ReadInt64LittleEndian(f.AsSpan(40, 8)) == 7,
            State: ReadPlayTimeReward,
            Initial: (_, state) => PlayTimeReward(state, 1),
            Post: (_, json) => PlayTimeReward(json, 1)));
        cases.Add(new("10-54-claim", "0x10/54 completed+rewarded -> state 0 and rewardState written back",
            0x10, 0x54, 40,
            _ => PlayTimeRequest(0x54),
            new[] { (10, 11), (32, 5) },
            f => f[36] == 0,
            State: ReadPlayTimeReward,
            Initial: (_, state) => PlayTimeReward(state, 1),
            Post: (_, json) => PlayTimeRewardJson(json)));

        // ── 0x0A 名字校验（原版分发器 `case 0xA` 内联，48B 恒回）────────────────────

        //   分发器体里只有「位图门 → BadSyntax 子串表 → [43]=1/0」，**一条 SQL 都不发**，
        //   所以这族既量名字槽宽度，也量整帧形状。
        //   ★ 本族首跑同时是 2026-11-02 那条「双头帧」缺陷的判别器：旧代码把这个 48B **整帧**数组
        //     交给 `SendFrameAsync(head,sub,payload)`，而那个重载会再拼 10 字节头 ⇒ 上线 58B、
        //     回显落 [20..52]、结果落 [53]。改成 `SendFrameAsDevsAsync` 后才是原版的 48B/[43]。
        //   ⚠ 窗口收 [23] 与 [44..47]：伪码里 case 0xA 的回显是 [10..11]/[12..19]/[19..22]/
        //     [24..31]/[32..39]/[39..42] 六段，**[23] 一字节不写**；[44..47] 在 [43] 之后也没有写入点
        //     ⇒ 两处都是原栈残留，不复制、不比较（我方确定写 0）。
        static byte[] NameCheckRequest(byte forbiddenAt, int slotIndex)
        {
            byte[] f = Frame(0x0A, 0, 44);
            Text(f, 12, FixtureAccount); f[22] = 0;
            Text(f, 32, SelectCharacter); f[32 + SelectCharacter.Length] = 0;
            if (forbiddenAt != 0) f[slotIndex] = forbiddenAt;
            return f;
        }
        cases.Add(new("0a-clean", "0x0A accepts a clean name slot", 0x0A, 0, 48,
            _ => NameCheckRequest(0, 0), CoverAll(48, 23, 44, 45, 46, 47),
            f => f[43] == 0 && System.Text.Encoding.ASCII.GetString(f, 32, SelectCharacter.Length) == SelectCharacter));
        foreach ((string id, byte forbidden, int at) in selectGates)
        {
            byte forbiddenByte = forbidden;
            int slotPos = at;
            cases.Add(new("0a-" + id[3..], $"0x0A rejects name slot byte 0x{forbidden:X2} at [{at}]", 0x0A, 0, 48,
                _ => NameCheckRequest(forbiddenByte, slotPos), CoverAll(48, 23, 44, 45, 46, 47),
                f => f[43] == 1 && f[slotPos] == forbiddenByte
                     && System.Text.Encoding.ASCII.GetString(f, 32, SelectCharacter.Length) == SelectCharacter));
        }
        // ── 0x02 建角名字槽门（原版 `sub_140020280`，与选角同形但**在函数最前**）──────────
        //   原版命中禁字节 ⇒ `n2 = 0` 后 `sub_1400772F0(conn, &n56, 80)`：**80B 帧照发**，
        //   `SELECT/INSERT` 一条不发 ⇒ 角色不会被建。响应缓冲区在这条支只有 [0..43] 有写入点
        //   （[0] 0x38 / [1..4] 长度 / [10..11]·[12..19]·[19..22]·[24..31]·[32..42] 回显 / [43] 结果），
        //   ★2026-11-02 更正：`[44..71]` 其实是**两支都写**的内容（`[44]`=槽、`[45]`=type 回显、
        //   `[46..61]`=FF×16、`[62..69]`=-1、`[70..71]`=1），只有成功支才写的 `[72..75]`（建角计数）
        //   与从不写的 `[76..79]` 是栈垫 ⇒ 拒案窗口从「只比 [0..43]」改成比 `[0..71]`，
        //   并新增 `02-created` 把成功支也比到 `[0..75]`（挂账清掉）。
        //   判别式同 `04-*`：夹具给一个**十个槽全空**的账号档 ⇒ 没有门禁的实现会真的建角并把
        //   结果写成成功（[43]≠0），当场与原版不等；三支与「槽尾全 0」的唯一差别就是那一个禁字节。
        foreach ((string id, byte forbidden, int at) in selectGates)
        {
            byte forbiddenByte = forbidden;
            int slotPos = at;
            cases.Add(new("02-" + id[3..], $"0x02 create rejected by name slot byte 0x{forbidden:X2} at [{at}]", 0x02, 0, 80,
                _ =>
                {
                    byte[] f = Frame(0x02, 0, 48);
                    Text(f, 12, FixtureAccount); f[22] = 0;
                    Text(f, 32, CreateCharacter); f[32 + CreateCharacter.Length] = 0;
                    f[slotPos] = forbiddenByte;
                    f[43] = 0;                                    // type = 0（原版从 [43] 取职业）
                    return f;
                },
                //   窗口按**原版栈布局**定，不再整段收 [44..79]：回帧基址 = rsp+0x60
                //   （`sub_1400772F0(conn, &n56, 80)`，字段 `v47`@A6→[70..71]、`v56`@A8→[72..75] 反推），
                //   两支都写的字段是 [0..9]/[10..11]/[12..22]/[19..22]/[24..31]/[32..42]/[43]=结果/
                //   [44]=槽(拒支恒 0)/[45]=type 回显/[46..61]=FF×16/[62..69]=-1/[70..71]=1；
                //   `v56`(建角计数) 只在成功支赋值 ⇒ 拒支的 [72..75] 与从不写的 [76..79] 是栈垫 ⇒ 收这 8 位。
                CoverAll(80, 72, 73, 74, 75, 76, 77, 78, 79),
                f => f[43] == 0 && f[slotPos] == forbiddenByte
                     && System.Text.Encoding.ASCII.GetString(f, 32, CreateCharacter.Length) == CreateCharacter,
                State: ReadCreatedCharacterCount,
                Initial: (_, state) => CreatedNone(state),
                Post: (_, json) => CreatedNone(json)));
        }
        // ── `0x02` 建角**成功支**的 80B 全帧（2026-11-02 开项：以前三支 `02-*` 全是拒案，成功支整条没进过台架）──
        //   夹具给十个槽全空的账号档 ⇒ 建角必然走成功支；判据三条并列：整帧 80B 入窗、
        //   库终态恰好一行、两侧终态互相相等。首轮就整帧全等（无需收窗），见下面窗口的注。
        cases.Add(new("02-created", "0x02 create succeeds and its full 80-byte reply matches", 0x02, 0, 80,
            _ =>
            {
                byte[] f = Frame(0x02, 0, 48);
                Text(f, 12, FixtureAccount); f[22] = 0;
                Text(f, 32, CreateCharacter); f[32 + CreateCharacter.Length] = 0;
                f[43] = 0;                                    // type = 0
                return f;
            },
            //   ★首跑就把「成功支 [43] 该是几」这条一直没实测过的语义钉死了：四个独立原版进程
            //   （`20261102-041625_9a6ce6`/`041646_e75245`/`041705_c06f79`/`041724_ce6b8a`）都给
            //   `[43]=01` ⇒ **成功支的结果旗是 1**；而三支拒案（`02-space/dquote/squote`）实测是 0。
            //   另外整帧 [44..79] 也是**确定内容**不是残值：`[46..71]` 是一串 0xFF、`[72..74]=01 00 01`，
            //   四轮逐位相同且与我方一致 ⇒ 80B 全帧第一次整帧入窗就全等（`differences.main` 四轮都空）。
            //   成功支只收从不写的 [76..79]（`v56`@rsp+A8 占到 [72..75]，`v57`@rsp+B0 起是别的变量，
            //   中间这 4 字节原版**任何支都不写**）：两种进程上下文实测同一位 [76] 冷进程给 00、
            //   长跑 suite 给 01（`20261102-041625_9a6ce6` 等 5 轮 vs `20261102-041913_89223f`）⇒ 栈垫。
            CoverAll(80, 76, 77, 78, 79),
            f => f.Length == 80 && f[43] == 1
                 && System.Text.Encoding.ASCII.GetString(f, 32, CreateCharacter.Length) == CreateCharacter,
            State: async (_, db, ct) => (object?)await ReadAccountSlots(db, FixtureAccount, ct),
            Initial: (_, state) => CreatedSlotsEmpty(state),
            Post: (_, json) => CreatedSlotsFilled(json)));
        // ── 0x28 map A 缓存对拍（★ 2026-11-02 开项，2026-11-02 晚定案入库）───────────────
        //   用 `Prelude`（被测请求同会话的前置帧序列）把 map A 填到非空，再测 `0x28/00` 第 1 页。
        //   先造的 `28-browse-two`（双注册→双行）拿到 4 轮独立原版进程（首跑 20261102-021532_57ae7b +
        //   `20261102-0218*`×3）：分页算式/行数/小写键 Ordinal 序（ABMAPA 先于 ABMAPB）与名字三段
        //   **逐位相同**，差异只剩每行同样几处 + 帧头 [23]/[43]。按「稳定而两侧不同 = 真缺口」
        //   不许收窗冒充 ⇒ 双行支不进目录，另造单行标记支 `28-browse-one` 一次问完两件事，
        //   量到的两处落点错误已按定案改码（`BuildRecAFromReq02`），双行支的其余差异位
        //   经同一台架复测判为**复用缓冲残值**（单行会话里原版同为 0）⇒ 不建模、不收窗。
        static byte[] RegisterRecARequest(string name1, string name2, string name3)
        {
            byte[] f = Frame(0x28, 0x02, 250);
            for (int i = 10; i < f.Length; i++) f[i] = (byte)(i % 7);   // 先铺图案，再按偏移写三根名字
            NameAt(f, 32, name1);   // rec[0..10]  名字1（map B/C 键）
            NameAt(f, 43, name2);   // rec[11..26] 名字2（0x28/01 过滤键）
            NameAt(f, 84, name3);   // rec[52..67] 名字3 = map A 键
            return f;
        }
        // `28-hiword-probe` 的标记版注册帧：见下方案例注释（①②两个问题一次问完）。
        static byte[] RegisterRecAMarked()
        {
            byte[] f = RegisterRecARequest("ABPRB1", "ABPRB2", "ABPRB3");
            f[82] = 0x41; f[104] = 0x5A;   // recA[50] 的 OWORD 源 vs 伪码 HIWORD 源
            f[83] = 0x42; f[105] = 0x5B;   // recA[51] 同上
            f[55] = 0x43;                  // recA[23]（帧头 [23] 的疑似镜像源）
            f[75] = 0x44;                  // recA[43]（帧头 [43] 的疑似镜像源）
            f[92] = 0x45;                  // recA[60]
            f[100] = 0x46;                 // recA[61]
            return f;
        }
        // `0x28/00` 第 page 页（原版页号取 req[44..47]，1 基）。
        static byte[] BrowsePageRequest(uint page)
        {
            byte[] f = Frame(0x28, 0x00, 64);
            for (int i = 10; i < f.Length; i++) f[i] = (byte)(i % 7);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(44), page);
            return f;
        }
        // ── 判别器：`0x28/02` 是否真的把记录留在 map A 里 ────────────────────────────
        //   `28-browse-two` 量到「两侧都回 [44..47]=0（= 此前无同名），但我方浏览有 2 行、原版 0 行」。
        //   两种成因在帧上长得一样，必须另测一支：前置注册一次 ABMAPA，被测请求再注册**同一个**名字3。
        //     · 原版回 -1 ⇒ 记录确实在 map A 里 ⇒ 分歧在**浏览侧的过滤/取数**（我方过宽）；
        //     · 原版回 0  ⇒ map A 根本没留下这条 ⇒ 分歧在**注册侧的落表**（我方过宽）。
        //   本支故意不下结论式断言（Contract 恒真 + 整帧入窗）⇒ 两侧的 [44..47] 直接进 differences，
        //   读结果就能定案；定案后按定案改成钉值断言。
        cases.Add(new("28-register-twice", "re-registering the same name3 reveals whether map A kept it",
            0x28, 0x02, 48, _ => RegisterRecARequest("ABREC1A", "ABREC2A", "ABMAPA"), CoverAll(48), _ => true,
            Prelude: _ => [RegisterRecARequest("ABREC1A", "ABREC2A", "ABMAPA")]));
        // ── 判别器：`0x28/00` 帧头三个未写位是不是「上一次 0x28/02 建到 _8P 的那条记录」的残留 ──
        //   ★2026-11-02 从原版伪码（_disp L2840-2865）读到的结构：浏览回帧不是逐字段回显，而是
        //   先把请求拷进**同一个栈暂存块 `_8P`**，再整块搬出去：
        //       [20..23] ← `_8P[20..23]`（`*(_DWORD*)&_8P[19]=req[19..22]` 只写到 22 ⇒ **[23] 未写**）
        //       [32..47] ← `_8P[32..47]`（`*(_DWORD*)&_8P[39]=req[39..42]` 只写到 42 ⇒ **[43] 未写**，
        //                                                          [44..47] 被 `=0` 写回）
        //       [60..63] ← `_8P[60..63]`（整段未写）
        //   而 case 0x28/2 建 recA 用的正是**同一片 `_8P`**（L2949-2963：`*(_OWORD*)_8P = v558[0]`…
        //   `sub_14004AA20(v205, _8P)`）⇒ 这三个未写位 = 上一次注册留在 `_8P` 同偏移的记录字节。
        //   实测四轮独立原版进程（`20261102-021532_57ae7b` + `20261102-0218*`×3）逐位一致：
        //       帧[23]=06=recA[23](=req[55])、帧[43]=05=recA[43](=req[75])、帧[60..63]=01 02 06 00
        //       =recA[60..63] ⇒ 不是随机残留，是可模型的**跨 sub 栈别名**。
        //   本支把 recA[23]/[43]/[60..63] 的源字节换成 ASCII 标记（'C'/'D'/'E'/'F'），并把
        //   req[82..83]='A','B' 与 req[104..105]='Z','[' 拉开 —— 一次性回答两个问题：
        //     ① 帧[23]/[43]/[60..63]：单注册会话下**原版这三处也是 0**，与我方逐位相同 ⇒ 老证据里的
        //        06/05/01 02 06 00 不是「记录字节别名」，是双注册+双行走**复用发送缓冲**的残值 ⇒ 不建模；
        //     ② 伪码 `HIWORD(v558[3]) = *(WORD*)(req+104)` 的落点：实测行[39..40]=41 42（=req[82..83]，
        //        OWORD 支赢）、行[62..63]=5A 5B（=req[104..105]）⇒ **半字写入真落点是 recA[62..63]**，
        //        旧实现按伪码字面落 rec[50..51] 是两处同因缺口（`build/ds-native-ab/20261102-023910_b88943`）。
        //   ②已按定案改码 ⇒ 本支从测量支升成判决支：整帧 292B 全入窗，断言钉住分页三值 + 四组标记。
        cases.Add(new("28-browse-one", "one registered recA browses back byte-identical (non-empty map A cache)",
            0x28, 0x00, 292, _ => BrowsePageRequest(1u), CoverAll(292),
            f => f.Length == 292
                 && System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(48)) == 1u    // 页号
                 && System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(52)) == 1u    // 总页
                 && System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(56)) == 1u    // 行数
                 && System.Text.Encoding.ASCII.GetString(f, 64 + 52, 6) == "ABPRB3"                      // 名字3
                 && f[64 + 12] == 0x43 && f[64 + 32] == 0x44                                            // recA[23]/[43]
                 && f[64 + 39] == 0x41 && f[64 + 40] == 0x42                                            // recA[50..51]←req[82..83]
                 && f[64 + 60] == 0x45 && f[64 + 61] == 0x46                                            // recA[60]/[61]
                 && f[64 + 62] == 0x5A && f[64 + 63] == 0x5B,                                           // recA[62..63]←req[104..105]
            Prelude: _ => [RegisterRecAMarked()]));
        // ── `0x28/01` 的过滤方向（2026-10-31 只按代码改对，今天才有台架可测）────────────
        //   原版 `sub_14004BB30` 是 `if (!strstr(recA+0x0B, req+52)) 跳过` ⇒ **只保留包含搜索串的记录**，
        //   旧实现写成「精确相等则排除」。两支成对判：命中支必须给 1 行（292B）、不命中支必须给 0 行（64B）
        //   —— 只留一支的话，「过滤方向反了」和「过滤整个没生效」在单支上会长得一样。
        static byte[] BrowseFilterRequest(string search, uint page)
        {
            byte[] f = Frame(0x28, 0x01, 80);
            for (int i = 10; i < f.Length; i++) f[i] = (byte)(i % 7);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(48), page);
            NameAt(f, 52, search);   // 名字2 子串（原版 strstr 的第二参）
            return f;
        }
        static byte[] FilterPreludeRequest() => RegisterRecARequest("ABFKB1", "ABFKN2", "ABFKN3");
        //   ★ 与原版同一条实测顺带定案：`0x28/01` 的**回帧子码是 0x00**（原版两支浏览都打 0x280000 标签），
        //   所以这两支用「广播腿形状」的同一机制声明 —— `Sub` = 比较对象 0x00、`RequestSub` = 请求自己的子码 0x01。
        //   收窗说明（唯一豁免）：行尾 `[288..291]` = `0xE4` 行的公会均值位。原版扫描未命中时**不给 `v24` 赋值**
        //   （`sub_14004B7F0` 的 `LABEL_11` 只在命中时写），于是这 4 字节是栈残值 —— 四个独立原版进程
        //   （`20261102-025741_2e1452`/`025827_4f11a8`/`025845_13829c`/`025905_524f48`）分别给
        //   `70 dd c3 05`/`70 05 a2 05`/`80 ef d9 05`/`90 bb 94 05` ⇒ **跨进程变**，按窗口规则可收；
        //   同帧其余 288 字节（含帧头 `[23]/[43]`、`[60..63]` 与行内 `[65..67]`）四轮都与原版逐位相同（都是 0）。
        //   收窗补记（★2026-11-02 全 suite 轮打红后定案，不是放宽）：除了 `[288..291]`，帧头
        //   `[23]/[43]/[60..63]` 与行 `[65..67]` 也要收。判据是**同输入·两种历史**的直接实验：
        //   单独跑本例（`20261102-025522_b1a1a7` 那一批）⇒ 这些位原版是 0、与我方整帧逐位相同；
        //   放进全 suite 轮（`20261102-034856_50fc64`）⇒ 同一请求、同一库内容，原版给出
        //   `[23]=06`、`[60..63]=01 02 06 00`、行 `[65..67]` 非零，而 `[60..63]` 逐位正是本例前置注册
        //   那条 recA 的同下标（`req[92]=01`、`req[100]=02`、`req[104..105]=06 00`）。
        //   ⇒ 输入不变而取值随进程历史变 ⇒ 原版发送缓冲的残值，不是这条帧的内容；`0x28/01` 的回帧
        //     构造在 2MB 堆块上、又把 `_8P` 的 [23]/[43]/[60..63] 抄进帧里（`_disp` case 1 的
        //     `*((_DWORD *)Src_16 + 15) = *(_DWORD *)&_8P[60];`），所以抄的是「这条线程上次用到这块栈时
        //     留下的记录字节」。不实现、按机制收窗。`28-browse-one` 保持整帧严格（它在两种历史下都是 0）。
        cases.Add(new("28-browse-hit", "0x28/01 keeps records whose 名字2 contains the search substring",
            0x28, 0x00, 292, _ => BrowseFilterRequest("FKN", 1u),
            CoverAll(292, 23, 43, 60, 61, 62, 63, 129, 130, 131, 288, 289, 290, 291),
            f => f.Length == 292
                 && System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(56)) == 1u
                 && System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(52)) == 1u,
            RequestSub: 0x01, Prelude: _ => [FilterPreludeRequest()]));
        cases.Add(new("28-browse-miss", "0x28/01 with a non-matching search returns an empty page",
            0x28, 0x00, 64, _ => BrowseFilterRequest("QQQ", 1u), CoverAll(64),
            f => f.Length == 64
                 && System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(56)) == 0u
                 && System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(52)) == 1u,
            RequestSub: 0x01, Prelude: _ => [FilterPreludeRequest()]));
        // ── `0x28/04` 的四道擦除/踢除门（`sub_14004BE90`；2026-11-02 起有 `Prelude` 才测得动）──
        //   门③/门④ 的比较值来自**注册时**写进 recA 的下/上限（`recA[186..187]`/`[188..189]`
        //   ← `req[214..215]`/`req[216..217]`），所以必须先用前置注册把带门的记录种进 map A，
        //   再用同一个会话发踢除请求 —— 没有 `Prelude` 时这两道门在 A/B 里恒不可达。
        //   三支成对：低于下限 ⇒ -1；区间内 ⇒ 0（并落 map B）；高于上限 ⇒ -1。
        static byte[] GateRegisterRequest()
        {
            byte[] f = RegisterRecARequest("ABGKB1", "ABGKB2", "ABGKB3");
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(214), 10);   // recA[186..187] 下限
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(216), 50);   // recA[188..189] 上限
            return f;
        }
        static byte[] KickRequest(ushort level)
        {
            byte[] f = Frame(0x28, 0x04, 64);
            for (int i = 10; i < f.Length; i++) f[i] = (byte)(i % 7);
            NameAt(f, 32, "ABGKB1"); NameAt(f, 43, "ABGKB3");
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(54), level);
            return f;
        }
        // `0x28/04` 的 48B 应答由 `sub_14004be90` 构：以 `local_198` 为帧基址，写点 = [0]/[1..4]/[5]/[6..9]/
        //   [10..11]/[12..18]/**[19..22]**(uStack_185 ← req[19..22])/[24..31]/[32..38]/**[39..42]**(uStack_171 ← req[39..42])
        //   /[44..47](结果 dword) ⇒ **只有 `[23]` 与 `[43]` 是空档**（`local_180` 起于 [24]、`local_16c` 起于 [44]）。
        //   同族 `28-verify-mapc-hit` 的 72B 帧收的正是同样两位（`CoverAll(72, 23, 43)`）⇒ 一处机制、一族同表，
        //   不再"等采样撞上才收"。实测支持：`28-kick-mapc-notify` 的 `[43]` 在 15 轮里翻过 1 次（原版残 `0x40`）。
        var kickNotifyWindows = CoverAll(48, 23, 43);
        foreach ((string id, ushort level, int expect) in new[] { ("low", (ushort)5, -1), ("ok", (ushort)20, 0), ("high", (ushort)60, -1) })
        {
            ushort lvl = level;
            int want = expect;
            cases.Add(new("28-kick-gate-" + id, $"0x28/04 level {lvl} vs gate [10..50] ⇒ [44..47]={want}",
                0x28, 0x04, 48, _ => KickRequest(lvl), kickNotifyWindows,
                f => System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(44)) == want,
                Prelude: _ => [GateRegisterRequest()]));
        }
        // ── `0x28/30` 注册表补丁（**无回帧**）+ `0x28/00` 浏览取证 ────────────────────
        //   这条腿改的是进程内 map A，既不落库也不回帧 ⇒ 以前完全测不到（零回帧形状要求 DB 终态判据，
        //   而它没有 DB 终态）。现在把「注册 → 补丁」做成两帧前置，被测量取**浏览第 1 页**：
        //   补丁字段 `recA[61]=req[43]`、`recA[62]=req[46]`、`recA[72..75]=u16(req[44..45]) 零扩展`、
        //   `recA[84]=req[47]` 会原样出现在 0xE4 行的同下标上 ⇒ 一次同时验收「补丁写入」与「行映射」。
        //   第二帧声明 `PreludeReplies: false`（原版这条支根本不碰发送汇点），发完不读；
        //   若哪一侧其实回了帧，那帧会落进主帧读取循环当 push ⇒ 主帧读不到，照样判红。
        static byte[] Patch30Request()
        {
            byte[] f = Frame(0x28, 0x30, 64);
            for (int i = 10; i < f.Length; i++) f[i] = (byte)(i % 7);
            NameAt(f, 34, "ABPTB3");                  // map A 键 = 名字3
            f[43] = 0x51;                             // → recA[61]
            f[44] = 0x52; f[45] = 0x53;               // u16 → recA[72..73]，[74..75] 清零
            f[46] = 0x54;                             // → recA[62]（注册时这里是 req[104] 的半字落点）
            f[47] = 0x55;                             // → recA[84]
            return f;
        }
        //   收窗清单（每条都有实测，不凭注释）：
        //   · 行[65..67] 与 行[224..227]：两轮独立原版进程分别给 `80 59 07`/`60 7a 07` 与
        //     `a8 30 48 03`/`e8 b0 72 03`（`20261102-030440_0d9416`、`20261102-030459_26768a`）
        //     ⇒ **跨进程变** ⇒ 未初始化残留（后者正是原版 `v24` 在公会扫描未命中时根本不赋值那一位）。
        //   · 帧头 [23]/[43]/[60..63]：这两轮稳定为 `06`/`05`/`01 02 06 00`，恰好等于**注册那一帧**建到
        //     `_8P` 的记录同下标字节（`req[55]`/`req[75]`/`req[92]`/`req[100]`/`req[104..105]`）；
        //     但同一批位置在 `28-browse-one`（只有一帧注册、没有补丁腿）里原版是 **0** ⇒ 它取的是
        //     「本进程前序流量把这块复用暂存弄成了什么」，不是本例输入决定的内容 ⇒ 我方保持 0
        //     （与干净会话一致），这 7 字节按**历史相关残值**收窗，不当逐字节判据。
        cases.Add(new("28-patch30-browse", "the reply-less 0x28/30 patch shows up on the next browse page",
            0x28, 0x00, 292, _ => BrowsePageRequest(1u),
            CoverAll(292, 23, 43, 60, 61, 62, 63, 129, 130, 131, 288, 289, 290, 291),
            f => f.Length == 292
                 && System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(56)) == 1u
                 && f[64 + 61] == 0x51 && f[64 + 62] == 0x54
                 && f[64 + 72] == 0x52 && f[64 + 73] == 0x53 && f[64 + 74] == 0 && f[64 + 75] == 0
                 && f[64 + 84] == 0x55,
            Prelude: _ => [RegisterRecARequest("ABPTB1", "ABPTB2", "ABPTB3"), Patch30Request()],
            PreludeReplies: [true, false]));
        // ── `0x28/05` 注销名字1（56B）的命中/未命中两支（2026-11-02 补）───────────────
        //   读的是 map B ⇒ 只有空表可比的那一支一直是假绿风险。这里用两帧前置把 map B 真填上：
        //   注册（map A）→ `0x28/04` 踢除（把 recA 的名字1 登记进 map B）→ 被测请求再注销。
        //   命中支必须 `[44..47]=0`、未命中支必须 `-1`；两支只差前置里有没有那记 `04`，
        //   于是「注销腿根本没查表」这类实现当场就会在两支里至少错一支。
        static byte[] UnregisterKickRequest()
        {
            byte[] f = Frame(0x28, 0x04, 64);
            for (int i = 10; i < f.Length; i++) f[i] = (byte)(i % 7);
            NameAt(f, 32, "ABUNB1"); NameAt(f, 43, "ABUNB3");
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(54), 20);   // 无门 ⇒ 必过
            return f;
        }
        // 门恒过的注册帧：`recA[186..189] ← req[214..217]` 若留着 `i%7` 图案就是 0x0504/0x0302 这种
        // 非零下/上限，`0x28/04` 的门③会直接把踢除请求打回（首轮就踩到过），map B 永远填不上。
        static byte[] GatelessRegisterRequest(string name1, string name2, string name3)
        {
            byte[] f = RegisterRecARequest(name1, name2, name3);
            f[214] = 0; f[215] = 0; f[216] = 0; f[217] = 0;
            return f;
        }
        static byte[] UnregisterEntryRequest()
        {
            byte[] f = Frame(0x28, 0x05, 56);
            for (int i = 10; i < f.Length; i++) f[i] = (byte)(i % 7);
            NameAt(f, 32, "ABUNB1");
            return f;
        }
        //   `28-unregister-hit` 的收窗（[23]/[43]/[49..55]，本轮已把机制钉死、判**不实现**）：
        //   原版 case 5 是 `sub_1400772F0(conn, _8P, 56)` —— 回帧直接从**建记录用的那块栈暂存 `_8P`** 发出，
        //   而它只写 [0..9]/[10..22]/[24..42]/[44..47]/[48]（`_disp` case 5 全体）⇒ [23]/[43]/[49..55] 是
        //   `_8P` 里上一次留下的字节。实测：本支这三处 = `06`/`05`/`04 05 06 41 42 55 4e`，
        //   逐位等于**本会话注册那条 recA 的同下标**（`recA[23]=req[55]`、`recA[43]=req[75]`、
        //   `recA[49..55]=req[81..87]`）—— 是前置 `0x28/04` 的查表把 map A 记录拷进 `_8P` 留下的；
        //   而 `28-unregister-miss`（没有成功查表这一步）**同一批位置原版就是 0**、与我方逐位相同。
        //   ⇒ 这些字节是「上一次查表把哪条记录搬进了这块栈」的产物，不是本帧内容；GS 也不读这些位。
        //     照抄等于让重写版故意往外漏记录字节，且换一种调用顺序就会漏错 ⇒ 判**不实现**，按机制收窗。
        cases.Add(new("28-unregister-hit", "0x28/05 removes the name1 that 0x28/04 put into map B",
            0x28, 0x05, 56, _ => UnregisterEntryRequest(), CoverAll(56, 23, 43, 49, 50, 51, 52, 53, 54, 55),
            f => System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(44)) == 0,
            Prelude: _ => [GatelessRegisterRequest("ABUNB1", "ABUNB2", "ABUNB3"), UnregisterKickRequest()]));
        cases.Add(new("28-unregister-miss", "0x28/05 without a prior 0x28/04 reports not-found",
            0x28, 0x05, 56, _ => UnregisterEntryRequest(), CoverAll(56),
            f => System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(44)) == -1,
            Prelude: _ => [GatelessRegisterRequest("ABUNB1", "ABUNB2", "ABUNB3")]));
        // ── `0x28/06·07·08`：map B 的三支（2026-11-02 把 §三「仍无 A/B 的子码」清账）──────
        //   三支都读 map B ⇒ 前置必须是「注册 + `0x28/04` 入队」（入队帧要用**门恒过**的注册记录，
        //   见 `GatelessRegisterRequest` 的说明）。三支各打一条分支：
        //     · `08` 命中 ⇒ [44..47]=0 且 [48..67]=recB[11..30]（未命中是 -2，由 `28-query-miss` 兜）；
        //     · `07` 按名字3 扫 map B ⇒ 恒长 56+16·命中数，命中 1 条 ⇒ 72B，行体 = 名字1+recB[31]+[32..35]；
        //     · `06` 双表命中但 map C 无目录 ⇒ [44..47]=1 **并擦掉 map B 该条**（原版 `sub_14004B530`）。
        static byte[] EntryKickRequest(string name1, string name3)
        {
            byte[] f = Frame(0x28, 0x04, 64);
            for (int i = 10; i < f.Length; i++) f[i] = (byte)(i % 7);
            NameAt(f, 32, name1); NameAt(f, 43, name3);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(54), 20);
            return f;
        }
        static byte[] MapBQueryRequest(byte sub)
        {
            byte[] f = Frame(0x28, sub, 72);
            for (int i = 10; i < f.Length; i++) f[i] = (byte)(i % 7);
            // 标记：req[56..63] 换成一眼可辨的图案（`i%7` 在那一段是 03 04 05 06 00 …），
            // 用来判「回帧 [68..71] 到底是 req[59..62] 的回声还是栈垫」。
            f[56] = 0x10; f[57] = 0x21; f[58] = 0x32; f[59] = 0x43;
            f[60] = 0x54; f[61] = 0x65; f[62] = 0x76; f[63] = 0x87;
            if (sub == 0x06) { NameAt(f, 44, "ZZQKB3"); NameAt(f, 53, "ABQKB1"); }
            else if (sub == 0x07) NameAt(f, 43, "ZZQKB3");   // 名字3 前缀与名字1 前缀刻意不同
            else NameAt(f, 32, "ABQKB1");
            return f;
        }
        // 名字3 用 `ZZQKB3`：与名字1 `ABQKB1` 的前缀不同，才能分辨 `07` 回帧里 [52..55] 抄的是哪一个。
        static byte[] MapBPrelude() => GatelessRegisterRequest("ABQKB1", "ABQKB2", "ZZQKB3");
        //   收窗（实测后定）：[23]/[43] 与 [68..71]。`08` 与 `05/06` 一样是**从建记录的那块暂存直接发帧**，
        //   未写位 = 上一条注册的 recA 同下标；标记实验直接证了两处：
        //   `28-query-hit` 的 [68..71] 原版给 `03 04 05 06` = `recA[68..71] = req[108..111]`（前置注册帧的图案），
        //   而**本请求**在 56..63 埋的标记 `10 21 32 43 54 65 76 87` 一个都没进来 ⇒ 不是本帧回声。
        cases.Add(new("28-query-hit", "0x28/08 finds the map B entry that 0x28/04 registered",
            0x28, 0x08, 72, _ => MapBQueryRequest(0x08), CoverAll(72, 23, 43, 68, 69, 70, 71),
            f => System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(44)) == 0
                 && System.Text.Encoding.ASCII.GetString(f, 48, 6) == "ZZQKB3",
            Prelude: _ => [MapBPrelude(), EntryKickRequest("ABQKB1", "ZZQKB3")]));
        //   收窗 [23]/[43] 与 [52..55]：标记实验把名字3 换成 `ZZQKB3`（与名字1 `ABQKB1` 前缀不同）后，
        //   原版 [52..55] = `5a 5a 51 4b` = 'ZZQK' = `recA[52..55]`（名字3 前 4 字节），
        //   行体里的名字1 仍是 `ABQKB1` ⇒ 这一段是上一条注册记录的镜像，不是本帧写的。
        cases.Add(new("28-find-name3", "0x28/07 lists map B rows whose 名字3' matches",
            0x28, 0x07, 72, _ => MapBQueryRequest(0x07), CoverAll(72, 23, 43, 52, 53, 54, 55),
            f => System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(48)) == 1
                 && System.Text.Encoding.ASCII.GetString(f, 56, 6) == "ABQKB1",
            Prelude: _ => [MapBPrelude(), EntryKickRequest("ABQKB1", "ZZQKB3")]));
        //   收窗只 [23]/[43]（同一 `_8P` 镜像规则）；其余 70 字节含 `[68..71]=req[60..63]` 的标记
        //   `54 65 76 87` 两侧逐位相同 ⇒ `06` 的 [68..71] 是**真回显**（与 `08` 的同名位置不是一回事）。
        cases.Add(new("28-verify-nodir", "0x28/06 with no map C directory answers 1 and erases the entry",
            0x28, 0x06, 72, _ => MapBQueryRequest(0x06), CoverAll(72, 23, 43),
            f => System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(44)) == 1,
            Prelude: _ => [MapBPrelude(), EntryKickRequest("ABQKB1", "ZZQKB3")]));
        cases.Add(new("28-query-miss", "0x28/08 without any map B entry answers -2",
            0x28, 0x08, 72, _ => MapBQueryRequest(0x08), CoverAll(72, 23, 43, 68, 69, 70, 71),
            f => System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(44)) == -2,
            Prelude: _ => [MapBPrelude()]));
        // ── head 0x01 角色列表（2026-11-02 新族）：真 GS 观测到过、体积最大的未覆盖 head 之一，
        //   以前**一帧都没对拍过**。回帧 = `48 + 96·记录数`，头里 `[32]=MoveCnt`、`[34..35]=ExtClass`、
        //   `[36]=ExtWarehouse`、`[40..43]=CreateCount`、`[44]=记录数`，其余四位（v78/v79/v80/v81/v82）
        //   按伪码是未初始化 ⇒ 两侧都应为 0；记录起于 [48]，`rec[0]`=槽位号、`rec[1..]`=名字、
        //   `rec[12..13]`=cLevel+MasterLevel、`rec[14]`=Class、`rec[15]`=CtlCode。
        //   两支成对：`01-empty` 十槽全空 ⇒ 48B/`[44]=0`；`01-one` 复用 `04-*` 那份「槽 0 有角色」的夹具
        //   ⇒ 144B/`[44]=1`。成对才分得出「按槽位发记录」与「十槽全发一遍、空槽留零」。
        static byte[] CharacterListRequest()
        {
            byte[] f = Frame(0x01, 0, 40);
            Text(f, 12, FixtureAccount); f[12 + FixtureAccount.Length] = 0;
            System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(24), 9270027L);   // AccountIndex
            return f;
        }
        //   ⚠ 判据**不能**钉 `[40..43]=CreateCount` 为 0：全 suite 里前面的 `02-*` 建角支会把这名账号的
        //   当日建角计数带上来（`CreacteCharacterLimit` 的跨日整表重置只在 DATEDIFF≠0 时发生，同一轮内
        //   不会触发），单跑 `01-empty` 是 0、全 suite 是 1 —— 两侧同值（逐字节比对已证），
        //   但把它写进 Contract 就成了「按用例顺序翻脸」的假红。真正有判别力的只有 `[44]` 记录数。
        cases.Add(new("01-empty", "0x01 with ten empty slots answers a 48B header and count 0",
            0x01, 0x00, 48, _ => CharacterListRequest(), CoverAll(48),
            f => f[44] == 0));
        cases.Add(new("01-one", "0x01 lists the one character the account has and carries its level",
            0x01, 0x00, 144, _ => CharacterListRequest(), CoverAll(144),
            f => f[44] == 1 && f[48] == 0
                 && System.Text.Encoding.ASCII.GetString(f, 49, 7) == "ABSelAA"
                 && System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(f.AsSpan(60)) == 100));
        // ── `0x30` 角色存档：零回帧写腿 + 整行落库终态（2026-11-02 新族）──────────────────
        //   原版 `sub_1400239D0` 只执行两条 UPDATE、**根本不碰发送汇点** ⇒ 用「零回帧例」例形判：
        //   ① 两侧都没有 (0x30,00) 的回帧；② 两侧终态逐字段相等；③ 终态还必须等于本例预期的那种。
        //   请求是 9092B 大帧（GS 侧 `sub_14034D990` 声明的帧长），字段散布整帧，所以终态一次取 18 列，
        //   **跨越三块**：头部 i16/i32 群（cLevel/Class/LevelUpPoint/Experience/Money/四维+Leadership，
        //   本仓在这块出过 Strength 48↔52、Money 68↔48 两次真错位）、中段（MapNumber@6326、PkLevel@6336）、
        //   尾块（ExtInventory@7406、LastGate@9084、GiantMountStatus@9089），再加库存 blob 的**头四字节**
        //   （@104 起 5975B，夹具全零、请求带 01 02 03 04 ⇒ 长度相同也照样能判别）与第二条 UPDATE
        //   打到 `AccountCharacter.ExtWarehouse` 的那一位（@7407）。
        static void W32(byte[] b, int off, int v) => System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(off), v);
        static byte[] CharacterSaveRequest()
        {
            byte[] f = Frame(0x30, 0, 9092);
            Text(f, 12, FixtureAccount); f[12 + FixtureAccount.Length] = 0;
            Text(f, 23, SaveCharacter); f[23 + SaveCharacter.Length] = 0;
            System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(f.AsSpan(34), (short)SaveSent.CLevel);
            f[36] = (byte)SaveSent.Class;
            W32(f, 40, SaveSent.LevelUpPoint); W32(f, 44, SaveSent.Experience); W32(f, 48, SaveSent.Money);
            W32(f, 52, SaveSent.Strength); W32(f, 56, SaveSent.Dexterity); W32(f, 60, SaveSent.Vitality);
            W32(f, 64, SaveSent.Energy); W32(f, 68, SaveSent.Leadership);
            System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(f.AsSpan(6326), (short)SaveSent.MapNumber);
            W32(f, 6336, SaveSent.PkLevel);
            f[7406] = (byte)SaveSent.ExtInventory; f[7407] = (byte)SaveSent.ExtWarehouse;
            W32(f, 9084, SaveSent.LastGate); f[9088] = 0; f[9089] = (byte)SaveSent.GiantStatus;
            f[104] = 1; f[105] = 2; f[106] = 3; f[107] = 4;        // → Character.Inventory 的头四字节
            return f;
        }
        cases.Add(new("30-save", "0x30 character save: zero reply plus the whole Character row written",
            0x30, 0, 0, _ => CharacterSaveRequest(), [], null,
            State: async (_, db, ct) => (object?)await ReadCharacterSave(db, ct),
            Initial: (_, state) => SameSave(state, SaveSeeded),
            Post: (_, json) => json is not null && SaveJsonMatches(json, SaveSent),
            ExpectReply: false));
        // ── 0x31 背包存档（#7 职责的第一条 A/B 例；2026-11-04 晚轮新增）──────────────
        //   请求 6009B：`[12..22]=AccountID`、`[23..33]=Name`、`[34..6008]=Inventory 5975B`，**无回帧**。
        //   原版 `case 0x31` 只有一条 `UPDATE Character SET Inventory=?,… WHERE AccountID AND Name`
        //   （feature45 门开时再加 `InventoryCoint` 一列，长度 7682）。
        //   夹具复用 `30-save` 的前置行（同一 SaveCharacter/SaveCharacterIndex，Inventory 全零）⇒
        //   终态只允许 `InvFirst` 变成 `0x01020304`，其余 16 列**必须一动不动**（多写一列就判负）。
        static byte[] InventorySaveRequest()
        {
            byte[] f = Frame(0x31, 0, 6009);
            Text(f, 12, FixtureAccount); f[12 + FixtureAccount.Length] = 0;
            Text(f, 23, SaveCharacter); f[23 + SaveCharacter.Length] = 0;
            f[34] = 1; f[35] = 2; f[36] = 3; f[37] = 4;
            return f;
        }
        cases.Add(new("31-save", "0x31 inventory save: zero reply plus Character.Inventory replaced",
            0x31, 0, 0, _ => InventorySaveRequest(), [], null,
            State: async (_, db, ct) => (object?)await ReadCharacterSave(db, ct),
            Initial: (_, state) => SameSave(state, SaveSeeded),
            Post: (_, json) => json is not null && SaveJsonMatches(json, SaveSeeded with { InvFirst = 0x01020304 }),
            ExpectReply: false));
        // ── 0x34 宠物存档 / 0x33 OptionData：两条零回帧写腿（2026-11-04 晚轮第二批）──────────
        //   34-pet-save 同时打 UPDATE（已在库）+ INSERT（不在库）两条腿；33-option-save 打 upsert 的 UPDATE 腿。
        //   两支都不回帧，判据全在库终态；夹具前置值逐列不同 ⇒ 没写/写错列/写错偏移都会亮。
        static byte[] PetSaveRequest()
        {
            byte[] f = Frame(0x34, 0, 48);
            f[23] = 2;
            static void Entry(byte[] f, int off, int serial, byte level, int exp)
            {
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(off), serial);
                f[off + 4] = level;
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(off + 8), exp);
            }
            Entry(f, 24, PetSerialKeep, 9, 90);
            Entry(f, 36, PetSerialNew, 5, 50);
            return f;
        }
        cases.Add(new("34-pet-save", "0x34 pet item save: zero reply, UPDATE leg + INSERT leg", 0x34, 0, 0,
            _ => PetSaveRequest(), [], null,
            State: async (_, db, ct) => (object?)await ReadPetRows(db, ct),
            Initial: (_, state) => state is List<PetRow> rows && rows.SequenceEqual(PetSeeded),
            Post: (_, json) => PetRowsMatch(json, PetSent),
            ExpectReply: false));

        static byte[] OptionSaveRequest()
        {
            byte[] f = Frame(0x33, 0, 80);
            Text(f, 23, OptionSent.Name); f[23 + OptionSent.Name.Length] = 0;
            for (int i = 0; i < 20; i++) f[34 + i] = (byte)(0xA0 + i);
            f[54] = 11; f[55] = 12; f[56] = 13; f[57] = 14; f[58] = 15; f[59] = 16;
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(60), 1234);
            f[64] = 17;
            System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(72), OptionCharIndex);
            return f;
        }
        cases.Add(new("33-option-save", "0x33 option data upsert (UPDATE leg): zero reply plus row state", 0x33, 0, 0,
            _ => OptionSaveRequest(), [], null,
            State: async (_, db, ct) => (object?)await ReadOptionRow(db, ct),
            Initial: (_, state) => state is OptionRow row && row.Equals(OptionSeeded),
            Post: (_, json) => OptionMatches(json, OptionSent),
            ExpectReply: false));
        // ── map C 的命中腿（2026-11-02 起测得动；生产者定案 = 分发器 head 0x70）───────────
        //   旧账面（本文件与类头 §⑤的旧措辞）把 map C 判成「主侧压根没有生产者 ⇒ 恒空」，于是
        //   `0x28/06` 的 [44..47]=0 那一支、以及两条**定向通知帧**（0x280009 / 0x28000A）在 A/B 里
        //   恒不可达 —— 只有未命中支可比（上面那支 `28-verify-nodir`）。但代码早在 2026-10-24 就把
        //   0x70 建的那条 40B 记录同时喂进 ServerDirectory（`CLoginChainHandlers.OfflineMapInsert`
        //   尾两行 `TryAdd` 双表），所以 `_disp` L3679-3693 那条 `case 0x70 → sub_14001B470` 就是生产者。
        //   ⇒ 加一条 0x70 前置帧即可填 map C，三支一次补齐。
        //   键的口径两侧同式：插入(`b470`)与查找(`b2c0`)**各有一段 tolower 循环** ⇒ 与主侧
        //   OrdinalIgnoreCase 等价，名字大小写造不出差。
        //   ⚠ 名字必须全 suite 唯一：map C 是进程级、**GS 断开不回收**（原版同形，DropSession 也不管它），
        //     撞名会让别的用例凭空多一条目录项 ⇒ `28-verify-nodir` 这类「未命中」判据当场翻面。
        static byte[] MapCInsertRequest(string name1, string account)
        {
            byte[] f = Frame(0x70, 0, 64);                  // 原版 case 0x70 不分子码，[6] 留 0 只是占位
            for (int i = 10; i < f.Length; i++) f[i] = (byte)(i % 7);
            NameAt(f, 32, name1);                           // recC[0..10] = 名字1 = map C 键
            NameAt(f, 12, account);                         // recC[11..21] = 账号
            return f;
        }
        static byte[] MapCVerifyRequest()
        {
            byte[] f = Frame(0x28, 0x06, 72);
            for (int i = 10; i < f.Length; i++) f[i] = (byte)(i % 7);
            f[43] = 0;                                       // 定向通知 type = 2-(req[43]!=0) ⇒ 钉成 2
            NameAt(f, 44, "ZZMCB3");                         // map A 键（名字3）
            NameAt(f, 53, "ABMCB1");                         // map B/C 键（名字1）
            return f;
        }
        cases.Add(new("28-verify-mapc-hit", "0x28/06 with a 0x70 directory entry answers 0",
            0x28, 0x06, 72, _ => MapCVerifyRequest(), CoverAll(72, 23, 43),
            f => System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(44)) == 0,
            Prelude: _ => [GatelessRegisterRequest("ABMCB1", "ABMCB2", "ZZMCB3"),
                           EntryKickRequest("ABMCB1", "ZZMCB3"), MapCInsertRequest("ABMCB1", "ABMCB2")],
            PreludeReplies: [true, true, false]));
        //   同一请求的第二帧：原版 `sub_14004C0D0` 把 map C 记录按类头 §③ 的载荷块发给
        //   `recC[34..35]` 那个 ServerCode 的 GS ⇒ 本例的前置 0x70 与请求**同会话**，那个 GS 号就是本会话自己，
        //   所以这帧回到发起连接上，能被读取循环按 (0x28,0x09) 认出来（主帧 72B 记成 push 证据）。
        //   判据三处：[44..47]=type、[32..39]=recC[0..7]（名字1 前 8 字节）、[48..55]=req[44..51]（名字3 回声）。
        //   收窗 [57..59]（**两条独立证据**，不是凭注释）：① 静态 —— `sub_14004C0D0` 的写入止于 [56]
        //     （栈上 `v25 = a3[8]`），[57..63] 落在帧外的栈垫里，函数根本不碰；② 实测 —— 同一例、同一夹具、
        //     两个独立原版进程：`28-notify-mapc` 给 `16 99 05` / `09 5D 05`，`28-unregister-mapc-notify`
        //     给 `CE 97 05` / `47 5A 05`（`20261102-055553_bb9433` 与 `20261102-061250_1bb8a8`）⇒ 与输入无关。
        //     ⚠ 同轮的**第一条**证据还顺带抓出一条真缺陷：那时我方这两支一帧不发，因为 map C 旧目录不随
        //     GS 会话收回、0x70 的「查找 miss 才插」插不进去、定向通知永远发不出去 ⇒ 已改码（归属连接 +
        //     DropSession 收回，与 map A/B 同口径），两支现在都有帧、且除这 3 个垫位外逐字节相同。
        cases.Add(new("28-notify-mapc", "the 0x28/06 directory hit emits the directed 0x280009 frame",
            0x28, 0x09, 64, _ => MapCVerifyRequest(), CoverAll(64, 57, 58, 59),
            f => System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(44)) == 2
                 && System.Text.Encoding.ASCII.GetString(f, 32, 6) == "ABMCB1"
                 && f[38] == 0
                 && System.Text.Encoding.ASCII.GetString(f, 48, 6) == "ZZMCB3",
            RequestSub: 0x06,
            Prelude: _ => [GatelessRegisterRequest("ABMCB1", "ABMCB2", "ZZMCB3"),
                           EntryKickRequest("ABMCB1", "ZZMCB3"), MapCInsertRequest("ABMCB1", "ABMCB2")],
            PreludeReplies: [true, true, false]));
        //   `0x28/04` 的第二帧（0x28000A，48B）：原版 `sub_14004BE90` 命中 map A 后按该记录的**名字1**
        //   查 map C，命中才定向（未命中那支由 `28-kick-gate-ok` 兜着，它压根没 0x70 前置）。
        cases.Add(new("28-kick-mapc-notify", "0x28/04 with a map C entry emits the directed 0x28000A frame",
            0x28, 0x0A, 48, _ => EntryKickRequest("ABKMB1", "ABKMB3"), kickNotifyWindows,
            f => System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(44)) == 0
                 && System.Text.Encoding.ASCII.GetString(f, 32, 6) == "ABKMB1",
            RequestSub: 0x04,
            Prelude: _ => [GatelessRegisterRequest("ABKMB1", "ABKMB2", "ABKMB3"), MapCInsertRequest("ABKMB1", "ABKMB2")],
            PreludeReplies: [true, false]));
        //   `0x28/03`（注销名字3）的命中支：`_disp` L2967-3030 只要 map A 有这条记录就擦除并回 `[44..47]=0`，
        //   这一步**不需要** map C；map C 只在它后面的 `sub_14004B710` 扫尾里用 —— 遍历 map B、把名字3 相同的
        //   每条都按 map C 目录定向一条 64B `0x28/09`（type 恒 2、载荷源 `recB+11`）。所以两条一起补。
        static byte[] UnregisterCharRequest(string name3)
        {
            byte[] f = Frame(0x28, 0x03, 56);
            for (int i = 10; i < f.Length; i++) f[i] = (byte)(i % 7);
            NameAt(f, 43, name3);                                  // map A 键 = 名字3
            return f;
        }
        cases.Add(new("28-unregister-char-hit", "0x28/03 removes the map A record 0x28/02 registered",
            0x28, 0x03, 56, _ => UnregisterCharRequest("ZZN3B3"), CoverAll(56),
            f => System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(44)) == 0,
            Prelude: _ => [GatelessRegisterRequest("ABN3B1", "ABN3B2", "ZZN3B3")]));
        //   同一条请求的第二批帧：前置里的 `0x28/04` 把 recA 的名字1 登记进 map B，`0x70` 再喂 map C
        //   ⇒ `0x28/03` 的扫尾必然定向一条 64B `0x28/09`。判据取三处有语义的位：type=2、
        //   [32..39]=recC[0..7]（名字1）、[48..55]=recB[11..18]（=名字3 起头，`B710NotifySrcOffset`）。
        cases.Add(new("28-unregister-mapc-notify", "0x28/03's map B sweep sends the directed 0x280009 frame",
            0x28, 0x09, 64, _ => UnregisterCharRequest("ZZN3B3"), CoverAll(64, 57, 58, 59),
            f => System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(44)) == 2
                 && System.Text.Encoding.ASCII.GetString(f, 32, 6) == "ABN3B1"
                 && System.Text.Encoding.ASCII.GetString(f, 48, 6) == "ZZN3B3",
            RequestSub: 0x03,
            Prelude: _ => [GatelessRegisterRequest("ABN3B1", "ABN3B2", "ZZN3B3"),
                           EntryKickRequest("ABN3B1", "ZZN3B3"), MapCInsertRequest("ABN3B1", "ABN3B2")],
            PreludeReplies: [true, true, false]));
        // ── head 0x72 / 0x73（离线数据查询 + 命中后跨 GS 定向）：这一族以前**一帧都没对拍过** ────
        //   原版 `case 0x72`（`_disp` L3705-3768）恒回一条 120B 帧甲（`_8P`：`[6..9]=0x00720000` ⇒ sub 0x00、
        //   head 0x72），内容是「请求回显 + 命中旗标」：`[10..22]=req[10..22]`、`[24..42]=req[24..42]`、
        //   `[43]=查到/没查到`、`[44..114]=req[43..113]`（整体**左移一位**，不是同下标回声）。
        //   命中时还要按 `recC[34..35]` 那个 GS 号定向一条 120B 帧乙，**head 是 0x73**（`v558`：
        //   `[6..9]=0x00730000`），内容一半来自 map C 记录、一半来自本请求 ⇒ 这才要 `RequestHead`。
        //   前置 0x70 与本请求同会话 ⇒ 帧乙回到发起连接自己身上，读取循环按 (0x73,0x00) 认得出来。
        static byte[] OfflineQueryRequest(string key, string echo)
        {
            byte[] f = Frame(0x72, 0, 120);
            for (int i = 10; i < f.Length; i++) f[i] = (byte)(i % 7);
            NameAt(f, 32, echo);                      // 帧甲 [32..37] 与帧乙 [43..48] 的来源
            NameAt(f, 43, key);                       // map C 键；同时是帧甲 [44..] 的回声起点
            return f;
        }
        cases.Add(new("72-nodir", "0x72 with no map C directory answers the flag 0 and echoes shifted",
            0x72, 0x00, 120, _ => OfflineQueryRequest("AB72B1", "AB72E1"), CoverAll(120),
            f => f[43] == 0
                 && System.Text.Encoding.ASCII.GetString(f, 32, 6) == "AB72E1"
                 && System.Text.Encoding.ASCII.GetString(f, 44, 6) == "AB72B1",
            Prelude: _ => [MapCInsertRequest("ABX9B1", "ABX9B2")], PreludeReplies: [false]));
        cases.Add(new("72-hit", "0x72 with a 0x70 directory entry answers the flag 1",
            0x72, 0x00, 120, _ => OfflineQueryRequest("AB72B1", "AB72E1"), CoverAll(120),
            f => f[43] == 1
                 && System.Text.Encoding.ASCII.GetString(f, 32, 6) == "AB72E1"
                 && System.Text.Encoding.ASCII.GetString(f, 44, 6) == "AB72B1",
            Prelude: _ => [MapCInsertRequest("AB72B1", "AB72B2")], PreludeReplies: [false]));
        //   帧乙的判据要**同时**指到两个来源才算认对了这条定向腿：`[32..39]=recC[0..7]`（0x70 的名字1）
        //   与 `[43..50]=req[32..39]`（本请求的回显）—— 两支名字刻意不同。
        cases.Add(new("73-directed", "the 0x72 directory hit sends a second 120B frame to that GS as head 0x73",
            0x73, 0x00, 120, _ => OfflineQueryRequest("AB72B1", "AB72E1"), CoverAll(120),
            f => System.Text.Encoding.ASCII.GetString(f, 32, 6) == "AB72B1"
                 && System.Text.Encoding.ASCII.GetString(f, 43, 6) == "AB72E1",
            RequestHead: 0x72, RequestSub: 0x00,
            Prelude: _ => [MapCInsertRequest("AB72B1", "AB72B2")], PreludeReplies: [false]));
        // ── GBK 角色名的 A/B（2026-11-02：以前 GBK 只在 SelfTest 里放行验过，真库 A/B 全用 ASCII）──
        //   测量点选 `0x28/01` 的过滤腿：原版是 `strstr(recA+0x0B, req+52)` —— **逐字节**在 GBK 串里找子串，
        //   而我方 `BrowseFilterMatches` 是「把两边各按 GBK 编解码一次再比字节」。整字子串两条路等价，
        //   **单个 GBK 尾字节**（如 `魔` 的 0xA7）就不一定：原版照样能按字节命中，我方要先把它 decode 成
        //   一个字符再 encode 回去才能比 —— 这一步可能把它变成别的字节。两支分别量这两种输入。
        static void RawAt(byte[] f, int off, byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++) f[off + i] = bytes[i];
            f[off + bytes.Length] = 0;
        }
        static byte[] GbkRegisterRequest()
        {
            byte[] f = RegisterRecARequest("ABGKB1", "ABGKB2", "ABGKB3");
            // 名字2 = 「魔剑士传说」的 GBK 十个字节（static 本地函数不能捕获，就地写）
            RawAt(f, 43, [0xC4, 0xA7, 0xBD, 0xA3, 0xCA, 0xBF, 0xB4, 0xAB, 0xCB, 0xB5]);   // 魔剑士传说              // 名字2 = 十个 GBK 字节（名字1/名字3 保持 ASCII，只让被测那一段是中文）
            return f;
        }
        static byte[] GbkBrowseRequest(byte[] search)
        {
            byte[] f = Frame(0x28, 0x01, 80);
            for (int i = 10; i < f.Length; i++) f[i] = (byte)(i % 7);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(48), 1u);
            RawAt(f, 52, search);
            return f;
        }
        cases.Add(new("28-browse-gbk", "0x28/01 keeps a record whose 名字2 is GBK and contains the GBK substring",
            0x28, 0x00, 292, _ => GbkBrowseRequest([0xBD, 0xA3, 0xCA, 0xBF]),
            CoverAll(292, 23, 43, 60, 61, 62, 63, 129, 130, 131, 288, 289, 290, 291),
            f => f.Length == 292
                 && System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(56)) == 1u
                 && f[64] == 0xC4 && f[64 + 1] == 0xA7 && f[64 + 2] == 0xBD,   // 行[0..]=recA[0x0B..]=名字2 起头
            RequestSub: 0x01,
            Prelude: _ => [GbkRegisterRequest()]));
        //   ★本支是那条 GBK 缺口的判据：搜索串只给一个**GBK 尾字节** 0xA7（`魔`=C4 A7 的后半）。
        //   原版 `strstr` 按字节命中 ⇒ 1 行；改字节级之前的我方会把 0xA7 先 GBK 解码成 `?` 再编回去
        //   ⇒ 变成搜 0x3F ⇒ 0 行（实测 `20261102-050148_3b2501`：原版 292B/1 行，我方 64B/0 行）。
        cases.Add(new("28-browse-gbktrail", "0x28/01 searching a lone GBK trail byte (byte-wise strstr)",
            0x28, 0x00, 292, _ => GbkBrowseRequest([0xA7]),
            CoverAll(292, 23, 43, 60, 61, 62, 63, 129, 130, 131, 288, 289, 290, 291),
            f => f.Length == 292
                 && System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(56)) == 1u,
            RequestSub: 0x01,
            Prelude: _ => [GbkRegisterRequest()]));
        return ValidateCatalog(cases);
    }

    private static List<NativeCase> SelectCases(string[] args)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] is "--odbc-trace" or "--fixture-test") continue;
            if (args[i] == "--read-timeout") { i++; continue; }
            if (args[i] != "--case" || ++i >= args.Length || string.IsNullOrWhiteSpace(args[i]))
                throw new ArgumentException("Expected --case ID[,ID...] or --odbc-trace/--fixture-test; use --list-cases.");
            foreach (string id in args[i].Split(','))
                if (string.IsNullOrWhiteSpace(id) || !ids.Add(id.Trim())) throw new ArgumentException("Empty or duplicate case ID.");
        }
        var all = CaseCatalog();
        if (ids.Any(id => !all.Any(c => c.Id.Equals(id, StringComparison.OrdinalIgnoreCase))))
            throw new ArgumentException("Unknown case ID; use --list-cases.");
        return ids.Count == 0 ? all : all.Where(c => ids.Contains(c.Id)).ToList();
    }

    private sealed class SideOutcome
    {
        public string phase { get; set; } = "prepare";
        public string? errorType { get; set; }
        public string? providerCodes { get; set; }
        /// <summary>非 ODBC 异常的站点消息（截断 200）；ODBC 消息可能带 DSN/凭据，一律不落。</summary>
        public string? siteMessage { get; set; }
        public bool passed { get; set; }
        public string? state { get; set; }
        public List<object> frames { get; } = new();
        [JsonIgnore] public Dictionary<string, byte[]> Bytes { get; } = new();
    }

    private static async Task RunCases(IReadOnlyList<NativeCase> cases, int originalPort, int rewritePort,
        Func<NativeCase, string, CancellationToken, Task> prepare,
        Func<NativeCase, string, CancellationToken, Task<string?>> capture, CancellationToken ct,
        TimeSpan? readTimeout = null, Func<NativeCase, string, CancellationToken, Task>? verifyBinding = null)
    {
        for (int i = 0; i < cases.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var item = cases[i];
            ushort code = checked((ushort)(200 + i * 2));
            byte[] request = item.Request((ushort)(code + 1));
            string directory = Path.Combine(Output, item.Id); Directory.CreateDirectory(directory);
            await File.WriteAllBytesAsync(Path.Combine(directory, "request.bin"), request, ct);
            // Sequential sides reset the same scratch fixture; a mutation on the original side cannot become rewrite input.
            SideOutcome left = await RunSide(item, "original", originalPort, code, request, directory, prepare, capture, ct, readTimeout, verifyBinding);
            SideOutcome right = await RunSide(item, "rewrite", rewritePort, code, request, directory, prepare, capture, ct, readTimeout, verifyBinding);
            var differences = new Dictionary<string, int[]>();
            foreach (string target in Targets(item))
            {
                if (!item.ExpectReply)
                {
                    // 零回帧例没有字节窗口可比。判据分三处，缺一处就是假绿：
                    //   ① 两侧都**没有**同 (head,sub) 的回帧 —— 由 RunSide 的 contract 把 bytes is null 记进 passed；
                    //   ② 两侧 DB 终态逐字段相等 —— 下面的 stateEqual；
                    //   ③ 终态还必须是「本例预期的那种终态」—— 由 item.Post 在同一侧断言。
                    // 只靠 ②③ 会漏「一侧多回一帧」，只靠 ①② 会漏「两侧都没动手」。
                    differences[target] = Array.Empty<int>();
                    continue;
                }
                var diff = new List<int>();
                if (left.Bytes.TryGetValue(target, out var a) && right.Bytes.TryGetValue(target, out var b))
                {
                    foreach (var window in item.Windows)
                        for (int n = window.Offset; n < window.Offset + window.Count; n++)
                            if (n >= a.Length || n >= b.Length || a[n] != b[n]) diff.Add(n);
                }
                else diff.Add(-1);
                differences[target] = diff.ToArray();
            }
            bool stateEqual = !item.DatabaseState || left.state is not null && left.state == right.state;
            bool passed = left.passed && right.passed && stateEqual && differences.Values.All(v => v.Length == 0);
            Results.Add(new { name = item.Id, passed, label = item.Label, expectReply = item.ExpectReply,
                databaseState = item.DatabaseState, original = left, rewrite = right,
                comparedWindows = item.Windows.Select(w => new[] { w.Offset, w.Count }), differences, stateEqual });
            await SaveResults(); // Keep completed cases even if a later setup/cleanup step fails.
            Console.WriteLine($"{(passed ? "MATCH" : "FAIL")} {item.Id} original={left.errorType ?? left.phase} rewrite={right.errorType ?? right.phase}");
        }
    }

    private static string[] Targets(NativeCase item) => item.Broadcast ? ["main", "other"] : item.OtherPeer ? ["other"] : ["main"];

    private static async Task<SideOutcome> RunSide(NativeCase item, string side, int port, ushort code, byte[] request,
        string directory, Func<NativeCase, string, CancellationToken, Task> prepare,
        Func<NativeCase, string, CancellationToken, Task<string?>> capture, CancellationToken ct, TimeSpan? readTimeout, Func<NativeCase, string, CancellationToken, Task>? verifyBinding)
    {
        var outcome = new SideOutcome();
        string evidence = Path.Combine(directory, side); Directory.CreateDirectory(evidence);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(readTimeout is { } budget ? TimeSpan.FromSeconds(Math.Max(30, budget.TotalSeconds * 2 + 10)) : TimeSpan.FromSeconds(30));
        try
        {
            await prepare(item, evidence, deadline.Token);
            outcome.phase = "connect/register";
            using var main = await Peer.Connect(port, deadline.Token);
            main.ReadTimeout = readTimeout ?? TimeSpan.FromSeconds(6);
            await main.Register(code, deadline.Token, evidence);
            using var other = item.OtherPeer ? await Peer.Connect(port, deadline.Token) : null;
            if (other is not null) { other.ReadTimeout = main.ReadTimeout; await other.Register((ushort)(code + 1), deadline.Token, evidence); }
            outcome.phase = "verify SQL binding";
            if (verifyBinding is not null) await verifyBinding(item, side, deadline.Token);
            // 前置帧：只把 DS 进程内的内存态推到「非空」，回帧全部按证据落盘、不参与判决。
            // ⚠ 每条前置帧各用一条独立连接：`0x28/02` 这类支会让 DS 在回帧后**主动关掉这条 GS 会话**
            //   （original 与 rewrite 两侧同形，实测都是 "The operation is not allowed on non-connected
            //   sockets."）⇒ 复用主连接会把被测读一起打死。map A/B/C 是进程级 std::map，跨连接存活，
            //   所以「一条连接一件事」不影响前置帧要改的状态。
            if (item.Prelude is not null)
                await RunPreludeAsync(item, main, code, evidence, deadline.Token);
            outcome.phase = "send/read";
            await main.Send(request, deadline.Token);
            bool valid = true;
            foreach (string target in Targets(item))
            {
                Peer peer = target == "main" ? main : other!;
                byte[]? bytes = null;
                var skipped = new List<byte[]>();
                // DS 主动推送（如注册后的 0x90/02、0xF2/00）与用例回帧共用一条流：
                // 只认 (head,sub) 匹配的帧，其余记入证据后跳过，不得拿推送冒充回帧（DS41-B2 复跑实测）。
                for (int attempt = 0; attempt < 8; attempt++)
                {
                    byte[]? frame = await TryRead(peer, deadline.Token);
                    if (frame is null) break;
                    if (frame.Length >= 9 && frame[0] == 0x38 && frame[5] == 0xF9
                        && frame[8] == item.Head && frame[6] == item.Sub
                        // ★ 2026-11-04：带**前置帧**的例会在同一条流上留下前一帧的后续推送，而公会族
                        //   所有回帧共用 key `(head 0xE0, sub 0)`、只靠 `[7]` 分子码 ⇒ 光比 head/sub
                        //   会拿前置帧的尾巴（0x36 快照/0x35 成员帧）当被测回帧。回帧例的判决本来就要求
                        //   `bytes.Length == item.Length`，把同一条件前移到"认领"这一步，只会让认领更准。
                        //   零回帧例不加：那里 `item.Length==0`，加了会把同长推送误判成回帧 ⇒ 假红。
                        && (!item.ExpectReply || frame.Length == item.Length)
                        && (item.Tag7 is null || (frame.Length > 7 && frame[7] == item.Tag7)))
                    { bytes = frame; break; }
                    skipped.Add(frame);
                }
                if (bytes is not null)
                {
                    outcome.Bytes[target] = bytes;
                    await File.WriteAllBytesAsync(Path.Combine(evidence, target + ".bin"), bytes, ct);
                }
                for (int i = 0; i < skipped.Count; i++)
                    await File.WriteAllBytesAsync(Path.Combine(evidence, $"{target}-push-{i}.bin"), skipped[i], ct);
                bool contract = item.ExpectReply
                    ? bytes is not null && bytes.Length == item.Length
                        && bytes[0] == 0x38 && bytes[5] == 0xF9 && bytes[8] == item.Head && bytes[6] == item.Sub
                        && item.Contract!(bytes)
                    // 零回帧例：本例键下必须一帧不发。非本键的推送（注册后的 0x90/02、0xF2/00）
                    // 已经作为证据单列，不算违规 —— 与回帧例「只认同键帧、其余跳过」同一口径。
                    : bytes is null;
                valid &= contract;
                outcome.frames.Add(new { target, expectReply = item.ExpectReply, length = bytes?.Length ?? -1, contract,
                    error = bytes is not null || !item.ExpectReply ? null : peer.ReadError ?? "read timeout",
                    skipped = skipped.Select(f => $"{f[8]:X2}/{f[6]:X2}:{f.Length}").ToArray() });
            }
            outcome.phase = "post-state";
            outcome.state = await capture(item, side, deadline.Token);
            if (item.State is not null) valid &= item.Post!(item, outcome.state);
            outcome.passed = valid;
            outcome.phase = "completed";
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { outcome.errorType = "case timeout"; }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            outcome.errorType = error.GetType().Name;
            if (error is not System.Data.Odbc.OdbcException)
                outcome.siteMessage = error.Message.Length > 200 ? error.Message[..200] : error.Message;
            if (error is System.Data.Odbc.OdbcException odbc)
                outcome.providerCodes = string.Join(",", odbc.Errors.Cast<System.Data.Odbc.OdbcError>().Select(e => e.SQLState + "/" + e.NativeError));
        }
        finally { await File.WriteAllTextAsync(Path.Combine(evidence, "outcome.json"), JsonSerializer.Serialize(outcome, JsonOptions)); }
        return outcome;
    }

    /// <summary>
    /// 前置帧阶段。<b>每条帧一条独立连接</b>：注册 → 发帧 → 把回帧读空只留证据。
    /// DS 处理完 `0x28/02` 这类支后会**主动关掉这条 GS 会话**（original 与 rewrite 两侧同形，
    /// 实测异常 "The operation is not allowed on non-connected sockets."）⇒ 连接不能复用，
    /// 但 map A/B/C 是进程级 std::map，跨连接存活 ⇒ 前置帧要改的状态不受影响。
    /// 本阶段**不判失败**：真的没改成状态时，被测帧的行数/长度断言会当场红，不会静默假绿。
    /// <summary>
    /// 前置帧阶段，跑在**被测请求同一条 GS 会话**上。
    /// <para>为什么必须共享会话：总账 §三「P1 公会缓存对拍」要量的就是「填充之后」的行为，
    /// 而两侧对「GS 会话结束后要不要连带丢掉这条注册」并不一致 —— 用独立连接发前置帧时，
    /// 原版把注册随会话一起丢了（浏览 0 行、重复注册仍回「无同名」=0），我方留着
    /// （浏览 2 行、重复注册回 -1）。那种差属**会话归属**，会被误读成 map A 算法差。
    /// 共享会话把「会话是否还活着」钉成常量，剩下的差才属于被判的对象。</para>
    /// <para>每条前置帧**只读一条回帧**，不做「读到空为止」的排空：排空的读超时会把这条
    /// GS 会话挂 idle 数秒，实测两侧都会因此关掉它（"The operation is not allowed on
    /// non-connected sockets."）⇒ 想保持共享会话语义就不能靠超时排空。</para>
    /// 本阶段不判失败：真没改成状态时，被测帧的行数/长度断言会当场红，不会静默假绿。
    /// </summary>
    private static async Task RunPreludeAsync(NativeCase item, Peer main, ushort code, string evidence, CancellationToken ct)
    {
        byte[][] frames = item.Prelude!(checked((ushort)(code + 1)));
        for (int p = 0; p < frames.Length; p++)
        {
            string tag = Path.Combine(evidence, $"prelude-{p}");
            try
            {
                await File.WriteAllBytesAsync(tag + "-request.bin", frames[p], ct);
                await main.Send(frames[p], ct);
                // 声明「本前置帧无回帧」（`0x28/30` 这类只写缓存的腿）⇒ 发完就走，不拿读超时赌会话存活。
                // 若某侧其实回了，那帧会落到主帧读取循环里被当 push 记进 `main-push-*.bin` 并让主帧读不到 ⇒ 判红。
                bool expectReply = item.PreludeReplies is null || p >= item.PreludeReplies.Length || item.PreludeReplies[p];
                if (!expectReply)
                {
                    if (main.Desynced) return;
                    continue;
                }
                byte[]? reply = await TryRead(main, ct);
                if (reply is not null) await File.WriteAllBytesAsync(tag + "-reply-0.bin", reply, ct);
                if (main.Desynced) return;      // 对端已收走这条会话，后面的前置帧没有意义
            }
            catch (Exception error) when (error is InvalidOperationException or IOException
                or System.Net.Sockets.SocketException or ObjectDisposedException)
            {
                await File.WriteAllTextAsync(tag + "-closed.txt", error.GetType().Name + ": " + error.Message, ct);
                return;
            }
        }
    }

    private static Task SaveResults() => File.WriteAllTextAsync(Path.Combine(Output, "results.json"),
        JsonSerializer.Serialize(new { passed = Results.Count > 0 && Results.All(v => JsonSerializer.SerializeToElement(v).GetProperty("passed").GetBoolean()), results = Results }, JsonOptions));
}
