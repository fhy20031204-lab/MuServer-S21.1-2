using MoonSharp.Interpreter;
using System.Text;

namespace MuServer.GameServer;

/// <summary>
/// ★ <b>Slice-L4：真实 Lua 解释器接线</b> —— 把 <see cref="LuaBridgeHost"/> 从
/// 「纯托管骨架」升级为「真的在执行 <c>Data/Scripts</c> 下的 Lua」。
///
/// <para><b>选型（一手坐实，见 <c>docs/Lua桥接层规格_2026-09-19.md</c> §六）</b>：
/// 原版技术栈是 <b>sol2 + Lua 5.4</b>（二进制字符串里有
/// <c>sol::detail::ctti_get_type_name&lt;…&gt;</c> 与
/// <c>aligned allocation of userdata block (pointer section)/(data section)</c>），
/// 且有执行超时保护（<c>Script execution timed out (Infinite loop detected)</c>）。
/// 净室重写选 <b>MoonSharp 2.0.0</b>（纯托管），代价是它实现的是 <b>Lua 5.2 方言</b>
/// ⇒ 方言差异已开账（规格 §八）。</para>
///
/// <para><b>★ 本类在探测中坐实的三条环境事实</b>（不是推测，是 <c>dotnet run</c> 亲测）：</para>
/// <list type="number">
/// <item><b><c>dofile</c> / <c>loadfile</c> / <c>io</c> / <c>debug</c> 在
/// <c>Preset_SoftSandbox</c> 下都是 <c>nil</c></b>
/// ⇒ <c>murequire</c> <b>必须</b>由宿主提供（正好与原版一致：它是引擎注册的全局函数，不是 Lua 标准库）。</item>
/// <item><b><c>UserData.Create</c> 对未注册类型抛 <see cref="NullReferenceException"/></b>
/// （不是友好的异常）⇒ 必须在首次创建前 <c>UserData.RegisterType</c>，
/// 否则错误现场完全不可读。本类在静态构造里一次性注册。</item>
/// <item><b><c>debug.traceback</c></b> 由宿主从 MoonSharp Debug 模块单独导出，
/// 支持 <c>Define.lua</c> 的错误格式化；其余 debug 操作仍不暴露。</item>
/// </list>
///
/// <para><b>★★ 加载顺序（一手实测，本次最重要的发现）</b>：</para>
/// <code>
/// 脚本        自己 require 什么                          实测
/// ─────────────────────────────────────────────────────────────────────────────
/// Define.lua  无（纯常量表）                              ★ 没有任何脚本 require 它
/// ScriptMain  LuaScript.System.ScriptCore, LuaScript.Welcome   ✅ 两步都成功
/// Welcome     ★ 无（却直接用 LOG_BLUE）                   ⚠ 见下
/// </code>
/// <list type="bullet">
/// <item><c>Welcome.lua:2</c> 用 <c>LOG_BLUE</c>（定义在 <c>Define.lua:58</c>），
/// 但它<b>没有</b> <c>murequire("Define")</c>。
/// 实测：若宿主<b>不</b>预载 <c>Define.lua</c>，<c>ScriptMain</c> 加载<b>直接抛</b>
/// <c>cannot convert a nil to a clr type System.Int32</c>（<c>LOG_BLUE</c> 是 nil，
/// 传给 <c>LogAdd(int,string)</c> 失败）。</item>
/// <item>⇒ <b>原版加载器必然在 <c>ScriptMain</c> 之前另有一句把它载入</b>
/// （<c>MainProc.lua:11</c> 的 <c>murequire("..\\Define.lua")</c> 是<b>另一个入口</b>的证据）。
/// 本条登记为规格 §八 新账目；本类的 <see cref="LoadAll"/> 按<b>实测可行的顺序</b>
/// 预载 <c>Define.lua</c>，并在注释里标明这一步是<b>为满足脚本的隐式依赖而补的</b>，
/// 不是从伪码抄来的。</item>
/// </list>
///
/// <para><b>★★★ <c>BridgeFunctionAttach</c> 的真相（本次订正了我自己的两次错误猜想）</b>：</para>
/// <para><b>现象</b>：加载整链时报 <c>ADVERTENCIA: Tentativa de registrar um handler inválido ou
/// desconhecido: 'OnCharacterEntry'</c>，且宿主侧 <c>AttachCalls == 0</c>。</para>
/// <para><b>我最初的猜想（错）</b>：「宿主版不认识 <c>OnCharacterEntry</c>」。<b>实测否证</b>：
/// ScriptCore.lua 载入后，全局 <c>BridgeFunctionAttach</c> <b>已被它的闭包内定义覆盖</b>
/// （证据：对任意名字调用它都会打印<b>同一句 ScriptCore 风格的告警</b>，
/// 连 <c>'TotallyUnknownEvent'</c> 也照打，而宿主版是不会打这句的）。</para>
/// <para><b>我第二次的猜想（也错）</b>：「<c>EventHandlers</c> 是空表」。<b>实测否证</b>：
/// ScriptCore.lua:7-28 显式建了 20 个键，<c>OnCharacterEntry</c> 在里面。</para>
/// <para><b>真因（一手，逐字可复现）</b>：<c>Welcome.lua:1</c> 写的是 ——</para>
/// <code>
/// BridgeFunctionAttach("OnCharacterEntry", "BridgeFunction_OnCharacterEntry")
///                                            ^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^
///                                            ★ 字符串字面量，不是函数对象
/// </code>
/// <para>而 <c>ScriptCore.lua:21</c> 的判据是
/// <c>if EventHandlers[eventName] and type(handlerFunction) == "function"</c>。
/// 字符串的 <c>type()</c> 是 <c>"string"</c> ⇒ <b>第二条件不成立</b> ⇒ 走 <c>else</c>
/// ⇒ 打印告警并丢弃。<b>这是脚本自身的缺陷</b>（调用写法与契约不匹配），
/// 不是本类接线的问题 —— <b>它在原版里同样失败</b>。</para>
/// <para>⇒ 两条推论（都已实测）：</para>
/// <list type="bullet">
/// <item><c>OnCharacterEntry</c> 之所以还能生效，是因为 <c>Welcome.lua:5</c>
/// <b>自己定义了一个同名全局函数</b> <c>BridgeFunction_OnCharacterEntry</c>，
/// <b>覆盖</b>了 <c>ScriptCore.lua:104</c> 的 fan-out 版本。实测：引擎调该全局函数 ⇒
/// 连打 <b>3 次 <c>GCNoticeSend</c></b>（正是 <c>Welcome.lua</c> 的三行公告）。</item>
/// <item>「后加载覆盖」不只在<b>函数级</b>成立（<c>BridgeFunction_OnCharacterEntry</c>
/// 覆盖 fan-out 版），也在 <b>API 级</b>成立（<c>ScriptCore.lua</c> 的
/// <c>BridgeFunctionAttach</c> 覆盖了宿主注册的同名全局）。
/// <b>⇒ 宿主的 API 注册必须视为「可被脚本覆盖的默认实现」，不能当作不可变契约。</b>
/// 这条对后续接入 100+ 个宿主函数是重要约束。</item>
/// </list>
///
/// <para><b>⚠ 能力边界（诚实登记；2026-09-19 深夜对照代码复账订正）</b>：</para>
/// <list type="bullet">
/// <item>✅ 真脚本加载（<c>ScriptMain.lua</c> 整链）、真钩子实调、真返回值回传。</item>
/// <item>✅ 20 个 <c>BridgeFunction_On*</c> 全部实测可调用（本清单旧版写「19 个」，系笔误 ——
/// <see cref="LuaHook"/> 枚举与 <see cref="LuaHookTable"/> 注册表实测均为 20）。</item>
/// <item>✅ <b>执行超时保护已补</b>（2026-09-19，<see cref="LuaTimeoutGuard"/>，规格 §八-19 结账）——
/// 复刻原版 <c>lua_sethook</c> 计数钩子：运行期 3000 ms（原版 37/38 安装点）· 装载 10000 ms
/// （<c>sub_14005C9D0</c>）· 时钟摊薄 1000；死循环自检实测被中止。
/// ⚠ 本清单旧版「未补超时保护」一行是陈旧文本，与同文件已实现的保护自相矛盾，已订正。</item>
/// <item>✅ <b>业务 API 面已接 38 个</b>（旧版「只接 4 个」已过时）：宿主 7 个
/// （<c>murequire</c> / <c>BridgeFunctionAttach</c> / <c>LogAdd</c> / <c>GCNoticeSend</c> /
/// <c>SendPacket</c> / <c>GetUser</c>（★ 真实现，Slice-L6：会话表后端 + per-slot 代理缓存）/
/// <c>Packet</c>）+ <see cref="LuaCalcHostApi"/> **31 个**（基础纯函数、对象表 9 个、
/// CheckMasterLevel / CheckAbilityLevel / GetMasterSkillValue / GetMasterSkillLevel /
/// GetEnhanceSkillValue / CheckSkillRadio 等技能族）。</item>
/// <item>✅ <b>★★ 主线代（S21）脚本要的宿主全局：第二十九轮登记的缺口已于第三十一轮闭合</b>。
/// <c>OBJECT_START_USER</c> / <c>MAX_OBJECT_USER</c> —— 被 S21 独有的 <c>LuaScript/Routes.lua</c>
/// 版 <c>BridgeFunction_OnTimerThread</c> 体首行调用（<c>for i = OBJECT_START_USER(),
/// OBJECT_START_USER() + MAX_OBJECT_USER() - 1</c>）。★ <b>返回语义已一手取证</b>：
/// <c>OBJECT_START_USER() = 23000</c>（<b>起始槽号</b>）、<c>MAX_OBJECT_USER() = 3000</c>（<b>个数</b>）
/// ⇒ 循环覆盖 <c>[23000, 25999]</c>，正是用户区。同族六个常量与三个区间谓词一并实装，
/// 全部由独立的一手函数体坐实（见 <see cref="LuaCalcHostApi.ObjectStartUser"/> 注释块）。
/// ⚠ 原版把它们注册成 <b>0 参闭包</b>而非数值常量（官方文档标 "Constant" 有误）。
/// ✅ 第三十三轮已用二进制注册器机器化：缺口 237 个中，S21 运行脚本真调用 **23 个**，
/// 另 214 个是脚本不调用的「面」余量（见总账 §四十六；口径工具 `tools/lua_api_gap.py`）。</item>
/// <item>✅ <b><c>LuaCalc</c> 属性引擎可加载</b>（实测：除发行包自带语法缺陷的
/// <c>DeathPenalty.lua</c> 外全链 0 错误，16 个入口函数存在）。
/// ★ <b>代别订正（第二十九轮，总账 §四十二.2）</b>：那条 <c>$10</c> 语法缺陷<b>只在 S20.2-3 包里</b>，
/// S21 主线包该文件干净 ⇒ 全链<b>0 错误</b>，且 <c>CharacterDeathPenalty</c> 入口<b>不再被阻塞</b>
/// ⇒ 上面这句"除发行包自带语法缺陷的…"与"4 个入口被阻塞"里的 DeathPenalty 那一档，都是 <b>S20 参照物下的读数</b>。
/// ⚠ 入口能加载、能返回数值与「生产数据已接」是三回事：技能族现已注册，
/// 但大师/强化表未 Load 时相关查询按 0/false 返回；`VerifyLuaCalcEngine` 的 NaN 探针每次现跑，
/// 不再把历史快照里的「4 个阻塞入口」当成当前值。</item>
/// <item>⬜ <c>GetObject*</c> 四函数（<c>GetObjectConneted</c> / <c>GetObjectClass</c> /
/// <c>GetObjectType</c> / <c>GetObjectMap</c>）仍未注册 —— ★ 实测否证旧结论「未接 ⇒ LuaCalc
/// 加载会抛 nil value」：它们<b>不是加载前置</b>（未注册时 LuaCalc 整链加载成功），
/// 卡的是<b>运行期</b>的部分计算入口（见上条）。</item>
/// <item>⬜ <b><c>Quest/**</c>（约 17,000 行）仍未接</b> —— 依赖 NPC / 地图 / 掉落的世界模型，
/// 按规格 Slice-L5 最后做。</item>
/// <item>⬜ <b><c>Routes.lua</c> 物理不存在于本仓库</b> —— 所有对它的引用都来自文档转述。
/// ⇒ 「<c>/routes</c> 全链可跑」这句话<b>当前无法兑现</b>，因为脚本本身不在。</item>
/// </list>
/// </summary>
internal sealed class LuaInterpreter : IDisposable
{
    /// <summary>
    /// 宿主注册的 API 面 —— 全部走 <see cref="LuaBridgeHost"/>（保持单一事实来源）。
    /// </summary>
    private readonly LuaBridgeHost _bridge;

