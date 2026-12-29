using System.Globalization;
using System.Text;

namespace MuServer.JoinServer;

/// <summary>
/// Three-state outcome of <see cref="AccessListScript.Load(string, out string?)"/>
/// (缺陷 D-2：原实现只有"读到了 / 空表"两态，缺文件时不产出任何原因串)。
/// </summary>
internal enum AccessListParseState
{
    /// <summary>文件读到并解析完毕。</summary>
    Ok = 0,

    /// <summary>文件不存在（原版会直接终止进程，见 A-06 / C-1；主侧降级为空表）。</summary>
    Absent = 1,

    /// <summary>文件存在但读不出来（权限 / 共享冲突 / 路径形态非法 / 编码失败）。</summary>
    Unreadable = 2,
}

/// <summary>
/// Reader for the three CMemScript lists the native JoinServer loads
/// (<c>AllowableIpList.txt</c>, <c>AllowConectionManagerList.txt</c>,
/// <c>HardwareIdExceptionList.txt</c>).
/// <para>
/// 真值 = <c>JoinServer_recovered.c</c>：分词器 <c>FUN_1400166b0 @ C:16482-16638</c>，
/// 三张名单的 loader 分别是 <c>FUN_140004110 @ C:2242-2441</c>（IP）、
/// <c>FUN_1400049b0 @ C:2729-2843</c>（AllowConectionManager，段 0/段 1）、
/// <c>FUN_140004c40 @ C:2846-3081</c>（HardwareId 例外表）。
/// 本类不再"按行切 token"，而是复刻原版的<b>整文本流式游标</b>（A-16）：
/// 段头与值可以同行、一行可以多值、引号可以跨行。
/// </para>
/// <para>
/// 一、已对齐的容错度条目（逐条对应 A 域证据，本轮已落地）
/// </para>
/// <list type="number">
/// <item><b>A-11 <c>end</c> 比较</b>（<c>C:2342-2346</c> / <c>C:2785-2789</c> / <c>C:2795-2799</c> /
/// <c>C:2964-2968</c>）：原版对 token 缓冲做 4 字节逐字节比较，第 4 字节是 NUL（缓冲每次调用先 memset，
/// <c>C:16507-16508</c>）⇒ 只认<b>长度恰好 3、全小写</b>的 <c>end</c>。<c>END</c>/<c>End</c>/<c>endx</c>
/// 都是普通数据条目，块不闭合；带引号的 <c>"end"</c> 因为比较的是缓冲内容，同样算终止符
/// （比较点不看 token 类型，<c>C:2342</c>）。</item>
/// <item><b>A-12 注释符集</b>（<c>C:16524-16543</c> / <c>C:16606-16609</c>）：只有 <c>//</c> 是注释
/// （扫到并含 <c>\n</c>，<c>C:16531-16543</c>）。<c>;</c> <c>#</c> <c>,</c> <c>:</c> 等既非数字起始字符、
/// 非引号、又非 isalpha 的首字符 ⇒ 原版返回类型 3、token 缓冲保持空串（<c>C:16608-16609</c>）；
/// 空 token 不入库，<b>但该行其后的单词照常按数据 token 处理</b>（<c># 10.0.0.9 备注</c> 里
/// <c>10.0.0.9</c> 在原版会进集合）。</item>
/// <item><b>A-13 未闭合双引号</b>（<c>C:16584-16604</c>）：引号扫描<b>不认行界</b>（只认 <c>"</c>、
/// 0xFF、缓冲末尾）。扫到缓冲末尾仍无右引号 ⇒ 游标回退一位、把该字节就地改写成 <c>0xFF</c>
/// （EOF 标记，<c>C:16597-16601</c>）⇒ 该行之后的所有条目静默丢弃。本实现同样把"游标已到末尾 ⇒
/// 下一次调用立刻 EOF（<c>C:16512-16521</c>）"这一效果落地：漏一个右引号会吞掉文件余下全部内容。</item>
/// <item><b>A-14 数字 token 与 <c>*</c> 哨兵</b>（<c>C:16545-16580</c>）：起始字符集 =
/// <c>*</c>(0x2a) <c>-</c>(0x2d) <c>.</c>(0x2e) <c>0-9</c>（位掩码 <c>0x3ff640000000000</c>，<c>C:16555</c>），
/// 续接集 = 数字 / <c>-</c> / <c>.</c> / <c>*</c>（<c>C:16568-16570</c>）。值走 <c>atof</c>（<c>C:16577</c>）
/// 再落 float：<c>10.7</c> → 10、<c>1.2.3.4</c> → 1.2、<c>-3</c> → -3。token 恰为 <c>*</c> 时取全局常量
/// <c>DAT_14002602c</c>（<c>C:16575-16579</c>，真值 <c>-1.0f</c> 已于 2026-11-05 IDA 取证）⇒ 见 <see cref="SentinelValue"/>。</item>
/// <item><b>A-10 分节头按 token 数值分流</b>（<c>C:2331-2339</c> / <c>C:2773-2782</c> / <c>C:2953-2961</c>）：
/// 非数字 token（含引号串/词/空 token）值恒为 0（<c>C:16507</c> 每次调用清零）⇒ 作块起始，自身不入库；
/// 数字 token 且 <c>(int)atof == 0</c> ⇒ 同样作段 0 起始；<c>(int)atof == 1</c> 且是纯整数字面量
/// ⇒ 作段 1 起始（<c>C:2792</c> 的 <c>if ((int)fVar1 != 1) break;</c> 分支）；其它非 0 数值
/// ⇒ 该 token 丢弃，<b>随后第一个 token 成为块起始候选</b>（原版没有任何"整行单 token"判据，
/// 主侧旧实现 <c>Count==1 &amp;&amp; int.TryParse</c> 的判法已废）。</item>
/// <item><b>A-15（P1）无引号的点分 IP / HWID</b>（<c>C:16545-16576</c> + <c>C:2331-2346</c>）：
/// <c>.</c> 属数字起始集 ⇒ <c>1.2.3.4</c> 是数字 token（<c>atof = 1.0</c>，值 ≠ 0）⇒ 在块起始位置被丢弃，
/// 并让<b>其后第一个真条目</b>去充当块起始（即被牺牲）。原版要求 IP/HWID 必须加双引号，
/// 不加引号的白名单在块起始位置等于不存在（fail-closed）；主侧旧实现"宽容地照常入库放行"，
/// 是放宽访问控制边界的 P1 缺陷，本轮按原版复刻。</item>
/// <item><b>A-16 流式游标</b>（<c>C:16499-16523</c>）：原版只按 isspace / <c>\n</c> / <c>//</c> 推进游标，
/// 没有"行"这个概念 ⇒ <c>0 "1.1.1.1" "1.1.1.2" end</c> 这种紧凑写法一条不漏。</item>
/// <item><b>D-8 无 <c>end</c> 的 legacy 文件</b>：流式模型下自然成立 —— 段头 token 自身不入库，
/// 所以 <c>0\n"1.1.1.1"</c> 得到段 0 = [<c>1.1.1.1</c>]，旧实现把段号 <c>0</c> 也当条目收进去。</item>
/// <item><b>D-2 加载三态</b>：<see cref="AccessListParseState"/> + <see cref="ParseState"/> +
/// <see cref="EntryCount"/>；<c>Absent</c> 也产出原因串，宿主可以无条件各打一行
/// <c>[CMemScript] exists= entries=</c>。</item>
/// </list>
/// <para>
/// 二、声明<b>不复刻</b>的原版差异（每条写明口径理由；不计入本轮缺口）
/// </para>
/// <list type="bullet">
/// <item><b>A-17 UTF-8 BOM</b>（<c>C:16601-16606</c>）：原版把 BOM 三字节当类型 3 空 token ⇒ 带 BOM 的
/// 文件会丢掉<b>第一条</b>真条目。不复刻：本机现有部署样本用记事本另存就会带 BOM，复刻会让
/// <c>AllowableIpList.txt</c> 少一条（互服连接被拒）；本条判 P3，主侧继续剥 BOM（<c>C:104-107</c> 旧位）。</item>
/// <item><b>A-20 IP 集合比较器大小写</b>（<c>FUN_140004830 @ C:2655-2678</c> 逐字节字典序，区分大小写；
/// 条目缓冲 <c>strcpy_s(0x20)</c> = 31 字符上限，<c>C:2347</c>）：比较器留在消费侧
/// <see cref="IpAllowList"/>（不在本 lane 写入范围），条目 32 字节截断也不复刻
/// （纯数字点分 IP 实践等价，截断只会造成静默脏数据）。</item>
/// <item><b>A-08 解析看门狗</b>（<c>C:16499-16506</c>，<c>GetTickCount() - 打开时刻 &gt; 1000 ms</c>
/// ⇒ 置错误码 4 并抛出）：不复刻 —— 主侧名单文件都在构造期一次读完且体积受控，
/// 引入 1 秒硬超时会在慢盘/杀软扫描下把正常启动打成 fatal。</item>
/// <item><b>A-05/A-06 文件层</b>：原版 <c>CreateFileA</c> 只共享 <c>FILE_SHARE_READ</c>（编辑期锁死）、
/// 路径缓冲 256 字节、打不开即<b>不返回</b>（<c>C:2310-2322</c> → <c>FUN_140019b60 @ C:18163-18176</c>
/// → <c>FUN_1400048d0 @ C:2692-2705</c>）：不复刻 fail-fast，主侧继续降级为空表 + 原因串。</item>
/// <item><b>数字 token 后面紧跟的分隔字符</b>（<c>C:16563-16574</c>）：原版数字扫描命中非续接字符时
/// <b>不</b>回退游标（该字符被吃掉），而 alpha 扫描会回退（<c>C:16628-16632</c>）。不复刻这个不对称
/// —— 它只会让 <c>0"1.1.1.1"</c> 这种缺空格的写法静默丢引号，属原版粗糙实现，非语义面。</item>
/// <item><b>孤立 <c>/</c></b>（<c>C:16524-16552</c>）：原版吃掉 <c>/</c> 之后的那<b>一个</b>字符（把它
/// 当成下一个 token 的首字符），本实现只跳过孤立 <c>/</c> 本身，不吞后续字符。</item>
/// <item><b>token 缓冲 0x100 溢出</b>（<c>C:16508</c>）：原版超长 token 会写穿缓冲（无边界检查），
/// 不复刻；本实现不设上限。</item>
/// <item><b>A-19 段 0/段 1 的值写入规则</b>（<c>C:2782-2839</c>，最后值赢、杂词清零、落单配 0）：
/// 本类只提供 <see cref="TryGetSectionNumbers"/> 把原版的数值序列暴露出来；三条规则本身
/// 已由消费侧 <see cref="AllowConnectionManager.ApplyListFile"/> 按伪码落地（段 0 取末值且负值照落、
/// 段 1 键 <c>&amp; 0xffff</c> 回绕、落单值按残留 0 插行），2026-11-05 收口。</item>
/// </list>
/// <para>
/// 三、实现口径：原版按字节（UTF-8 单字节）扫，本实现按 UTF-16 char 扫，且 isalpha/isdigit 一律按
/// <b>ASCII</b> 判定（与 C locale 一致）；纯 ASCII 名单文件两侧逐 token 等价。
/// </para>
/// </summary>
internal sealed class AccessListScript
{
    /// <summary>原版 <c>end</c> 关键字：4 字节缓冲比较 ⇒ 恰好三个小写字母（A-11）。</summary>
    private const string EndKeyword = "end";

