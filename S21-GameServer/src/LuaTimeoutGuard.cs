using System.Diagnostics;
using MoonSharp.Interpreter;
using MoonSharp.Interpreter.Debugging;

namespace MuServer.GameServer;

/// <summary>
/// ★ <b>Lua 脚本执行超时保护</b> —— 复刻原版的 <c>lua_sethook</c> 计数钩子。
///
/// <para><b>一手依据（2026-09-19 三次取证，全库伪码扫描）</b></para>
///
/// <para>钩子函数 <c>sub_14005D3E0</c>（shard_003）：</para>
/// <code>
/// __int64 sub_14005D3E0(lua_State *L) {
///   n = GetTickCount() - HIDWORD(qword_144C624A0);      // 距上次快照的毫秒数
///   if ((unsigned)n > ::n3000)                          // 阈值是**全局变量**
///     return luaL_error(L, "Script execution timed out (Infinite loop detected)");
///   return n;
/// }
/// </code>
///
/// <para><b>调用点统计（137 处 <c>lua_sethook</c>）</b>：</para>
/// <list type="bullet">
/// <item><b>38 处「安装」</b>，形态完全统一：
/// <c>快照 GetTickCount() → 写阈值 → lua_sethook(L, sub_14005D3E0, 8, 1000) → 跑脚本 → lua_sethook(L, 0, 0, 0)</c></item>
/// <item><b>99 处「卸载」</b>（<c>0, 0, 0</c>）。</item>
/// <item><b>mask = 8</b>（<c>LUA_MASKCOUNT</c>）· <b>count = 1000</b> —— <b>38/38 完全一致</b>。</item>
/// <item><b>阈值 = 3000 ms</b> 见于 <b>37/38</b> 处；唯一的 <b>10000 ms</b> 是
/// <c>sub_14005C9D0</c>，即<b>脚本装载/编译</b>路径（它调 <c>sub_14002ACF0</c> 载 chunk）——
/// 编译大文件需要更长预算，故与运行期分开。</item>
/// <item>38/38 处都在安装前<b>立即快照</b> <c>GetTickCount()</c>（<c>HIDWORD(qword_144C624A0)</c>
/// 或经单例指针 <c>*(a1+148)</c>——两者是同一块内存：
/// <c>sub_14002CB90</c> 返回 <c>&amp;unk_144C62410</c>，而 lua_State 在 <c>+16</c>、
/// 快照在 <c>+148</c>、阈值在 <c>+152</c>，正好对上全局 <c>qword_144C62420/A0/A8</c>）。</item>
/// </list>
///
/// <para><b>★ MoonSharp 侧的等价机制（实测得出，不是推测）</b></para>
/// <list type="number">
/// <item><c>Script.AttachDebugger(IDebugger)</c> 是唯一的逐指令回调入口；
/// <c>IDebugger.GetAction(ip, sourceref)</c> 被调用。</item>
/// <item>★ <b>返回 <c>ActionType.Run</c> 会让回调只被调用一次</b>
/// （实测：1000 次迭代的有界循环 ⇒ <b>1</b> 次回调）⇒ <b>它不是一个钩子</b>。
/// 必须返回 <c>ActionType.StepIn</c> 才得到逐指令回调
/// （同实验 ⇒ <b>3005</b> 次；30 万次迭代 ⇒ 1,800,009 次）。</item>
/// <item>从 <c>GetAction</c> 里<b>抛异常可以中止执行</b>
/// （实测：<c>while true do end</c> 在 127 ms 内被中止，异常正常传播；
/// 中止后<b>同一个 <c>Script</c> 仍可复用</b>，后续调用返回正确结果）。</item>
/// </list>
///
/// <para><b>⚠ 已登记的两处偏差</b></para>
/// <list type="number">
/// <item><b>pcall 抓不住超时</b> —— 原版走 <c>luaL_error</c>，是 Lua 层错误，
/// 脚本可以用 <c>pcall</c> 捕获并吞掉；本实现的异常从回调抛出，<b>实测无法被 <c>pcall</c> 捕获</b>
/// （实测：<c>pcall(function() while true do end end)</c> 仍抛出）。
/// <b>判定为有意保留</b>：一个跑飞的脚本不该有能力压制自己的杀手锏。</item>
/// <item><b>开销</b> —— <c>StepIn</c> 是逐<b>指令</b>回调，比原版「每 1000 条指令」密 1000 倍。
/// 实测基准（30 万次迭代的 <c>for</c> 循环）：无调试器 <b>62 ms</b> → 挂调试器 <b>330 ms</b>
/// = <b>5.3×</b>。这是 MoonSharp 里换取「可抢占」的唯一代价
/// （它的 <c>DebuggerAction</c> 没有步数参数，无法做 count 语义）。
/// 缓解：本类把<b>时钟读取</b>按 <see cref="ClockCheckEvery"/> 摊薄（对齐原版 count=1000），
/// 且只在脚本执行期间付出（空闲零成本）。</item>
/// <item><b>嵌套语义</b> —— 原版的阈值/快照是<b>单槽全局</b>（<c>n3000</c> +
/// <c>HIDWORD(qword_144C624A0)</c>）。而 <c>murequire</c> 是<b>可被 Lua 调用的宿主函数</b>，
/// 会在一个已受保护的调用内部再开一层（实测装载期真实发生）⇒ 原版会被内层覆盖、
/// 内层退出时又 <c>lua_sethook(L,0,0,0)</c> 把外层一并卸掉，<b>外层失去保护</b>。
/// 本实现改用<b>调用栈</b>，逐层比较、任一层超预算即中止（取最紧那层）。
/// 这是<b>修正</b>而非偏差。</item>
/// </list>
///
/// <para><b>时钟</b>：用 <see cref="Environment.TickCount64"/>（单调毫秒）。
/// 原版是 32 位 <c>GetTickCount()</c>，49.7 天回绕——本实现用 64 位天然免疫回绕，
/// 这是<b>改进</b>而非偏差（比较的是差值，语义等价）。</para>
/// </summary>
internal sealed class LuaTimeoutGuard : IDebugger
{
    /// <summary>运行期默认阈值 —— 原版 37/38 个安装点用的值。</summary>
    public const int DefaultTimeoutMs = 3000;

