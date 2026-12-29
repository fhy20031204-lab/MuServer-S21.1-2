using System.Text;

namespace MuServer.GameServer;

/// <summary>
/// Lua 桥接宿主（Slice-L1 骨架）—— 承载「Lua 脚本 ↔ GS 引擎」的边界。
///
/// <para><b>权威依据</b>（全部一手，见 <c>docs/Lua桥接层规格_2026-09-19.md</c>）：</para>
/// <list type="bullet">
/// <item>钩子清单 = <see cref="LuaHookTable"/>（19 个，三源对撞）。</item>
/// <item>加载器契约 = <c>LuaScript/ScriptMain.lua</c> 的 <c>murequire</c> 三行
/// （<c>LuaScript.System.ScriptCore</c> → <c>LuaScript.Welcome</c> → <c>LuaScript.Routes</c>）。</item>
/// <item>注册契约 = <c>ScriptCore.lua:20</c> 的 <c>BridgeFunctionAttach(event, fn)</c> +
/// 16 个 <c>BridgeFunction_On*</c> fan-out。</item>
/// </list>
///
/// <para><b>本骨架的能力边界（诚实登记）</b>：</para>
/// <list type="bullet">
/// <item>✅ 钩子<b>注册/派发/返回值归一</b>全链 —— 不依赖 Lua 解释器也能跑（见
/// <c>--self-test</c> 的 <c>VerifyLuaBridge</c>）。</item>
/// <item>✅ <c>murequire</c> 路径解析（点号与反斜杠两种写法）。</item>
/// <item>✅ <see cref="LuaPacket"/> 读写 + <c>SendPacket</c> 出站收集。</item>
/// <item><c>GCNoticeSend</c> 生成 0x0D 公告，<c>SendPacket</c> 生成 C2/FE 自定义帧；
/// 生产由 GameServerHost 注入真实会话发送端，独立解释器保留可读取的出站队列。</item>
/// <item>真实 MoonSharp 解释器优先分发；没有脚本钩子时使用托管 handler。</item>
/// <item>生产钩子调用点与仍未支持的业务边界见本轮 Lua 修复验收文档。</item>
/// </list>
///
/// <para><b>★ 同名全局覆盖规则</b>（规格 §六，一手依据 <c>Routes.lua</c>）：
/// 该脚本用<b>同名全局函数</b>覆盖了 <c>ScriptCore.lua</c> 的 <c>BridgeFunction_OnPacketRecv</c>
/// ⇒ <b>加载顺序决定谁生效：谁后加载谁赢</b>。
/// 本类用 <see cref="RegisterHandler"/> 的<b>后注册覆盖</b>语义复刻这一点
/// （字典 <c>AddOrUpdate</c>，不排队）。
/// </para>
/// </summary>
internal sealed class LuaBridgeHost
{
    private readonly ServerLog _log;

    /// <summary>
    /// ★ 第一百零二轮修 §四-40①：Lua 执行门 —— 本桥与 <see cref="LuaInterpreter"/> 共享的串行锁。
    ///
    /// <para><b>为什么必须串行</b>：MoonSharp 的 <see cref="Script"/> 与本层的
    /// <c>_handlers/_attached/_outbound/_scriptAccumulators</c> 全部非线程安全；
    /// 原版成立的前提是「一切业务在单一主循环线程上」，重写版是每会话一条接收线程
    /// ⇒ 两个玩家同时触发钩子 = 两个线程同时进解释器。</para>
    ///
    /// <para><b>为什么同线程可重入</b>：<c>murequire</c> / <c>GetUser</c> /
    /// <c>BridgeFunctionAttach</c> 都注册为 Lua 全局 —— 脚本执行中（已在门内）会再入宿主；
    /// 装载链深度 ≥2 实测真实发生（ScriptMain → ScriptCore 内部又 murequire）。
    /// 不可重入的锁会在装载链上当场死锁。</para>
    ///
    /// <para><b>⚠ 同步约束</b>：<see cref="LuaExecutionGate.Run{T}"/> 内不得 <c>await</c> ——
    /// 续体可能换线程，重入语义只对同步调用栈成立（当前全部 Lua 路径都是同步的）。</para>
    /// </summary>
    internal LuaExecutionGate Gate { get; } = new();

    /// <summary>
    /// 已加载脚本的 <c>BridgeFunction_On*</c> 实现。
    /// ★ <b>键是完整函数名</b>（含 <c>BridgeFunction_On</c> 前缀），值是该脚本的入口。
    /// ★ <b>后注册覆盖前注册</b> —— 复刻 Lua 的全局函数覆盖语义（见类文档）。
    /// </summary>
    private readonly Dictionary<string, Func<ReadOnlyMemory<object?>, int>> _handlers =
        new(StringComparer.Ordinal);

    /// <summary>按事件名登记的 fan-out handler 列表（复刻 <c>BridgeFunctionAttach</c>）。</summary>
    private readonly Dictionary<string, List<Func<ReadOnlyMemory<object?>, int>>> _attached =
        new(StringComparer.Ordinal);

    /// <summary>已解析并加载的脚本路径（按 <c>murequire</c> 顺序）。</summary>
    private readonly List<string> _loadedScripts = new();

    /// <summary><c>SendPacket</c> 的无生产接收器时备用出站包列表。</summary>
    private readonly List<LuaOutboundPacket> _outbound = new();
    internal Action<int, int, byte[]>? PacketSend { get; set; }

