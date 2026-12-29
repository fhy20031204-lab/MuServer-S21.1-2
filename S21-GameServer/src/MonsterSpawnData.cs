using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

internal sealed record MonsterDefinition(int Class, int Level, float MaxLife, float MaxMana,
    int RegenSeconds, IReadOnlyDictionary<string, int> Fields, int AttackIntervalMs = 0, string Name = "");

internal sealed record MonsterSpawn(int Class, int ObjectType, int Map, int Range,
    int BeginX, int BeginY, int EndX, int EndY, int Direction, int Quantity,
    int Element, int? RespawnMilliseconds, bool RandomAroundPoint = false);

/// <summary>S21 MonsterList 与 MonsterSetBase XML；EVENT 交由活动系统创建。</summary>
internal static class MonsterSpawnData
{
    private static readonly (string Xml, string Property)[] FieldMap =
    [
        ("DamageMin", "PhysiDamageMin"), ("DamageMax", "PhysiDamageMax"),
        ("Defense", "Defense"), ("MagicDefense", "MagicDefense"),
        ("AttackRate", "AttackSuccessRate"), ("DefenseRate", "DefenseSuccessRate"),
        ("MoveRange", "MoveRange"), ("AttackRange", "AttackRange"),
        ("ViewRange", "ViewRange"), ("MoveSpeed", "MoveSpeed"),
        ("Attribute", "Attribute"), ("MonsterExpLevel", "m_MonsterExpLevel"), ("MoneyRate", "MoneyRate"),
        // ★ G-02：普通掉落的除数（对象 +990，属性名 ItemRate；原版 sub_1403C1540 读
        //   `*(_WORD*)(monster + 990)`，为 0 时兜 1，再 `rand() % 除数 < 阈值` 判落）。
        ("ItemRate", "ItemRate")
    ];

    public static IReadOnlyDictionary<int, MonsterDefinition> LoadDefinitions(string path)
    {
        XElement root = XDocument.Load(path).Root ?? throw new InvalidDataException("MonsterList root missing");
        if (root.Name != "MonsterList") { throw new InvalidDataException("Expected MonsterList"); }
        var result = new Dictionary<int, MonsterDefinition>();
        foreach (XElement row in root.Elements("Monster"))
        {
            int index = Read(row, "Index", 0, ushort.MaxValue);
            var fields = new Dictionary<string, int>();
            foreach (var (xml, property) in FieldMap)
            {
                if (row.Attribute(xml) is not null) { fields[property] = Read(row, xml, 0, int.MaxValue); }
            }
            var definition = new MonsterDefinition(index, Read(row, "Level", 0, ushort.MaxValue),
                Read(row, "MaxLife", 0, int.MaxValue), Read(row, "MaxMana", 0, int.MaxValue),
                Read(row, "RegenTime", 0, int.MaxValue / 1000), fields,
                Read(row, "AttackSpeed", 0, int.MaxValue), row.Attribute("Name")?.Value ?? "");
            if (!result.TryAdd(index, definition)) { throw new InvalidDataException($"Duplicate monster {index}"); }
        }
        return result;
    }

