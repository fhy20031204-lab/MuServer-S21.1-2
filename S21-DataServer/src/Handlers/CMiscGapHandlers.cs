using System.Buffers.Binary;
using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using System.Text;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// 0x18/0x31 —— CashShopData 三币种读改写（sub_140016B80，131 行已读）。**不回包**。
///
/// 名字来源有个二选一：req[23] 非零则从 req[23] 起取 10 字节，否则从 req[12] 起。
///   n12 = *(BYTE*)(a2+23) ? 23 : 12;
///   *(u64*)name = *(u64*)(a2 + n12);
///   *(u32*)&name[7] = *(u32*)(a2 + n12 + 7);      // 净效果 [n12..n12+10)
///
/// 流程：
///   SELECT WCoinC,WCoinP,GoblinPoint FROM CashShopData WHERE AccountID='name'
///     无行 / SQL 失败 → INSERT INTO CashShopData (AccountID,WCoinC,WCoinP,GoblinPoint) VALUES ('name',0,0,0)
///     有行 → c=WCoinC  p=WCoinP  g=GoblinPoint（缺列 -1，NULL→0）
///            v7  = (req[36] <= c) ? c - req[36] : 0
///            v22 = (req[40] <= p) ? p - req[40] : 0
///            v21 = (req[44] <= g) ? g - req[44] : 0
///            UPDATE CashShopData SET WCoinC=v7, WCoinP=v22, GoblinPoint=v21 WHERE AccountID='name'
///   注意原版的减法语义是"余额够才减，不够则把这一个币种置 0"（不是整体拒绝）。
/// </summary>
internal sealed class CCashShopTripleHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CCashShopTripleHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public byte Head => 0x18;
    public byte? SubHead => 0x31;
    public string Name => "CCashShopTriple(0x18/31)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        if (req.Length < 48)
        {
            _log.Warn($"[{Name}] too short ({req.Length} < 48)");
            return;
        }

        int n12 = req[23] != 0 ? 23 : 12;
        if (req.Length < n12 + 11)
        {
            _log.Warn($"[{Name}] name source at {n12} out of range");
            return;
        }

        string account = CharacterCore.ReadStr(req, n12, 11);
        try
        {
            using var conn = (DbConnection)_db.Create();
            // 读-改-写加固：原生是 SELECT 后另发 UPDATE（无事务），并发两帧会双读旧余额。
            // 这里用单事务 + UPDLOCK/HOLDLOCK 串行化同一账号的扣减；金额语义保持不变。
            using var tx = conn.BeginTransaction();
            int c, p, g;
            bool hasRow;
            using (var q = (DbCommand)conn.CreateCommand())
            {
                q.Transaction = tx;
                q.CommandText = "SELECT WCoinC,WCoinP,GoblinPoint FROM CashShopData WITH (UPDLOCK,HOLDLOCK) WHERE AccountID=?";
                q.Parameters.Add(new OdbcParameter("@id", OdbcType.VarChar) { Value = account });
                using var reader = await q.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                hasRow = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
                c = hasRow ? Family0F.Col(reader, "WCoinC") : -1;
                p = hasRow ? Family0F.Col(reader, "WCoinP") : -1;
                g = hasRow ? Family0F.Col(reader, "GoblinPoint") : -1;
            }

            if (!hasRow)
            {
                using var ins = (DbCommand)conn.CreateCommand();
                ins.Transaction = tx;
                ins.CommandText = "INSERT INTO CashShopData (AccountID,WCoinC,WCoinP,GoblinPoint) VALUES (?,0,0,0)";
                ins.Parameters.Add(new OdbcParameter("@id", OdbcType.VarChar) { Value = account });
                await ins.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                int wantC = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(36, 4));
                int wantP = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(40, 4));
                int wantG = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(44, 4));
                int newC = wantC <= c ? c - wantC : 0;
                int newP = wantP <= p ? p - wantP : 0;
                int newG = wantG <= g ? g - wantG : 0;

                using var upd = (DbCommand)conn.CreateCommand();
                upd.Transaction = tx;
                upd.CommandText = "UPDATE CashShopData SET WCoinC=?,WCoinP=?,GoblinPoint=? WHERE AccountID=?";
                upd.Parameters.Add(new OdbcParameter("@c", OdbcType.Int) { Value = newC });
                upd.Parameters.Add(new OdbcParameter("@p", OdbcType.Int) { Value = newP });
                upd.Parameters.Add(new OdbcParameter("@g", OdbcType.Int) { Value = newG });
                upd.Parameters.Add(new OdbcParameter("@id", OdbcType.VarChar) { Value = account });
                await upd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            tx.Commit();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        // 原版不回包
    }
}

