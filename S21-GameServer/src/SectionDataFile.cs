namespace MuServer.GameServer;

/// <summary>
/// MUDevs <b>分节数据件</b>（<c>Data\Event\*.dat</c> 一族）的托管读取层。
///
/// <para><b>件形（一手：权威包 <c>FULL_BASE_S21.1-2_13.03.2026\Data\Event\</c> 实测）</b>：
/// 纯 ASCII / CRLF，结构是「节号行 → <c>//</c> 列名行 → 若干值行 → <c>end</c>」，节间可空行：</para>
/// <code>
/// 0
/// //WarningTime   NotifyTime   EventTime   CloseTime
/// 5               1            15          4
/// end
/// </code>
/// <para>节号行 = <b>整行只有十进制数字</b>（值行 <c>0   20000   5000</c> 含空白，不会被误判成新节）；
/// 一个节里的<b>第一条</b> <c>//</c> 行给出列名，之后的 <c>//</c> 行按注释丢弃；
/// 值行按空白（空格或制表符）切列。</para>
///
/// <para><b>同一族件共用这一个读者</b>：BloodCastle / DevilSquare / ChaosCastleSurvival /
/// CastleDeepEvent / ChaosCastle / IllusionTemple / Kanturu / MossMerchant … 的节号与列名各自不同，
/// 但都是这套「节号 + <c>//</c> 列名 + <c>end</c>」规则 ⇒ 本类只做<b>无类型</b>的节/列寻址，
/// 每个活动的列语义由各自的表类钉死，不在这里猜。</para>
///
/// <para><b>取不到就返回「没有」，不返回 0 冒充 0</b>：<see cref="Section.TryGetInt"/> 对缺列、
/// 越界行、非数值 token 一律 false；通配 <c>*</c> 由 <see cref="TryGetToken"/> 原样交回，
/// 由上层按各节自己的约定解释。</para>
/// </summary>
internal sealed class SectionDataFile
{
    /// <summary>通配 token（件里写作 <c>*</c>）。</summary>
    public const string WildcardToken = "*";

    /// <summary>节号 → 节。缺节就是字典里没有这一项，不返回空壳。</summary>
    private readonly Dictionary<int, Section> _sections = [];

    /// <summary>已解析出的节号（升序），供自检与日志。</summary>
    public IReadOnlyList<int> SectionIndexes => _indexes;

    private readonly List<int> _indexes = [];

    public int SectionCount => _sections.Count;

    /// <summary>取一节；缺节 ⇒ false。</summary>
    public bool TryGetSection(int index, out Section section)
    {
        if (_sections.TryGetValue(index, out Section? found) && found is not null)
        {
            section = found;
            return true;
        }

        section = null!;
        return false;
    }

    /// <summary>
    /// 解析件文。语法错误 ⇒ false 并给出原因（<b>不</b>返回半截表）。
    /// </summary>
    public static bool TryParse(string content, out SectionDataFile file, out string error)
    {
        file = new SectionDataFile();
        error = string.Empty;

        Section? current = null;
        int lineNo = 0;
        foreach (string rawLine in content.Split('\n'))
        {
            lineNo++;
            string line = rawLine.TrimEnd('\r');
            string trimmed = line.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (trimmed == "end")
            {
                if (current is null)
                {
                    error = $"第 {lineNo} 行：end 出现在节外";
                    return false;
                }

                current = null;
                continue;
            }

            // 节号行 = 整行只有数字（值行必然含分隔空白，故不会撞车）。
            if (current is null && IsAllDigits(trimmed) && int.TryParse(trimmed, out int index))
            {
                // ★ 重复节号必须单独报：此前它和「真的缺节号行」共用一条出口 —— 落在下面的
                //   「值行出现在节外」上，把一个形状问题说成另一个，排障会被带偏。
                if (file._sections.ContainsKey(index))
                {
                    error = $"第 {lineNo} 行：节号 {index} 重复（本格式一节一号，重复节号后的行无处归属）";
                    return false;
                }

                var section = new Section(index);
                file._sections[index] = section;
                file._indexes.Add(index);
                current = section;
                continue;
            }

            if (trimmed.StartsWith("//", StringComparison.Ordinal))
            {
                if (current is null)
                {
                    continue;                       // 节外注释直接丢弃（件里没这种形状，防御性放行）
                }

                current.SetColumns(SplitTokens(trimmed[2..]));
                continue;
            }

            if (current is null)
            {
                error = $"第 {lineNo} 行：值行出现在节外（缺节号行）：{trimmed}";
                return false;
            }

            // ★ 节内出现「整行只有数字」⇒ 这是忘写 end 的下一个节号，不是值行（值行按本格式的
            //   前提必含空白分隔）。旧写法不判这一支：它先以 1 个 token 落进值行通道，被列数门
            //   以「值行 token 数与列定义不符」拒掉，列数恰好对上时更糟 —— 节号被当成本节的一条
            //   数据收下，下一节的行全部记到上一节名下。
            if (IsAllDigits(trimmed))
            {
                error = $"第 {lineNo} 行：节内出现裸数字 {trimmed} ⇒ 上一节缺 end 收尾（本格式以 end 分节）";
                return false;
            }

            string[] tokens = SplitTokens(line);
            if (current.Columns.Count == 0)
            {
                error = $"节 {current.Index} 第 {lineNo} 行：值行在列名行之前";
                return false;
            }

            current.AddRow(tokens);
        }

        return true;
    }