    /// <summary>
    /// ★ <b><c>0xFE</c> 通道的累加缓冲</b>（按会话）—— 复刻原版全局 <c>::Src / ::Src_0</c> 的追加语义。
    /// ⚠ 原版是<b>真全局</b>一份，本骨架按会话分桶（推测最近似），差异见
    /// <see cref="OnScriptPacketReceived"/> 与规格 §八。
    /// </summary>
    private readonly Dictionary<int, List<byte>> _scriptAccumulators = new();

    public LuaBridgeHost(ServerLog log)
    {
        _log = log;
    }

    /// <summary>脚本根目录（对应一键端 <c>Data/Scripts/</c>）。</summary>
    public string? ScriptRoot { get; set; }

    /// <summary>
    /// ★ <b>Slice-L4：真实 Lua 解释器</b>（可选）。
    ///
    /// <para>非 null 时，<see cref="Dispatch"/> <b>优先执行 Lua 侧的 <c>BridgeFunction_On*</c>
    /// 全局函数</b>；null 时才走本类的托管 handler 表。
    /// 这个方向<u>不可颠倒</u> —— 一手实测：<c>Welcome.lua</c> 用同名全局函数覆盖了
    /// <c>ScriptCore.lua</c> 的 fan-out 版，引擎查的是<b>那个全局函数</b>。</para>
    ///
    /// <para>⚠ 用<b>可写属性</b>而非构造参数：<see cref="LuaInterpreter"/> 的构造需要
    /// <c>this</c> 作参数，二者互相引用，用属性注入打断循环。</para>
    /// </summary>
    internal LuaInterpreter? Interpreter { get; set; }

    /// <summary>
    /// ★ <b>Slice-L6：对象表</b>（可选）—— <c>GetUser</c> 的后端。
    /// 由 <see cref="LuaInterpreter.AttachObjectTable"/> 注入，供宿主侧调用点
    /// （如 <c>0xFE</c> 包路径）直接取对象。
    /// </summary>
    internal GameObjectTable? ObjectTable { get; set; }

    /// <summary>
    /// ★ <b>未建模属性读记账</b> —— 脚本读了一个<b>存在但本版未建模</b>的属性。
    ///
    /// <para>为什么不静默：691 条属性里本版只建模了会话真正持有的那部分。
    /// 「读到 0 / nil」与「属性根本不存在」在脚本里都会走 <c>if not x</c>，
    /// <b>但两者是完全不同的缺陷</b>（前者是能力缺口，后者是脚本写错）。
    /// 记账让这个区别在自检与日志里可见。</para>
    /// </summary>
    private readonly List<string> _unmodelledReads = new();

    /// <summary>未建模属性<b>写</b>记账（比读更严重 —— 脚本的意图被丢弃）。</summary>
    private readonly List<string> _unwritableWrites = new();

    /// <summary>未建模属性读记录（去重键 = 索引:属性名）。</summary>
    public IReadOnlyList<string> UnmodelledReads => _unmodelledReads;

    /// <summary>未建模属性写记录（去重键 = 索引:属性名）。</summary>
    public IReadOnlyList<string> UnwritableWrites => _unwritableWrites;

    /// <summary>记一次未建模读（不重复计同一键）。</summary>
    /// <remarks>★ 第一百零二轮修 §四-40①：List 只在门内被触碰。</remarks>
    internal void NoteUnmodelledProperty(int index, string name)
        => Gate.Run(() =>
        {
            string key = $"{index}:{name}";
            if (!_unmodelledReads.Contains(key))
            {
                _unmodelledReads.Add(key);
                _log.Warn($"[Lua/object] ⚠ read of UNMODELLED property '{name}' on obj#{index} ⇒ Lua nil");
            }
        });

    /// <summary>记一次未受理写（不重复计同一键）。</summary>
    internal void NoteUnwritableProperty(int index, string name)
        => Gate.Run(() =>
        {
            string key = $"{index}:{name}";
            if (!_unwritableWrites.Contains(key))
            {
                _unwritableWrites.Add(key);
                _log.Warn($"[Lua/object] ⚠ write to UNKNOWN property '{name}' on obj#{index} ⇒ discarded");
            }
        });

    /// <summary>已加载脚本数。</summary>
    public int LoadedScriptCount => _loadedScripts.Count;

    /// <summary>已注册的钩子实现数。</summary>
    public int RegisteredHandlerCount => _handlers.Count;

    /// <summary>本会话收集到的出站包（取走后清空）。</summary>
    /// <remarks>★ 第一百零二轮修 §四-40①：快照 + 清空必须原子（消费方与脚本线程并发时）。</remarks>
    public IReadOnlyList<LuaOutboundPacket> DrainOutbound()
        => Gate.Run(() =>
        {
            LuaOutboundPacket[] copy = _outbound.ToArray();
            _outbound.Clear();
            return (IReadOnlyList<LuaOutboundPacket>)copy;
        });

    // ================================================================
    //  加载 —— murequire 契约
    // ================================================================

