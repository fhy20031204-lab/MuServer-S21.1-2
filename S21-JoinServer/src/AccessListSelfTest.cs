using System.Text;

namespace MuServer.JoinServer;

/// <summary>
/// Golden-vector tests for the three CMemScript access lists and for the HWID
/// limiter semantics recovered from native <c>sub_140004110</c> /
/// <c>FUN_140004110 @ C:2242-2441</c>, <c>FUN_1400049b0 @ C:2729-2843</c>,
/// <c>FUN_140004c40 @ C:2846-3081</c>, <c>sub_140006730</c>,
/// <c>sub_14000C710</c> and <c>sub_14000D480</c>. 分词器侧的断言逐条对应
/// <c>_功能面对照/build/js-gap/JS-A.md</c> 的 A-10..A-17 / D-2 / D-8。
/// Samples are the real S20 VM files, verbatim.
/// </summary>
internal static class AccessListSelfTest
{
    private const string IpSample = "0\r\n\"127.0.0.1\"\r\nend";

    private const string ManagerSample =
        "0\r\n" +
        "// Max HID Limit\r\n" +
        "10\r\n" +
        "end\r\n" +
        "\r\n" +
        "1 \r\n" +
        "// ServerCode\tType(0=ServerLimit | 1=FreeServer)\r\n" +
        "19\t\t0\r\n" +
        "20\t\t0\r\n" +
        "end";

    private const string ExceptionSample =
        "0\r\n" +
        "\"08E3877F-A3CA84B3-C5698C74-C8759CDF-49656E69-00000016-BFEBFBFF-FEDAF387\"\r\n" +
        "end";

    private const string ExceptionHardwareId =
        "08E3877F-A3CA84B3-C5698C74-C8759CDF-49656E69-00000016-BFEBFBFF-FEDAF387";

