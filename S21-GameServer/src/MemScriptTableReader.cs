using System.Globalization;

namespace MuServer.GameServer;

/// <summary>
/// MemScript 词法的最小复刻（怪物数据面专用）。
///
/// <para><b>一手证据</b>：<c>sub_1403B9CE0</c>（<c>GameServer_pseudo/shard_015.json</c>）——
/// 跳过空白与 <c>//</c> 行注释；数字 token 起始字符集 =
/// <c>{'*','-','.','0'..'9'}</c>（<c>_bittest64(0x3FF640000000000)</c>）；数字按
/// <c>atof</c> 落 float 再转 int；<c>"..."</c> 为引号串（剥引号）；<c>end</c> 为单字
/// 单词 token。数值通配 <c>*</c> ⇒ <c>-1</c>（<c>dword_14083FA28</c> 常量；同仓
/// <c>TeleportTables</c> / <c>CustomJewelTable</c> 已按此语义建模）。</para>
///
/// <para><b>与原生装载器的差异</b>：原版 <c>end</c> 只终结<b>当前段</b>（<c>goto LABEL_7</c>
/// 回到外层取下一个 token），因此同一文件里 <c>end</c> 之后允许出现新的段号；本复刻
/// 同样按「段内 <c>end</c> ⇒ 清空当前段，后续数据行在下一个段号出现前被忽略」处理。
/// 原版把越界/重复当致命或静默覆盖，本仓按仓库惯例 WARN + 拒收该行（见各表注释）。</para>
/// </summary>
internal static class MemScriptTableReader
{
    internal enum TokenKind
    {
        Number,
        String,
        Word
    }

    internal readonly record struct ScriptToken(string Text, TokenKind Kind, int Number);

    internal readonly record struct ScriptRow(int Section, int LineNumber, IReadOnlyList<ScriptToken> Tokens);

    internal sealed record ScriptDocument(IReadOnlyList<ScriptRow> Rows, bool EndSeen, int DataLines)
    {
        public static ScriptDocument Empty { get; } = new([], false, 0);
    }

    /// <summary>按 MemScript 词法读取一个 .txt 表。文件缺失直接抛出（调用方决定降级）。</summary>
    public static ScriptDocument Read(string path)
    {
        var rows = new List<ScriptRow>();
        bool endSeen = false;
        int dataLines = 0;
        int section = 0;
        bool inSection = true;
        int lineNumber = 0;
        foreach (string raw in File.ReadLines(path))
        {
            lineNumber++;
            string line = StripComment(raw).Trim();
            if (line.Length == 0) { continue; }
            IReadOnlyList<ScriptToken> tokens = Tokenize(line);
            if (tokens.Count == 0) { continue; }
            if (tokens.Count == 1 && tokens[0].Kind == TokenKind.Word
                && string.Equals(tokens[0].Text, "end", StringComparison.Ordinal))
            {
                endSeen = true;
                inSection = false;
                continue;
            }
            if (tokens.Count == 1 && tokens[0].Kind == TokenKind.Number)
            {
                section = tokens[0].Number;
                inSection = true;
                continue;
            }
            dataLines++;
            if (!inSection) { continue; }
            rows.Add(new ScriptRow(section, lineNumber, tokens));
        }
        return new ScriptDocument(rows, endSeen, dataLines);
    }

    /// <summary>剥行尾 <c>//</c> 注释；引号内的 <c>//</c> 不剥。原版 <c>sub_1403B9CE0</c>
    /// 只在 token 起始处识别 <c>//</c>，行尾注释同样落到该分支（本仓等价处理）。</summary>
    internal static string StripComment(string line)
    {
        bool quoted = false;
        for (int i = 0; i < line.Length - 1; i++)
        {
            char c = line[i];
            if (c == '"') { quoted = !quoted; continue; }
            if (!quoted && c == '/' && line[i + 1] == '/') { return line[..i]; }
        }
        return line;
    }

