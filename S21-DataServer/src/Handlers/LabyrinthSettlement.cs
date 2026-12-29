using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// <c>0x77/09</c> 赛季结算 —— 原版 <c>sub_140054400</c>（903 行伪码，一个函数 9 条 SQL）。
///
/// <para><b>入口</b>：分发器 <c>case 0x77 / sub 9</c> 直接调用，**不回任何帧**
/// （旧实现回了一条 78B `COUNT(*)` 帧，是占位，本轮删除）。</para>
///
/// <para><b>请求</b>（<c>_DWORD</c> 视角，字节偏移）：Year@12 · Month@16 · Day@20 · Week@24 ·
/// LeagueType@28 · LeaguePlayType@32 · LeagueElement@36。</para>
///
/// <para><b>流程</b>：</para>
/// <code>
/// SELECT * FROM T_LabyrinthLeagueState
///   ├ 无行 → INSERT …(Year,Month,Day,Week,LeagueType,LeaguePlayType,LeagueState=0,LeagueElement) ⇒ 返回
///   └ 有行 → 触发判据：Week/Day 变化 **或** LeagueState==0
///        ├ LeagueType==0 && PlayType==0 ⇒ DELETE T_LabyrinthLeague（整表清空，赛季重置）
///        ├ PlayType==0 ⇒ **升降级**（LeagueType 3→0 四层）：
///        │    每层每组的 `SELECT TOP 5 * … ORDER BY LeagueScore DESC, LastPlayDate ASC` →
///        │    按分数做稠密名次（<1 记 0）→
///        │    名次 1/2 ⇒ LeagueType+1；名次 5 ⇒ LeagueType-1（下限 0）；其余不动；
///        │    目标组 = <c>sub_140053CC0</c>：`count(* WHERE LeagueType=新层 AND LeagueGroup=1) >= 5 ? 2 : 1`
///        ├ Week==5 && LeagueType==3 && PlayType==2 ⇒ **发奖**：遍历 LeagueType 1..3 全部玩家，
///        │    `INSERT INTO T_LabyrinthLeagueReward (Account,Name,LeagueType,LeagueScore,RewardState,RewardDate)
///        │     VALUES (?,?,?,?,0,GetDate())`
///        └ 末尾 `UPDATE T_LabyrinthLeagueState SET … ,LeagueState=1`（**无 WHERE**，单行表）
/// </code>
///
/// ⚠ 仍未证（照抄但不主张）：① 名次 3/4 不动的语义；② 顶层 LeagueType=3 的名次 1/2 会推到 4（原版无上限钳）；
/// ③ 发奖块的 `RewardState=0` 是「未领取」还是「已发」——原版只写 0，由 GS 侧消费时改。
/// </summary>
internal static class LabyrinthSettlement
{
    /// <summary>
    /// 进程内结算闸门。原版 <c>sub_140054400</c> **无事务**，靠 <c>param_3</c>（DB 槽号）分片
    /// 让不同连接各自串行；本实现所有连接共享同一闸门 ⇒ 只防**同进程**并发重复结算/重复发奖，
    /// **不引入 DB 事务**（崩溃半态仍在）。属有意加固漂移，跨进程（多实例）仍无保护。
    /// </summary>
    private static readonly SemaphoreSlim Gate = new(1, 1);

    internal readonly record struct Request(
        int Year, int Month, int Day, int Week, int LeagueType, int LeaguePlayType, int LeagueElement);

    private readonly record struct State(
        int Week, int Day, int LeagueState);

    private readonly record struct Entry(
        string Account, string Name, int LeagueType, int LeagueGroup, long LeagueScore, int Rank);

    internal static Request ParseRequest(byte[] req)
        => new(
            BinaryReader.ReadI32(req, 12),
            BinaryReader.ReadI32(req, 16),
            BinaryReader.ReadI32(req, 20),
            BinaryReader.ReadI32(req, 24),
            BinaryReader.ReadI32(req, 28),
            BinaryReader.ReadI32(req, 32),
            BinaryReader.ReadI32(req, 36));