    public static IReadOnlyList<MonsterSpawn> LoadSpawns(string path, int map, out int deferredEvents)
    {
        if (map < 0 || map >= MapCollisionTables.MapSlotCount) { throw new InvalidDataException("Invalid spawn map"); }
        // 原版装载器（sub_1403D9F60 一族）能容忍 `003 - Noria.xml` 第 11-12 行的嵌套注释
        // `<!--<Config .../> <!-- "Cherry Blossom Spirit" --> -->`；.NET XML 1.0 明确禁止
        // 注释嵌套，XDocument.Load 会抛 XmlException。这是装载容错差异，不是数据损坏：
        // 这里先把深度 >1 的内层 `<!--`/`-->` 标记剥掉（内容仍留在外层注释内），再解析。
        string xml = StripNestedXmlComments(File.ReadAllText(path));
        XElement root = XDocument.Parse(xml).Root ?? throw new InvalidDataException("MonsterSetBase root missing");
        if (root.Name != "MonsterSetBase") { throw new InvalidDataException("Expected MonsterSetBase"); }
        deferredEvents = root.Element("EVENT")?.Elements("Config").Count() ?? 0;
        var result = new List<MonsterSpawn>();
        int count = 0;
        foreach (XElement section in root.Elements())
        {
            if (section.Name == "EVENT") { continue; }
            bool spot = section.Name == "SPOT";
            if (!spot && section.Name != "NPC" && section.Name != "MONSTER")
            {
                throw new InvalidDataException($"Unsupported MonsterSetBase section {section.Name}");
            }
            foreach (XElement row in section.Elements("Config"))
            {
                int x = Read(row, spot ? "BeginPosX" : "PositionX", 0, 255);
                int y = Read(row, spot ? "BeginPosY" : "PositionY", 0, 255);
                // 原版 sub_1403D9F60 用 strtol 读 EndPosX/Y，不校验与 Begin 的大小关系
                // （源包 100/110/134-137 等图确有 End < Begin 的合法刷点）。本仓不拒收，
                // 但在装载期归一成 [min,max]，避免 MonsterWorld 的 Random.Next(min,max)
                // 收到反向区间而抛异常（登记为与原版“原样存储”的差异）。
                int rawEndX = x;
                int rawEndY = y;
                if (spot)
                {
                    rawEndX = Read(row, "EndPosX", 0, 255);
                    rawEndY = Read(row, "EndPosY", 0, 255);
                }
                int endX = Math.Max(x, rawEndX);
                int endY = Math.Max(y, rawEndY);
                x = Math.Min(x, rawEndX);
                y = Math.Min(y, rawEndY);
                int quantity = spot ? Read(row, "Quantity", 0, GameObjectTable.NonPlayerSlotCount) : 1;
                count = checked(count + quantity);
                if (count > GameObjectTable.NonPlayerSlotCount) { throw new InvalidDataException("Spawn capacity exceeds 20000"); }
                int? respawn = row.Attribute("RewpawnTime") is null ? null
                    : Read(row, "RewpawnTime", -1, int.MaxValue);
                result.Add(new(Read(row, "Class", 0, ushort.MaxValue),
                    section.Name == "NPC" ? GameObject.ObjectTypeNpc : GameObject.ObjectTypeMonster,
                    map, Read(row, "Range", 0, short.MaxValue), x, y, endX, endY,
                    Read(row, "Direction", -1, 255), quantity, ReadAtoi(row, "Element"), respawn,
                    section.Name == "MONSTER"));
            }
        }
        return result;
    }

    /// <summary>
    /// 注释感知的嵌套注释剥离：扫描 <c>&lt;!--</c>/<c>--&gt;</c> 维护深度，深度 &gt; 1 的标记
    /// 整个去掉；外层注释的内容原样保留（因此只被外层注释掉的 Config 仍然不会变成数据行）。
    /// 不用非贪婪正则 —— 那会把内层 <c>--&gt;</c> 留在文本里，得到仍是非法 XML。
    /// </summary>
    internal static string StripNestedXmlComments(string text)
    {
        var builder = new System.Text.StringBuilder(text.Length);
        int depth = 0;
        int i = 0;
        while (i < text.Length)
        {
            if (i + 3 < text.Length && text[i] == '<' && text[i + 1] == '!'
                && text[i + 2] == '-' && text[i + 3] == '-')
            {
                depth++;
                if (depth == 1) { builder.Append("<!--"); }
                i += 4;
                continue;
            }
            if (i + 2 < text.Length && text[i] == '-' && text[i + 1] == '-' && text[i + 2] == '>')
            {
                if (depth <= 1) { builder.Append("-->"); }
                if (depth > 0) { depth--; }
                i += 3;
                continue;
            }
            if (depth <= 1) { builder.Append(text[i]); }
            i++;
        }
        return builder.ToString();
    }

    private static int Read(XElement row, string name, int min, int max)
    {
        if (!int.TryParse(row.Attribute(name)?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            || value < min || value > max)
        {
            throw new InvalidDataException($"Invalid {row.Name}.{name}: {row.Attribute(name)?.Value}");
        }
        return value;
    }

    /// <summary>原版该列走 <c>strtol</c>：非数字串（如 <c>Element="."</c>）落 0，不报错。</summary>
    private static int ReadAtoi(XElement row, string name)
    {
        string? raw = row.Attribute(name)?.Value;
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0;
    }
}
