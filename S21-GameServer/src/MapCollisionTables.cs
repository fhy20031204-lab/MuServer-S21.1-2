using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>MapAttribute.xml 装载结果（机器账）。</summary>
internal sealed record MapAttributeLoadReport
{
    public bool Ok => Error is null;
    public string? Error { get; init; }

    /// <summary><c>&lt;Map&gt;</c> 行总数。</summary>
    public int Rows { get; init; }

    /// <summary>MapNumber 越界被拒的行数（原版门 <c>&gt; 0xF4</c> ⇒ error log + 跳过）。</summary>
    public int NumberRejected { get; init; }

    /// <summary>引用的 Terrain 文件清单（装载成功时填充；用于部署面核对）。</summary>
    public IReadOnlyList<string> ReferencedFiles { get; init; } = [];
}

/// <summary>Terrain .att 文件装载结果（机器账）。</summary>
internal sealed record TerrainLoadReport
{
    public bool Ok => Error is null;
    public string? Error { get; init; }

    /// <summary>成功装载的地图数。</summary>
    public int MapsLoaded { get; init; }

    /// <summary>XML 已引用但文件缺失的地图数（按原版行为 = 空像地图，落「全放行」缺省）。</summary>
    public int Missing { get; init; }

    /// <summary>缺失清单（首 8 个）。</summary>
    public IReadOnlyList<string> MissingNames { get; init; } = [];
}

/// <summary>
/// 地图碰撞位图（第五十轮，总账 §61.4 第一刀）：
/// <b>MapAttribute.xml（245 图记录表）+ Terrain\*.att（256×256 属性格）</b>的最小注入模型 ——
/// 地图移动引擎 <c>sub_1404AD190</c> 落点随机化与 Lua <c>MoveObjectTo</c> 的共用数据源。
///
/// <para><b>一手取证（2026-09-22，伪码存档 <c>.ida-mcp/_next_mapattr_loader.c</c> /
/// <c>_next_terrain_loader.c</c> / <c>_next_cmapclass_load.c</c>）：</b></para>
/// <list type="bullet">
/// <item><b>MapAttribute.xml</b>：装载器 <c>sub_1402504A0</c>（XML 根 <c>MapAttribute</c>，
///   <c>&lt;Map MapNumber="…" FileName="…" Name="…"/&gt;</c>）：<c>MapNumber &gt; 0xF4</c> ⇒
///   <c>[MapAttribute][Load] error map number overflow</c> + 拒；结果写 245×40B 记录区
///   （+0 MapNumber i32 初 −1 / +8 FileName 字符串）。★ <c>Name</c> 列装载器<b>不读</b>（xref 无消费）。</item>
/// <item><b>编排器</b> <c>sub_14043E590</c>：先装 XML，再 <c>n=0..244</c> 循环
///   <c>wsprintfA("Terrain\\%s")</c> → <c>sub_1403AE5D0(CMapClass[n], 路径, n)</c> 读 .att 进位图。
///   特殊地图多实例：地图 34 装 PEACE/OCCUPIED/WAR 三份、地图 39 装 CLOSE/OPEN 两份
///   （独立 CMapClass 根 <c>qword_148AF9278</c> 等 5 个）—— 本模型按 XML 声明只建 0..244 主实例，
///   多实例切换的消费面属事件系统（登记，不在本刀）。</item>
/// <item><b>.att 文件布局</b>（<c>sub_1403AE5D0</c>，CreateFileA+ReadFile 三次 1B + 一次 n 字节）：
///   <c>[0]</c> 忽略字节 · <c>[1]</c> 宽−1 · <c>[2]</c> 高−1，随后 <c>width×height</c> 字节格子。
///   宽/高写 <c>CMapClass+32/+36</c>（i32）；格子缓冲 GlobalAlloc(GPTR) 写 <c>+24</c>；
///   另在 <c>+107184</c> 建 2B/格的扩展缓冲（本轮登记不消费）。Terrain1.att 实测 65,539 B =
///   3 + 256×256（头 <c>00 FF FF</c> ⇒ 256×256）。</item>
/// <item><b>消费判据（<c>_teleport_gate.c</c> 0x1404ad3a7..0x1404ad3ea，第五十轮逐行对撞）</b>：
///   <c>0 ≤ x &lt; 宽 ∧ 0 ≤ y &lt; 高</c> 否则按「撞」处理 →
///   <c>cell = bitmap[x + width * y]</c> →
///   <c>(cell &amp; 4) == 0 ∧ (cell &amp; 8) == 0</c> 才可落（<b>&amp;4 占位 / &amp;8 禁入</b>）；
///   先 &amp;4 后 &amp;8 两道独立判（&amp;4 过了才试 &amp;8）；50 次重试上限在引擎侧，不在本模型。</item>
/// </list>
///
/// <para><b>数据源与代别</b>：MUPAK MUS2026（S21.1-2）包
/// <c>Data\Move\MapAttribute.xml</c> + <c>Data\Terrain\*.att</c>；MapAttribute.xml 与权威包
/// sha256 逐字节同代（b4eab750…，两边 145 行）；81 份被引用 .att 中 79 份两包同名同 hash
/// （抽验 Terrain1/12/25 全等）。<b>TerrainNull.att / Terrain35.att 两包皆缺</b>
/// （XML 引用但无文件）⇒ 照原版 fopen 失败 = 空像地图（全放行）登记，不伪造文件。</para>
///
/// <para><b>零初始化语义照抄</b>：原版 CMapClass 数组静态分区清零（245×107,240B），
/// 未装载地图的 +32/+36 = 0 ⇒ 消费判据 <c>x &lt; 0 ∧ y &lt; 0</c> 恒假 ⇒ <b>全放行</b>。
/// 本模型同样以空表为未装载形态，缺文件地图与未装载同像。</para>
/// </summary>
internal static class MapCollisionTables
{
    /// <summary>地图记录上界（原版 <c>MapNumber &gt; 0xF4</c> 拒；实例数组 245 份）。</summary>
    public const int MapSlotCount = 0xF5;

