using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CArtifactSystem (0x75/0x00) — IDA sub_14000C8A0 + 原版 golden 实证(2026-09-07)。
/// 旧版回 C1 帧(错误); 原版是 0x38 帧。请求 56B: CharacterIndex[48..55](i64)。
/// 回包 len=40+rows*29:
///   [6]=0x00回显 [10..11]=GS回显 [12..22]=req回显 [24..31]=req回显
///   [32..35]=行数(u32) [36..39]=0 [40..]=行×29B: GroupIndex(1) Slot(1) ArtifactLevel(1) ArtifactColor(1) ItemInfo(25B)
/// </summary>
internal sealed class CArtifactSystemHandler : IDataHandler
{
    public byte Head => 0x75;
    public byte? SubHead => 0x00;
    public string Name => "CArtifactSystem(0x75/0x00)";

    private const int RowSize = 29;

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CArtifactSystemHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] b = packet.ToArray();
        if (b.Length < 56) { _log.Warn($"[{Name}] too short: {b.Length}"); return; }
        long characterIndex = BitConverter.ToInt64(b, 48);

        try
        {
            var rows = new List<byte[]>();
            using (var conn = _db.Create())
            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                cmd.CommandText = "SELECT GroupIndex, Slot, ArtifactLevel, ArtifactColor, ItemInfo FROM ArtifactSystem WHERE CharacterIndex=?";
                cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = characterIndex });
                using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    var row = new byte[RowSize];
                    row[0] = ToByte(reader, 0);
                    row[1] = ToByte(reader, 1);
                    row[2] = ToByte(reader, 2);
                    row[3] = ToByte(reader, 3);
                    if (!reader.IsDBNull(4))
                    {
                        byte[] itemInfo = reader[4] is byte[] bb ? bb : System.Text.Encoding.ASCII.GetBytes(reader[4].ToString() ?? "");
                        Array.Copy(itemInfo, 0, row, 4, Math.Min(25, itemInfo.Length));
                    }
                    rows.Add(row);
                }
            }

            int bodyLen = 40 + rows.Count * RowSize;
            var resp = new byte[bodyLen];
            resp[0] = 0x38;
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), bodyLen);
            resp[5] = 0xF9; resp[6] = 0x00; resp[8] = 0x75;
            CopyEcho(b, resp, 10, 22);
            CopyEcho(b, resp, 24, 31);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(32, 4), rows.Count);
            int off = 40;
            foreach (var row in rows) { Array.Copy(row, 0, resp, off, RowSize); off += RowSize; }
            await connection.SendFrameAsDevsAsync(resp, 0x75, 0x00, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] query CharacterIndex={characterIndex} rows={rows.Count}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    private static byte ToByte(System.Data.Common.DbDataReader reader, int i) => ScalarToByte(reader[i]);

    /// <summary>
    /// 原版取值语义（<c>sub_14000C8A0</c>）：列名找不到 ⇒ -1；列存在但 NULL ⇒ ODBC 空串 ⇒ <c>atoi("")=0</c>；
    /// 其余 <c>atoi</c> 后**赋给 char</c> ⇒ **8 位截断**（300→0x2C，-1→0xFF）。
    /// ★ 2026-10-17 子 agent 核对 + 主线复核：旧实现 DBNull→0xFF（错）且 <c>Convert.ToByte</c> 越界抛异常（整帧不发）。
    /// <c>SELECT *</c> 下列名恒存在 ⇒ 原版的 -1 分支是死支，NULL 必须映射 0。
    /// </summary>
    internal static byte ScalarToByte(object? v)
    {
        if (v is null || v is DBNull) return 0;
        try { return unchecked((byte)Convert.ToInt64(v)); }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
        {
            return 0;   // 原版 atoi(非数字)=0，不因脏值丢整帧
        }
    }

    private static void CopyEcho(byte[] req, byte[] resp, int start, int endInclusive)
    {
        int len = endInclusive - start + 1;
        if (req.Length >= endInclusive + 1)
            Array.Copy(req, start, resp, start, len);
    }
}
