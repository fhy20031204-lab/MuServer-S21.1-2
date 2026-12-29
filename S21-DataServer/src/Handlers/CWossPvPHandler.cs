using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using System.Text;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CWossPvP (实装 2026-09-05)。IDA 还原自原版 sub_1400698B0/14006A400 (head=0xFD, sub=0x51/0x52):
///   0x51 房间信息: 请求 Room@12(i32)。SELECT * WossPvPRegistrationInfo WHERE Room
///     无行 → 不回包(同原版);有行 → 196B:
///     [12..15]=Room [16..47]=BattleName(32B) [48..58]=BattlePassword(11B)
///     [60..63]=ReqReset [64..67]=ReqSTR [68..71]=ReqAGI [72..75]=ReqVIT [76..79]=ReqENE [80..83]=ReqCMD
///     [84+11k]=TeamName1_1..1_5 [139+11k]=TeamName2_1..2_5(各 11B)
///   0x52 结算: 请求 Room@12 WinnerTeam@16;胜方 killcounts 5×i32(胜1:@20 胜2:@96)
///     胜方 names 5×11B(胜1:@40 胜2:@116);ScoreTeam1@172 ScoreTeam2@176 RewardPoint@180
///     流程: 逐名 upsert WossPvPBattleReward(KillCount+=kc,Points+=rp) → DELETE FROM WossPvPRegistrationInfo
///           → INSERT WossPvPBattleLog(空名槽以 "NONE" 填充,常量取自原版 0x1400A08DC)。无回包。
/// </summary>
internal sealed class CWossPvPHandler : IDataHandler
{
    private const int Total = 196;
    private static readonly byte[] NoneSlot = "NONE\0\0\0\0\0\0\0"u8.ToArray();

    public byte Head => 0xFD;
    public byte? SubHead => _sub;
    public string Name => "CWossPvP(0xFD/0x" + _sub.ToString("X2") + ")";

    private readonly byte _sub;
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CWossPvPHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _sub = sub; _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        GbkInit.Ensure();

