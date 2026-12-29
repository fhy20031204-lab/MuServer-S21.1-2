using System.Buffers.Binary;
using System.Data;
using System.Data.Common;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>Uncovered DS request leaves confirmed by the 2026-10-26 handler audit.</summary>
internal sealed class CCashShopSingleCurrencyQueryHandler : IDataHandler
{
    internal const int FrameSize = 280;

    /// <summary>
    /// 请求下限 = **276**，不是 260（GAP26-A/C，2026-10-26 第四轮复核）。
    /// 原版回帧把请求 [24..275] 整段回显 —— 工作副本 <c>DS-P22-sub_1400296E0.c:1939-1955</c>，
    /// 其中 :1955 的 <c>*(_OWORD*)&amp;v558[16]+4 = *(_OWORD*)(v3+260)</c> 显式拷 <c>req[260..275]</c>
    /// ⇒ 原版读取上界是 [275]。旧值 260 会放过 260..275B 的截断帧，回帧在 [260..275] 里
    /// 只能给出原版永不产生的 0。
    /// </summary>
    internal const int RequestMinLength = 276;

    /// <summary>原版 <c>LABEL_263</c> 的哨兵：结果集里扫不到 <c>WCoinP</c> 列 ⇒ 回 -1（不是 0）。</summary>
    internal const int MissingColumnFallback = -1;

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CCashShopSingleCurrencyQueryHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public byte Head => 0x18;
    public byte? SubHead => 0x07;
    public string Name => "CCashShopSingleCurrencyQuery(0x18/07)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < RequestMinLength)
        {
            _log.Warn($"[{Name}] too short ({req.Length} < {RequestMinLength})");
            return;
        }
        cancellationToken.ThrowIfCancellationRequested();

        var response = BuildEcho(req);
        int accountEnd = Array.IndexOf(req, (byte)0, 12);
        if (accountEnd < 0 || accountEnd > 23) accountEnd = 23; // AccountID occupies at most the 11-byte field [12..22].
        string account = Family0F.Gbk(req, 12, accountEnd - 12);
        int wcoinP = 0;
        try
        {
            using IDbConnection conn = _db.Create();
            using DbCommand command = (DbCommand)conn.CreateCommand();
            command.CommandTimeout = 15;
            // 原版 :1959 就是 `SELECT * FROM CashShopData WHERE AccountID='%s'`，行取回后再按列名
            // 扫描 WCoinP（:1965-1967）；扫不到 ⇒ LABEL_263 ⇒ 回 -1（:1963-1964, :1973-1974）。
            // 旧的窄投影 `SELECT WCoinP` 把「列缺失」变成整条语句报错 ⇒ 永远到不了 -1 支（GAP26-B）。
            command.CommandText = "SELECT * FROM CashShopData WHERE AccountID=?";
            AddParameter(command, "@account", DbType.String, account);
            using DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            // 三种「没有值」的分支与原版一一对应：
            //   列缺失 → -1（列名扫描失败 / FieldCount 0）· 列存在但 NULL → 0（空串喂 atoi）· 无行 → 保持 0。
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                wcoinP = ReadWCoinP(reader);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        BinaryPrimitives.WriteInt32LittleEndian(response.AsSpan(276, 4), wcoinP);
        await connection.SendFrameAsDevsAsync(response, 0x18, 0x07, cancellationToken).ConfigureAwait(false);
    }

    internal static byte[] BuildEcho(byte[] req)
    {
        if (req.Length < RequestMinLength) throw new ArgumentException("request too short", nameof(req));
        var frame = new byte[FrameSize];
        Array.Copy(req, 10, frame, 10, 13);  // [10..22]：原版 u64@12 + u32@19 两次重叠拷贝的净效果
        Array.Copy(req, 24, frame, 24, 252); // [24..275]：原版 :1939-1955 逐段拷贝的净效果（**含 [260..275]**）
        return frame;
    }