    /// <summary>原版扫描时被就地改写成 <c>0xFF</c> 的 EOF 标记（A-13，<c>C:16597-16601</c>）。</summary>
    private const char EofMarker = '\u00FF';

    private readonly Dictionary<int, Section> _sections = new();

    /// <summary>
    /// <c>*</c> 哨兵取值（A-14 / <c>C:16575-16579</c> 的 <c>DAT_14002602c</c>）。
    /// <para>
    /// 真值已取证（2026-11-05 IDA 一手，<c>ida_db/s21/unpacked_JoinServer.exe.i64</c> 会话副本）：
    /// <c>dword_14002602C = 00 00 80 bf</c> ⇒ <c>-1.0f</c>，全库唯一读者是分词器
    /// <c>sub_1400166B0+0x193</c> 的 <c>movss xmm0, cs:dword_14002602C</c>（该行只在
    /// "token 缓冲恰为 <c>*</c> + NUL" 分支上，紧接 <c>atof</c> 的 else 支）。
    /// ⇒ 旧登记（JS26-08 / EVIDENCE GAP E-3）取的"极大名额"猜测作废：原版把 <c>*</c> 读成
    /// <b>-1</b>，即"永远没有名额"的 fail-closed 语义，与"名额无限"方向相反。
    /// </para>
    /// <para>
    /// 仍是只读静态：段 0 解析链的任何调用点都不该改写它（名单热重载跨轮持留）。
    /// </para>
    /// </summary>
    public static double SentinelValue { get; } = -1.0;

