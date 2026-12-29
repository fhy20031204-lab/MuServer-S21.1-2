using System.Buffers.Binary;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CMuHelperPlus (P1, 实装 2026-09-05)。原版 <c>sub_1400597E0</c>（0x17/0x31，IDA 伪码 ds_decomp.json funcs[152]）。
/// <para>★ <b>2026-10-24 按原版帧面订正</b>（F 轮 P1-6：旧实现标志@[10]payload、只 4 列、缺回显/尾 dword）：</para>
/// <code>
/// 48B 恒回（SQL 失败也发）:
///   [12..15] = req[32..35] 回显（v3=*(DWORD*)(a2+32)）
///   [16]     = 无行标志（1 = SELECT 失败/无行；0 = 有行）
///   [20..43] = 六列 i32: MainIndex@20 · HuntingZone@24 · HuntingElement@28 ·
///              DieCount@32 · SetUpPartyMatching@36 · NoPartyMatching@40（缺列 → -1）
///   [44..47] = -1（原版命中 10s 内内存会话时为会话值 v25[16]；本侧无该会话表 → 恒 -1）
///   [17..19]/[10..11] 原版未写 → 0
/// </code>
/// </summary>
internal sealed class CMuHelperPlusHandler : IDataHandler
{
    private readonly byte _sub;
    public byte Head => 0x17;
    public byte? SubHead => _sub;
    public string Name => "CMuHelperPlus(0x17/" + _sub.ToString("X2") + ")";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CMuHelperPlusHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _sub = sub; _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        if (packet.Length < 48) { _log.Warn($"[{Name}] too short"); return; }
        byte[] req = packet.ToArray();
        long characterIndex = BitConverter.ToInt64(req, 40);

        // 48B 恒回（原版 SQL 失败/无行支同样走到唯一的 send）
        var resp = new byte[48];
        Buffer.BlockCopy(req, 32, resp, 12, 4);            // ★ [12..15]=req[32..35] 回显
        resp[44] = 0xFF; resp[45] = 0xFF; resp[46] = 0xFF; resp[47] = 0xFF;   // ★ [44..47]=-1（原版 v56 缺省值）
        byte flag = 1;                                     // ★ 无行标志@[16]（旧实现误写 [20]）
        var cols = new int?[6];

        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT MainIndex, HuntingZone, HuntingElement, DieCount, SetUpPartyMatching, NoPartyMatching " +
                              "FROM MuHelperPlus WHERE CharacterIndex=?";
            AddP(cmd, characterIndex, OdbcType.BigInt);
            using (var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    flag = 0;
                    for (int i = 0; i < 6; i++)
                        cols[i] = reader.IsDBNull(i) ? -1 : Convert.ToInt32(reader[i]);   // 原版缺列 → -1
                }
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error → 无行标志回包: {ex.Message}");   // 原版 SQL 失败支 v49=1 恒发
        }

        resp[16] = flag;
        for (int i = 0; i < 6; i++)
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(20 + i * 4, 4), cols[i] ?? -1);   // ★ 六列@20..43

        await connection.SendFrameAsDevsAsync(resp, 0x17, _sub, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] CharacterIndex={characterIndex} flag={flag}");
    }

    private static void AddP(OdbcCommand cmd, object v, OdbcType t) =>
        cmd.Parameters.Add(new OdbcParameter("@" + Guid.NewGuid().ToString("N").Substring(0, 8), t) { Value = v });
}
