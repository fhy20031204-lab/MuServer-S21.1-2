using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CGremoryCaseWrite (0xE5/0x00 用 · 0xE5/0x01 删) — 分发器内联伪码 + 原版 golden 实证(2026-09-07)。
/// IGCN 参照: GDReqCheckUseItemGremoryCase/GDReqGremoryCaseDeleteItem(DSprotocol.cpp:6142/6163) 语义同构。
///
/// <para><b>★ 2026-10-25（P1-4/T4）复核结论：账本「两条只绑了账号、use 丢 AuthCode / delete 丢 ItemGUID」
/// 的结论<b>不成立</b> —— 本实现与本轮一手伪码逐字对齐。</b>锚点（分发器 <c>sub_1400296E0</c>）：
/// <list type="bullet">
/// <item>:4742 <c>sub_140061E40(v355, "EXEC GremoryCaseCheckUseItem %I64d, %d",
///   *(_QWORD *)(v3 + 48), *(_DWORD *)&amp;_8_[24])</c> —— 第 1 参 = req[48..55]；
///   第 2 参读回帧缓冲 [24..27]，而该区在 :4739 刚被
///   <c>*(_QWORD *)&amp;_8_[20] = *(_QWORD *)(v3 + 40)</c> 灌成 req[40..47]，
///   故 [24..27] = <b>req[44..47]</b>。</item>
/// <item>:4769-4773 <c>sub_140061E40(…, "EXEC GremoryCaseDeleteItem %I64d, %d",
///   *(_QWORD *)(v3 + 24), *(_DWORD *)(v3 + 16))</c> —— 第 1 参 = req[24..31]，
///   第 2 参 = <b>req[16..19]</b>。</item>
/// </list>
/// 即「use 取 req[44..47] / delete 取 req[16..19]」<b>就是原版行为</b>：两个 sub 的第二参本就取自
/// 不同偏移，账本说的「双因子被拆开」在原版里同样是拆开的，不存在可修的错位。
/// 至于 DB 侧 SP 要 3 参（<c>权威源声明_2026-09-11.md</c>:92 已载明「原版该路径本身就是坏的」）——
/// 那是<b>原版自带的失败路径</b>，本实现 1:1 复刻（ResultCode=-1 / [16]=0xFF）。</para>
///
/// 0xE5/00 用: EXEC GremoryCaseCheckUseItem @AccountIndex=req[48..55](i64), @Payload=req[44..47](i32)
///   ——原版只传 2 参, 而 DB 的 SP 是 3 参(@AuthCode 无默认) → SQL 必报错 → ResultCode=-1([16]=0xFF)。
///   1:1 复刻包括此失败路径; 若 SP 改为匹配签名则读取 ResultCode 列。
///   回包定长 28B: [1..4]=28 [6]=0x00 [8]=0xE5 [12..15]=req[12..15] [16]=ResultCode字节
///   [18..19]=req[38..39] [20..27]=req[40..47]; [10..11]/[17]=原版未写栈字节(掩码)。
/// 0xE5/01 删: EXEC GremoryCaseDeleteItem @AccountIndex=req[24..31](i64), @Payload=req[16..19](i32)
///   ——2 参与 SP 签名匹配, 正常执行, 无回包。
/// </summary>
internal sealed class CGremoryCaseWriteHandler : IDataHandler
{
    private readonly byte _sub;
    public byte Head => 0xE5;
    public byte? SubHead => _sub;
    public string Name => "CGremoryCaseWrite(0xE5/" + _sub.ToString("X2") + ")";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CGremoryCaseWriteHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _sub = sub; _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] b = packet.ToArray();

        try
        {
            if (_sub == 0x00)
            {
                if (b.Length < UseRequestMinLength) { _log.Warn($"[{Name}] use too short {b.Length}"); return; }
                (long accountIndex, int itemGuid) = ReadUseArgs(b);

                int resultCode = -1;
                using (var conn = _db.Create())
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    // 与原版一致: 2 参调用(原版 EXE 即如此, SP 3 参报错 → ResultCode=-1)
                    cmd.CommandText = "EXEC GremoryCaseCheckUseItem ?, ?";
                    cmd.Parameters.Add(new OdbcParameter("@p1", OdbcType.BigInt) { Value = accountIndex });
                    cmd.Parameters.Add(new OdbcParameter("@p2", OdbcType.Int) { Value = itemGuid });
                    try
                    {
                        using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                        if (reader.HasRows && reader.FieldCount > 0)
                        {
                            // 列名查找(仿原版 stricmp "ResultCode")
                            int idx = -1;
                            for (int i = 0; i < reader.FieldCount; i++)
                                if (string.Equals(reader.GetName(i), "ResultCode", StringComparison.OrdinalIgnoreCase)) { idx = i; break; }
                            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false) && idx >= 0 && !reader.IsDBNull(idx))
                                resultCode = Convert.ToInt32(reader[idx]);
                        }
                    }
                    catch (Exception ex)
                    {
                        resultCode = -1; // 原版: EXEC 失败 → ResultCode 列不存在 → -1
                        _log.Warn($"[{Name}] use EXEC failed (expected if SP has @AuthCode): {ex.Message}");
                    }
                }

                const int Len = 28;
                var resp = new byte[Len];
                resp[0] = 0x38;
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), Len);
                resp[5] = 0xF9; resp[6] = 0x00; resp[8] = 0xE5;
                if (b.Length >= 16) Array.Copy(b, 12, resp, 12, 4);       // [12..15] 回显
                resp[16] = (byte)resultCode;                               // [16] ResultCode
                if (b.Length >= 40) Array.Copy(b, 38, resp, 18, 2);       // [18..19] 回显
                if (b.Length >= 48) Array.Copy(b, 40, resp, 20, 8);       // [20..27] 回显
                await connection.SendFrameAsDevsAsync(resp, 0xE5, 0x00, cancellationToken).ConfigureAwait(false);   // 原版硬编码 sub=0x00
                _log.Info($"[{Name}] use AccountIndex={accountIndex} ItemGUID={itemGuid} ResultCode={resultCode}");
            }
            else // 0x01 删
            {
                if (b.Length < DeleteRequestMinLength) { _log.Warn($"[{Name}] delete too short {b.Length}"); return; }
                (long accountIndex, int authCode) = ReadDeleteArgs(b);
                using var conn = _db.Create();
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "EXEC GremoryCaseDeleteItem ?, ?";
                cmd.Parameters.Add(new OdbcParameter("@p1", OdbcType.BigInt) { Value = accountIndex });
                cmd.Parameters.Add(new OdbcParameter("@p2", OdbcType.Int) { Value = authCode });
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                _log.Info($"[{Name}] delete AccountIndex={accountIndex} AuthCode={authCode} (no reply)");
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    /// <summary>0xE5/00 请求最小长度：要吃 <c>req[48..55]</c> ⇒ 56。</summary>
    internal const int UseRequestMinLength = 56;

    /// <summary>0xE5/01 请求最小长度：要吃 <c>req[24..31]</c> ⇒ 32。</summary>
    internal const int DeleteRequestMinLength = 32;

    /// <summary>
    /// 0xE5/00 的两个 SP 实参（纯函数，供台架断言）。
    /// 锚：<c>sub_1400296E0</c> :4742 —— 第 1 参 <c>*(_QWORD*)(v3 + 48)</c>，
    /// 第 2 参 <c>*(_DWORD*)&amp;_8_[24]</c>，而 <c>_8_[20..27]</c> 在 :4739 已被灌成 req[40..47]。
    /// </summary>
    internal static (long AccountIndex, int Payload) ReadUseArgs(byte[] b)
        => (BitConverter.ToInt64(b, 48), BitConverter.ToInt32(b, 44));

    /// <summary>
    /// 0xE5/01 的两个 SP 实参（纯函数，供台架断言）。
    /// 锚：<c>sub_1400296E0</c> :4769-4773 —— 第 1 参 <c>*(_QWORD*)(v3 + 24)</c>，
    /// 第 2 参 <c>*(_DWORD*)(v3 + 16)</c>。与 0x00 支取自<b>不同偏移</b>，这是原版行为。
    /// </summary>
    internal static (long AccountIndex, int Payload) ReadDeleteArgs(byte[] b)
        => (BitConverter.ToInt64(b, 24), BitConverter.ToInt32(b, 16));
}
