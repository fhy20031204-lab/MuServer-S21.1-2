using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CMasterSkillTree（实装 2026-09-14，替换原占位。类名沿用旧账，实际承担 0x0F/07 写侧）。
/// IDA 还原自原版 sub_14005DC50 (head=0x0F, sub=0x07):
///   请求: Name@23(null 结尾) MasterLevel@36(u32) MasterPoint@40(u32)
///         MasterExperience@48(i64) MasterSkill 360B@56
///   SQL:  SELECT Name FROM MasterSkillTreeBack WHERE Name='%s'   ← **按 Name 键，不是 CharacterIndex**
///   无行 INSERT INTO MasterSkillTreeBack (Name,MasterLevel,MasterPoint,MasterExperience,MasterSkill)
///        VALUES ('%s',%d,%d,%I64d,?) ；有行 UPDATE …SET …,MasterSkill=? WHERE Name='%s'。**无回包**。
///   blob 以 SQL_C_BINARY 绑 SQL_VARCHAR（服务端隐式转 hex 文本，读侧 0x0F/08 经 sub_1400621D0 还原）。
///   （0x0F/08 读侧已由 CFamily0FHandlers 实装；本类只承担 0x0F/07 写侧。）
/// </summary>
internal sealed class CMasterSkillTreeHandler : IDataHandler
{
    public byte Head => 0x0F;
    public byte? SubHead => 0x07;
    public string Name => "CMasterSkillTree(0x0F/0x07)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CMasterSkillTreeHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        // Blob 360B 自 [56] 起 ⇒ 尾字节 415；旧门 56 会让 56..415B 的帧在 BlockCopy 处抛异常。
        const int RequiredLength = 56 + 360;
        if (req.Length < RequiredLength) { _log.Warn($"[{Name}] too short: {req.Length} < {RequiredLength}"); return; }
        GbkInit.Ensure();

        string name = CharacterCore.ReadStr(req, 23, 13);
        int masterLevel = BitConverter.ToInt32(req, 36);
        int masterPoint = BitConverter.ToInt32(req, 40);
        long masterExperience = BitConverter.ToInt64(req, 48);
        var skill = new byte[360];
        Buffer.BlockCopy(req, 56, skill, 0, 360);

        try
        {
            using var conn = _db.Create();
            bool exists;
            using (var chk = (OdbcCommand)conn.CreateCommand())
            {
                chk.CommandText = "SELECT Name FROM MasterSkillTreeBack WHERE Name=?";
                chk.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
                var v = await chk.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                exists = v is not null && v is not DBNull;
            }
            using var cmd = (OdbcCommand)conn.CreateCommand();
            if (exists)
            {
                cmd.CommandText = "UPDATE MasterSkillTreeBack SET MasterLevel=?,MasterPoint=?,MasterExperience=?,MasterSkill=? WHERE Name=?";
                cmd.Parameters.Add(QueryManagerCodec.P("@l", OdbcType.Int, masterLevel));
                cmd.Parameters.Add(QueryManagerCodec.P("@p", OdbcType.Int, masterPoint));
                cmd.Parameters.Add(QueryManagerCodec.P("@e", OdbcType.BigInt, masterExperience));
                cmd.Parameters.Add(QueryManagerCodec.PBlob("@s", 360, skill));
                cmd.Parameters.Add(QueryManagerCodec.P("@n2", OdbcType.VarChar, name));
            }
            else
            {
                cmd.CommandText = "INSERT INTO MasterSkillTreeBack (Name,MasterLevel,MasterPoint,MasterExperience,MasterSkill) VALUES (?,?,?,?,?)";
                cmd.Parameters.Add(QueryManagerCodec.P("@n", OdbcType.VarChar, name));
                cmd.Parameters.Add(QueryManagerCodec.P("@l", OdbcType.Int, masterLevel));
                cmd.Parameters.Add(QueryManagerCodec.P("@p", OdbcType.Int, masterPoint));
                cmd.Parameters.Add(QueryManagerCodec.P("@e", OdbcType.BigInt, masterExperience));
                cmd.Parameters.Add(QueryManagerCodec.PBlob("@s", 360, skill));
            }
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] Name={name} ML={masterLevel} MP={masterPoint} EXP={masterExperience} exists={exists}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");   // 原版 DS_SQLExec 失败静默
        }
    }
}
