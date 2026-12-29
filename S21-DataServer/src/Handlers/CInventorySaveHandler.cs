using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CInventorySave（实装 2026-09-14，A 档手工项）。IDA 还原自主分发器 case 0x31（无 sub 分流，不回包）:
///   请求: [12..22]=AccountID(11B) [23..33]=Name(11B) [34..6008]=Inventory blob(5975B)
///   原版 feature-45 门控（sub_14007CBA0(&cfg,45)）→ 与 CCharacterSaveHandler 的
///   HasInventoryCoint 列探测等价：Character.InventoryCoint 列存在时，
///     UPDATE Character SET Inventory=?,InventoryCoint=? WHERE AccountID='%s' AND Name='%s'
///     （第二 blob 1673B @6009）；列不存在 →
///     UPDATE Character SET Inventory=? WHERE AccountID='%s' AND Name='%s'
/// </summary>
internal sealed class CInventorySaveHandler : IDataHandler
{
    public byte Head => 0x31;
    public byte? SubHead => null;
    public string Name => "CInventorySave(0x31)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CInventorySaveHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    private bool? _hasInventoryCoint;

    /// <summary>与 CCharacterSaveHandler.HasInventoryCoint 同一 feature-45 门控（列存在性探测，进程内缓存）。</summary>
    private bool HasInventoryCoint(IDbConnection conn)
    {
        if (_hasInventoryCoint is bool cached) return cached;
        using var cmd = (OdbcCommand)conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME='Character' AND COLUMN_NAME='InventoryCoint'";
        var v = cmd.ExecuteScalar();
        bool value = Convert.ToInt32(v) > 0;
        _hasInventoryCoint = value;
        return value;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 6009) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }
        GbkInit.Ensure();

        string account = CharacterCore.ReadStr(req, 12, 11);
        string name = CharacterCore.ReadStr(req, 23, 11);
        var inv = new byte[5975];
        Buffer.BlockCopy(req, 34, inv, 0, 5975);

        try
        {
            using var conn = _db.Create();
            bool hasCoint = HasInventoryCoint(conn);
            bool includeCoint = hasCoint && req.Length >= 7682;
            if (hasCoint && !includeCoint)
            {
                _log.Warn($"[{Name}] coint tail short ({req.Length} < 7682) — write Inventory only");
            }
            using var cmd = (OdbcCommand)conn.CreateCommand();
            if (includeCoint)
            {
                var coint = new byte[1673];
                Buffer.BlockCopy(req, 6009, coint, 0, 1673);
                cmd.CommandText = "UPDATE Character SET Inventory=?,InventoryCoint=? WHERE AccountID=? AND Name=?";
                cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.VarBinary, 5975) { Value = inv });
                cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.VarBinary, 1673) { Value = coint });
            }
            else
            {
                cmd.CommandText = "UPDATE Character SET Inventory=? WHERE AccountID=? AND Name=?";
                cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.VarBinary, 5975) { Value = inv });
            }
            cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] Account={account} Name={name} coint={hasCoint}");
        }
        catch (Exception ex) { _log.Warn($"[{Name}] db error: {ex.Message}"); }
    }
}
