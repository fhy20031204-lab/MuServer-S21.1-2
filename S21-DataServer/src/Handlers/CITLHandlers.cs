using System.Buffers.Binary;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// 0xFB 幻影寺联赛（IllusionTempleLeague, ITL）家族批量实装 — 2026-09-14，B 档 10 项 + 1 项主档外（0xAC）。
///
/// 证据：主分发器 0x1400296E0 <c>case 0xFB</c>（L5552，按 pkt[6] 分流）→ 6 个内联 case +
///   5 个 helper（底稿 <c>.ida-mcp/_case_0xFB_ITL.c</c> / <c>.ida-mcp/_itl_helpers.c</c>）。
///
/// 回包法则（全族）：帧头常量 8192001..8192009 = 0x007D00XX，小端落 [6..9] →
///   [6]=回包sub、[8]=<b>0x7D</b> —— ITL 回包头是 <b>0x7D</b>（与出站帧清算抓到的
///   "head=0x7D 重写版完全不认识" 同源，本批实装后消灭）。映射：
///   0xA6→0x7D/01 · 0xA7→0x7D/02 · 0xAB→0x7D/04 · 0xAC→0x7D/05 · 0xA9→0x7D/09。
///   写侧（A1/A2/A4/A5/A8/AA）全部不回包。
/// </summary>
internal static class ItlUtil
{
    /// <summary>短帧缺字节按 0 处理（原版越界读栈残留在托管侧的确定性等价）。</summary>
    public static int ReadI32OrZero(byte[] req, int offset)
        => offset + 4 <= req.Length ? BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(offset, 4)) : 0;

    /// <summary>列缺失 → -1、NULL → 0（atoi("")，项目定案语义）。</summary>
    public static int ColI32(OdbcDataReader r, string col) => ArcaF8Util.ColI32(r, col);

    /// <summary>按列序号读 int；NULL/越界 → fallback（原版对应 memset 0 缓冲）。</summary>
    public static int ColI32ByIndex(OdbcDataReader r, int index, int fallback = 0) => ArcaF8Util.ColI32ByIndex(r, index, fallback);

    /// <summary>按列名读 long（atoi64）；列缺失 → -1，NULL → 0。</summary>
    public static long ColI64(OdbcDataReader r, string col) => ArcaF8Util.ColI64(r, col);

    /// <summary>列缺失/NULL → 空串；最多 max 字符（strncpy_s 语义）。</summary>
    public static string ColName(OdbcDataReader r, string col, int max) => ArcaF8Util.ColName(r, col, max);

    public static byte[] NameBytes(string s, int len) => ArcaF8Util.NameBytes(s, len);
}

/// <summary>
/// 0xFB/0xA1 战盟积分保存（内联 case）。EXEC WZ_ITL_UpdateGuildPoint '%s'(name@10),%d(i32@20),
///   %d(u8@24),%d(u8@25),%d(u8@26),%d(u8@27)。**不回包**。
/// </summary>
internal sealed class CITLGuildPointSaveHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CITLGuildPointSaveHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public byte Head => 0xFB;
    public byte? SubHead => 0xA1;
    public string Name => "CITLGuildPointSave(0xFB/A1)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 28) { _log.Warn($"[{Name}] too short ({req.Length} < 28)"); return; }

        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC WZ_ITL_UpdateGuildPoint ?, ?, ?, ?, ?, ?";
            cmd.Parameters.Add(new OdbcParameter("@g", OdbcType.VarChar) { Value = CharacterCore.ReadStr(req, 10, 11) });
            cmd.Parameters.Add(new OdbcParameter("@p", OdbcType.Int) { Value = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(20, 4)) });
            cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.TinyInt) { Value = req[24] });
            cmd.Parameters.Add(new OdbcParameter("@w", OdbcType.TinyInt) { Value = req[25] });
            cmd.Parameters.Add(new OdbcParameter("@l", OdbcType.TinyInt) { Value = req[26] });
            cmd.Parameters.Add(new OdbcParameter("@o", OdbcType.TinyInt) { Value = req[27] });
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] guild={CharacterCore.ReadStr(req, 10, 11)} ok, no reply");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}

