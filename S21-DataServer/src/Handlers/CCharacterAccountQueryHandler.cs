using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// 0x18/0x02 —— 角色名 → 账号 → 商城货币/仓库计数（sub_1400144D0，197 行）。回包 160B。
///
/// 原版三步 SQL：
///   1) SQLBindParameter + SELECT AccountID FROM Character WHERE Name=?   （名字取 req[57] 起的 C 串）
///   2) SELECT * FROM CashShopData WHERE AccountID='&lt;第1步结果&gt;'         （读 WCoinC/WCoinP/GoblinPoint）
///   3) SELECT count(*) FROM CashShopInventory WHERE AccountID='&lt;同上&gt;' AND InventoryType=?
///
/// ⚠ 关键事实：**第 2、3 步读到的值（v15/v16/v18/v48）从不写进回包** ——
///   v39/v40/v41 在 SQL 之前就用请求数据整块填好了，之后没有针对它们的逐字段赋值。
///   所以回包内容 = 请求回显 + AccountID，与那三个查询的结果无关。
///   （照抄原版仍会执行这三条 SQL，本实现保留，以免偏离原版的 DB 负载特征。）
///
/// 回包 160B：
///   [10..11] = req[10..11]
///   [12..19] = req[12..19]     [19..22] = req[19..22]     [24..31] = req[24..31]
///   [32]     = status（1 = 第 1 步取到账号；0 = 没取到/失败）
///   [36..39] = req[32..35]     [40..43] = req[36..39]     [44..47] = req[40..43]
///   [48..51] = req[44..47]     [52..53] = req[48..49](u16) [56..59] = req[52..55]
///   [60]     = req[19]（原版 v37 = v6 的低字节）
///   [61..68] = req[57..64]     [68..71] = req[64..67]
///   [72..79] = req[100..107]   [80..87] = req[76..83]
///   [88..103]= req[84..99]     [104..111]= req[100..107]
///   [112..121] = AccountID（第 1 步结果，strncpy_s 取 10 字符）
///   未写区：[23] [33..35] [54..55] [122..159]
/// </summary>
internal sealed class CCharacterAccountQueryHandler : IDataHandler
{
    private const int FrameSize = 160;

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CCharacterAccountQueryHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public byte Head => 0x18;
    public byte? SubHead => 0x02;
    public string Name => "CCharacterAccountQuery(0x18/02)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        if (req.Length < 121)
        {
            _log.Warn($"[{Name}] too short ({req.Length} < 121)");
            return;
        }

        byte[] resp = new byte[FrameSize];
        Array.Copy(req, 10, resp, 10, 13);   // [10..22]
        resp[23] = 0;
        Array.Copy(req, 24, resp, 24, 8);    // [24..31]
        Array.Copy(req, 32, resp, 36, 16);   // [36..51] = req[32..47]
        Array.Copy(req, 48, resp, 52, 2);    // [52..53] = req[48..49]
        resp[54] = resp[55] = 0;
        Array.Copy(req, 52, resp, 56, 4);    // [56..59] = req[52..55]
        // [60] 原版有一条 v37 = v6 的赋值（v6 = req[19..22]），但实测该字节**恒为 0x38**
        // —— 与 req[19] 无关，且两次不同请求（amon / nosuchchar）取值相同，
        // 判定为未初始化栈（0x38 恰好是帧首字节），按项目约定不写。
        Array.Copy(req, 57, resp, 61, 8);    // [61..68] = req[57..64]
        Array.Copy(req, 64, resp, 68, 4);    // [68..71] = req[64..67]
        // 2026-09-12 实测修正：原版 v39 = v8，而 v8 = *(_OWORD*)(a2+68) 的**整个 16 字节**，
        // 即 [72..87] = req[68..83]。（早先误按 *(_QWORD*)&v8 = *(u64*)(a2+100) 取低 8 字节
        // 写成 req[100..107]，实跑在 [72..79] 差 8 字节。）
        Array.Copy(req, 68, resp, 72, 16);   // [72..87] = req[68..83]
        Array.Copy(req, 84, resp, 88, 16);   // [88..103] = req[84..99]
        Array.Copy(req, 100, resp, 104, 8);  // [104..111] = req[100..107]（v41 = *(u64*)(a2+100)）

        string charName = ReadCharName(req);
        try
        {
            using var conn = _db.Create();

            string account;
            bool found;
            using (var q = (OdbcCommand)conn.CreateCommand())
            {
                q.CommandText = "SELECT AccountID FROM Character WHERE Name=?";
                q.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = charName });
                using var reader = await q.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                found = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
                account = found ? Family0F.ColText(reader, "AccountID") : string.Empty;
            }

            // 2026-09-12 实测：原版 status[32] **恒为 1**，连"角色不存在"也是 1 ——
            // 它不是"查询成败"，而是别的语义（原版 v30 初值 0，两条路径都置 1）。
            resp[32] = 1;

            if (found)
            {
                byte[] raw = Family0F.GbkBytes(account);
                Array.Copy(raw, 0, resp, 112, Math.Min(raw.Length, 10));

                // 第 2 步：读货币（结果原版不写回包，这里同样只执行）
                using (var q2 = (OdbcCommand)conn.CreateCommand())
                {
                    q2.CommandText = "SELECT * FROM CashShopData WHERE AccountID=?";
                    q2.Parameters.Add(new OdbcParameter("@id", OdbcType.VarChar) { Value = account });
                    using var r2 = await q2.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    while (await r2.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        // 结果刻意不入帧 —— 与原版一致
                    }
                }

                // 第 3 步：仓库计数（同样只执行）
                using (var q3 = (OdbcCommand)conn.CreateCommand())
                {
                    q3.CommandText = "SELECT count(*) FROM CashShopInventory WHERE AccountID=? AND InventoryType=?";
                    q3.Parameters.Add(new OdbcParameter("@id", OdbcType.VarChar) { Value = account });
                    q3.Parameters.Add(new OdbcParameter("@t", OdbcType.Int)
                    {
                        Value = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(19, 4)),
                    });
                    using var r3 = await q3.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    while (await r3.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        await connection.SendFrameAsDevsAsync(resp, 0x18, 0x02, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] charName={charName} status={resp[32]}");
    }

    /// <summary>请求 [57..67] 角色名（11B 上限；旧实现读到包尾会把 [68..] 业务字段并进 SQL 键）。</summary>
    internal static string ReadCharName(byte[] req) => CharacterCore.ReadStr(req, 57, 11);
}