        try
        {
            using var conn = _db.Create();
            if (_sub == 0x51) { await QueryRoomAsync(req, conn, connection, cancellationToken); return; }
            await SettleAsync(req, conn, cancellationToken);
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    private async Task QueryRoomAsync(byte[] req, IDbConnection conn, ServerConnection connection, CancellationToken ct)
    {
        if (req.Length < 16) { _log.Warn($"[{Name}] too short"); return; }
        int room = BitConverter.ToInt32(req, 12);
        using (var cmd = (OdbcCommand)conn.CreateCommand())
        {
            cmd.CommandText = "SELECT * FROM WossPvPRegistrationInfo WHERE Room=?";
            cmd.Parameters.Add(new OdbcParameter("@r", OdbcType.Int) { Value = room });
            using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                _log.Info($"[{Name}] room {room} not found (no response, 同原版)");
                return;
            }
            var resp = new byte[Total];
            resp[0] = 0x38;
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), Total);
            resp[5] = 0xF9; resp[6] = 0x51; resp[8] = 0xFD;
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(12, 4), (int)CharacterCore.ColI64(reader, "Room", -1));
            WriteCol(resp, 16, 32, reader, "BattleName");
            WriteCol(resp, 48, 11, reader, "BattlePassword");
            WriteI32Col(resp, 60, reader, "BattleReqReset");
            WriteI32Col(resp, 64, reader, "BattleReqSTR");
            WriteI32Col(resp, 68, reader, "BattleReqAGI");
            WriteI32Col(resp, 72, reader, "BattleReqVIT");
            WriteI32Col(resp, 76, reader, "BattleReqENE");
            WriteI32Col(resp, 80, reader, "BattleReqCMD");
            for (int k = 0; k < 5; k++)
            {
                WriteCol(resp, 84 + 11 * k, 11, reader, $"BattleTeamName1_{k + 1}");
                WriteCol(resp, 139 + 11 * k, 11, reader, $"BattleTeamName2_{k + 1}");
            }
            await connection.SendFrameAsDevsAsync(resp, 0xFD, 0x51, ct).ConfigureAwait(false);   // 原版硬编码 sub=0x51
            _log.Info($"[{Name}] room={room} info sent (196B)");
        }
    }

    private async Task SettleAsync(byte[] req, IDbConnection conn, CancellationToken ct)
    {
        if (req.Length < 184) { _log.Warn($"[{Name}] too short"); return; }
        int winner = BitConverter.ToInt32(req, 16);
        int kcBase = winner == 2 ? 96 : 20;
        int nameBase = winner == 2 ? 116 : 40;
        int rewardPoint = BitConverter.ToInt32(req, 180);

        for (int i = 0; i < 5; i++)
        {
            string name = CharacterCore.ReadStr(req, nameBase + 11 * i, 11);
            if (name.Length < 3) continue;
            int kc = BitConverter.ToInt32(req, kcBase + 4 * i);
            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                cmd.CommandText = "SELECT Name FROM WossPvPBattleReward WHERE Name=?";
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
                var r = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                bool exists = r is not null && r is not DBNull;
                cmd.CommandText = exists
                    ? "UPDATE WossPvPBattleReward SET KillCount+=?,Points+=?,Date=GETDATE() WHERE Name=?"
                    : "INSERT INTO WossPvPBattleReward (Name,KillCount,Points,Date) VALUES (?,?,?,GETDATE())";
                cmd.Parameters.Clear();
                if (exists)
                {
                    cmd.Parameters.Add(new OdbcParameter("@k", OdbcType.Int) { Value = kc });
                    cmd.Parameters.Add(new OdbcParameter("@p", OdbcType.Int) { Value = rewardPoint });
                    cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
                }
                else
                {
                    cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
                    cmd.Parameters.Add(new OdbcParameter("@k", OdbcType.Int) { Value = kc });
                    cmd.Parameters.Add(new OdbcParameter("@p", OdbcType.Int) { Value = rewardPoint });
                }
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
        }

        using (var cmd = (OdbcCommand)conn.CreateCommand())
        {
            cmd.CommandText = "DELETE FROM WossPvPRegistrationInfo";
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        // BattleLog: 空名槽(长度<3)以 "NONE" 填充、对应击杀清零(原版 0x1400A08DC 常量)
        byte[] names1 = NormalizeNames(req, 40);
        byte[] scores1 = NormalizeScores(req, 20, 40);
        byte[] names2 = NormalizeNames(req, 116);
        byte[] scores2 = NormalizeScores(req, 96, 116);
        using (var cmd = (OdbcCommand)conn.CreateCommand())
        {
            cmd.CommandText = "INSERT INTO WossPvPBattleLog (Room,WinnerTeam,TeamNames1,TeamScores1,TeamNames2,TeamScores2,ScoreTeam1,ScoreTeam2,RewardPoint,Date) VALUES (?,?,?,?,?,?,?,?,?,GETDATE())";
            cmd.Parameters.Add(new OdbcParameter("@r", OdbcType.Int) { Value = BitConverter.ToInt32(req, 12) });
            cmd.Parameters.Add(new OdbcParameter("@w", OdbcType.Int) { Value = winner });
            cmd.Parameters.Add(new OdbcParameter("@n1", OdbcType.VarBinary) { Value = names1 });
            cmd.Parameters.Add(new OdbcParameter("@s1", OdbcType.VarBinary) { Value = scores1 });
            cmd.Parameters.Add(new OdbcParameter("@n2", OdbcType.VarBinary) { Value = names2 });
            cmd.Parameters.Add(new OdbcParameter("@s2", OdbcType.VarBinary) { Value = scores2 });
            cmd.Parameters.Add(new OdbcParameter("@st1", OdbcType.Int) { Value = BitConverter.ToInt32(req, 172) });
            cmd.Parameters.Add(new OdbcParameter("@st2", OdbcType.Int) { Value = BitConverter.ToInt32(req, 176) });
            cmd.Parameters.Add(new OdbcParameter("@rp", OdbcType.Int) { Value = rewardPoint });
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        _log.Info($"[{Name}] settled winner={winner} rewardPoint={rewardPoint}, registration cleared");
    }

    private static byte[] NormalizeNames(byte[] req, int baseOff)
    {
        var buf = new byte[55];
        for (int i = 0; i < 5; i++)
        {
            int len = 0;
            while (len < 11 && baseOff + len < req.Length && req[baseOff + len] != 0) len++;
            if (len < 3)
            {
                Array.Copy(NoneSlot, 0, buf, 11 * i, 11);
            }
            else
            {
                Array.Copy(req, baseOff, buf, 11 * i, 11);
            }
        }
        return buf;
    }

    /// <summary>名字槽长度&lt;3 → 对应击杀数清零(与原版内存归一化一致)。</summary>
    private static byte[] NormalizeScores(byte[] req, int baseOff, int nameBase)
    {
        var buf = new byte[20];
        for (int i = 0; i < 5; i++)
        {
            int len = 0;
            while (len < 11 && nameBase + len < req.Length && req[nameBase + len] != 0) len++;
            int v = len < 3 ? 0 : BitConverter.ToInt32(req, baseOff + 4 * i);
            BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(4 * i, 4), v);
        }
        return buf;
    }

    private static void WriteCol(byte[] resp, int off, int len, IDataRecord reader, string col)
    {
        try
        {
            int i = reader.GetOrdinal(col);
            if (reader.IsDBNull(i)) return;
            byte[] b = reader.GetValue(i) as byte[] ?? Encoding.ASCII.GetBytes(Convert.ToString(reader[i]) ?? string.Empty);
            Array.Copy(b, 0, resp, off, Math.Min(len, b.Length));
        }
        catch { }
    }

    private static void WriteI32Col(byte[] resp, int off, IDataRecord reader, string col)
    {
        try
        {
            int i = reader.GetOrdinal(col);
            if (!reader.IsDBNull(i))
                BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(off, 4), Convert.ToInt32(reader[i]));
        }
        catch { }
    }
}
