using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CLuckyItem（实装 2026-09-14，A 档手工项）。IDA 还原自主分发器 case 0x22（按 pkt[6] 分支）:
///   sub 0x00 读 → sub_1400567B0: LuckyItem 逐条读取并打包动态回包
///     条目数=req[32](u8)，条目 8B 步长自 [40]: flag=req[40+8i](u8) serial=req[44+8i](i32)
///     每条: SELECT DurabilitySmall FROM LuckyItem WHERE ItemSerial=?
///       无行 → INSERT (serial,0)，dur=0；有行 → dur=atoi(缺失→-1，NULL→0)
///       ★ 执行失败与「无行」在原版是同一支（:46 `!sub_140061E40(..) || SQLFetch==100`）⇒
///         坏行按 dur=0 继续打包后续条目；INSERT 自身的返回值原版不判。
///     回包 = 40B 头 + 12B×条数: 头 [1..4]=总长(40+12n) [6..9]=0x00220000（[6]=0 [8]=0x22）
///       [10..11]=req 回显 [12..31]=req 回显 [32]=打包条数 [33..39]=原版栈残留→0
///     每条 12B: [0]=flag [1..3]=指针残留→0 [4..7]=serial [8..11]=dur
///   sub 0x4A 写 → 逐条 upsert（不回包）:
///     条目数=req[23](u8)，条目 8B 步长自 [24]: serial=req[24+8i] dur=req[28+8i]
///     probe SELECT ItemSerial → 无行 INSERT(serial,dur) / 有行 UPDATE DurabilitySmall=dur
///     ★ 与读侧同形：探针执行失败并入「无行」支；INSERT/UPDATE 的返回值原版不判，
///       坏条目只跳过本条并继续后续（旧实现让异常截断整批）。该支原版不回帧，故无 A/B 例，
///       由 BatchX X9 的门断言 + 本注释锚定。
///   其它 sub：原版静默 return 1（不注册，交 Census 兜底）。
/// </summary>
internal sealed class CLuckyItemHandler : IDataHandler
{
    public byte Head => 0x22;
    public byte? SubHead => null;
    public string Name => "CLuckyItem(0x22)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CLuckyItemHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();

