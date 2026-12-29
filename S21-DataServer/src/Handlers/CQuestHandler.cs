using System.Data.Common;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// <c>0x0C/00</c> QuestKillCount 读侧（原版 <c>sub_140062400</c>，由 <c>sub_1400296E0</c> 的
/// <c>case 0xC</c> 在 <c>pkt[6]==0</c> 时调用；<c>pkt[6]==0x30</c> 是写侧
/// <c>CQuestKillCountSaveHandler</c>，伪码末尾只关游标、不回帧）。
///
/// <para>★ 2026-10-24（P1-2，G2 实证 <c>ds_all_functions.c:65369-65591</c>）整支重写：</para>
/// <list type="bullet">
/// <item>SQL = <c>SELECT * FROM QuestKillCount WHERE CharacterIndex=%I64d</c> —— **没有** QuestIndex
///   谓词（旧实现多加 <c>AND QuestIndex=?</c>），列按**列名**取（QuestIndex/MonsterClass1..5/KillCount1..5）。</item>
/// <item>回帧恒 88B：<c>[10..11]=req[10..11]</c>、<c>[12..22]=req[12..22]</c>、<c>[24..42]=req[24..42]</c>、
///   <b>[44..47]=QuestIndex</b>、<b>[48..67]=MonsterClass1..5</b>（5×i32）、<b>[68..87]=KillCount1..5</b>。</item>
/// <item>无行/SQL 失败 ⇒ MonsterClass1..5 与 QuestIndex 全 <c>0xFFFFFFFF</c>、KillCount1..5 全 0
///   （原版失败分支逐字段清位，**不是** [10]=1）。</item>
/// <item>写侧 <c>CQuestKillCountSaveHandler</c> 写满 11 列 ⇒ 旧读支只回 2/5 组槽 = 写进去读不回来。</item>
/// </list>
/// </summary>
internal sealed class CQuestHandler : IDataHandler
{
    public byte Head => 0x0C;
    public byte? SubHead => 0x00;
    public string Name => "CQuestKillCountQuery(0x0C/00)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CQuestHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        cancellationToken.ThrowIfCancellationRequested();
        if (packet.Length < 56) { _log.Warn($"[{Name}] too short"); return; }
        byte[] b = packet.ToArray();
        // 请求布局：QuestIndex u16@[10..11]（回显）、CharacterIndex i64@[48..55]（卡包尾）。
        long characterIndex = BitConverter.ToInt64(b, 48);

        int questIndex = -1;
        int[] monsterClass = { -1, -1, -1, -1, -1 };
        int[] killCount = { 0, 0, 0, 0, 0 };
        bool hasRow = false;
        try
        {
            using var conn = _db.Create();
            using DbCommand cmd = (DbCommand)conn.CreateCommand();
            // 原版逐字：SELECT * FROM QuestKillCount WHERE CharacterIndex=%I64d（无 QuestIndex 谓词）。
            cmd.CommandText = "SELECT * FROM QuestKillCount WHERE CharacterIndex=?";
            AddP(cmd, characterIndex, OdbcType.BigInt);
            using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                int parsedQuestIndex = ColI32ByName(reader, "QuestIndex");
                var parsedMonsterClass = new int[5];
                var parsedKillCount = new int[5];
                for (int i = 0; i < 5; i++)
                {
                    parsedMonsterClass[i] = ColI32ByName(reader, "MonsterClass" + (i + 1));
                    parsedKillCount[i] = ColI32ByName(reader, "KillCount" + (i + 1));
                }
                questIndex = parsedQuestIndex;
                Array.Copy(parsedMonsterClass, monsterClass, 5);
                Array.Copy(parsedKillCount, killCount, 5);
                hasRow = true;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
        if (!hasRow)
        {
            // 原版失败/无行分支：QuestIndex/MonsterClass* = -1，KillCount* = 0。
            questIndex = -1;
            Array.Fill(monsterClass, -1);
            Array.Fill(killCount, 0);
        }

        var resp = new byte[88];
        resp[0] = 0x38;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), 88);
        resp[5] = 0xF9; resp[6] = 0x00; resp[8] = 0x0C;
        // 头部回显：[10..22]、[24..42]（原版 local_7e/local_7c..uStack_61/local_68 段）。
        if (b.Length >= 43) Array.Copy(b, 10, resp, 10, 13);
        if (b.Length >= 43) Array.Copy(b, 24, resp, 24, 19);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(44, 4), questIndex);
        for (int i = 0; i < 5; i++)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(48 + i * 4, 4), monsterClass[i]);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(68 + i * 4, 4), killCount[i]);
        }
        await connection.SendFrameAsDevsAsync(resp, 0x0C, 0x00, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] query CharacterIndex={characterIndex} hasRow={hasRow} QuestIndex={questIndex}");
    }

    /// <summary>按列名取 i32（原版按列名 stricmp 循环找列，缺失 ⇒ -1）。</summary>
    private static int ColI32ByName(System.Data.Common.DbDataReader reader, string name)
    {
        for (int i = 0; i < reader.FieldCount; i++)
        {
            if (string.Equals(reader.GetName(i), name, StringComparison.OrdinalIgnoreCase))
            {
                return reader.IsDBNull(i) ? -1 : Convert.ToInt32(reader.GetValue(i));
            }
        }
        return -1;
    }

    private static void AddP(DbCommand cmd, object v, OdbcType t) =>
        cmd.Parameters.Add(new OdbcParameter("@" + Guid.NewGuid().ToString("N").Substring(0, 8), t) { Value = v });
}
