using System.Data.Common;
using System.Data.Odbc;
using System.Buffers.Binary;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CAMSData (P1, 实装 2026-09-05)。IDA 还原自原版 sub_1400247C0(0x00 读)/1400249B0(0x01 写):
///   0xF8/0x00: SELECT AMSData.Data WHERE Account → 无则回 notFound@16 + 0xFF 填充(255B)@17
///   回包 272B: [12..15]=请求[24..27]回显, [16]=notFound, [17..271]=255B Data
/// </summary>
internal sealed class CAMSDataHandler : IDataHandler
{
    private readonly byte _sub;
    public byte Head => 0xF8;
    public byte? SubHead => _sub;
    public string Name => "CAMSData(0xF8/" + _sub.ToString("X2") + ")";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CAMSDataHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _sub = sub; _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;
        // Read echoes request[24..27]; writes require the entire 255-byte blob.
        int minimum = _sub == 0x00 ? 28 : 276;
        if (_sub is not (0x00 or 0x01) || packet.Length < minimum)
        {
            _log.Warn($"[{Name}] invalid sub or short frame: {packet.Length} < {minimum}");
            return;
        }
        byte[] b = packet.ToArray();
        GbkInit.Ensure();
        string account = System.Text.Encoding.GetEncoding("GBK").GetString(b, 10, 11).Split('\0')[0];

        if (_sub == 0x00)
        {
            byte[]? data = null;
            bool found = false;
            try
            {
                using var conn = _db.Create();
                using var cmd = (DbCommand)conn.CreateCommand();
                cmd.CommandText = "SELECT Data FROM AMSData WHERE Account=?";
                cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                object? result = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                // NULL column is a present row with zeroed data; null result means no row.
                found = result is not null;
                data = result as byte[];
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.Warn($"[{Name}] db read error: {ex.Message}");
            }
            // Native query/open failures still return the 272B not-found frame.
            byte[] response = BuildReadReply(b, found, data);
            await connection.SendFrameAsDevsAsync(response, Head, 0x00, cancellationToken).ConfigureAwait(false);
            return;
        }

        try
        {
            using var conn = _db.Create();
            using var cmd = (DbCommand)conn.CreateCommand();
            byte[] data = b.AsSpan(21, 255).ToArray();
            cmd.CommandText = "UPDATE AMSData SET Data=? WHERE Account=?; " +
                "IF @@ROWCOUNT=0 INSERT INTO AMSData (Account,Data) VALUES (?,?)";
            cmd.Parameters.Add(new OdbcParameter("@d", OdbcType.VarBinary) { Value = data });
            cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
            cmd.Parameters.Add(new OdbcParameter("@ia", OdbcType.VarChar) { Value = account });
            cmd.Parameters.Add(new OdbcParameter("@id", OdbcType.VarBinary) { Value = data });
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            // Native 0x01 is write-only, including the failure direction.
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db write error: {ex.Message}");
        }
    }

    /// <summary>Native sub_1400247C0 stack frame, with intentional zero padding at [10..11].</summary>
    internal static byte[] BuildReadReply(ReadOnlySpan<byte> request, bool found, byte[]? data)
    {
        if (request.Length < 28) throw new ArgumentException("AMS read request must include echo@24", nameof(request));
        byte[] response = new byte[272];
        response[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(response.AsSpan(1, 4), response.Length);
        response[5] = 0xF9;
        response[8] = 0xF8;
        request.Slice(24, 4).CopyTo(response.AsSpan(12, 4));
        response[16] = found ? (byte)0 : (byte)1;
        if (!found) response.AsSpan(17, 255).Fill(0xFF);
        else if (data is not null) data.AsSpan(0, Math.Min(data.Length, 255)).CopyTo(response.AsSpan(17));
        return response;
    }
}
