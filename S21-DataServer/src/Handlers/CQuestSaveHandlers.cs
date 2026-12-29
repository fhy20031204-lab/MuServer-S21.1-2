using System.Buffers.Binary;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// <c>0x10/41</c> MuQuestInfo 批量保存（原版 <c>sub_1400296E0</c> case 0x10 的 <c>case 0x41</c> 内联体）。
///
/// <para>★ 旧账把它记成「无 SQL · 合理」，实测这一段是**循环 probe-then-write**：</para>
/// <code>
/// count = u16@34；条目 24B 自 [48] 起：Chapter i32@+0 · QuestIndex i32@+4 · State i32@+8 · Objective i32@+12 · Repeat i32@+16
/// 每条：SELECT * FROM MuQuestInfo WHERE CharacterIndex=i64@40 AND QuestIndex=i32@(24i+52)
///       无行 → INSERT (Account@12, Name@23, Chapter, QuestIndex, State, Objective, Repeat, CharacterIndex)
///       有行 → UPDATE MuQuestInfo SET QuestState, QuestObjective, QuestRepeatCycleCount WHERE CharacterIndex AND QuestIndex
/// **无回帧**
/// </code>
/// </summary>
internal sealed class CQuestInfoSaveHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CQuestInfoSaveHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public byte Head => 0x10;
    public byte? SubHead => 0x41;
    public string Name => "CQuestInfoSave(0x10/41)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        // i64 CharacterIndex@40 要读 8B ⇒ 至少 48B；旧守卫写 40，40..47B 的包会在下行 AsSpan(40,8) 抛越界。
        if (req.Length < 48) { _log.Warn($"[{Name}] too short: {req.Length} < 48"); return; }

        int count = BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(34, 2));
        long characterIndex = BinaryPrimitives.ReadInt64LittleEndian(req.AsSpan(40, 8));
        string account = CharacterCore.ReadStr(req, 12, 11);
        string charName = CharacterCore.ReadStr(req, 23, 11);

        try
        {
            using var conn = _db.Create();
            for (int i = 0; i < count; i++)
            {
                int b = 24 * i + 48;
                if (req.Length < b + 20)
                {
                    _log.Warn($"[{Name}] truncated at entry {i}/{count}");
                    break;
                }
                int chapter = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(b, 4));
                int questIndex = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(b + 4, 4));
                int state = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(b + 8, 4));
                int objective = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(b + 12, 4));
                int repeat = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(b + 16, 4));

                // ★ 每条 entry 的 SELECT + UPDATE/INSERT 逐条独立：写失败只丢本条并 WARN，后面的条目继续。
                //   SELECT 失败仍按「无行」继续走 INSERT（原实现语义；读取瞬时故障不得丢进度）。
                try
                {
                    bool hasRow;
                    try
                    {
                        using var sel = (OdbcCommand)conn.CreateCommand();
                        sel.CommandText = "SELECT * FROM MuQuestInfo WHERE CharacterIndex=? AND QuestIndex=?";
                        sel.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
                        sel.Parameters.Add(new OdbcParameter("@q", OdbcType.Int) { Value = questIndex });
                        using var reader = await sel.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                        hasRow = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _log.Warn($"[{Name}] SELECT MuQuestInfo[{i}] failed: {ex.Message}");
                        hasRow = false;
                    }

                    using var cmd = (OdbcCommand)conn.CreateCommand();
                    if (hasRow)
                    {
                        cmd.CommandText =
                            "UPDATE MuQuestInfo SET QuestState=?,QuestObjective=?,QuestRepeatCycleCount=? " +
                            "WHERE CharacterIndex=? AND QuestIndex=?";
                        cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = state });
                        cmd.Parameters.Add(new OdbcParameter("@o", OdbcType.Int) { Value = objective });
                        cmd.Parameters.Add(new OdbcParameter("@r", OdbcType.Int) { Value = repeat });
                        cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
                        cmd.Parameters.Add(new OdbcParameter("@q", OdbcType.Int) { Value = questIndex });
                    }
                    else
                    {
                        cmd.CommandText =
                            "INSERT INTO MuQuestInfo (Account,Name,QuestChapter,QuestIndex,QuestState,QuestObjective," +
                            "QuestRepeatCycleCount,CharacterIndex) VALUES (?,?,?,?,?,?,?,?)";
                        cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                        cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = charName });
                        cmd.Parameters.Add(new OdbcParameter("@ch", OdbcType.Int) { Value = chapter });
                        cmd.Parameters.Add(new OdbcParameter("@q", OdbcType.Int) { Value = questIndex });
                        cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = state });
                        cmd.Parameters.Add(new OdbcParameter("@o", OdbcType.Int) { Value = objective });
                        cmd.Parameters.Add(new OdbcParameter("@r", OdbcType.Int) { Value = repeat });
                        cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
                    }
                    await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _log.Warn($"[{Name}] entry {i}/{count} save failed: {ex.Message}");
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        _log.Info($"[{Name}] CharacterIndex={characterIndex} count={count} (no reply)");
    }
}

