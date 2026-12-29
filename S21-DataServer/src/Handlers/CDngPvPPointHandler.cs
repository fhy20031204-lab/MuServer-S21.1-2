using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CDngPvPPoint (实装 2026-09-05)。IDA 还原自原版 sub_1400422B0 (head=0xFD, sub=0x07):
///   请求: [12..15]=echo字段 [16..26]=AccountID [27..37]=Name [40..43]=点数增量(i32,负值按 0)
///   SELECT * DngPvP(Account+Name) → 无行 INSERT(Account,Name,Point=delta) / 有行 Point+=delta
///   回包 20B: [12..15]=echo req12 [16..19]=结算后的 Point
/// </summary>
internal sealed class CDngPvPPointHandler : IDataHandler
{
    public byte Head => 0xFD;
    public byte? SubHead => 0x07;
    public string Name => "CDngPvPPoint(0xFD/0x07)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CDngPvPPointHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 44) { _log.Warn($"[{Name}] too short"); return; }
        GbkInit.Ensure();

        string account = CharacterCore.ReadStr(req, 16, 11);
        string name = CharacterCore.ReadStr(req, 27, 11);
        int delta = BitConverter.ToInt32(req, 40);
        if (delta < 0) delta = 0; // 原版: v7 = v6>=0 ? v6 : 0

        int point = delta;
        try
        {
            using var conn = _db.Create();
            bool exists;
            int current = 0;
            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                cmd.CommandText = "SELECT Point FROM DngPvP WHERE Account=? AND Name=?";
                cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
                var r = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                exists = r is not null && r is not DBNull;
                if (exists) current = Convert.ToInt32(r);
            }
            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                if (!exists)
                {
                    cmd.CommandText = "INSERT INTO DngPvP (Account,Name,Point) VALUES (?,?,?)";
                    cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                    cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
                    cmd.Parameters.Add(new OdbcParameter("@p", OdbcType.Int) { Value = point });
                }
                else
                {
                    point = current + delta;
                    cmd.CommandText = "UPDATE DngPvP SET Point=? WHERE Account=? AND Name=?";
                    cmd.Parameters.Add(new OdbcParameter("@p", OdbcType.Int) { Value = point });
                    cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                    cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
                }
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            _log.Info($"[{Name}] Account={account} Name={name} delta={delta} point={point}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        var resp = new byte[20];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), 20);
        resp[5] = 0xF9; resp[6] = 0x07; resp[8] = 0xFD;
        Array.Copy(req, 12, resp, 12, 4);
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(16, 4), point);
        await connection.SendFrameAsDevsAsync(resp, 0xFD, 0x07, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] resp point={point}");
    }
}
