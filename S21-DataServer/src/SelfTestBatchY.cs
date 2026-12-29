namespace MuServer.DataServer;

/// <summary>
/// Batch Y（2026-11-05）：CMemScript 准入名单解析口径 —— DS↔JS 共用 <c>AllowableIpList.txt</c>
/// 的四条同形针 + 部署样本 + fail-closed 消费面（联动台账 §13.8 共用口径行）。
/// <para><b>纯度约定</b>：全部是纯字符串解析断言（临时文件/日志只落
/// <see cref="Path.GetTempPath"/>），不建任何连接。矢量与 JS 侧
/// <c>S21-JoinServer/src/AccessListSelfTest.cs</c> 同形 —— 同一份文件两侧必须得到
/// 同一放行集（解析器逐字节同源移植）。</para>
/// </summary>
internal static class SelfTestBatchY
{
    public static void Run()
    {
        var files = new List<string>();
        string logDirectory = Path.Combine(Path.GetTempPath(),
            "MuServer.DS.BatchY." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);
        try
        {
            // ── ① 部署基线：计数头 + 引号 IP + end ───────────────────────────────
            IpAllowList baseline = IpAllowList.LoadOrThrow(
                WriteTemp(files, "0\r\n\"127.0.0.1\"\r\nend"), log);
            Assert(baseline.Count == 1 && baseline.IsAllowed("127.0.0.1") && !baseline.IsAllowed("127.0.0.2"),
                "Batch Y: 基线 0/\"127.0.0.1\"/end ⇒ 1 条且查表命中");

            // ── ② A-11：`END`/`End` 不是终止符（4 字节比较只认小写 end）────────────
            IpAllowList upper = IpAllowList.LoadOrThrow(
                WriteTemp(files, "0\r\n\"127.0.0.1\"\r\nEND\r\n\"127.0.0.2\"\r\n"), log);
            Assert(upper.Count == 3 && upper.IsAllowed("127.0.0.2") && upper.IsAllowed("END"),
                "Batch Y: `END` 笔误不闭块 ⇒ 自身成条目、后续地址照收（旧实现 OrdinalIgnoreCase 会提前闭块丢地址）");

            // ── ③ A-12：`;`/`#` 不是注释符 —— 空 token 丢弃、行内其后的词照常入库 ────
            AccessListScript comments = AccessListScript.Parse(
                "0\r\n; 10.0.0.8\r\n# 10.0.0.9 remark\r\n\"10.0.0.10\"\r\nend");
            Assert(comments.TryGetSection(0, out IReadOnlyList<string> commentTokens)
                && commentTokens.Count == 4
                && commentTokens.Contains("10.0.0.8") && commentTokens.Contains("10.0.0.9")
                && commentTokens.Contains("remark") && commentTokens.Contains("10.0.0.10"),
                "Batch Y: `;`/`#` 只产空 token，该行其余单词照常入库（旧实现整行丢弃 ⇒ 10.0.0.8/10.0.0.9 丢失）");
            Assert(commentTokens.All(token => token.Length > 0),
                "Batch Y: 空 token 永不入库（A-12）");

            // ── ④ A-15（P1）：无引号点分 IP 在块起始位被当数字丢弃并牺牲后继 ─────────
            AccessListScript unquoted = AccessListScript.Parse("1.2.3.4\n\"5.6.7.8\"\n\"9.9.9.9\"\nend\n");
            Assert(unquoted.TryGetSection(0, out IReadOnlyList<string> unquotedTokens)
                && unquotedTokens.Count == 1 && unquotedTokens[0] == "9.9.9.9"
                && !unquotedTokens.Contains("1.2.3.4") && !unquotedTokens.Contains("5.6.7.8"),
                "Batch Y: 无引号 IP 丢弃 + 牺牲其后第一个条目（旧实现 Contains('.') 会把 1.2.3.4/5.6.7.8 全放行）");
            IpAllowList legacy = IpAllowList.LoadOrThrow(
                WriteTemp(files, "127.0.0.1\r\n10.0.0.1\r\n"), log);
            Assert(legacy.Count == 0 && !legacy.IsAllowed("127.0.0.1"),
                "Batch Y: 整份无引号旧式名单 = 空表 = fail-closed（原版行为；旧实现会放行 127.0.0.1）");
            IpAllowList insideBlock = IpAllowList.LoadOrThrow(
                WriteTemp(files, "0\r\n127.0.0.1\r\nend\r\n"), log);
            Assert(insideBlock.Count == 1 && insideBlock.IsAllowed("127.0.0.1"),
                "Batch Y: 块内 token 原样入库，带不带引号均可（原生同形）");

            // ── ⑤ A-13：未闭合双引号吞掉其后全部内容（与 JS 侧逐字相同的矢量）─────────
            AccessListScript unterminated = AccessListScript.Parse(
                "0\n\"1.1.1.1\"\n\"2.2.2.2\n3.3.3.3\nend\n");
            Assert(unterminated.TryGetSection(0, out IReadOnlyList<string> truncated)
                && truncated.Count == 2 && truncated[0] == "1.1.1.1"
                && truncated[1].Contains("3.3.3.3", StringComparison.Ordinal)
                && truncated[1].Contains("end", StringComparison.Ordinal)
                && !truncated.Contains("3.3.3.3"),
                "Batch Y: 漏右引号 ⇒ 3.3.3.3 与 end 并进一个 token、全部失去独立条目身份"
                + "（旧实现 Trim('\"') 会把半截条目收进表；矢量与 JS AccessListSelfTest.VerifyUnclosedQuote 逐字相同）");

            // ── ⑥ A-16 流式游标：段头与值同行、一行多值 ─────────────────────────────
            AccessListScript streaming = AccessListScript.Parse("0 \"1.1.1.1\" \"1.1.1.2\" end");
            Assert(streaming.TryGetSection(0, out IReadOnlyList<string> compact)
                && compact.Count == 2 && compact[0] == "1.1.1.1" && compact[1] == "1.1.1.2",
                "Batch Y: 紧凑单行写法一条不漏（旧实现按行解析会全丢）");

            // ── ⑦ 空表 / 无 end legacy ─────────────────────────────────────────────
            Assert(IpAllowList.LoadOrThrow(WriteTemp(files, "0\nend\n"), log).Count == 0,
                "Batch Y: 段头 + end = 空表 ⇒ fail-closed");
            AccessListScript legacyNoEnd = AccessListScript.Parse("0\n\"1.1.1.1\"");
            Assert(legacyNoEnd.TryGetSection(0, out IReadOnlyList<string> noEnd)
                && noEnd.Count == 1 && noEnd[0] == "1.1.1.1",
                "Batch Y: 无 end 的 legacy 文件段头不入库（D-8）");

            // ── ⑧ JS 侧同源对拍：两侧移植同一份解析器 ⇒ 同矢量同段内容 ─────────────
            // （判据：DS 侧 port 与 S21-JoinServer/src/AccessListScript.cs 的解析器同一份代码；
            //   这里以部署样本把「段内容 = 放行集」钉住，与 JS AccessListSelfTest 同形。）
            AccessListScript deployed = AccessListScript.Parse("0\r\n\"127.0.0.1\"\r\nend");
            Assert(deployed.Count == 1 && deployed.EntryCount == 1
                && deployed.TryGetSection(0, out IReadOnlyList<string> deployedTokens)
                && deployedTokens.Single() == "127.0.0.1",
                "Batch Y: 部署样本与 JS 侧同矢量同结果（共用文件 ⇒ 同放行集的前提）");
        }
        finally
        {
            foreach (string file in files)
            {
                try { File.Delete(file); } catch (IOException) { }
            }

            try { Directory.Delete(logDirectory, recursive: true); } catch (IOException) { }
        }
    }

    private static string WriteTemp(List<string> files, string content)
    {
        string path = Path.Combine(Path.GetTempPath(), "MuServer.DS.BatchY." + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(path, content);
        files.Add(path);
        return path;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