/// <summary>
/// 0xFB/0xA2 用户积分保存（sub_14004D9E0）。EXEC WZ_ITL_UpdateUserPoint '%s'(PC@10),'%s'(Guild@21),
///   %d(i32@44),%d(i32@32),%d(i32@36),%d(i32@40),%d(i32@48),%d(i32@52)。
///   fetch → atoi != 0 仅记错误（-1==UpdateFail, -2==InsertFail）。**不回包**。
/// </summary>
internal sealed class CITLUserPointSaveHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CITLUserPointSaveHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public byte Head => 0xFB;
    public byte? SubHead => 0xA2;
    public string Name => "CITLUserPointSave(0xFB/A2)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 56) { _log.Warn($"[{Name}] too short ({req.Length} < 56)"); return; }

        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC WZ_ITL_UpdateUserPoint ?, ?, ?, ?, ?, ?, ?, ?";
            cmd.Parameters.Add(new OdbcParameter("@pc", OdbcType.VarChar) { Value = CharacterCore.ReadStr(req, 10, 11) });
            cmd.Parameters.Add(new OdbcParameter("@g", OdbcType.VarChar) { Value = CharacterCore.ReadStr(req, 21, 11) });
            cmd.Parameters.Add(new OdbcParameter("@type", OdbcType.Int) { Value = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(44, 4)) });
            cmd.Parameters.Add(new OdbcParameter("@occ", OdbcType.Int) { Value = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(32, 4)) });
            cmd.Parameters.Add(new OdbcParameter("@kill", OdbcType.Int) { Value = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(36, 4)) });
            cmd.Parameters.Add(new OdbcParameter("@inv", OdbcType.Int) { Value = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(40, 4)) });
            cmd.Parameters.Add(new OdbcParameter("@enter", OdbcType.Int) { Value = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(48, 4)) });
            cmd.Parameters.Add(new OdbcParameter("@win", OdbcType.Int) { Value = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(52, 4)) });
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] pc={CharacterCore.ReadStr(req, 10, 11)} ok, no reply");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}

/// <summary>
/// 0xFB/0xA4 战盟参战次数保存（内联 case）。EXEC WZ_ITL_UpdateGuildEnterCount '%s'(name@10),%d(u8@19)。
///   **不回包**。
/// </summary>
internal sealed class CITLGuildEnterCountHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CITLGuildEnterCountHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public byte Head => 0xFB;
    public byte? SubHead => 0xA4;
    public string Name => "CITLGuildEnterCount(0xFB/A4)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 20) { _log.Warn($"[{Name}] too short ({req.Length} < 20)"); return; }

        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC WZ_ITL_UpdateGuildEnterCount ?, ?";
            cmd.Parameters.Add(new OdbcParameter("@g", OdbcType.VarChar) { Value = CharacterCore.ReadStr(req, 10, 11) });
            cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.TinyInt) { Value = req[19] });
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] guild={CharacterCore.ReadStr(req, 10, 11)} count={req[19]} ok, no reply");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}

/// <summary>
/// 0xFB/0xA5 战盟排名刷新（内联 case）。EXEC WZ_ITL_RenewGuildRank %d(u8@10)。**不回包**。
/// </summary>
internal sealed class CITLRenewGuildRankHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CITLRenewGuildRankHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public byte Head => 0xFB;
    public byte? SubHead => 0xA5;
    public string Name => "CITLRenewGuildRank(0xFB/A5)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 11) { _log.Warn($"[{Name}] too short ({req.Length} < 11)"); return; }

        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC WZ_ITL_RenewGuildRank ?";
            cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.TinyInt) { Value = req[10] });
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] type={req[10]} ok, no reply");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}

