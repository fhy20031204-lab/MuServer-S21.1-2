using System.Text.RegularExpressions;

namespace MuServer.DataServer;

/// <summary>
/// 批P 台账自洽机检（2026-10-23 新增，治「台账失真」）：
/// <see cref="FeatureCatalog"/> 的每一条都必须**打得开、指得着**。
///
/// <para>病根（_功能面对照/00-总览与补做优先级.md §二.4）：66 条里曾有 24 条指向不存在的
/// handler 文件（仅 1 条是 `C` 前缀命名漂移，23 条真无文件），且 sql-ready 会掩盖写侧缺失。
/// 台账本身不作完成度口径（铁律：完成度从 DataServerHost.cs + 代码反推），
/// 但它**不能靠指向开不了的文件来撒谎** —— 本门把这条铁律变成回归护栏。</para>
///
/// <para>判据（DS 侧对应 GS 的 G11「主档 handler 自洽」门，S21-GameServer/tools/preflight.py）：
///   P1 非 retired 条目：HandlerFile 相对项目源码根**必须存在**；
///   P2 该文件内声明的类中**至少一个**出现在 DataServerHost.cs 的
///      <c>_dispatcher.Register(new 类名(</c> 注册表里（源码文本解析口径与 gap_reconcile/
///      本仓注册计数一致 —— dispatcher 装配全在该构造函数里，见 DataServerHost.cs）；
///   P3 retired 条目：HandlerFile **必须为空串**（不允许"退役了还指着文件"）；
///   P4 状态词表封闭：implemented / sql-ready / planned / retired 之外一律红；
///   P5 <see cref="FeatureCatalog.KnownHeadToClass"/> 的三个 head 家族（0x00/0x05/0x0E）
///      的承载类（RegistrationHandler / WarehouseHandler / CharacterHandler）必须在注册表里。
///
/// 本台账不承载结构化的 (head,sub) 列，故 (head,sub) 级可达性由 P2 的**类级可达**代理
/// （条目注记里的 0xNN/ss 只作证据锚点，不机判）；抓包回填 head/sub 列时再收紧。</para>
///
/// <para>失败消息一律点名条目 ClassName 与文件路径 —— 未来回归一眼看出是哪条台账在漂。</para>
/// </summary>
internal static class SelfTestBatchP
{
    private static readonly string[] AllowedStatuses = { "implemented", "sql-ready", "planned", "retired" };

    // 与 HeadDispatcher.Register 的实际装配方式一致：全部发生在 DataServerHost 构造函数里
    //（DataServerHost.cs:139-569），注释掉的注册（行首 //）不计 —— 与 gap_reconcile 同口径。
    private static readonly Regex RegisterRx = new(@"^\s*_dispatcher\.Register\(new\s+([A-Za-z_]\w*)\(", RegexOptions.Multiline);
    private static readonly Regex ClassDeclRx = new(@"\bclass\s+([A-Za-z_]\w*)");

    public static void Run()
    {
        string root = FindSourceRoot();
        string hostPath = Path.Combine(root, "DataServerHost.cs");
        Assert(File.Exists(hostPath), $"批P: 在源码根 {root} 下找不到 DataServerHost.cs");

        var registered = new HashSet<string>(
            RegisterRx.Matches(File.ReadAllText(hostPath)).Select(m => m.Groups[1].Value),
            StringComparer.Ordinal);
        // 注册表解析防呆：解析出 0 个类 = 正则或宿主文件漂了，绝不允许"全绿"假象。
        Assert(registered.Count >= 150,
            $"批P: DataServerHost.cs 只解析出 {registered.Count} 个注册类（<150 视为解析失效，宁红不假绿）");

        foreach (FeatureEntry e in FeatureCatalog.All)
        {
            Assert(Array.IndexOf(AllowedStatuses, e.Status) >= 0,
                $"批P: 台账条目 {e.ClassName} 状态词非法：\"{e.Status}\"（词表 {string.Join('/', AllowedStatuses)}）");

            if (e.Status == "retired")
            {
                Assert(e.HandlerFile.Length == 0,
                    $"批P: 台账条目 {e.ClassName} 标 retired 却仍指着文件 \"{e.HandlerFile}\" —— 退役条目路径必须置空");
                continue;
            }

            Assert(e.HandlerFile.Length > 0,
                $"批P: 台账条目 {e.ClassName} 状态 {e.Status} 但 HandlerFile 为空 —— 非 retired 条目必须给可打开的承载文件");

            string file = Path.Combine(root, e.HandlerFile.Replace('/', Path.DirectorySeparatorChar));
            Assert(File.Exists(file),
                $"批P: 台账条目 {e.ClassName} 的 HandlerFile 不存在：{e.HandlerFile}（相对 {root}）");

            var decls = new HashSet<string>(
                ClassDeclRx.Matches(File.ReadAllText(file)).Select(m => m.Groups[1].Value),
                StringComparer.Ordinal);
            string[] reachable = decls.Where(registered.Contains).ToArray();
            Assert(reachable.Length > 0,
                $"批P: 台账条目 {e.ClassName} 指向 {e.HandlerFile}，但该文件内没有任何类出现在 " +
                $"DataServerHost.cs 的 _dispatcher.Register(new …) 注册表里（承载类失联 = 台账失真回归）");
        }

        // P5：KnownHeadToClass 的 head 家族必须真有注册承载类（HeadDispatcher 兜底日志直接引用它）。
        (byte Head, string Cls)[] families = { (0x00, "RegistrationHandler"), (0x05, "WarehouseHandler"), (0x0E, "CharacterHandler") };
        foreach ((byte head, string cls) in families)
        {
            Assert(registered.Contains(cls),
                $"批P: FeatureCatalog.KnownHeadToClass 宣称 head 0x{head:X2} 家族由 {cls} 承载，但它不在 DataServerHost.cs 注册表里");
            Assert(FeatureCatalog.ClassForHead(head) is not null,
                $"批P: KnownHeadToClass 丢失 head 0x{head:X2}");
        }
    }

    /// <summary>
    /// 源码根探测：从 exe 目录与进程 cwd 分别**向上**找同时含
    /// DataServerHost.cs 与 FeatureCatalog.cs 的目录（即 S21-DataServer/src）。
    /// 找不到就红 —— 不许静默跳过（静默跳过等于没有门）。
    /// </summary>
    private static string FindSourceRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            DirectoryInfo? dir = new(Path.GetFullPath(start));
            for (int hop = 0; dir is not null && hop < 10; hop++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "DataServerHost.cs")) &&
                    File.Exists(Path.Combine(dir.FullName, "FeatureCatalog.cs")))
                {
                    return dir.FullName;
                }
                string project = Path.Combine(dir.FullName, "S21-DataServer", "src");
                if (File.Exists(Path.Combine(project, "DataServerHost.cs")) &&
                    File.Exists(Path.Combine(project, "FeatureCatalog.cs")))
                {
                    return project;
                }
            }
        }
        throw new InvalidOperationException(
            "批P self test failed: 未能在 exe 目录/cwd 之上定位项目源码根（含 DataServerHost.cs + FeatureCatalog.cs 的目录，即 S21-DataServer/src）");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("BatchP self test failed: " + message);
        }
    }
}
