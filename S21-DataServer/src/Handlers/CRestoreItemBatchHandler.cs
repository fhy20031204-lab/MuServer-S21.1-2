using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CRestoreItemBatch (实装 2026-09-05)。IDA 还原自原版 sub_14005D460 (head=0xFD, sub=0x29):
///   找回物品·批量校验(5 槽)。请求: [12..15]=echo [16..26]=请求方AccountID [27..37]=基准角色名(排除)
///     第 i 槽(i=0..4): 名字@[38+11i ..] 密码@[93+11i ..](各 11B)
///   每槽校验: 名字长度≥4 且 ≠基准名 且 通过字符检查(禁字符/非字母数字即弃)
///     → SELECT Character(Name) 无行=result 1;AccountID==请求方=5;
///       行内 memb__pwd 列(缺列=空串)与密码 strcmp 不等=3;其余 0
///   槽间同 AccountID 重复 → 4
///   回包 196B: [12..15]=echo [16..70]=查到角色的AccountID(5×11B) [71..125]=名字(5×11B,合格槽)
///             [126..180]=密码(5×11B,合格槽) [181..184]=0,1,2,3 [185]=4
///             [186..190]=槽0..4合格旗标 [191..195]=槽0..4结果码(回填槽重置为0 —— 原版语义)
/// </summary>
internal sealed class CRestoreItemBatchHandler : IDataHandler
{
    private const int Total = 196;
    public byte Head => 0xFD;
    public byte? SubHead => 0x29;
    public string Name => "CRestoreItemBatch(0xFD/0x29)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CRestoreItemBatchHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 148) { _log.Warn($"[{Name}] too short"); return; }
        GbkInit.Ensure();

        string reqAccount = CharacterCore.ReadStr(req, 16, 11);
        string baseName = CharacterCore.ReadStr(req, 27, 11);

        string[] names = new string[5];
        string[] pwds = new string[5];
        byte[] flags = new byte[5];   // v56/v57: 1=合格回填
        byte[] codes = new byte[5];   // v58/v59: 0 ok,1 无角色,3 密码,4 重复,5 自己
        var resp = new byte[Total];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), Total);
        resp[5] = 0xF9; resp[6] = 0x29; resp[8] = 0xFD;
        Array.Copy(req, 12, resp, 12, 4);

        try
        {
            using var conn = _db.Create();
            var charAccounts = new string?[5]; // String2[11i]: 该槽角色的 AccountID(未查到=空)
            for (int i = 0; i < 5; i++)
            {
                names[i] = CharacterCore.ReadStr(req, 38 + 11 * i, 11);
                pwds[i] = CharacterCore.ReadStr(req, 93 + 11 * i, 11);
                if (names[i].Length < 4 || string.Equals(names[i], baseName, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (HasInvalidChar(names[i]) || HasInvalidChar(pwds[i]))
                    continue;
                // 原版 n4<4 的槽整段跳过（不做回填、不置 flag）。
                if (System.Text.Encoding.GetEncoding("GBK").GetByteCount(pwds[i]) < 4)
                    continue;

                string charAccount;
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT AccountID FROM Character WHERE Name=?";
                    cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = names[i] });
                    var r = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                    if (r is null || r is DBNull)
                    {
                        codes[i] = 1;
                        _log.Info($"[{Name}] slot{i} char not found [{names[i]}]");
                        continue;
                    }
                    charAccount = Convert.ToString(r) ?? string.Empty;
                }
                charAccounts[i] = charAccount;
                if (string.Equals(reqAccount, charAccount, StringComparison.OrdinalIgnoreCase))
                {
                    codes[i] = 5;
                    continue;
                }
                string dbPwd;
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    // 原版从 Character 行结果集里找 memb__pwd 列(缺列=空串) → 恒不等=3;此处按等价语义取 MEMB_INFO
                    cmd.CommandText = "SELECT memb__pwd FROM MEMB_INFO WHERE memb___id=?";
                    cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.VarChar) { Value = charAccount });
                    var r = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                    dbPwd = r is null || r is DBNull ? string.Empty : Convert.ToString(r) ?? string.Empty;
                }
                codes[i] = string.CompareOrdinal(dbPwd, pwds[i]) == 0 ? (byte)0 : (byte)3;
                // ★ 2026-11-02（DS 总账 §三「找回物品校验」）：**不得**把请求密码或库内密码写进日志 ——
                //   旧实现把 pwds[i]/dbPwd 原样拼进 Info 日志，等于把两条口令同时落到磁盘。只留槽号、角色名、
                //   归属账号与结果码；改这一行时不要「为了排障」把两个值加回去。
                _log.Info($"[{Name}] slot{i} name={names[i]} acc={charAccount} code={codes[i]}");
            }

            // 槽间同 AccountID 去重(原版对 String2 缓冲即 AccountID 比对)
            for (int i = 0; i < 5; i++)
            {
                var acc = charAccounts[i];
                if (acc is null || acc.Length < 4) continue;
                for (int j = 0; j < 5; j++)
                {
                    if (i == j) continue;
                    if (charAccounts[j] is not null &&
                        string.Equals(acc, charAccounts[j], StringComparison.OrdinalIgnoreCase))
                    {
                        flags[i] = 0;
                        codes[i] = 4;
                        break;
                    }
                }
            }

            // 合格槽回填(原版 v53 布局: 账号@16+11i / 名字@71+11i / 密码@126+11i,各 11B;
            // 条件 = 角色查到(AccountID 长度≥4) 且 非同账号重复;回填时结果码重置为 0 —— 原版语义)
            for (int i = 0; i < 5; i++)
            {
                var acc = charAccounts[i];
                if (acc is null || acc.Length < 4) continue;
                if (codes[i] == 4) continue;
                Write11(resp, 16 + 11 * i, acc);
                Write11(resp, 71 + 11 * i, names[i]);
                Write11(resp, 126 + 11 * i, pwds[i]);
                flags[i] = 1;
                codes[i] = 0;
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        for (int i = 0; i < 5; i++) resp[181 + i] = (byte)i;
        resp[185] = 4; // n4_2
        resp[186] = flags[0]; resp[187] = flags[1]; resp[188] = flags[2]; resp[189] = flags[3];
        resp[190] = flags[4];
        resp[191] = codes[0]; resp[192] = codes[1]; resp[193] = codes[2]; resp[194] = codes[3];
        resp[195] = codes[4];
        await connection.SendFrameAsDevsAsync(resp, 0xFD, 0x29, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] resp codes={resp[191]},{resp[192]},{resp[193]},{resp[194]},{resp[195]}");
    }

    /// <summary>原版字符检查: 禁字符(≤0x27 且∈{8,10,32,34,39})或出现非 [A-Za-z0-9] 即不合格。</summary>
    private static bool HasInvalidChar(string s)
    {
        if (s.Length == 0) return true;
        foreach (char c in s)
        {
            if (c <= 0x27 && (c == 8 || c == 10 || c == 32 || c == 34 || c == 39)) return true;
            bool alnum = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9');
            if (!alnum) return true;
        }
        return false;
    }

    private static void Write11(byte[] buf, int off, string s)
    {
        GbkInit.Ensure();
        byte[] b = System.Text.Encoding.GetEncoding("GBK").GetBytes(s);   // P1-1
        Array.Copy(b, 0, buf, off, Math.Min(11, b.Length));
    }
}