    /// <summary>
    /// 原版 <c>sub_140054400</c>（伪码 <c>ds_all_functions.c:54795-54797</c>）：
    /// DELETE 块之后、升降级与发奖之前有 <c>if (*(int *)(param_2 + 0x20) == 1) return;</c>，
    /// <c>param_2+0x20</c> = <c>LeaguePlayType</c>。⇒ <b>PlayType==1 整函数 no-op</b>，
    /// 包括末尾的状态 UPDATE（该 UPDATE 会把 <c>LeagueState</c> 置 1、污染幂等哨兵）。
    /// </summary>
    internal static bool ShouldStopAfterReset(Request r) => r.LeaguePlayType == 1;

    /// <summary>
    /// 稠密名次（原版 <c>v142</c> 的递推）：分数由高到低；**与上一条同分 ⇒ 同名次**；
    /// **分数 &lt; 1 ⇒ 名次 0**。返回与输入等长的数组。
    /// </summary>
    internal static int[] ComputeDenseRanks(IReadOnlyList<long> scores)
    {
        var ranks = new int[scores.Count];
        int rank = 1;
        for (int i = 0; i < scores.Count; i++)
        {
            if (i > 0 && scores[i] != scores[i - 1])
            {
                rank++;
            }
            ranks[i] = scores[i] < 1 ? 0 : rank;
        }
        return ranks;
    }

    /// <summary>
    /// 名次 → 新 LeagueType（原版 <c>v85</c>）：1/2 升一层；5 降一层（下限 0）；其余 <b>-1 = 不动</b>。
    /// </summary>
    internal static int TargetLeagueType(int rank, int currentType)
        => rank switch
        {
            1 or 2 => currentType + 1,
            5 => currentType - 1 >= 1 ? currentType - 1 : 0,
            _ => -1,
        };

    public static async Task RunAsync(IDbConnection conn, Request request, ServerLog log, CancellationToken cancellationToken)
    {
        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await RunCoreAsync(conn, request, log, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Gate.Release();
        }
    }