    /// <summary>脚本装载/编译阈值 —— 原版唯一那个 10000 的安装点（<c>sub_14005C9D0</c>）。</summary>
    public const int LoadTimeoutMs = 10000;

    /// <summary>时钟读取的摊薄间隔 —— 对齐原版 <c>lua_sethook</c> 的 <c>count=1000</c>。</summary>
    public const int ClockCheckEvery = 1000;

    /// <summary>恒为 <c>StepIn</c> 的动作（★ 不能返回 <c>Run</c>，那会让回调只触发一次）。</summary>
    private static readonly DebuggerAction StepInAction = MakeStepIn();

    private Func<long> _clockMs;

    /// <summary>
    /// ★ 仅供自检：换掉时钟以做<b>确定性</b>边界测试（真时钟测不出「恰好等于阈值」）。
    /// 生产路径从不调用。
    /// </summary>
    internal void UseClockForTest(Func<long> clockMs)
    {
        _clockMs = clockMs;
    }

    /// <summary>是否启用保护。<c>false</c> 时回调仍会触发，但只做计数、不查时钟。</summary>
    private bool _enabled = true;

    // ---- ★ 调用栈 ----
    // 为什么是「栈」而不是单个字段：Murequire 是**可被 Lua 调用的宿主函数**，
    // 所以它会在一个已受保护的 script.Call 内部再开一层（实测：ScriptMain.lua
    // 在装载期又调了 3 次 murequire ⇒ 深度 2 真实发生）。
    // 单槽状态会被内层覆盖、内层 End 后又把外层解除武装 ⇒ 外层失去保护。
    // 原版同样是单槽（`n3000` 是全局），故它也有这个缺陷；本实现按栈修掉。
    private const int InitialDepth = 4;
    private long[] _starts = new long[InitialDepth];
    private int[] _timeouts = new int[InitialDepth];
    private string[] _whats = new string[InitialDepth];
    private int _depth;

    /// <summary>当前嵌套深度（1 = 最外层）。</summary>
    public int Depth => _depth;

    /// <summary>历史最大嵌套深度（供自检确认栈真的被用到）。</summary>
    public int MaxDepth { get; private set; }

    private int _countdown;

    // ---- 统计 ----
    private long _hookCalls;
    private long _clockReads;
    private long _timeoutCount;
    private long _invocations;
    private string? _lastTimeout;

    internal LuaTimeoutGuard(Func<long>? clockMs = null)
    {
        _clockMs = clockMs ?? DefaultClock;
    }

    private static long DefaultClock() => Environment.TickCount64;

    private static DebuggerAction MakeStepIn()
    {
        var action = new DebuggerAction();
        action.Action = DebuggerAction.ActionType.StepIn;
        return action;
    }

    /// <summary>是否启用超时保护（关掉后只计数、不抛）。</summary>
    public bool Enabled
    {
        get => _enabled;
        set => _enabled = value;
    }

    /// <summary>回调总次数（逐指令，供自检与性能观测）。</summary>
    public long HookCalls => _hookCalls;

    /// <summary>实际读时钟的次数（应约等于 <see cref="HookCalls"/> / <see cref="ClockCheckEvery"/>）。</summary>
    public long ClockReads => _clockReads;

    /// <summary>触发超时的次数。</summary>
    public long Timeouts => _timeoutCount;

    /// <summary>被保护的调用次数（<see cref="Begin"/> 的次数）。</summary>
    public long Invocations => _invocations;

    /// <summary>最近一次超时的描述（含耗时与阈值），无则 <c>null</c>。</summary>
    public string? LastTimeout => _lastTimeout;

