using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CGuildWarLog (实装 2026-09-05)。IDA 还原自原版 sub_140024740 (head=0xFD, sub=0x50):
///   请求: [10..20]=GuildWinName [21..31]=GuildLoseName [32..33]=ScoreWin(u16)
///         [34..35]=ScoreLose(u16) [36..37]=AddGuildScore(u16) [38]=ExitType(u8)
///   INSERT INTO GuildWarLog (...含 GetDate())。无回包。
/// </summary>
internal sealed class CGuildWarLogHandler : IDataHandler
{
    public byte Head => 0xFD;
    public byte? SubHead => 0x50;
    public string Name => "CGuildWarLog(0xFD/0x50)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CGuildWarLogHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 39) { _log.Warn($"[{Name}] too short"); return; }
        GbkInit.Ensure();

        string winName = CharacterCore.ReadStr(req, 10, 11);
        string loseName = CharacterCore.ReadStr(req, 21, 11);
        int scoreWin = req[32] | (req[33] << 8);
        int scoreLose = req[34] | (req[35] << 8);
        int addScore = req[36] | (req[37] << 8);
        byte exitType = req[38];

        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "INSERT INTO GuildWarLog (GuildWinName,ScoreWin,GuildLoseName,ScoreLose,AddGuildScore,ExitType,Date) VALUES (?,?,?,?,?,?,GETDATE())";
            cmd.Parameters.Add(new OdbcParameter("@w", OdbcType.VarChar) { Value = winName });
            cmd.Parameters.Add(new OdbcParameter("@sw", OdbcType.Int) { Value = scoreWin });
            cmd.Parameters.Add(new OdbcParameter("@l", OdbcType.VarChar) { Value = loseName });
            cmd.Parameters.Add(new OdbcParameter("@sl", OdbcType.Int) { Value = scoreLose });
            cmd.Parameters.Add(new OdbcParameter("@as", OdbcType.Int) { Value = addScore });
            cmd.Parameters.Add(new OdbcParameter("@e", OdbcType.TinyInt) { Value = exitType });
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] win={winName}({scoreWin}) lose={loseName}({scoreLose}) add={addScore} exit={exitType}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}
