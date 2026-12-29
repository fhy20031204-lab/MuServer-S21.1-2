using System.Runtime.CompilerServices;

namespace MuServer.GameServer;

/// <summary>
/// 对象偏移「本 pass 贡献」账本 —— 让多个重算 pass 往同一对象偏移累加时互不覆盖。
///
/// <para><b>为什么要它</b>：原版 <c>sub_1404018B0</c> 的多条 pass（大师树 <c>sub_1403B4F90</c>、
/// socket <c>sub_14048CAA0</c>、380 <c>sub_1402B7F40</c>）都对同一批对象偏移做 <c>+=</c>。
/// 托管侧重算没有「每轮先由公式赋值再累加」的基值 pass ⇒ 若每个 pass 直接写绝对值，
/// 后跑的 pass 会把先跑的贡献抹掉。本账本按对象记住上一轮各偏移的贡献，
/// 只把 <c>本轮贡献 - 上轮贡献</c> 的差值加进当前值：</para>
/// <code>
/// 当前值（含其它 pass 的贡献） + (本轮贡献 - 上轮贡献) = 其它 pass 贡献 + 本轮贡献
/// </code>
/// <para>贡献归零时差值回退，物品卸下后不会留下残值。</para>
/// </summary>
internal static class ObjectContributionLedger
{
    internal sealed class State
    {
        public Dictionary<int, int> Ints = new();
        public Dictionary<int, float> Floats = new();

        /// <summary>★ 2026-11-02 R186b：字节通道（原版有若干 <c>*(BYTE*)p += v</c> 的格，
        /// 例如套装追加 pass#3 的选项 248..254 落点 1105..1109）。</summary>
        public Dictionary<int, byte> Bytes = new();
    }

    private static readonly ConditionalWeakTable<GameObject, Dictionary<object, State>> States = new();

    /// <param name="pass">pass 身份（每个 pass 一份账，互不覆盖）。</param>
    public static void Apply(
        GameObject go,
        object pass,
        IReadOnlyDictionary<int, int> intContributions,
        IReadOnlyDictionary<int, float> floatContributions)
    {
        ArgumentNullException.ThrowIfNull(go);
        ArgumentNullException.ThrowIfNull(pass);
        Dictionary<object, State> passes = States.GetOrCreateValue(go);
        if (!passes.TryGetValue(pass, out State? state))
        {
            state = new State();
            passes[pass] = state;
        }

        foreach (int offset in Union(state.Ints.Keys, intContributions.Keys))
        {
            int previous = state.Ints.TryGetValue(offset, out int old) ? old : 0;
            int current = intContributions.TryGetValue(offset, out int now) ? now : 0;
            if (previous == current) { continue; }
            if (GameObjectStorage.TryGetI32(go, offset, out int value))
            {
                GameObjectStorage.TrySetI32(go, offset, unchecked(value + (current - previous)));
            }
        }

        foreach (int offset in Union(state.Floats.Keys, floatContributions.Keys))
        {
            float previous = state.Floats.TryGetValue(offset, out float old) ? old : 0f;
            float current = floatContributions.TryGetValue(offset, out float now) ? now : 0f;
            if (previous == current) { continue; }
            if (GameObjectStorage.TryGetF32(go, offset, out float value))
            {
                GameObjectStorage.TrySetF32(go, offset, value + (current - previous));
            }
        }

        state.Ints = new Dictionary<int, int>(intContributions);
        state.Floats = new Dictionary<int, float>(floatContributions);
    }

    private static IEnumerable<int> Union(
        IEnumerable<int> previous, IEnumerable<int> current)
    {
        var seen = new HashSet<int>(previous);
        seen.UnionWith(current);
        return seen;
    }

    /// <summary>
    /// 有序施加 —— 供含乘算/百分比的重算 pass（如卓越选项 <c>sub_14039DED0</c>）使用：
    /// 虚拟值以「当前值 − 本 pass 上轮贡献」为初值，pass 按原版顺序做加法与百分比，
    /// 结束后把虚拟值写回对象，并把「新贡献 = 目标 − 其它 pass 的基值」记账。
    /// 这样百分比在每轮重算后不会复利，也不会抹掉其它 pass。
    /// </summary>
    public static void ApplyOrdered(GameObject go, object pass, Action<VirtualObject> body)
    {
        ArgumentNullException.ThrowIfNull(go);
        ArgumentNullException.ThrowIfNull(pass);
        ArgumentNullException.ThrowIfNull(body);
        Dictionary<object, State> passes = States.GetOrCreateValue(go);
        if (!passes.TryGetValue(pass, out State? state))
        {
            state = new State();
            passes[pass] = state;
        }

        var virtualObject = new VirtualObject(go, state.Ints, state.Floats, state.Bytes);
        body(virtualObject);
        virtualObject.Commit(state);
    }

