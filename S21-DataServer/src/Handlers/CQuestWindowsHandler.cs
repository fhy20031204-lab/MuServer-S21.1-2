using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CQuestWindows 读侧 (0xFD/0x59) — 2026-09-12 实装（原为不回包的 stub）。
///   证据：IDA sub_140062D10 完整反编译 + **对运行中的原版 DataServer(55960) 实测回包对齐**
///         （标记请求 req[i]=i，回包逐字节吻合反编译预测）。
///
/// 原版流程：SELECT * FROM QuestWindows WHERE CharacterIndex=%I64d
///   ⚠ CharacterIndex 取自 **req[48..55]**（不是 [16..23]！），无行或 SQL 失败都照常回包。
///
/// 回包 0x50 = 80 字节（原版末尾无条件 sub_1400772F0(..., 80)）：
///   [10..20] = req[12..22]     ← 原版是 *(u64*)(req+12) + *(u32*)(req+19) 两次重叠拷贝的净效果，
///                                 实测标记请求确认 [10..20] 恰好等于 req[12..22]
///   [12..15] 被上面这段覆盖 → **本帧没有 [12..15] result 字段**，result 在 [34]
///   [24..31] = req[24..31]
///   [32..33] = req[10..11]（MapSvrGroup 回显）
///   [34]     = result：0 = 取到行；1 = SQL 失败 或 无行
///   [35..37] = QuestStart_0/1/2  (u8,  缺列 = 0xFF)
///   [38..43] = QuestNum_0/1/2    (u16, 缺列 = 0xFFFF)
///   [44..73] = QuestCnt_0_0 .. QuestCnt_2_4 （**15** × u16 = 3 组 × 5，缺列 = 0xFFFF）
///   [74..76] = QuestDaily_0/1/2  (bool: 列值 != 0；缺列时列值 -1 → true)
///   [77..79] = 0
/// 注意 QuestDaily 三个字节排在 20 个 counter **之后**，与写侧 0x60 同构。
///
/// 同族的 0x0C/00（QuestKillCount 读，CQuestHandler）与 0x0C/30（写，CQuestKillCountSaveHandler）
/// 均已实装；0xFD/0x60 写侧见 CQuestWindowsSaveHandler。
/// </summary>
internal sealed class CQuestWindowsHandler : IDataHandler
{
    private const int FrameSize = 0x50;      // 80
    private const int MinRequestSize = 56;   // 需读到 req[48..55]

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CQuestWindowsHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public byte Head => 0xFD;
    public byte? SubHead => 0x59;
    public string Name => "CQuestWindows(0xFD/0x59)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        if (req.Length < MinRequestSize)
        {
            _log.Warn($"[{Name}] too short ({req.Length} < {MinRequestSize})");
            return;
        }

        long characterIndex = BinaryPrimitives.ReadInt64LittleEndian(req.AsSpan(48, 8));

