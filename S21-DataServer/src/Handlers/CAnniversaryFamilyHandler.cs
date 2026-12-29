using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CAnniversaryFamily (0x10/0x50 · 0x10/0x55) — IDA sub_140005030 / sub_1400054C0
/// + 原版 golden 实证(2026-09-07, calib01 夹具)。09-06 版的行结构/尾部 count 均有误, 本版重写。
/// 查询键 AccountIndex = req[24..31](GS 填入), 两版一致。
///
/// 0x50 (AnniversaryEvent, 行 32B):
///   回包 len=40+rows*32: [10..20]=req[12..22](Account 11B@10 起!) [21..23]=0
///   [24..31]=req[24..31](AccountIndex) [32..33]=GS号(req[10..11]) [34..35]=行数 u16 [36..39]=垃圾(掩)
///   行 32B: QuestIndex(i32) QuestState(i32) ObjectiveCount(i32) req[14..17]回显(i32)
///           StartTime(i64) EndTime(i64)
/// 0x55 (AnniversaryEventReward, 行 8B):
///   回包 len=40+rows*8: [10..11]=GS号 [12..22]=req[12..22](Account) [23]=垃圾(掩)
///   [24..31]=req[24..31] [32..33]=行数 u16 [34..39]=垃圾(掩)
///   行 8B: RewardLevel(i32) RewardState(i32)
/// </summary>
internal sealed class CAnniversaryFamilyHandler : IDataHandler
{
    private readonly byte _sub;
    public byte Head => 0x10;
    public byte? SubHead => _sub;
    public string Name => "CAnniversary(0x10/" + _sub.ToString("X2") + ")";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CAnniversaryFamilyHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _sub = sub; _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        if (packet.Length < 32) { _log.Warn($"[{Name}] too short"); return; }
        byte[] b = packet.ToArray();
        long accountIndex = BitConverter.ToInt64(b, 24);

        try
        {
            List<byte[]> rows;
            if (_sub == 0x50)
            {
                rows = new List<byte[]>();
                using var conn = _db.Create();
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "SELECT QuestIndex, QuestState, QuestObjectiveCount, StartTime, EndTime FROM AnniversaryEvent WHERE AccountIndex=?";
                AddP(cmd, accountIndex, OdbcType.BigInt);
                using (var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        var row = new byte[32];
                        SetI32(row, 0, reader, 0);  // QuestIndex
                        SetI32(row, 4, reader, 1);  // QuestState
                        SetI32(row, 8, reader, 2);  // QuestObjectiveCount
                        // [12..15] = req[14..17] 回显(原版模板 v9 常量, golden 'lib0' 实证)
                        if (b.Length >= 18) Array.Copy(b, 14, row, 12, 4);
                        long st = reader.IsDBNull(3) ? 0 : Convert.ToInt64(reader[3]);
                        long et = reader.IsDBNull(4) ? 0 : Convert.ToInt64(reader[4]);
                        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(row.AsSpan(16, 8), st);
                        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(row.AsSpan(24, 8), et);
                        rows.Add(row);
                    }
                }
            }
            else // 0x55
            {
                rows = new List<byte[]>();
                using var conn = _db.Create();
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "SELECT RewardLevel, RewardState FROM AnniversaryEventReward WHERE AccountIndex=?";
                AddP(cmd, accountIndex, OdbcType.BigInt);
                using (var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        var row = new byte[8];
                        SetI32(row, 0, reader, 0);  // RewardLevel
                        SetI32(row, 4, reader, 1);  // RewardState (nchar, atoi 语义)
                        rows.Add(row);
                    }
                }
            }

            int rowSize = _sub == 0x50 ? 32 : 8;
            int bodyLen = 40 + rows.Count * rowSize;
            var resp = new byte[bodyLen];
            resp[0] = 0x38;
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), bodyLen);
            resp[5] = 0xF9; resp[6] = _sub; resp[8] = 0x10;

            if (_sub == 0x50)
            {
                // [10..20] = req[12..22] (Account 11B 从偏移 10 起, golden 实证)
                CopyEcho(b, resp, 12, 22, 10);
                CopyEcho(b, resp, 24, 31, 24);
                if (b.Length >= 12) Array.Copy(b, 10, resp, 32, 2); // GS号@32
                System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(resp.AsSpan(34, 2), (ushort)rows.Count);
                // [21..23]=0, [36..39]=0(原版垃圾, 掩码覆盖)
            }
            else
            {
                if (b.Length >= 12) Array.Copy(b, 10, resp, 10, 2); // GS号@10
                CopyEcho(b, resp, 12, 22, 12);                       // Account@12
                CopyEcho(b, resp, 24, 31, 24);                       // AccountIndex 区回显
                System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(resp.AsSpan(32, 2), (ushort)rows.Count);
                // [23]=0, [34..39]=0(原版垃圾, 掩码覆盖)
            }

            int off = 40;
            foreach (var r in rows) { Array.Copy(r, 0, resp, off, rowSize); off += rowSize; }
            await connection.SendFrameAsDevsAsync(resp, 0x10, _sub, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] query AccountIndex={accountIndex} rows={rows.Count}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    internal static int ScalarI32(object? v)
    {
        if (v is null || v is DBNull) return -1;
        try { return Convert.ToInt32(v); }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
        {
            return 0;   // 原版 atoi(非数字) = 0
        }
    }

    private static void SetI32(byte[] row, int off, System.Data.Common.DbDataReader reader, int col)
    {
        int v = reader.IsDBNull(col) ? -1 : ScalarI32(reader[col]);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(row.AsSpan(off, 4), v);
    }

    private static void CopyEcho(byte[] req, byte[] resp, int srcStart, int srcEnd, int dstStart)
    {
        int len = srcEnd - srcStart + 1;
        if (req.Length >= srcEnd + 1)
            Array.Copy(req, srcStart, resp, dstStart, len);
    }

    private static void AddP(OdbcCommand cmd, object v, OdbcType t) =>
        cmd.Parameters.Add(new OdbcParameter("@" + Guid.NewGuid().ToString("N").Substring(0, 8), t) { Value = v });
}
