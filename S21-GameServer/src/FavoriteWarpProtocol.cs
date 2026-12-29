namespace MuServer.GameServer;

/// <summary>
/// ★ <b>CG 内码 <c>0x59</c> / 子码 <c>04</c> —— 收藏传送点列表</b>（CGFavoriteWarpListRecv，
/// 实现体 <c>sub_1403041C0</c>，90 行；底稿 <c>build/gs-gap-20261030/0x1403041C0.txt</c>）。
///
/// <para><b>实现体语义（逐条）</b>：</para>
/// <code>
/// obj = 对象表[index];  if ( obj+24 != 3 ) return;
/// list = *(QWORD*)(obj + 4352);          // 5 槽 × 4B 的收藏表；空指针 ⇒ 打 [FavoriteWarpList] 错误串后返回
/// count = *(u32*)(pkt + 4);
/// if ( count > 5 ) { 打 Exeded MAx Limit ; 返回; }        // ★ 超限是「整包不落」
/// 5 槽全填 -1;
/// for ( i = 0; i &lt; count; i++ )
/// {
///   gate = *(u16*)(pkt + 4*i + 10);
///   if ( gate &gt;= 0x64 || dword_14433BBF8[18*gate] &gt; 0x63 ) { 打 Gate Not Have Info ; continue; }
///   warp = *(u16*)(pkt + 4*i + 8);
///   // 去重：5 槽里任一项 gate 相同 **或** warp 相同 ⇒ 跳过；都没有 ⇒ 写进**第 i 槽**
///   ...
/// }
/// sub_140304520(obj);                    // 回程：DS 保存帧（见下）
/// </code>
///
/// <para><b>★ 表归属订正（2026-10-30）</b>：判据里那个 `dword_14433BBF8[18*n]` 是 <b>Move.txt 表的记录基址</b>
/// （72 B = 18 dword/行，`Index` 字段在 +0），而 `TeleportTables` 的注释原先把同一张表记成
/// `dword_14433BC34`（那是**行内 +60 的 Gate 字段**，不是表基址）。证据：装载器 <c>sub_1403E2C90</c>
/// 第 77-82 行以 <c>9*Index</c> 为步长从<b>基址</c>整行写 18 个 dword；而 <c>0x1403E2F20</c>/<c>0x1404214C0</c>
/// 同时读 `dword_14433BBF8[18*n]`（行.Index，界 ≤ 0x63）与 `dword_14433BC34[18*n]`（行.Gate，界 ≤ 0x3E7）
/// ⇒ 两个名字是**同一条记录的两个字段**，相差 60 B。
/// <para>⇒ 「传送点号」= <b>Move 表行号</b>（0..99），不是 Gate 表号；「有信息」= 行.Index ≤ 0x63 ——
/// 而装载器只往 <c>[Index]</c> 槽写且拒 <c>Index ≥ 0x64</c>，未装行是零像 ⇒ 这条判据在 <c>row &lt; 0x64</c> 时恒真。
/// 本仓照此推导实现（<see cref="IsWarpRowValid"/>），不假装比原生多一道。</para></para>
///
/// <para><b>本仓接到哪</b>：请求侧（计数、逐条取 (warp, gate)、范围/去重/落槽）全接；回程
/// <c>sub_140304520</c> 是 DEVS 形态的 <b>DS 保存帧</b>（栈上 56B 布局未拆）⇒ 到这里停，只计数、不发。</para>
/// </summary>
internal static class FavoriteWarpProtocol
{
    /// <summary>子码：收藏传送点列表（<c>sub_1403041C0</c>）。</summary>
    public const byte SubFavoriteWarpList = 0x04;

    /// <summary>列表容量（一手：5 槽 × 4B，清空时写 5 个 −1）。</summary>
    public const int MaxEntries = 5;

    /// <summary>计数偏移（一手：<c>*(u32*)(pkt + 4)</c>）。</summary>
    public const int CountOffset = 4;

    /// <summary>第 0 组 (warp, gate) 的偏移：warp 在 +8、gate 在 +10（一手：<c>4*i + 8</c> / <c>4*i + 10</c>）。</summary>
    public const int FirstPairOffset = 8;

    /// <summary>每组宽度（一手：<c>4*i</c>）。</summary>
    public const int PairStride = 4;

    /// <summary>传送点号上限 = Move 表容量（一手：<c>gate &gt;= 0x64</c> 拒）。</summary>
    public const int WarpRowLimit = TeleportTables.MoveSlotCount;

    /// <summary>取计数；帧至少要摸到 <c>[4..7]</c>。</summary>
    public static bool TryParseCount(ReadOnlySpan<byte> frame, out int count)
    {
        count = 0;
        if (frame.Length < CountOffset + 4)
        {
            return false;
        }

        count = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(frame[CountOffset..]);
        return true;
    }

