using System.Buffers.Binary;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// 0xE8/0x04 公会全员周期 Buff 写入（case 0xE8 内层 4，2026-09-15 实装——最后 1 项 B 档）。
///
/// 原版行为（底稿 .ida-mcp/_dig_e804.py 全文）：
///   遍历进程内公会名册（std::map，记录块 1736B、公会名 @+17、成员名 @+136、最多 80 人），
///   stricmp 找到 req[10..] 指定的公会后，对其每个成员 EXEC：
///     WZ_PeriodBuffInsert '%s'(成员名@+136), %d(u16@20), %d(i32@24), %d(i32@28)
///   任一成员 EXEC 失败 → 记 "[ERROR] Period Buff Insert Name [%s] GuildName [%s]" 并 return；
///   名册找不到公会 → 记 "[PeriodBuff] error : %s Guild not found"。
///   **不回包**。
///
/// 重写版等价方案：**内存名册的持久层就是 GuildMember 表**（CGuildE0Handler 的成员增删直写该表，
/// 与原版名册维护事件一一对应）。故以 `SELECT Name FROM GuildMember WHERE G_Name=?` 替换内存遍历，
/// 其余 EXEC 序列、失败即停语义逐字保留。无 IDA 侧偏差：成员上限 80 与 GuildMember 表容量同源。
/// </summary>
internal sealed class CGuildPeriodBuffInsertHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CGuildPeriodBuffInsertHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public byte Head => 0xE8;
    public byte? SubHead => 0x04;
    public string Name => "CGuildPeriodBuffInsert(0xE8/04)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 32) { _log.Warn($"[{Name}] too short ({req.Length} < 32)"); return; }

        string gname = CharacterCore.ReadStr(req, 10, 12);
        ushort n10 = BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(20, 2));
        int d24 = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(24, 4));
        int d28 = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(28, 4));

        try
        {
            var members = new List<string>();
            using (var conn = _db.Create())
            {
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT Name FROM GuildMember WHERE G_Name=?";
                    cmd.Parameters.Add(new OdbcParameter("@g", OdbcType.VarChar) { Value = gname });
                    using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    while (members.Count < 80 && await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        members.Add(ArcaF8Util.ColName(reader, "Name", 10));
                    }
                }

                if (members.Count == 0)
                {
                    _log.Warn($"[{Name}] [PeriodBuff] error : {gname} Guild not found（名册无此公会/无成员）");
                    return;
                }

                foreach (string member in members)
                {
                    using var cmd2 = (OdbcCommand)conn.CreateCommand();
                    cmd2.CommandText = "EXEC WZ_PeriodBuffInsert ?, ?, ?, ?";
                    cmd2.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = member });
                    cmd2.Parameters.Add(new OdbcParameter("@a", OdbcType.Int) { Value = n10 });
                    cmd2.Parameters.Add(new OdbcParameter("@b", OdbcType.Int) { Value = d24 });
                    cmd2.Parameters.Add(new OdbcParameter("@c", OdbcType.Int) { Value = d28 });
                    await cmd2.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
            }

            _log.Info($"[{Name}] guild={gname} members={members.Count} n10={n10} d24={d24} d28={d28} → all inserted, no reply");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] [ERROR] Period Buff Insert GuildName [{gname}]: {ex.Message}（原版失败即停）");
        }
    }
}
