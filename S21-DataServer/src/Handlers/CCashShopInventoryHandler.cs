using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// 0x18/0x04 —— 商城库存查询（sub_1400150A0，255 行）。
///
///   SQL: SELECT * FROM CashShopInventory WHERE BaseItemCode=&lt;v6&gt;（v6 取自 req[32..35]）
///   无行 / SQL 失败 → status[32] = 1，**其余数据区一概不写**（原版在这里就 return 了）
///   有行 → status[32] = 0，再逐列填
///
/// 回包 136B：
///   [10..11] = req[10..11]        MapSvrGroup
///   [12..19] = req[12..19]        ┐
///   [19..22] = req[19..22]        ├ 三次重叠拷贝的净效果
///   [24..31] = req[24..31]        ┘
///   [32]     = status（0 有行 / 1 无行或 SQL 失败）
///   [36..39] = v6（本次查询用的 BaseItemCode，原版无论有无行都写）
///   [40..43] = req[36..39]（u32）      [44..45] = req[40..41]（u16）
///   [46]     = v4 的低字节
///   —— 以下仅在"有行"时写（原版列读取在早退之后）——
///   [48..51] = BaseItemCode        [52..55] = MainItemCode
///   [56..59] = PackageMainIndex    [60..63] = ProductBaseIndex
///   [64..67] = ProductMainIndex    [72..79] = CoinValue（**double**，8 字节）
///   [80]     = ProductType（u8）
///   [81..90] = GiftName（strncpy_s 取 10 字符）
///   [92..130]= GiftText（strncpy_s 取 39 字符）
///   各整数列缺列时 = -1；[68..71] 与 [91] 原版不写。
/// </summary>
internal sealed class CCashShopInventoryHandler : IDataHandler
{
    private const int FrameSize = 136;

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CCashShopInventoryHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public byte Head => 0x18;
    public byte? SubHead => 0x04;
    public string Name => "CCashShopInventory(0x18/04)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        if (req.Length < RequestMinLength)
        {
            _log.Warn($"[{Name}] too short ({req.Length} < {RequestMinLength})");
            return;
        }

        int baseItemCode = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(32, 4));
        byte[] resp = BuildEcho(req, baseItemCode);

        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT * FROM CashShopInventory WHERE BaseItemCode=?";
            cmd.Parameters.Add(new OdbcParameter("@code", OdbcType.Int) { Value = baseItemCode });
            using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                resp[32] = 0;
                BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(48, 4), Family0F.Col(reader, "BaseItemCode"));
                BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(52, 4), Family0F.Col(reader, "MainItemCode"));
                BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(56, 4), Family0F.Col(reader, "PackageMainIndex"));
                BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(60, 4), Family0F.Col(reader, "ProductBaseIndex"));
                BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(64, 4), Family0F.Col(reader, "ProductMainIndex"));
                BinaryPrimitives.WriteDoubleLittleEndian(resp.AsSpan(72, 8), Family0F.ColDouble(reader, "CoinValue"));
                resp[80] = (byte)Family0F.Col(reader, "ProductType");
                Family0F.WriteFixed(reader, "GiftName", resp, 81, 10);
                Family0F.WriteFixed(reader, "GiftText", resp, 92, 39);
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        await connection.SendFrameAsDevsAsync(resp, 0x18, 0x04, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] baseItemCode={baseItemCode} status={resp[32]}");
    }

    /// <summary>
    /// 请求最小长度。<b>覆盖 <c>req[32..42]</c></b>（:62/:68/:70/:71 四个读取点取到 req[42]），
    /// 因此 43 已够；取 48 留出与历史抓包一致的余量。
    /// <para>★ 2026-10-25（P1-4/T8）结论：文档点名的「<c>req[36]</c> 越界」<b>在本实现不成立</b> ——
    /// 长度门在读取之前就 return，<c>req[36..39]</c>/<c>req[40..41]</c>/<c>req[42]</c> 全部在界内。
    /// 真正的差异是 <c>[46]</c>（见 <see cref="BuildEcho"/>）。</para>
    /// </summary>
    internal const int RequestMinLength = 48;

    /// <summary>
    /// 帧头 + 回显区（纯函数，供台架断言）。锚：原版 <c>sub_1400150A0</c> 栈布局（基址 <c>&amp;n56</c> = [rsp+20h]）：
    /// <code>
    /// n56@0=0x38 · n136@1=136 · v36@5=0xF9 · n1572868@6=0x00180004(⇒ [6]=0x04 sub, [8]=0x18 head)
    /// v38 @[10..11] = req[10..11]           (:59 `v38 = *(_WORD *)(a2 + 10)`)
    /// v39 @[12..31] = req[12..19] / req[19..22] / req[24..31] 三段重叠拷贝（:58/:60/:65-67）
    /// v40 @[32]     = 1 (无行/失败)          (:76 `v40 = 0`；:84 早退支 `v40 = 1`)
    /// v41 @[36..39] = v6 = req[32..35]       (:62/:77 —— 本次查询用的 BaseItemCode，有无行都写)
    /// v42 @[40..43] = req[36..39]            (:68)
    /// v43 @[44..45] = req[40..41] u16        (:70)
    /// v44 @[46]     = req[42]                (:71 `LOBYTE(v4) = *(_BYTE *)(a2 + 42)` / :78 `v44 = v4`)
    /// </code>
    /// ★ <c>[46] = req[42]</c> 是 2026-10-25 修掉的：旧注释按「实测恒 0」不写，并记过一次
    /// 「写成 req[19] 差 1 字节」—— 那个试验拿错了源字节，原版源是 <b>req[42]</b>，且赋值在 SQL 之前，
    /// 无行早退支也照样带出去。
    /// </summary>
    internal static byte[] BuildEcho(byte[] req, int baseItemCode)
    {
        byte[] resp = new byte[FrameSize];
        Array.Copy(req, 10, resp, 10, 13);   // [10..22]
        resp[23] = 0;                        // 原版 [23] 不写 ⇒ 0
        Array.Copy(req, 24, resp, 24, 8);    // [24..31]
        resp[32] = 1;                        // 先按"无行"填，取到行再改 0
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(36, 4), baseItemCode);
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(40, 4), BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(36, 4)));
        BinaryPrimitives.WriteUInt16LittleEndian(resp.AsSpan(44, 2), BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(40, 2)));
        if (req.Length >= 43) resp[46] = req[42];
        return resp;
    }
}
