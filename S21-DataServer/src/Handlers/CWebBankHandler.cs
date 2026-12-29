using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CWebBank (0xFD/0x05 读 · 0xFD/0x06 写)。IDA 还原自原版 <c>sub_1400676C0</c>(0x05) / <c>sub_140067850</c>(0x06)。
/// <para>★ <b>2026-10-17 按伪码全文订正</b>（旧实现两处都错）：</para>
/// <code>
/// 0x05 读：SELECT webbank FROM MEMB_INFO WHERE memb___id=a2+16
///          回 **20B**（不是 56B）：[0]=0x38 [1..4]=20 [5]=0xF9 [6]=sub [8]=0xFD
///                                [12..15]=请求 [12..15] 回显 · [16]=布尔（余额 >= 请求 a2+32）
///          ⚠ 原版**不回余额本身**，只回「够不够」；`n56` 是「[0]=56(0x38)」的变量名，不是长度
/// 0x06 写：先查现值 v8 → v9 = v8 - *(QWORD*)(a2+32)（**扣款额在 req[32]**）→ v10 = max(v9,0)
///          → 才 UPDATE webbank=v10；**SELECT 失败或无行则整条 UPDATE 都不执行**；**不发任何帧**
/// </code>
/// </summary>
internal sealed class CWebBankHandler : IDataHandler
{
    private readonly byte _sub;
    public byte Head => 0xFD;
    public byte? SubHead => _sub;
    public string Name => "CWebBank(0xFD/" + _sub.ToString("X2") + ")";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CWebBankHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _sub = sub; _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        if (packet.Length < 27) { _log.Warn($"[{Name}] too short"); return; }
        byte[] b = packet.ToArray();
        int amount = BitConverter.ToInt32(b, 12);
        string account = System.Text.Encoding.GetEncoding("GBK").GetString(b, 16, 11);   // P1-1
        int end = account.IndexOf('\0');
        if (end < 0) end = account.Length;
        account = account[..end];

        if (_sub == 0x05)
        {
            // 原版 0x05 恒回 20B；无行/SQL 失败 ⇒ [16]=0，不得静默丢包。
            long required = packet.Length >= 40 ? BitConverter.ToInt64(b, 32) : 0;
            int flag = 0;
            try
            {
                using var conn = _db.Create();
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "SELECT webbank FROM MEMB_INFO WHERE memb___id=?";
                cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                object? raw = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                if (raw is not null && raw is not DBNull)
                {
                    long balance = Convert.ToInt64(raw);
                    flag = balance >= required ? 1 : 0;
                }
                _log.Info($"[{Name}] Account={account} balancePresent={raw is not null && raw is not DBNull} required={required} enough={flag}");
            }
            catch (Exception ex)
            {
                _log.Warn($"[{Name}] db error → flag=0: {ex.Message}");
            }

            var payload = new byte[10];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(2, 4), amount);
            payload[6] = (byte)flag;
            await connection.SendFrameAsync(0xFD, _sub, payload, cancellationToken).ConfigureAwait(false);
            return;
        }

        try
        {
            using var conn = _db.Create();

            if (_sub == 0x06)
            {
                // ★ 2026-10-17 按伪码 0x140067850 全文订正（旧实现语义**相反**）：
                //   原版 = 先查现值 v8 → `v9 = v8 - *(QWORD*)(a2+32)`（**扣款额在 req[32]**）→
                //          `v10 = max(v9, 0)` → 才 UPDATE webbank=v10。
                //   ★ 且 SELECT 失败 / 无行时**整条 UPDATE 都不执行**（函数直接 return）。
                //   ★ 此路**不发任何帧**（函数体里没有 sub_1400772F0）。
                long deduction = packet.Length >= 40 ? BitConverter.ToInt64(b, 32) : 0;
                long current;
                bool hasRow;
                using (var sel = (OdbcCommand)conn.CreateCommand())
                {
                    sel.CommandText = "SELECT webbank FROM MEMB_INFO WHERE memb___id=?";
                    sel.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                    object? raw = await sel.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                    hasRow = raw is not null && raw is not DBNull;
                    current = hasRow ? Convert.ToInt64(raw) : 0;
                }

                if (!hasRow)
                {
                    _log.Warn($"[{Name}] Account={account} 无行 ⇒ 原版不执行 UPDATE");
                    return;
                }

                long remaining = current - deduction;
                long newValue = remaining >= 0 ? remaining : 0;
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    cmd.CommandText = "UPDATE MEMB_INFO SET webbank=? WHERE memb___id=?";
                    cmd.Parameters.Add(new OdbcParameter("@v", OdbcType.BigInt) { Value = newValue });
                    cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                    await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
                _log.Info($"[{Name}] Account={account} {current} - {deduction} ⇒ {newValue}（不回帧）");
                return;
            }

        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");   // 0x05 原版同样不回帧
        }
    }
}