    /// <summary>空白切列（空格与制表符等价 —— 件里两样都混用，实测 ChaosCastleSurvival 第 2 节）。</summary>
    private static string[] SplitTokens(string line) =>
        line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static bool IsAllDigits(string s)
    {
        foreach (char c in s)
        {
            if (!char.IsAsciiDigit(c))
            {
                return false;
            }
        }

        return s.Length > 0;
    }

    /// <summary>一节：<see cref="Columns"/> 来自该节首条 <c>//</c> 行，<see cref="Rows"/> 按件内行序。</summary>
    internal sealed class Section
    {
        internal Section(int index) => Index = index;

        public int Index { get; }

        public IReadOnlyList<string> Columns => _columns;

        public IReadOnlyList<string[]> Rows => _rows;

        public int RowCount => _rows.Count;

        private readonly List<string> _columns = [];
        private readonly List<string[]> _rows = [];

        internal void SetColumns(string[] names)
        {
            if (_columns.Count != 0)
            {
                return;                             // 只有首条 // 行定义列名
            }

            _columns.AddRange(names);
        }

        internal void AddRow(string[] tokens) => _rows.Add(tokens);

        /// <summary>列名 → 下标（大小写不敏感，同原生 strcmp 逐字比但件内大小写稳定）。</summary>
        public int IndexOf(string column) => _columns.FindIndex(
            c => string.Equals(c, column, StringComparison.OrdinalIgnoreCase));

        /// <summary>取原始 token；缺列 / 越界行 ⇒ false。</summary>
        public bool TryGetToken(string column, int row, out string token)
        {
            token = string.Empty;
            int at = IndexOf(column);
            if (at < 0 || (uint)row >= (uint)_rows.Count || at >= _rows[row].Length)
            {
                return false;
            }

            token = _rows[row][at];
            return true;
        }

        /// <summary>
        /// 取整列值。<c>*⇒false</c>（通配不是数，交回上层按约定处理）、缺列/越界/非数 ⇒ false。
        /// 支持 <c>0x</c> 前缀 —— 同族件里确有十六进制写法，与原生读者一致。
        /// </summary>
        public bool TryGetInt(string column, int row, out int value)
        {
            value = 0;
            if (!TryGetToken(column, row, out string token) || token == WildcardToken)
            {
                return false;
            }

            return int.TryParse(token.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                    ? token[2..] : token,
                token.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                    ? System.Globalization.NumberStyles.HexNumber : System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out value);
        }

        /// <summary>单行节的便捷取列（本族里「一节只有一行」的标量节很常见，如 BC 第 0 节）。</summary>
        public bool TryGetInt(string column, out int value) => TryGetInt(column, 0, out value);

        /// <summary>该节是否含 <c>*</c> 通配（供上层区分「通配」与「缺列」两种不可解）。</summary>
        public bool IsWildcard(string column, int row) =>
            TryGetToken(column, row, out string token) && token == WildcardToken;
    }
}
