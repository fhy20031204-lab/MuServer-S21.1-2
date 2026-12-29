using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CGensRank（实装 2026-09-14）。IDA 还原自原版 sub_140046A40 (head=0x11, sub=0x02):
///   请求: [10..11]=会话u16(回显) [12..42]=会话上下文(分段回显) [48..55]=CharacterIndex(i64)
///   两段 SQL:
///     ① SELECT Family FROM Gens_Rank WHERE CharacterIndex=%I64d
///     ② EXEC WZ_GetCharacterGensInfo %I64d,%d   (CharacterIndex, Family)
///   回包恒发 56B（成功/失败路径都走 DS_SendPacket）:
///     [10..11]=[12..22]=[24..42] 请求回显（[23] 为原版栈残留，不写）
///     [43]=结果标志（0=②成功，1=①或②失败/无行）
///     [44]=Family（①失败时保持 0；列缺失→0xFF）
///     [45..47]=原版栈残留（实测恒 FF FF 00）→ 按项目约定保持 0
///     [48..51]=Rank，[52..55]=Contribution（②失败时全 0；列缺失→-1；NULL→atoi("")=0）
///   替换原 CEchoFrameHandler(0x11,0x02) 占位（该占位只回显不执行 SQL，且 EchoLen=43
///   把 FixedTail "01 00 FF" 错放到 [53..55]，真帧实为 [43..45] 的失败标志+残留）。
/// </summary>
internal sealed class CGensRankHandler : IDataHandler
{
    public byte Head => 0x11;
    public byte? SubHead => 0x02;
    public string Name => "CGensRank(0x11/0x02)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CGensRankHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 56) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }

        long characterIndex = BitConverter.ToInt64(req, 48);
        byte result = 1;        // [43] 默认失败（①失败即失败）
        byte family = 0;        // [44] ①失败时保持 0
        int rank = 0, contribution = 0;   // v29 初始 0

        try
        {
            using var conn = _db.Create();

            // ① SELECT Family FROM Gens_Rank WHERE CharacterIndex=%I64d
            bool hasFamily = false;
            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                cmd.CommandText = "SELECT Family FROM Gens_Rank WHERE CharacterIndex=?";
                cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
                using var r = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (await r.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    // v14 = atoi(Family) 截 u8；列缺失→-1→0xFF；NULL→0
                    family = (byte)ReadColumnAsInt(r, "Family");
                    hasFamily = true;
                }
            }

            if (hasFamily)
            {
                // ② EXEC WZ_GetCharacterGensInfo %I64d,%d
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "EXEC WZ_GetCharacterGensInfo ?, ?";
                cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
                cmd.Parameters.Add(new OdbcParameter("@f", OdbcType.Int) { Value = (int)family });
                using var r = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (await r.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    rank = ReadColumnAsInt(r, "Rank");                       // 列缺失→-1，NULL→0
                    contribution = ReadColumnAsInt(r, "Contribution");       // v13 初始 -1，同语义
                    result = 0;
                }
                // ②无行: LABEL_24 → result 保持 1，[44] 已有 Family，[48..55]=0
            }
            // ①无行: LABEL_24 → [43]=1 [44]=0 [48..55]=0（仍回包）
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");   // 原版 DS_SQLExec 失败同走 LABEL_24
        }

        var resp = new byte[56];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), 56);
        resp[5] = 0xF9;
        resp[6] = 0x02;
        resp[8] = 0x11;
        CopyEcho(req, resp, 10, 12);   // [10..11]
        CopyEcho(req, resp, 12, 23);   // [12..22]（v26: qword@12 + dword@19）
        // [23] 原版栈残留 → 不写
        CopyEcho(req, resp, 24, 32);   // [24..31]（qword@24）
        CopyEcho(req, resp, 32, 43);   // [32..42]（v27: qword@32 + dword@39）
        resp[43] = result;
        resp[44] = family;
        // [45..47] 原版栈残留（实测 FF FF 00）→ 保持 0
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(48, 4), rank);
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(52, 4), contribution);
        await connection.SendFrameAsDevsAsync(resp, 0x11, 0x02, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] CharacterIndex={characterIndex} result={result} family={family} rank={rank} contribution={contribution}");
    }

    private static void CopyEcho(byte[] req, byte[] resp, int from, int toExcl)
        => Buffer.BlockCopy(req, from, resp, from, toExcl - from);

    /// <summary>复刻原版 QueryManager 列查找语义：列缺失=-1，NULL=0（atoi("")），否则解析为 int。</summary>
    private static int ReadColumnAsInt(OdbcDataReader reader, string column)
    {
        int ord;
        try { ord = reader.GetOrdinal(column); }
        catch { return -1; }
        return reader.IsDBNull(ord) ? 0 : Convert.ToInt32(reader.GetValue(ord));
    }
}
