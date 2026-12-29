using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CAbilityEnhancementCore (0x75/0x10 存 · 0x75/0x11 读)。
/// 2026-09-07 重写: 依据 IDA sub_140005A10(写)/sub_140005780(读) + 分发器 sub_1400296E0 case 0x10→5A10 / 0x11→5780,
/// 并经原版 55962 实况 golden 逐字节校验(_golden_live3.json)。旧版读/写映射装反且偏移全错(曾写垃圾键行)。
///
/// 0x75/0x10 存(请求 ~3760B, 原版不回包):
///   Account[12..21](10B) Name[23..32](10B) CharacterIndex[40..47](i64) Inventory[48..3757](定长3710B)
///   SELECT by CharacterIndex → 无行 INSERT(account,name,ci,inventory) / 有行 UPDATE Inventory。
/// 0x75/0x11 读(请求 56B): CharacterIndex[48..55](i64)
///   回包 3768B: [6]=0x11回显 [10..11]=GS回显 [12..22]=req回显 [24..31]=req回显 [32..42]=req回显(Name)
///   [43..47] 与 [3767] 保持 0（原版无写点：`uStack_ed1` 止 [42] 而 `local_ec8` 起 [48]；
///     `memset(0xE7E)` 止 [3766] 而帧长 0xEB8 ⇒ 旧「[43]=0xF1 常量」「[3767]=0xFF 尾」两处硬写
///     已被 2026-11-04 的 `75-11-row`/`75-11-norow` 真库对拍撤除，见 HandleAsync 内注）
///   [48..49]=GS回显 [56]=行存在标志(0=有行,1=无行) [57..3766]=Inventory 3710B(无行=FF，那是原版的真写点)
/// </summary>
internal sealed class CAbilityEnhancementCoreHandler : IDataHandler
{
    private readonly byte _sub;
    public byte Head => 0x75;
    public byte? SubHead => _sub;
    public string Name => "CAbilityEnhancementCore(0x75/" + _sub.ToString("X2") + ")";

    private const int BlobSize = 3710;
    private const int ReadReplyLen = 3768; // 57 + 3710 + 1 尾字节

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CAbilityEnhancementCoreHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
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
            if (_sub == 0x10)
            {
                // ---- 存: 原版不回包 ----
                if (b.Length < 48) { _log.Warn($"[{Name}] save too short {b.Length}"); return; }
                string account = AsciiZ(b, 12, 10);
                string name = AsciiZ(b, 23, 10);
                long ci = BitConverter.ToInt64(b, 40);
                int invLen = Math.Min(BlobSize, b.Length - 48);
                byte[] inventory = new byte[invLen];
                Array.Copy(b, 48, inventory, 0, invLen);

                using var conn = _db.Create();
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT COUNT(*) FROM AbilityEnhancementCore WHERE CharacterIndex=?";
                    cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = ci });
                    var exists = Convert.ToInt32(await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)) > 0;
                    cmd.Parameters.Clear();
                    cmd.CommandText = exists
                        ? "UPDATE AbilityEnhancementCore SET Inventory=? WHERE CharacterIndex=?"
                        : "INSERT INTO AbilityEnhancementCore (Account,Name,CharacterIndex,Inventory) VALUES (?,?,?,?)";
                    if (exists)
                    {
                        cmd.Parameters.Add(new OdbcParameter("@inv", OdbcType.VarBinary) { Value = inventory });
                        cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = ci });
                    }
                    else
                    {
                        cmd.Parameters.Add(new OdbcParameter("@acc", OdbcType.VarChar) { Value = account });
                        cmd.Parameters.Add(new OdbcParameter("@nm", OdbcType.VarChar) { Value = name });
                        cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = ci });
                        cmd.Parameters.Add(new OdbcParameter("@inv", OdbcType.VarBinary) { Value = inventory });
                    }
                    await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
                _log.Info($"[{Name}] save CharacterIndex={ci} Account={account} Name={name} blob={invLen}B (no reply)");
            }
            else if (_sub == 0x11)
            {
                // ---- 读: 回 3768B ----
                if (b.Length < 56) { _log.Warn($"[{Name}] read too short {b.Length}"); return; }
                long ci = BitConverter.ToInt64(b, 48);
                byte[]? inventory = null;
                using (var conn = _db.Create())
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT Inventory FROM AbilityEnhancementCore WHERE CharacterIndex=?";
                    cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = ci });
                    var result = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                    inventory = result as byte[];
                }

                var resp = new byte[ReadReplyLen];
                resp[0] = 0x38;
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), ReadReplyLen);
                resp[5] = 0xF9; resp[6] = 0x11; resp[8] = 0x75;
                // 回显区: [10..22] 与 [24..42]
                CopyEcho(b, resp, 10, 22);
                CopyEcho(b, resp, 24, 42);
                // [43..47] 保持 0：伪码 `FUN_140005780` 里 `uStack_ed1` 止于 [42]、`local_ec8` 起于 [48] ⇒ 这五位无写点。
                // 旧实现按「原版常量(golden 实证)」写死 0xF1 —— 2026-11-04 的 `75-11-row`/`75-11-norow` 真库对拍
                // 实测**原版两支都给 `00`**（整帧 3768 位里唯一差的就是这一位）⇒ 撤销该硬写。
                if (b.Length >= 12) Array.Copy(b, 10, resp, 48, 2); // GS号回显第二处
                // [56] 行存在标志 + [57..3766] blob
                if (inventory != null)
                {
                    resp[56] = 0;
                    int n = Math.Min(BlobSize, inventory.Length);
                    Array.Copy(inventory, 0, resp, 57, n);
                    for (int i = 57 + n; i < 57 + BlobSize; i++) resp[i] = 0xFF;
                }
                else
                {
                    resp[56] = 1;
                    for (int i = 57; i < 57 + BlobSize; i++) resp[i] = 0xFF;
                }
                // 尾字节 [3767] 保持 0：`memset(local_ebf,0xFF,0xE7E)` 只覆盖 `[57..3766]`，而帧长 0xEB8 多出这一位
                // ⇒ 原版在那里没有写点。旧实现按「原版栈残留, golden=FF」写死 0xFF；本轮两支实测确实给 FF，
                // 但那与 0x24 帧尾、0x18/01、0xE5/03 的情形同构 —— 取值属进程前序流量而非契约，且两位样本
                // 不足以定契约 ⇒ 按总账 §三/§四「无写点一律归零 + 出窗」的同一条口径撤掉硬写。
                await connection.SendFrameAsDevsAsync(resp, 0x75, 0x11, cancellationToken).ConfigureAwait(false);   // 原版硬编码 sub（resp[6]=0x11）
                _log.Info($"[{Name}] read CharacterIndex={ci} found={inventory != null}");
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    /// <summary>回显 req[srcStart..srcEnd](闭区间,与 IDA 伪码布局一致)到 resp 同偏移。</summary>
    private static void CopyEcho(byte[] req, byte[] resp, int start, int endInclusive)
    {
        int len = endInclusive - start + 1;
        if (req.Length >= endInclusive + 1)
            Array.Copy(req, start, resp, start, len);
    }

    private static string AsciiZ(byte[] b, int off, int max) =>
        System.Text.Encoding.GetEncoding("GBK").GetString(b, off, max).TrimEnd('\0');   // P1-1: Account/Name
}
