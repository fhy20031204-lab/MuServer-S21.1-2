using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CPkLimitWrite (实装 2026-09-05)。IDA 还原自原版 sub_1400614A0 (head=0xFD, sub=0x31):
///   请求: [10..20]=AccountID [21..31]=Name [32]=PkLimitBlock(u8) [34..35]=PkLimitServerCode(u16)
///   行存在才 UPDATE Character SET PkLimitBlock,PkLimitServerCode。无回包。
///   (0xFD/30 的查询侧由 CPKLimitHandler 覆盖)
/// </summary>
internal sealed class CPkLimitWriteHandler : IDataHandler
{
    public byte Head => 0xFD;
    public byte? SubHead => 0x31;
    public string Name => "CPkLimitWrite(0xFD/0x31)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CPkLimitWriteHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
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
        byte block = req[32];
        ushort serverCode = (ushort)(req[34] | (req[35] << 8));

        try
        {
            using var conn = _db.Create();
            bool exists;
            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                cmd.CommandText = "SELECT * FROM Character WHERE AccountID=? AND Name=?";
                cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
                var r = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                exists = r is not null && r is not DBNull;
            }
            if (exists)
            {
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "UPDATE Character SET PkLimitBlock=?,PkLimitServerCode=? WHERE AccountID=? AND Name=?";
                cmd.Parameters.Add(new OdbcParameter("@b", OdbcType.TinyInt) { Value = block });
                cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = (int)serverCode });
                cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                _log.Info($"[{Name}] Account={account} Name={name} block={block} serverCode={serverCode}");
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}