    /// <summary>
    /// 原版 :1963-1974 的列名扫描：<c>while (stricmp("WCoinP", 列名[v]) != 0) if (++v &gt;= nCol) goto LABEL_263;</c>
    /// ⇒ 扫不到（含 <c>nCol &lt;= 0</c>）即 <see cref="MissingColumnFallback"/>。
    ///
    /// <para>**逐列比对，不用 <c>GetOrdinal</c> 的异常**：伪码本身就是线性 <c>stricmp</c> 扫描，
    /// 且各 provider 对"列不存在"抛的异常类型不一致（ODBC 抛 <c>IndexOutOfRangeException</c>、
    /// <c>DataTableReader</c> 抛 <c>ArgumentException</c>）—— 靠异常判分支会在换 provider 时静默失效。</para>
    /// <para>列存在但 NULL ⇒ 0（原版把空串喂 <c>atoi</c>）；值不是数字时 <c>Convert</c> 抛出，
    /// 由调用方 catch 落回 0 —— 与 <c>atoi</c> 的结果一致（只在日志上多一行 WARN）。</para>
    /// </summary>
    private static int ReadWCoinP(IDataRecord reader)
    {
        for (int i = 0; i < reader.FieldCount; i++)
        {
            if (!string.Equals(reader.GetName(i), "WCoinP", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return reader.IsDBNull(i) ? 0 : Convert.ToInt32(reader.GetValue(i));
        }

        return MissingColumnFallback;
    }

    private static void AddParameter(IDbCommand command, string name, DbType type, object value)
    {
        IDbDataParameter parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.DbType = type;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}

/// <summary>Updates one MuRummy card's slot/status; the original 0x31 and 0x34 leaves reverse the last two byte sources.</summary>
internal sealed class CMuRummyCardUpdateHandler : IDataHandler
{
    private readonly byte _sub;
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CMuRummyCardUpdateHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        if (sub is not (0x31 or 0x34)) throw new ArgumentOutOfRangeException(nameof(sub));
        _sub = sub; _log = log; _db = db; _options = options;
    }

    public byte Head => 0x12;
    public byte? SubHead => _sub;
    public string Name => $"CMuRummyCardUpdate(0x12/{_sub:X2})";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 35)
        {
            _log.Warn($"[{Name}] too short ({req.Length} < 35)");
            return;
        }
        cancellationToken.ThrowIfCancellationRequested();

        byte slot = req[32];
        byte status = req[_sub == 0x31 ? 33 : 34];
        byte sequence = req[_sub == 0x31 ? 34 : 33];
        int nameEnd = Array.IndexOf(req, (byte)0, 21);
        if (nameEnd < 0 || nameEnd > 32) nameEnd = 32; // Character name field is bounded before the byte arguments.
        string character = Family0F.Gbk(req, 21, nameEnd - 21);
        try
        {
            using IDbConnection conn = _db.Create();
            using DbCommand command = (DbCommand)conn.CreateCommand();
            command.CommandTimeout = 15;
            command.CommandText = "UPDATE MuRummyCard SET Slot=?,Status=? WHERE Name=? AND Sequence=?";
            AddParameter(command, "@slot", DbType.Byte, slot);
            AddParameter(command, "@status", DbType.Byte, status);
            AddParameter(command, "@name", DbType.String, character);
            AddParameter(command, "@sequence", DbType.Byte, sequence);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    private static void AddParameter(IDbCommand command, string name, DbType type, object value)
    {
        IDbDataParameter parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.DbType = type;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}

/// <summary>Forwards the original 40-byte 0x17/0x33 frame to a named GS; missing target falls back to the source GS.</summary>
internal sealed class CMuHelperPlusDirectedRelayHandler : IDataHandler
{
    internal const int RequestMinLength = 38;
    internal const int FrameSize = 40;

    internal delegate Task<bool> SendToServerCodeDelegate(byte[] frame, byte head, byte sub, ushort serverCode, CancellationToken ct);
    internal delegate bool HasServerCodeDelegate(ushort serverCode);

    private readonly ServerLog _log;
    private readonly DataServerOptions _options;
    private readonly SendToServerCodeDelegate _sendToServerCode;
    private readonly HasServerCodeDelegate _hasServerCode;
    private readonly Func<int, int?> _slotOfConnection;

    public CMuHelperPlusDirectedRelayHandler(ServerLog log, DataServerOptions options,
        HasServerCodeDelegate hasServerCode, SendToServerCodeDelegate sendToServerCode, Func<int, int?> slotOfConnection)
    { _log = log; _options = options; _hasServerCode = hasServerCode; _sendToServerCode = sendToServerCode; _slotOfConnection = slotOfConnection; }

    public byte Head => 0x17;
    public byte? SubHead => 0x33;
    public string Name => "CMuHelperPlusDirectedRelay(0x17/33)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < RequestMinLength)
        {
            _log.Warn($"[{Name}] too short ({req.Length} < {RequestMinLength})");
            return;
        }

        ushort targetServerCode = BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(28, 2));
        int? sourceSlot = _slotOfConnection(connection.Id);
        if (sourceSlot is null)
        {
            _log.Warn($"[{Name}] source connection {connection.Id} has no active GS slot");
            return;
        }
        byte[] frame = BuildFrame(req, sourceSlot.Value, targetFound: true);
        if (_hasServerCode(targetServerCode))
        {
            // A failed send to a target that resolved is a transport failure, not the original
            // not-found branch. Do not misroute that notification back to the source GS.
            await _sendToServerCode(frame, 0x17, 0x33, targetServerCode, cancellationToken).ConfigureAwait(false);
            return;
        }

        // Original LABEL_245 clears [10] and sends the same frame to the requester's own slot.
        frame[10] = 0;
        await connection.SendFrameAsDevsAsync(frame, 0x17, 0x33, cancellationToken).ConfigureAwait(false);
    }

    internal static byte[] BuildFrame(byte[] req, int sourceSlot, bool targetFound)
    {
        if (req.Length < RequestMinLength) throw new ArgumentException("request too short", nameof(req));
        var frame = new byte[FrameSize];
        frame[10] = targetFound ? (byte)1 : (byte)0;
        Array.Copy(req, 10, frame, 11, 8);  // [11..18] = req[10..17]
        Array.Copy(req, 17, frame, 18, 4);  // [18..21] = req[17..20], overlapping byte [18].
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(24, 4), sourceSlot);
        Array.Copy(req, 24, frame, 28, 4);  // [28..31] = req[24..27]
        Array.Copy(req, 32, frame, 32, 4);  // [32..35] = req[32..35]
        Array.Copy(req, 36, frame, 36, 2);  // [36..37] = req[36..37]
        return frame;
    }
}

