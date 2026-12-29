using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CRestoreItemCheck (实装 2026-09-05)。IDA 还原自原版 sub_14005D1B0 (head=0xFD, sub=0x28):
///   找回物品·单角色校验。请求: [12..15]=echo [16..26]=请求方AccountID [27..37]=角色名
///                          [38..48]=密码 [49]=echo字节
///   流程: SELECT * Character(Name) → 无行=1;AccountID==请求方=4(自己的角色);
///         MEMB_INFO(memb___id=角色Account) 无行=2;memb__pwd 与请求密码 strcmp → 相等=0 / 不等=3
///   回包 20B: [12..15]=echo req12 [16]=echo req49 [17]=result
/// </summary>
internal sealed class CRestoreItemCheckHandler : IDataHandler
{
    public byte Head => 0xFD;
    public byte? SubHead => 0x28;
    public string Name => "CRestoreItemCheck(0xFD/0x28)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CRestoreItemCheckHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 50) { _log.Warn($"[{Name}] too short"); return; }
        GbkInit.Ensure();

        string reqAccount = CharacterCore.ReadStr(req, 16, 11);
        string charName = CharacterCore.ReadStr(req, 27, 11);
        string password = CharacterCore.ReadStr(req, 38, 11);
        byte result;

        try
        {
            using var conn = _db.Create();
            string charAccount;
            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                cmd.CommandText = "SELECT AccountID FROM Character WHERE Name=?";
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = charName });
                var r = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                if (r is null || r is DBNull)
                {
                    await SendRespAsync(req, 1, connection, cancellationToken);
                    _log.Warn($"[{Name}] char dont exist [Name:{charName}]");
                    return;
                }
                charAccount = Convert.ToString(r) ?? string.Empty;
            }
            if (string.Equals(reqAccount, charAccount, StringComparison.OrdinalIgnoreCase))
            {
                await SendRespAsync(req, 4, connection, cancellationToken);
                _log.Info($"[{Name}] own character [Name:{charName}] result=4");
                return;
            }
            string dbPwd;
            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                cmd.CommandText = "SELECT memb__pwd FROM MEMB_INFO WHERE memb___id=?";
                cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.VarChar) { Value = charAccount });
                var r = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                dbPwd = r is null || r is DBNull ? string.Empty : Convert.ToString(r) ?? string.Empty;
                if (r is null || r is DBNull)
                {
                    await SendRespAsync(req, 2, connection, cancellationToken);
                    _log.Warn($"[{Name}] account not in MEMB_INFO [{charAccount}] result=2");
                    return;
                }
            }
            result = string.CompareOrdinal(dbPwd, password) == 0 ? (byte)0 : (byte)3;
            _log.Info($"[{Name}] Name={charName} Account={charAccount} result={result}");
            await SendRespAsync(req, result, connection, cancellationToken);
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
            await SendRespAsync(req, 1, connection, cancellationToken);
        }
    }

    private static async Task SendRespAsync(byte[] req, byte result, ServerConnection connection, CancellationToken ct)
    {
        var resp = new byte[20];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), 20);
        resp[5] = 0xF9; resp[6] = 0x28; resp[8] = 0xFD;
        Array.Copy(req, 12, resp, 12, 4);
        resp[16] = req[49];
        resp[17] = result;
        await connection.SendFrameAsDevsAsync(resp, 0xFD, 0x28, ct).ConfigureAwait(false);
    }
}