    /// <summary>
    /// 解析 <c>murequire</c> 的模块名到文件路径。
    ///
    /// <para>两种写法都要支持（一手依据，规格 §六）：</para>
    /// <list type="bullet">
    /// <item><c>ScriptMain.lua</c> 用<b>点号</b>：<c>murequire("LuaScript.System.ScriptCore")</c></item>
    /// <item><c>MainProc.lua</c> 用<b>反斜杠 + 扩展名</b>：<c>murequire("..\\Define.lua")</c></item>
    /// </list>
    ///
    /// <para><b>判别规则（顺序即优先级）</b>：</para>
    /// <code>
    /// 输入                        命中分支       结果
    /// ─────────────────────────────────────────────────────────────────────
    /// "LuaScript.System.ScriptCore"  ① 点号转段   LuaScript/System/ScriptCore.lua
    /// "Welcome.lua"                  ② 已带扩展   Welcome.lua（原样）
    /// "..\Define.lua"                ② 已带扩展   ../Define.lua
    /// "Welcome"                      ③ 裸名补扩展 Welcome.lua
    /// "Packet"（Lua 标准类）         ③ 裸名补扩展 Packet.lua   ← ⚠ 见下
    /// </code>
    ///
    /// <para>★ <b>陷阱一</b>：<c>"Welcome.lua"</c> 这种「裸名 + 扩展名」写得先判扩展名，
    /// 否则串里的 <c>.</c> 会被 ① 当成模块分隔符，解析成 <c>Welcome/lua.lua</c>
    /// （自检 <c>VerifyLuaBridge</c> 抓到的真实回归）。</para>
    ///
    /// <para>★ <b>陷阱二（未解）</b>：裸名（无点号、无分隔符）走 ③ 是保证
    /// <c>murequire("Welcome")</c> 可用的<b>启发式</b>，代价是
    /// <c>murequire("Packet")</c> 这类 Lua <b>标准类名</b>会被误加 <c>.lua</c>。
    /// 真机接线时若脚本确有此类引用，需改为「先查内置类表、再落盘」——
    /// 登记在规格 §八 开账（当前 <c>Data/Scripts</c> 全库未出现该写法，
    /// 故本骨架按 ③ 实现并如实标注）。</para>
    /// </summary>
    /// <param name="moduleName">脚本里写的模块名（原文，未加工）。</param>
    /// <returns>对应的绝对或相对路径（<see cref="ScriptRoot"/> 非空时为其下路径）。</returns>
    public string ResolveModulePath(string moduleName)
    {
        // 统一分隔符（反斜杠写法的前置归一）
        string relative = moduleName.Replace('\\', '/');
        bool hasSeparator = relative.Contains('/');
        bool hasExtension = relative.EndsWith(".lua", StringComparison.OrdinalIgnoreCase);

        // ① 点号写法：LuaScript.System.ScriptCore → LuaScript/System/ScriptCore.lua
        //    判据 = 「无路径分隔符」∧「未带 .lua 扩展名」∧「含点」。
        //    ★ 后一个条件不可省：否则 "Welcome.lua" 会被拆成 "Welcome/lua.lua"。
        if (!hasSeparator && !hasExtension && relative.Contains('.'))
        {
            relative = relative.Replace('.', '/') + ".lua";
        }
        // ③ 兜底补扩展名（裸名，或带 '/' 但未写扩展名）
        else if (!hasExtension)
        {
            relative += ".lua";
        }

        // 去掉前导 "./" —— 归一后相对根目录即可（"../" 必须保留，见 "..\Define.lua"）
        while (relative.StartsWith("./", StringComparison.Ordinal))
        {
            relative = relative[2..];
        }

        return ScriptRoot is null ? relative : Path.Combine(ScriptRoot, relative);
    }

    /// <summary>登记一个已加载脚本（供自检与状态报告使用）。</summary>
    public void MarkLoaded(string moduleName)
    {
        _loadedScripts.Add(moduleName);
        _log.Info($"[LuaBridge] loaded script: {moduleName} -> {ResolveModulePath(moduleName)}");
    }

    // ================================================================
    //  注册 —— BridgeFunctionAttach 契约
    // ================================================================

    /// <summary>
    /// 复刻 <c>ScriptCore.lua:20</c> 的 <c>BridgeFunctionAttach(eventName, handlerFunction)</c>。
    ///
    /// <para>原实现：<c>table.insert(EventHandlers[eventName], handlerFunction)</c> —— 即
    /// <b>一个事件可挂多个 handler，按注册顺序依次调用</b>（fan-out）。</para>
    /// <para>返回 false = 事件名未知（原实现打印 <c>ADVERTENCIA</c> 告警后丢弃）。</para>
    /// </summary>
    /// <param name="eventName">事件名（<b>不含</b> <c>BridgeFunction_On</c> 前缀，如 <c>"ItemGet"</c>）。</param>
    /// <param name="handler">handler；接收按 <see cref="LuaHookTable"/> 声明的参数。</param>
    /// <remarks>★ 第一百零二轮修 §四-40①：过 <see cref="Gate"/>（脚本执行内调用 = 门内重入，直接放行）。</remarks>
    public bool Attach(string eventName, Func<ReadOnlyMemory<object?>, int> handler)
        => Gate.Run(() => AttachCore(eventName, handler));

    private bool AttachCore(string eventName, Func<ReadOnlyMemory<object?>, int> handler)
    {
        if (!TryFindHook(eventName, out _))
        {
            _log.Warn($"[LuaBridge] attach ignored: unknown event '{eventName}'");
            return false;
        }

        if (!_attached.TryGetValue(eventName, out List<Func<ReadOnlyMemory<object?>, int>>? list))
        {
            list = new List<Func<ReadOnlyMemory<object?>, int>>();
            _attached[eventName] = list;
        }

        list.Add(handler);
        return true;
    }

    /// <summary>
    /// 登记 <c>BridgeFunction_On*</c> 的直接实现。
    /// ★ 后注册<b>覆盖</b>前注册（复刻 Lua 全局函数覆盖语义，见类文档）。
    /// </summary>
    /// <param name="hook">钩子。</param>
    /// <param name="handler">实现；返回值为该钩子语义下的码。</param>
    /// <remarks>★ 第一百零二轮修 §四-40①：过 <see cref="Gate"/>（启动期调用，门内重入零成本）。</remarks>
    public void RegisterHandler(LuaHook hook, Func<ReadOnlyMemory<object?>, int> handler)
        => Gate.Run(() => _handlers[LuaHookTable.Get(hook).FullName] = handler);

