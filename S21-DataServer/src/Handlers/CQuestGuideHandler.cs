using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CQuestGuide (0x10/0x80) — IDA sub_140062A70 + 原版 golden 实证(2026-09-07)。
/// 旧版 56B 布局臆造; 原版定长 48B。请求 56B: CharacterIndex[48..55](i64)。
/// 回包 48B:
///   [6]=0x80回显 [10..17]=req[12..19]回显 [17..20]=req[19..22]回显 [24..31]=req[24..31]回显
///   [32..33]=GS号(req[10..11])回显 [34]=行存在标志(0=有行,1=无行/SQL失败)
///   [36..39]=QuestIndex(i32) [40..43]=QuestState(i32) [44..47]=QuestObjetiveCount(i32)
/// </summary>
internal sealed class CQuestGuideHandler : IDataHandler
{
    public byte Head => 0x10;
    public byte? SubHead => 0x80;
    public string Name => "CQuestGuide(0x10/80)";

    private const int Len = 48;

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CQuestGuideHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        if (packet.Length < 56) { _log.Warn($"[{Name}] too short"); return; }
        byte[] b = packet.ToArray();
        long characterIndex = BitConverter.ToInt64(b, 48);

        int qi = -1, qs = -1, qo = -1;
        bool found = false;
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT QuestIndex, QuestState, QuestObjetiveCount FROM QuestGuide WHERE CharacterIndex=?";
            cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = characterIndex });
            using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                found = true;
                qi = reader.IsDBNull(0) ? -1 : Convert.ToInt32(reader[0]);
                qs = reader.IsDBNull(1) ? -1 : Convert.ToInt32(reader[1]);
                qo = reader.IsDBNull(2) ? -1 : Convert.ToInt32(reader[2]);
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        var resp = new byte[Len];
        resp[0] = 0x38;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), Len);
        resp[5] = 0xF9; resp[6] = 0x80; resp[8] = 0x10;
        CopyEcho(b, resp, 12, 22, 10);   // [10..20] = req[12..22]
        CopyEcho(b, resp, 24, 31, 24);
        if (b.Length >= 12) Array.Copy(b, 10, resp, 32, 2); // GS号@32
        resp[34] = found ? (byte)0 : (byte)1;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(36, 4), qi);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(40, 4), qs);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(44, 4), qo);
        await connection.SendFrameAsDevsAsync(resp, 0x10, 0x80, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] CharacterIndex={characterIndex} found={found}");
    }

    /// <summary>回包[dstStart..dstEnd] = 请求[srcStart..srcEnd]</summary>
    private static void CopyEcho(byte[] req, byte[] resp, int srcStart, int srcEnd, int dstStart)
    {
        int len = srcEnd - srcStart + 1;
        if (req.Length >= srcEnd + 1)
            Array.Copy(req, srcStart, resp, dstStart, len);
    }
}