        // 原版各列在取不到时给 -1，bool 列由 (值 != 0) 得出 → 缺列即 true
        int result = 1;                                   // 无行 / SQL 失败
        int[] starts = { -1, -1, -1 };
        int[] nums = { -1, -1, -1 };
        int[] counts = new int[15];   // 3 组 × 5 = 15 个 counter（[44..73]）
        for (int i = 0; i < counts.Length; i++) counts[i] = -1;
        int[] daily = { -1, -1, -1 };

        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT * FROM QuestWindows WHERE CharacterIndex=?";
            cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = characterIndex });
            using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                result = 0;
                for (int i = 0; i < 3; i++)
                {
                    starts[i] = ReadInt(reader, "QuestStart_" + i, -1);
                    nums[i] = ReadInt(reader, "QuestNum_" + i, -1);
                    daily[i] = ReadInt(reader, "QuestDaily_" + i, -1);
                }

                for (int g = 0; g < 3; g++)
                {
                    for (int k = 0; k < 5; k++)
                    {
                        counts[g * 5 + k] = ReadInt(reader, $"QuestCnt_{g}_{k}", -1);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        byte[] resp = new byte[FrameSize];
        Array.Copy(req, 12, resp, 10, 11);        // [10..20] = req[12..22]
        Array.Copy(req, 24, resp, 24, 8);         // [24..31] = req[24..31]
        resp[32] = req[10];                       // [32..33] = MapSvrGroup
        resp[33] = req[11];
        resp[34] = (byte)result;
        if (result == 0)
        {
            // 原版只在「取到行」的分支里写 [35..76]；no-row/SQL 失败路径那几个字节是未初始化栈，
            // 实测原版该路径回包为全 0（2026-09-12 对 55960 实测），故本实现保持 0。
            for (int i = 0; i < 3; i++)
            {
                resp[35 + i] = (byte)starts[i];
                BinaryPrimitives.WriteUInt16LittleEndian(resp.AsSpan(38 + i * 2, 2), (ushort)nums[i]);
                resp[74 + i] = (byte)(daily[i] != 0 ? 1 : 0);
            }

            for (int i = 0; i < 15; i++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(resp.AsSpan(44 + i * 2, 2), (ushort)counts[i]);
            }
        }

        await connection.SendFrameAsDevsAsync(resp, 0xFD, 0x59, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] CharacterIndex={characterIndex} result={result}");
    }

    private static int ReadInt(IDataRecord reader, string column, int fallback)
    {
        try
        {
            int ordinal = reader.GetOrdinal(column);
            return reader.IsDBNull(ordinal) ? fallback : Convert.ToInt32(reader[ordinal]);
        }
        catch (IndexOutOfRangeException)
        {
            return fallback;
        }
    }
}
/// <summary>
/// CQuestWindowsSave (0xFD/0x60) — 2026-09-12 实装。
///
/// 证据：IDA 0x1400638F0 完整反编译（分发器 case 0xFD / case 0x60 直接调用，无回包）。
///
/// 原版流程（三段式 UPSERT）：
///   1) SELECT * FROM QuestWindows WHERE CharacterIndex=%I64d   ← *(i64*)(req+16)，只看有没有行
///   2) SQLFetch == 100（无行）  → INSERT INTO QuestWindows (...25 列...) VALUES (%I64d, %d×24)
///   3) SQLFetch != 100（有行）  → UPDATE QuestWindows SET ...24 列... WHERE CharacterIndex=%I64d
///   三条 SQL 的参数值完全同源，所以净效果就是「按请求里的值 upsert 这一行」。
///   原版三条路径都不回包（函数末尾只 SQLCloseCursor/SQLFreeStmt，无 FUN_1400772f0）。
///
/// 请求字段（a2 = 请求帧，偏移为帧内绝对偏移）：
///   [16..23] i64 CharacterIndex
///   [24] u8  QuestStart_0    [25] u8 QuestStart_1    [26] u8 QuestStart_2    （[27] 未使用）
///   [28..29] u16 QuestNum_0  [30..31] QuestNum_1     [32..33] QuestNum_2
///   [34..35] u16 QuestCnt_0_0 …… [42..43] QuestCnt_0_4
///   [44..45] u16 QuestCnt_1_0 …… [52..53] QuestCnt_1_4
///   [54..55] u16 QuestCnt_2_0 …… [62..63] QuestCnt_2_4
///   [64] u8 QuestDaily_0     [65] u8 QuestDaily_1    [66] u8 QuestDaily_2
/// 注意 QuestDaily_*（三字节）在帧里排在 20 个 counter **之后**，不是紧跟 QuestNum。
///
/// 分支真值（2026-09-12 对运行中原版实测，日志原文为准）：
///   SELECT 执行失败   → **INSERT**     ← 实测：42S02 后紧跟一条 INSERT
///   SELECT 成功但无行 → INSERT
///   SELECT 成功有行   → UPDATE
/// 早先注释写成"失败落到 UPDATE"是读错了分支，已按实测修正；本实现同步改为失败即 INSERT。
/// </summary>
internal sealed class CQuestWindowsSaveHandler : IDataHandler
{
    private const int MinRequestSize = 0x43;   // 需读到 [66]