    /// <summary>格子掩码：占位（不可落点，引擎 &amp;4 门）。</summary>
    public const byte MaskOccupied = 0x04;

    /// <summary>格子掩码：禁入（引擎 &amp;8 门）。</summary>
    public const byte MaskBlocked = 0x08;

    /// <summary>格子掩码：安全区（现有怪物落点伪码的独立 &amp;1 排除门）。</summary>
    public const byte MaskSafeZone = 0x01;

    /// <summary>单图记录：MapNumber + FileName（原版记录区 +0/+8；Name 列不装载）。</summary>
    internal sealed record MapEntry(int MapNumber, string FileName);

    private static readonly MapEntry?[] MapSlots = new MapEntry?[MapSlotCount];

    /// <summary>每图碰撞格子（缺文件/未装载 = null ⇒ IsWalkable 恒 true，照原版零尺寸像）。</summary>
    private static readonly Dictionary<int, TerrainBitmap> Bitmaps = new();

    public static int MapCount { get; private set; }

    /// <summary>已装载 .att 的地图数（≠ MapCount：XML 引用但文件缺失的图不算）。</summary>
    public static int BitmapCount => Bitmaps.Count;

    /// <summary>图号有真实 .att 位图；缺地形图按原版零尺寸像不在此算作有效地形。</summary>
    public static bool HasTerrain(int mapNumber)
        => Bitmaps.TryGetValue(mapNumber, out TerrainBitmap? bitmap) && bitmap is not null;

    /// <summary>地面物品候选格静态地形门：仅检查 .att 的 &amp;4 / &amp;8，运行时 &amp;2 预留位另存。</summary>
    public static bool IsItemDropAllowed(int mapNumber, int x, int y)
        => Bitmaps.TryGetValue(mapNumber, out TerrainBitmap? bitmap) && bitmap is not null
            && bitmap.IsWalkable(x, y);

    public static bool TryGetMap(int mapNumber, out MapEntry entry)
    {
        if ((uint)mapNumber >= MapSlotCount)
        {
            entry = new MapEntry(-1, string.Empty);
            return false;
        }

        MapEntry? found = MapSlots[mapNumber];
        if (found is null)
        {
            entry = new MapEntry(-1, string.Empty);
            return false;
        }

        entry = found;
        return true;
    }

    /// <summary>
    /// 落点判据（引擎 0x1404ad3a7..0x1404ad3ea 同款）：
    /// 无位图 ⇒ 放行（原版零尺寸像）；<c>0 ≤ x &lt; 宽 ∧ 0 ≤ y &lt; 高</c> 出界 ⇒ 拒；
    /// <c>cell = bitmap[x + width*y]</c>；<c>&amp;4</c> 或 <c>&amp;8</c> 任一命中 ⇒ 拒（先 4 后 8 两道门）。
    /// </summary>
    public static bool IsWalkable(int mapNumber, int x, int y)
    {
        if (!Bitmaps.TryGetValue(mapNumber, out TerrainBitmap? bitmap) || bitmap is null)
        {
            return true;
        }

        return bitmap.IsWalkable(x, y);
    }

    /// <summary>
    /// 安全区格查询。位图缺失时返回 false；战斗调用方再与 <see cref="IsWalkable"/> 组合，
    /// 因而缺图沿用移动判据的原版空像放行语义，不沿用刷点的缺图拒绝语义。
    /// </summary>
    public static bool IsSafeZone(int mapNumber, int x, int y)
        => Bitmaps.TryGetValue(mapNumber, out TerrainBitmap? bitmap) && bitmap is not null
            && bitmap.IsSafeZone(x, y);

