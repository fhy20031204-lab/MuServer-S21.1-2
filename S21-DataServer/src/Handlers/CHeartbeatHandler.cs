using System.Buffers.Binary;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CHeartbeat (P1, 实装 2026-09-05)。★ 2026-10-24（P1-11/P1-12，G4 一手伪码）两支重写：
///
/// <list type="bullet">
/// <item><b>0xF8/0x39</b> → 112B 应答（sub=0x3A）。原版 <c>sub_140009DB0</c>：
///   帧 [10]=行数、[12..111] 行区每行 20B = G_Name 文本（strncpy 9 from 8，GBK 落帧）+
///   G_Number i32@+12 + OuccupyObelisk u16@+16 + ObeliskGroup u16@+18，按列名取
///   （<c>sub_140009EF0</c>，≤5 行）——V 轮 F3 订正（旧实现按列序读 5×i32 且 SP 失败仍回帧）。
///   SP 执行失败 ⇒ 不回帧（原版 (0&amp;0xfd)!=0 不成立）——2026-10-24 V 轮订正。</item>
/// <item><b>0xF8/0xF0</b> → **恒 14B 广播全部 GS**。原版 <c>FUN_140024B20</c>：
///   <c>[10]=req[10]</c>、<c>[12..13]=req[12..13]</c>（[11] 栈残留⇒0），do-loop 遍历 20 槽
///   —— 旧实现变长回显 + 只发请求方。</item>
/// </list>
/// 实测锚（直连探针 2026-09-11）：0x3E → 11B ack(sub=0x40)；0x39 → 112B(0x3A)；0xF0 → 14B(0xF0)。
/// </summary>
internal sealed class CHeartbeatHandler : IDataHandler
{
    private readonly byte _sub;
    public byte Head => 0xF8;
    public byte? SubHead => _sub;
    public string Name => "CHeartbeat(0xF8/" + _sub.ToString("X2") + ")";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;
    private readonly CSiegeBroadcastDelegate? _broadcast;