    /// <summary>空白分词 + <c>"…"</c> 整体成词（引号剥除）。</summary>
    internal static IReadOnlyList<ScriptToken> Tokenize(string line)
    {
        var tokens = new List<ScriptToken>();
        int i = 0;
        while (i < line.Length)
        {
            while (i < line.Length && char.IsWhiteSpace(line[i])) { i++; }
            if (i >= line.Length) { break; }
            if (line[i] == '"')
            {
                int close = line.IndexOf('"', i + 1);
                if (close < 0)
                {
                    tokens.Add(new(line[(i + 1)..], TokenKind.String, 0));
                    break;
                }
                tokens.Add(new(line[(i + 1)..close], TokenKind.String, 0));
                i = close + 1;
                continue;
            }
            int start = i;
            while (i < line.Length && !char.IsWhiteSpace(line[i])) { i++; }
            string text = line[start..i];
            tokens.Add(IsNumberStart(text[0])
                ? new(text, TokenKind.Number, ParseNumber(text))
                : new(text, TokenKind.Word, 0));
        }
        return tokens;
    }

    /// <summary>数值列：<c>*</c> ⇒ <c>-1</c>；其余按 <c>atof</c> 语义截断取整。</summary>
    internal static int ParseNumber(string token)
    {
        if (token.Length == 1 && token[0] == '*') { return -1; }
        if (TryParseNumericPrefix(token, out double value)
            && value is >= int.MinValue and <= int.MaxValue)
        {
            return (int)value;
        }
        throw new FormatException($"MemScript numeric token invalid: '{token}'");
    }

    /// <summary>
    /// ★ G-59②（2026-11-04）：原版 MemScript 的数值列走 <c>atof</c> —— 只吃 token 的
    /// <b>最长合法数字前缀</b>，尾随的非法字符留给下一个 token，不会让整表解析中断。
    /// 整串先按原语义试；失败则逐格回退取最长可解析前缀（<c>12.5x</c> ⇒ 12.5 ⇒ 12、
    /// <c>12e</c> ⇒ 12）。★ 有意<b>不拆 token</b>：拆分会改变一行的列数，可能让后续
    /// 列整体错位；这里只修「畸形数字把整张表炸掉」，列边界保持原样。
    /// </summary>
    private static bool TryParseNumericPrefix(string token, out double value)
    {
        if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
        {
            return true;
        }

        for (int end = token.Length - 1; end >= 1; --end)
        {
            if (double.TryParse(token.AsSpan(0, end), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out value))
            {
                return true;
            }
        }

        value = 0;
        return false;
    }

    internal static int Int(ScriptToken token) => token.Kind == TokenKind.Number
        ? token.Number
        : throw new FormatException($"MemScript expected number, got '{token.Text}'");

    internal static int IntAt(IReadOnlyList<ScriptToken> tokens, int index)
        => index < tokens.Count ? Int(tokens[index]) : throw new FormatException("MemScript row too short");

    internal static string TextAt(IReadOnlyList<ScriptToken> tokens, int index)
        => index < tokens.Count ? tokens[index].Text : throw new FormatException("MemScript row too short");

    private static bool IsNumberStart(char c)
        => c is '*' or '-' or '.' or (>= '0' and <= '9');
}

/// <summary>所有怪物数据表的装载报告（行数 / 装载数 / 拒收分类 / end 是否出现）。</summary>
internal sealed record MonsterTableReport(
    string Name,
    int Rows,
    int Loaded,
    int Rejected,
    int Duplicates,
    int OutOfRange,
    bool EndSeen,
    string? Error)
{
    public bool Ok => Error is null;

    public string Summary => Error is null
        ? $"rows={Rows} loaded={Loaded} rejected={Rejected} duplicates={Duplicates} " +
          $"outOfRange={OutOfRange} end={EndSeen}"
        : $"unavailable ({Error})";
}