    private AccessListScript()
    {
    }

    /// <summary>Number of distinct sections seen in the file.</summary>
    public int Count => _sections.Count;

    /// <summary>入库条目总数（各段之和；空 token 按 A-12 不入库）。</summary>
    public int EntryCount
    {
        get
        {
            int total = 0;
            foreach (Section section in _sections.Values)
            {
                total += section.Count;
            }

            return total;
        }
    }

    /// <summary>
    /// True when the script carries no section at all: a missing file, an
    /// unreadable file, or an empty one. This is the native "empty container"
    /// state the callers gate on.
    /// </summary>
    public bool IsEmpty => _sections.Count == 0;

    /// <summary>
    /// 加载三态（D-2）。<see cref="AccessListParseState.Ok"/> = 读到并解析；
    /// <see cref="AccessListParseState.Absent"/> = 文件不存在；
    /// <see cref="AccessListParseState.Unreadable"/> = 存在但读不出来。
    /// <see cref="Parse"/> 出来的脚本恒为 <see cref="AccessListParseState.Ok"/>
    /// （文本已经在内存里，不存在文件层失败）。
    /// </summary>
    public AccessListParseState ParseState { get; private set; }

    /// <summary>
    /// Loads a list file, discarding the read-failure reason.
    /// </summary>
    public static AccessListScript Load(string path) => Load(path, out _);

