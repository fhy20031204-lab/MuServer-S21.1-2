using System.Globalization;
using System.Text;

namespace MuServer.DataServer;

/// <summary>
/// Three-state outcome of <see cref="AccessListScript.Load(string, out string?)"/>
/// (缺陷 D-2：原实现只有"读到了 / 空表"两态，缺文件时不产出任何原因串)。
/// <para>DS 侧：主消费入口是 <see cref="AccessListScript.Parse"/>（文件层 fail-fast 由
/// <c>IpAllowList.LoadOrThrow</c> 承载）；本枚举与 <c>Load</c> 随移植保留以维持两侧同源。</para>
/// </summary>
internal enum AccessListParseState
{
    /// <summary>文件读到并解析完毕。</summary>
    Ok = 0,

    /// <summary>文件不存在（原版会直接终止进程，见 A-06 / C-1；DS 侧 LoadOrThrow 同样抛出）。</summary>
    Absent = 1,

    /// <summary>文件存在但读不出来（权限 / 共享冲突 / 路径形态非法 / 编码失败）。</summary>
    Unreadable = 2,
}

/// <summary>
/// Reader for the CMemScript lists the native DataServer loads
/// (<c>AllowableIpList.txt</c>；DS↔JS <b>共用同一张准入名单文件</b>，两侧各自解析——
/// [联动台账 §13.8 共用口径行](../../文档/跨服联动缺陷台账_2026-10-26.md)）。
///
/// <para>本类是 JS 侧 <c>S21-JoinServer/src/AccessListScript.cs</c> 的 <b>DS 侧移植</b>
/// （2026-11-05）：解析器代码逐字节同源（同一分词器/分流/游标），使两侧对<b>同一份部署文件</b>
/// 得到相同的放行集。移植后 DS 旧实现（<c>IpAllowList.LoadOrThrow</c> 按裸行 + Trim('"') +
/// OrdinalIgnoreCase end + Contains('.') 入表）的四处口径放宽全部收口。</para>
///
/// <para><b>DS 侧本机一手证据（2026-11-05，ds_all_functions.c 全量反编译语料）</b>：
/// 原生 DS 的装载器 = <c>FUN_140008ba0</c>（"AllowableIpList.txt" 打开失败即
/// <c>FUN_140066ca0</c> 不返回 ⇒ fail-fast，DS 重写侧 LoadOrThrow 抛出同语义）；
/// 分词器 = <c>FUN_140057110</c>，与 JS 二进制的 <c>FUN_1400166b0</c> 同引擎 ——
/// 同一数字起始掩码 <c>0x3ff640000000000</c>（<c>*</c>/<c>-</c>/<c>.</c>/<c>0-9</c>）、
/// 同一 <c>//</c> 注释扫描（扫到并含换行）、同一 0xFF EOF 标记；块起始门读脚本对象
/// <c>+0x118</c> 的 (int) 值（==0 才进收条目循环），"end" 是 4 字节逐字节比较
/// （<c>DAT_14008f2c0</c> vs token 缓冲 <c>+0x11c</c>，第 4 字节 NUL ⇒ 恰好三个小写字母）。
/// ⇒ JS 侧从 <c>unpacked_JoinServer.exe</c> 取的 A-11..A-17 / D-2 / D-8 语义对 DS 同样成立。</para>
///
/// <para>一、已对齐的容错度条目（与 JS 侧同判据，逐条对应 JS-A 域证据）：</para>
/// <list type="number">
/// <item><b>A-11 <c>end</c> 比较</b>：只认<b>长度恰好 3、全小写</b>的 <c>end</c>；
/// <c>END</c>/<c>End</c>/<c>endx</c> 都是普通数据条目，块不闭合；带引号的 <c>"end"</c> 同样算终止符。</item>
/// <item><b>A-12 注释符集</b>：只有 <c>//</c> 是注释。<c>;</c> <c>#</c> 等产生空 token（不入库），
/// <b>但该行其后的单词照常按数据 token 入库</b>。</item>
/// <item><b>A-13 未闭合双引号</b>：引号扫描不认行界；扫到缓冲末尾仍无右引号 ⇒ 该行之后的
/// 所有条目静默丢弃（EOF 标记语义）。</item>
/// <item><b>A-14 数字 token 与 <c>*</c> 哨兵</b>：值走 atof（<c>1.2.3.4</c> → 1.2）；
/// token 恰为 <c>*</c> 取 <see cref="SentinelValue"/>（-1.0f，JS 侧 2026-11-05 IDA 取证）。</item>
/// <item><b>A-10 分节头按 token 数值分流</b>：非数字 token 与数值 0 ⇒ 作块起始（自身不入库）；
/// 纯整数字面量且值 1 ⇒ 开段 1（IP loader 用不到）；其它非 0 数值 ⇒ 该 token 丢弃、
/// <b>随后第一个 token 成为块起始候选</b>（被牺牲）。</item>
/// <item><b>A-15（P1）无引号的点分 IP</b>：<c>.</c> 属数字起始集 ⇒ 无引号 IP 是数字 token，
/// 在块起始位被丢弃并牺牲其后第一个条目；整份无引号名单 = 空表 = fail-closed。
/// <b>块内</b>的 token 不再参与数值分流，无引号地址原样入库（与 JS 同判据）。</item>
/// <item><b>A-16 流式游标</b>：没有"行"概念 —— 段头与值可以同行、一行可以多值、引号可以跨行。</item>
/// <item><b>D-8 无 <c>end</c> 的 legacy 文件</b>：段头 token 自身不入库。</item>
/// </list>
/// <para>
/// 二、声明<b>不复刻</b>的原版差异（与 JS 侧同口径）：BOM 剥除（A-17，P3）、
/// IP 比较器留在消费侧（DS 侧 <c>IpAllowList._allowed</c> 是 OrdinalIgnoreCase HashSet，
/// 对纯数字点分 IP 与原版逐字节字典序实践等价）、1 秒解析看门狗（A-08）、
/// 文件层 fail-fast 由 DS 侧 <c>IpAllowList.LoadOrThrow</c> 自行承载（原版
/// <c>FUN_140008ba0</c> 失败链不返回）、数字 token 的游标不回退与孤立 <c>/</c> 吞字
/// 两个原版粗糙实现、token 缓冲 0x100 无上限。
/// </para>
/// <para>
/// 三、实现口径：原版按字节（UTF-8 单字节）扫，本实现按 UTF-16 char 扫，isalpha/isdigit 一律按
/// <b>ASCII</b> 判定；纯 ASCII 名单文件两侧逐 token 等价（DS/JS 两份移植同源）。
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

                // A-12：类型 3 的空 token 不入库（原版 strcpy_s 会插入一个空串，消费侧把它过滤掉；
                // DS 侧同判据 —— IpAllowList.LoadOrThrow 只收非空 token）。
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
