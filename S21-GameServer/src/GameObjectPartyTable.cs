namespace MuServer.GameServer;

/// <summary>
/// ★ <b>队伍管理器</b> —— 原版全局 <c>dword_146DA3340</c>（<c>140</c> 字节/队伍）。
///
/// <para><b>一手证据</b>（三个 Lua 全局的实现链，shard_002/011/019 直取）：</para>
/// <code>
/// IsParty(obj)          = sub_14003E730 → sub_1404E6E90 → sub_140268570:
///     return n0x658F &lt;= 0x658F &amp;&amp; *(int*)(140LL*n0x658F + base) &gt;= 1;
/// GetMemberIndex(obj,n) = sub_14003E750 → sub_1404E6960 → sub_1402684D0:
///     if (n0x658F &gt; 0x658F || *(int*)(140*n0x658F + base) &lt; 1 || n4 &gt; 4) return 0xFFFFFFFF;  // -1
///     v = *(u32*)(base + 4*(n4 + 35*n0x658F) + 4);
///     if (v &lt; 0 || v &gt;= 26000) return 4294967294;    // -2
///     return v;
/// GetPKPartyPenalty(obj) = sub_14003E770: return byte_146DA3375[140 * obj.PartyNumber];
/// </code>
///
/// <para><b>结构</b>：每队伍 140 字节；<c>+0</c> = 成员数/有效标志（<c>&gt;= 1</c> 即存在）；
/// <c>+4</c> 起 = 成员对象索引数组（每项 4B，槽 <c>0..4</c> 有效 —— 官方文档「最大组队人数 5 人」吻合）。</para>
///
/// <para><b>★ 文档↔二进制冲突（已登记，以二进制为准）</b>：官方文档写「槽位为空返回 <c>-1</c>」，
/// 二进制实际是 <c>-2</c>（<c>0xFFFFFFFE</c>）；<c>-1</c> 是<b>门失败</b>（索引越界/无队伍/槽号 &gt; 4）。</para>
///
/// <para><b>⚠ 已登记分叉（表未装载时）</b>：本表由队伍生命周期（PartyCreate/PartyAddMember…）驱动，
/// 队伍系统未建 ⇒ 未装载时 <c>IsParty</code> 恒 <c>false</c>、<c>GetMemberIndex</c> 恒 <c>-1</c>；
/// PK 惩罚表（<c>byte_146DA3375</c>，140 步长的另一张静态表）未装载时恒 <c>0</c>。
/// ⚠ 原版 <c>GetPKPartyPenalty</c> 对 <c>PartyNumber</c> <b>无界</b>（<c>-1</c> 会读表前 140 字节）；
/// 托管侧加界防崩并登记。</para>
/// </summary>
internal static class GameObjectPartyTable
{
    /// <summary>每队伍字节数 —— 二进制 <c>140 * partyNumber</c>。</summary>
    public const int EntrySize = 140;

    /// <summary>成员数字段偏移（i32）—— <c>&gt;= 1</c> 即队伍存在。</summary>
    public const int MemberCountOffset = 0;

    /// <summary>成员数组起始偏移。</summary>
    public const int MemberBaseOffset = 4;

    /// <summary>成员数组步长（个/队）—— 二进制寻址 <c>4*(n + 35*party)</c>。</summary>
    public const int MembersPerParty = 35;

    /// <summary>成员槽上限（含）—— 二进制 <c>n4 &gt; 4 ⇒ -1</c>；官方文档「最大 5 人」。</summary>
    public const int MaxMemberSlot = 4;

    /// <summary>队伍号上限（含）—— 复用对象表上界 <c>0x658F</c>。</summary>
    public const int MaxPartyNumber = GameObjectProperties.SlotMaxIndex;

    /// <summary>成员索引上限（不含）—— 二进制 <c>&gt;= 26000 ⇒ -2</c>。</summary>
    public const int MemberIndexMax = 26000;

    /// <summary>门失败返回值 —— 二进制 <c>0xFFFFFFFF</c>。</summary>
    public const int GateFailed = -1;

    /// <summary>成员槽空/非法返回值 —— 二进制 <c>0xFFFFFFFE</c>（★ 文档写 -1 是错的）。</summary>
    public const int SlotEmpty = -2;

    private sealed record PartyEntry(int MemberCount, int[] Slots);

    // An immutable entry identity also detects leave/rejoin and party-number reuse.
    internal sealed record RewardSnapshot(int Number, object Identity, int[] Members);