        if (obs.SubHead == 0x00) await HandleRead(req, connection, cancellationToken).ConfigureAwait(false);
        else if (obs.SubHead == 0x4A) await HandleWrite(req, cancellationToken).ConfigureAwait(false);
        // 其它 sub：原版静默 return 1
    }

    // ---- sub 0x00 读取打包（动态长回包）----
    private async Task HandleRead(byte[] req, ServerConnection connection, CancellationToken ct)
    {
        if (req.Length < 33) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }
        int count = req[32];
        var body = new byte[Math.Max(0, count) * 12];
        int packed = 0;
        try
        {
            using var conn = _db.Create();
            for (int i = 0; i < count; i++)
            {
                int flagOff = 40 + 8 * i;
                if (flagOff + 8 > req.Length) break;   // 按帧长截断（原版固定缓冲）
                byte flag = req[flagOff];
                int serial = BitConverter.ToInt32(req, flagOff + 4);
                int dur;
                // 原生 :46-58 把「SELECT 执行失败」与「无行」折成同一支：INSERT(serial,0) 后 dur=0，
                // 且 INSERT 自身失败也不中断循环（返回值不判）⇒ 条目级异常必须就地收敛，
                // 不能让一条坏行把后续条目全丢掉（旧实现正是如此，异常直冲外层 catch）。
                try
                {
                    using var cmd = (OdbcCommand)conn.CreateCommand();
                    cmd.CommandText = "SELECT DurabilitySmall FROM LuckyItem WHERE ItemSerial=?";
                    cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = serial });
                    bool hasRow;
                    int? raw = null;
                    using (var r = (OdbcDataReader)await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
                    {
                        hasRow = await r.ReadAsync(ct).ConfigureAwait(false);
                        if (hasRow) raw = QueryManagerCodec.ColumnAsInt(r, "DurabilitySmall");
                    }
                    if (hasRow) dur = raw!.Value;
                    else
                    {
                        try
                        {
                            using var ins = (OdbcCommand)conn.CreateCommand();
                            ins.CommandText = "INSERT INTO LuckyItem (ItemSerial,DurabilitySmall) VALUES (?,0)";
                            ins.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = serial });
                            await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                        }
                        catch (Exception insEx) { _log.Warn($"[{Name}] insert skipped: {insEx.Message}"); }
                        dur = 0;
                    }
                }
                catch (Exception ex)
                {
                    _log.Warn($"[{Name}] probe failed serial={serial}: {ex.Message}");
                    dur = 0;                       // 与原版同支：坏行按 dur=0 继续打包
                }
                int o = packed * 12;
                body[o] = flag;
                // [1..3] 原版写入指针移位残留 → 项目约定写 0
                BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(o + 4, 4), serial);
                BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(o + 8, 4), dur);
                packed++;
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        int total = 40 + packed * 12;
        var resp = new byte[total];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), total);
        resp[5] = 0xF9;
        resp[8] = 0x22;                     // 2228224=0x220000 → [6]=0 [8]=0x22
        Buffer.BlockCopy(req, 10, resp, 10, 22);   // [10..31] 回显
        resp[32] = (byte)packed;
        // [33..39] 原版栈残留 → 0
        Buffer.BlockCopy(body, 0, resp, 40, packed * 12);
        await connection.SendFrameAsDevsAsync(resp, 0x22, 0x00, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] read packed={packed}");
    }

    // ---- sub 0x4A 逐条 upsert（不回包）----
    private async Task HandleWrite(byte[] req, CancellationToken ct)
    {
        if (req.Length < 24) { _log.Warn($"[{Name}] write too short: {req.Length}"); return; }
        int count = req[23];
        try
        {
            using var conn = _db.Create();
            for (int i = 0; i < count; i++)
            {
                int off = 24 + 8 * i;
                if (off + 8 > req.Length)
                {
                    _log.Warn($"[{Name}] write truncated at entry {i}/{count} (frame {req.Length}B)");
                    break;
                }
                int serial = BitConverter.ToInt32(req, off);
                int dur = BitConverter.ToInt32(req, off + 4);
                // 与读侧同形（分发器 case 0x22 :2434-2458）：探针 SELECT 执行失败与「无行」合用
                // INSERT 支，而 INSERT/UPDATE 自身的返回值原版不判 ⇒ 坏条目只跳过本条，不得截断后续。
                bool exists;
                try
                {
                    using var cmd = (OdbcCommand)conn.CreateCommand();
                    cmd.CommandText = "SELECT ItemSerial FROM LuckyItem WHERE ItemSerial=?";
                    cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = serial });
                    using var r = (OdbcDataReader)await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                    exists = await r.ReadAsync(ct).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _log.Warn($"[{Name}] write probe failed serial={serial}: {ex.Message}");
                    exists = false;                    // 原版：!DS_SQLExec ⇒ 走 INSERT 支
                }
                try
                {
                    using var up = (OdbcCommand)conn.CreateCommand();
                    if (exists)
                    {
                        up.CommandText = "UPDATE LuckyItem SET DurabilitySmall=? WHERE ItemSerial=?";
                        up.Parameters.Add(new OdbcParameter("@d", OdbcType.Int) { Value = dur });
                        up.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = serial });
                    }
                    else
                    {
                        up.CommandText = "INSERT INTO LuckyItem (ItemSerial,DurabilitySmall) VALUES (?,?)";
                        up.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = serial });
                        up.Parameters.Add(new OdbcParameter("@d", OdbcType.Int) { Value = dur });
                    }
                    await up.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
                catch (Exception ex) { _log.Warn($"[{Name}] write apply skipped serial={serial}: {ex.Message}"); }
            }
            _log.Info($"[{Name}] write {count} item(s)");
        }
        catch (Exception ex) { _log.Warn($"[{Name}] db error: {ex.Message}"); }
    }
}
