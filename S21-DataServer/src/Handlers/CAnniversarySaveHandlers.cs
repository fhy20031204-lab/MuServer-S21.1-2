using System.Buffers.Binary;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// <c>0x10/56</c> AnniversaryEventReward 批量保存（原版 <c>sub_1400296E0</c> case 0x10 的 <c>case 0x56</c> 内联体）。
/// <code>
/// count = u16@24；条目 8B 自 [40] 起：RewardLevel i32@+0 · RewardState i32@+4；AccountIndex i64@32；Account@12
/// 每条：SELECT * FROM AnniversaryEventReward WHERE AccountIndex=? AND RewardLevel=?
///       无行 → INSERT (Account,RewardLevel,RewardState,RewardData=GETDATE(),AccountIndex)
///       有行 → UPDATE AnniversaryEventReward SET RewardState=?,RewardData=GETDATE() WHERE AccountIndex=? AND RewardLevel=?
/// **无回帧**
/// </code>
/// </summary>
internal sealed class CAnniversaryRewardSaveHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CAnniversaryRewardSaveHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public byte Head => 0x10;
    public byte? SubHead => 0x56;
    public string Name => "CAnniversaryRewardSave(0x10/56)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        if (req.Length < 40) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }

        int count = BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(24, 2));
        long accountIndex = BinaryPrimitives.ReadInt64LittleEndian(req.AsSpan(32, 8));
        string account = CharacterCore.ReadStr(req, 12, 11);

        try
        {
            using var conn = _db.Create();
            for (int i = 0; i < count; i++)
            {
                int b = 40 + 8 * i;
                if (req.Length < b + 8)
                {
                    _log.Warn($"[{Name}] truncated at entry {i}/{count}");
                    break;
                }
                int level = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(b, 4));
                int state = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(b + 4, 4));

                bool hasRow = false;
                try
                {
                    using var sel = (OdbcCommand)conn.CreateCommand();
                    sel.CommandText = "SELECT * FROM AnniversaryEventReward WHERE AccountIndex=? AND RewardLevel=?";
                    sel.Parameters.Add(new OdbcParameter("@i", OdbcType.BigInt) { Value = accountIndex });
                    sel.Parameters.Add(new OdbcParameter("@l", OdbcType.Int) { Value = level });
                    using var reader = await sel.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    hasRow = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _log.Warn($"[{Name}] SELECT[{i}] failed: {ex.Message}");
                    hasRow = false;
                }

                using var cmd = (OdbcCommand)conn.CreateCommand();
                if (hasRow)
                {
                    cmd.CommandText =
                        "UPDATE AnniversaryEventReward SET RewardState=?,RewardData=GETDATE() " +
                        "WHERE AccountIndex=? AND RewardLevel=?";
                    cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = state });
                    cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.BigInt) { Value = accountIndex });
                    cmd.Parameters.Add(new OdbcParameter("@l", OdbcType.Int) { Value = level });
                }
                else
                {
                    cmd.CommandText =
                        "INSERT INTO AnniversaryEventReward (Account,RewardLevel,RewardState,RewardData,AccountIndex) " +
                        "VALUES (?,?,?,GETDATE(),?)";
                    cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                    cmd.Parameters.Add(new OdbcParameter("@l", OdbcType.Int) { Value = level });
                    cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = state });
                    cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.BigInt) { Value = accountIndex });
                }
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        _log.Info($"[{Name}] AccountIndex={accountIndex} count={count} (no reply)");
    }
}

/// <summary>
/// <c>0x10/57</c> AnniversaryEvent 批量保存（原版 case 0x10 的 <c>case 0x57</c> 内联体）。
/// <code>
/// count = u16@24；条目 **32B** 自 [40] 起：QuestIndex@+0 · QuestState@+4 · QuestObjectiveCount@+8 ·
///                                        StartTime i64@+16 · EndTime i64@+24
/// AccountIndex i64@32；Account@12
/// 每条：SELECT * FROM AnniversaryEvent WHERE AccountIndex=? AND QuestIndex=?
///       无行 → INSERT (Account,QuestIndex,QuestState,QuestObjectiveCount,StartTime,EndTime,AccountIndex)
///       有行 → UPDATE AnniversaryEvent SET QuestState=?,QuestObjectiveCount=? WHERE AccountIndex=? AND QuestIndex=?
/// **无回帧**
/// </code>
/// </summary>
internal sealed class CAnniversaryQuestSaveHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CAnniversaryQuestSaveHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public byte Head => 0x10;
    public byte? SubHead => 0x57;
    public string Name => "CAnniversaryQuestSave(0x10/57)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        if (req.Length < 40) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }

        int count = BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(24, 2));
        long accountIndex = BinaryPrimitives.ReadInt64LittleEndian(req.AsSpan(32, 8));
        string account = CharacterCore.ReadStr(req, 12, 11);

        try
        {
            using var conn = _db.Create();
            for (int i = 0; i < count; i++)
            {
                int b = 40 + 32 * i;
                if (req.Length < b + 32)
                {
                    _log.Warn($"[{Name}] truncated at entry {i}/{count}");
                    break;
                }
                int questIndex = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(b, 4));
                int state = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(b + 4, 4));
                int objective = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(b + 8, 4));
                long startTime = BinaryPrimitives.ReadInt64LittleEndian(req.AsSpan(b + 16, 8));
                long endTime = BinaryPrimitives.ReadInt64LittleEndian(req.AsSpan(b + 24, 8));

                bool hasRow = false;
                try
                {
                    using var sel = (OdbcCommand)conn.CreateCommand();
                    sel.CommandText = "SELECT * FROM AnniversaryEvent WHERE AccountIndex=? AND QuestIndex=?";
                    sel.Parameters.Add(new OdbcParameter("@i", OdbcType.BigInt) { Value = accountIndex });
                    sel.Parameters.Add(new OdbcParameter("@q", OdbcType.Int) { Value = questIndex });
                    using var reader = await sel.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    hasRow = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _log.Warn($"[{Name}] SELECT[{i}] failed: {ex.Message}");
                    hasRow = false;
                }

                using var cmd = (OdbcCommand)conn.CreateCommand();
                if (hasRow)
                {
                    cmd.CommandText =
                        "UPDATE AnniversaryEvent SET QuestState=?,QuestObjectiveCount=? " +
                        "WHERE AccountIndex=? AND QuestIndex=?";
                    cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = state });
                    cmd.Parameters.Add(new OdbcParameter("@o", OdbcType.Int) { Value = objective });
                    cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.BigInt) { Value = accountIndex });
                    cmd.Parameters.Add(new OdbcParameter("@q", OdbcType.Int) { Value = questIndex });
                }
                else
                {
                    cmd.CommandText =
                        "INSERT INTO AnniversaryEvent (Account,QuestIndex,QuestState,QuestObjectiveCount," +
                        "StartTime,EndTime,AccountIndex) VALUES (?,?,?,?,?,?,?)";
                    cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                    cmd.Parameters.Add(new OdbcParameter("@q", OdbcType.Int) { Value = questIndex });
                    cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = state });
                    cmd.Parameters.Add(new OdbcParameter("@o", OdbcType.Int) { Value = objective });
                    cmd.Parameters.Add(new OdbcParameter("@st", OdbcType.BigInt) { Value = startTime });
                    cmd.Parameters.Add(new OdbcParameter("@en", OdbcType.BigInt) { Value = endTime });
                    cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.BigInt) { Value = accountIndex });
                }
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        _log.Info($"[{Name}] AccountIndex={accountIndex} count={count} (no reply)");
    }
}