    /// <summary>该钩子是否有可调用实现（直接注册的或 attach 的）。</summary>
    public bool HasHandler(LuaHook hook)
    {
        LuaHookInfo info = LuaHookTable.Get(hook);
        return _handlers.ContainsKey(info.FullName) || _attached.ContainsKey(info.Name);
    }

    // ================================================================
    //  派发 —— 引擎调用 BridgeFunction_On*
    // ================================================================

    /// <summary>
    /// 调用一个钩子，返回<b>归一后的引擎判据</b>。
    ///
    /// <para><b>优先级：直接注册 &gt; attach fan-out</b>（复刻 Lua 全局函数覆盖语义）——
    /// 同一个钩子若既有 <see cref="RegisterHandler"/> 的 <c>BridgeFunction_On*</c> 实现、
    /// 又有 <see cref="Attach"/> 的 fan-out，则 <b>只有直接注册的实现生效</b>，fan-out
    /// 完全不被调用。理由（一手依据）：<c>Routes.lua</c> 用同名全局函数覆盖了
    /// <c>ScriptCore.lua</c> 的 <c>BridgeFunction_OnPacketRecv</c>，原实现里脚本<b>先</b>
    /// 定义 <c>BridgeFunction_On*</c>、<b>再</b>调 <c>BridgeFunctionAttach</c> 挂 fan-out，
    /// 但派发端查的是那个全局函数 —— <b>后者覆盖前者，不是两者串联</b>。</para>
    ///
    /// <para>归一规则（对应 <see cref="LuaHookReturn"/> 各档）：</para>
    /// <code>
    /// 档                    原返回值 → 引擎判据
    /// ─────────────────────────────────────────────
    /// None                  忽略     → 0
    /// OneBlocks             1        → 拦截(1)；否则 0
    /// AlwaysZero            忽略     → 0
    /// ZeroConsumes          0        → 消费(1)；否则 0
    /// PacketRecvRaw       任意值    → 原样返回；FE 生产调用点忽略
    /// </code>
    /// <para>⚠ 无 handler 时返回 0（放行）—— 与原版「Lua 未接管则走原路径」一致。</para>
    /// </summary>
    /// <returns>0 = 放行 / 引擎继续；1 = 该钩子已接管（拦截或消费，按档解释）。</returns>
    /// <remarks>★ 第一百零二轮修 §四-40①：整体过 <see cref="Gate"/> 串行（重入 = 同线程直接放行）。</remarks>
    public int Dispatch(LuaHook hook, params object?[] args)
        => Gate.Run(() => DispatchCore(hook, args));

    private int DispatchCore(LuaHook hook, object?[] args)
    {
        // ⓪ ★ Slice-L4：真 Lua 全局函数优先（不可颠倒，见 Interpreter 注释）
        if (Interpreter is not null)
        {
            LuaHookInfo probe = LuaHookTable.Get(hook);
            if (Interpreter.HasGlobalHook(probe.FullName))
            {
                return Interpreter.InvokeGlobalHook(hook, args);
            }
        }

        LuaHookInfo info = LuaHookTable.Get(hook);

        // ① 直接注册的实现优先（后注册覆盖）—— 命中就不再跑 fan-out
        if (_handlers.TryGetValue(info.FullName, out Func<ReadOnlyMemory<object?>, int>? direct))
        {
            return Normalize(info.Return, direct(args));
        }

        // ② attach 的 fan-out（按注册顺序，语义与 ScriptCore.lua 一致）
        if (_attached.TryGetValue(info.Name, out List<Func<ReadOnlyMemory<object?>, int>>? list)
            && list.Count > 0)
        {
            var handlers = list.ToArray();
            switch (info.Return)
            {
                // 1 = 拦截：任一 handler 拦下即停（ScriptCore.lua:70-96）
                case LuaHookReturn.OneBlocks:
                    foreach (Func<ReadOnlyMemory<object?>, int> handler in handlers)
                    {
                        if (handler(args) != 0)
                        {
                            return 1;
                        }
                    }

                    return 0;

                // 0 = 消费：任一 handler 消费即停（ScriptCore.lua:98-110）
                case LuaHookReturn.ZeroConsumes:
                    foreach (Func<ReadOnlyMemory<object?>, int> handler in handlers)
                    {
                        if (handler(args) == 0)
                        {
                            return 1;
                        }
                    }

                    return 0;

                case LuaHookReturn.BoolVetoes:
                case LuaHookReturn.TwoBlocks:
                    foreach (var handler in handlers)
                        if (Normalize(info.Return, handler(args)) != 0) return 1;
                    return 0;
                default:
                    int raw = 0;
                    foreach (var handler in handlers) raw = handler(args);
                    return Normalize(info.Return, raw);
            }
        }

        // ③ 无实现 ⇒ 放行
        return 0;
    }

    /// <summary>把钩子原始返回值归一为引擎判据（0 = 放行，1 = 接管）。</summary>
    private static int Normalize(LuaHookReturn kind, int raw) => NormalizeRaw(kind, raw);

