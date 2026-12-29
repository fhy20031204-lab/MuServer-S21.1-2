using System.Data;
using System.Data.Odbc;
using System.Text;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// COptionDataSave (实装 2026-09-05)。IDA 还原自原版 sub_140023F30 (head=0x33, 无 sub):
///   请求: [23..33]=Name [34..53]=SkillKey(20B blob) [54]=GameOption [55]=Qkey [56]=Wkey
///         [57]=Ekey [58]=ChatWindow [59]=Rkey [60..63]=QWERLevel(i32) [64]=ChangeSkin
///         [72..79]=CharacterIndex(i64)
///   SELECT Name FROM OptionData WHERE CharacterIndex → 无则 INSERT(11列) / 有则 UPDATE(9列)。无回包。
/// </summary>
internal sealed class COptionDataSaveHandler : IDataHandler
{
    public byte Head => 0x33;
    public byte? SubHead => null;
    public string Name => "COptionDataSave(0x33)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public COptionDataSaveHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] b = packet.ToArray();
        if (b.Length < 80) { _log.Warn($"[{Name}] too short"); return; }
        GbkInit.Ensure();
        var gbk = Encoding.GetEncoding("GBK");

        string name = CharacterCore.ReadStr(b, 23, 11);
        byte[] skillKey = b.Length >= 54 ? b[34..54] : Array.Empty<byte>();
        long charIndex = BitConverter.ToInt64(b, 72);

        try
        {
            using var conn = _db.Create();
            bool exists;
            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                cmd.CommandText = "SELECT Name FROM OptionData WHERE CharacterIndex=?";
                cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.BigInt) { Value = charIndex });
                var r = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                exists = r is not null && r is not DBNull;
            }
            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                if (exists)
                {
                    cmd.CommandText =
                        "UPDATE OptionData SET SkillKey=?,GameOption=?,Qkey=?,Wkey=?,Ekey=?,ChatWindow=?,Rkey=?," +
                        "QWERLevel=?,ChangeSkin=? WHERE CharacterIndex=?";
                }
                else
                {
                    cmd.CommandText =
                        "INSERT INTO OptionData (Name,SkillKey,GameOption,Qkey,Wkey,Ekey,ChatWindow,Rkey,QWERLevel,ChangeSkin,CharacterIndex) " +
                        "VALUES (?,?,?,?,?,?,?,?,?,?,?)";
                }
                void P(object v, OdbcType t) =>
                    cmd.Parameters.Add(new OdbcParameter("@" + cmd.Parameters.Count, t) { Value = v });
                if (!exists) P(name, OdbcType.VarChar);
                P(skillKey, OdbcType.VarBinary);
                P(b[54], OdbcType.TinyInt);   // GameOption
                P(b[55], OdbcType.TinyInt);   // Qkey
                P(b[56], OdbcType.TinyInt);   // Wkey
                P(b[57], OdbcType.TinyInt);   // Ekey
                P(b[58], OdbcType.TinyInt);   // ChatWindow
                P(b[59], OdbcType.TinyInt);   // Rkey
                P(BitConverter.ToInt32(b, 60), OdbcType.Int); // QWERLevel
                P(b[64], OdbcType.TinyInt);   // ChangeSkin
                P(charIndex, OdbcType.BigInt);
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            _log.Info($"[{Name}] {(exists ? "UPDATE" : "INSERT")} Name={name} CharIndex={charIndex}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}