    internal static RewardSnapshot? CaptureRewardSnapshot(int partyNumber)
    {
        lock (Sync)
        {
            return Parties.TryGetValue(partyNumber, out PartyEntry? entry)
                ? new(partyNumber, entry, entry.Slots.Take(MaxMemberSlot + 1)
                    .Where(i => i >= 0 && i < MemberIndexMax).Distinct().ToArray()) : null;
        }
    }

    internal static bool IsCurrentRewardSnapshot(RewardSnapshot snapshot)
    {
        lock (Sync)
        {
            return Parties.TryGetValue(snapshot.Number, out PartyEntry? entry)
                && ReferenceEquals(entry, snapshot.Identity);
        }
    }

    private static readonly Dictionary<int, PartyEntry> Parties = new();
    private static readonly object Sync = new();

    /// <summary>PK 惩罚表（<c>byte_146DA3375</c>；队伍号 → 字节）。</summary>
    private static readonly Dictionary<int, byte> PkPenalties = new();

    /// <summary>是否有任何队伍登记（观测/自检用）。</summary>
    public static bool HasParties { get { lock (Sync) { return Parties.Count > 0; } } }

    /// <summary>已登记队伍数。</summary>
    public static int Count { get { lock (Sync) { return Parties.Count; } } }

    /// <summary>
    /// 登记一支队伍 —— <b>注入点</b>（队伍生命周期未建）。
    /// <para>⚠ <b>成员数显式存 <c>members.Length</c></b>（第一版曾把补齐 35 槽后的数组长度当计数，
    /// 导致每支队伍恒「35 人」—— 变异检查抓出来的模型缺陷）。二进制的 <c>+0 &gt;= 1</c> 判据
    /// 无法区分「计数」与「有效标志」，此选择已登记。</para>
    /// </summary>
    public static void SetParty(int partyNumber, int[] members)
    {
        int[] slots = new int[MembersPerParty];
        for (int i = 0; i < MembersPerParty; i++)
        {
            slots[i] = -1;   // 空成员槽（< 0 ⇒ GetMemberIndex 判 -2）
        }

        for (int i = 0; i < members.Length && i < MembersPerParty; i++)
        {
            slots[i] = members[i];
        }

        lock (Sync) { Parties[partyNumber] = new PartyEntry(Math.Min(members.Length, MaxMemberSlot + 1), slots); }
    }

    /// <summary>移除一支队伍。</summary>
    public static bool RemoveParty(int partyNumber) { lock (Sync) { return Parties.Remove(partyNumber); } }

    /// <summary>清空（自检复位用）。</summary>
    public static void Clear()
    {
        lock (Sync)
        {
            Parties.Clear();
            PkPenalties.Clear();
        }
    }

    /// <summary>创建由 leader 占槽 0 的新 party，选择最低可用 ID，与原版固定 party 表相符。</summary>
    public static bool TryCreate(int leader, out int partyNumber)
    {
        lock (Sync)
        {
            for (int candidate = 0; candidate <= MaxPartyNumber; candidate++)
            {
                if (Parties.ContainsKey(candidate)) { continue; }
                var slots = Enumerable.Repeat(-1, MembersPerParty).ToArray();
                slots[0] = leader;
                Parties[candidate] = new PartyEntry(1, slots);
                partyNumber = candidate;
                return true;
            }
        }
        partyNumber = GateFailed;
        return false;
    }

    /// <summary>把有效会话追加到首个空队员槽；拒绝重复成员或达到原版 5 人上限。</summary>
    public static bool TryAddMember(int partyNumber, int member)
    {
        if (member < 0 || member >= MemberIndexMax) { return false; }
        lock (Sync)
        {
            if (!Parties.TryGetValue(partyNumber, out PartyEntry? current) || current.MemberCount >= MaxMemberSlot + 1
                || current.Slots.Take(MaxMemberSlot + 1).Contains(member)) { return false; }
            int[] slots = (int[])current.Slots.Clone();
            int at = Array.FindIndex(slots, 0, MaxMemberSlot + 1, value => value < 0);
            if (at < 0) { return false; }
            slots[at] = member;
            Parties[partyNumber] = new PartyEntry(current.MemberCount + 1, slots);
            return true;
        }
    }