    /// <summary>
    /// Loads a list file and reports why it could not be read.
    /// <paramref name="error"/> 在三态下都可能非空（D-2 修法：文件<b>不存在</b>也要给原因串，
    /// 否则拼错文件名/放错目录时现场只看到"空表"）；只有 <see cref="AccessListParseState.Ok"/>
    /// 时为 <c>null</c>。
    /// <para>
    /// 原版在这里是 <c>FUN_140016590 @ C:16436-16481</c> + 三条 loader 的 open 失败支
    /// （<c>C:2310-2322</c> / <c>C:2762-2769</c> / <c>C:2932-2944</c>）汇入不返回的
    /// <c>FUN_1400048d0 @ C:2692-2705</c> ⇒ 原版缺文件等于进程起不来（订正 C-1）。
    /// 主侧仍选择降级（fail-fast 对单机面板更差），但必须把原因交给调用方。
    /// </para>
    /// </summary>
    public static AccessListScript Load(string path, out string? error)
    {
        if (string.IsNullOrEmpty(path))
        {
            error = "名单文件路径为空(Absent): <empty>";
            return ForState(AccessListParseState.Absent);
        }

        if (!File.Exists(path))
        {
            error = $"名单文件不存在(Absent): {path}";
            return ForState(AccessListParseState.Absent);
        }

        try
        {
            // 原版整文件读入内存后流式解析（A-05 / C:16459-16477），主侧 File.ReadAllText 同职责。
            error = null;
            return Parse(File.ReadAllText(path));
        }
        catch (Exception exception) when (exception is IOException
                                              or UnauthorizedAccessException
                                              or ArgumentException
                                              or NotSupportedException)
        {
            // 缺陷 D-5：旧实现只 catch IOException / UnauthorizedAccessException，
            // 其余异常（共享冲突变体、路径形态非法、编码失败）会抛穿宿主构造。
            error = $"名单文件读取失败(Unreadable): {path} -- {exception.GetType().Name}: {exception.Message}";
            return ForState(AccessListParseState.Unreadable);
        }
    }