/// <summary>
/// 0xF8/0xFD —— 亚卡战盟登记标记数更新（sub_14000BFD0，89 字节，全文已读）。**不回包**。
///   UPDATE T_ARCA_BATTLE_GUILDMARK_REG SET MarkCnt=%d WHERE G_Number=%d
///   参数：MarkCnt = req[16..19]，G_Number = req[12..15]
/// </summary>
internal sealed class CArcaBattleGuildMarkHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CArcaBattleGuildMarkHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public byte Head => 0xF8;
    public byte? SubHead => 0xFD;
    public string Name => "CArcaBattleGuildMark(0xF8/FD)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        if (req.Length < 20)
        {
            _log.Warn($"[{Name}] too short ({req.Length} < 20)");
            return;
        }

        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "UPDATE T_ARCA_BATTLE_GUILDMARK_REG SET MarkCnt=? WHERE G_Number=?";
            cmd.Parameters.Add(new OdbcParameter("@mark", OdbcType.Int)
            {
                Value = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(16, 4)),
            });
            cmd.Parameters.Add(new OdbcParameter("@gnum", OdbcType.Int)
            {
                Value = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(12, 4)),
            });
            int n = await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] updated {n} row(s)");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}

/// <summary>
/// 0xF8/0xFE —— 亚卡战场全清（sub_14000C030，三张表逐个 delete，无参数）。**不回包**。
///   delete T_ARCA_BATTLE_MEMBER_JOIN_INFO
///   delete T_ARCA_BATTLE_GUILD_JOIN_INFO
///   delete T_ARCA_BATTLE_GUILDMARK_REG
/// 三条是**无条件**执行的（原版连请求都不看）。
/// </summary>
internal sealed class CArcaBattleResetHandler : IDataHandler
{
    private static readonly string[] Statements =
    {
        "DELETE FROM T_ARCA_BATTLE_MEMBER_JOIN_INFO",
        "DELETE FROM T_ARCA_BATTLE_GUILD_JOIN_INFO",
        "DELETE FROM T_ARCA_BATTLE_GUILDMARK_REG",
    };

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CArcaBattleResetHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public byte Head => 0xF8;
    public byte? SubHead => 0xFE;
    public string Name => "CArcaBattleReset(0xF8/FE)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;

        try
        {
            using var conn = (DbConnection)_db.Create();
            // 三表全清必须同事务：原生逐条自动提交，第二条失败会留下半清状态。
            using var tx = conn.BeginTransaction();
            foreach (string sql in Statements)
            {
                using var cmd = (DbCommand)conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = sql;
                int n = await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                _log.Info($"[{Name}] {sql} → {n} row(s)");
            }
            tx.Commit();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}

/// <summary>
/// 0xF6（head 级通配）—— 任务经验用户信息批量保存（sub_14005C2B0，全文已读）。**不回包**。
///
/// 请求布局：req[10] = 条目数（&gt;0x18 = 24 时整包忽略）；
///           req[11] 起 = 名字 C 串；记录 i 的基址 = req[40*i]（注意记录 0 与帧头重叠，原版如此）。
/// 每条记录取：
///   d  = req[40*i + 22] 的 u32；hi = 高 16 位，lo = 低 16 位
///   仅当 hi &lt; 0x18 且 lo &lt;= 0xFF 才打 SQL
///   req[40*i + 26] u16、req[40*i + 46] u64、req[40*i + 54] u64 作为 %d 参数
///   req[40*i + 28] / [33] / [38] 各 5 字节作为三个绑定的 char(5) 参数
///   EXEC WZ_QuestExpUserInfoSave '&lt;req[11] 起&gt;', hi, lo, ...6 个整数..., ?, ?, ?
/// </summary>
internal sealed class CQuestExpUserInfoSaveHandler : IDataHandler
{
    private const int MaxItems = 0x18;

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CQuestExpUserInfoSaveHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public byte Head => 0xF6;
    public byte? SubHead => null;
    public string Name => "CQuestExpUserInfoSave(0xF6/--)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        if (req.Length < 11)
        {
            _log.Warn($"[{Name}] too short ({req.Length} < 11)");
            return;
        }

