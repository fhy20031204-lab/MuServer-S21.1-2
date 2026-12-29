using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// 0xE8/0x03 —— 周期道具（PeriodBuff）列表查询。
///
/// 证据：分发器 case 0xE8 / case 3（内联）→ 辅助 sub_1400424C0（638 字节，全文已读）。
///
/// **注意本 handler 的特殊之处：一个请求可能回多帧** ——
/// 辅助函数把 SP 结果填进一个最多 10 项的数组（每项 8 字节），
/// 框架体再**逐项发一帧**（发送调用在循环体内）。
///
/// SQL: EXEC WZ_PeriodBuffSelect '&lt;req[12] 起的 C 串&gt;'
///   辅助读取：第一列 → 返回码 v373；每行再取 BuffIndex（缺列 -1）与 ExpireDateConvert（缺列 -1）
///   数组项布局：[0..1] = BuffIndex(u16)，[4..7] = ExpireDate(i32)，[2..3] 未用
///   条数上限 10；达到 10 时打一条 "Period Item List Count Over 10" 日志后停止
///
/// 回包 20B（**每项一帧，内容除 BuffIndex/ExpireDate 外相同**）：
///   [10]     = 返回码（辅助函数返回的第一列值）
///   [11]     = 不写
///   [12..13] = req[10..11]（MapSvrGroup）
///   [14..15] = BuffIndex（u16）
///   [16..19] = ExpireDate（i32）
///
/// **发送条件**：返回码 &gt;= 0 且条数在 1..10 之间；否则**一帧都不发**。
/// 原版是三层嵌套判断：先 (v372 &gt;= 0)，再 (n10 &lt;= 10)，最后 (n10 &gt; 0)。
/// </summary>
internal sealed class CPeriodBuffSelectHandler : IDataHandler
{
    private const int FrameSize = 20;
    private const int MaxItems = 10;

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CPeriodBuffSelectHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public byte Head => 0xE8;
    public byte? SubHead => 0x03;
    public string Name => "CPeriodBuffSelect(0xE8/03)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        if (req.Length < 14)
        {
            _log.Warn($"[{Name}] too short ({req.Length} < 14)");
            return;
        }

        string account = Family0F.ReadCString(req, 12);
        int retCode = -1;
        int count = 0;
        var items = new (ushort buffIndex, int expireDate)[MaxItems];

        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "{ CALL WZ_PeriodBuffSelect(?) }";
            cmd.Parameters.Add(new OdbcParameter("@acc", OdbcType.VarChar) { Value = account });
            using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

            while (count < MaxItems && await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                int code = reader.FieldCount > 0 && !reader.IsDBNull(0) ? Convert.ToInt32(reader[0]) : -1;
                if (code < 0)
                {
                    break;
                }

                retCode = code;
                int buffIndex = Family0F.Col(reader, "BuffIndex");
                int expireDate = Family0F.Col(reader, "ExpireDateConvert");
                items[count] = ((ushort)buffIndex, expireDate);
                count++;

                if (count >= MaxItems)
                {
                    _log.Warn($"[{Name}] [CPeriodBuff][Select] Period Item List Count Over {MaxItems}, User Id : {account}");
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        if (retCode < 0 || count <= 0 || count > MaxItems)
        {
            _log.Info($"[{Name}] account={account} retCode={retCode} count={count} → 不回包");
            return;
        }

        ushort group = BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(10, 2));
        for (int i = 0; i < count; i++)
        {
            byte[] resp = new byte[FrameSize];
            resp[10] = (byte)retCode;
            BinaryPrimitives.WriteUInt16LittleEndian(resp.AsSpan(12, 2), group);
            BinaryPrimitives.WriteUInt16LittleEndian(resp.AsSpan(14, 2), items[i].buffIndex);
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(16, 4), items[i].expireDate);
            await connection.SendFrameAsDevsAsync(resp, 0xE8, 0x03, cancellationToken).ConfigureAwait(false);
        }

        _log.Info($"[{Name}] account={account} retCode={retCode} count={count} → 已发 {count} 帧");
    }
}
