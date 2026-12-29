using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CArcaBattle (P1, 实装 2026-09-05)。IDA 还原自原版 sub_14000A560 (0xF8/0x3E):
///   请求: byte@12(状态) → EXEC WZ_ArcaBattleProcInsert(byte)
///   回包 11B: [10]=status(响应 sub=0x40, 原版硬编码)
/// </summary>
internal sealed class CArcaBattleHandler : IDataHandler
{
    private readonly byte _sub;
    public byte Head => 0xF8;
    public byte? SubHead => _sub;
    public string Name => "CArcaBattle(0xF8/" + _sub.ToString("X2") + ")";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;
    private readonly GroupMulticastDelegate? _broadcastToGroup;

    public CArcaBattleHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options,
        GroupMulticastDelegate? broadcastToGroup = null)
    {
        _sub = sub; _log = log; _db = db; _options = options; _broadcastToGroup = broadcastToGroup;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] b = packet.ToArray();

        try
        {
            using var conn = _db.Create();
            byte status;
            if (_sub == 0x3E)
            {
                status = b.Length > 12 ? b[12] : (byte)0;
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    cmd.CommandText = "EXEC WZ_ArcaBattleProcInsert ?";
                    cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.TinyInt) { Value = status });
                    await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
            }
            else
            {
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    cmd.CommandText = "EXEC WZ_ArcaBattleProcSelect";
                    var r = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                    status = ToStatusByte(r);
                }
            }
            // 原版回 11B: [10]=status
            var resp = new byte[11];
            resp[0] = 0x38;
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), 11);
            resp[5] = 0xF9;
            resp[6] = 0x40; // 原版硬编码响应 sub
            resp[8] = 0xF8;
            resp[10] = status;
            // 原版 FUN_14000A560 :7705-7708：0x3E 结果只发给槽分组 == req[10..11] 的 GS；
            // 0x3F 查询仍单播请求方。
            if (_sub == 0x3E && _broadcastToGroup is not null)
            {
                ushort group = b.Length >= 12 ? System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(10, 2)) : (ushort)0;
                await _broadcastToGroup(resp, 0xF8, 0x40, group, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await connection.SendFrameAsDevsAsync(resp, 0xF8, 0x40, cancellationToken).ConfigureAwait(false);   // 原版硬编码 sub=0x40
            }
            _log.Info($"[{Name}] sub=0x{_sub:X2} status={status}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    /// <summary>原版按 atoi 后赋 char：非数字=0、越界按 8 位截断，不因脏值丢整帧。</summary>
    internal static byte ToStatusByte(object? v)
    {
        if (v is null or DBNull) return 0;
        try
        {
            return unchecked((byte)Convert.ToInt64(v));
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
        {
            return 0;
        }
    }
}