    /// <summary>有序施加期间的虚拟对象（偏移 → 本 pass 视角的当前值）。</summary>
    internal sealed class VirtualObject
    {
        private readonly GameObject _go;
        private readonly IReadOnlyDictionary<int, int> _previousInts;
        private readonly IReadOnlyDictionary<int, float> _previousFloats;
        private readonly IReadOnlyDictionary<int, byte> _previousBytes;
        private readonly Dictionary<int, int> _ints = new();
        private readonly Dictionary<int, float> _floats = new();
        private readonly Dictionary<int, byte> _bytes = new();

        internal VirtualObject(
            GameObject go, IReadOnlyDictionary<int, int> previousInts, IReadOnlyDictionary<int, float> previousFloats)
            : this(go, previousInts, previousFloats, EmptyBytes)
        {
        }

        internal VirtualObject(
            GameObject go,
            IReadOnlyDictionary<int, int> previousInts,
            IReadOnlyDictionary<int, float> previousFloats,
            IReadOnlyDictionary<int, byte> previousBytes)
        {
            _go = go;
            _previousInts = previousInts;
            _previousFloats = previousFloats;
            _previousBytes = previousBytes;
        }

        private static readonly Dictionary<int, byte> EmptyBytes = new();

        public int GetInt(int offset)
        {
            if (_ints.TryGetValue(offset, out int known)) { return known; }
            int current = GameObjectStorage.TryGetI32(_go, offset, out int value) ? value : 0;
            int previous = _previousInts.TryGetValue(offset, out int old) ? old : 0;
            _ints[offset] = current - previous;
            return _ints[offset];
        }

        public void AddInt(int offset, int value) => _ints[offset] = GetInt(offset) + value;

        /// <summary>原版 <c>x += x * pct / 100</c>（int 截断）。</summary>
        public void AddPercent(int offset, int pct) => AddInt(offset, GetInt(offset) * pct / 100);

        public float GetFloat(int offset)
        {
            if (_floats.TryGetValue(offset, out float known)) { return known; }
            float current = GameObjectStorage.TryGetF32(_go, offset, out float value) ? value : 0f;
            float previous = _previousFloats.TryGetValue(offset, out float old) ? old : 0f;
            _floats[offset] = current - previous;
            return _floats[offset];
        }

        public void AddFloat(int offset, float value) => _floats[offset] = GetFloat(offset) + value;

        /// <summary>字节通道的「本 pass 视角当前值」（<c>当前值 − 上轮本 pass 贡献</c>）。</summary>
        public byte GetByte(int offset)
        {
            if (_bytes.TryGetValue(offset, out byte known)) { return known; }
            byte current = GameObjectStorage.TryGetU8(_go, offset, out byte value) ? value : (byte)0;
            byte previous = _previousBytes.TryGetValue(offset, out byte old) ? old : (byte)0;
            _bytes[offset] = unchecked((byte)(current - previous));
            return _bytes[offset];
        }

        /// <summary>原版 <c>*(BYTE*)p += v</c>（字节加、自然截断）。</summary>
        public void AddByte(int offset, byte value) =>
            _bytes[offset] = unchecked((byte)(GetByte(offset) + value));

        internal void Commit(State state)
        {
            foreach (int offset in Union(state.Ints.Keys, _ints.Keys))
            {
                int previous = state.Ints.TryGetValue(offset, out int old) ? old : 0;
                int current = GameObjectStorage.TryGetI32(_go, offset, out int value) ? value : 0;
                int baseOther = current - previous;
                int target = _ints.TryGetValue(offset, out int known) ? known : baseOther;
                if (target != current) { GameObjectStorage.TrySetI32(_go, offset, target); }
                state.Ints[offset] = target - baseOther;
            }

            foreach (int offset in Union(state.Floats.Keys, _floats.Keys))
            {
                float previous = state.Floats.TryGetValue(offset, out float old) ? old : 0f;
                float current = GameObjectStorage.TryGetF32(_go, offset, out float value) ? value : 0f;
                float baseOther = current - previous;
                float target = _floats.TryGetValue(offset, out float known) ? known : baseOther;
                if (target != current) { GameObjectStorage.TrySetF32(_go, offset, target); }
                state.Floats[offset] = target - baseOther;
            }

            foreach (int offset in Union(state.Bytes.Keys, _bytes.Keys))
            {
                byte previous = state.Bytes.TryGetValue(offset, out byte old) ? old : (byte)0;
                byte current = GameObjectStorage.TryGetU8(_go, offset, out byte value) ? value : (byte)0;
                byte baseOther = unchecked((byte)(current - previous));
                byte target = _bytes.TryGetValue(offset, out byte known) ? known : baseOther;
                if (target != current) { GameObjectStorage.TrySetU8(_go, offset, target); }
                state.Bytes[offset] = unchecked((byte)(target - baseOther));
            }
        }
    }
}