    /// <summary>
    /// 解析整份名单文本：整文本流式游标（A-16），逐 token 分流（A-10）。
    /// </summary>
    public static AccessListScript Parse(string text)
    {
        var script = new AccessListScript { ParseState = AccessListParseState.Ok };
        if (string.IsNullOrEmpty(text))
        {
            return script;
        }

        // A-17：BOM 已判 P3，声明不复刻（原版会丢掉第一条真条目），继续显式剥掉。
        if (text[0] == '\uFEFF')
        {
            text = text[1..];
        }

        var tokenizer = new Tokenizer(text);
        Section? block = null;
        while (true)
        {
            Token token = tokenizer.Next();
            if (token.Kind == TokenKind.EndOfFile)
            {
                break;
            }

            if (block is not null)
            {
                // A-11：4 字节逐字节比较，只认小写 end（比较点只看缓冲内容，不看 token 类型）。
                if (string.Equals(token.Text, EndKeyword, StringComparison.Ordinal))
                {
                    block = null;
                    continue;
                }

                // A-12：类型 3 的空 token 不入库（原版 strcpy_s 会插入一个空串，
                // 两个消费侧本来就把它过滤掉：IpAllowList.cs:38 / HardwareIdExceptionList.cs:42）。
                if (token.Text.Length == 0)
                {
                    continue;
                }

                block.Add(token);
                continue;
            }

            // A-10：块起始位的分流完全看 token 的数值。
            int slice = token.Kind == TokenKind.Number ? NativeIntValue(token.Value) : 0;
            if (slice == 0)
            {
                // 非数字 token（词/引号串/空）与数值 0 的数字 token 都开段 0 且自身不入库
                // （C:2338-2339 / C:2782 / C:2960-2961）。
                block = script.GetOrAddSection(0);
                continue;
            }

            if (slice == 1 && token.IsIntegerLiteral)
            {
                // C:2792 `if ((int)fVar1 != 1) break;` ⇒ 数值 1 开段 1，装 AllowConectionManager 的
                // ServerCode/Type 对。只有纯整数字面量才这样判：1.2.3.4 的 atof 也是 1.0，
                // 但 IP/HWID loader（C:2242 / C:2846）对一切非 0 数值都只是跳过，不能让它开段 1。
                block = script.GetOrAddSection(1);
                continue;
            }

            // A-10 / A-15：其它非 0 数值 ⇒ 该 token 丢弃，且不保持任何块状态，
            // 于是<b>下一个 token 成为块起始候选</b>（被牺牲）。
        }

        return script;
    }

    public bool TryGetSection(int index, out IReadOnlyList<string> tokens)
    {
        if (_sections.TryGetValue(index, out Section? section))
        {
            tokens = section.Tokens;
            return true;
        }

        tokens = Array.Empty<string>();
        return false;
    }