    /// <summary>
    /// ★ 第一百零二轮修 §四-40①：Lua 执行门（与 <paramref name="bridge"/> 共享同一扇）。
    /// 一切进入 <see cref="_script"/> 的宿主侧路径都过门 —— 脚本执行中经 murequire/GetUser/attach
    /// 的再入走同线程重入（详见 <see cref="LuaExecutionGate"/>）。私有的 <c>GetUser</c>/
    /// <c>Murequire</c>/<c>AttachFromLua</c> 只会被脚本执行调用（必然已在门内），无需再包。
    /// </summary>
    private readonly LuaExecutionGate _gate;

    private readonly ServerLog _log;

    /// <summary>MoonSharp 脚本实例（一个 GS 进程一份 —— 与原版「一个 lua_State」一致）。</summary>
    private readonly Script _script;
    private readonly LuaScriptPaths _paths;
    private readonly Stack<string> _loadingFiles = new();
    internal QuestLuaState QuestState { get; } = new();

    /// <summary>
    /// ★ <b>执行超时保护</b>（2026-09-19 补，规格 §八-19 结账）。
    /// 复刻原版 <c>lua_sethook(L, sub_14005D3E0, 8, 1000)</c> 的计数钩子，
    /// 详见 <see cref="LuaTimeoutGuard"/>。
    /// </summary>
    private readonly LuaTimeoutGuard _guard = new();

    /// <summary>运行期钩子调用的超时阈值（原版 37/38 个安装点用 3000 ms）。</summary>
    private int _hookTimeoutMs = LuaTimeoutGuard.DefaultTimeoutMs;

    /// <summary>脚本装载/编译的超时阈值（原版唯一那个安装点 <c>sub_14005C9D0</c> 用 10000 ms）。</summary>
    private int _loadTimeoutMs = LuaTimeoutGuard.LoadTimeoutMs;

    /// <summary>已加载脚本的绝对路径（去重，防循环 require）。</summary>
    private readonly HashSet<string> _loaded = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DynValue?> _moduleCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>已加载脚本的相对路径（按加载顺序，供状态报告）。</summary>
    private readonly List<string> _loadOrder = new();

    /// <summary><c>murequire</c> 调用次数（含跳过重复）。</summary>
    private int _murequireCalls;

    /// <summary>
    /// <c>BridgeFunctionAttach</c> 的实际调用次数 —— ★ 实测为 <b>0</b>（见类文档）。
    /// 保留此计数是为了让「attach 到底有没有被调到」成为<b>可断言的事实</b>，
    /// 而不是靠读脚本猜。
    /// </summary>
    private int _attachCalls;

    /// <summary>attach 成功登记的事件名（去重）。</summary>
    private readonly List<string> _attachedEvents = new();

    /// <summary><c>GCNoticeSend</c> 被调次数 —— <c>Welcome.lua</c> 的整链证据。</summary>
    private int _noticeCalls;

    /// <summary>脚本根目录（对应一键端 <c>Data/Scripts/</c>）。</summary>
    private readonly string _scriptRoot;

    /// <summary>
    /// ★ <b>Slice-L6：对象表</b>（可选）—— <c>GetUser</c> 的后端。
    /// <para>为 null 时 <c>GetUser</c> 退回「恒返回 <c>nil</c>」（Lua 侧 <c>if not player then</c>
    /// 是安全值），自检里的「无会话表」场景即走此路。</para>
    /// </summary>
    private GameObjectTable? _objects;

    /// <summary>已创建的 GameObject userdata 代理（★ 与 <see cref="GameObjectTable"/> 的槽位缓存对应）。</summary>
    private readonly Dictionary<int, Table> _userProxies = new();

    /// <summary>加载期与运行期捕获的 Lua 异常（不静默吞掉 —— 原版会写日志）。</summary>
    private readonly List<string> _errors = new();