/// <summary>
/// <c>0x10/81</c> QuestGuide 保存（原版 case 0x10 的 <c>case 0x81</c> 内联体）。
/// <code>
/// SELECT * FROM QuestGuide WHERE CharacterIndex=i64@48
///   ├ 无行 → INSERT INTO QuestGuide (Account@12, Name@23, QuestIndex@36, QuestState@40, QuestObjetiveCount@44, CharacterIndex@48)
///   └ 有行 → UPDATE QuestGuide SET QuestIndex, QuestState, QuestObjetiveCount WHERE CharacterIndex
/// **无回帧**
/// </code>
/// ⚠ 列名 <c>QuestObjetiveCount</c> 的拼写错误是**原版如此**，照抄勿改（改了就查不到列）。
/// </summary>
internal sealed class CQuestGuideSaveHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CQuestGuideSaveHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public byte Head => 0x10;
    public byte? SubHead => 0x81;
    public string Name => "CQuestGuideSave(0x10/81)";

    internal static (long CharacterIndex, string Account, string Name, int QuestIndex, int State, int Objective)
        ParseRequest(byte[] req)
        => (BinaryPrimitives.ReadInt64LittleEndian(req.AsSpan(48, 8)),
            CharacterCore.ReadStr(req, 12, 11),
            CharacterCore.ReadStr(req, 23, 11),
            BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(36, 4)),
            BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(40, 4)),
            BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(44, 4)));

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        if (req.Length < 56) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }

        var (characterIndex, account, charName, questIndex, state, objective) = ParseRequest(req);

        try
        {
            using var conn = _db.Create();
            bool hasRow = false;
            try
            {
                using var sel = (OdbcCommand)conn.CreateCommand();
                sel.CommandText = "SELECT * FROM QuestGuide WHERE CharacterIndex=?";
                sel.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
                using var reader = await sel.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                hasRow = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _log.Warn($"[{Name}] SELECT QuestGuide failed: {ex.Message}");
                hasRow = false;
            }

            using var cmd = (OdbcCommand)conn.CreateCommand();
            if (hasRow)
            {
                cmd.CommandText =
                    "UPDATE QuestGuide SET QuestIndex=?,QuestState=?,QuestObjetiveCount=? WHERE CharacterIndex=?";
                cmd.Parameters.Add(new OdbcParameter("@q", OdbcType.Int) { Value = questIndex });
                cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = state });
                cmd.Parameters.Add(new OdbcParameter("@o", OdbcType.Int) { Value = objective });
                cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
            }
            else
            {
                cmd.CommandText =
                    "INSERT INTO QuestGuide (Account,Name,QuestIndex,QuestState,QuestObjetiveCount,CharacterIndex) " +
                    "VALUES (?,?,?,?,?,?)";
                cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = charName });
                cmd.Parameters.Add(new OdbcParameter("@q", OdbcType.Int) { Value = questIndex });
                cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = state });
                cmd.Parameters.Add(new OdbcParameter("@o", OdbcType.Int) { Value = objective });
                cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
            }
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        _log.Info($"[{Name}] CharacterIndex={characterIndex} QuestIndex={questIndex} (no reply)");
    }
}
