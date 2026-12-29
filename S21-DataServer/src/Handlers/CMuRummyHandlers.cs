using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// MuRummy 存盘共用的两段 SQL（0x12/0x32 与 0x12/0x35 的 MuRummyData 部分是逐字相同的）。
/// </summary>
internal static class MuRummyStore
{
    public const string SelectName = "SELECT Name FROM MuRummyData WHERE Name=?";
    public const string Insert = "INSERT INTO MuRummyData (Name,GameType,SPUseCnt,TotalScore) VALUES (?,?,?,?)";
    public const string Update = "UPDATE MuRummyData SET GameType=?,SPUseCnt=?,TotalScore=? WHERE Name=?";
    public const string UpdateCard = "UPDATE MuRummyCard SET Slot=?,Status=? WHERE Name=? AND Sequence=?";

    /// <summary>取 req[off] 起的 NUL 结尾 C 串（GBK）。</summary>
    public static string Name(byte[] req, int off)
    {
        if (off >= req.Length)
        {
            return string.Empty;
        }

        int end = Array.IndexOf(req, (byte)0, off);
        if (end < 0)
        {
            end = req.Length;
        }

        return Family0F.Gbk(req, off, end - off);
    }

    /// <summary>MuRummyData 的 upsert：无行 INSERT（三列默认取请求字段），有行 UPDATE。</summary>
    public static async System.Threading.Tasks.Task UpsertDataAsync(
        IDbConnection conn, string name, byte gameType, byte spUseCnt, ushort totalScore,
        CancellationToken cancellationToken)
    {
        bool exists;
        using (var probe = (OdbcCommand)conn.CreateCommand())
        {
            probe.CommandText = SelectName;
            probe.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
            using var reader = await probe.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            exists = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        }

        using var cmd = (OdbcCommand)conn.CreateCommand();
        cmd.CommandText = exists ? Update : Insert;
        if (exists)
        {
            cmd.Parameters.Add(new OdbcParameter("@g", OdbcType.TinyInt) { Value = gameType });
            cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.TinyInt) { Value = spUseCnt });
            cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.Int) { Value = (int)totalScore });
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
        }
        else
        {
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
            cmd.Parameters.Add(new OdbcParameter("@g", OdbcType.TinyInt) { Value = gameType });
            cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.TinyInt) { Value = spUseCnt });
            cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.Int) { Value = (int)totalScore });
        }

        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public static async System.Threading.Tasks.Task UpdateCardAsync(
        IDbConnection conn, string name, byte slot, byte status, byte sequence,
        CancellationToken cancellationToken)
    {
        using var cmd = (OdbcCommand)conn.CreateCommand();
        cmd.CommandText = UpdateCard;
        cmd.Parameters.Add(new OdbcParameter("@slot", OdbcType.TinyInt) { Value = slot });
        cmd.Parameters.Add(new OdbcParameter("@st", OdbcType.TinyInt) { Value = status });
        cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
        cmd.Parameters.Add(new OdbcParameter("@seq", OdbcType.TinyInt) { Value = sequence });
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// 0x12/0x32 —— MuRummy 存盘（sub_14005B710，全文已读）。**不回包**。
///
///   角色名：req[21] 起的 C 串
///   MuRummyData upsert：GameType=req[34](u8) SPUseCnt=req[35](u8) TotalScore=req[32](u16)
///   卡牌更新条数：req[36] == 1 ? 4 : 1；第 i 条的三个字段步长是 **3 字节**（2*i + i）：
///       Slot=req[3i+37]  Sequence=req[3i+38]  Status=req[3i+39]
/// </summary>
internal sealed class CMuRummySave32Handler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CMuRummySave32Handler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public byte Head => 0x12;
    public byte? SubHead => 0x32;
    public string Name => "CMuRummySave(0x12/32)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        if (req.Length < 46)
        {
            _log.Warn($"[{Name}] too short ({req.Length} < 46)");
            return;
        }

        string name = MuRummyStore.Name(req, 21);
        try
        {
            using var conn = _db.Create();
            await MuRummyStore.UpsertDataAsync(conn, name, req[34], req[35],
                BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(32, 2)), cancellationToken).ConfigureAwait(false);

            int cards = req[36] == 1 ? 4 : 1;
            for (int i = 0; i < cards; i++)
            {
                int off = 3 * i + 37;
                if (off + 2 >= req.Length)
                {
                    _log.Warn($"[{Name}] card truncated at {i}/{cards} (frame {req.Length}B)");
                    break;
                }
                await MuRummyStore.UpdateCardAsync(conn, name, req[off], req[off + 2], req[off + 1],
                    cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}

/// <summary>
/// 0x12/0x35 —— MuRummy 存盘（另一种包型，sub_14005B880，全文已读）。**不回包**。
///
/// MuRummyData 部分与 0x32 逐字相同；差别只在卡牌更新条数与偏移（整体少 1 字节）：
///   条数 = req[35] + 24；**但当 req[35] == 232(0xE8) 时整段跳过**（原版对 232+24=256 的防溢保护）
///   第 i 条：Slot=req[3i+36]  Sequence=req[3i+37]  Status=req[3i+38]
/// </summary>
internal sealed class CMuRummySave35Handler : IDataHandler
{
    private const int SkipSpUseCnt = 0xE8;   // 232

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CMuRummySave35Handler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public byte Head => 0x12;
    public byte? SubHead => 0x35;
    public string Name => "CMuRummySave(0x12/35)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        if (req.Length < 46)
        {
            _log.Warn($"[{Name}] too short ({req.Length} < 46)");
            return;
        }

        string name = MuRummyStore.Name(req, 21);
        try
        {
            using var conn = _db.Create();
            await MuRummyStore.UpsertDataAsync(conn, name, req[34], req[35],
                BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(32, 2)), cancellationToken).ConfigureAwait(false);

            if (req[35] != SkipSpUseCnt)
            {
                int cards = req[35] + 24;
                for (int i = 0; i < cards; i++)
                {
                    int off = 3 * i + 36;
                    if (off + 2 >= req.Length)
                    {
                        break;
                    }

                    await MuRummyStore.UpdateCardAsync(conn, name, req[off], req[off + 2], req[off + 1],
                        cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}