/// <summary>
/// 0xFB/0xA6 战盟排名列表（helper sub_14004DB90）→ 回包 <b>0x7D/01</b>（11B 头 + 13×n）。
///   EXEC WZ_ITL_GetGuildRank（无参），≤56 行，每行 13B:
///   [0..7]=mGuildName(8B)，[8]=0，[9]=mRank，[10]=原版未写（栈残留→约定 0），[11]=mWin，[12]=mLose。
///   exec 成功即回包（含 0 行，count=0）；exec 失败 → 不回包。
/// </summary>
internal sealed class CITLGuildRankHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CITLGuildRankHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public byte Head => 0xFB;
    public byte? SubHead => 0xA6;
    public string Name => "CITLGuildRank(0xFB/A6)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;

        try
        {
            var records = new List<(string Name, int Rank, int Win, int Lose)>();
            using (var conn = _db.Create())
            {
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "EXEC WZ_ITL_GetGuildRank";
                using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (records.Count < 56 && await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    records.Add((ItlUtil.ColName(reader, "mGuildName", 8), ItlUtil.ColI32(reader, "mRank"),
                        ItlUtil.ColI32(reader, "mWin"), ItlUtil.ColI32(reader, "mLose")));
                }
            }

            var payload = new byte[1 + 13 * records.Count];
            payload[0] = (byte)records.Count;
            for (int i = 0; i < records.Count; i++)
            {
                int off = 1 + 13 * i;
                ItlUtil.NameBytes(records[i].Name, 8).CopyTo(payload, off);
                payload[off + 9] = unchecked((byte)records[i].Rank);
                payload[off + 11] = unchecked((byte)records[i].Win);
                payload[off + 12] = unchecked((byte)records[i].Lose);
            }

            await connection.SendFrameAsync(0x7D, 0x01, payload, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] rows={records.Count} → 0x7D/01 {payload.Length + 10}B");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}

/// <summary>
/// 0xFB/0xA7 锦标赛信息（helper sub_14004DF00）→ 回包 <b>0x7D/02</b>（11B 头 + 13×n）。
///   EXEC WZ_ITL_GetTournament %d(u8@10)，≤6 行，每行 13B:
///   [0..7]=mGuildName(8B)，[9]=mRank，[10]=mITLType，[11]=mWin，[12]=mLose。
///   exec 成功即回包（含 0 行）；exec 失败 → 不回包。
/// </summary>
internal sealed class CITLTournamentHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CITLTournamentHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public byte Head => 0xFB;
    public byte? SubHead => 0xA7;
    public string Name => "CITLTournament(0xFB/A7)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 11) { _log.Warn($"[{Name}] too short ({req.Length} < 11)"); return; }

        try
        {
            var records = new List<(string Name, int Rank, int Type, int Win, int Lose)>();
            using (var conn = _db.Create())
            {
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "EXEC WZ_ITL_GetTournament ?";
                cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.TinyInt) { Value = req[10] });
                using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (records.Count < 6 && await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    records.Add((ItlUtil.ColName(reader, "mGuildName", 8), ItlUtil.ColI32(reader, "mRank"),
                        ItlUtil.ColI32(reader, "mITLType"), ItlUtil.ColI32(reader, "mWin"), ItlUtil.ColI32(reader, "mLose")));
                }
            }

            var payload = new byte[1 + 13 * records.Count];
            payload[0] = (byte)records.Count;
            for (int i = 0; i < records.Count; i++)
            {
                int off = 1 + 13 * i;
                ItlUtil.NameBytes(records[i].Name, 8).CopyTo(payload, off);
                payload[off + 9] = unchecked((byte)records[i].Rank);
                payload[off + 10] = unchecked((byte)records[i].Type);
                payload[off + 11] = unchecked((byte)records[i].Win);
                payload[off + 12] = unchecked((byte)records[i].Lose);
            }

            await connection.SendFrameAsync(0x7D, 0x02, payload, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] type={req[10]} rows={records.Count} → 0x7D/02 {payload.Length + 10}B");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}

/// <summary>
/// 0xFB/0xA8 用户奖励列表刷新（内联 case）。EXEC WZ_ITL_UserRewardRenew（无参）。**不回包**。
/// </summary>
internal sealed class CITLRewardRenewHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CITLRewardRenewHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public byte Head => 0xFB;
    public byte? SubHead => 0xA8;
    public string Name => "CITLRewardRenew(0xFB/A8)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC WZ_ITL_UserRewardRenew";
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] ok, no reply");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}

/// <summary>
/// 0xFB/0xA9 用户奖励列表（helper sub_14004E380）→ 回包 <b>0x7D/09</b>（11B 头 + 24×n）。
///   EXEC WZ_ITL_GetUserRewardList（无参），≤6 行，每行 24B:
///   [0]=mRank，[1..10]=mUserName(10B)，[12..19]=mGuildName(8B)，[21]=mEnterCount，[22]=mPoint，[23]=mGotReward。
///   exec 成功即回包（含 0 行）；exec 失败 → 不回包。
/// </summary>
internal sealed class CITLGetRewardListHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CITLGetRewardListHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public byte Head => 0xFB;
    public byte? SubHead => 0xA9;
    public string Name => "CITLGetRewardList(0xFB/A9)";

    private sealed record RewardRow(int Rank, string UserName, string GuildName, int Enter, int Point, int Got);

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;

        try
        {
            var records = new List<RewardRow>();
            using (var conn = _db.Create())
            {
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "EXEC WZ_ITL_GetUserRewardList";
                using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (records.Count < 6 && await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    records.Add(new RewardRow(ItlUtil.ColI32(reader, "mRank"), ItlUtil.ColName(reader, "mUserName", 10),
                        ItlUtil.ColName(reader, "mGuildName", 8), ItlUtil.ColI32(reader, "mEnterCount"),
                        ItlUtil.ColI32(reader, "mPoint"), ItlUtil.ColI32(reader, "mGotReward")));
                }
            }

            var payload = new byte[1 + 24 * records.Count];
            payload[0] = (byte)records.Count;
            for (int i = 0; i < records.Count; i++)
            {
                var r = records[i];
                int off = 1 + 24 * i;
                payload[off] = unchecked((byte)r.Rank);
                ItlUtil.NameBytes(r.UserName, 10).CopyTo(payload, off + 1);
                ItlUtil.NameBytes(r.GuildName, 8).CopyTo(payload, off + 12);
                payload[off + 21] = unchecked((byte)r.Enter);
                payload[off + 22] = unchecked((byte)r.Point);
                payload[off + 23] = unchecked((byte)r.Got);
            }

            await connection.SendFrameAsync(0x7D, 0x09, payload, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] rows={records.Count} → 0x7D/09 {payload.Length + 10}B");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}

/// <summary>
/// 0xFB/0xAA 发放奖励（内联 case）。EXEC WZ_ITL_GiveReward '%s'(name@10)。
///   fetch → atoi != 0 仅记错误（1==NoChar, 2==AlreadyReward）。**不回包**。
/// </summary>
internal sealed class CITLGiveRewardHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CITLGiveRewardHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public byte Head => 0xFB;
    public byte? SubHead => 0xAA;
    public string Name => "CITLGiveReward(0xFB/AA)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 21) { _log.Warn($"[{Name}] too short ({req.Length} < 21)"); return; }

        string name = CharacterCore.ReadStr(req, 10, 11);
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC WZ_ITL_GiveReward ?";
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
            using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                int result = ItlUtil.ColI32ByIndex(reader, 0);
                if (result != 0) _log.Warn($"[{Name}] WZ_ITL_GiveReward return {result} (1==NoChar,2==AlreadyReward)");
            }
            else
            {
                _log.Warn($"[{Name}] no row (#2)");
            }

            _log.Info($"[{Name}] name={name} done, no reply");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}