    /// <summary>
    /// 取第 <paramref name="index"/> 组；帧要摸到 <c>+10+4i</c> 那一字节。
    /// <para>★ 两字段的归属：<c>+8</c> 的值进槽 <c>+0</c>（门号），<c>+10</c> 的值进槽 <c>+2</c> 并且是
    /// 唯一被校验的那个 —— 原生日志把它叫 <c>[WarpIndex:%d]</c>，所以校验的是<b>传送点行号</b>，不是门号。</para>
    /// </summary>
    public static bool TryReadPair(ReadOnlySpan<byte> frame, int index, out int gate, out int warpRow)
    {
        gate = 0;
        warpRow = 0;
        int at = FirstPairOffset + (PairStride * index);
        if (index < 0 || frame.Length < at + 4)
        {
            return false;
        }

        gate = frame[at] | (frame[at + 1] << 8);
        warpRow = frame[at + 2] | (frame[at + 3] << 8);
        return true;
    }

    /// <summary>
    /// 「这一行有信息」判据（一手 <c>dword_14433BBF8[18*row] &lt;= 0x63</c>，即 Move 行的 <c>+0 Index</c>）。
    /// <para>装载器只往 <c>[Index]</c> 槽写、且拒 <c>Index ≥ 0x64</c>；未装行是零像（Index = 0 ≤ 0x63）
    /// ⇒ 只要 <c>row &lt; 0x64</c> 就恒真。本方法如实表达这一点，不加原生没有的第二道门。</para>
    /// </summary>
    public static bool IsWarpRowValid(int warpRow) => warpRow is >= 0 and < WarpRowLimit;

    /// <summary>
    /// 一局会话的收藏表（原版 <c>obj+4352</c> 指向的 5 槽 × 4B）。
    /// <para>原生用 <c>−1</c> 表示空槽（清空时 5 个 dword 全写 −1）；本类同样以 −1 为空。</para>
    /// </summary>
    internal sealed class FavoriteWarpList
    {
        public int[] Warps { get; } = [-1, -1, -1, -1, -1];

        public int[] Gates { get; } = [-1, -1, -1, -1, -1];

        public void Clear()
        {
            Array.Fill(Warps, -1);
            Array.Fill(Gates, -1);
        }

        public bool IsEmpty
        {
            get
            {
                for (int i = 0; i < MaxEntries; i++)
                {
                    if (Gates[i] != -1 || Warps[i] != -1)
                    {
                        return false;
                    }
                }

                return true;
            }
        }
    }

    /// <summary>
    /// 把请求里的 <paramref name="count"/> 组落进 <paramref name="list"/> —— <b>逐字照抄</b>实现体：
    /// 先清 5 槽 → 逐条过「行有效」门（无效 ⇒ 记一笔、跳过这一条）→ 5 槽里任一项 gate 或 warp 相同即跳过
    /// → 否则写进**第 i 槽**（不是「第一个空槽」）。
    /// <para>返回落笔条数；<paramref name="invalidGates"/> 记无效行数（原生对每条打一行
    /// <c>[FavoriteWarpList][CGFavoriteWarpListRecv][Error] Gate Not Have Info [WarpIndex:%d]…</c>）。</para>
    /// </summary>
    public static int Apply(FavoriteWarpList list, ReadOnlySpan<int> gates, ReadOnlySpan<int> warps, out int invalidGates)
    {
        list.Clear();
        invalidGates = 0;
        int applied = 0;
        int count = Math.Min(gates.Length, Math.Min(warps.Length, MaxEntries));
        for (int i = 0; i < count; i++)
        {
            int gate = gates[i];
            int warp = warps[i];
            // 原生只校验「WarpIndex < 0x64 且该行有信息」——门号这一侧**不校验**（照抄，不外加）。
            if (!IsWarpRowValid(warp))
            {
                invalidGates++;
                continue;
            }

            bool duplicate = false;
            for (int v = 0; v < MaxEntries; v++)
            {
                if (list.Gates[v] == gate || list.Warps[v] == warp)
                {
                    duplicate = true;
                    break;
                }
            }

            if (duplicate)
            {
                continue;
            }

            list.Gates[i] = gate;
            list.Warps[i] = warp;
            applied++;
        }

        return applied;
    }

    // ---- 观测计数 ----

    /// <summary>子码 04 被分发进来的次数。</summary>
    public static int FramesParsed { get; internal set; }

    /// <summary>计数 &gt; 5（原生整包不落）的次数。</summary>
    public static int CountOverLimit { get; internal set; }

    /// <summary>逐条判据里的无效行数（原生逐条打 Gate Not Have Info）。</summary>
    public static int InvalidGates { get; internal set; }

    /// <summary>真正写进表的条数之和。</summary>
    public static int EntriesApplied { get; internal set; }

    /// <summary>请求侧走完、停在未建模的 DS 保存帧上的次数。</summary>
    public static int StalledOnModel { get; internal set; }

    /// <summary>帧太短/计数取不到的次数。</summary>
    public static int ParseFailures { get; internal set; }

    public static void ResetCounters()
    {
        FramesParsed = 0;
        CountOverLimit = 0;
        InvalidGates = 0;
        EntriesApplied = 0;
        StalledOnModel = 0;
        ParseFailures = 0;
    }
}