    /// <summary>
    /// 开始一次受保护的调用。此后到 <see cref="End"/> 之间，脚本累计执行超过
    /// <paramref name="timeoutMs"/> 毫秒即抛 <see cref="LuaScriptTimeoutException"/>。
    ///
    /// <para>★ <b>可嵌套</b>：每一层各自计时、各自设阈值，<b>任一层超时即中止</b>
    /// （取最紧的那一层）。这样内层调用无法把外层的预算「续命」。</para>
    /// </summary>
    /// <param name="timeoutMs">阈值（毫秒）。</param>
    /// <param name="what">被保护对象的描述（用于报错定位），如钩子全名或脚本路径。</param>
    public void Begin(int timeoutMs, string what)
    {
        if (_depth == _starts.Length)
        {
            int grown = _starts.Length * 2;
            Array.Resize(ref _starts, grown);
            Array.Resize(ref _timeouts, grown);
            Array.Resize(ref _whats, grown);
        }

        _starts[_depth] = _clockMs();
        _timeouts[_depth] = timeoutMs;
        _whats[_depth] = what;
        _depth++;
        if (_depth > MaxDepth)
        {
            MaxDepth = _depth;
        }

        _countdown = ClockCheckEvery;
        _invocations++;
    }

    /// <summary>结束受保护的调用（无论成败都要调 —— 用 <c>finally</c>）。</summary>
    public void End()
    {
        if (_depth > 0)
        {
            _depth--;
        }
    }

    /// <summary>清空统计（自检用）。</summary>
    internal void ResetCounters()
    {
        _hookCalls = 0;
        _clockReads = 0;
        _timeoutCount = 0;
        _invocations = 0;
        _lastTimeout = null;
    }

    // ================================================================
    //  IDebugger —— 只有 GetAction 有实质逻辑，其余是接口要求的空实现
    // ================================================================

    /// <summary>
    /// ★ <b>逐指令回调</b>。逻辑对齐原版 <c>sub_14005D3E0</c>：
    /// <c>elapsed = now - start; if (elapsed &gt; threshold) → 超时</c>。
    /// 时钟读取按 <see cref="ClockCheckEvery"/> 摊薄（原版靠 count 钩子天然摊薄）；
    /// 嵌套时逐层比较，取最先超预算的那层。
    /// </summary>
    public DebuggerAction GetAction(int ip, SourceRef sourceref)
    {
        _hookCalls++;

        if (_depth > 0 && --_countdown <= 0)
        {
            _countdown = ClockCheckEvery;
            if (_enabled)
            {
                _clockReads++;
                long now = _clockMs();
                for (int level = 0; level < _depth; level++)
                {
                    long elapsed = now - _starts[level];
                    if (elapsed > _timeouts[level])
                    {
                        string what = _whats[level];
                        int limit = _timeouts[level];
                        // ★ 先清栈再抛 —— 异常穿过 MoonSharp 时若还有回调，不该重复抛。
                        _depth = 0;
                        _timeoutCount++;
                        _lastTimeout = $"'{what}' ran {elapsed} ms > {limit} ms";
                        throw new LuaScriptTimeoutException(limit, elapsed, what);
                    }
                }
            }
        }

        return StepInAction;
    }

    public DebuggerCaps GetDebuggerCaps() => DebuggerCaps.CanDebugSourceCode;

    public bool IsPauseRequested() => false;

    /// <summary>不接管运行时异常（返回 false ⇒ MoonSharp 按自己的路径传播）。</summary>
    public bool SignalRuntimeException(ScriptRuntimeException ex) => false;

    public void SetDebugService(DebugService debugService)
    {
    }

    public void SetSourceCode(SourceCode sourceCode)
    {
    }

    public void SetByteCode(string[] byteCode)
    {
    }

    public void SignalExecutionEnded()
    {
    }

    public void Update(WatchType watchType, IEnumerable<WatchItem> items)
    {
    }

    public List<DynamicExpression> GetWatchItems() => [];

    public void RefreshBreakpoints(IEnumerable<SourceRef> refs)
    {
    }
}

/// <summary>
/// ★ Lua 脚本超时异常 —— 消息<b>逐字复刻原版</b>字符串
/// （<c>0x140558760</c>：<c>Script execution timed out (Infinite loop detected)</c>）。
///
/// <para>单独建类型（而不是复用 <see cref="TimeoutException"/>）的理由：
/// 调用方需要把「脚本跑飞」与「脚本写错」分开记账 ——
/// 原版那条串本身就是 <c>luaL_error</c> 的错误消息，会走
/// <c>[Lua Error] Error executing script: %s</c> 的日志路径。</para>
/// </summary>
internal sealed class LuaScriptTimeoutException : Exception
{
    /// <summary>原版错误串（一手：二进制字符串表 <c>0x140558760</c>）。</summary>
    public const string OriginalMessage = "Script execution timed out (Infinite loop detected)";

    public LuaScriptTimeoutException(int timeoutMs, long elapsedMs, string what)
        : base(OriginalMessage)
    {
        TimeoutMs = timeoutMs;
        ElapsedMs = elapsedMs;
        What = what;
    }

    /// <summary>配置的阈值（毫秒）。</summary>
    public int TimeoutMs { get; }

    /// <summary>实际累计执行时间（毫秒）。</summary>
    public long ElapsedMs { get; }

    /// <summary>被中止的对象（钩子全名 / 脚本路径）。</summary>
    public string What { get; }
}
