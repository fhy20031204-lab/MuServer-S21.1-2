using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using System.Globalization;
using System.Text;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// <c>0x77/00</c> 回帧末尾的奖励领取 —— 原版 <c>FUN_1400557e0</c>
/// （<c>ds_all_functions.c:55364-55480</c>）。<b>调用点在 <c>FUN_140053800</c>（= 0x77/00，
/// 发完 88B 帧之后；伪码 <c>:54219</c>）</b>：
/// <c>FUN_1400557e0(param_3 /*conn*/, req+10 /*Account*/, req+0x15 /*Name*/,
/// *(u32*)(req+0x20) /*echo=req[32..35]*/, param_3 /*slot*/)</c>。
/// ⚠ 审计 P1-5 的「0x77/08 排行请求末尾」与伪码不符：0x08 的 <c>FUN_140053f60</c>
/// 在 <c>:54513-54514</c> 发完帧即 return，全函数无 claim 调用；调度表
/// <c>.ida-mcp/protocolcore_cases.txt:3251-3253</c> 也把 case 0 映射到 <c>sub_140053800</c>。
///
/// <para><b>状态机</b>（逐句照伪码）：</para>
/// <code>
/// SELECT count(*) FROM GremoryCase WHERE Account=? AND Name=? AND StorageType=2
///   ├ 查询成功 + 有行 + count &gt; 34(0x22) ⇒ 回一帧 44B status=2 并返回（容量门；不查奖励、不改状态）
///   └ 否则 ↓
/// SELECT LeagueType, RewardDate FROM T_LabyrinthLeagueReward WHERE Account=? AND Name=? AND RewardState=0
///   ├ 查询失败 ⇒ 回一帧 44B status=1 并返回
///   ├ 每行 ⇒ 回一帧 44B status=0（LeagueType 缺列 -1；RewardDate ≤19 字符 + NUL）
///   └ 零行 ⇒ 不发帧
/// UPDATE T_LabyrinthLeagueReward SET RewardState=1 WHERE Account=? AND Name=? AND RewardState=0
/// </code>
///
/// <para><b>44B 帧布局</b>（伪码栈偏移，基址 <c>local_58</c> = 帧 [0]）：</para>
/// <code>
/// [0]=0x38  [1..4]=44(u32)  [5]=0xF9  [6]=0x10  [7]=0  [8]=0x77  [9]=0
/// [12..15]=echo（请求 [32..35]，伪码 local_4c=param_4）
/// [16]=status（伪码 local_48：0 成功 / 1 查询失败 / 2 格雷莫里箱满）
/// [20..23]=LeagueType（伪码 local_44，缺列 -1）
/// [24..43]=RewardDate 20B（伪码 local_40：<c>strncpy_s(dst,0x14,src,0x13)</c> ⇒ ≤19 字符 + 补齐 NUL）
/// </code>
///
/// <para>⚠ <b>有意漂移</b>（不复制栈残留 / UB）：</para>
/// <list type="bullet">
/// <item>[10..11] 与 [17..19] 原版是**未写过的栈残留**（长度字段尾部 padding / status 与
/// LeagueType 之间的空隙），本实现一律清零。</item>
/// <item>status=1/2 时原版 <c>local_44</c>/<c>local_40</c> 同样是栈残留（未赋值），
/// 本实现写 -1 / 全 0 NUL，保证帧可复现。</item>
/// <item>原版 SQL 用 <c>%s</c> 拼接（引号注入面），本实现全部参数化。</item>
/// </list>
///
/// <para>⚠ <b>上游风险（忠实复刻，未擅自修）</b>：领取查询**不带赛季过滤**，而赛季重置只
/// <c>DELETE T_LabyrinthLeague</c>（伪码 <c>:54788</c>）、**不清奖励表** ⇒ 上季未领的 pending 行
/// 活到下一季，下一季结算又插一行 ⇒ 同一玩家两条 pending、奖励发两次。
/// 是否清表或加赛季过滤需另行拍板，本实现不擅自加。</para>
/// </summary>
internal static class LabyrinthRewardClaim
{
    /// <summary>容量门常量：伪码 <c>0x22 &lt; count</c> ⇒ <b>count ≥ 35 才拒绝，34 仍放行</b>。</summary>
    internal const int GremoryCaseCapacity = 0x22;

