using System.Globalization;

namespace MuServer.GameServer;

/// <summary>
/// <c>Mining.txt</c>（原版装载器 <c>sub_1403BD0D0</c>）—— MemScript 9 列 × 4B = <b>36B/行</b>：
/// <c>+0 Index</c> / <c>+4 Stage</c> / <c>+8 Value</c> / <c>+12 ItemRate</c> / <c>+16 ItemIndex</c> /
/// <c>+20 ItemCount</c> / <c>+24 BonusItemRate</c> / <c>+28 BonusItemIndex</c> / <c>+32 BonusItemCount</c>。
/// <para>★ 数字口径（一手）：MemScript 逐个 token 走 <c>atof</c> 再截断成 int；<b>单字符 <c>*</c> 不是 0</b> ——
/// 原生 tokenizer 对 <c>*</c> 取常量 <c>dword_14083FA28 = -1.0f</c>（2026-11-04 从重建库直读：raw <c>00 00 80 BF</c>），
/// 故解析为 <b>-1</b>。装载器逐行 <c>push_back</c>（不去重、不校验重复键）；<c>end</c> 结束。</para>
/// <para>消费口径：CG <c>0x4C/00</c> 用 <c>(Index, Stage)</c> 线性查表，Stage 键 = 请求 <c>[11] + 1</c>；
/// 首命中即用（重复行按原生“先入先得”）。</para>
/// </summary>
internal sealed class MiningTable
{
    internal const int FieldsPerRow = 9;
    internal const int RowBytes = FieldsPerRow * 4;

    internal sealed record Row(
        int Index, int Stage, int Value, int ItemRate, int ItemIndex, int ItemCount,
        int BonusItemRate, int BonusItemIndex, int BonusItemCount);

    private readonly List<Row> _rows = new();

    internal static MiningTable Empty { get; } = new();
    internal static MiningTable Current { get; private set; } = Empty;
    internal static void Install(MiningTable? table) => Current = table ?? Empty;

    internal IReadOnlyList<Row> Rows => _rows;
    internal int Count => _rows.Count;

    /// <summary>原生扫描：按 <c>(Index, Stage)</c> 顺序找第一条命中；越界/未命中 ⇒ false。</summary>
    internal bool TryGet(int index, int stage, out Row row)
    {
        foreach (Row candidate in _rows)
        {
            if (candidate.Index == index && candidate.Stage == stage)
            {
                row = candidate;
                return true;
            }
        }

        row = null!;
        return false;
    }

    internal static MiningTable Load(string path, ServerLog? log)
    {
        try
        {
            MiningTable table = Parse(File.ReadAllText(path));
            log?.Info($"[Mining] loaded {table.Count} rows from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or FormatException or OverflowException)
        {
            log?.Warn($"[Mining] unavailable: {error.Message}");
            return Empty;
        }
    }

    /// <summary>
    /// MemScript 语义：整份语料按 token 流消费（行边界不参与解析），每 9 个 token 一行；
    /// <c>//</c> 到行尾是注释，<c>end</c> 终止（**逐字节 Ordinal**，一手 <c>sub_1403BD0D0</c> 比 <c>aEnd_87</c> 的四字节 <c>65 6e 64 00</c> ⇒ <c>END</c> 是一条数据）。<c>*</c> ⇒ -1，其余 <c>atof</c> 后按 float→int 截断。
    /// </summary>
    internal static MiningTable Parse(string content)
    {
        var table = new MiningTable();
        List<string> tokens = Tokenize(content);
        for (int cursor = 0; cursor + FieldsPerRow <= tokens.Count; cursor += FieldsPerRow)
        {
            int[] fields = new int[FieldsPerRow];
            for (int field = 0; field < FieldsPerRow; field++)
            {
                fields[field] = ParseNumber(tokens[cursor + field]);
            }

            table._rows.Add(new Row(
                fields[0], fields[1], fields[2], fields[3], fields[4],
                fields[5], fields[6], fields[7], fields[8]));
        }

        return table;
    }

    private static List<string> Tokenize(string content)
    {
        var tokens = new List<string>();
        foreach (string source in content.Split('\n'))
        {
            string line = source;
            int comment = line.IndexOf("//", StringComparison.Ordinal);
            if (comment >= 0) { line = line[..comment]; }

            foreach (string token in line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                // 一手：MemScript 收尾是**逐字节 Ordinal**（`sub_1403BD0D0` 把 `aEnd_87` = "end" 的四字节
                //   `65 6e 64 00` 与词缓冲逐字节比，n4==4 才返回）⇒ `END`/`End` 在原生是一条**数据**，
                //   大小写放宽会把「大写 END 之后的整表」静默丢掉（与 JS/DS 轮 A-11 那条同族）。
                if (token.Equals("end", StringComparison.Ordinal))
                {
                    return tokens;
                }

                tokens.Add(token);
            }
        }

        return tokens;
    }

    private static int ParseNumber(string token)
    {
        // 原生：单字符 '*' ⇒ *(float*)&dword_14083FA28 = -1.0f；其他 ⇒ **atof**。
        // ★ 2026-11-05 一手订正：`atof` 是**前缀**解析（`12abc` ⇒ 12.0，一个数字都没有 ⇒ 0.0），
        //   而上一版用 `double.Parse` ⇒ 语料里只要夹进一个非数字 token（例如把收尾写成大写 `END`，
        //   原生那侧它本就是一条数据）就抛 FormatException；`Load` 的 catch 只收
        //   IOException / UnauthorizedAccessException / InvalidDataException / XmlException ⇒
        //   **开局装载直接把整个 GameServer 打崩**，而原生同输入只是把那一格读成 0。
        //   ⚠ 未复刻的一支：strtod 也认十六进制浮点（`0x1p3`），全部部署语料里无此类 token ⇒ 不复刻，
        //   走下面的十进制前缀后落 0。
        if (token == "*") { return -1; }

        int cursor = 0;
        if (cursor < token.Length && (token[cursor] == '+' || token[cursor] == '-')) { cursor++; }

        int digitsStart = cursor;
        while (cursor < token.Length && char.IsAsciiDigit(token[cursor])) { cursor++; }

        if (cursor < token.Length && token[cursor] == '.')
        {
            cursor++;
            while (cursor < token.Length && char.IsAsciiDigit(token[cursor])) { cursor++; }
        }

        if (cursor > digitsStart && cursor < token.Length && (token[cursor] == 'e' || token[cursor] == 'E'))
        {
            int probe = cursor + 1;
            if (probe < token.Length && (token[probe] == '+' || token[probe] == '-')) { probe++; }
            if (probe < token.Length && char.IsAsciiDigit(token[probe]))
            {
                cursor = probe;
                while (cursor < token.Length && char.IsAsciiDigit(token[cursor])) { cursor++; }
            }
        }

        return !double.TryParse(token.AsSpan(0, cursor), NumberStyles.Float, CultureInfo.InvariantCulture,
            out double value)
            ? 0
            : (int)(float)value;
    }
}