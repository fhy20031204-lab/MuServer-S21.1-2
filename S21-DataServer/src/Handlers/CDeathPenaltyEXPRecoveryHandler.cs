using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CDeathPenaltyEXPRecovery (P2, 实装 2026-09-05)。IDA 还原自原版 sub_1400268A0(读)/140026B70(写)。
/// ⚠ 2026-10-24 F 轮 R-lane 定案：这两个原版函数的真实归属是 head 0xF2 的 sub 0x05(读)/0x06(写)
///   （分发器 sub_1400296E0 case 0xF2 体），并非本类注册的 (0xF1,0xF2)/(0xF1,0xF9) —— 后两者是
///   原版 headmap 不存在的死键，已于 DataServerHost.cs 注销；真实流量由 (0xF2,通配)
///   CMonsterSoulConverterHandler 承接。本类保留为备用实现，不再注册。
///   原版语义：写 sub: CharacterIndex@48, UseCnt@56(i32), LastTime@64(i64), RecoveryList@72(160B) → SELECT 无则 INSERT 有则 UPDATE
///   读分支: SELECT → 回 RecoveryList blob
/// </summary>
internal sealed class CDeathPenaltyEXPRecoveryHandler : IDataHandler
{
    private readonly byte _sub;
    public byte Head => 0xF1;
    public byte? SubHead => _sub;
    public string Name => "CDeathPenaltyEXP(0xF1/" + _sub.ToString("X2") + ")";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CDeathPenaltyEXPRecoveryHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _sub = sub; _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        if (packet.Length < 80) { _log.Warn($"[{Name}] too short"); return; }
        byte[] b = packet.ToArray();
        long characterIndex = BitConverter.ToInt64(b, 48);

        try
        {
            using var conn = _db.Create();
            if (_sub == 0xF2)
            {
                string account = System.Text.Encoding.GetEncoding("GBK").GetString(b, 12, 11).TrimEnd('\0');   // P1-1
                string name = System.Text.Encoding.GetEncoding("GBK").GetString(b, 32, 11).TrimEnd('\0');   // P1-1
                int useCnt = BitConverter.ToInt32(b, 56);
                long lastTime = BitConverter.ToInt64(b, 64);
                byte[] list = packet.Length >= 232 ? b[72..232] : new byte[160];
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    cmd.CommandText =
                        "UPDATE DeathExpRecovery SET FreeRecoveryUseCnt=?,FreeRecoveryUseLastTime=?,RecoveryList=? WHERE CharacterIndex=?; " +
                        "IF @@ROWCOUNT=0 INSERT INTO DeathExpRecovery (Account,Name,CharacterIndex,FreeRecoveryUseCnt,FreeRecoveryUseLastTime,RecoveryList) VALUES (?,?,?,?,?,?)";
                    cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.Int) { Value = useCnt });
                    cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.BigInt) { Value = lastTime });
                    cmd.Parameters.Add(new OdbcParameter("@l", OdbcType.VarBinary) { Value = list });
                    cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = characterIndex });
                    cmd.Parameters.Add(new OdbcParameter("@ia", OdbcType.VarChar) { Value = account });
                    cmd.Parameters.Add(new OdbcParameter("@in", OdbcType.VarChar) { Value = name });
                    cmd.Parameters.Add(new OdbcParameter("@ici", OdbcType.BigInt) { Value = characterIndex });
                    cmd.Parameters.Add(new OdbcParameter("@ic", OdbcType.Int) { Value = useCnt });
                    cmd.Parameters.Add(new OdbcParameter("@it", OdbcType.BigInt) { Value = lastTime });
                    cmd.Parameters.Add(new OdbcParameter("@il", OdbcType.VarBinary) { Value = list });
                    await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
                _log.Info($"[{Name}] upsert CharacterIndex={characterIndex} useCnt={useCnt}");
            }
            else
            {
                byte[] list = new byte[160];
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT RecoveryList FROM DeathExpRecovery WHERE CharacterIndex=?";
                    cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = characterIndex });
                    var r = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                    if (r is byte[] bl) Array.Copy(bl, list, Math.Min(160, bl.Length));
                }
                // payload = list(160B)。旧实现 Array.Copy(list,0,resp,8,160) 从 [8] 起写，直接覆盖 head；
            // 且帧长只有 168B 却想装 160B payload（正确应为 10+160=170B）。
            await connection.SendFrameAsync(0xF1, 0x00, list, cancellationToken).ConfigureAwait(false);
                _log.Info($"[{Name}] read CharacterIndex={characterIndex}");
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}
