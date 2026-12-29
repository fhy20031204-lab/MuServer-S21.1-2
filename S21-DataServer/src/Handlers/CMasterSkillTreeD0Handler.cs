using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CMasterSkillTreeD0（实装 2026-09-14，替换 CEchoFrame/C0DFamily 占位）。
/// IDA 还原自主分发器 case 0x0D（按 pkt[6] 分支）:
///   0x0D/0x00 读 → sub_140056A80: SELECT * FROM MasterSkillTree WHERE CharacterIndex=%I64d
///     回 424B（回包头常量 n851968=0x000D0000，Size=424）:
///       [10..22][24..42]=请求回显（[23]/[43] 栈残留不写）
///       [44..47]=MasterLevel [48..51]=MasterPoint（列缺失→-1，NULL→0）
///       [52..55]=原版栈残留（实测恒 01000000）→ 按项目约定保持 0
///       [56..63]=MasterExperience(i64，atoi64，列缺失→-1)
///       [64..423]=hex解码(MasterSkill,360B)；无行→三值=0、blob 全 0xFF（仍回包）
///   0x0D/0x30 写 → sub_140056DD0: SELECT Name … 无行 INSERT / 有行 UPDATE，**无回包**
///     请求 424B: Name@23(null 结尾) MasterLevel@36(u32) MasterPoint@40(u32)
///               MasterExperience@48(i64) MasterSkill 360B@56 CharacterIndex@416(i64)
///   其它 sub：原版静默 return 1，不注册，交 Census 兜底。
///   注意与 0x0F/07·0x0F/08 的 MasterSkillTreeBack 区分（那是备份表、按 Name 键，见 CMasterSkillTreeHandler）。
/// </summary>
internal sealed class CMasterSkillTreeD0Handler : IDataHandler
{
    private readonly byte _sub;
    public byte Head => 0x0D;
    public byte? SubHead => _sub;
    public string Name => "CMasterSkillTreeD0(0x0D/0x" + _sub.ToString("X2") + ")";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CMasterSkillTreeD0Handler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _sub = sub;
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

        if (_sub == 0x00)
            await HandleRead(req, connection, cancellationToken).ConfigureAwait(false);
        else // 0x30 写
            await HandleWrite(req, cancellationToken).ConfigureAwait(false);
    }

    // ---- 读（sub=0x00，回 424B；成功/无行都回包）----
    private async Task HandleRead(byte[] req, ServerConnection connection, CancellationToken ct)
    {
        if (req.Length < 56) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }
        long characterIndex = BitConverter.ToInt64(req, 48);
        int masterLevel = 0, masterPoint = 0;
        long masterExperience = 0;
        var skill = new byte[360];
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT * FROM MasterSkillTree WHERE CharacterIndex=?";
            cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
            using var r = (OdbcDataReader)await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await r.ReadAsync(ct).ConfigureAwait(false))
            {
                // 原版无行路径: v30=0, v31=0, memset(v32, 0xFF, 0x168=360)
                Array.Fill(skill, (byte)0xFF);
            }
            else
            {
                masterLevel = QueryManagerCodec.ColumnAsInt(r, "MasterLevel");
                masterPoint = QueryManagerCodec.ColumnAsInt(r, "MasterPoint");
                masterExperience = QueryManagerCodec.ColumnAsInt64(r, "MasterExperience");
                QueryManagerCodec.HexDecodeColumn(r, "MasterSkill", skill);   // 列缺失→全 0
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
            Array.Fill(skill, (byte)0xFF);
        }

        var resp = new byte[424];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), 424);
        resp[5] = 0xF9;
        resp[6] = 0x00;     // n851968=0x000D0000 → [6]=sub [8]=head
        resp[8] = 0x0D;
        QueryManagerCodec.Echo(req, resp, 10, 12);
        QueryManagerCodec.Echo(req, resp, 12, 23);
        QueryManagerCodec.Echo(req, resp, 24, 43);   // [23]/[43] 残留不写
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(44, 4), masterLevel);
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(48, 4), masterPoint);
        // [52..55] 原版栈残留（实测 01000000）→ 保持 0
        BinaryPrimitives.WriteInt64LittleEndian(resp.AsSpan(56, 8), masterExperience);
        Buffer.BlockCopy(skill, 0, resp, 64, 360);
        await connection.SendFrameAsDevsAsync(resp, 0x0D, 0x00, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] read CharacterIndex={characterIndex} ML={masterLevel} MP={masterPoint} EXP={masterExperience}");
    }

    // ---- 写（sub=0x30，无回包）----
    private async Task HandleWrite(byte[] req, CancellationToken ct)
    {
        if (req.Length < 424) { _log.Warn($"[{Name}] write too short: {req.Length}"); return; }
        GbkInit.Ensure();
        string name = CharacterCore.ReadStr(req, 23, 13);
        int masterLevel = BitConverter.ToInt32(req, 36);
        int masterPoint = BitConverter.ToInt32(req, 40);
        long masterExperience = BitConverter.ToInt64(req, 48);
        long characterIndex = BitConverter.ToInt64(req, 416);
        var skill = new byte[360];
        Buffer.BlockCopy(req, 56, skill, 0, 360);

        try
        {
            using var conn = _db.Create();
            bool exists;
            using (var chk = (OdbcCommand)conn.CreateCommand())
            {
                chk.CommandText = "SELECT Name FROM MasterSkillTree WHERE CharacterIndex=?";
                chk.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
                var v = await chk.ExecuteScalarAsync(ct).ConfigureAwait(false);
                exists = v is not null && v is not DBNull;
            }
            using var cmd = (OdbcCommand)conn.CreateCommand();
            if (exists)
            {
                cmd.CommandText = "UPDATE MasterSkillTree SET MasterLevel=?,MasterPoint=?,MasterExperience=?,MasterSkill=? WHERE CharacterIndex=?";
                cmd.Parameters.Add(QueryManagerCodec.P("@l", OdbcType.Int, masterLevel));
                cmd.Parameters.Add(QueryManagerCodec.P("@p", OdbcType.Int, masterPoint));
                cmd.Parameters.Add(QueryManagerCodec.P("@e", OdbcType.BigInt, masterExperience));
                cmd.Parameters.Add(QueryManagerCodec.PBlob("@s", 360, skill));
                cmd.Parameters.Add(QueryManagerCodec.P("@c", OdbcType.BigInt, characterIndex));
            }
            else
            {
                cmd.CommandText = "INSERT INTO MasterSkillTree (Name,MasterLevel,MasterPoint,MasterExperience,MasterSkill,CharacterIndex) VALUES (?,?,?,?,?,?)";
                cmd.Parameters.Add(QueryManagerCodec.P("@n", OdbcType.VarChar, name));
                cmd.Parameters.Add(QueryManagerCodec.P("@l", OdbcType.Int, masterLevel));
                cmd.Parameters.Add(QueryManagerCodec.P("@p", OdbcType.Int, masterPoint));
                cmd.Parameters.Add(QueryManagerCodec.P("@e", OdbcType.BigInt, masterExperience));
                cmd.Parameters.Add(QueryManagerCodec.PBlob("@s", 360, skill));
                cmd.Parameters.Add(QueryManagerCodec.P("@c", OdbcType.BigInt, characterIndex));
            }
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            _log.Info($"[{Name}] write CharacterIndex={characterIndex} Name={name} ML={masterLevel} exists={exists}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");   // 原版 DS_SQLExec 失败静默
        }
    }
}