    /// <summary>
    /// 某段的数值视图：每个条目在原版脚本对象 <c>+0x118</c>（<c>float</c>）里留下的值 ——
    /// 数字 token 取 <c>atof</c> 结果，非数字 token 取 0（每次 <c>FUN_1400166b0</c> 入口清零，
    /// <c>C:16507</c>），<c>*</c> 取 <see cref="SentinelValue"/>。
    /// <para>
    /// 用途：让消费侧不必用 <c>int.TryParse</c> 猜语义 —— 段 0 名额的原版规则是
    /// "每个 token 都写全局、最后一个赢、杂词清零"（A-19 / <c>C:2782-2791</c>），
    /// 段 1 是"键 = <c>(uint)atof &amp; 0xffff</c>、值 = <c>(int)atof</c>"（A-18 / <c>C:2800-2839</c>），
    /// 这两条都要数值而不是字符串。
    /// </para>
    /// </summary>
    public bool TryGetSectionNumbers(int index, out IReadOnlyList<double> values)
    {
        if (_sections.TryGetValue(index, out Section? section))
        {
            values = section.Values;
            return true;
        }

        values = Array.Empty<double>();
        return false;
    }

    private static AccessListScript ForState(AccessListParseState state) =>
        new() { ParseState = state };

    private Section GetOrAddSection(int index)
    {
        if (!_sections.TryGetValue(index, out Section? section))
        {
            section = new Section();
            _sections[index] = section;
        }

        return section;
    }

    /// <summary>
    /// 原版 <c>(int)*(float *)(script + 0x118)</c>：float 强转 int 是向零截断（<c>C:2338</c> /
    /// <c>C:2780</c> / <c>C:2960</c>），越界不硬造，钳到 int 边界。
    /// </summary>
    private static int NativeIntValue(double value)
    {
        if (double.IsNaN(value))
        {
            return 0;
        }

        double truncated = Math.Truncate(value);
        if (truncated >= int.MaxValue)
        {
            return int.MaxValue;
        }

        if (truncated <= int.MinValue)
        {
            return int.MinValue;
        }

        return (int)truncated;
    }

    /// <summary>
    /// ucrtbase <c>atof</c>（<c>C:16577</c>）：只吃最长的数字前缀，
    /// 所以 <c>1.2.3.4</c> → 1.2（A-15 的关键）、<c>-</c> / <c>.</c> → 0。
    /// </summary>
    private static double NativeAtOf(string text)
    {
        int index = 0;
        int length = text.Length;
        if (index < length && (text[index] == '+' || text[index] == '-'))
        {
            index++;
        }

        bool sawDigit = false;
        while (index < length && IsAsciiDigit(text[index]))
        {
            index++;
            sawDigit = true;
        }

        if (index < length && text[index] == '.')
        {
            index++;
            while (index < length && IsAsciiDigit(text[index]))
            {
                index++;
                sawDigit = true;
            }
        }

        if (!sawDigit)
        {
            return 0;
        }

        int end = index;
        if (index < length && (text[index] == 'e' || text[index] == 'E'))
        {
            int probe = index + 1;
            if (probe < length && (text[probe] == '+' || text[probe] == '-'))
            {
                probe++;
            }

            int exponentDigits = probe;
            while (probe < length && IsAsciiDigit(text[probe]))
            {
                probe++;
            }

            if (probe > exponentDigits)
            {
                end = probe;
            }
        }

        return double.TryParse(
            text.AsSpan(0, end),
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out double parsed)
            ? parsed
            : 0;
    }

    private static bool IsAsciiDigit(char value) => value is >= '0' and <= '9';

    private static bool IsAsciiLetter(char value) => value is >= 'A' and <= 'Z' or >= 'a' and <= 'z';