    /// <summary>移除成员并压紧队员槽；为空时删除 party。</summary>
    public static bool TryRemoveMember(int partyNumber, int member)
    {
        lock (Sync)
        {
            if (!Parties.TryGetValue(partyNumber, out PartyEntry? current)) { return false; }
            int[] active = current.Slots.Take(MaxMemberSlot + 1).Where(value => value >= 0).ToArray();
            int removeAt = Array.IndexOf(active, member);
            if (removeAt < 0) { return false; }
            int[] remaining = active.Where((_, at) => at != removeAt).ToArray();
            if (remaining.Length == 0) { Parties.Remove(partyNumber); }
            else
            {
                int[] slots = Enumerable.Repeat(-1, MembersPerParty).ToArray();
                remaining.CopyTo(slots, 0);
                Parties[partyNumber] = new PartyEntry(remaining.Length, slots);
            }
            return true;
        }
    }

    /// <summary>会话关闭/槽回收时按成员号清理 roster，并返回原 party ID。</summary>
    public static bool TryRemoveMemberFromAnyParty(int member, out int partyNumber)
    {
        lock (Sync)
        {
            foreach (var (candidate, entry) in Parties.ToArray())
            {
                if (!entry.Slots.Take(MaxMemberSlot + 1).Contains(member)) { continue; }
                partyNumber = candidate;
                return TryRemoveMember(candidate, member);
            }
        }
        partyNumber = GateFailed;
        return false;
    }

    /// <summary>设置 PK 惩罚字节 —— 注入点。</summary>
    public static void SetPkPenalty(int partyNumber, byte penalty) { lock (Sync) { PkPenalties[partyNumber] = penalty; } }

    /// <summary>
    /// ★ <c>IsParty</c> 的核心判据 —— 复刻 <c>sub_140268570</c>。
    /// <para>★ 计数门是 <c>&gt;= 1</c>（原版 <c>*(int*)(140*party + base) &gt;= 1</c>）。</para>
    /// </summary>
    public static bool IsParty(int partyNumber)
    {
        lock (Sync) { return partyNumber >= 0 && partyNumber <= MaxPartyNumber && MemberCountOf(partyNumber) >= 1; }
    }

    /// <summary>
    /// ★ <c>GetMemberIndex</c> 的核心判据 —— 复刻 <c>sub_1402684D0</c>。
    ///
    /// <para>返回成员对象索引；门失败（无队伍/槽号 <c>&gt; 4</c>）⇒ <see cref="GateFailed"/>（-1）；
    /// 槽空/成员索引非法（<c>&lt; 0</c> 或 <c>&gt;= 26000</c>）⇒ <see cref="SlotEmpty"/>（-2）。
    /// ★ 官方文档写「空槽返回 -1」与二进制冲突 —— <b>以二进制为准</b>。</para>
    /// </summary>
    public static int GetMemberIndex(int partyNumber, int slot)
    {
        lock (Sync)
        {
            if (partyNumber < 0 || partyNumber > MaxPartyNumber
                || MemberCountOf(partyNumber) < 1 || slot < 0 || slot > MaxMemberSlot)
            {
                return GateFailed;
            }

            int member = Parties[partyNumber].Slots[slot];
            if (member < 0 || member >= MemberIndexMax)
            {
                return SlotEmpty;
            }
            return member;
        }
    }

    /// <summary>当前 party roster 的有序成员快照；槽序与原版 sub_1404E6960 的 0..4 顺序一致。</summary>
    public static int[] GetMembers(int partyNumber)
    {
        lock (Sync)
        {
            if (partyNumber < 0 || partyNumber > MaxPartyNumber
                || !Parties.TryGetValue(partyNumber, out PartyEntry? entry)
                || entry.MemberCount < 1) { return []; }

            return entry.Slots.Take(MaxMemberSlot + 1)
                .Where(member => member >= 0 && member < MemberIndexMax)
                .ToArray();
        }
    }

    /// <summary>
    /// ★ <c>GetPKPartyPenalty</c> 的核心判据 —— 复刻 <c>sub_14003E770</c> 的
    /// <c>byte_146DA3375[140 * partyNumber]</c>。
    ///
    /// <para>⚠ 原版无界（负队伍号会读表外内存）；托管侧加界，越界返 0 并登记。</para>
    /// </summary>
    public static int GetPkPartyPenalty(int partyNumber)
    {
        lock (Sync)
        {
            return partyNumber >= 0 && partyNumber <= MaxPartyNumber && PkPenalties.TryGetValue(partyNumber, out byte penalty)
                ? penalty : 0;
        }
    }

    /// <summary>读成员数字段（<c>+0</c>）—— 注入语义：<see cref="PartyEntry.MemberCount"/>（见 <see cref="SetParty"/>）。</summary>
    private static int MemberCountOf(int partyNumber)
        => Parties.TryGetValue(partyNumber, out PartyEntry? entry) ? entry.MemberCount : 0;
}