    private const string InsertSql =
        "INSERT INTO QuestWindows (CharacterIndex,QuestStart_0,QuestStart_1,QuestStart_2,QuestNum_0,QuestNum_1,QuestNum_2," +
        "QuestDaily_0,QuestDaily_1,QuestDaily_2,QuestCnt_0_0,QuestCnt_0_1,QuestCnt_0_2,QuestCnt_0_3,QuestCnt_0_4," +
        "QuestCnt_1_0,QuestCnt_1_1,QuestCnt_1_2,QuestCnt_1_3,QuestCnt_1_4,QuestCnt_2_0,QuestCnt_2_1,QuestCnt_2_2," +
        "QuestCnt_2_3,QuestCnt_2_4) VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)";

    private const string UpdateSql =
        "UPDATE QuestWindows SET QuestStart_0=?,QuestStart_1=?,QuestStart_2=?,QuestNum_0=?,QuestNum_1=?,QuestNum_2=?," +
        "QuestDaily_0=?,QuestDaily_1=?,QuestDaily_2=?,QuestCnt_0_0=?,QuestCnt_0_1=?,QuestCnt_0_2=?,QuestCnt_0_3=?," +
        "QuestCnt_0_4=?,QuestCnt_1_0=?,QuestCnt_1_1=?,QuestCnt_1_2=?,QuestCnt_1_3=?,QuestCnt_1_4=?,QuestCnt_2_0=?," +
        "QuestCnt_2_1=?,QuestCnt_2_2=?,QuestCnt_2_3=?,QuestCnt_2_4=? WHERE CharacterIndex=?";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CQuestWindowsSaveHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public byte Head => 0xFD;
    public byte? SubHead => 0x60;
    public string Name => "CQuestWindowsSave(0xFD/0x60)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        if (req.Length < MinRequestSize)
        {
            _log.Warn($"[{Name}] too short ({req.Length} < {MinRequestSize})");
            return;
        }

        long characterIndex = BinaryPrimitives.ReadInt64LittleEndian(req.AsSpan(16, 8));
        object[] values = BuildValues(req);   // 24 个字段，INSERT/UPDATE 顺序一致

        try
        {
            using var conn = _db.Create();
            bool exists = false;
            try
            {
                using var probe = (OdbcCommand)conn.CreateCommand();
                probe.CommandText = "SELECT * FROM QuestWindows WHERE CharacterIndex=?";
                probe.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = characterIndex });
                using var reader = await probe.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                exists = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // 原版：SELECT 执行失败会落到 INSERT 分支（实测 42S02 后紧跟 INSERT），故此处不中断，exists 保持 false
                _log.Warn($"[{Name}] SELECT probe failed → 按原版语义回落到 INSERT: {ex.Message}");
            }

            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = exists ? UpdateSql : InsertSql;

            if (!exists)
            {
                cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = characterIndex });
            }

            for (int i = 0; i < values.Length; i++)
            {
                object value = values[i];
                cmd.Parameters.Add(new OdbcParameter("@p" + i, value is byte ? OdbcType.TinyInt : OdbcType.Int) { Value = value });
            }

            if (exists)
            {
                cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = characterIndex });
            }

            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] {(exists ? "UPDATE" : "INSERT")} CharacterIndex={characterIndex} start={values[0]}/{values[1]}/{values[2]}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    /// <summary>按 INSERT/UPDATE 的列顺序取 24 个字段（CharacterIndex 单独处理）。</summary>
    private static object[] BuildValues(byte[] req) => new object[]
    {
        req[24], req[25], req[26],                       // QuestStart_0..2   (u8)
        ReadU16(req, 28), ReadU16(req, 30), ReadU16(req, 32),   // QuestNum_0..2
        req[64], req[65], req[66],                       // QuestDaily_0..2   (u8)
        ReadU16(req, 34), ReadU16(req, 36), ReadU16(req, 38), ReadU16(req, 40), ReadU16(req, 42),  // QuestCnt_0_0..4
        ReadU16(req, 44), ReadU16(req, 46), ReadU16(req, 48), ReadU16(req, 50), ReadU16(req, 52),  // QuestCnt_1_0..4
        ReadU16(req, 54), ReadU16(req, 56), ReadU16(req, 58), ReadU16(req, 60), ReadU16(req, 62),  // QuestCnt_2_0..4
    };

    private static int ReadU16(byte[] b, int off) => b[off] | (b[off + 1] << 8);
}
