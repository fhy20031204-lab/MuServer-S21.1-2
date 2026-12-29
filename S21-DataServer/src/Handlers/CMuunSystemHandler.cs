using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CMuunSystem (0x27/01)。IDA 还原自原版 <c>sub_14005BA10</c>。
/// <para>★ <b>2026-10-17 按伪码全文订正</b>（旧实现三处偏移全错）：</para>
/// <code>
/// 请求: count = req[32]（u8）· item 基址 = req[40]，步长 8
///       每项: kind = req[40+8i]（u8）· serial = req[44+8i]（i32）
///       ⚠ 旧实现从 req[32+8i] 读 dword 当 serial —— 基址差 8B、字段差 4B
/// 回包: 行从 [40] 起，步长 12（原版 `n40 = 40; … n40 += 12`）
///       每行: kind@+0 · serial i32@+4 · time i32@+8
///       ⚠ 旧实现行从 [8] 起、步长 8、且丢了 kind 字节
/// </code>
/// </summary>
internal sealed class CMuunSystemHandler : IDataHandler
{
    public byte Head => 0x27;
    public byte? SubHead => 0x01;
    public string Name => "CMuunSystem(0x27/01)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CMuunSystemHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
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

        try
        {
            using var conn = _db.Create();
            var rows = new List<(byte Kind, int Serial, int Time)>();
            // 原版：count = req[32]（u8），item 基址 req[40]，步长 8（kind@+0 / serial@+4）
            var items = ParseItems(b);
            foreach ((byte kind, int serial) in items)
            {
                // 原版 sub_14005BA10 对 count 内每项都 SELECT/INSERT 并回行，serial=0 不跳过。
                int time;
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT Time FROM MuunPeriodItem WHERE ItemSerial=?; " +
                        "IF @@ROWCOUNT=0 INSERT INTO MuunPeriodItem (ItemSerial,Time) VALUES (?,0)";
                    AddP(cmd, serial, OdbcType.Int);
                    AddP(cmd, serial, OdbcType.Int);
                    var r = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                    time = r is int v ? v : 0;
                }
                rows.Add((kind, serial, time));
            }

            byte[] resp = BuildFrame(rows, b);
            await connection.SendFrameAsDevsAsync(resp, 0x27, 0x01, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] items={items.Count} rows={rows.Count}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    /// <summary>
    /// 解析请求里的 item 数组（<b>纯函数</b>，台架钉住偏移）。
    /// <para>原版 <c>sub_14005BA10</c>：<c>count = *(u8*)(a2+32)</c>；<c>v13 = a2 + 8*i</c>；
    /// <c>kind = *(u8*)(v13+40)</c>；<c>serial = *(u32*)(v13+44)</c>。</para>
    /// </summary>
    internal static List<(byte Kind, int Serial)> ParseItems(byte[] packet)
    {
        var items = new List<(byte, int)>();
        int count = packet.Length > 32 ? packet[32] : 0;
        int max = Math.Min(count, Math.Max(0, (packet.Length - 40) / 8));
        for (int i = 0; i < max; i++)
        {
            items.Add((packet[40 + (i * 8)], BitConverter.ToInt32(packet, 44 + (i * 8))));
        }
        return items;
    }

    /// <summary>
    /// <c>0x27/01</c> 回帧构造器（<b>纯函数</b>）。原版：<c>n40 = 40</c> 起步长 12，
    /// 收尾 <c>*v11 = n40</c> ⇒ 长度 = 40 + 12n；头 <c>[0]=0x38 [5]=0xF9 [6]=sub [8]=0x27</c>。
    /// <para>★ <b>2026-10-24（F 轮 P1-5）补回显区</b>（FUN_14005ba10）：<c>[10..31]=req[10..31]</c>
    /// （原版 uVar1/local_64/uVar2/uVar4 拼装回显，覆盖 [10..19]/[20..22]/[24..31]，[23] 原版为 uStack_59
    /// 栈垃圾 → 本侧并入回显）· <c>[32]=实写行数</c>（原版 frame[0x20]=cVar6）；
    /// ★2026-10-24 H2 轮逐字复核：尾段 [33..36]=local_4f / [37..38]=local_4b / [39]=local_49 ——
    /// 三个局部变量在 FUN_14005ba10 全函数体内<b>只有声明、零赋值点</b>（纯栈残留），非 req 回显 → 本侧置 0。</para>
    /// </summary>
    internal static byte[] BuildFrame(IReadOnlyList<(byte Kind, int Serial, int Time)> rows, byte[]? req)
    {
        var resp = new byte[40 + (rows.Count * 12)];
        resp[0] = 0x38;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), resp.Length);
        resp[5] = 0xF9;
        resp[6] = 0x01;
        resp[8] = 0x27;
        if (req is not null && req.Length >= 32)
        {
            // ★2026-10-24：回显区 [10..31] = req[10..31]（原版 FUN_14005ba10 逐段回显拼装）
            Buffer.BlockCopy(req, 10, resp, 10, Math.Min(22, req.Length - 10));
        }

        int offset = 40;
        foreach (var row in rows)
        {
            resp[offset] = row.Kind;
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(offset + 4, 4), row.Serial);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(offset + 8, 4), row.Time);
            offset += 12;
        }
        resp[32] = (byte)rows.Count;   // ★ [32]=实写行数（原版 cVar6；[33..39] 原版未初始化→0）
        return resp;
    }

    /// <summary>兼容旧签名（SelfTest 使用）：不填请求回显区。</summary>
    internal static byte[] BuildFrame(IReadOnlyList<(byte Kind, int Serial, int Time)> rows) => BuildFrame(rows, null);

    private static void AddP(OdbcCommand cmd, object v, OdbcType t) =>
        cmd.Parameters.Add(new OdbcParameter("@" + Guid.NewGuid().ToString("N").Substring(0, 8), t) { Value = v });
}