    /// <summary>原版位掩码 <c>*</c> <c>-</c> <c>.</c> <c>0-9</c>（A-14 / <c>C:16555</c>）。</summary>
    private static bool IsNumberStart(char value) =>
        value is '*' or '-' or '.' || IsAsciiDigit(value);

    /// <summary>原版续接集 = 数字 / <c>-</c> / <c>.</c> / <c>*</c>（A-14 / <c>C:16568-16570</c>）。</summary>
    private static bool IsNumberContinuation(char value) =>
        value is '-' or '.' or '*' || IsAsciiDigit(value);

    private sealed class Section
    {
        public List<string> Tokens { get; } = new();

        public List<double> Values { get; } = new();

        public int Count => Tokens.Count;

        public void Add(in Token token)
        {
            Tokens.Add(token.Text);
            Values.Add(token.Value);
        }
    }

    private enum TokenKind
    {
        /// <summary>类型 0：数字 token，值来自 <c>atof</c>（A-14）。</summary>
        Number,

        /// <summary>类型 1：引号串或 alpha 词，值恒为 0。</summary>
        Text,

        /// <summary>类型 3：既非数字集、非引号、又非 isalpha 的首字符 ⇒ 空 token（A-12）。</summary>
        Empty,

        /// <summary>类型 2：游标到末尾或撞上 0xFF 标记（A-13）。</summary>
        EndOfFile,
    }

    private readonly struct Token
    {
        private Token(TokenKind kind, string text, double value, bool integerLiteral)
        {
            Kind = kind;
            Text = text;
            Value = value;
            IsIntegerLiteral = integerLiteral;
        }

        public TokenKind Kind { get; }

        public string Text { get; }

        public double Value { get; }

        /// <summary>纯数字字面量（无 <c>.</c>/<c>-</c>/<c>*</c>）：只有这种形态才被当段 1 的段头。</summary>
        public bool IsIntegerLiteral { get; }

        public static Token EndOfFile => new(TokenKind.EndOfFile, string.Empty, 0, false);

        public static Token EmptyToken => new(TokenKind.Empty, string.Empty, 0, false);

        public static Token Word(string text) => new(TokenKind.Text, text, 0, false);

        public static Token NumberToken(string text, double value, bool integerLiteral) =>
            new(TokenKind.Number, text, value, integerLiteral);
    }

    /// <summary>
    /// 原版分词器 <c>FUN_1400166b0 @ C:16482-16638</c> 的逐分支复刻：
    /// 整文本游标、无行概念（A-16）。
    /// <para>
    /// 未复刻的两个原版怪癖（已在本类顶部声明）：数字 token 命中非续接字符时不回退游标
    /// （原版会吃掉那个字符，<c>C:16563-16574</c>），以及孤立 <c>/</c> 会吞掉下一个字符
    /// （<c>C:16524-16552</c>）。这里两处都按"只跳过本字符、不吞数据"处理。
    /// </para>
    /// </summary>
    private sealed class Tokenizer
    {
        private readonly string _text;
        private int _position;

        public Tokenizer(string text)
        {
            _text = text;
            _position = 0;
        }

