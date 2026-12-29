using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CCustomReward (P1, 实装 2026-09-05)。IDA 还原自原版 sub_14001D940 (0xFD/0x55):
///   请求: Account(a2+10, 11B) Name(a2+32, 11B)
///   SELECT CustomRewardEveryday → 无则 INSERT(RewardStatus=1, GETDATE()) → 回 40B(新行标志@[39])
/// </summary>
internal sealed class CCustomRewardHandler : IDataHandler
{
    public byte Head => 0xFD;
    public byte? SubHead => 0x55;
    public string Name => "CCustomReward(0xFD/55)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CCustomRewardHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        if (packet.Length < 43) { _log.Warn($"[{Name}] too short"); return; }
        byte[] b = packet.ToArray();
        string account = System.Text.Encoding.GetEncoding("GBK").GetString(b, 10, 11).TrimEnd('\0');   // P1-1
        string name = System.Text.Encoding.GetEncoding("GBK").GetString(b, 32, 11).TrimEnd('\0');   // P1-1

        try
        {
            using var conn = _db.Create();
            byte isNew = 0;
            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                cmd.CommandText = "SELECT COUNT(*) FROM CustomRewardEveryday WHERE Account=? AND Name=?";
                AddP(cmd, account, OdbcType.VarChar);
                AddP(cmd, name, OdbcType.VarChar);
                int exists = Convert.ToInt32(await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
                if (exists == 0)
                {
                    isNew = 1;
                    using var ins = (OdbcCommand)conn.CreateCommand();
                    ins.CommandText = "INSERT INTO CustomRewardEveryday (Account,Name,RewardStatus,RewardDate) VALUES (?,?,1,GETDATE())";
                    AddP(ins, account, OdbcType.VarChar);
                    AddP(ins, name, OdbcType.VarChar);
                    await ins.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
            }
            var resp = new byte[40];
            resp[39] = isNew;
            await connection.SendFrameAsDevsAsync(resp, 0xFD, 0x55, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] Account={account} Name={name} isNew={isNew}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    private static void AddP(OdbcCommand cmd, object v, OdbcType t) =>
        cmd.Parameters.Add(new OdbcParameter("@" + Guid.NewGuid().ToString("N").Substring(0, 8), t) { Value = v });
}
