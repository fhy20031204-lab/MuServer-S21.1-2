using System.Buffers.Binary;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CPetItem (P1, 实装 2026-09-05)。原版 <c>FUN_140023490</c>（0x09，ds_all_functions.c:24267）。
/// <para>★ <b>2026-10-24 按 FUN_140023490 全文订正</b>（F 轮 P0-4：旧实现 4+8n 帧长、行 8B、serial 基址 req[4] 全错）：</para>
/// <code>
/// 请求: count = req[33]（u8）· 行基址 req[40]，步长 8
///       每项: kind = req[40+8i]（u8）· serial = req[44+8i]（i32）
///       逐项 SELECT Pet_Level,Pet_Exp FROM T_PetItem_Info WHERE ItemSerial=serial；
///       无行 → INSERT (ItemSerial,1,0) 且 level=1/exp=0；有行 → 取列（缺列 level=0xFF/exp=-1）
/// 回包: 帧长 40+16n（原版 iVar17=0x28 起步长 0x10）
///       头 [10..32]=req[10..32] 回显 · [33]=实写行数（原版 cVar12 每行 +1）
///       行 16B@[40+16i]: [0]=kind · [1..3] 保留→0 · [4..7]=serial i32 ·
///                        [8]=level(u8) · [9..11] 保留→0 · [12..15]=exp i32
/// </code>
/// </summary>
internal sealed class CPetItemHandler : IDataHandler
{
    public byte Head => 0x09;
    public byte? SubHead => null;
    public string Name => "CPetItem(0x09/*)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CPetItemHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        if (packet.Length < 34) { _log.Warn($"[{Name}] too short"); return; }   // 头回显至 [32] + count@33
        byte[] req = packet.ToArray();

        try
        {
            using var conn = _db.Create();
            // 原版：count = req[33]（u8），行基址 req[40] 步长 8（kind@+0 / serial@+4）
            int count = req[33];
            int max = Math.Min(count, Math.Max(0, (req.Length - 40) / 8));

            var resp = new byte[40 + 16 * max];
            Buffer.BlockCopy(req, 10, resp, 10, 23);   // [10..32] = req[10..32] 回显（原版 uVar3/local_6c/uVar4/uVar6/uVar2 拼装）
            int off = 40;
            int written = 0;
            for (int i = 0; i < max; i++)
            {
                byte kind = req[40 + i * 8];
                int serial = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(44 + i * 8, 4));

                byte level;
                int exp;
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT Pet_Level, Pet_Exp FROM T_PetItem_Info WHERE ItemSerial=?";
                    AddP(cmd, serial, OdbcType.Int);
                    using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        // 原版缺列 → level=0xFF / exp=-1（getter 兜底值）
                        level = reader.IsDBNull(0) ? (byte)0xFF : unchecked((byte)Convert.ToInt32(reader[0]));
                        exp = reader.IsDBNull(1) ? -1 : Convert.ToInt32(reader[1]);
                    }
                    else
                    {
                        // 原版无行 → INSERT (ItemSerial,1,0) 后按 level=1/exp=0 组行
                        using var ins = (OdbcCommand)conn.CreateCommand();
                        ins.CommandText = "INSERT INTO T_PetItem_Info (ItemSerial,Pet_Level,Pet_Exp) VALUES (?,?,?)";
                        AddP(ins, serial, OdbcType.Int);
                        AddP(ins, 1, OdbcType.Int);
                        AddP(ins, 0, OdbcType.Int);
                        await ins.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                        level = 1;
                        exp = 0;
                    }
                }

                resp[off] = kind;                                              // 行[0]=kind
                BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(off + 4, 4), serial);   // 行[4..7]=serial
                resp[off + 8] = level;                                         // 行[8]=level
                BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(off + 12, 4), exp);     // 行[12..15]=exp
                // 行[1..3]/[9..11] 原版 Ghidra 显示为栈值（与 0x27/01 同款工件）→ 0，与已定案行区对齐
                off += 16;
                written++;
            }
            resp[33] = (byte)written;   // ★ [33]=实写行数（原版 frame[0x21]=cVar12）

            await connection.SendFrameAsDevsAsync(resp, 0x09, 0x00, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] count={count} rows={written} len={resp.Length}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    private static void AddP(OdbcCommand cmd, object v, OdbcType t) =>
        cmd.Parameters.Add(new OdbcParameter("@" + Guid.NewGuid().ToString("N").Substring(0, 8), t) { Value = v });
}