    static LuaInterpreter()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        // ★ 探测坐实：未注册类型的 UserData.Create 抛 NullReferenceException（现场不可读）
        //   ⇒ 一次性注册本类要用到的类型。
        UserData.RegisterType<LuaPacket>();
    }

    /// <param name="scriptRoot">脚本根目录（<c>Data/Scripts</c> 的绝对路径）。</param>
    /// <param name="bridge">宿主桥接对象（提供 4 个 API + 钩子派发）。</param>
    /// <param name="log">日志。</param>
    public LuaInterpreter(string scriptRoot, LuaBridgeHost bridge, ServerLog log, LuaScriptPaths? paths = null)
    {
        _scriptRoot = Path.GetFullPath(scriptRoot);
        _paths = paths ?? LuaScriptPaths.FromScriptRoot(_scriptRoot);
        _bridge = bridge;
        _gate = bridge.Gate;
        _log = log;
        _bridge.ScriptRoot = _scriptRoot;

        // ★ Preset_SoftSandbox：io/loadfile 均为 nil；下方仅补 debug.traceback。
        //   ⇒ murequire 必须宿主实现（与原版一致）。
        _script = new Script(CoreModules.Preset_SoftSandbox | CoreModules.Debug);
        // Define.lua's error formatter needs traceback. Expose only that operation;
        // retain the sandbox's absence of file I/O and other debug operations.
        var debug = new Table(_script);
        debug.Set("traceback", _script.Globals.Get("debug").Table.Get("traceback"));
        _script.Globals.Set("debug", DynValue.NewTable(debug));
        _script.Options.DebugPrint = message => _log.Info($"[Lua/print] {message}");

        // ★ 挂执行超时保护。必须在这里（任何 script.Call 之前）挂上，
        //   否则装载期就暴露在死循环风险下。
        _script.AttachDebugger(_guard);

        RegisterHostApi();

        // ★ L4：属性引擎（LuaCalc）用到的纯函数族 + 效果查询（GET_ITEM / SET_NUMBER* / CheckEffect* / …）。
        //   在脚本加载**之前**注册，保证 LuaCalc 装载时这些全局已存在。
        //   效果族需要 Table→GameObject 的反查（见 BuildUserProxy 的注释）。
        LuaCalcHostApi.Register(_script, TryResolveGameObject);
        QuestLuaHost.Register(_script, QuestState, index => _objects?.GetUser(index));
    }

    /// <summary>Table 代理 → GameObject（L4 宿主函数反查用）。</summary>
    private readonly Dictionary<Table, GameObject> _proxyOwners = [];

    /// <summary>★ 执行超时保护（供自检注入假时钟 / 调阈值 / 读统计）。</summary>
    internal LuaTimeoutGuard Guard => _guard;

    /// <summary>运行期钩子超时阈值（毫秒）。</summary>
    public int HookTimeoutMs
    {
        get => _hookTimeoutMs;
        set => _hookTimeoutMs = value;
    }

    /// <summary>脚本装载/编译超时阈值（毫秒）。</summary>
    public int LoadTimeoutMs
    {
        get => _loadTimeoutMs;
        set => _loadTimeoutMs = value;
    }

    /// <summary>
    /// ★ <b>仅供自检</b>：在<b>受保护路径</b>上跑一段 Lua 源码（走 <see cref="CallGuarded"/>）。
    ///
    /// <para>存在理由：验证「死循环被真的中止」必须让脚本经过受保护路径。
    /// 若用 <c>_script.DoString</c> 直接跑，就绕开了保护 —— 那样测的是空气。</para>
    /// </summary>
    internal DynValue RunGuardedForTest(string luaCode, int timeoutMs)
        => _gate.Run(() =>
        {
            DynValue fn = _script.LoadString(luaCode);
            int saved = _hookTimeoutMs;
            _hookTimeoutMs = timeoutMs;
            try
            {
                return CallGuarded(fn, [], "selftest");
            }
            finally
            {
                _hookTimeoutMs = saved;
            }
        });

    /// <summary>已加载脚本数（去重后）。</summary>
    public int LoadedScriptCount => _loadOrder.Count;

    /// <summary>已加载脚本的相对路径（按加载顺序）。</summary>
    public IReadOnlyList<string> LoadedScripts => _loadOrder;

    /// <summary><c>murequire</c> 调用次数。</summary>
    public int MurequireCalls => _murequireCalls;

    /// <summary>★ <c>BridgeFunctionAttach</c> 实际调用次数（实测 0，见类文档）。</summary>
    public int AttachCalls => _attachCalls;

    /// <summary>attach 成功登记的事件名。</summary>
    public IReadOnlyList<string> AttachedEvents => _attachedEvents;

    /// <summary><c>GCNoticeSend</c> 被调次数。</summary>
    public int NoticeCalls => _noticeCalls;

    /// <summary>捕获到的错误（加载期 + 运行期）。</summary>
    public IReadOnlyList<string> Errors => _errors;

    /// <summary>底层 MoonSharp 脚本（仅供自检做「解释器真的在跑」的直证）。</summary>
    internal Script Underlying => _script;

    /// <summary>脚本根目录（供自检拼模块名）。</summary>
    internal string ScriptRoot => _scriptRoot;
    internal LuaScriptPaths Paths => _paths;

    /// <summary>
    /// ★ <b>宿主侧加载一个 Lua 模块</b>（等价于脚本里的 <c>murequire</c>）。
    ///
    /// <para><b>为什么需要这个入口</b>：<c>LuaCalc/**</c>（属性引擎）**没有任何脚本引用它** ——
    /// 全库在脚本侧 grep <c>CharacterCalc|LuaCalc</c> 为 0 命中，而二进制字符串表里有
    /// <c>CharacterCalcBasicDefense</c> 等名字（宿主按名查的 Lua 全局）。
    /// ⇒ 它是**宿主侧加载**的，不是脚本 require 的。</para>
    ///
    /// <para>失败不抛：错误进 <see cref="Errors"/>（与 <c>murequire</c> 同规矩）。</para>
    /// </summary>
    /// <returns>模块返回值（无返回则 <c>nil</c>）；失败时也是 <c>nil</c> —— 用 <see cref="Errors"/> 判成败。</returns>
    /// <remarks>★ 第一百零二轮修 §四-40①：过 <see cref="_gate"/>。</remarks>
    public DynValue LoadModule(string moduleName) => _gate.Run(() => Murequire(_script, moduleName));

    /// <summary>
    /// ★ <b>按名调用一个 Lua 全局函数</b> —— 复刻原版
    /// <c>sub_14017B5C0(name)</c> + <c>sub_14040C900(&amp;args, &amp;out)</c> 那一对。
    ///
    /// <para>与 <see cref="InvokeGlobalHook"/> 的区别：本方法是**裸调用**，
    /// 不做钩子档归一、不查 <see cref="LuaHookTable"/>，用于属性引擎这类
    /// 「宿主按名直接调」的场合。</para>
    /// </summary>
    /// <returns>Lua 返回值；函数不存在时返回 <c>nil</c>（并记账到 <see cref="Errors"/>）。</returns>
    /// <remarks>★ 第一百零二轮修 §四-40①：过 <see cref="_gate"/>（属性引擎宿主直调的路径）。</remarks>
    internal DynValue CallGlobal(string fullName, params object?[] args)
        => _gate.Run(() => CallGlobalCore(fullName, args));

    /// <summary>死亡惩罚 Lua 腿的观测计数（每名玩家击杀玩家恰好一次调用）。</summary>
    public static int DeathPenaltyCalls { get; internal set; }
    public static int DeathPenaltyZero { get; internal set; }
    public static int DeathPenaltyNonZero { get; internal set; }
    public static int DeathPenaltyFailures { get; internal set; }

    /// <summary>决斗对（原生 <c>sub_140414D50</c> 第一门）跳过次数 —— 不进脚本。</summary>
    public static int DeathPenaltyDuelSkips { get; internal set; }

    internal static void ResetDeathPenaltyCounters()
        => DeathPenaltyCalls = DeathPenaltyZero = DeathPenaltyNonZero = DeathPenaltyFailures = DeathPenaltyDuelSkips = 0;

    /// <summary>
    /// CharacterDeathPenalty(victim, killer). Native sub_140082420 pushes
    /// the two-int input array in reverse order. The first return value is
    /// retained for recovery history; missing/invalid results return false.
    /// </summary>
    internal bool TryCallCharacterDeathPenalty(int victimIndex, int killerIndex, out double value)
    {
        value = 0;
        int errorsBefore = Errors.Count;
        DynValue result;
        try
        {
            result = CallGlobal("CharacterDeathPenalty", victimIndex, killerIndex);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return false;
        }

        if (Errors.Count != errorsBefore)
        {
            return false;
        }

        if (result.Type == DataType.Void)
        {
            return true;
        }

        if (result.Type == DataType.Number)
        {
            value = result.Number;
        }
        else
        {
            IList<DynValue>? tuple = result.Type == DataType.Tuple ? result.Tuple : null;
            if (tuple is null || tuple.Count == 0 || tuple[0].Type != DataType.Number)
            {
                return false;
            }

            value = tuple[0].Number;
        }

        return !double.IsNaN(value) && !double.IsInfinity(value);
    }

    private DynValue CallGlobalCore(string fullName, object?[] args)
    {
        DynValue fn = _script.Globals.Get(fullName);
        // ★ 必须同时接受 `ClrFunction` —— 宿主注册的 CLR 委托在 MoonSharp 里是
        //   `DataType.ClrFunction`，**不是** `DataType.Function`（那是 Lua 侧函数）。
        //   只认 Function 的话，GET_ITEM / SET_NUMBER* 这批全都会被当成「不存在」。
        if (fn.Type != DataType.Function && fn.Type != DataType.ClrFunction)
        {
            _errors.Add($"CallGlobal('{fullName}') → not a function ({fn.Type})");
            return DynValue.Nil;
        }

        DynValue[] argv = new DynValue[args.Length];
        for (int index = 0; index < args.Length; index++)
        {
            argv[index] = DynValue.FromObject(_script, args[index]) ?? DynValue.Nil;
        }

        try
        {
            return CallGuarded(fn, argv, fullName);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            string failure = $"CallGlobal('{fullName}') failed: {ex.GetType().Name}: {ex.Message}";
            _errors.Add(failure);
            _log.Warn($"[Lua] {failure}");
            throw;
        }
    }

    /// <summary>
    /// ★ <b>Slice-L6：接线对象表</b> —— 让 <c>GetUser</c> 真正返回带属性的对象。
    ///
    /// <para>用可写属性而非构造参数：对象表依赖 <see cref="ClientListener"/>，
    /// 而监听器在服务器启动时才建；自检里多数场景<b>不应</b>被强制提供它。</para>
    /// </summary>
    public void AttachObjectTable(GameObjectTable objects)
    {
        _objects = objects;
        _bridge.ObjectTable = objects;
    }

    /// <summary>
    /// ★ 换绑对象表（host 在 <c>StartAsync</c> 里建了真 listener 之后调用）。
    /// <para><b>必须连代理缓存一起清</b>：<see cref="_userProxies"/> 里的 table 代理
    /// 持有旧 <see cref="GameObject"/>（指向旧表/旧会话）。换表不清缓存的话，
    /// 脚本拿到的仍是旧代理 —— 这正是我们想避免的那类「静默指向错对象」。</para>
    /// </summary>
    internal void ReplaceObjectTable(GameObjectTable objects)
        => _gate.Run(() =>
        {
            _objects = objects;
            _bridge.ObjectTable = objects;
            _userProxies.Clear();
            // ★ 2026-11-03（高/危报告 LuaInterpreter.cs:373）：**_proxyOwners 也要清**。
            //   它登记「Table → GameObject」反查，此前只清 _userProxies ⇒ 两个后果：
            //   ① 脚本自己留了旧代理（local p = GetUser(i)）时，换表后 TryResolveGameObject 仍能把
            //      旧 Table 反查到旧表/旧会话的 GameObject，宿主的 SET_NUMBER* 一类写操作会静默落到
            //      已失效对象上；② 这些旧 GameObject 被字典强引用，无法回收。
            _proxyOwners.Clear();
        });

    /// <summary>当前对象表（未接线时为 null）。</summary>
    internal GameObjectTable? ObjectTable => _objects;

    // ================================================================
    //  宿主 API 面
    // ================================================================

    /// <summary>
    /// 注册宿主全局函数。
    ///
    /// <para><b>★ 只注册实测用得到的 4 个 + 20 个钩子的「兜底 nil」</b> ——
    /// 不注册更多是因为：注册了不实现 = 让脚本跑进半路才炸，比一开始就 nil 更难查。
    /// 未注册的宿主函数在 Lua 侧是 <c>nil</c>，脚本调用时抛
    /// <c>attempt to call a nil value</c>，<b>错误现场清楚指认是哪个函数</b>。</para>
    /// </summary>
    private void RegisterHostApi()
    {
        // ---- murequire：★ 必须宿主提供（io/loadfile 在 SoftSandbox 下是 nil）----
        _script.Globals["murequire"] = (Func<Script, string, DynValue>)Murequire;

        // ---- BridgeFunctionAttach：脚本自注册入口 ----
        _script.Globals[LuaHookTable.AttachFunction] = (Action<string, DynValue>)AttachFromLua;

        // ---- LogAdd(color, message)：全库第 2 高频（31 次）----
        _script.Globals["LogAdd"] = (Action<int, string>)((color, message) =>
        {
            _bridge.LogAdd(color, message);
        });

        // ---- GCNoticeSend(index, type, message)：全库第 2 高频（35 次）----
        _script.Globals["GCNoticeSend"] = (Action<int, int, string>)((index, type, message) =>
        {
            _noticeCalls++;
            _bridge.GcNoticeSend(index, type, message);
        });

        // ---- SendPacket(index, head, packetObject) ----
        _script.Globals["SendPacket"] = (Action<int, int, LuaPacket>)((index, head, packet) =>
        {
            _bridge.SendPacket(index, head, packet);
        });

        // ---- GetUser(index)：全库第 1 高频（115 次）----
        //      ★ Slice-L6：真实现 —— 会话表后端 + per-slot 身份缓存。
        //      语义逐条复刻见 GameObjectTable.GetUser 的文档：
        //        越界(含负) / 槽空 / State != 3 ⇒ nil（Lua 侧 `if not player then` 是安全值）
        _script.Globals["GetUser"] = (Func<int, DynValue>)GetUser;

        // ---- Packet()：Lua 侧构造可写包 ----
        _script.Globals["Packet"] = (Func<LuaPacket>)(() => new LuaPacket());
    }

    // ================================================================
    //  ★ Slice-L6 —— GetUser 真实现
    // ================================================================

    /// <summary>
    /// ★ <b><c>GetUser(index)</c> 的宿主实现</b> —— 复刻原版
    /// <c>sub_140143E90 → sub_140143DE0 → sub_14003E7E0</c>。
    ///
    /// <para>返回一个 <b>Lua table 代理</b>而不是 CLR userdata：</para>
    /// <list type="bullet">
    /// <item>原版 <c>lpObj.Life</c> 走的是 sol2 的 <c>__index</c>/<c>__newindex</c>
    /// 元方法（读/写属性表）。用 table + <c>__index</c>/<c>__newindex</c> 元表
    /// 是同一形状的托管表达，且能精确控制「未知属性 ⇒ nil」与类型换算。</item>
    /// <item>⚠ 不用 <c>UserData.Create</c>：那要求 <c>UserData.RegisterType</c>，
    /// 且对未注册类型的 NRE 现场不可读（本类静态构造里已踩过这个坑）。
    /// 用 table 代理则没有注册面，且属性名是<b>运行期</b>决定的（脚本才知道读哪个）。</item>
    /// </list>
    ///
    /// <para><b>★ 身份缓存</b>：同一索引复用<b>同一个 table</b>（复刻原版 per-slot
    /// <c>luaL_ref</c> 缓存）⇒ Lua 侧 <c>GetUser(a) == GetUser(b)</c> 的<b>引用相等</b>成立。</para>
    /// </summary>
    private DynValue GetUser(int index)
    {
        if (_objects is null)
        {
            // 未接对象表（自检的多数场景）⇒ 退回原行为：nil 是安全值
            return DynValue.Nil;
        }

        GameObject? obj = _objects.GetUser(index);
        if (obj is null)
        {
            // 越界 / 槽空 / State != 3 —— 原版同样返回 nil
            return DynValue.Nil;
        }

        if (_userProxies.TryGetValue(index, out Table? cached)
            && cached is not null
            && _proxyOwners.TryGetValue(cached, out GameObject? cachedOwner)
            && ReferenceEquals(cachedOwner, obj))
        {
            return DynValue.NewTable(cached);
        }

        // ★ 2026-09-24 第七十九轮修 §四-24：命中支原先**不比对 obj** —— 上面刚取到的 obj 在缓存命中时
        //   整个被忽略，而 _userProxies 的唯一清空点在 ReplaceObjectTable（整服重载）。
        //   ⇒ 槽回收再复用后，脚本拿到的是**上一个角色**的代理。
        //   这正是 GameObjectTable.Forget 自家注释警告的后果（「槽位复用后 GetUser 返回旧包装器
        //   会让脚本看到上一个角色的属性」）—— 下层 Forget 做对了、被上层这层二级缓存绕过。
        //   ★ 选「命中支加身份比对」而不是「Forget 时回调失效」：后者要新增一条跨层回调、
        //   且「原版是否真按槽 luaL_unref」尚未一手取证；前者只让缓存尊重它**已经取到**的身份，
        //   不引入任何未经取证的原版分工假设。
        //   ★ 顺带治 _proxyOwners 只增不减：覆盖同槽旧代理时把旧条目一并摘掉。
        if (cached is not null)
        {
            _proxyOwners.Remove(cached);
        }

        Table proxy = BuildUserProxy(obj);
        _userProxies[index] = proxy;
        return DynValue.NewTable(proxy);
    }

    /// <summary>
    /// 为一个 <see cref="GameObject"/> 造 Lua 侧属性代理。
    ///
    /// <para><b>读（<c>__index</c>）</b>：先查 <see cref="GameObject.TryGet"/>；
    /// 命中则按类型转成 DynValue。未命中 ⇒ <c>nil</c>
    /// （复刻原版「属性表里没有这个键」的行为）。</para>
    ///
    /// <para><b>写（<c>__newindex</c>）</b>：调 <see cref="GameObject.TrySet"/>。
    /// ⚠ 原版写不存在的属性会<b>报错</b>（sol2 的 set 在表里找不到键时行为未取证），
    /// 本实现选择<b>记账 + 静默丢弃</b>而不是抛 —— 理由是：把宿主异常抛进 Lua 会打断
    /// 整个脚本执行，而脚本里 3 次写入全是已知属性 ⇒ 影响面为 0，
    /// 未知写入宁可记账也不要炸。</para>
    /// </summary>
    private Table BuildUserProxy(GameObject obj)
    {
        var table = new Table(_script);

        // ---- 元表：__index / __newindex ----
        var meta = new Table(_script);

        meta["__index"] = (Func<Table, string, DynValue>)((_, key) =>
        {
            // ★ Index 是唯一「无偏移」但确定存在的属性（派生自槽位号）
            if (string.Equals(key, "Index", StringComparison.Ordinal))
            {
                return DynValue.NewNumber(obj.Index);
            }

            // ★★ L4：`EffectOption` 是 SubObject —— 需要**再套一层代理**，
            //    否则 `lpObj.EffectOption.AddHPRecoveryRate` 会在第二跳报
            //    `attempt to index a nil value`（实测卡死 AutoRecuperation/Elemental）。
            //    ★ 2026-10-12 订正：本行原写「`EffectOption` 是**唯一的** SubObject」——
            //    自 Slice-6A 起 `Inventory` 是第二个（见下），故摘掉「唯一」二字。
            //    两者仍不同形：EffectOption 是**字符串键**下钻，Inventory 是**数字键**取件。
            if (string.Equals(key, "EffectOption", StringComparison.Ordinal))
            {
                return DynValue.NewTable(BuildEffectOptionProxy(obj.EffectOption));
            }

            // ★★ Slice-6A（2026-10-12）：`Inventory` —— 第二个 SubObject，按**数字下标**取物品对象。
            //    活脚本 6 处调用：`Damage.lua:22` `lpObj.Inventory[ITEM_SLOT_HAND_RIGHT]`、
            //    `DeathPenalty.lua:66/91` `lpObj.Inventory[number]`、
            //    `SkillDamageCalc.lua:762/794/829` `lpObj.Inventory[2]`（硬编码槽 2 = 法术书）。
            //    ★ **0-based**：`Define.lua:52` `ITEM_SLOT_HAND_RIGHT = 0`；
            //    域 `[0, 238]` —— `Define.lua:73` `INVENTORY_SIZE = 239`，与本仓既有
            //    「`sess+1176` 起 239 槽 × 312B」逐字吻合（第五源互证）。
            //    ⚠ `Inventory` 在官方 GameObject 文档里**没有**（`lua_gameobject_surface.json` 的
            //    `unmatched` 段，计数 6）；一手来源 = sol2 总注册器 `sub_14002E120` 的 `v99` 段
            //    （蹦床 `sub_1400740B0`，`computed:v36` 形态 ⇒ 是 getter 闭包而非纯字段）。
            if (string.Equals(key, "Inventory", StringComparison.Ordinal))
            {
                return DynValue.NewTable(BuildInventoryProxy(obj));
            }

            if (obj.TryGet(key, out object? value))
            {
                return ToDynValue(value);
            }

            // Include names absent from the numeric table (for example an unbound
            // array). Otherwise a real script contract gap silently returns nil.
            _bridge.NoteUnmodelledProperty(obj.Index, key);

            return DynValue.Nil;
        });

        meta["__newindex"] = (Action<Table, string, DynValue>)((_, key, value) =>
        {
            object? raw = FromDynValue(value);
            if (!obj.TrySet(key, raw))
            {
                _bridge.NoteUnwritableProperty(obj.Index, key);
            }
        });

        // ---- 元表的 __index/__newindex 必须挂在 table 自己的元表上 ----
        table.MetaTable = meta;

        // ★ 标记：供自检识别「这是 GameObject 代理」（脚本看不到这个键，
        //   因为 __index 只在我们自己处理；用一个不可见前缀避免与属性名冲突）。
        meta["__gameobject"] = DynValue.True;

        // ★★ L4：登记「Table → GameObject」反查表。
        //   为什么必需：宿主函数若声明收 `GameObject`，MoonSharp 拿到的是这个 **Table 代理**，
        //   会抛 `cannot convert a table to a clr type GameObject`
        //   （实测：`AutoRecuperationHP` 就卡在这）。故效果/技能那批函数都改成收 `DynValue`，
        //   再用本表把代理还原成 GameObject。
        _proxyOwners[table] = obj;

        return table;
    }

    /// <summary>
    /// ★ <b><c>EFFECT_OPTION</c> 子对象的代理</b>（<c>lpObj.EffectOption.X</c>）。
    ///
    /// <para>与 <see cref="BuildUserProxy"/> 同构，但下挂的是
    /// <see cref="GameObjectEffectOption"/> 而不是 GameObject —— 只需要
    /// <c>__index</c>/<c>__newindex</c> 两个元方法。未建模的成员返回 nil 并记账。</para>
    /// </summary>
    private Table BuildEffectOptionProxy(GameObjectEffectOption option)
    {
        var table = new Table(_script);
        var meta = new Table(_script);

        meta["__index"] = (Func<Table, string, DynValue>)((_, key) =>
            option.TryGet(key, out double value) ? DynValue.NewNumber(value) : DynValue.Nil);

        meta["__newindex"] = (Action<Table, string, DynValue>)((_, key, value) =>
        {
            if (value.Type is DataType.Number)
            {
                option.TrySet(key, value.Number);
            }
        });

        table.MetaTable = meta;
        return table;
    }

    /// <summary>
    /// ★ <b>Slice-6A：<c>Inventory</c> 子对象的代理</b>（<c>lpObj.Inventory[i]</c> → 物品对象）。
    ///
    /// <para>与 <see cref="BuildEffectOptionProxy"/> 同为「再套一层代理」，但<b>键是数字不是字符串</b>
    /// ⇒ <c>__index</c> 声明收 <see cref="DynValue"/> 而非 <c>string</c>。</para>
    ///
    /// <para><b>下标口径（一手）</b>：<b>0-based</b>，域 <c>[0, 238]</c>。
    /// <c>Define.lua:52</c> <c>ITEM_SLOT_HAND_RIGHT = 0</c> · <c>:73</c> <c>INVENTORY_SIZE = 239</c>。
    /// 越界与「背包未装载」（选角前 <c>Session.Inventory == null</c>）一律返回 <c>nil</c> ——
    /// 与 <see cref="GetUser"/> 的越界/空槽/State≠3 同口径。</para>
    ///
    /// <para><b>★ 不做身份缓存（有意，非遗漏）</b>：<see cref="GetUser"/> 缓存代理是为了让
    /// <c>GetUser(a) == GetUser(b)</c> 的<b>引用相等</b>成立（脚本真用 <c>==</c> 比身份）。
    /// 物品侧<b>活脚本无任何身份比较</b>（实测：三处 <c>item:IsItem()</c> 等都是取到即用），
    /// 且「原版是否对 GameItem 也做 per-slot <c>luaL_ref</c> 缓存」<b>未取证</b>
    /// ⇒ 不加缓存。若日后出现身份比较需求，须先取证再补，不照搬 GetUser 的形状。</para>
    /// </summary>
    private Table BuildInventoryProxy(GameObject obj)
    {
        var table = new Table(_script);
        var meta = new Table(_script);

        meta["__index"] = (Func<Table, DynValue, DynValue>)((_, key) =>
        {
            if (key.Type != DataType.Number)
            {
                return DynValue.Nil;                    // 非数字下标 ⇒ nil（原版形态未取证，不臆造）
            }

            int slot = (int)key.Number;
            ItemSlot[]? inventory = obj.Session?.Inventory;
            if (inventory is null || slot < 0 || slot >= inventory.Length)
            {
                return DynValue.Nil;
            }

            GameObjectItem item = new(inventory[slot], LuaCalcHostApi.ItemTableShared ?? ItemTable.Empty);
            return DynValue.NewTable(BuildItemProxy(obj.Index, item));
        });

        table.MetaTable = meta;
        return table;
    }

    /// <summary>
    /// ★ <b>Slice-6A：GameItem 物品对象的代理</b>（<c>item:IsItem()</c> / <c>item.m_Index</c>）。
    ///
    /// <para><b>成员面 = 3 属性 + 13 方法</b>（★ 2026-10-16 由 8 → 13，补入「类①」五件），
    /// 全部来自实测与一手伪码，逐个见
    /// <see cref="GameObjectItem"/> 的成员注释；权威全量图（77 属性 + 106 方法）见
    /// <c>docs/sol2总注册器_0x14002E120取证_2026-10-12.md</c> §三/§四。</para>
    ///
    /// <para><b>方法一律走 <c>DynValue.NewCallback</c> 并按 <c>args.IsMethodCall</c> 剥 self</b> ——
    /// 与 <c>LuaCalcHostApi</c> 里 <c>gObjCalcDistance</c> 同一范式（那里还要按 arity 分流 2/4 参，
    /// 本族 8 个方法全是 0 参 ⇒ 只留 arity 门）。arity 不符时抛的错文案沿用该处
    /// 的 sol2 原文，避免两种「参数不对」的报错长相不一致。</para>
    ///
    /// <para><b>只读</b>：<c>__newindex</c> 一律记账后丢弃（与 <see cref="BuildUserProxy"/> 同口径）。
    /// 官方 GameItem 面里确有 <c>Set*</c> 族（如 <c>SetCollectCount</c> / <c>SetPetItemInfo</c>），
    /// 但那是<b>方法</b>不是属性写；活脚本对物品属性<b>零次写入</b> ⇒ 不开写口。</para>
    ///
    /// <para><b>未建模成员</b>：返回 <c>nil</c> 并按 <c>"GameItem."&lt;名&gt;</c> 前缀记账
    /// （复用 <see cref="LuaBridgeHost.NoteUnmodelledProperty"/>，与 GameObject 的记账同汇一处、靠前缀区分）。
    /// ⚠ 前缀是<b>本轮定的口径</b>，不是原版行为。</para>
    /// </summary>
    private Table BuildItemProxy(int ownerIndex, GameObjectItem item)
    {
        var table = new Table(_script);
        var meta = new Table(_script);

        meta["__index"] = (Func<Table, string, DynValue>)((_, key) =>
        {
            // ---- 属性（3 个；Lua 名带 m_ 前缀，一手名见 sol2 注册表 v100 段）----
            DynValue? property = key switch
            {
                "m_Index" => DynValue.NewNumber(item.Index),
                "m_Level" => DynValue.NewNumber(item.Level),
                "m_IsValidItem" => DynValue.NewNumber(item.IsValidItem),
                _ => null,
            };

            if (property is not null)
            {
                return property;
            }

            // ---- 方法（13 个：4 个活脚本真用 + 4 个同构取值族 + 5 个类①「补面」件）----
            //   ★ 末 5 个（2026-10-16）：注册名见 gs_sol2_registrar.tsv 的 v100(GameItem) 段，
            //     **活脚本零调用** ⇒ 属「面的余量」而非缺口，本体与取证见 GameObjectItem 的成员注释。
            Func<DynValue>? body = key switch
            {
                "IsItem" => () => DynValue.NewBoolean(item.IsItem()),
                "IsPentagramItem" => () => DynValue.NewBoolean(item.IsPentagramItem()),
                "IsPentagramJewel" => () => DynValue.NewBoolean(item.IsPentagramJewel()),
                "GetBookSuccessRate" => () => DynValue.NewNumber(item.GetBookSuccessRate()),
                "GetDamageMin" => () => DynValue.NewNumber(item.GetDamageMin()),
                "GetDamageMax" => () => DynValue.NewNumber(item.GetDamageMax()),
                "GetDefense" => () => DynValue.NewNumber(item.GetDefense()),
                "GetDefenseSuccessRate" => () => DynValue.NewNumber(item.GetDefenseSuccessRate()),
                "IsMasteryItem" => () => DynValue.NewBoolean(item.IsMasteryItem()),
                "IsWing3BoundItem" => () => DynValue.NewBoolean(item.IsWing3BoundItem()),
                "IsArtifact" => () => DynValue.NewBoolean(item.IsArtifact()),
                "IsEquipamentFlagItem" => () => DynValue.NewBoolean(item.IsEquipamentFlagItem()),
                "IsRaven" => () => DynValue.NewBoolean(item.IsRaven()),
                _ => null,
            };

            if (body is not null)
            {
                // ★ 落到非空局部再捕获：直接捕获 `Func<DynValue>?` 会让 lambda 内的调用点
                //   触发 CS8602（捕获变量的流分析不跨闭包边界），本仓 TreatWarningsAsErrors ⇒ 即错。
                Func<DynValue> call = body;
                return DynValue.NewCallback((_, args) =>
                {
                    int extra = args.Count - (args.IsMethodCall ? 1 : 0);
                    if (extra != 0)
                    {
                        throw new ScriptRuntimeException(
                            "sol: no matching function call takes this number of arguments and the specified types");
                    }

                    return call();
                });
            }

            _bridge.NoteUnmodelledProperty(ownerIndex, "GameItem." + key);
            return DynValue.Nil;
        });

        meta["__newindex"] = (Action<Table, string, DynValue>)((_, key, _) =>
            _bridge.NoteUnwritableProperty(ownerIndex, "GameItem." + key));

        table.MetaTable = meta;
        return table;
    }

    /// <summary>
    /// ★ <b>Slice-6A：把 <see cref="GameObjectItem"/> 包成 Lua 侧代理值</b> —— 供**钩子实参**使用
    /// （<c>OnItemGet</c> / <c>OnItemDrop</c> 的第 3 个实参 <c>itemObj</c>）。
    ///
    /// <para><b>★ 为什么必须有这个口子、不能把 <see cref="GameObjectItem"/> 直接当实参传</b>：
    /// 钩子实参在 <c>CallGlobal</c> 里走 <c>DynValue.FromObject(_script, args[i])</c>，
    /// 而未 <c>UserData.RegisterType</c> 的 CLR 类型会走 <c>UserData.Create</c> ⇒
    /// <b>抛 <see cref="NullReferenceException"/></b>（本类文件头「实测结论二」，现场完全不可读）。
    /// ⇒ 必须在宿主侧先转成 <see cref="Table"/> 代理，<c>FromObject</c> 对 Table 有专门分支、安全。</para>
    ///
    /// <para>与 <see cref="BuildInventoryProxy"/> 走的是<b>同一个</b> <see cref="BuildItemProxy"/>，
    /// 故 <c>lpObj.Inventory[2]</c> 取到的对象与钩子收到的 <c>itemObj</c> <b>成员面完全一致</b>
    /// （不会出现「一条路能调 IsItem、另一条路调不到」这种分叉）。</para>
    /// </summary>
    /// <param name="ownerIndex">持有者对象索引（仅用于未建模成员的记账前缀，与 <c>aIndex</c> 同源）。</param>
    internal DynValue MakeItemProxy(int ownerIndex, GameObjectItem item) =>
        DynValue.NewTable(BuildItemProxy(ownerIndex, item));

    /// <summary>
    /// ★ 把 Lua 侧拿到的值还原成 <see cref="GameObject"/> —— 供声明收 <c>DynValue</c>
    /// 的宿主函数（效果/技能族）使用。
    /// </summary>
    /// <remarks>★ 第一百零二轮修 §四-40①：读 <see cref="_proxyOwners"/>，过 <see cref="_gate"/>（脚本执行内调用 = 重入放行）。</remarks>
    internal bool TryResolveGameObject(DynValue value, out GameObject? obj)
    {
        GameObject? found = null;
        bool hit = _gate.Run(() =>
            value.Type == DataType.Table && value.Table is { } table
            && _proxyOwners.TryGetValue(table, out found));
        obj = found;
        return hit;
    }

    /// <summary>托管值 → <see cref="DynValue"/>（按 GameObject 属性类型）。</summary>
    private static DynValue ToDynValue(object? value) => value switch
    {
        null => DynValue.Nil,
        int i => DynValue.NewNumber(i),
        uint u => DynValue.NewNumber(u),
        short s => DynValue.NewNumber(s),
        ushort us => DynValue.NewNumber(us),
        long l => DynValue.NewNumber(l),
        byte b => DynValue.NewNumber(b),
        float f => DynValue.NewNumber(f),
        double d => DynValue.NewNumber(d),
        bool bl => DynValue.NewBoolean(bl),
        string s => DynValue.NewString(s),
        _ => DynValue.Nil,
    };

    /// <summary><see cref="DynValue"/> → 托管值（复刻原版 <c>lua_tointegerx</c>/<c>lua_tonumberx</c> 的顺序）。</summary>
    private static object? FromDynValue(DynValue value) => value.Type switch
    {
        DataType.Number => value.Number,          // double，由 GameObjectStorage.ToInt/ToFloat 再定型
        DataType.Boolean => value.Boolean,
        DataType.String => value.String,
        _ => null,
    };

    /// <summary>
    /// <c>murequire(name)</c> —— 宿主实现的模块加载器。
    ///
    /// <para><b>为什么宿主必须实现它</b>：探测坐实 <c>Preset_SoftSandbox</c> 下
    /// <c>loadfile</c> / <c>dofile</c> / <c>io</c> 全是 <c>nil</c>。
    /// 而原版 <c>murequire</c> 本来就<b>不是</b> Lua 标准库函数（无 <c>require</c> 的语义，
    /// 用的是点号分隔的模块名）—— 它是引擎注册的宿主函数，故这条<b>与原版一致</b>。</para>
    ///
    /// <para><b>路径解析</b>：复用 <see cref="LuaBridgeHost.ResolveModulePath"/>
    /// （已由自检覆盖点号/反斜杠/裸名三种写法），此处只负责落盘与执行。</para>
    ///
    /// <para><b>返回值</b>：被加载脚本的 <c>return</c> 值（<c>ScriptCore.lua</c> 末尾
    /// <c>return { EventHandlers, BridgeFunctionAttach }</c>）。
    /// ★ 2026-10-31 修 E34：重复装载同一路径返回**首次返回值**（与标准 require 一致）；
    /// 循环引用（正在加载的文件再次 require 自己）记账并返回 <see cref="DynValue.Nil"/>；
    /// 缺文件继续记账 + Nil。</para>
    /// </summary>
    private DynValue Murequire(Script script, string moduleName)
    {
        _murequireCalls++;

        string full = _paths.ResolveModule(moduleName, _loadingFiles.TryPeek(out string? caller) ? caller : null);
        return LoadScriptFileCore(full, moduleName);
    }

    /// <summary>Load a trusted entry selected by Path.dat, with the same guard and diagnostics as murequire.</summary>
    internal DynValue LoadScriptFile(string file)
        => _gate.Run(() => LoadScriptFileCore(Path.GetFullPath(file), file));

    private DynValue LoadScriptFileCore(string full, string moduleName)
    {

        // 目录逃逸防护（脚本里 `..\Define.lua` 是合法的，但不得跳出脚本根）
        if (!_paths.Allows(full))
        {
            string escape = $"murequire('{moduleName}') escapes script root: {full}";
            _errors.Add(escape);
            _log.Warn($"[Lua/murequire] ⚠ {escape}");
            return DynValue.Nil;
        }

        string relative = Path.GetRelativePath(_scriptRoot, full).Replace('\\', '/');

        // ★ 2026-10-31 修 E34：与标准 require 对齐 —— 循环引用显式记账；重复装载返回**首次返回值**。
        if (_loadingFiles.Contains(full))
        {
            string circular = $"murequire('{moduleName}') → CIRCULAR {relative}";
            _errors.Add(circular);
            _log.Warn($"[Lua/murequire] ⚠ {circular}");
            return DynValue.Nil;
        }

        if (_moduleCache.TryGetValue(full, out DynValue? cached) && cached is not null)
        {
            _log.Info($"[Lua/murequire] skip (already loaded): {relative}");
            return cached;
        }

        if (_loaded.Contains(full))
        {
            _log.Info($"[Lua/murequire] skip (already loaded): {relative}");
            return DynValue.Nil;
        }

        if (!File.Exists(full))
        {
            // ★ 不静默：原版会告警，缺文件必须显式记账（否则「加载成功」是假的）
            string missing = $"murequire('{moduleName}') → MISSING {full}";
            _errors.Add(missing);
            _log.Warn($"[Lua/murequire] ⚠ {missing}");
            return DynValue.Nil;
        }

        _loaded.Add(full);
        _loadOrder.Add(relative);
        _log.Info($"[Lua/murequire] loading [{_murequireCalls}] {moduleName} -> {relative}");

        try
        {
            // ★ 装载/编译用 LoadTimeoutMs（原版唯一那个 10000 的安装点 sub_14005C9D0）
            _guard.Begin(_loadTimeoutMs, $"murequire('{moduleName}')");
            _loadingFiles.Push(full);
            try
            {
                string source;
                try { source = File.ReadAllText(full, new UTF8Encoding(false, true)); }
                catch (DecoderFallbackException)
                {
                    // Vendor Quest assets are EUC-KR/CP949, unlike the UTF-8 LuaCalc tree.
                    source = File.ReadAllText(full, Encoding.GetEncoding(949,
                        EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback));
                }
                DynValue loaded = _script.Call(_script.LoadString(source, null, full));
                _moduleCache[full] = loaded;
                return loaded;
            }
            finally
            {
                _loadingFiles.Pop();
                _guard.End();
            }
        }
        catch (LuaScriptTimeoutException)
        {
            // 超时不是「脚本写错」——单独抛出，不吞进 _errors 的通用路径
            throw;
        }
        catch (Exception ex)
        {
            string failure = $"murequire('{moduleName}') failed: {ex.GetType().Name}: {ex.Message}";
            _errors.Add(failure);
            _log.Warn($"[Lua/murequire] ⚠ {failure}");
            return DynValue.Nil;
        }
    }

    /// <summary>
    /// <c>BridgeFunctionAttach(eventName, handlerFunction)</c> —— 脚本自注册。
    ///
    /// <para>★ 把 Lua 函数包成 <see cref="LuaBridgeHost.Attach"/> 需要的
    /// <c>Func&lt;ReadOnlyMemory&lt;object?&gt;, int&gt;</c>：调用 Lua 闭包、把返回值
    /// <b>按 Lua 语义转 int</b>（<c>true</c> → 1，<c>false</c> → 0，<c>nil</c> → 0，
    /// number → 原值）。这个转换是 <c>OnValidateSkillUse</c> 的
    /// <see cref="LuaHookReturn.BoolVetoes"/> 档能正确工作的前提。</para>
    ///
    /// <para>⚠ 事件名未知时<b>照样告警并丢弃</b>（复刻 <c>ScriptCore.lua:20-29</c> 的
    /// <c>ADVERTENCIA</c> 行为）。</para>
    /// </summary>
    private void AttachFromLua(string eventName, DynValue handler)
    {
        _attachCalls++;

        if (handler.Type != DataType.Function)
        {
            _log.Warn($"[Lua/attach] ⚠ handler for '{eventName}' is {handler.Type}, not a function — ignored");
            return;
        }

        bool accepted = _bridge.Attach(eventName, args =>
        {
            DynValue[] argv = new DynValue[args.Length];
            for (int index = 0; index < args.Length; index++)
            {
                argv[index] = DynValue.FromObject(_script, args.Span[index]) ?? DynValue.Nil;
            }

            DynValue result = CallGuarded(handler, argv, $"attach:{eventName}");
            return LuaToInt(result);
        });

        if (accepted)
        {
            _attachedEvents.Add(eventName);
            _log.Info($"[Lua/attach] registered handler for '{eventName}'");
        }
        else
        {
            // 复刻 ScriptCore.lua 的 ADVERTENCIA（不改写为错误，只告警 + 记账）
            _log.Warn(
                $"[Lua/attach] ADVERTENCIA: Tentativa de registrar um handler inválido ou " +
                $"desconhecido: '{eventName}'");
        }
    }

    /// <summary>
    /// Lua 返回值 → <c>int</c>（脚本语义）。
    /// <c>false</c> → 0；<c>true</c> → 1；<c>nil</c> → 0；number → (int)；
    /// string → 0（脚本不该返回字符串，不猜）；其余 → 0。
    /// </summary>
    internal static int LuaToInt(DynValue value) => value.Type switch
    {
        DataType.Boolean => value.Boolean ? 1 : 0,
        DataType.Number => (int)value.Number,
        DataType.Nil or DataType.Void => 0,
        _ => 0,
    };

    // ================================================================
    //  加载
    // ================================================================

    /// <summary>脚本主入口（一手依据：<c>Data/Scripts/LuaScript/ScriptMain.lua</c>）。</summary>
    public const string MainScript = "LuaScript/ScriptMain.lua";

    /// <summary>
    /// ★ <b>加载整链</b>：先预载 <c>Define.lua</c>（★ 实测必需的隐式依赖，见类文档），
    /// 再执行 <c>LuaScript/ScriptMain.lua</c>。
    ///
    /// <para><b>为什么要预载 <c>Define.lua</c></b>：<c>Welcome.lua</c> 直接用
    /// <c>LOG_BLUE</c>（<c>Define.lua:58</c> 定义）却不 <c>murequire</c> 它。
    /// 实测不预载 ⇒ <c>ScriptMain</c> 抛 <c>cannot convert a nil to a clr type System.Int32</c>。
    /// ⚠ 原版是在哪一步载入它的<b>尚未取证</b>（规格 §八 新账目）；
    /// 本方法按<b>实测可行的最小补法</b>处理，并把这个「补」字写在这里，
    /// 不冒充「从伪码抄来的顺序」。</para>
    /// </summary>
    /// <returns>成功 = true（<b>不代表业务可用</b>，只代表脚本加载链无异常）。</returns>
    /// <remarks>★ 第一百零二轮修 §四-40①：过 <see cref="_gate"/>（启动期单线程，门是零成本通行）。</remarks>
    public bool LoadAll()
        => _gate.Run(LoadAllCore);

    private bool LoadAllCore()
    {
        _log.Info($"[Lua] script root = {_scriptRoot}");
        _log.Info($"[Lua] moonSharp = {typeof(Script).Assembly.GetName().Version} (Lua 5.2 dialect)");

        // ① 预载 Define.lua —— ★ 隐式依赖（见方法注释）
        _murequireCalls++;
        LoadScriptFileCore(_paths.Define, "Define.lua");

        // ② 主入口
        _murequireCalls++;
        DynValue main = LoadScriptFileCore(_paths.Main, MainScript);

        bool loaded = _loaded.Contains(_paths.Define) && _loaded.Contains(_paths.Main);

        // ★ 反向接线：让 LuaBridgeHost.Dispatch 能看见这个解释器（真 Lua 优先）。
        //   只在加载成功后挂 —— 加载失败时挂上去会让 Dispatch 走进一个半死的解释器。
        if (loaded && _errors.Count == 0)
        {
            _bridge.Interpreter = this;
        }

        _log.Info(
            $"[Lua] load complete: {_loadOrder.Count} script(s), {_murequireCalls} murequire call(s), " +
            $"{_attachCalls} attach call(s), {_errors.Count} error(s)");
        return loaded && _errors.Count == 0;
    }

    // ================================================================
    //  派发（真 Lua 执行）
    // ================================================================

    /// <summary>
    /// ★ <b>真 Lua 全局函数是否存在</b> —— 供 <see cref="LuaBridgeHost.Dispatch"/> 判断
    /// 「该不该让 Lua 接管」。
    /// </summary>
    /// <remarks>★ 第一百零二轮修 §四-40①：<c>Globals.Get</c> 也是对 <see cref="_script"/> 的触碰，过 <see cref="_gate"/>。</remarks>
    internal bool HasGlobalHook(string fullName)
        => _gate.Run(() => _script.Globals.Get(fullName).Type == DataType.Function);

    /// <summary>
    /// ★ <b>实调一个 Lua 钩子全局函数</b>（不含「降级到托管」的分支 —— 那是调用方的决定）。
    ///
    /// <para>⚠ 本方法<b>假定</b> <see cref="HasGlobalHook"/> 已为 true；为 false 时返回 0
    /// （放行）而不是抛 —— 避免调用方在时序竞争下崩。</para>
    /// </summary>
    /// <remarks>★ 第一百零二轮修 §四-40①：过 <see cref="_gate"/>。</remarks>
    internal int InvokeGlobalHook(LuaHook hook, params object?[] args)
        => _gate.Run(() => InvokeGlobalHookCore(hook, args));

    private int InvokeGlobalHookCore(LuaHook hook, object?[] args)
    {
        LuaHookInfo info = LuaHookTable.Get(hook);
        DynValue fn = _script.Globals.Get(info.FullName);
        if (fn.Type != DataType.Function)
        {
            return 0;
        }

        try
        {
            DynValue[] argv = new DynValue[args.Length];
            for (int index = 0; index < args.Length; index++)
            {
                argv[index] = DynValue.FromObject(_script, args[index]) ?? DynValue.Nil;
            }

            DynValue result = CallGuarded(fn, argv, info.FullName);

            // ★ 脚本无返回值档：不把 nil 当 0 喂给 ZeroConsumes（会误判为「消费」）
            if (info.Return == LuaHookReturn.None || info.Return == LuaHookReturn.AlwaysZero)
            {
                return 0;
            }

            return NormalizeFromLua(info.Return, result);
        }
        catch (LuaScriptTimeoutException timeout)
        {
            // ★ 超时**单独记账**（跑飞的脚本必须留下痕迹：_errors + WARN + Guard.Timeouts 三路都记）。
            // ★ 2026-09-24 第七十九轮修 §四-26：**不再上抛**，改为归一 0（= 放行）。
            //   原文写「并**抛出**（不吞）：跑飞的脚本必须让调用方看见」—— 那句话的**意图对、事实错**：
            //   生产侧**没有任何调用方接它**（`ClientListener` 的读循环裸调 `FrameReceived?.Invoke`，
            //   catch 过滤器只接 IO/Socket/Cancel）⇒ 上抛的实际后果是**玩家掉线 + 未观测任务异常**，
            //   「让调用方看见」从来没兑现过。
            //   ⇒ 改为与**同方法下面那条既有约定一致**（`:843` 「脚本出错 ⇒ 放行（不阻断业务是安全侧；
            //   原版行为未取证）」）：超时也是脚本没能给出结论，同样按放行处理。
            //   ⚠ **不影响安全属性**：`LuaTimeoutGuard` 仍然**真的中止**跑飞脚本（`CallGuarded` 照抛，
            //   `VerifyLuaTimeoutGuard` 那条 deadloop 断言一字未改）—— 变的只是「hook 派发层拿到中止之后
            //   怎么处置」。⚠ 原版对「钩子超时」的行为**未取证**（原版无超时机制可对照）⇒ 登记为偏差。
            _errors.Add($"{info.FullName} {timeout.GetType().Name}: {timeout.Message} [{timeout.ElapsedMs}ms > {timeout.TimeoutMs}ms] ⇒ 降级为放行（不上抛）");
            _log.Warn($"[Lua/{info.Name}] ⏱ {timeout.Message} ({timeout.ElapsedMs} ms > {timeout.TimeoutMs} ms) — 已中止 ⇒ 放行");
            return 0;   // 归一 0 = 放行（与 :843 的脚本出错支同一约定）
        }
        catch (Exception ex)
        {
            string failure = $"{info.FullName} raised {ex.GetType().Name}: {ex.Message}";
            _errors.Add(failure);
            _log.Warn($"[Lua/{info.Name}] ⚠ {failure}");
            return 0;   // 脚本出错 ⇒ 放行（不阻断业务是安全侧；原版行为未取证）
        }
    }

    /// <summary>
    /// ★ <b>受超时保护的 <c>script.Call</c></b> —— 所有执行脚本代码的地方都必须走这里。
    ///
    /// <para>存在理由：<see cref="LuaTimeoutGuard"/> 需要知道「这次调用从何时开始、预算多少」。
    /// 漏掉任一调用点 = 那条路径上的死循环无人拦。</para>
    /// </summary>
    /// <param name="fn">要调用的 Lua 函数。</param>
    /// <param name="argv">实参（已转 <see cref="DynValue"/>）。</param>
    /// <param name="what">报错定位用的描述。</param>
    private DynValue CallGuarded(DynValue fn, DynValue[] argv, string what)
    {
        _guard.Begin(_hookTimeoutMs, what);
        try
        {
            return _script.Call(fn, argv);
        }
        finally
        {
            _guard.End();
        }
    }

    /// <summary>
    /// 引擎调一个钩子 —— <b>先真正执行 Lua 侧的 <c>BridgeFunction_On*</c> 全局函数</b>，
    /// 脚本没定义该全局函数时才降级到 <see cref="LuaBridgeHost.Dispatch"/> 的托管路径。
    ///
    /// <para><b>★ 顺序的依据（实测）</b>：<c>Welcome.lua</c> 用同名全局函数覆盖了
    /// <c>ScriptCore.lua</c> 的 fan-out 版本 —— 引擎查的是<b>那个全局函数</b>。
    /// 故「Lua 全局函数存在」时必须优先它；托管 handler 是给「无 Lua 脚本」时的降级路径。</para>
    ///
    /// <para>⚠ 必须用 <c>Tick</c> 语义还是 <c>Dispatch</c> 语义由调用方决定 ——
    /// 本方法只解决「真跑一遍」，<b>不改变引擎走向</b>（返回值语义仲裁前，见规格 §八-1）。</para>
    /// </summary>
    /// <returns>引擎判据（0 放行 / 1 接管），已按钩子档归一。</returns>
    /// <remarks>★ 第一百零二轮修 §四-40①：过 <see cref="_gate"/>（内部 HasGlobalHook/InvokeGlobalHook 为同线程重入）。</remarks>
    public int DispatchHook(LuaHook hook, params object?[] args)
        => _gate.Run(() => DispatchHookCore(hook, args));

    private int DispatchHookCore(LuaHook hook, object?[] args)
    {
        LuaHookInfo info = LuaHookTable.Get(hook);

        // ① 真 Lua 全局函数优先
        if (HasGlobalHook(info.FullName))
        {
            return InvokeGlobalHook(hook, args);
        }

        // ② 降级：托管 handler（无 Lua 脚本时的路径，自检用）
        return _bridge.Dispatch(hook, args);
    }

    /// <summary>把 Lua 返回值按钩子档归一为引擎判据（0 放行 / 1 接管）。</summary>
    private static int NormalizeFromLua(LuaHookReturn kind, DynValue value) => kind switch
    {
        // ★ BoolVetoes：false/0 ⇒ 否决(1)；true/其他 ⇒ 放行(0)
        //   这里必须**先看 Lua 的布尔真值**，不能先转 int ——
        //   因为 Lua 的 `true` 严格说不是数字 1，脚本作者写的是 `return true`。
        LuaHookReturn.BoolVetoes => value.Type switch
        {
            DataType.Boolean => value.Boolean ? 0 : 1,
            DataType.Number => value.Number == 0 ? 1 : 0,
            DataType.Nil or DataType.Void => 0,   // 脚本未返回 ⇒ 放行
            _ => 0,
        },
        _ => LuaBridgeHost.NormalizeRaw(kind, LuaToInt(value)),
    };

    public void Dispose() => _script.Options.DebugPrint = null;

    /// <summary>
    /// Lua 侧的 <c>Packet</c> 辅助 —— 自检用来验证 <c>UserData</c> 通路。
    /// （真脚本里 <c>Packet</c> 是由 <c>Packet()</c> 或引擎递入的 userdata。）
    /// </summary>
    internal DynValue CreatePacketUserData(LuaPacket packet) => UserData.Create(packet);
}
