using System.Buffers.Binary;
using System.Data.Common;
using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// <c>0x0C/30</c> QuestKillCount 保存（原版 <c>sub_1400296E0</c> 的 <c>case 0xC</c> 写支；
/// 伪码 <c>ida_pseudo/ds_pseudo/shard_000.json :: 0x1400296E0</c> 行 847-906）。
///
/// <code>
/// sub=req[6]==0x30（伪码 n48 != 48 直接 return 1）：
/// Name=req+23(11B) · QuestIndex=i32@36 · MonsterClass1..5=i32@40/44/48/52/56
///                    · KillCount1..5=i32@60/64/68/72/76 · CharacterIndex=i64@80
/// SELECT Name FROM QuestKillCount WHERE CharacterIndex=?（查询失败时终止本次写入）
///   ├ 无行 → INSERT INTO QuestKillCount (Name,QuestIndex,MonsterClass1,KillCount1,…,CharacterIndex)
///   └ 有行 → UPDATE QuestKillCount SET QuestIndex=?,MonsterClass1=?,KillCount1=?,… WHERE CharacterIndex=?
/// **无回帧**（伪码末尾 goto LABEL_182，只关游标；旧实现走读路径多回一帧 88B）
/// </code>
/// </summary>
internal sealed class CQuestKillCountSaveHandler : IDataHandler
{
    internal readonly record struct Request(
        string Name,
        int QuestIndex,
        int MonsterClass1, int KillCount1,
        int MonsterClass2, int KillCount2,
        int MonsterClass3, int KillCount3,
        int MonsterClass4, int KillCount4,
        int MonsterClass5, int KillCount5,
        long CharacterIndex);

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CQuestKillCountSaveHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public byte Head => 0x0C;
    public byte? SubHead => 0x30;
    public string Name => "CQuestKillCountSave(0x0C/30)";