    /// <summary>
    /// 当前 GS 的战斗位置门：必须在可走格且不在安全区。安全区位来自已证的 &amp;1
    /// 落点排除位；该位置门是战斗策略模型，原版战斗函数是否复用同一位仍未取证。
    /// 无位图时遵循 <see cref="IsWalkable"/> 的零尺寸像放行行为。
    /// </summary>
    public static bool CanFightAt(int mapNumber, int x, int y)
        => (uint)mapNumber < MapSlotCount && (uint)x <= byte.MaxValue && (uint)y <= byte.MaxValue
            && IsWalkable(mapNumber, x, y) && !IsSafeZone(mapNumber, x, y);

    /// <summary>S21 0x1403DC3A0 怪物随机落点还排除安全区 &amp;1；缺地形保持待生成。</summary>
    public static bool CanSpawnMonster(int mapNumber, int x, int y)
        => Bitmaps.TryGetValue(mapNumber, out TerrainBitmap? bitmap)
            && bitmap.CanSpawnMonster(x, y);

    public static void LoadMaps(IEnumerable<MapEntry> entries)
    {
        MapCount = 0;
        foreach (MapEntry entry in entries)
        {
            if ((uint)entry.MapNumber >= MapSlotCount)
            {
                continue;
            }

            MapSlots[entry.MapNumber] = entry;
            MapCount++;
        }
    }

    /// <summary>装载单图位图（.att 解析在 <see cref="TerrainBitmap.Load"/>；调用方保证文件存在）。</summary>
    public static void LoadBitmap(int mapNumber, TerrainBitmap bitmap)
    {
        if ((uint)mapNumber < MapSlotCount)
        {
            Bitmaps[mapNumber] = bitmap;
        }
    }

    public static void Clear()
    {
        Array.Clear(MapSlots);
        Bitmaps.Clear();
        MapCount = 0;
    }
}

/// <summary>
/// 单图碰撞位图（原版 CMapClass 最小像）：头 3 字节 = <c>[忽略][宽−1][高−1]</c>，
/// 随后 <c>width×height</c> 字节格子；索引 <c>x + width*y</c>。
/// </summary>
internal sealed class TerrainBitmap
{
    public int Width { get; private set; }

    public int Height { get; private set; }

    private byte[] _cells = [];

    public static TerrainBitmap Load(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length < 3)
        {
            throw new InvalidDataException($"Terrain 文件过短（{bytes.Length} B）：<3B 头");
        }

        var bitmap = new TerrainBitmap
        {
            Width = bytes[1] + 1,
            Height = bytes[2] + 1,
        };
        int expected = bitmap.Width * bitmap.Height;
        if (bytes.Length < 3 + expected)
        {
            throw new InvalidDataException($"Terrain 格子区过短：需 {expected} 格，实得 {bytes.Length - 3}");
        }

        bitmap._cells = bytes[3..(3 + expected)];
        return bitmap;
    }

    /// <summary>引擎同款判据：出界拒；<c>&amp;4</c> / <c>&amp;8</c> 任一命中拒（先 4 后 8）。</summary>
    public bool IsWalkable(int x, int y)
    {
        if (x < 0 || y < 0 || x >= Width || y >= Height)
        {
            return false;
        }

        byte cell = _cells[x + (Width * y)];
        return (cell & MapCollisionTables.MaskOccupied) == 0
            && (cell & MapCollisionTables.MaskBlocked) == 0;
    }

    /// <summary>直读格子值（自检锚点用）。</summary>
    public byte Cell(int x, int y) => _cells[x + (Width * y)];

    public bool CanSpawnMonster(int x, int y)
        => IsWalkable(x, y) && !IsSafeZone(x, y);

    /// <summary>安全区位独立读取；越界没有格子，故返回 false。</summary>
    public bool IsSafeZone(int x, int y)
        => x >= 0 && y >= 0 && x < Width && y < Height
            && (Cell(x, y) & MapCollisionTables.MaskSafeZone) != 0;

    /// <summary>战斗位置门；可走性负责已载入地图边界与占位/禁入位。</summary>
    public bool CanFightAt(int x, int y) => IsWalkable(x, y) && !IsSafeZone(x, y);
}

/// <summary>
/// 两件数据源的真实装载器（第五十轮）：
/// <c>Data\Move\MapAttribute.xml</c>（XML 根 <c>MapAttribute</c>，装载器 <c>sub_1402504A0</c>）与
/// <c>Data\Terrain\*.att</c>（<c>sub_1403AE5D0</c>，经编排器 <c>sub_14043E590</c> 循环 0..244）。
/// 装载次序照原版：先 XML 后 .att 循环；缺文件按原版 fopen 失败 = 空像放行（不抛、不占位）。
/// </summary>
internal static class MapCollisionLoader
{
    /// <summary>MapAttribute.xml 根元素名（原版 j_strcmp 的比较对象）。</summary>
    public const string RootName = "MapAttribute";