    /// <summary>
    /// ★ <b>对外的归一入口</b> —— 供 <see cref="LuaInterpreter"/> 在「Lua 侧已算出 raw」
    /// 时复用同一套档位规则，<b>避免两处各写一份 switch 而漂移</b>。
    /// <para>凡新增 <see cref="LuaHookReturn"/> 档，只改 <see cref="NormalizeRaw"/> 一处。</para>
    /// </summary>
    internal static int NormalizeRaw(LuaHookReturn kind, int raw) => kind switch
    {
        LuaHookReturn.None => 0,
        LuaHookReturn.AlwaysZero => 0,
        LuaHookReturn.TwoBlocks => raw == 2 ? 1 : 0,
        LuaHookReturn.OneBlocks => raw != 0 ? 1 : 0,
        LuaHookReturn.ZeroConsumes => raw == 0 ? 1 : 0,
        // ★ 布尔否决（OnValidateSkillUse）：0 = 否决 ⇒ 引擎判据 1。
        //   ⚠ 脚本可能返回 true —— Lua 侧 C# bool 经 handler 转成 int 时约定 true=1，
        //   故此处 `raw == 0` 正确地把 true(1) 判为放行。
        LuaHookReturn.BoolVetoes => raw == 0 ? 1 : 0,
        // sub_14005CF70 returns the raw value; sub_1404162C0 case 254 ignores it.
        LuaHookReturn.PacketRecvRaw => raw,
        _ => 0,
    };

    // ================================================================
    //  API 面 —— 供 Lua 调用的宿主函数（Slice-L1 子集）
    // ================================================================

    /// <summary>
    /// <c>SendPacket(index, head, packetObject)</c> —— production sink sends the native C2/FE frame.
    /// 官方文档：<c>SendPacket(playerIndex, head, packetObject)</c>，
    /// <c>head</c> 是「cabecera numérica o protocolo principal」（如 <c>0xF1</c>）。
    /// </summary>
    public void SendPacket(int index, int head, LuaPacket packet)
    {
        byte[] payload = packet.ToArray();
        if (PacketSend is { } send) send(index, head, payload);
        else _outbound.Add(new LuaOutboundPacket(index, head, payload));
    }

    /// <summary>
    /// Native sub_14005C810 wire framing: C2, big-endian total length, FE, 16-bit
    /// head in network byte order, then Packet bytes (total = payload + 6).
    /// </summary>
    internal static byte[] BuildSendPacketFrame(int head, ReadOnlySpan<byte> payload)
    {
        if ((uint)head > ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(head), "SendPacket head must fit the 16-bit native field");
        int total = checked(payload.Length + 6);
        if (total > ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(payload), "SendPacket C2 frame exceeds the 16-bit wire length");
        var frame = new byte[total];
        frame[0] = 0xC2;
        frame[1] = (byte)(total >> 8);
        frame[2] = (byte)total;
        frame[3] = 0xFE;
        frame[4] = (byte)(head >> 8);
        frame[5] = (byte)head;
        payload.CopyTo(frame.AsSpan(6));
        return frame;
    }

    /// <summary>Production notice sink; standalone interpreters retain a drainable queue.</summary>
    internal Action<int, byte[]>? NoticeSend { get; set; }

    /// <summary>Native sub_14005B5A0 delegates to sub_1403EB490 with type and text.</summary>
    public void GcNoticeSend(int index, int type, string message)
    {
        byte[] frame = BuildNoticePayload(type, message);
        if (NoticeSend is { } send) { send(index, frame); }
        else { Gate.Run(() => _outbound.Add(new LuaOutboundPacket(index, 0x0D, frame))); }
    }

    internal static byte[] BuildNoticePayload(int type, string message)
        => GmCommandProtocol.BuildNoticeFrame(message, unchecked((byte)type));

    /// <summary><c>LogAdd(color, message)</c> —— 脚本日志（全库 31 次）。</summary>
    public void LogAdd(int color, string message) => _log.Info($"[Lua] {message}");

    /// <summary>
    /// <c>GetUser(index)</c> —— 取用户对象（全库 115 次，第 1 高频）。
    ///
    /// <para>★ Slice-L6：真实现 —— 委托给 <see cref="ObjectTable"/>。
    /// 语义（越界/槽空/State≠3 ⇒ null）见 <see cref="GameObjectTable.GetUser"/>。</para>
    /// </summary>
    public GameObject? GetUser(int index) => ObjectTable?.GetUser(index);

    /// <summary>
    /// ★ <b>Slice-L1 接线：一个 <c>0xFE</c> 脚本包到达</b> —— 对应原版
    /// <c>sub_14005CF70</c> 的「累加缓冲 + 调 <c>BridgeFunction_OnPacketRecv</c>」两步。
    ///
    /// <para>原版流程（伪码逐行，见 <see cref="ScriptPacketChannel"/> 类注释）：</para>
    /// <code>
    /// 帧[6..] --j_memcpy--> ::Src（跨包累加）
    /// sub_140084070(..., p_Src = &amp;::Src, v17 = &amp;(索引/head))
    ///   ⇒ Lua BridgeFunction_OnPacketRecv(索引, head, packet)
    /// return v16   // Lua 的返回值原样上抛
    /// </code>
    ///
    /// <para>本方法把上面三步搬进托管层：累加缓冲在 <see cref="_scriptAccumulator"/>，
    /// <c>Packet</c> 对象是 <see cref="LuaPacket"/>(只读)，返回值经
    /// <see cref="Dispatch"/> 的 <c>PacketRecvRaw</c> 档归一。</para>
    ///
    /// <para><b>⚠ 累加缓冲的处置（诚实登记）</b>：原版 <c>::Src</c> 由 GS 全局持有、
    /// 跨会话跨包累加，且<b>没有找到归零点</b>。本骨架用<b>每会话一个缓冲</b>
    /// （<paramref name="sessionKey"/> 作键）—— 这是<b>推测的</b>最近似复刻，
    /// 与原版「真全局」不同；差异登记在规格 §八。真机接线前不得当作已验收。</para>
    /// </summary>
    /// <param name="sessionKey">会话标识（本骨架用会话 Id；原版无此概念）。</param>
    /// <param name="index">玩家索引（传给 Lua 的第一个实参）。</param>
    /// <param name="request">已解析的脚本包。</param>
    /// <returns>Lua 原始数值；原版 FE 生产调用方丢弃该值。</returns>
    /// <summary>★ 第一百零二轮修 §四-40①：过 <see cref="Gate"/> —— 缓冲的并发读写（§四-43(a) 的线程安全半边）随门串行。</summary>
    public int OnScriptPacketReceived(int sessionKey, int index, ScriptPacketRequest request)
        => Gate.Run(() => OnScriptPacketReceivedCore(sessionKey, index, request));