/// <summary>
/// head 0xFF —— 原版 <c>sub_1400296E0:6075-6078</c>：
/// <c>case 0xFF: if (sub == 254 || sub == 255) _InterlockedIncrement64(qword_1401B6550); return 1;</c>
/// 即**只对 sub 0xFE/0xFF 加一**，无 SQL、无回帧、无日志；<c>qword_1401B6550</c> 在
/// <c>ds_all_functions.c</c> 里 0 命中（全 DS 伪码找不到读者 ⇒ 原版也只是个死计数器）。
///
/// <para><b>为什么按 head 级通配注册</b>：原版其余 sub 走 <c>return 1</c>（静默丢弃），
/// 与本工程的"未命中 ⇒ census 丢弃"同构；所以 head 级桩 + 只对 FE/FF 计数与原版逐位等价
/// （GAP-2，DS-GAP4 §五：登记不施工或 10 行内桩，本轮取后者）。</para>
///
/// <para><b>为什么不单开一个 .cs</b>：本类没有任何 SQL/发送面，与 GAP-26 三个请求叶同属
/// 2026-10-26 审计轮补的"无承载点"族；单开文件会动全仓 <c>.cs</c> 承载行（根 README 的
/// 成员级闭合门），收益为零。</para>
/// </summary>
internal sealed class CUnknownHeadCounterHandler : IDataHandler
{
    /// <summary>
    /// 进程级计数器 —— 原版 <c>qword_1401B6550</c> 本身就是**模块全局变量**（不在连接对象里），
    /// 所以这里用 static，而不是每个 host 一份。
    /// </summary>
    private static long _count;

    public byte Head => 0xFF;

    /// <summary>head 级通配：原版 <c>case 0xFF</c> 自身不分派到任何具名叶。</summary>
    public byte? SubHead => null;

    public string Name => "CUnknownHeadCounter(0xFF)";

    /// <summary>原生 <c>qword_1401B6550</c> 的等价物。原版无读者，本属性只作台架/诊断的可观测点。</summary>
    public static long Count => Interlocked.Read(ref _count);

    /// <summary>
    /// 无 DB、无回帧；**不受 CaptureOnly 抑制** —— 它记的是"原版会记的那一笔"，
    /// 与 <see cref="HeadCensus"/> 同性质（观测而非业务动作）。
    /// </summary>
    public Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        DataProtocol.HeadObservation observation = DataProtocol.Observe(packet.Span);
        if (observation.SubHead is 0xFE or 0xFF)
        {
            Interlocked.Increment(ref _count);
        }

        return Task.CompletedTask;
    }
}
