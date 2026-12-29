using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CCastleNpc（实装 2026-09-14，A 档手工项）。IDA 还原自主分发器 case 0x84/0x89（无 sub 分流）:
///   请求: [10..11]=MapSvrGroup(u16) [12..15]=条目数(i32)，条目 28B 步长自 [16]:
///         i32×6 @+0/+4/+8/+12/+16/+20, u8×3 @+24/+25/+26
///   流程: DELETE MuCastle_NPC WHERE MAP_SVR_GROUP=? → 失败则 result=0；
///         逐条 EXEC WZ_CS_ReqNpcBuy(0x84) / WZ_CS_ReqNpcUpdate(0x89)（10 参）→ 任一失败 result=0；
///         全部成功（含条目数≤0）→ result=1
///   回包恒发 20B: [6]=0x00（★2026-10-24 订正：原版常量 8650752=0x00840000 / 8978432=0x00890000，
///     小端展开即 [6]=0x00 [7]=0x00 [8]=head [9]=0 —— 旧 docstring 把低 16 位 0x0000 误算成 0x0040；
///     主分发器 _disp_1400296e0.c case 0x84/0x89 双证，S13 语料 GD_RespNpcBuy 同码 0x00 旁证）
///     [12..15]=result(i32) [16..17]=req[10..11] 回显 [18..19] 残留→0
/// </summary>
internal sealed class CCastleNpcHandler : IDataHandler
{
    private readonly byte _head;
    private readonly string _proc;
    public byte Head => _head;
    public byte? SubHead => null;
    public string Name => $"CCastleNpc(0x{_head:X2})";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CCastleNpcHandler(byte head, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _head = head;
        _proc = head == 0x84 ? "WZ_CS_ReqNpcBuy" : "WZ_CS_ReqNpcUpdate";
        _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 16) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }

        ushort mapSvrGroup = BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(10, 2));
        int count = BitConverter.ToInt32(req, 12);
        int result = 1;
        try
        {
            using var conn = _db.Create();
            using (var del = (OdbcCommand)conn.CreateCommand())
            {
                del.CommandText = "DELETE MuCastle_NPC WHERE MAP_SVR_GROUP = ?";
                del.Parameters.Add(new OdbcParameter("@g", OdbcType.Int) { Value = (int)mapSvrGroup });
                await del.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                // 原版只判 DS_SQLExec 返回值（成功=1）；失败经异常路径 → result=0
            }
            if (result != 0)
            {
                for (int i = 0; i < count; i++)
                {
                    int o = 16 + 28 * i;
                    if (o + 27 > req.Length)
                    {
                        _log.Warn($"[{Name}] truncated at npc {i}/{count} (frame {req.Length}B) → result=0");
                        result = 0;
                        break;
                    }
                    using var cmd = (OdbcCommand)conn.CreateCommand();
                    cmd.CommandText = $"EXEC {_proc} ?, ?, ?, ?, ?, ?, ?, ?, ?, ?";
                    cmd.Parameters.Add(new OdbcParameter("@g", OdbcType.Int) { Value = (int)mapSvrGroup });
                    for (int k = 0; k < 6; k++)
                        cmd.Parameters.Add(new OdbcParameter($"@d{k}", OdbcType.Int) { Value = BitConverter.ToInt32(req, o + 4 * k) });
                    for (int k = 0; k < 3; k++)
                        cmd.Parameters.Add(new OdbcParameter($"@b{k}", OdbcType.TinyInt) { Value = req[o + 24 + k] });
                    await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
            result = 0;
        }

        var resp = new byte[20];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), 20);
        resp[5] = 0xF9;
        resp[6] = 0x00;                     // ★2026-10-24：原版 8650752=0x00840000/8978432=0x00890000 → [6]=0x00（旧 0x40 系 docstring 误算笔误）
        resp[8] = _head;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(12, 4), result);
        Buffer.BlockCopy(req, 10, resp, 16, 2);
        await connection.SendFrameAsDevsAsync(resp, _head, 0x00, cancellationToken).ConfigureAwait(false);   // ★2026-10-24 回帧 sub=0x00（原版 case 0x84/0x89 常量低字 0x0000）
        _log.Info($"[{Name}] MapSvrGroup={mapSvrGroup} count={count} result={result}");
    }
}
