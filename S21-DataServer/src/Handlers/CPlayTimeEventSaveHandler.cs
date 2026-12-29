using System.Buffers.Binary;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// <c>0x10/53</c> PlayTimeEvent 保存（原版 <c>sub_1400296E0</c> case 0x10 的 <c>case 0x53</c> 内联体）。
///
/// <code>
/// SELECT * FROM PlayTimeEvent WHERE CharacterIndex=i64@64
///   ├ 无行 → INSERT INTO PlayTimeEvent (account@10, name@21, roundPlay@40, roundComplete@44,
///   │                                   accumulateTime=i64@56, rewardState=**@44**, datePlay=GETDATE(), CharacterIndex@64)
///   └ 有行 → flag@36 != 0 ? UPDATE SET roundPlay@40,roundComplete@44,rewardState@48,accumulateTime@56 WHERE ci@64
///                          : UPDATE SET roundPlay@40,roundComplete@44,accumulateTime@56 WHERE ci@64
/// **无回帧**
/// </code>
/// ⚠ INSERT 的 <c>rewardState</c> 原版传的是 <c>*(_DWORD*)(v3+44)</c>（即 roundComplete），
/// **不是** <c>@48</c> —— 这是原版自身的复制粘贴瑕疵，照抄并在账上留痕；改「对」会与原版落库不一致。
/// </summary>
internal sealed class CPlayTimeEventSaveHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CPlayTimeEventSaveHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public byte Head => 0x10;
    public byte? SubHead => 0x53;
    public string Name => "CPlayTimeEventSave(0x10/53)";

    internal static (long Ci, string Account, string Name, int RoundPlay, int RoundComplete, int RewardState,
                     long AccumulateTime, byte Flag) ParseRequest(byte[] req)
        => (BinaryPrimitives.ReadInt64LittleEndian(req.AsSpan(64, 8)),
            CharacterCore.ReadStr(req, 10, 11),
            CharacterCore.ReadStr(req, 21, 11),
            BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(40, 4)),
            BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(44, 4)),
            BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(48, 4)),
            BinaryPrimitives.ReadInt64LittleEndian(req.AsSpan(56, 8)),
            req[36]);

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        if (req.Length < 72) { _log.Warn($"[{Name}] too short: {req.Length} < 72"); return; }

        var (ci, account, charName, roundPlay, roundComplete, rewardState, accumulateTime, flag) = ParseRequest(req);
        int insertRewardState = roundComplete;   // 原版瑕疵：INSERT 用 @44

        try
        {
            using var conn = _db.Create();
            bool hasRow = false;
            try
            {
                using var sel = (OdbcCommand)conn.CreateCommand();
                sel.CommandText = "SELECT * FROM PlayTimeEvent WHERE CharacterIndex=?";
                sel.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = ci });
                using var reader = await sel.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                hasRow = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _log.Warn($"[{Name}] SELECT PlayTimeEvent failed: {ex.Message}");
                hasRow = false;
            }

            using var cmd = (OdbcCommand)conn.CreateCommand();
            if (hasRow)
            {
                if (flag != 0)
                {
                    cmd.CommandText =
                        "UPDATE PlayTimeEvent SET roundPlay=?,roundComplete=?,rewardState=?,accumulateTime=? " +
                        "WHERE CharacterIndex=?";
                    cmd.Parameters.Add(new OdbcParameter("@p", OdbcType.Int) { Value = roundPlay });
                    cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.Int) { Value = roundComplete });
                    cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = rewardState });
                    cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.BigInt) { Value = accumulateTime });
                    cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.BigInt) { Value = ci });
                }
                else
                {
                    cmd.CommandText =
                        "UPDATE PlayTimeEvent SET roundPlay=?,roundComplete=?,accumulateTime=? WHERE CharacterIndex=?";
                    cmd.Parameters.Add(new OdbcParameter("@p", OdbcType.Int) { Value = roundPlay });
                    cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.Int) { Value = roundComplete });
                    cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.BigInt) { Value = accumulateTime });
                    cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.BigInt) { Value = ci });
                }
            }
            else
            {
                cmd.CommandText =
                    "INSERT INTO PlayTimeEvent (account,name,roundPlay,roundComplete,accumulateTime,rewardState," +
                    "datePlay,CharacterIndex) VALUES (?,?,?,?,?,?,GETDATE(),?)";
                cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = charName });
                cmd.Parameters.Add(new OdbcParameter("@p", OdbcType.Int) { Value = roundPlay });
                cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.Int) { Value = roundComplete });
                cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.BigInt) { Value = accumulateTime });
                cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = insertRewardState });
                cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.BigInt) { Value = ci });
            }
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        _log.Info($"[{Name}] CharacterIndex={ci} roundPlay={roundPlay} roundComplete={roundComplete} flag={flag} (no reply)");
    }
}
