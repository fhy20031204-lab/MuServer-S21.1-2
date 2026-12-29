using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// ★ G-29：<c>Data/Event/EventMapEntryInfoManager.xml</c> 的托管读面 —— 实例服 0x9A 入场档位表。
///
/// <para><b>一手锚点</b>：<c>sub_1402D35C0</c> 的实例服分支用
/// <c>sub_140209D60(&amp;i_19, obj, 1)</c> 求「玩家应进的档」：内部是一棵按事件 ID 建的
/// <c>std::map</c>（1 = BloodCastle），命中事件后遍历 20-dword 的 <c>LevelInfo</c> 记录，
/// 判据 = <c>MinLevel ≤ Level+MasterLevel ≤ MaxLevel</c> ∧
/// <c>record[class+4] != 0</c>（职业旗；另有一条 <c>flag ≤ obj+183 + 1</c> 的进化级别上限，
/// 本件七档全 1 ⇒ 该上限不产生差异，登记为未建模），命中返回 <c>record[1] = EntryLevel</c>。
/// 无命中/事件不存在 ⇒ <c>-1</c>（调用方回 code 2）。</para>
///
/// <para><b>数据面</b>：S21 权威包同件 = 7,167 B / sha256 <c>0ec0899a…1167ea</c>；
/// BloodCastle（ID=1）七档：0=50..399 · 1=400..799 · 2=800..999 · 3=1000..1199 ·
/// 4=1200..1399 · 5=1400..1599 · 6=1600..*；16 职业旗全 1。</para>
///
/// <para><b>职业索引</b>：按 XML 的 <c>DW DK FE MG DL SU RF GL RW SL GC KM LM IK AL CS</c> 顺序
/// 落 16 位掩码；调用方传 <see cref="CharacterAttributes.Class"/>（本仓 0..15 职业序，
/// 与 <see cref="GameServerConfig.LevelUpPointsByClass"/> 同序）。</para>
///
/// <para><b>缺件降级</b>：空表 ⇒ <see cref="ResolveEntryLevel"/> 恒 <c>-1</c> ⇒ 实例服入场
/// 一律「档位不可解」拒绝，不伪造成功。</para>
/// </summary>
internal static class EventMapEntryInfoTable
{
    /// <summary>BloodCastle 的事件 ID（XML <c>&lt;EventInfo ID="1"&gt;</c>）。</summary>
    public const int BloodCastleEventId = 1;

    /// <summary>职业旗数（XML 每行 16 个职业属性）。</summary>
    public const int ClassCount = 16;

    internal readonly record struct Row(int EntryLevel, int MinLevel, int MaxLevel, string Name, int ClassMask);

    private static Dictionary<int, Row[]> _events = new();

    /// <summary>已装载的事件数（0 = 空表）。</summary>
    public static int Count { get; private set; }

    /// <summary>档位未解的次数（空表 / 事件不存在 / 等级或职业不在任何档）。</summary>
    public static int Unresolved { get; private set; }

    public static bool IsLoaded => Count > 0;

    public static bool Load(string path, ServerLog log)
    {
        try
        {
            if (!File.Exists(path))
            {
                Install(new Dictionary<int, Row[]>());
                log.Warn($"[EventMapEntry] 缺件 ⇒ 空表：{path}");
                return false;
            }

            Install(Parse(File.ReadAllText(path)));
            if (Count == 0)
            {
                log.Warn($"[EventMapEntry] 件内没有可解析的 EventInfo：{path}");
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            Install(new Dictionary<int, Row[]>());
            log.Warn($"[EventMapEntry] 解析失败 ⇒ 空表：{path}：{ex.Message}");
            return false;
        }
    }

    internal static void Install(Dictionary<int, Row[]> events)
    {
        _events = events;
        Count = events.Count;
        Unresolved = 0;
    }

    internal static Dictionary<int, Row[]> Parse(string xml)
    {
        var result = new Dictionary<int, Row[]>();
        XDocument doc = XDocument.Parse(xml);
        XElement? root = doc.Root;
        if (root is null)
        {
            return result;
        }

        foreach (XElement eventInfo in root.Elements("EventInfo"))
        {
            if (!int.TryParse((string?)eventInfo.Attribute("ID"), out int eventId))
            {
                continue;
            }

            var rows = new List<Row>();
            foreach (XElement level in eventInfo.Elements("LevelInfo"))
            {
                int entryLevel = ReadInt(level, "EntryLevel", 0);
                int min = ReadInt(level, "MinLevel", 0);
                int max = ReadInt(level, "MaxLevel", -1);
                string name = (string?)level.Attribute("Name") ?? string.Empty;
                int mask = 0;
                string[] classes = ["DW", "DK", "FE", "MG", "DL", "SU", "RF", "GL",
                    "RW", "SL", "GC", "KM", "LM", "IK", "AL", "CS"];
                for (int i = 0; i < classes.Length; i++)
                {
                    if (ReadInt(level, classes[i], 0) != 0)
                    {
                        mask |= 1 << i;
                    }
                }

                rows.Add(new Row(entryLevel, min, max, name, mask));
            }

            if (rows.Count > 0)
            {
                result[eventId] = rows.ToArray();
            }
        }

        return result;
    }

    private static int ReadInt(XElement element, string attribute, int fallback)
        => int.TryParse((string?)element.Attribute(attribute), out int value) ? value : fallback;

    /// <summary>
    /// 求该事件该玩家应进的档（<c>sub_140209D60</c> 的托管等价）。
    /// <paramref name="level"/> 必须由调用方按原生算好（<c>Level + MasterLevel</c>）。
    /// </summary>
    /// <returns>档号；无事件/无命中/职业旗不含该职业 ⇒ <c>-1</c>。</returns>
    public static int ResolveEntryLevel(int eventId, int level, int classIndex)
    {
        if (!_events.TryGetValue(eventId, out Row[]? rows) || (uint)classIndex >= ClassCount)
        {
            Unresolved++;
            return -1;
        }

        int bit = 1 << classIndex;
        foreach (Row row in rows)
        {
            if (level < row.MinLevel || (row.MaxLevel != -1 && level > row.MaxLevel))
            {
                continue;
            }

            if ((row.ClassMask & bit) == 0)
            {
                Unresolved++;
                return -1;
            }

            return row.EntryLevel;
        }

        Unresolved++;
        return -1;
    }
}