    private int OnScriptPacketReceivedCore(int sessionKey, int index, ScriptPacketRequest request)
    {
        if (!_scriptAccumulators.TryGetValue(sessionKey, out List<byte>? accumulator))
        {
            accumulator = new List<byte>();
            _scriptAccumulators[sessionKey] = accumulator;
        }

        // ★ 2026-11-03（高/危报告 LuaBridgeHost.cs:499）：**累加缓冲的容量门 + 会话回收**。
        //   此前 _scriptAccumulators 只有「取/新增」，全类无 Remove、无 Reset、无长度校验 ⇒
        //   ① 断线会话的缓冲永不释放（按会话号复用后还会串味到新会话）；
        //   ② 每包都把整个缓冲经 CollectionsMarshal.AsSpan → LuaPacket（全量 ToArray 拷贝），
        //      负载越滚越大 ⇒ O(n²) 拷贝 + 无界内存增长。客户端只要连发 0xFE 就能把进程内存打满。
        //   原版 ::Src 是全局定长缓冲（无归零点，见类注释），本就**不可能无界**；
        //   这里按「单会话上限 = 0x10000（与解码器 0x8000 帧上限同量级）」收口，超限先丢最旧一半并记账。
        if (accumulator.Count + request.Payload.Length > MaxScriptAccumulatedBytes)
        {
            ScriptAccumulatorOverflowDrops++;
            int keep = MaxScriptAccumulatedBytes / 2;
            if (accumulator.Count > keep)
            {
                accumulator.RemoveRange(0, accumulator.Count - keep);
            }

            _log.Warn(
                $"[Lua/0xFE] session {sessionKey}: 累加缓冲 {accumulator.Count}+{request.Payload.Length}B " +
                $"超上限 {MaxScriptAccumulatedBytes}B ⇒ 丢弃最旧数据（累计 {ScriptAccumulatorOverflowDrops} 次）");
        }

        // ① 追加进累加缓冲（★ 追加语义，不可写成覆盖）
        ScriptPacketChannel.Accumulate(accumulator, request.Payload);

        // ② 造 Lua 侧的 Packet 对象 —— 原版递的是 &::Src（整个累加缓冲），不是单包负载。
        var packet = new LuaPacket(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(accumulator));

        // ③ 调 Lua 钩子：BridgeFunction_OnPacketRecv(index, head, packetObj)
        //    ⚠ head 字段含义未取证（真帧读到高熵 0xB2B3）⇒ 只透传，不据以分支。
        int verdict = Dispatch(LuaHook.PacketRecv, index, request.SubHeader, packet);

        _log.Info(
            $"[Lua/0xFE] session {sessionKey}: headField=0x{request.SubHeader:X4} " +
            $"payload={request.Payload.Length}B accumulated={accumulator.Count}B ⇒ Lua verdict={verdict}");

        return verdict;
    }

    /// <summary>该会话当前累加缓冲的字节数（供自检与状态报告）。</summary>
    public int ScriptAccumulatedLength(int sessionKey)
        => _scriptAccumulators.TryGetValue(sessionKey, out List<byte>? buffer) ? buffer.Count : 0;

    /// <summary>
    /// 单会话 <c>0xFE</c> 累加缓冲上限（字节）。超过即丢最旧一半（见
    /// <see cref="OnScriptPacketReceivedCore"/> 的容量门注释）。
    /// </summary>
    public const int MaxScriptAccumulatedBytes = 0x10000;

    /// <summary>容量门触发次数（自检/状态面）。</summary>
    internal int ScriptAccumulatorOverflowDrops { get; private set; }

    /// <summary>
    /// ★ 2026-11-03：<b>会话回收</b> —— 该会话的累加缓冲随会话拆链释放。
    /// <para>存在的理由：<see cref="_scriptAccumulators"/> 此前**零 Remove**（类注释「无归零点」说的是原版
    /// 全局 ::Src 的语义，不是本仓该不该回收）⇒ 断线会话永久占内存，且会话号复用后新会话会读到旧缓冲。
    /// 宿主在 <c>ClientListener.SessionClosing</c> 上订阅本方法（与 <c>AntiHackManager.ForgetSession</c> 同一条缝）。</para>
    /// </summary>
    public void ForgetSession(int sessionKey) => Gate.Run(() => _scriptAccumulators.Remove(sessionKey));

    // ================================================================
    //  ★ Slice-L3 —— 物品钩子的引擎侧调用点
    // ================================================================