/// <summary>
/// 0xFB/0xAB 战盟参战次数查询（helper sub_14004E850）→ 回包 <b>0x7D/04</b>（20B，<b>恒回包</b>）。
///   EXEC WZ_ITL_GetGuildCnt '%s'(name@10)；取列 mEnterCount（列缺失 → -1）。
///   exec 失败 / 无行 → Count=0 照发。回包: [12..15]=req[20..23](i32)，[16]=Count(u8)。
/// </summary>
internal sealed class CITLGuildCntHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CITLGuildCntHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public byte Head => 0xFB;
    public byte? SubHead => 0xAB;
    public string Name => "CITLGuildCnt(0xFB/AB)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        // 原版无长度门、恒回 0x7D/04；短帧按缺字节=0 处理，不能静默丢包。
        string name = req.Length > 10 ? CharacterCore.ReadStr(req, 10, Math.Min(11, req.Length - 10)) : string.Empty;
        int count = 0;
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC WZ_ITL_GetGuildCnt ?";
            cmd.Parameters.Add(new OdbcParameter("@g", OdbcType.VarChar) { Value = name });
            using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                count = ItlUtil.ColI32(reader, "mEnterCount");
                _log.Info($"[{Name}] guild={name} count={count}");
            }
            else
            {
                _log.Warn($"[{Name}] no row (#2) → count=0");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error → count=0: {ex.Message}");
        }

        var payload = new byte[10];
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(2, 4), ItlUtil.ReadI32OrZero(req, 20));
        payload[6] = unchecked((byte)count);
        await connection.SendFrameAsync(0x7D, 0x04, payload, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] guild={name} count={count} → 0x7D/04 20B");
    }
}

/// <summary>
/// 0xFB/0xAC 用户参战次数查询（内联 case，<b>不在 296 主档</b>，照 case 体补齐）→ 回包 <b>0x7D/05</b>（20B，<b>恒回包</b>）。
///   EXEC WZ_ITL_GetUserEnterCnt '%s'(name@10)；取第 0 列 atoi（失败 → 0）。
///   回包: [12..15]=req[24..27](i32)，[16]=Count(u8)。
/// </summary>
internal sealed class CITLUserEnterCntHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CITLUserEnterCntHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public byte Head => 0xFB;
    public byte? SubHead => 0xAC;
    public string Name => "CITLUserEnterCnt(0xFB/AC)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        // 原版无长度门、恒回 0x7D/05；短帧按缺字节=0 处理。
        string name = req.Length > 10 ? CharacterCore.ReadStr(req, 10, Math.Min(11, req.Length - 10)) : string.Empty;
        int count = 0;
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC WZ_ITL_GetUserEnterCnt ?";
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
            using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                count = ItlUtil.ColI32ByIndex(reader, 0);
            }
            else
            {
                _log.Warn($"[{Name}] no row (#2) → count=0");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error → count=0: {ex.Message}");
        }

        var payload = new byte[10];
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(2, 4), ItlUtil.ReadI32OrZero(req, 24));
        payload[6] = unchecked((byte)count);
        await connection.SendFrameAsync(0x7D, 0x05, payload, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] user={name} count={count} → 0x7D/05 20B");
    }
}