    public CHeartbeatHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options,
        CSiegeBroadcastDelegate? broadcast = null)
    {
        _sub = sub; _log = log; _db = db; _options = options; _broadcast = broadcast;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        byte[] b = packet.ToArray();
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;

        if (_sub == 0x39)
        {
            // ★ 2026-10-24（V 轮 F3/P1 订正）：行 20B 结构 = G_Name 文本区（FUN_140009EF0 :7470 附近
            //   strncpy_s(dst,9,src,8) 落行 +0..8（≤8 字节+NUL），[9..11]=0）+ G_Number i32@+12（:7503
            //   附近 *(int*)(行+0xc)）+ OuccupyObelisk u16@+16（:7526 附近 行+0x10）+ ObeliskGroup u16@+18
            //   （行+0x12）——全部**按列名**取（旧实现按 SQL 列序读 5×i32，G_Name 字符串列 Convert.ToInt32
            //   抛异常 ⇒ rows=0 全零体）。缺列默认：G_Number=-1、OO/OG=0xffff；NULL→0（原版绑定行缓冲零清）。
            //   ≤5 行；FUN_140009DB0 :7396-7427 把行区 memcpy 进帧 [12..111]，[10]=行数。
            //   ★ SP 执行失败 ⇒ 不回帧：FUN_140009EF0 返 0 → FUN_140009DB0 :7391 掩码门 (0&0xfd)!=0
            //   不成立 → 无 send（旧实现 catch 后回全零体，系 E 轮"§四#5 同向"误登记——2026-10-24 V 轮订正）。
            int rows = 0;
            var body = new byte[100];   // 帧[12..111]
            GbkInit.Ensure();
            var gbk = System.Text.Encoding.GetEncoding("GBK");
            bool ok39 = false;
            try
            {
                using var conn = _db.Create();
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "EXEC WZ_ArcaBattleWinGuildSelect";
                using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (rows < 5 && await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    var row = new byte[20];
                    int nameOrd = OrdByName(reader, "G_Name");
                    if (nameOrd >= 0 && !reader.IsDBNull(nameOrd))
                    {
                        byte[] gn = gbk.GetBytes(reader[nameOrd].ToString() ?? "");
                        Array.Copy(gn, 0, row, 0, Math.Min(8, gn.Length));   // strncpy 9 from 8：[+0..7] 文本、[+8]=0
                    }
                    int numOrd = OrdByName(reader, "G_Number");
                    BinaryPrimitives.WriteInt32LittleEndian(row.AsSpan(12, 4),
                        numOrd < 0 ? -1 : reader.IsDBNull(numOrd) ? 0 : Convert.ToInt32(reader[numOrd]));
                    int ooOrd = OrdByName(reader, "OuccupyObelisk");
                    BinaryPrimitives.WriteUInt16LittleEndian(row.AsSpan(16, 2),
                        ooOrd < 0 ? (ushort)0xFFFF : reader.IsDBNull(ooOrd) ? (ushort)0 : (ushort)Convert.ToInt32(reader[ooOrd]));
                    int ogOrd = OrdByName(reader, "ObeliskGroup");
                    BinaryPrimitives.WriteUInt16LittleEndian(row.AsSpan(18, 2),
                        ogOrd < 0 ? (ushort)0xFFFF : reader.IsDBNull(ogOrd) ? (ushort)0 : (ushort)Convert.ToInt32(reader[ogOrd]));
                    row.CopyTo(body, rows * 20);
                    rows++;
                }
                ok39 = true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.Warn($"[{Name}] WinGuildSelect failed: {ex.Message}");
            }

            if (ok39)   // SP 失败不回帧（原版 (0&0xfd)!=0 不成立）——2026-10-24 V 轮订正
            {
                var hb = new byte[112];
                hb[0] = 0x38;
                BinaryPrimitives.WriteInt32LittleEndian(hb.AsSpan(1, 4), 112);
                hb[5] = 0xF9; hb[6] = 0x3A; hb[8] = 0xF8;
                hb[10] = (byte)rows;
                body.CopyTo(hb, 12);
                await connection.SendFrameAsDevsAsync(hb, 0xF8, 0x3A, cancellationToken).ConfigureAwait(false);
                _log.Info($"[{Name}] sub=0x39 -> 0xF8/0x3A (112B, winGuildRows={rows})");
            }
            else
            {
                _log.Info($"[{Name}] sub=0x39 WinGuildSelect failed -> no reply (原版 FUN_140009EF0 返 0)");
            }
            return;
        }

        if (_sub == 0xF0)
        {
            // 原版 FUN_140024B20：恒 14B，[10]=req[10]、[12..13]=req[12..13]，广播全部活跃 GS。
            if (_broadcast is null)
            {
                _log.Warn($"[{Name}] no broadcast delegate wired; echo to requester only");
                await SendF0EchoAsync(b, connection, cancellationToken).ConfigureAwait(false);
                return;
            }
            var frame = new byte[14];
            frame[0] = 0x38;
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), 14);
            frame[5] = 0xF9; frame[6] = 0xF0; frame[8] = 0xF8;
            if (b.Length > 10) frame[10] = b[10];
            if (b.Length >= 14) BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(12, 2), BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(12, 2)));
            await _broadcast(frame, 0xF8, 0xF0, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] sub=0xF0 -> broadcast 14B to all GS");
            return;
        }

        // 0x3E 由 CArcaBattleHandler(0x3E) 注册承接（DataServerHost:363），本类只注册 0x39/0xF0。
        _log.Info($"[{Name}] sub=0x{_sub:X2} no reply (原版实测不回)");
    }

    /// <summary>按列名取序号（缺列返 -1，由调用方落原版缺列默认值）——0xF8/39 行结构按名取列用。</summary>
    private static int OrdByName(System.Data.Common.DbDataReader reader, string name)
    {
        try { return reader.GetOrdinal(name); }
        catch (IndexOutOfRangeException) { return -1; }
    }

    private static async Task SendF0EchoAsync(byte[] b, ServerConnection connection, CancellationToken cancellationToken)
    {
        var echo = DataProtocol.BuildDevsResponse(0xF8, 0xF0, b.Length > 10 ? b[10..] : Array.Empty<byte>());
        await connection.SendFrameAsDevsAsync(echo, 0xF8, 0xF0, cancellationToken).ConfigureAwait(false);
    }
}
