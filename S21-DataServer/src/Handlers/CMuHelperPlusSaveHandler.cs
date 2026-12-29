using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// MuHelperPlus 存盘 (0x17/0x32)。IDA: 主分发器 0x1400296E0 内联 <c>case 0x17</c> 的
///   <c>switch(pkt[6]) → case 0x32</c>，先 <c>SELECT * FROM MuHelperPlus WHERE CharacterIndex=pkt[56]</c>：
///   无行(查询失败/SQLFetch==100) → INSERT INTO MuHelperPlus (Account,Name,MainIndex,HuntingZone,
///   HuntingElement,DieCount,SetUpPartyMatching,NoPartyMatching,CharacterIndex)；
///   有行 → UPDATE … SET 六个 int 字段 … WHERE CharacterIndex。纯写侧、**不回包**。
/// 字段偏移：acct pkt[10] / name pkt[21] / MainIndex pkt[32] / HuntingZone pkt[36] /
///   HuntingElement pkt[40] / DieCount pkt[44] / SetUpPartyMatching pkt[48] / NoPartyMatching pkt[52] /
///   CharacterIndex pkt[56]（均小端；帧定长 64B，已用真实帧回读验证）。
/// 2026-09-12 缺口重盘 ★ 第一优先项之一。
/// </summary>
internal sealed class CMuHelperPlusSaveHandler : IDataHandler
{
    public byte Head => 0x17;
    public byte? SubHead => 0x32;
    public string Name => "CMuHelperPlusSave(0x17/32)";

    private const int AcctOff = 10, NameOff = 21, F0 = 32, CiOff = 56, MinLen = 64;

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CMuHelperPlusSaveHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < MinLen) { _log.Warn($"[{Name}] too short ({req.Length}<{MinLen})"); return; }

        string acct = LoginChainUtil.ReadStr(req, AcctOff, NameOff - AcctOff);
        string name = LoginChainUtil.ReadStr(req, NameOff, F0 - NameOff);
        int mainIndex = BitConverter.ToInt32(req, 32);
        int huntingZone = BitConverter.ToInt32(req, 36);
        int huntingElement = BitConverter.ToInt32(req, 40);
        int dieCount = BitConverter.ToInt32(req, 44);
        int setUpPm = BitConverter.ToInt32(req, 48);
        int noPm = BitConverter.ToInt32(req, 52);
        long ci = BitConverter.ToInt64(req, CiOff);

        try
        {
            using var conn = _db.Create();
            bool exists;
            using (var chk = (OdbcCommand)conn.CreateCommand())
            {
                chk.CommandText = "SELECT * FROM MuHelperPlus WHERE CharacterIndex=?";
                chk.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = ci });
                using var rdr = await chk.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                exists = await rdr.ReadAsync(cancellationToken).ConfigureAwait(false);
            }

            using var cmd = (OdbcCommand)conn.CreateCommand();
            if (exists)
            {
                cmd.CommandText = "UPDATE MuHelperPlus SET MainIndex=?,HuntingZone=?,HuntingElement=?,DieCount=?,SetUpPartyMatching=?,NoPartyMatching=? WHERE CharacterIndex=?";
                AddInt(cmd, "@m", mainIndex); AddInt(cmd, "@hz", huntingZone); AddInt(cmd, "@he", huntingElement);
                AddInt(cmd, "@d", dieCount); AddInt(cmd, "@spm", setUpPm); AddInt(cmd, "@npm", noPm);
                cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = ci });
            }
            else
            {
                cmd.CommandText = "INSERT INTO MuHelperPlus (Account,Name,MainIndex,HuntingZone,HuntingElement,DieCount,SetUpPartyMatching,NoPartyMatching,CharacterIndex) VALUES (?,?,?,?,?,?,?,?,?)";
                cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar, 11) { Value = acct });
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar, 11) { Value = name });
                AddInt(cmd, "@m", mainIndex); AddInt(cmd, "@hz", huntingZone); AddInt(cmd, "@he", huntingElement);
                AddInt(cmd, "@d", dieCount); AddInt(cmd, "@spm", setUpPm); AddInt(cmd, "@npm", noPm);
                cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = ci });
            }
            int rows = await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] acct={acct} name={name} ci={ci} [{mainIndex},{huntingZone},{huntingElement},{dieCount},{setUpPm},{noPm}] {(exists ? "UPDATE" : "INSERT")} rows={rows} no reply");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    private static void AddInt(OdbcCommand cmd, string n, int v) =>
        cmd.Parameters.Add(new OdbcParameter(n, OdbcType.Int) { Value = v });
}
