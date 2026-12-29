using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CPetItemSave（实装 2026-09-14，A 档手工项）。IDA 还原自主分发器 case 0x34（无 sub 分流，不回包）:
///   条目数=req[23](u8)，条目 12B 步长自 [24]（原版 v250=3*(i+2) → 4*v250 = 12i+24）:
///     serial=req[24+12i](i32) Pet_Level=req[28+12i](u8) Pet_Exp=req[32+12i](i32)
///   每条 probe SELECT ItemSerial FROM T_PetItem_Info WHERE ItemSerial=?
///     无行 INSERT (serial,level,exp) / 有行 UPDATE Pet_Level,Pet_Exp WHERE ItemSerial
/// </summary>
internal sealed class CPetItemSaveHandler : IDataHandler
{
    public byte Head => 0x34;
    public byte? SubHead => null;
    public string Name => "CPetItemSave(0x34)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CPetItemSaveHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 24) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }

        int count = req[23];
        try
        {
            using var conn = _db.Create();
            for (int i = 0; i < count; i++)
            {
                int off = 24 + 12 * i;
                if (off + 12 > req.Length) break;
                int serial = BitConverter.ToInt32(req, off);
                byte level = req[off + 4];
                int exp = BitConverter.ToInt32(req, off + 8);
                bool exists;
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT ItemSerial FROM T_PetItem_Info WHERE ItemSerial=?";
                    cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = serial });
                    using var r = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    exists = await r.ReadAsync(cancellationToken).ConfigureAwait(false);
                }
                using var up = (OdbcCommand)conn.CreateCommand();
                if (exists)
                {
                    up.CommandText = "UPDATE T_PetItem_Info SET Pet_Level=?,Pet_Exp=? WHERE ItemSerial=?";
                    up.Parameters.Add(new OdbcParameter("@l", OdbcType.TinyInt) { Value = level });
                    up.Parameters.Add(new OdbcParameter("@e", OdbcType.Int) { Value = exp });
                    up.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = serial });
                }
                else
                {
                    up.CommandText = "INSERT INTO T_PetItem_Info (ItemSerial,Pet_Level,Pet_Exp) VALUES (?,?,?)";
                    up.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = serial });
                    up.Parameters.Add(new OdbcParameter("@l", OdbcType.TinyInt) { Value = level });
                    up.Parameters.Add(new OdbcParameter("@e", OdbcType.Int) { Value = exp });
                }
                await up.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            _log.Info($"[{Name}] saved {count} pet item(s)");
        }
        catch (Exception ex) { _log.Warn($"[{Name}] db error: {ex.Message}"); }
    }
}