    public static IReadOnlyList<MapCollisionTables.MapEntry> LoadMapAttributes(
        string path,
        ServerLog? log,
        out MapAttributeLoadReport report)
    {
        var definitions = new List<MapCollisionTables.MapEntry>();
        var referenced = new List<string>();
        if (!TryOpen(path, log, out XDocument? document, out string? error))
        {
            report = new MapAttributeLoadReport { Error = error, ReferencedFiles = referenced };
            return definitions;
        }

        int rows = 0;
        int rejected = 0;
        foreach (XElement element in document!.Root!.Elements("Map"))
        {
            rows++;
            int mapNumber = GetInt(element, "MapNumber", -1);
            string? fileName = (string?)element.Attribute("FileName");
            if (mapNumber < 0 || mapNumber >= MapCollisionTables.MapSlotCount)
            {
                rejected++;
                log?.Warn($"[MapAttribute][Load] error map number overflow [Number:{mapNumber}]");
                continue;
            }

            definitions.Add(new MapCollisionTables.MapEntry(mapNumber, fileName ?? string.Empty));
            if (!string.IsNullOrWhiteSpace(fileName))
            {
                referenced.Add(fileName);
            }
        }

        report = new MapAttributeLoadReport
        {
            Rows = rows,
            NumberRejected = rejected,
            ReferencedFiles = referenced,
        };
        log?.Info($"[MapAttribute] 装载完成：行 {rows} ⇒ 图 {definitions.Count}（MapNumber 越界拒 {rejected}）");
        return definitions;
    }

    /// <summary>
    /// Terrain 装载编排（<c>sub_14043E590</c> 循环体最小像）：按已装载的 MapAttribute 记录
    /// 逐图找 <c>Terrain\&lt;FileName&gt;</c>，读成功的进位图表；缺失的登记后放行（原版 fopen 失败像）。
    /// </summary>
    public static void LoadTerrains(
        string terrainDirectory,
        ServerLog? log,
        out TerrainLoadReport report)
    {
        int loaded = 0;
        var missing = new List<string>();
        for (int mapNumber = 0; mapNumber < MapCollisionTables.MapSlotCount; mapNumber++)
        {
            if (!MapCollisionTables.TryGetMap(mapNumber, out MapCollisionTables.MapEntry entry)
                || string.IsNullOrWhiteSpace(entry.FileName))
            {
                continue;
            }

            string path = Path.Combine(terrainDirectory, entry.FileName);
            if (!File.Exists(path))
            {
                missing.Add(entry.FileName);
                continue;
            }

            try
            {
                MapCollisionTables.LoadBitmap(mapNumber, TerrainBitmap.Load(path));
                loaded++;
            }
            catch (Exception ex)
            {
                missing.Add($"{entry.FileName}（{ex.Message}）");
                log?.Warn($"[Terrain] {entry.FileName} 装载失败：{ex.Message}");
            }
        }

        report = new TerrainLoadReport
        {
            MapsLoaded = loaded,
            Missing = missing.Count,
            MissingNames = missing.Distinct().Take(8).ToList(),
        };
        log?.Info(
            $"[Terrain] 装载完成：{loaded} 图进位图（缺失 {missing.Count} 图" +
            (missing.Count > 0 ? $"：{string.Join(" / ", missing.Distinct().Take(8))} 等；同名文件多图复用，按图计）" : "）"));
    }

    private static bool TryOpen(string path, ServerLog? log, out XDocument? document, out string? error)
    {
        document = null;
        error = null;
        if (!File.Exists(path))
        {
            error = $"表文件缺失：{path}";
            log?.Warn($"[MapAttribute] {error}");
            return false;
        }

        try
        {
            document = XDocument.Load(path);
        }
        catch (Exception ex)
        {
            error = $"解析失败：{path}（{ex.GetType().Name}: {ex.Message}）";
            log?.Warn($"[MapAttribute] {error}");
            return false;
        }

        if (document.Root is null || document.Root.Name.LocalName != RootName)
        {
            error = $"根元素不是 <{RootName}>：{path}（实得 <{document.Root?.Name.LocalName ?? "null"}>）";
            log?.Warn($"[MapAttribute] {error}");
            return false;
        }

        return true;
    }

    private static int GetInt(XElement element, string attribute, int fallback)
    {
        XAttribute? value = element.Attribute(attribute);
        if (value is null)
        {
            return fallback;
        }

        return int.TryParse(value.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
            ? parsed
            : fallback;
    }
}