    /// <summary>44B status=0 帧里 RewardDate 的最大字符数（伪码 <c>strncpy_s(…, 0x13)</c>）。</summary>
    private const int RewardDateChars = 19;

    /// <summary>
    /// 完整领取流程。由 <see cref="CLabyrinthHandler"/> 的 <c>_sub == 0x00</c> 分支在 88B 帧
    /// 发送之后调用（与伪码 <c>:54219</c> 的调用点一致）。
    /// </summary>
    internal static async Task ClaimAsync(
        IDbConnection conn,
        ServerConnection connection,
        string account,
        string name,
        int echo,
        ServerLog log,
        CancellationToken cancellationToken)
    {
        // ① 格雷莫里箱容量门。查询失败/无行都**落空到奖励查询**（伪码 else 支），不是错误路径。
        int? gremoryCount = await TryCountGremoryCaseAsync(conn, account, name, log, cancellationToken)
            .ConfigureAwait(false);
        if (gremoryCount is int count && count > GremoryCaseCapacity)
        {
            log.Info($"[LABYRINTH] reward claim blocked: GremoryCase count={count} > {GremoryCaseCapacity}");
            await SendAsync(connection, BuildClaimFrame(echo, 2, -1, string.Empty), cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        // ② 查 pending 行。只有 SELECT 本身失败才回 status=1（伪码 cVar1 == '\0' 支）；
        //    零行是成功，走末尾 UPDATE（影响 0 行）。
        List<(int LeagueType, string RewardDate)> rows;
        try
        {
            rows = await ReadPendingRewardsAsync(conn, account, name, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.Warn($"[LABYRINTH] reward claim SELECT failed: {ex.Message}");
            await SendAsync(connection, BuildClaimFrame(echo, 1, -1, string.Empty), cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        foreach ((int leagueType, string rewardDate) in rows)
        {
            await SendAsync(connection, BuildClaimFrame(echo, 0, leagueType, rewardDate), cancellationToken)
                .ConfigureAwait(false);
        }
        log.Info($"[LABYRINTH] reward claim Account={account} Name={name} rows={rows.Count}");

        // ③ 标记已领（伪码无条件执行，成功走到这里时一定执行）。
        using var cmd = (OdbcCommand)conn.CreateCommand();
        cmd.CommandText =
            "UPDATE T_LabyrinthLeagueReward SET RewardState=1 WHERE Account=? AND Name=? AND RewardState=0";
        AddP(cmd, account, OdbcType.VarChar);
        AddP(cmd, name, OdbcType.VarChar);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 44B 回帧（纯函数，台架逐字节钉住）。字段见类注释；[10..11]/[17..19] 清零，
    /// status=1/2 时 LeagueType/date 由调用方传 -1/空串（原版为栈残留）。
    /// </summary>
    internal static byte[] BuildClaimFrame(int echo, byte status, int leagueType, string? rewardDate)
    {
        var frame = new byte[44];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), frame.Length);
        frame[5] = 0xF9;
        frame[6] = 0x10;    // 回包 sub（伪码 local_52 = 0x00770010）
        frame[7] = 0x00;
        frame[8] = 0x77;    // head
        frame[9] = 0x00;
        // [10..11]：伪码 local_57（4B 长度 0x2C）之后的空隙，原版未写 ⇒ 栈残留；本实现清零（有意漂移）。

        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(12, 4), echo);
        frame[16] = status;
        // [17..19]：伪码 local_48(status) 与 local_44(LeagueType) 之间的空隙，原版未写 ⇒ 本实现清零（有意漂移）。

        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(20, 4), leagueType);

        if (!string.IsNullOrEmpty(rewardDate))
        {
            byte[] bytes = Encoding.ASCII.GetBytes(rewardDate);
            Array.Copy(bytes, 0, frame, 24, Math.Min(RewardDateChars, bytes.Length));
        }
        // [43] 天然为 NUL（[24..43] 共 20B，最多写 19B）—— 与 strncpy_s 的补齐语义一致。
        return frame;
    }

    /// <summary>
    /// 容量门查询：成功且有行返回 count；查询失败或无行返回 <c>null</c>（伪码落空到奖励查询）。
    /// 失败只记 WARN，不改变控制流。
    /// </summary>
    private static async Task<int?> TryCountGremoryCaseAsync(
        IDbConnection conn,
        string account,
        string name,
        ServerLog log,
        CancellationToken cancellationToken)
    {
        try
        {
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText =
                "SELECT count(*) FROM GremoryCase WHERE Account=? AND Name=? AND StorageType=2";
            AddP(cmd, account, OdbcType.VarChar);
            AddP(cmd, name, OdbcType.VarChar);
            object? raw = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            if (raw is null || raw is DBNull)
            {
                return null;
            }
            return Convert.ToInt32(raw, CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.Warn($"[LABYRINTH] GremoryCase count query failed: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// <c>SELECT LeagueType, RewardDate … RewardState=0</c>。列名查找照伪码（按名字而非序号）；
    /// <c>LeagueType</c> 缺列或 NULL ⇒ -1；<c>RewardDate</c> 缺列或 NULL ⇒ 空串（帧内 20B 全 0）。
    /// </summary>
    private static async Task<List<(int LeagueType, string RewardDate)>> ReadPendingRewardsAsync(
        IDbConnection conn,
        string account,
        string name,
        CancellationToken cancellationToken)
    {
        var rows = new List<(int LeagueType, string RewardDate)>();
        using var cmd = (OdbcCommand)conn.CreateCommand();
        cmd.CommandText =
            "SELECT * FROM T_LabyrinthLeagueReward WHERE Account=? AND Name=? AND RewardState=0";
        AddP(cmd, account, OdbcType.VarChar);
        AddP(cmd, name, OdbcType.VarChar);

        using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        int leagueOrdinal = TryGetOrdinal(reader, "LeagueType");
        int dateOrdinal = TryGetOrdinal(reader, "RewardDate");

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            int leagueType = -1;
            if (leagueOrdinal >= 0 && !reader.IsDBNull(leagueOrdinal))
            {
                try
                {
                    leagueType = Convert.ToInt32(reader.GetValue(leagueOrdinal), CultureInfo.InvariantCulture);
                }
                catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
                {
                    leagueType = -1;
                }
            }

            string rewardDate = string.Empty;
            if (dateOrdinal >= 0 && !reader.IsDBNull(dateOrdinal))
            {
                rewardDate = FormatRewardDate(reader.GetValue(dateOrdinal));
            }

            rows.Add((leagueType, rewardDate));
        }
        return rows;
    }

    /// <summary>
    /// 日期转 19 字符文本。优先固定 <c>yyyy-MM-dd HH:mm:ss</c>（与 ODBC/SQL Server 的
    /// <c>SQL_TIMESTAMP</c> 字符串形态一致，不受服务器区域设置影响）；已是字符串则原样返回。
    /// </summary>
    private static string FormatRewardDate(object value)
        => value is DateTime dt
            ? dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
            : Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;

    private static int TryGetOrdinal(System.Data.Common.DbDataReader reader, string column)
    {
        try
        {
            return reader.GetOrdinal(column);
        }
        catch (IndexOutOfRangeException)
        {
            return -1;
        }
    }

    private static Task SendAsync(ServerConnection connection, byte[] frame, CancellationToken cancellationToken)
        => connection.SendFrameAsDevsAsync(frame, 0x77, 0x10, cancellationToken);

    private static void AddP(OdbcCommand cmd, object v, OdbcType t) =>
        cmd.Parameters.Add(new OdbcParameter("@" + Guid.NewGuid().ToString("N").Substring(0, 8), t) { Value = v });
}
