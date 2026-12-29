using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CCashShopPeriodic (0x18/0x05)。★ 2026-10-24（P0-7，G4 一手伪码 <c>sub_140015680</c>）整支重写：
///
/// <para><b>请求布局</b>：count = req[32]（u8，**显式条目数**，不是按包长推）；
/// 条目 i = req[40+8i..47+8i]（8B：<c>req[40+8i]</c> i32 回显字段 + <c>req[44+8i]</c> i32 **serial（SQL 键）**）。
/// 旧实现按 (len-44)/8 推条目数且把 [44+8i] 当首字段 ⇒ 条目边界错位。</para>
///
/// <para><b>回帧</b>（基址 40 / 行宽 12 / 长度 40+12N，三处旧值 10/8/10+8N 全错）：
/// <code>
/// [10..11]=req[10..11]  [12..23]=req[12..23]  [24..31]=req[24..31]  [32]=count
/// [33..36]=req[33..36]  [37..38]=req[37..38]  [39]=req[39]
/// 行 i @ [40+12i]：[+0..3]=req[40+8i](i32)  [+4..7]=req[44+8i](i32, serial)  [+8..11]=time(i32)
/// </code>
/// SQL：<c>SELECT Time FROM CashShopPeriodicItem WHERE ItemSerial=req[44+8i]</c>，
/// 无行 ⇒ <c>INSERT (ItemSerial,0)</c>、time=0。无条目 ⇒ 仍回 40B（旧实现回 10B，GS 按 40B 解析即越界）。</para>
/// </summary>
internal sealed class CCashShopPeriodicHandler : IDataHandler
{
    public byte Head => 0x18;
    public byte? SubHead => 0x05;
    public string Name => "CCashShopPeriodic(0x18/05)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CCashShopPeriodicHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        if (packet.Length < 40) { _log.Warn($"[{Name}] too short"); return; }
        byte[] b = packet.ToArray();
        int count = b[32];

        var rows = new List<(int Echo, int Serial, int Time)>();
        try
        {
            using var conn = _db.Create();
            for (int i = 0; i < count; i++)
            {
                int echoField = BitConverter.ToInt32(b, 40 + 8 * i);
                int serial = BitConverter.ToInt32(b, 44 + 8 * i);
                int time = 0;
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT Time FROM CashShopPeriodicItem WHERE ItemSerial=?";
                    AddP(cmd, serial, OdbcType.Int);
                    var r = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                    if (r is null)
                    {
                        using var ins = (OdbcCommand)conn.CreateCommand();
                        ins.CommandText = "INSERT INTO CashShopPeriodicItem (ItemSerial,Time) VALUES (?,0)";
                        AddP(ins, serial, OdbcType.Int);
                        await ins.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        time = Convert.ToInt32(r);
                    }
                }
                rows.Add((echoField, serial, time));
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        // ★ 2026-10-25（P1-4/T7）：<b>发帧移出 try/catch。</b>
        //   旧实现在 catch 里直接 return ⇒ 异常时 GS 一帧都收不到，只能等超时重发；
        //   现在无论 SQL 成败都回帧：失败时按已收集到的行（可能 0 行）发 40B 空表帧。
        //   依据：原版 sub_140015680 的帧长恒为 40 + 12n，SQL 早退支也照样 sub_1400772F0 出去。
        byte[] resp = BuildFrame(b, rows);
        await connection.SendFrameAsDevsAsync(resp, 0x18, 0x05, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] count={count} rows={rows.Count} frameLen={resp.Length}");
    }

    /// <summary>
    /// 回帧组装（纯函数，供台架断言）：<c>40 + 12n</c> 字节。
    /// <code>
    /// [0]=0x38 [1..4]=长 [5]=0xF9 [6]=0x05 [8]=0x18
    /// [10..39] = req[10..39]  （原版 v24/v19/uStack/v18 + v20/v21/v22 四段重叠回显，净效果即 [10..39]）
    /// [32]     = 实际行数（覆盖回显里的同名字节）
    /// 行 i @[40+12i]：[+0..3]=req[40+8i](i32) [+4..7]=req[44+8i](i32, serial) [+8..11]=time(i32)
    /// </code>
    /// </summary>
    internal static byte[] BuildFrame(byte[] b, IReadOnlyList<(int Echo, int Serial, int Time)> rows)
    {
        int bodyLen = 40 + rows.Count * 12;
        var resp = new byte[bodyLen];
        resp[0] = 0x38;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), bodyLen);
        resp[5] = 0xF9; resp[6] = 0x05; resp[8] = 0x18;
        if (b.Length >= 40) Array.Copy(b, 10, resp, 10, Math.Min(30, b.Length - 10));
        resp[32] = (byte)rows.Count;
        if (b.Length >= 40) Array.Copy(b, 33, resp, 33, Math.Min(7, b.Length - 33));
        int off = 40;
        foreach (var row in rows)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(off, 4), row.Echo);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(off + 4, 4), row.Serial);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(off + 8, 4), row.Time);
            off += 12;
        }
        return resp;
    }

    private static void AddP(OdbcCommand cmd, object v, OdbcType t) =>
        cmd.Parameters.Add(new OdbcParameter("@" + Guid.NewGuid().ToString("N").Substring(0, 8), t) { Value = v });
}