    private static async Task RunCoreAsync(IDbConnection conn, Request request, ServerLog log, CancellationToken cancellationToken)
    {
        State? state = await ReadStateAsync(conn, cancellationToken).ConfigureAwait(false);
        if (state is null)
        {
            await InsertStateAsync(conn, request, cancellationToken).ConfigureAwait(false);
            log.Info($"[LABYRINTH] state row created (Week={request.Week} Day={request.Day} element={request.LeagueElement})");
            return;
        }

        if (request.Week == state.Value.Week && request.Day == state.Value.Day && state.Value.LeagueState != 0)
        {
            return;     // 未跨周/未跨日且已完成结算 ⇒ 无事可做
        }

        // ① 赛季重置：正是「LeagueType=0 且 PlayType=0」时整表清空
        if (request.LeagueType == 0 && request.LeaguePlayType == 0)
        {
            await ExecAsync(conn, "DELETE T_LabyrinthLeague", cancellationToken).ConfigureAwait(false);
            log.Info("[LABYRINTH] T_LabyrinthLeague cleared (season reset)");
        }

        // ①.5 原版 `ds_all_functions.c:54795-54797`：DELETE 块之后、升降级之前
        //     `if (*(int *)(param_2 + 0x20) == 1) return;`
        //     ⇒ PlayType==1（赛季进行中的例行同步）彻底 no-op：不升降级、不发奖、
        //     也**不写末尾状态行**（否则会把 LeagueState 提前置 1，污染幂等哨兵）。
        if (ShouldStopAfterReset(request))
        {
            return;
        }

        // ② 升降级（只在 PlayType==0）
        if (request.LeaguePlayType == 0)
        {
            await PromoteDemoteAsync(conn, log, cancellationToken).ConfigureAwait(false);
        }

        // ③ 发奖（Week=5 + LeagueType=3 + PlayType=2）
        if (request.Week == 5 && request.LeagueType == 3 && request.LeaguePlayType == 2)
        {
            int rewards = await InsertRewardsAsync(conn, cancellationToken).ConfigureAwait(false);
            log.Info($"[LABYRINTH] reward rows inserted = {rewards}");
        }

        // ④ 状态推进（无 WHERE）
        using (var cmd = (OdbcCommand)conn.CreateCommand())
        {
            cmd.CommandText =
                "UPDATE T_LabyrinthLeagueState SET Year=?,Month=?,Day=?,Week=?,LeagueType=?,LeaguePlayType=?,LeagueState=1";
            cmd.Parameters.Add(new OdbcParameter("@y", OdbcType.Int) { Value = request.Year });
            cmd.Parameters.Add(new OdbcParameter("@m", OdbcType.Int) { Value = request.Month });
            cmd.Parameters.Add(new OdbcParameter("@d", OdbcType.Int) { Value = request.Day });
            cmd.Parameters.Add(new OdbcParameter("@w", OdbcType.Int) { Value = request.Week });
            cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.Int) { Value = request.LeagueType });
            cmd.Parameters.Add(new OdbcParameter("@p", OdbcType.Int) { Value = request.LeaguePlayType });
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        log.Info($"[LABYRINTH] settled Week={request.Week} Day={request.Day} type={request.LeagueType} play={request.LeaguePlayType}");
    }

    private static async Task<State?> ReadStateAsync(IDbConnection conn, CancellationToken cancellationToken)
    {
        using var cmd = (OdbcCommand)conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM T_LabyrinthLeagueState";
        using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }
        return new State(
            GensFrames.ColInt(reader, "Week"),
            GensFrames.ColInt(reader, "Day"),
            GensFrames.ColInt(reader, "LeagueState"));
    }

    private static async Task InsertStateAsync(IDbConnection conn, Request r, CancellationToken cancellationToken)
    {
        using var cmd = (OdbcCommand)conn.CreateCommand();
        cmd.CommandText =
            "INSERT INTO T_LabyrinthLeagueState (Year,Month,Day,Week,LeagueType,LeaguePlayType,LeagueState,LeagueElement) " +
            "VALUES (?,?,?,?,?,?,0,?)";
        cmd.Parameters.Add(new OdbcParameter("@y", OdbcType.Int) { Value = r.Year });
        cmd.Parameters.Add(new OdbcParameter("@m", OdbcType.Int) { Value = r.Month });
        cmd.Parameters.Add(new OdbcParameter("@d", OdbcType.Int) { Value = r.Day });
        cmd.Parameters.Add(new OdbcParameter("@w", OdbcType.Int) { Value = r.Week });
        cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.Int) { Value = r.LeagueType });
        cmd.Parameters.Add(new OdbcParameter("@p", OdbcType.Int) { Value = r.LeaguePlayType });
        cmd.Parameters.Add(new OdbcParameter("@e", OdbcType.Int) { Value = r.LeagueElement });
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task PromoteDemoteAsync(IDbConnection conn, ServerLog log, CancellationToken cancellationToken)
    {
        var entries = new List<Entry>();

        for (int leagueType = 0; leagueType <= 3; leagueType++)
        {
            int? maxGroup = await MaxGroupAsync(conn, leagueType, cancellationToken).ConfigureAwait(false);
            if (maxGroup is null || maxGroup.Value < 1)
            {
                continue;
            }

            for (int group = 1; group <= maxGroup.Value; group++)
            {
                var rows = new List<(string Account, string Name, long Score)>();
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    cmd.CommandText =
                        "SELECT TOP 5 * FROM T_LabyrinthLeague WHERE LeagueType=? AND LeagueGroup=? " +
                        "ORDER BY LeagueScore DESC, LastPlayDate ASC";
                    cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.Int) { Value = leagueType });
                    cmd.Parameters.Add(new OdbcParameter("@g", OdbcType.Int) { Value = group });
                    using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        rows.Add((
                            CharacterCore.ColStr(reader, "Account"),
                            CharacterCore.ColStr(reader, "Name"),
                            CharacterCore.ColI64(reader, "LeagueScore", 0)));
                    }
                }

                int[] ranks = ComputeDenseRanks(rows.Select(r => r.Score).ToArray());
                for (int i = 0; i < rows.Count; i++)
                {
                    entries.Add(new Entry(rows[i].Account, rows[i].Name, leagueType, group, rows[i].Score, ranks[i]));
                }
            }
        }

        foreach (Entry entry in entries)
        {
            int newType = TargetLeagueType(entry.Rank, entry.LeagueType);
            if (newType < 0)
            {
                continue;
            }
            int newGroup = await GroupForAsync(conn, newType, cancellationToken).ConfigureAwait(false);

            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "UPDATE T_LabyrinthLeague SET LeagueType=?,LeagueGroup=? WHERE Account=? AND Name=?";
            cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.Int) { Value = newType });
            cmd.Parameters.Add(new OdbcParameter("@g", OdbcType.Int) { Value = newGroup });
            cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = entry.Account });
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = entry.Name });
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

            log.Info($"[LABYRINTH] {(newType > entry.LeagueType ? "promote" : "demote")} {entry.Account}/{entry.Name} " +
                     $"{entry.LeagueType}/{entry.LeagueGroup} rank={entry.Rank} → {newType}/{newGroup}");
        }
    }

    private static async Task<int?> MaxGroupAsync(IDbConnection conn, int leagueType, CancellationToken cancellationToken)
    {
        using var cmd = (OdbcCommand)conn.CreateCommand();
        cmd.CommandText =
            "SELECT TOP 1 LeagueGroup FROM T_LabyrinthLeague WHERE LeagueType=? ORDER BY LeagueGroup DESC";
        cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.Int) { Value = leagueType });
        object? value = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return value is null || value is DBNull ? null : Convert.ToInt32(value);
    }

    /// <summary>原版 <c>sub_140053CC0</c>：目标层 group1 已满 5 人 ⇒ 进组 2，否则进组 1。</summary>
    private static async Task<int> GroupForAsync(IDbConnection conn, int leagueType, CancellationToken cancellationToken)
    {
        using var cmd = (OdbcCommand)conn.CreateCommand();
        cmd.CommandText = "SELECT count(*) FROM T_LabyrinthLeague WHERE LeagueType=? AND LeagueGroup=1";
        cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.Int) { Value = leagueType });
        object? value = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        int count = value is null || value is DBNull ? 0 : Convert.ToInt32(value);
        return count >= 5 ? 2 : 1;
    }

    private static async Task<int> InsertRewardsAsync(IDbConnection conn, CancellationToken cancellationToken)
    {
        var rows = new List<(string Account, string Name, int LeagueType, long Score)>();
        for (int leagueType = 1; leagueType <= 3; leagueType++)
        {
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT * FROM T_LabyrinthLeague WHERE LeagueType=?";
            cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.Int) { Value = leagueType });
            using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rows.Add((
                    CharacterCore.ColStr(reader, "Account"),
                    CharacterCore.ColStr(reader, "Name"),
                    GensFrames.ColInt(reader, "LeagueType"),
                    CharacterCore.ColI64(reader, "LeagueScore", 0)));
            }
        }

        int inserted = 0;
        foreach (var row in rows)
        {
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText =
                "INSERT INTO T_LabyrinthLeagueReward (Account,Name,LeagueType,LeagueScore,RewardState,RewardDate) " +
                "VALUES (?,?,?,?,0,GetDate())";
            cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = row.Account });
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = row.Name });
            cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.Int) { Value = row.LeagueType });
            cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.BigInt) { Value = row.Score });
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            inserted++;
        }
        return inserted;
    }

    private static async Task ExecAsync(IDbConnection conn, string sql, CancellationToken cancellationToken)
    {
        using var cmd = (OdbcCommand)conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>小端读取（0x77/09 的字段全是 dword）。</summary>
    private static class BinaryReader
    {
        internal static int ReadI32(byte[] buffer, int offset)
            => offset + 4 <= buffer.Length
                ? System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(offset, 4))
                : 0;
    }
}
