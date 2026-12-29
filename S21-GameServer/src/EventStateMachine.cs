using System.ComponentModel;

namespace MuServer.GameServer;

/// <summary>
/// 活动状态机的一个状态。
///
/// <para><b>来源</b>：移植自 OpenMU <c>GameLogic/StateMachine.cs</c> + <c>State.cs</c>（MIT License）。
/// 逐字改了命名（<c>State</c> ⇒ <c>EventTransitionState</c>），因为本仓
/// <c>MonsterAiAutomata.cs:109</c> 与 <c>ObjectContributionLedger.cs:20</c> 已有同名 <c>State</c>；
/// <c>Nito.AsyncEx.AsyncLock</c> 换成 <see cref="SemaphoreSlim"/>，不引额外 NuGet 包。</para>
///
/// <para><b>为什么不直接拷原文件</b>：本仓 <c>EventLoop.cs</c> 已有
/// <c>EventLoopTable</c> / <c>EventLoopTask</c> / <c>EventStateStore</c> 三件骨架
/// （定时 + 启停 + 状态存储），注释里定案写了「排星期/时段开门是活动侧（本骨架之外）的活」。
/// ⇒ 活动侧缺的**只是状态迁移**这一层，不是整个调度器。本文件补的就是这一层。</para>
/// </summary>
internal sealed class EventTransitionState : IEquatable<EventTransitionState>
{
    /// <summary>初始化一个状态。</summary>
    /// <param name="name">状态名（唯一，Ordinal）。</param>
    public EventTransitionState(string name)
    {
        Name = name;
    }

    /// <summary>状态名。</summary>
    public string Name { get; }

    /// <summary>
    /// 可迁移到的目标集合。<c>null</c> 或空集合 ⇒ 终态（<see cref="EventStateMachine.Finished"/>）。
    /// </summary>
    public ICollection<EventTransitionState>? PossibleTransitions { get; set; }

    /// <inheritdoc/>
    public bool Equals(EventTransitionState? other) =>
        other is not null && ReferenceEquals(this, other);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as EventTransitionState);

    /// <inheritdoc/>
    public override int GetHashCode() => Name.GetHashCode(StringComparison.Ordinal);

    /// <inheritdoc/>
    public override string ToString() => Name;
}

/// <summary>迁移被拦下时的事件参数（可 <c>Cancel = true</c> 阻止）。</summary>
internal sealed class EventStateChangingArgs : CancelEventArgs
{
    /// <summary>初始化。</summary>
    public EventStateChangingArgs(EventTransitionState nextState)
    {
        NextState = nextState;
    }

    /// <summary>目标状态。</summary>
    public EventTransitionState NextState { get; }
}

/// <summary>迁移完成后的事件参数。</summary>
internal sealed class EventStateChangedArgs : EventArgs
{
    /// <summary>初始化。</summary>
    public EventStateChangedArgs(EventTransitionState previous, EventTransitionState current)
    {
        PreviousState = previous;
        CurrentState = current;
    }

    /// <summary>迁移前状态。</summary>
    public EventTransitionState PreviousState { get; }

    /// <summary>迁移后状态。</summary>
    public EventTransitionState CurrentState { get; }
}