    public static void Run()
    {
        var files = new List<string>();
        try
        {
            VerifyScriptParsing(files);
            VerifySectionStartSemantics(files);
            VerifyEndKeywordCasing();
            VerifyCommentCharacterSet();
            VerifyUnclosedQuote();
            VerifyNumberTokens();
            VerifyStreamingCursor();
            VerifyUnquotedAddressLoss(files);
            VerifyLegacyFileWithoutEnd(files);
            VerifyDeploymentSamples();
            VerifyLoadState(files);
            VerifyIpAllowList(files);
            VerifyHardwareIdExceptionList(files);
            VerifyManagerSemantics(files);
            Console.WriteLine(
                "SELF-TEST PASSED: CMemScript tokenizer parity (A-10..A-17: case-sensitive `end`, `//`-only comments, " +
                "unclosed-quote EOF, atof/* sentinel numbers, streaming cursor, unquoted-address sacrifice), " +
                "D-2 tri-state loading, D-8 legacy section number, fail-closed IP allow list, HWID exception list, " +
                "and connection-manager max/type/exception/transition semantics.");
        }
        finally
        {
            foreach (string path in files)
            {
                try
                {
                    File.Delete(path);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
    }

    private static void VerifyScriptParsing(List<string> files)
    {
        AccessListScript ipScript = AccessListScript.Parse(IpSample);
        Assert(ipScript.ParseState == AccessListParseState.Ok, "Parse() reports the Ok state");
        Assert(ipScript.Count == 1, "ip sample section count");
        Assert(ipScript.EntryCount == 1, "ip sample entry count");
        Assert(ipScript.TryGetSection(0, out IReadOnlyList<string> ipTokens) &&
               ipTokens.Count == 1 && ipTokens[0] == "127.0.0.1",
            "ip sample section 0 strips quotes");
        Assert(!ipScript.TryGetSection(1, out _), "ip sample has no section 1");

        AccessListScript managerScript = AccessListScript.Parse(ManagerSample);
        Assert(managerScript.Count == 2, "manager sample section count");
        Assert(managerScript.TryGetSection(0, out IReadOnlyList<string> limitTokens) &&
               limitTokens.Count == 1 && limitTokens[0] == "10",
            "manager sample max limit token");
        Assert(managerScript.TryGetSection(1, out IReadOnlyList<string> typeTokens) &&
               typeTokens.Count == 4 &&
               typeTokens[0] == "19" && typeTokens[1] == "0" &&
               typeTokens[2] == "20" && typeTokens[3] == "0",
            "manager sample tab-separated type tokens");

        AccessListScript exceptionScript = AccessListScript.Parse(ExceptionSample);
        Assert(exceptionScript.Count == 1, "exception sample section count");
        Assert(exceptionScript.TryGetSection(0, out IReadOnlyList<string> exceptionTokens) &&
               exceptionTokens.Count == 1 && exceptionTokens[0] == ExceptionHardwareId,
            "exception sample quoted HWID");

        AccessListScript bomText = AccessListScript.Parse("\uFEFF" + IpSample);
        Assert(bomText.Count == 1 && bomText.TryGetSection(0, out IReadOnlyList<string> bomTokens) &&
               bomTokens.Count == 1 && bomTokens[0] == "127.0.0.1",
            "BOM-prefixed text (A-17 is a declared no-repro: we keep stripping it)");

        string bomPath = WriteTemp(files, IpSample, emitBom: true);
        AccessListScript bomFile = AccessListScript.Load(bomPath);
        Assert(bomFile.Count == 1 && bomFile.TryGetSection(0, out IReadOnlyList<string> fileTokens) &&
               fileTokens.Count == 1 && fileTokens[0] == "127.0.0.1",
            "BOM-prefixed file");

        AccessListScript empty = AccessListScript.Parse(string.Empty);
        Assert(empty.Count == 0 && empty.EntryCount == 0 && empty.IsEmpty, "empty text has no sections");
    }

    /// <summary>
    /// A-10：块起始位按 token 数值分流 —— 数值 0 或非数字开段 0（自身不入库），
    /// 纯整数 <c>1</c> 开段 1（<c>C:2773-2792</c>），其它非 0 数值丢弃。
    /// </summary>
    private static void VerifySectionStartSemantics(List<string> files)
    {
        AccessListScript two = AccessListScript.Parse("0\n5\nend\n1\n19 0\nend\n");
        Assert(two.Count == 2, "a pure integer 1 opens section 1");
        Assert(two.TryGetSection(0, out IReadOnlyList<string> limits) && limits.Count == 1 && limits[0] == "5",
            "section 0 keeps the limit token");
        Assert(two.TryGetSection(1, out IReadOnlyList<string> pairs) &&
               pairs.Count == 2 && pairs[0] == "19" && pairs[1] == "0",
            "section 1 keeps the ServerCode/Type pair");

        // 3 是"其它非 0 数值"：自身丢弃，不参与任何段。
        AccessListScript other = AccessListScript.Parse("3\n\"1.1.1.1\"\n\"2.2.2.2\"\nend\n");
        Assert(other.TryGetSection(0, out IReadOnlyList<string> otherTokens) &&
               otherTokens.Count == 1 && otherTokens[0] == "2.2.2.2",
            "a non-zero numeric header is dropped and consumes the following entry as the block start");

        // 词 token / 空 token 值恒为 0 ⇒ 开段 0（C:16507 每次调用把值清零）。
        AccessListScript word = AccessListScript.Parse("SECTION\n\"1.1.1.1\"\nend\n");
        Assert(word.TryGetSection(0, out IReadOnlyList<string> wordTokens) &&
               wordTokens.Count == 1 && wordTokens[0] == "1.1.1.1",
            "a word token opens section 0 and is not stored itself");

        // 段头 + 值同行 + 一行多值（A-16）。
        AccessListScript journal = AccessListScript.Parse("0 \"1.1.1.1\" \"1.1.1.2\" end");
        Assert(journal.TryGetSection(0, out IReadOnlyList<string> journalTokens) &&
               journalTokens.Count == 2 &&
               journalTokens[0] == "1.1.1.1" && journalTokens[1] == "1.1.1.2",
            "header and values on one line are all collected (A-16 streaming cursor)");
    }

    /// <summary>A-11：<c>end</c> 是 4 字节逐字节比较，只认小写（<c>C:2342-2346</c>）。</summary>
    private static void VerifyEndKeywordCasing()
    {
        AccessListScript script = AccessListScript.Parse(
            "0\n\"1.1.1.1\"\nEND\n\"2.2.2.2\"\nEnd\n\"3.3.3.3\"\nend\n\"4.4.4.4\"\n");
        Assert(script.TryGetSection(0, out IReadOnlyList<string> tokens), "mixed-case end sample parses");
        Assert(tokens.Count == 5 &&
               tokens[0] == "1.1.1.1" && tokens[1] == "END" && tokens[2] == "2.2.2.2" &&
               tokens[3] == "End" && tokens[4] == "3.3.3.3",
            "`END`/`End` stay data entries and never close the block (A-11)");
        Assert(!tokens.Contains("4.4.4.4"),
            "the token after the terminating `end` becomes a block start and is not stored");

        AccessListScript suffix = AccessListScript.Parse("0\n\"1.1.1.1\"\nendx\nend\n");
        Assert(suffix.TryGetSection(0, out IReadOnlyList<string> suffixTokens) &&
               suffixTokens.Count == 2 && suffixTokens[1] == "endx",
            "`endx` is not a terminator -- the 4-byte compare needs the NUL right after `end`");

        AccessListScript quoted = AccessListScript.Parse("0\n\"1.1.1.1\"\n\"end\"\n\"2.2.2.2\"\n");
        Assert(quoted.TryGetSection(0, out IReadOnlyList<string> quotedTokens) &&
               quotedTokens.Count == 1 && quotedTokens[0] == "1.1.1.1",
            "the compare looks at the buffer only, so a quoted \"end\" terminates too");

        // 块起始位上的 `end` 只是一条值 0 的词 token（原版的比较点只在块内，C:2342 之前已经
        // 走完 2331 的取 token），所以它开一个段而自身不入库，后面的值照收。
        AccessListScript stray = AccessListScript.Parse("end\n\"1.1.1.1\"\nend\n");
        Assert(stray.TryGetSection(0, out IReadOnlyList<string> strayTokens) &&
               strayTokens.Count == 1 && strayTokens[0] == "1.1.1.1",
            "a stray `end` in block-start position opens a block instead of terminating anything");
    }

    /// <summary>A-12：只有 <c>//</c> 是注释；<c>;</c>/<c>#</c> 产生空 token，行内其后的词仍是数据。</summary>
    private static void VerifyCommentCharacterSet()
    {
        AccessListScript script = AccessListScript.Parse(
            "0\n; whole line\n# whole line\n\"1.2.3.4\" // trailing\n1.2.3.5\t; trailing\nend\n");
        Assert(script.TryGetSection(0, out IReadOnlyList<string> tokens), "comment sample parses");
        Assert(tokens.Count == 7 &&
               tokens[0] == "whole" && tokens[1] == "line" &&
               tokens[2] == "whole" && tokens[3] == "line",
            "`;`/`#` are not comment markers: the words after them become data tokens (A-12)");
        Assert(tokens[4] == "1.2.3.4" && tokens[5] == "1.2.3.5" && tokens[6] == "trailing",
            "`//` really is a comment, and the word after a `;` inside a line is still data");
        Assert(tokens.All(token => token.Length > 0), "empty tokens are never stored (A-12)");

        AccessListScript punctuation = AccessListScript.Parse("0\n\"1.1.1.1\"\n,\n\"2.2.2.2\"\nend\n");
        Assert(punctuation.TryGetSection(0, out IReadOnlyList<string> punctuationTokens) &&
               punctuationTokens.Count == 2 &&
               punctuationTokens[0] == "1.1.1.1" && punctuationTokens[1] == "2.2.2.2",
            "a bare punctuation character is a type-3 empty token and is skipped");
    }

    /// <summary>
    /// A-13：未闭合双引号读到缓冲末尾 ⇒ 就地写 0xFF 强制 EOF，该行之后的条目全部丢弃
    /// （<c>C:16584-16604</c>）。
    /// </summary>
    private static void VerifyUnclosedQuote()
    {
        AccessListScript script = AccessListScript.Parse("0\n\"1.1.1.1\"\n\"2.2.2.2\n3.3.3.3\nend\n");
        Assert(script.TryGetSection(0, out IReadOnlyList<string> tokens), "unclosed quote sample parses");
        Assert(tokens.Count == 2 && tokens[0] == "1.1.1.1",
            "the entries before the unclosed quote survive");
        Assert(tokens[1].Contains("3.3.3.3", StringComparison.Ordinal) &&
               tokens[1].Contains("end", StringComparison.Ordinal),
            "everything after the unclosed quote is swallowed into one token -- later entries and `end` are lost");
        Assert(!tokens.Contains("3.3.3.3"), "the swallowed entry is not parsed as a standalone entry");
    }

    /// <summary>A-14：数字 token 走 atof，<c>*</c> 取全局哨兵（<c>C:16545-16580</c>）。</summary>
    private static void VerifyNumberTokens()
    {
        AccessListScript script = AccessListScript.Parse("0\n10.7\n1e3\n-3\n*\nend\n");
        Assert(script.TryGetSectionNumbers(0, out IReadOnlyList<double> values), "numeric view is available");
        Assert(values.Count == 5, "every entry keeps a numeric value");
        Assert(Math.Truncate(values[0]) == 10, "10.7 truncates to 10 (float/atof semantics)");
        Assert(values[1] == 1, "`1e3` stops at the exponent letter: the numeric token is `1`");
        Assert(values[2] == 0 && values[3] == -3, "`e3` is a word token (value 0) and `-3` keeps its sign");
        Assert(values[4] == AccessListScript.SentinelValue, "`*` reads dword_14002602C = -1.0f (A-14, 2026-11-05 IDA)");

        Assert(script.TryGetSection(0, out IReadOnlyList<string> tokens) &&
               tokens.Count == 5 && tokens[1] == "1" && tokens[2] == "e3",
            "the numeric token charset has no exponent letter, so `1e3` splits into `1` + `e3`");

        // 数字 token 在块内照原样入库（C:2347 复制的是 token 缓冲，不是浮点值）。
        AccessListScript inside = AccessListScript.Parse("0\n1.2.3.4\nend\n");
        Assert(inside.TryGetSection(0, out IReadOnlyList<string> insideTokens) &&
               insideTokens.Count == 1 && insideTokens[0] == "1.2.3.4",
            "a numeric token inside a block is stored verbatim, exactly like the native strcpy_s");
    }

    /// <summary>A-16：整文本流式游标 —— 没有"行"概念。</summary>
    private static void VerifyStreamingCursor()
    {
        AccessListScript script = AccessListScript.Parse("0  \"10.0.0.1\"  \"10.0.0.2\"  end  1 19 1 end");
        Assert(script.TryGetSection(0, out IReadOnlyList<string> section0) &&
               section0.Count == 2 && section0[1] == "10.0.0.2",
            "section 0 collects both values from one physical line");
        Assert(script.TryGetSection(1, out IReadOnlyList<string> section1) &&
               section1.Count == 2 && section1[0] == "19" && section1[1] == "1",
            "the next `end` closes section 0 and a new header opens section 1 on the same line");
    }

    /// <summary>A-15（P1）：不带引号的点分 IP 在块起始位被当数字丢弃，并牺牲其后第一个条目。</summary>
    private static void VerifyUnquotedAddressLoss(List<string> files)
    {
        AccessListScript script = AccessListScript.Parse("1.2.3.4\n\"5.6.7.8\"\n\"9.9.9.9\"\nend\n");
        Assert(script.TryGetSection(0, out IReadOnlyList<string> tokens), "unquoted address sample parses");
        Assert(tokens.Count == 1 && tokens[0] == "9.9.9.9",
            "the unquoted address is dropped and the entry right after it is sacrificed (A-15)");
        Assert(!tokens.Contains("1.2.3.4") && !tokens.Contains("5.6.7.8"),
            "neither the unquoted address nor the sacrificed entry reach the section");

        // 消费侧由此可见：整份不带引号的旧式名单 = 空表 = fail-closed（原版行为）。
        IpAllowList unquoted = IpAllowList.Load(WriteTemp(files, "127.0.0.1\r\n10.0.0.1\r\n"));
        Assert(unquoted.Count == 0 && !unquoted.IsAllowed("127.0.0.1"),
            "an unquoted legacy IP file is fail-closed, exactly like the native (A-15 P1)");

        // 文件里带段头时引号并非必需（块内的 token 是被 strcpy 复制，不再参与数值分流）。
        IpAllowList quotedless = IpAllowList.Load(WriteTemp(files, "0\r\n127.0.0.1\r\nend\r\n"));
        Assert(quotedless.Count == 1 && quotedless.IsAllowed("127.0.0.1"),
            "inside a proper block the address is stored verbatim, quoted or not");
    }

    /// <summary>D-8：没有 <c>end</c> 的 legacy 文件不再把开头的段号当条目。</summary>
    private static void VerifyLegacyFileWithoutEnd(List<string> files)
    {
        AccessListScript legacy = AccessListScript.Parse("0\n\"1.1.1.1\"");
        Assert(legacy.Count == 1, "legacy file has one section");
        Assert(legacy.TryGetSection(0, out IReadOnlyList<string> legacyTokens) &&
               legacyTokens.Count == 1 && legacyTokens[0] == "1.1.1.1",
            "the leading section number is a block start and is never stored (D-8)");

        AccessListScript legacyManager = AccessListScript.Parse("HWID1 account1 7\r\nHWID2 account2 9\r\n");
        Assert(legacyManager.Count == 1 &&
               legacyManager.TryGetSection(0, out IReadOnlyList<string> legacyManagerTokens) &&
               legacyManagerTokens.Count == 5 && legacyManagerTokens[0] == "account1",
            "a word header opens section 0 without being stored either");

        AccessListScript empty = AccessListScript.Parse("0\nend\n");
        Assert(empty.Count == 1 && empty.EntryCount == 0, "a header plus `end` is an empty section");
        Assert(IpAllowList.Load(WriteTemp(files, "0\nend\n")).Count == 0, "an empty ip list is fail-closed");
    }

    /// <summary>本机三份部署样本必须仍被正确解析（样本用 <c>//</c> 注释 + <c>end</c> 收尾）。</summary>
    private static void VerifyDeploymentSamples()
    {
        string baseDirectory = AppContext.BaseDirectory;

        string ipPath = Path.Combine(baseDirectory, "AllowableIpList.txt");
        Assert(File.Exists(ipPath), $"deployment sample missing: {ipPath}");
        AccessListScript ip = AccessListScript.Load(ipPath, out string? ipError);
        Assert(ip.ParseState == AccessListParseState.Ok && ipError is null, "AllowableIpList.txt loads cleanly");
        Assert(ip.TryGetSection(0, out IReadOnlyList<string> ipEntries) &&
               ipEntries.Count == 1 && ipEntries[0] == "127.0.0.1",
            "AllowableIpList.txt still yields the single quoted address");

        string managerPath = Path.Combine(baseDirectory, "AllowConectionManagerList.txt");
        Assert(File.Exists(managerPath), $"deployment sample missing: {managerPath}");
        AccessListScript manager = AccessListScript.Load(managerPath, out string? managerError);
        Assert(manager.ParseState == AccessListParseState.Ok && managerError is null,
            "AllowConectionManagerList.txt loads cleanly");
        Assert(manager.TryGetSection(0, out IReadOnlyList<string> managerLimits) &&
               managerLimits.Count == 1 && managerLimits[0] == "10",
            "AllowConectionManagerList.txt section 0 still yields the `10` limit");
        Assert(manager.TryGetSection(1, out IReadOnlyList<string> managerTypes) && managerTypes.Count == 0,
            "AllowConectionManagerList.txt section 1 is opened by the bare `1` and stays empty");

        string exceptionPath = Path.Combine(baseDirectory, "HardwareIdExceptionList.txt");
        Assert(File.Exists(exceptionPath), $"deployment sample missing: {exceptionPath}");
        AccessListScript exception = AccessListScript.Load(exceptionPath, out string? exceptionError);
        Assert(exception.ParseState == AccessListParseState.Ok && exceptionError is null,
            "HardwareIdExceptionList.txt loads cleanly");
        Assert(exception.TryGetSection(0, out IReadOnlyList<string> exceptionEntries) &&
               exceptionEntries.Count == 0,
            "HardwareIdExceptionList.txt is a header plus `end`, i.e. an empty exception set");

        Assert(new AllowConnectionManager(0, managerPath, null).MaxHardwareConnections == 10,
            "the deployment manager list still drives dword_1483257C0");
    }

    /// <summary>D-2：加载三态 + Absent 也产出原因串。</summary>
    private static void VerifyLoadState(List<string> files)
    {
        string absentPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        AccessListScript absent = AccessListScript.Load(absentPath, out string? absentError);
        Assert(absent.ParseState == AccessListParseState.Absent, "a missing file reports the Absent state");
        Assert(absent.IsEmpty && absent.EntryCount == 0, "a missing file yields an empty script");
        Assert(!string.IsNullOrEmpty(absentError), "Absent still produces a reason string (D-2)");
        Assert(AccessListScript.Load(string.Empty, out string? emptyPathError).ParseState == AccessListParseState.Absent &&
               !string.IsNullOrEmpty(emptyPathError),
            "an empty path is an Absent load with a reason");

        string okPath = WriteTemp(files, IpSample);
        AccessListScript ok = AccessListScript.Load(okPath, out string? okError);
        Assert(ok.ParseState == AccessListParseState.Ok && okError is null, "a readable file reports the Ok state");
        Assert(ok.EntryCount == 1, "the Ok state still counts entries");

        string lockedPath = WriteTemp(files, IpSample);
        using (var hold = new FileStream(lockedPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            AccessListScript unreadable = AccessListScript.Load(lockedPath, out string? unreadableError);
            Assert(unreadable.ParseState == AccessListParseState.Unreadable,
                "an exclusively locked file reports the Unreadable state");
            Assert(unreadable.IsEmpty && !string.IsNullOrEmpty(unreadableError),
                "Unreadable degrades to an empty script with a reason instead of throwing");
        }

        // 消费侧的 reason 串同样要在"缺文件"时出现（D-2 的落点）。
        Assert(IpAllowList.Load(absentPath).ListLoadError is not null,
            "IpAllowList surfaces the Absent reason");
        Assert(HardwareIdExceptionList.Load(absentPath).ListLoadError is not null,
            "HardwareIdExceptionList surfaces the Absent reason");
        Assert(new AllowConnectionManager(0, absentPath, null).ListLoadError is not null,
            "AllowConnectionManager surfaces the Absent reason");
    }

    private static void VerifyIpAllowList(List<string> files)
    {
        IpAllowList list = IpAllowList.Load(WriteTemp(files, IpSample));
        Assert(list.Count == 1, "ip list count");
        Assert(list.IsAllowed("127.0.0.1"), "listed address allowed");
        Assert(!list.IsAllowed("127.0.0.2"), "unlisted address denied");

        IpAllowList missing = IpAllowList.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        Assert(missing.Count == 0 && !missing.IsAllowed("127.0.0.1"), "missing ip list is fail-closed");

        // A-11：`END` 不闭合块 ⇒ 它自己混进条目、后面的地址照样被收进白名单。
        IpAllowList upper = IpAllowList.Load(WriteTemp(files, "0\r\n\"127.0.0.1\"\r\nEND\r\n\"127.0.0.2\"\r\n"));
        Assert(upper.Count == 3 && upper.IsAllowed("127.0.0.2") && upper.IsAllowed("END"),
            "an `END` typo keeps the block open: it becomes an entry and later addresses still land in the list (A-11)");
    }

    private static void VerifyHardwareIdExceptionList(List<string> files)
    {
        HardwareIdExceptionList exceptions = HardwareIdExceptionList.Load(WriteTemp(files, ExceptionSample));
        Assert(exceptions.Count == 1, "exception list count");
        Assert(exceptions.Contains(ExceptionHardwareId), "exception HWID present");
        Assert(!exceptions.Contains(ExceptionHardwareId.ToLowerInvariant()), "membership is case-sensitive, as native's std::set<std::string> compares");
        Assert(!exceptions.Contains("08E3877F-A3CA84B3-C5698C74-C8759CDF-49656E69-00000016-BFEBFBFF-FEDAF388"),
            "unrelated HWID absent");
        Assert(!exceptions.Contains(string.Empty), "empty HWID absent");

        HardwareIdExceptionList missing = HardwareIdExceptionList.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        Assert(missing.Count == 0 && !missing.Contains(ExceptionHardwareId), "missing exception list is empty");
    }

    private static void VerifyManagerSemantics(List<string> files)
    {
        string typesPath = WriteTemp(files, ManagerSample.Replace("20\t\t0\r\nend", "20\t\t0\r\n21\t\t1\r\nend", StringComparison.Ordinal));
        HardwareIdExceptionList exceptions = HardwareIdExceptionList.Load(WriteTemp(files, ExceptionSample));
        var manager = new AllowConnectionManager(10, typesPath, exceptions);

        Assert(manager.MaxHardwareConnections == 10, "section 0 max parsed as 10");
        Assert(manager.ServerType(19) == 0 && manager.ServerType(20) == 0, "server codes 19/20 are ServerLimit");
        Assert(manager.ServerType(21) == 1, "server code 21 is FreeServer");
        Assert(manager.ServerType(99) == 0, "unconfigured server code defaults to ServerLimit");

        // A-14 / DAT_14002602C 取证（2026-11-05 IDA）：段 0 的 `*` 读成 -1.0f，而 C:2790 是无条件
        // 写入 ⇒ 名额 = -1 ⇒ `count < limit` 永不成立。这是 fail-closed，不是「名额无限」：
        // 旧实现把哨兵钉成 int.MaxValue 并按 >=0 过滤负值，两处都让 `*` 变成放行。
        string sentinelPath = WriteTemp(files, ManagerSample
            .Replace("20\t\t0\r\nend", "20\t\t0\r\n21\t\t1\r\nend", StringComparison.Ordinal)
            .Replace("10\r\n", "*\r\n", StringComparison.Ordinal));
        var sentinelManager = new AllowConnectionManager(10, sentinelPath, exceptions);
        Assert(sentinelManager.MaxHardwareConnections == -1, "`*` in section 0 configures the native -1 sentinel");
        Assert(!sentinelManager.HasRoomFor("HW-SENTINEL", 20), "the -1 sentinel refuses every gated request");
        Assert(!sentinelManager.TryReserveSlot("HW-SENTINEL", 20, out string? sentinelRefusal),
            "restore capacity gate closes on the -1 sentinel");
        Assert(sentinelRefusal is not null && sentinelRefusal.Contains("-1", StringComparison.Ordinal),
            "the refusal reports the configured -1 limit");
        Assert(sentinelManager.HasRoomFor("HW-SENTINEL", 21), "a FreeServer target stays ungated");

        // A-19 ③: 段 1 落单时原版照样插行，类型取的是被 memset 清零的取值槽（C:2801 不判第二次取词返回值）。
        string oddPath = WriteTemp(files, ManagerSample
            .Replace("20\t\t0\r\nend", "20\t\t0\r\n21\r\nend", StringComparison.Ordinal));
        var oddManager = new AllowConnectionManager(10, oddPath, exceptions);
        Assert(oddManager.ServerTypeCount == 3, "a lone section 1 token still becomes a map row");
        Assert(oddManager.ServerType(21) == 0, "the lone token's type is the residual zero");

        // sub_140005070 performs no limit check -- the caller compares sub_140006730
        // against the max, and ADD itself returns void. Filling past the max therefore
        // has to succeed; only the gate refuses.
        for (int index = 0; index < 12; index++)
        {
            Assert(manager.Add("HW-CAP", "account" + index, 20) is not null, "ADD accepts past the max");
        }

        Assert(manager.CountForLimit("HW-CAP") == 12, "the counter counts registrations");
        Assert(manager.RegisteredAccounts("HW-CAP") == 12, "each distinct account is a row");
        Assert(!manager.HasRoomFor("HW-CAP", 20), "a limited server past the max has no room");
        Assert(manager.HasRoomFor("HW-CAP", 21), "a free server is never capacity-gated");

        // The counter is raised before the account lookup, so a repeated account raises
        // the count without adding a row -- native raises it and logs [ADD][=][ERROR ...].
        string? duplicate = manager.Add("HW-CAP", "ACCOUNT0", 20);
        Assert(duplicate is not null && duplicate.Contains("[ADD][=][ERROR INFO != NULL]", StringComparison.Ordinal),
            "re-adding an existing account logs the ERROR INFO line");
        Assert(manager.CountForLimit("HW-CAP") == 13 && manager.RegisteredAccounts("HW-CAP") == 12,
            "a repeated account raises the count but not the rows");
        Assert(manager.Add("HW-CAP", "account12", 20)!.Contains("[ADD][=]", StringComparison.Ordinal),
            "a new account on a known HWID logs [ADD][=]");
        Assert(manager.Add("HW-NEW", "solo", 20)!.Contains("[ADD][+]", StringComparison.Ordinal),
            "a new HWID logs [ADD][+]");

        // Silent guards: a free-server target and an HWID shorter than 4 characters
        // make native return without touching the table.
        Assert(manager.Add("HW-SILENT", "s", 21) is null, "ADD on a free server is silent");
        Assert(manager.Add("HW", "s", 20) is null, "ADD with a short HWID is silent");
        Assert(manager.CountForLimit("HW-SILENT") == 0 && manager.CountForLimit("HW") == 0,
            "the silent guards do not register anything");
        Assert(manager.Delete("HW-SILENT", "s", 21) is null, "DEL on a free server is silent");
        Assert(manager.Delete("HW", "s", 20) is null, "DEL with a short HWID is silent");

        // sub_1400060D0 rewrites an existing row only; both misses are reported and
        // nothing is inserted.
        Assert(manager.Change("HW-ABSENT", "ghost", 20, 19).Contains("[CHANGE][NO][Info]", StringComparison.Ordinal),
            "CHANGE on an unknown HWID logs NO[Info]");
        Assert(manager.CountForLimit("HW-ABSENT") == 0, "CHANGE never inserts an HWID entry");
        Assert(manager.Change("HW-NEW", "other", 20, 19).Contains("[CHANGE][NO][Info ACC]", StringComparison.Ordinal),
            "CHANGE on an unknown account logs NO[Info ACC]");
        Assert(manager.RegisteredAccounts("HW-NEW") == 1, "CHANGE never inserts an account row");
        string changed = manager.Change("HW-NEW", "solo", 19, 20);
        Assert(changed.Contains("[CHANGE][OK]", StringComparison.Ordinal) &&
               changed.Contains("[ServerCode:19][LastServerCode:20]", StringComparison.Ordinal) &&
               manager.CountForLimit("HW-NEW") == 1,
            "CHANGE rewrites the code and leaves the count alone");

        // DEL decrements first; below one the whole entry goes and the line is DELALL.
        Assert(manager.Delete("HW-NONE", "x", 19)!.Contains("[DEL][NO][Info]", StringComparison.Ordinal),
            "DEL on an unknown HWID logs NO[Info]");
        Assert(manager.Delete("HW-NEW", "solo", 19)!.Contains("[DELALL][OK]", StringComparison.Ordinal),
            "the counter is raised before the row check, so the first DEL erases the entry");
        Assert(manager.ConnectionCount("HW-NEW") == 0, "DELALL erases the HWID entry");

        // Exception list: sub_140006730 returns 0, so the HWID never accumulates against
        // the max -- but a max of 0 still refuses, because 0 < 0 is false.
        for (int index = 0; index < 12; index++)
        {
            manager.Add(ExceptionHardwareId, "ex" + index, 19);
        }

        Assert(manager.CountForLimit(ExceptionHardwareId) == 0, "an exempt HWID reads as zero");
        Assert(manager.ConnectionCount(ExceptionHardwareId) == 12, "the table itself still holds the registrations");
        Assert(manager.HasRoomFor(ExceptionHardwareId, 19), "an exempt HWID never trips the limit");
        string noList = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Assert(!new AllowConnectionManager(0, noList, exceptions).HasRoomFor(ExceptionHardwareId, 19),
            "a limit of zero refuses even an exempt HWID, because native compares 0 < 0");

        // head 0x03 quadrant table.
        var transitions = new AllowConnectionManager(3, typesPath, null);
        Assert(transitions.Transition("HW-MOVE", "mover", 19, 20, out string absentChange) == TransitionResult.Changed &&
               absentChange.Contains("[CHANGE][NO][Info]", StringComparison.Ordinal),
            "0/0 routes to CHANGE, which reports the missing entry instead of inserting");
        Assert(transitions.CountForLimit("HW-MOVE") == 0, "an absent CHANGE leaves the table empty");

        Assert(transitions.Add("HW-MOVE", "mover", 19) is not null, "seed one registration for the quadrant walk");
        Assert(transitions.Transition("HW-MOVE", "mover", 19, 20, out string changeDecision) == TransitionResult.Changed &&
               changeDecision.Contains("[CHANGE][OK]", StringComparison.Ordinal),
            "source 0 target 0 -> CHANGE");
        Assert(transitions.Transition("HW-MOVE", "mover", 19, 21, out string deleteDecision) == TransitionResult.Deleted &&
               deleteDecision.Contains("[DELALL][OK]", StringComparison.Ordinal),
            "source 0 target 1 -> DEL naming the source code");
        Assert(transitions.CountForLimit("HW-MOVE") == 0, "the DEL emptied the entry");
        Assert(transitions.Transition("HW-MOVE", "mover", 21, 19, out string addDecision) == TransitionResult.Added &&
               addDecision.Contains("[ADD][+]", StringComparison.Ordinal),
            "source 1 target 0 -> capacity-gated ADD");
        Assert(transitions.Transition("HW-MOVE", "mover", 21, 21, out string freeChange) == TransitionResult.Changed &&
               freeChange.Contains("[CHANGE][OK]", StringComparison.Ordinal),
            "source 1 target 1 -> CHANGE");

        string capacityPath = WriteTemp(files, "0\r\n2\r\nend\r\n\r\n1\r\n19 0\r\n21 1\r\nend");
        var capacity = new AllowConnectionManager(0, capacityPath, null);
        Assert(capacity.MaxHardwareConnections == 2, "capacity file max parsed");
        Assert(capacity.Transition("HW-TWO", "a1", 21, 19, out _) == TransitionResult.Added &&
               capacity.Transition("HW-TWO", "a2", 21, 19, out _) == TransitionResult.Added,
            "the first two capacity-gated adds pass");
        Assert(!capacity.HasRoomFor("HW-TWO", 19), "the gate closes at the max");
        Assert(capacity.Transition("HW-TWO", "a3", 21, 19, out string rejected) == TransitionResult.Rejected &&
               capacity.CountForLimit("HW-TWO") == 2,
            "a rejected transition leaves the table untouched");
        Assert(capacity.Add("HW-TWO", "a3", 19) is not null && capacity.CountForLimit("HW-TWO") == 3,
            "ADD itself still accepts at max+1 -- only the caller refuses");

        // CServerManager::DelServer clears by server code ([DELS] per row, [DELSALL]
        // once the counter is exhausted).
        var byServer = new AllowConnectionManager(10, typesPath, null);
        byServer.Add("HW-A", "one", 19);
        byServer.Add("HW-A", "two", 20);
        byServer.Add("HW-B", "three", 20);
        IReadOnlyList<string> swept = byServer.DeleteByServerCode(20);
        Assert(swept.Count(line => line.Contains("[DELS][OK]", StringComparison.Ordinal)) == 2,
            "DELS fires once per row on that server code");
        Assert(swept.Any(line => line.Contains("[DELSALL][OK]", StringComparison.Ordinal)),
            "an exhausted entry is logged as DELSALL");
        Assert(byServer.RegisteredAccounts("HW-A") == 1 && byServer.ConnectionCount("HW-B") == 0,
            "only the named server code was swept");

        // dword_1483257C0 has no writer but the loader, so a missing or unparsable file
        // leaves the limit at zero -- every gated request is refused.
        Assert(new AllowConnectionManager(0, Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")), null)
                   .MaxHardwareConnections == 0,
            "a missing list leaves the limit at the native zero");
        Assert(new AllowConnectionManager(0, WriteTemp(files, "0\r\nnot-a-number\r\nend\r\n"), null)
                   .MaxHardwareConnections == 0,
            "an unparsable section 0 leaves the limit at zero");
    }

    private static string WriteTemp(List<string> files, string content, bool emitBom = false)
    {
        string path = Path.Combine(Path.GetTempPath(), "MuServer.AccessList." + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(path, content, new UTF8Encoding(emitBom));
        files.Add(path);
        return path;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("Access list self test failed: " + message);
        }
    }
}