        int count = req[10];
        if (count == 0 || count > MaxItems)
        {
            _log.Info($"[{Name}] count={count} 超出 1..{MaxItems}，整包忽略（原版行为）");
            return;
        }

        string name = CharacterCore.ReadStr(req, 11, 11);
        int sent = 0;
        try
        {
            using var conn = _db.Create();
            for (int i = 0; i < count; i++)
            {
                int b = 40 * i;
                if (b + 62 > req.Length)
                {
                    break;
                }

                uint d = BinaryPrimitives.ReadUInt32LittleEndian(req.AsSpan(b + 22, 4));
                int hi = (int)(d >> 16);
                int lo = (int)(d & 0xFFFF);
                if (hi >= MaxItems || lo > 0xFF)
                {
                    continue;
                }

                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "{ CALL WZ_QuestExpUserInfoSave(?,?,?,?,?,?,?,?,?) }";
                // 形参（库里查得）: @CharacterName varchar, @Episode smallint, @Quest_Switch smallint,
                //   @ProgState smallint, @StartDate bigint, @EndDate bigint, @AskIndex/@AskValue/@AskState varbinary
                cmd.Parameters.Add(new OdbcParameter("@CharacterName", OdbcType.VarChar) { Value = name });
                cmd.Parameters.Add(new OdbcParameter("@Episode", OdbcType.SmallInt) { Value = (short)hi });
                cmd.Parameters.Add(new OdbcParameter("@Quest_Switch", OdbcType.SmallInt) { Value = (short)lo });
                cmd.Parameters.Add(new OdbcParameter("@ProgState", OdbcType.SmallInt)
                {
                    Value = (short)BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(b + 26, 2)),
                });
                cmd.Parameters.Add(new OdbcParameter("@StartDate", OdbcType.BigInt) { Value = BinaryPrimitives.ReadInt64LittleEndian(req.AsSpan(b + 46, 8)) });
                cmd.Parameters.Add(new OdbcParameter("@EndDate", OdbcType.BigInt) { Value = BinaryPrimitives.ReadInt64LittleEndian(req.AsSpan(b + 54, 8)) });
                for (int k = 0; k < 3; k++)
                {
                    // 不能在这里用 Span —— 本方法含 await，ref struct 局部量不被允许。
                    // 原版 SQLBindParameter(hstmt, n, SQL_PARAM_INPUT, fCType=-2, fSqlType=65533, 5, 0, ptr, 0, pcbValue=5)
                    //   fCType = -2 是 **SQL_C_BINARY**（不是 SQL_C_CHAR/C 字符串！），
                    //   三个形参在库里是 varbinary，SQL Server **拒绝 varchar→varbinary 的隐式转换**。
                    //   2026-09-12 实测：按 VarChar 绑定直接报 42000「不允许从数据类型 varchar 到 varbinary
                    //   的隐式转换。请使用 CONVERT 函数」，因此必须按定长 5 字节二进制传。
                    var raw = new byte[5];
                    Array.Copy(req, b + 28 + 5 * k, raw, 0, 5);
                    cmd.Parameters.Add(new OdbcParameter("@t" + k, OdbcType.Binary, 5) { Value = raw });
                }

                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                sent++;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        _log.Info($"[{Name}] name={name} count={count} sent={sent}");
    }
}