    /// <summary>
    /// ★ <b>Slice-L3：<c>OnItemGet</c> 被触发</b> —— 对应原版
    /// <c>FUN_14037c5c0</c> 里 <c>FUN_140081540("BridgeFunction_OnItemGet", &amp;fn, &amp;args, &amp;ret)</c>。
    ///
    /// <para><b>实参装配（一手伪码，逐槽对齐）</b>：</para>
    /// <code>
    /// 伪码槽            来源                    本方法形参
    /// ─────────────────────────────────────────────────────────
    /// local_90 / ret    local_b8（初值 1）      返回值容器（由 Dispatch 归一）
    /// local_80          piVar21（物品指针）     itemObj
    /// local_78          uVar23                  arg2   ⚠ 语义未取证
    /// local_70          param_3（索引）         index
    /// </code>
    ///
    /// <para><b>返回值口径</b>：<c>0 = 消费 / 1 = 放行</c>（<c>ScriptCore.lua:98-110</c>，
    /// 经 <see cref="LuaHookReturn.ZeroConsumes"/> 归一为「1 = 引擎接管」）。</para>
    ///
    /// <para>⚠ <b>本方法只派发，不改变引擎走向</b> —— 与 <see cref="OnScriptPacketReceived"/>
    /// 同一纪律：返回值语义仲裁前，调用方<b>不得</b>据它跳过原路径。见规格 §八。</para>
    /// </summary>
    /// <param name="index">玩家索引（<c>aIndex</c>）。</param>
    /// <param name="arg2">第 2 实参（伪码 <c>local_78 = uVar23</c>）—— <b>语义未取证</b>，只透传。</param>
    /// <param name="itemObj">
    /// 物品对象（伪码 <c>local_80 = piVar21</c>）。★ <b>2026-10-12 Slice-6A 起应传
    /// <see cref="WrapItem"/> 的返回值</b>（Lua 侧 <see cref="MoonSharp.Interpreter.Table"/> 代理），
    /// 不再传 <c>null</c>；原注释「本骨架未建物品对象模型」已作废。
    /// 仍允许 null —— <c>Interpreter</c> 未接线时 <see cref="WrapItem"/> 就返回 null，钩子退化为原骨架行为。
    /// </param>
    /// <remarks>★ 第一百零二轮修 §四-40①：过 <see cref="Gate"/>（与 0xFE 通道同一条缝，SessionSlotReleased 之外的第一条并发进路）。</remarks>
    public int OnItemGetHook(int index, int arg2, object? itemObj)
        => Gate.Run(() => OnItemGetHookCore(index, arg2, itemObj));

    private int OnItemGetHookCore(int index, int arg2, object? itemObj)
    {
        int verdict = Dispatch(LuaHook.ItemGet, index, arg2, itemObj);
        _log.Info($"[Lua/ItemGet] index={index} arg2={arg2} itemObj={(itemObj is null ? "null" : "obj")} ⇒ verdict={verdict}");
        return verdict;
    }

    /// <summary>
    /// ★ <b>Slice-6A：把 <see cref="GameObjectItem"/> 包成钩子实参</b>（<c>OnItemGet</c>/<c>OnItemDrop</c> 的 <c>itemObj</c>）。
    ///
    /// <para><b>为什么调用方不能直接把 <see cref="GameObjectItem"/> 传进钩子</b>：实参在
    /// <c>LuaInterpreter.CallGlobal</c> 里走 <c>DynValue.FromObject</c>，而未
    /// <c>UserData.RegisterType</c> 的 CLR 类型会走 <c>UserData.Create</c> ⇒ <b>抛 NRE</b>
    /// （<c>LuaInterpreter</c> 文件头「实测结论二」）。本方法把它转成 Table 代理后返回，
    /// <c>FromObject</c> 对 Table 有专门分支、安全。</para>
    ///
    /// <para><b>返回 null 的唯一情形 = <see cref="Interpreter"/> 未接线</b>（自检的多数场景）⇒
    /// 钩子退化为 Slice-6A 之前的行为，不会炸。</para>
    /// </summary>
    /// <param name="ownerIndex">持有者对象索引（= 钩子的 <c>aIndex</c>，仅用于未建模成员记账）。</param>
    public object? WrapItem(int ownerIndex, GameObjectItem item) =>
        Interpreter?.MakeItemProxy(ownerIndex, item);

    /// <summary>
    /// ★ <b>Slice-L3：<c>OnItemDrop</c> 被触发</b> —— 对应原版
    /// <c>sub_140396E60</c> 里 <c>BridgeFunction_OnItemDrop</c> 的 sol2 调用。
    ///
    /// <para><b>实参装配（S21 脱壳镜像 <c>sub_140396E60</c>，★ 2026-11-01 二次裁定）</b>：</para>
    /// <code>
    /// 栈槽（升序=逆序实参）        来源                 逻辑实参
    /// ─────────────────────────────────────────────────────────────
    /// v46                          槽记录指针            item（第 5）
    /// v47                          *(byte*)(帧+4)        y（第 4）
    /// v48                          *(byte*)(帧+3)        x（第 3）
    /// v49                          *(byte*)(帧+5)        slot（第 2）
    /// n0x6590_1                    aIndex                index（第 1）
    /// </code>
    ///
    /// <para>★★ <b>旧账「只有 3 个实参 / 官方 5 个是错的」已被推翻</b>：那版把<b>栈槽升序</b>当成了
    /// 实参顺序。sol2 的实参数组是<b>从右向左</b>落的 —— 同族 <c>sub_140395E60</c>（Get）升序为
    /// 「物品→mapItemIndex→aIndex」而签名是 <c>(aIndex, mapItemIndex, item)</c>，同一套逆序关系。
    /// 官方 S21.2-3 文档亦明写转发五参；厂商 S20.2-3 的 <c>ScriptCore.lua</c> 只声明 3 个形参是脚本侧旧缺陷。</para>
    ///
    /// <para><b>返回值口径</b>：同 <see cref="OnItemGetHook"/>（<c>0 = 消费</c>）。</para>
    /// </summary>
    /// <param name="index">玩家索引（<c>aIndex</c>）。</param>
    /// <param name="inventorySlot">源槽（帧[5]）。</param>
    /// <param name="x">落点 X（帧[3]）。</param>
    /// <param name="y">落点 Y（帧[4]）。</param>
    /// <param name="itemObj">
    /// 物品对象（槽记录代理）。★ <b>2026-10-12 Slice-6A 起应传
    /// <see cref="WrapItem"/> 的返回值</b>，不再传 <c>null</c>；仍允许 null（<c>Interpreter</c> 未接线时）。
    /// </param>
    /// <remarks>★ 第一百零二轮修 §四-40①：过 <see cref="Gate"/>。</remarks>
    public int OnItemDropHook(int index, int inventorySlot, int x, int y, object? itemObj)
        => Gate.Run(() => OnItemDropHookCore(index, inventorySlot, x, y, itemObj));