    /// <summary>纯函数，偏移照伪码 case 0xC 的 13 个 SQL 实参（供台架钉住 36/40..79/80）。</summary>
    internal static Request ParseRequest(byte[] req)
        => new(
            CharacterCore.ReadStr(req, 23, 11),
            BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(36, 4)),
            BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(40, 4)),
            BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(60, 4)),
            BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(44, 4)),
            BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(64, 4)),
            BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(48, 4)),
            BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(68, 4)),
            BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(52, 4)),
            BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(72, 4)),
            BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(56, 4)),
            BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(76, 4)),
            BinaryPrimitives.ReadInt64LittleEndian(req.AsSpan(80, 8)));

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        cancellationToken.ThrowIfCancellationRequested();

        byte[] req = packet.ToArray();
        if (req.Length < 88) { _log.Warn($"[{Name}] too short: {req.Length} < 88"); return; }

        Request p = ParseRequest(req);

        try
        {
            using var conn = _db.Create();
            using DbTransaction transaction = (DbTransaction)conn.BeginTransaction(IsolationLevel.Serializable);

            bool hasRow;
            using (DbCommand sel = (DbCommand)conn.CreateCommand())
            {
                sel.Transaction = transaction;
                // 先认领该角色键，避免两个 SERIALIZABLE 读者同时升级写锁造成死锁。
                sel.CommandText = "SELECT Name FROM QuestKillCount WITH (UPDLOCK,HOLDLOCK) WHERE CharacterIndex=?";
                sel.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = p.CharacterIndex });
                using var reader = await sel.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                hasRow = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            }

            using DbCommand cmd = (DbCommand)conn.CreateCommand();
            cmd.Transaction = transaction;
            if (hasRow)
            {
                cmd.CommandText =
                    "UPDATE QuestKillCount SET QuestIndex=?,MonsterClass1=?,KillCount1=?,MonsterClass2=?,KillCount2=?," +
                    "MonsterClass3=?,KillCount3=?,MonsterClass4=?,KillCount4=?,MonsterClass5=?,KillCount5=? " +
                    "WHERE CharacterIndex=?";
                cmd.Parameters.Add(new OdbcParameter("@q", OdbcType.Int) { Value = p.QuestIndex });
                cmd.Parameters.Add(new OdbcParameter("@m1", OdbcType.Int) { Value = p.MonsterClass1 });
                cmd.Parameters.Add(new OdbcParameter("@k1", OdbcType.Int) { Value = p.KillCount1 });
                cmd.Parameters.Add(new OdbcParameter("@m2", OdbcType.Int) { Value = p.MonsterClass2 });
                cmd.Parameters.Add(new OdbcParameter("@k2", OdbcType.Int) { Value = p.KillCount2 });
                cmd.Parameters.Add(new OdbcParameter("@m3", OdbcType.Int) { Value = p.MonsterClass3 });
                cmd.Parameters.Add(new OdbcParameter("@k3", OdbcType.Int) { Value = p.KillCount3 });
                cmd.Parameters.Add(new OdbcParameter("@m4", OdbcType.Int) { Value = p.MonsterClass4 });
                cmd.Parameters.Add(new OdbcParameter("@k4", OdbcType.Int) { Value = p.KillCount4 });
                cmd.Parameters.Add(new OdbcParameter("@m5", OdbcType.Int) { Value = p.MonsterClass5 });
                cmd.Parameters.Add(new OdbcParameter("@k5", OdbcType.Int) { Value = p.KillCount5 });
                cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = p.CharacterIndex });
            }
            else
            {
                cmd.CommandText =
                    "INSERT INTO QuestKillCount (Name,QuestIndex,MonsterClass1,KillCount1,MonsterClass2,KillCount2," +
                    "MonsterClass3,KillCount3,MonsterClass4,KillCount4,MonsterClass5,KillCount5,CharacterIndex) " +
                    "VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?)";
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = p.Name });
                cmd.Parameters.Add(new OdbcParameter("@q", OdbcType.Int) { Value = p.QuestIndex });
                cmd.Parameters.Add(new OdbcParameter("@m1", OdbcType.Int) { Value = p.MonsterClass1 });
                cmd.Parameters.Add(new OdbcParameter("@k1", OdbcType.Int) { Value = p.KillCount1 });
                cmd.Parameters.Add(new OdbcParameter("@m2", OdbcType.Int) { Value = p.MonsterClass2 });
                cmd.Parameters.Add(new OdbcParameter("@k2", OdbcType.Int) { Value = p.KillCount2 });
                cmd.Parameters.Add(new OdbcParameter("@m3", OdbcType.Int) { Value = p.MonsterClass3 });
                cmd.Parameters.Add(new OdbcParameter("@k3", OdbcType.Int) { Value = p.KillCount3 });
                cmd.Parameters.Add(new OdbcParameter("@m4", OdbcType.Int) { Value = p.MonsterClass4 });
                cmd.Parameters.Add(new OdbcParameter("@k4", OdbcType.Int) { Value = p.KillCount4 });
                cmd.Parameters.Add(new OdbcParameter("@m5", OdbcType.Int) { Value = p.MonsterClass5 });
                cmd.Parameters.Add(new OdbcParameter("@k5", OdbcType.Int) { Value = p.KillCount5 });
                cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = p.CharacterIndex });
            }
            int affected = await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (affected == 0)
            {
                transaction.Rollback();
                _log.Warn($"[{Name}] save affected no rows: CharacterIndex={p.CharacterIndex} QuestIndex={p.QuestIndex}");
                return;
            }
            transaction.Commit();
            if (affected > 0)
                _log.Info($"[{Name}] CharacterIndex={p.CharacterIndex} QuestIndex={p.QuestIndex} saved rows={affected} (no reply)");
            else
                _log.Info($"[{Name}] CharacterIndex={p.CharacterIndex} QuestIndex={p.QuestIndex} write completed; row count unavailable (no reply)");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}
