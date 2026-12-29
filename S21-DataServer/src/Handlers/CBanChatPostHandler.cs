using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CBanChatPost (实装 2026-09-05)。IDA 还原自原版 sub_1400244E0/140024610 (head=0xFD, sub=0x08/0x09):
///   请求: [10..20]=AccountID [21..31]=Name [32]=type(u8) [36..39]=BanTime(i32)
///   type=0: 按 Name 查行 → 无行 INSERT(Account,Name,BanTime) / 有行: BanTime==0 → DELETE(Account+Name), 否则 UPDATE BanTime
///   type=1: 直接 DELETE(Account+Name)
///   其他 type: 不动作。无回包(同原版)。
/// </summary>
internal sealed class CBanChatPostHandler : IDataHandler
{
    public byte Head => 0xFD;
    public byte? SubHead => _sub;
    public string Name => "CBanChatPost(0xFD/0x" + _sub.ToString("X2") + ")";

    private readonly byte _sub;
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CBanChatPostHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _sub = sub; _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 40) { _log.Warn($"[{Name}] too short"); return; }
        GbkInit.Ensure();

        string table = _sub == 0x08 ? "BanChatInfo" : "BanPostInfo";
        string account = CharacterCore.ReadStr(req, 10, 11);
        string name = CharacterCore.ReadStr(req, 21, 11);
        byte type = req[32];
        int banTime = BitConverter.ToInt32(req, 36);

        try
        {
            using var conn = (DbConnection)_db.Create();
            if (type == 1)
            {
                await SqlBind.ExecuteNonQueryAsync(conn, cancellationToken,
                    $"DELETE FROM {table} WHERE Account=? AND Name=?", account, name);
                _log.Info($"[{Name}] {table} DELETE Account={account} Name={name} (type=1)");
                return;
            }
            if (type != 0) return;

            bool exists;
            using (var cmd = (DbCommand)conn.CreateCommand())
            {
                // SELECT * 的“存在性”会被首列 NULL 骗成无行；COUNT(1) 恒回非 NULL 标量。
                cmd.CommandText = $"SELECT COUNT(1) FROM {table} WHERE Name=?";
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
                var r = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                exists = r is not null && r is not DBNull && Convert.ToInt32(r) > 0;
            }
            if (!exists)
            {
                await SqlBind.ExecuteNonQueryAsync(conn, cancellationToken,
                    $"INSERT INTO {table} (Account,Name,BanTime) VALUES (?,?,?)", account, name, banTime);
                _log.Info($"[{Name}] {table} INSERT Account={account} Name={name} BanTime={banTime}");
            }
            else if (banTime == 0)
            {
                await SqlBind.ExecuteNonQueryAsync(conn, cancellationToken,
                    $"DELETE FROM {table} WHERE Account=? AND Name=?", account, name);
                _log.Info($"[{Name}] {table} DELETE Account={account} Name={name} (BanTime=0)");
            }
            else
            {
                await SqlBind.ExecuteNonQueryAsync(conn, cancellationToken,
                    $"UPDATE {table} SET BanTime=? WHERE Account=? AND Name=?", banTime, account, name);
                _log.Info($"[{Name}] {table} UPDATE Account={account} Name={name} BanTime={banTime}");
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}