    private int OnItemDropHookCore(int index, int inventorySlot, int x, int y, object? itemObj)
    {
        int verdict = Dispatch(LuaHook.ItemDrop, index, inventorySlot, x, y, itemObj);
        _log.Info(
            $"[Lua/ItemDrop] index={index} slot={inventorySlot} x={x} y={y} " +
            $"itemObj={(itemObj is null ? "null" : "obj")} ⇒ verdict={verdict}");
        return verdict;
    }

    /// <summary>按事件名查钩子元数据。</summary>
    private static bool TryFindHook(string eventName, out LuaHookInfo info)
    {
        foreach (LuaHookInfo candidate in LuaHookTable.All)
        {
            if (candidate.Name.Equals(eventName, StringComparison.Ordinal))
            {
                info = candidate;
                return true;
            }
        }

        info = default;
        return false;
    }
}

/// <summary>
/// ★ 第一百零二轮修 §四-40①：Lua 执行门 —— <see cref="LuaBridgeHost"/> 与
/// <see cref="LuaInterpreter"/> 共享的**同线程可重入**串行锁。
///
/// <para><b>语义</b>：本线程已在门内（<see cref="_depth"/> &gt; 0）⇒ 直接执行（重入）；
/// 否则等 <see cref="_semaphore"/>。重入是**必需**的：脚本在执行中会经
/// <c>murequire</c>/<c>GetUser</c>/<c>BridgeFunctionAttach</c>（Lua 全局）再入宿主，
/// 装载链嵌套 ≥2 实测真实发生 —— 不可重入的锁会当场死锁。</para>
///
/// <para><b>⚠ 同步约束</b>：<see cref="Run{T}"/> 内不得 <c>await</c>（续体可能换线程；
/// 当前全部 Lua 路径都是同步的，与 <see cref="LuaTimeoutGuard"/> 的执行线程中止模型一致）。</para>
///
/// <para><b>为什么门挂在两侧</b>：宿主线程全部从 <see cref="LuaBridgeHost"/> 的
/// On* 三入口进来；而 <see cref="LuaInterpreter"/> 还有宿主直连接口
/// （<c>CallGlobal</c>/<c>LoadModule</c> 等，自检与属性引擎用）。同一扇门 ⇒ 无锁序问题。</para>
/// </summary>
internal sealed class LuaExecutionGate
{
    /// <summary>
    /// ★ R-A02 锁序探针：<b>每次申请 Lua 门</b>（含同线程重入）回调一次。
    /// <para>不变式是 <c>Lua 执行门 → ActionSync</c> 单向 ⇒ 「申请门时当前线程已持有某个会话的
    /// <c>ActionSync</c>」就是违例，会构成「Lua 线程持门等会话锁 ∧ 会话线程持会话锁等门」的 ABBA 环。
    /// 生产为 null ⇒ 零成本；定向双线程台架装上它，把这条锁序钉成可断言的事实而不是只靠静态读码。</para>
    /// </summary>
    internal static Action? EnterProbe;

    private readonly SemaphoreSlim _semaphore = new(1, 1);

    /// <summary>每线程重入深度（0 = 不在门内）。</summary>
    private readonly ThreadLocal<int> _depth = new();

    /// <summary>串行执行 <paramref name="action"/>；同线程重入直接放行。</summary>
    public T Run<T>(Func<T> action)
    {
        EnterProbe?.Invoke();
        if (_depth.Value > 0)
        {
            return action();
        }

        _semaphore.Wait();
        try
        {
            _depth.Value++;
            try
            {
                return action();
            }
            finally
            {
                _depth.Value--;
            }
        }
        finally
        {
            _semaphore.Release();
        }
    }

    /// <summary><see cref="Run{T}"/> 的无返回值版。</summary>
    public void Run(Action action)
    {
        EnterProbe?.Invoke();
        if (_depth.Value > 0)
        {
            action();
            return;
        }

        _semaphore.Wait();
        try
        {
            _depth.Value++;
            try
            {
                action();
            }
            finally
            {
                _depth.Value--;
            }
        }
        finally
        {
            _semaphore.Release();
        }
    }
}

/// <summary>Lua 发出的一个出站包（待引擎投递给客户端）。</summary>
/// <param name="Index">目标玩家索引。</param>
/// <param name="Head">协议主码（官方文档称「cabecera」）。</param>
/// <param name="Payload">
/// 包体字节。
/// SendPacket retains the script payload; GcNoticeSend supplies a complete native 0x0D frame.
/// </param>
internal readonly record struct LuaOutboundPacket(int Index, int Head, byte[] Payload);