        public Token Next()
        {
            // A-08 的 1000 ms 看门狗（C:16499-16506）不复刻。
            while (true)
            {
                if (_position >= _text.Length)
                {
                    return Token.EndOfFile;      // C:16512-16514 / C:16515
                }

                char current = _text[_position++];   // C:16516-16518
                if (current == EofMarker)
                {
                    return Token.EndOfFile;          // C:16519-16521（0xFF = EOF 标记）
                }

                if (char.IsWhiteSpace(current))
                {
                    continue;                        // C:16522-16523（isspace）
                }

                if (current == '/')
                {
                    if (_position < _text.Length && _text[_position] == '/')
                    {
                        _position++;                 // C:16525-16531
                        // C:16532-16543：扫到并含 '\n'；中途 EOF 直接返回 EOF。
                        while (true)
                        {
                            if (_position >= _text.Length)
                            {
                                return Token.EndOfFile;
                            }

                            char commentChar = _text[_position++];
                            if (commentChar == EofMarker)
                            {
                                return Token.EndOfFile;
                            }

                            if (commentChar == '\n')
                            {
                                break;
                            }
                        }

                        continue;                    // goto LAB_140016700
                    }

                    if (_position >= _text.Length)
                    {
                        return Token.EndOfFile;      // C:16546-16551：末尾孤立 '/' ⇒ EOF
                    }

                    // 孤立 '/'：原版吃掉下一个字符，本实现只跳过 '/'（见类顶部"不复刻"清单）。
                    continue;
                }

                if (IsNumberStart(current))
                {
                    return ReadNumber(current);      // C:16555-16583
                }

                if (current == '"')
                {
                    return ReadQuoted();             // C:16584-16605
                }

                if (!IsAsciiLetter(current))
                {
                    return Token.EmptyToken;         // C:16606-16609（isalpha 为假 ⇒ 类型 3）
                }

                return ReadWord(current);            // C:16611-16635
            }
        }

        /// <summary>数字 token（A-14 / <c>C:16555-16583</c>）。</summary>
        private Token ReadNumber(char first)
        {
            var builder = new StringBuilder(16);
            builder.Append(first);

            while (_position < _text.Length)
            {
                char current = _text[_position];
                if (current == EofMarker)
                {
                    _position++;                     // 原版遇到 0xFF 跳出并吃掉它（C:16568）
                    break;
                }

                if (!IsNumberContinuation(current))
                {
                    break;                           // 原版吃掉该字符，本实现留在游标上（不复刻）
                }

                builder.Append(current);
                _position++;
            }

            string text = builder.ToString();
            bool integerLiteral = true;
            for (int index = 0; index < text.Length; index++)
            {
                if (!IsAsciiDigit(text[index]))
                {
                    integerLiteral = false;
                    break;
                }
            }

            // C:16575-16579：token 恰为 "*" ⇒ 取全局哨兵常量（E-3），否则走 atof。
            double value = text.Length == 1 && text[0] == '*' ? SentinelValue : NativeAtOf(text);
            return Token.NumberToken(text, value, integerLiteral);
        }

        /// <summary>
        /// 引号串（A-13 / <c>C:16584-16605</c>）：扫描<b>不认行界</b>，只认右引号 / 0xFF / 缓冲末尾。
        /// 末尾仍无右引号 ⇒ 原版把最后一个字节改写成 0xFF（EOF 标记）并让后续调用立刻 EOF，
        /// 效果就是"该行之后的所有条目静默丢弃"；本实现游标已到末尾，下一次调用直接 EOF。
        /// </summary>
        private Token ReadQuoted()
        {
            var builder = new StringBuilder();
            while (_position < _text.Length)
            {
                char current = _text[_position++];
                if (current == EofMarker)
                {
                    break;                           // C:16592
                }

                if (current == '"')
                {
                    break;                           // C:16593（LAB_1400168df）
                }

                builder.Append(current);             // C:16594-16596
            }

            return Token.Word(builder.ToString());
        }

        /// <summary>alpha 词（<c>C:16611-16635</c>）：首字符 isalpha，续接 alnum / <c>.</c> / <c>_</c>。</summary>
        private Token ReadWord(char first)
        {
            var builder = new StringBuilder(16);
            builder.Append(first);

            while (_position < _text.Length)
            {
                char current = _text[_position];
                if (current == EofMarker)
                {
                    _position++;                     // C:16619-16626（跳出并回退）
                    break;
                }

                if (current != '.' && current != '_' && !IsAsciiLetter(current) && !IsAsciiDigit(current))
                {
                    break;                           // 回退游标，C:16628-16632
                }

                builder.Append(current);
                _position++;
            }

            return Token.Word(builder.ToString());
        }
    }
}
