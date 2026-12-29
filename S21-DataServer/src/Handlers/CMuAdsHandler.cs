using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using System.Text;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CMuAds (实装 2026-09-05)。IDA 还原自原版 sub_140024150/140024250/1400243E0 (head=0xFD):
///   请求: [10..20]=AccountID [21..31]=Name [32..35]=值(i32)
///   0x00 加 Points: 无行 INSERT(Account,Name,BlockTime=0,Points=v) / 有行 UPDATE Points+=v。无回包
///   0x01 查 BlockTime: 回包 40B [32..35]=echo req32 [36..39]=BlockTime(无行=0)
///   0x02 写 BlockTime: 无行 INSERT(BlockTime=v,Points=0) / 有行 UPDATE BlockTime=v。无回包
/// </summary>
internal sealed class CMuAdsHandler : IDataHandler
{
    public byte Head => 0xFD;
    public byte? SubHead => _sub;
    public string Name => "CMuAds(0xFD/0x" + _sub.ToString("X2") + ")";

    private readonly byte _sub;
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CMuAdsHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _sub = sub; _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 36) { _log.Warn($"[{Name}] too short"); return; }
        GbkInit.Ensure();

        string account = CharacterCore.ReadStr(req, 10, 11);
        string name = CharacterCore.ReadStr(req, 21, 11);
        int value = BitConverter.ToInt32(req, 32);

        try
        {
            using var conn = _db.Create();
            if (_sub == 0x01)
            {
                int blockTime = 0;
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT BlockTime FROM MuAds WHERE Account=? AND Name=?";
                    cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                    cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
                    var r = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                    if (r is not null && r is not DBNull) blockTime = Convert.ToInt32(r);
                }
                await SendBlockTimeAsync(req, blockTime, connection, cancellationToken);
                _log.Info($"[{Name}] Account={account} Name={name} BlockTime={blockTime}");
                return;
            }
            bool exists;
            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                cmd.CommandText = "SELECT Points FROM MuAds WHERE Account=? AND Name=?";
                cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
                var r = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                exists = r is not null && r is not DBNull;
            }
            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                if (!exists)
                {
                    cmd.CommandText = _sub == 0x00
                        ? "INSERT INTO MuAds (Account,Name,BlockTime,Points) VALUES (?,?,0,?)"
                        : "INSERT INTO MuAds (Account,Name,BlockTime,Points) VALUES (?,?,?,0)";
                }
                else
                {
                    cmd.CommandText = _sub == 0x00
                        ? "UPDATE MuAds SET Points+=? WHERE Account=? AND Name=?"
                        : "UPDATE MuAds SET BlockTime=? WHERE Account=? AND Name=?";
                }
                cmd.Parameters.Add(new OdbcParameter("@v", OdbcType.Int) { Value = value });
                cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            _log.Info($"[{Name}] Account={account} Name={name} value={value} ({(exists ? "update" : "insert")})");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
            if (_sub == 0x01)
            {
                // 原版: 查询失败视为无行,仍回 BlockTime=0
                await SendBlockTimeAsync(req, 0, connection, cancellationToken);
                _log.Info($"[{Name}] db error fallback BlockTime=0");
            }
        }
    }

    private async Task SendBlockTimeAsync(byte[] req, int blockTime, ServerConnection connection, CancellationToken ct)
    {
        var resp = new byte[40];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), 40);
        resp[5] = 0xF9; resp[6] = 0x01; resp[8] = 0xFD;
        Array.Copy(req, 32, resp, 32, 4);
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(36, 4), blockTime);
        await connection.SendFrameAsDevsAsync(resp, 0xFD, 0x01, ct).ConfigureAwait(false);
    }
}