/// <summary>
/// 单写者状态机：所有迁移串行化，且支持「先做副作用、成功才提交」。
///
/// <para><b>用法</b>（活动控制器）：</para>
/// <code>
/// await using var ctx = await machine.TryBeginAdvanceToAsync(runningState);
/// if (!ctx.Allowed) return;              // 非法迁移或前置门拦下
/// var ok = await ConsumeEntryTicketAsync();   // 可能失败的副作用
/// if (!ok) return;                       // 不 DisposeAsync ⇒ 状态不提交
/// await ctx.DisposeAsync();              // 提交：CurrentState 切换 + 触发 StateChanged
/// </code>
///
/// <para>⚠ 单写者语义：本机同一时刻只允许一个迁移进行中；跨 GS 的多写者不在此列
/// （那是租约/DS 侧的事）。</para>
/// </summary>
internal sealed class EventStateMachine
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly EventStateChangingArgs _cachedChangingArgs;

    /// <summary>初始化。</summary>
    public EventStateMachine(EventTransitionState initialState)
    {
        CurrentState = initialState;
        _cachedChangingArgs = new EventStateChangingArgs(initialState);
    }

    /// <summary>迁移前触发；把 <c>Cancel</c> 置 true 可拦下本次迁移。</summary>
    public event Func<EventStateChangingArgs, ValueTask>? StateChanging;

    /// <summary>迁移完成后触发。</summary>
    public event Func<EventStateChangedArgs, ValueTask>? StateChanged;

    /// <summary>当前状态。</summary>
    public EventTransitionState CurrentState { get; private set; }

    /// <summary>是否终态（无可迁移目标）。</summary>
    public bool Finished => CurrentState.PossibleTransitions is null or { Count: 0 };

    /// <summary>尝试迁移到 <paramref name="nextState"/>。</summary>
    /// <returns>迁移是否发生。</returns>
    public async ValueTask<bool> TryAdvanceToAsync(EventTransitionState nextState)
    {
        if (CurrentState.PossibleTransitions is null)
        {
            return false;
        }

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var transitions = CurrentState.PossibleTransitions;
            if (transitions is null || !transitions.Contains(nextState))
            {
                return false;
            }

            if (!await RaiseChangingAsync(nextState).ConfigureAwait(false))
            {
                return false;
            }

            var previous = CurrentState;
            CurrentState = nextState;
            await RaiseChangedAsync(previous, nextState).ConfigureAwait(false);
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 开启一次事务式迁移：<b>持锁</b>直到 <see cref="EventChangeContext.DisposeAsync"/>。
    /// 不调用 <c>DisposeAsync</c> ⇒ 状态不提交。
    /// </summary>
    public async ValueTask<EventChangeContext> TryBeginAdvanceToAsync(EventTransitionState nextState)
    {
        await _gate.WaitAsync().ConfigureAwait(false);

        var allowed = CurrentState.PossibleTransitions?.Contains(nextState) == true
                      && await RaiseChangingAsync(nextState).ConfigureAwait(false);

        return new EventChangeContext(_gate, async () =>
        {
            var previous = CurrentState;
            CurrentState = nextState;
            await RaiseChangedAsync(previous, nextState).ConfigureAwait(false);
        }, allowed);
    }

    private async ValueTask<bool> RaiseChangingAsync(EventTransitionState nextState)
    {
        var handler = StateChanging;
        if (handler is null)
        {
            return true;
        }

        var args = new EventStateChangingArgs(nextState);
        foreach (Func<EventStateChangingArgs, ValueTask> d in handler.GetInvocationList())
        {
            await d(args).ConfigureAwait(false);
            if (args.Cancel)
            {
                return false;
            }
        }

        return true;
    }

    private async ValueTask RaiseChangedAsync(EventTransitionState previous, EventTransitionState current)
    {
        var handler = StateChanged;
        if (handler is null)
        {
            return;
        }

        var args = new EventStateChangedArgs(previous, current);
        foreach (Func<EventStateChangedArgs, ValueTask> d in handler.GetInvocationList())
        {
            await d(args).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 事务式迁移的上下文。持锁 → 调 <see cref="DisposeAsync"/> 才提交并放锁。
    /// </summary>
    internal sealed class EventChangeContext : IAsyncDisposable
    {
        private readonly SemaphoreSlim _gate;
        private readonly Func<ValueTask> _commit;
        private bool _disposed;

        internal EventChangeContext(SemaphoreSlim gate, Func<ValueTask> commit, bool allowed)
        {
            _gate = gate;
            _commit = commit;
            Allowed = allowed;
        }

        /// <summary>本次迁移是否被允许（非法目标或前置门拦下时为 false）。</summary>
        public bool Allowed { get; }

        /// <summary>提交（仅 <see cref="Allowed"/> 为 true 时生效）并释放锁。</summary>
        public async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            try
            {
                if (Allowed)
                {
                    await _commit().ConfigureAwait(false);
                }
            }
            finally
            {
                _gate.Release();
            }
        }
    }
}