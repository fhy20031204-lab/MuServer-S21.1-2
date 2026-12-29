using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using System.Text;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CBattleCoreE7（实装 2026-09-14，替换 0xE7 head 级占位 CChaosCastleSurvivalHandler 的 03..07 段）。
/// IDA 还原自主分发器 case 0xE7（按 pkt[6] switch；00/01 已由 CBattleCoreHandler、02 已由
/// CEventInventoryHandler 精确注册优先命中，08 为原版 28B 广播无 SQL，default 静默）:
///
///   0xE7/0x03 → sub_14000DAE0 宠物跨库迁移（无回包）:
///     条数=req[10]；条目 8B 步长，ItemSerial=req[18+8i](i32)；ServerCode=req[12..13](u16)
///     每条: SELECT * FROM T_PetItem_Info WHERE ItemSerial=? →
///       ⚠ 原版 DS_SQLExec 后**不 Fetch 直读列缓冲**——DS_SQLExec 成功即 memset 数据区清零
///       （sub_140061E40 实证），故列存在时读值恒为 atoi("")=0，**列缺失才为 -1**。照抄勿"修正"。
///       再: SELECT * FROM [BattleCore].[dbo].T_PetItem_Info WHERE ItemSerial=? AND ServerCode=?
///         执行成功（原版只查 DS_SQLExec 返回值，不查行数）→ DELETE 同条件行；
///         最后无条件 INSERT INTO [BattleCore].[dbo].T_PetItem_Info (ItemSerial,Pet_Level,Pet_Exp,ServerCode)。
///
///   0xE7/0x04 → sub_14000DDA0 奖励查询（一族三用，type=req[18]，回 28B 恒发）:
///     type 1/2/3 → EXEC BattleCoreGet{ChaosCastleSurvival|TormentedSquare|ChaosCastle}Reward
///                  '%s','%s',%d（str1@19 str2@30 u16@16）
///     逐行: Result（缺失/≠1 → 停止）；RewardGain（缺失→-1）与 RewardType(u32，缺失→-1)；
///       RewardGain≠1 且 RewardType≤1 才记账: type==3 → [18]=1、cnt[21+RT]++；
///       否则读 Stage(atoi): 1→[18]=1,cnt[21+RT]++  2→[19]=1,cnt[23+RT]++  3→[20]=1,cnt[25+RT]++
///     回包: [12..15]=req 回显 [16]=type [17]=任一标志(18/19/20 有非零则 1) [18..25]=载荷 [26]=残留→0
///
///   0xE7/0x05 → sub_14000E140 奖励落账（type=req[41]，回 20B 恒发）:
///     type 1/2/3 → EXEC BattleCoreSet{ChaosCastleSurvival|TormentedSquare|ChaosCastle}GainReward
///                  '%s','%s',%d（str1@18 str2@29 u16@16）
///     回包: [12..15]=req 回显 [16]=Result(col 缺失→-1，NULL→0)；type∉{1,2,3} 原版不执行 SQL → -1
///
///   0xE7/0x06 → sub_14000E2C0 取消参赛+跨库清角色位（回 20B 恒发）:
///     EXEC BattleCoreCancelUser '%s','%s',%d（Account@10 Name@21 u16@36）→ Result[缺失→-1]
///     Result==1 → EXEC BattleCoreDeleteCharacter（同参）→ Result2（列缺失→保持 -1）
///       两者均 1 → SELECT * FROM [BattleCore].[dbo].AccountCharacter WHERE Id=Account，
///       读 GameID1..10（11B/列，缺失→0），lstrcmpA **区分大小写** 找 =Name 的首个槽位 i，
///       找到 → UPDATE [BattleCore].[dbo].AccountCharacter SET GameID{i+1}=NULL WHERE Id=Account
///     回包: [12..15]=req[32..35] 回显（注意不是 [12..15]！） [16]=CancelUser Result [17]=Delete Result
///
///   0xE7/0x07 → sub_14000E700 查真实名（回 48B 恒发）:
///     EXEC BattleCoreGetRealName '%s'（str@16）；原版只 Fetch 一次不查返回值——无行=缓冲已清零，
///       RealName 为空串、ServerCode 为 0（列缺失才 -1）
///     回包: [12..15]=req 回显 [16..26]=Account echo(strcpy_s 0xB) [27..37]=RealName(strncpy_s 0xB/0xA)
///       [40..43]=ServerCode [44]=0
/// </summary>
internal sealed class CBattleCoreE7Handler : IDataHandler
{
    private readonly byte _sub;
    public byte Head => 0xE7;
    public byte? SubHead => _sub;
    public string Name => "CBattleCoreE7(0xE7/0x" + _sub.ToString("X2") + ")";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CBattleCoreE7Handler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _sub = sub;
        _log = log;
        _db = db;
        _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();

        switch (_sub)
        {
            case 0x03: await MigratePet(req, cancellationToken).ConfigureAwait(false); break;
            case 0x04: await GetReward(req, connection, cancellationToken).ConfigureAwait(false); break;
            case 0x05: await SetGainReward(req, connection, cancellationToken).ConfigureAwait(false); break;
            case 0x06: await CancelUser(req, connection, cancellationToken).ConfigureAwait(false); break;
            case 0x07: await GetRealName(req, connection, cancellationToken).ConfigureAwait(false); break;
        }
    }

    // ---- 0x03 宠物跨库迁移（无回包）----
    private async Task MigratePet(byte[] req, CancellationToken ct)
    {
        if (req.Length < 14) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }
        int count = req[10];
        if (count == 0) return;                       // 原版 if(req[10]) 才进循环
        ushort serverCode = BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(12, 2));
        try
        {
            using var conn = _db.Create();
            for (int i = 0; i < count; i++)
            {
                int off = 18 + 8 * i;
                if (off + 4 > req.Length) break;      // 原版固定缓冲内读取，这里按帧长截断
                int reqSerial = BitConverter.ToInt32(req, off);

                // 本库读（原版无 Fetch 直读 → 数据区已被本条 exec 清零 → 列存在=0，列缺失=-1）
                int itemSerial, petLevel, petExp;
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT * FROM T_PetItem_Info WHERE ItemSerial=?";
                    cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = reqSerial });
                    using var r = (OdbcDataReader)await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                    itemSerial = ColZeroOrMissing(r, "ItemSerial");
                    petLevel = ColZeroOrMissing(r, "Pet_Level");
                    petExp = ColZeroOrMissing(r, "Pet_Exp");
                }

                bool bcOk;
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT * FROM [BattleCore].[dbo].T_PetItem_Info WHERE ItemSerial=? AND ServerCode=?";
                    cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = itemSerial });
                    cmd.Parameters.Add(new OdbcParameter("@sc", OdbcType.Int) { Value = (int)serverCode });
                    using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                    bcOk = true;                       // 原版只判 DS_SQLExec 返回值，不判行数
                }
                if (bcOk)
                {
                    using var cmd = (OdbcCommand)conn.CreateCommand();
                    cmd.CommandText = "DELETE FROM [BattleCore].[dbo].T_PetItem_Info WHERE ItemSerial=? AND ServerCode=?";
                    cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = itemSerial });
                    cmd.Parameters.Add(new OdbcParameter("@sc", OdbcType.Int) { Value = (int)serverCode });
                    await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
                using var ins = (OdbcCommand)conn.CreateCommand();
                ins.CommandText = "INSERT INTO [BattleCore].[dbo].T_PetItem_Info (ItemSerial,Pet_Level,Pet_Exp,ServerCode) VALUES(?,?,?,?)";
                ins.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = itemSerial });
                ins.Parameters.Add(new OdbcParameter("@l", OdbcType.Int) { Value = petLevel });
                ins.Parameters.Add(new OdbcParameter("@e", OdbcType.Int) { Value = petExp });
                ins.Parameters.Add(new OdbcParameter("@sc", OdbcType.Int) { Value = (int)serverCode });
                await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            _log.Info($"[{Name}] migrated {count} pet item(s) ServerCode={serverCode}");
        }
        catch (Exception ex) { _log.Warn($"[{Name}] db error: {ex.Message}"); }
    }

    /// <summary>原版"exec 后不 fetch 直读"语义：数据区被 DS_SQLExec 清零 → 列存在=0，列缺失=-1。</summary>
    private static int ColZeroOrMissing(OdbcDataReader r, string col)
    {
        try { r.GetOrdinal(col); return 0; }
        catch { return -1; }
    }

    // ---- 0x04 奖励查询（一族三用，回 28B 恒发）----
    private async Task GetReward(byte[] req, ServerConnection connection, CancellationToken ct)
    {
        if (req.Length < 41) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }
        GbkInit.Ensure();
        byte type = req[18];
        var payload = new byte[9];                    // v29: stage3+RewardType=1 时写 [8]
        try
        {
            if (type is 1 or 2 or 3)
            {
                string proc = type switch
                {
                    1 => "BattleCoreGetChaosCastleSurvivalReward",
                    2 => "BattleCoreGetTormentedSquareReward",
                    _ => "BattleCoreGetChaosCastleReward",
                };
                using var conn = _db.Create();
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = $"EXEC {proc} ?, ?, ?";
                cmd.Parameters.Add(QueryManagerCodec.P("@a", OdbcType.VarChar, CharacterCore.ReadStr(req, 19, 11)));
                cmd.Parameters.Add(QueryManagerCodec.P("@b", OdbcType.VarChar, CharacterCore.ReadStr(req, 30, 11)));
                cmd.Parameters.Add(QueryManagerCodec.P("@w", OdbcType.Int,
                    BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(16, 2))));
                using var r = (OdbcDataReader)await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                bool any = false;
                while (await r.ReadAsync(ct).ConfigureAwait(false))
                {
                    // Result 缺失或 ≠1 → 停止
                    if (QueryManagerCodec.ColumnAsInt(r, "Result") != 1) break;
                    int gain = QueryManagerCodec.ColumnAsInt(r, "RewardGain");       // 缺失→-1
                    uint rewardType = unchecked((uint)QueryManagerCodec.ColumnAsInt(r, "RewardType"));
                    if (gain == 1 || rewardType > 1) continue;
                    if (type == 3)
                    {
                        payload[0] = 1;
                        payload[3 + rewardType]++;
                    }
                    else
                    {
                        int stage;
                        try { stage = r.IsDBNull(r.GetOrdinal("Stage")) ? 0 : Convert.ToInt32(r.GetValue(r.GetOrdinal("Stage"))); }
                        catch { continue; }            // 列缺失 → LABEL_50（本行不计，继续取行）
                        if (stage == 0) continue;
                        switch (stage)
                        {
                            case 1: payload[0] = 1; payload[3 + rewardType]++; break;
                            case 2: payload[1] = 1; payload[5 + rewardType]++; break;
                            case 3: payload[2] = 1; payload[7 + rewardType]++; break;
                        }
                    }
                    any = true;
                }
                if (any) { /* [17] 在下方按 payload 置位 */ }
            }
        }
        catch (Exception ex) { _log.Warn($"[{Name}] db error: {ex.Message}"); }

        var resp = new byte[28];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), 28);
        resp[5] = 0xF9;
        resp[6] = 0x04;     // n15138820=0x00E70004
        resp[8] = 0xE7;
        Buffer.BlockCopy(req, 12, resp, 12, 4);
        resp[16] = type;
        resp[17] = (byte)(payload[0] != 0 || payload[1] != 0 || payload[2] != 0 ? 1 : 0);
        Buffer.BlockCopy(payload, 0, resp, 18, 9);
        await connection.SendFrameAsDevsAsync(resp, 0xE7, 0x04, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] reward type={type} flag={resp[17]}");
    }

    // ---- 0x05 奖励落账（回 20B 恒发）----
    private async Task SetGainReward(byte[] req, ServerConnection connection, CancellationToken ct)
    {
        if (req.Length < 42) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }
        GbkInit.Ensure();
        byte type = req[41];
        int result = -1;
        try
        {
            if (type is 1 or 2 or 3)
            {
                string proc = type switch
                {
                    1 => "BattleCoreSetChaosCastleSurvivalGainReward",
                    2 => "BattleCoreSetTormentedSquareGainReward",
                    _ => "BattleCoreSetChaosCastleGainReward",
                };
                using var conn = _db.Create();
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = $"EXEC {proc} ?, ?, ?";
                cmd.Parameters.Add(QueryManagerCodec.P("@a", OdbcType.VarChar, CharacterCore.ReadStr(req, 18, 11)));
                cmd.Parameters.Add(QueryManagerCodec.P("@b", OdbcType.VarChar, CharacterCore.ReadStr(req, 29, 11)));
                cmd.Parameters.Add(QueryManagerCodec.P("@w", OdbcType.Int,
                    BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(16, 2))));
                using var r = (OdbcDataReader)await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                if (await r.ReadAsync(ct).ConfigureAwait(false))
                    result = QueryManagerCodec.ColumnAsInt(r, "Result");
            }
            // type∉{1,2,3}：原版不执行 SQL，Result 读到的是未知状态 → 按列缺失语义 -1
        }
        catch (Exception ex) { _log.Warn($"[{Name}] db error: {ex.Message}"); }

        var resp = new byte[20];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), 20);
        resp[5] = 0xF9;
        resp[6] = 0x05;     // n15138821=0x00E70005
        resp[8] = 0xE7;
        Buffer.BlockCopy(req, 12, resp, 12, 4);
        resp[16] = (byte)result;
        await connection.SendFrameAsDevsAsync(resp, 0xE7, 0x05, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] gain reward type={type} result={result}");
    }

    // ---- 0x06 取消参赛 + 跨库清角色位（回 20B 恒发）----
    private async Task CancelUser(byte[] req, ServerConnection connection, CancellationToken ct)
    {
        if (req.Length < 38) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }
        GbkInit.Ensure();
        string account = CharacterCore.ReadStr(req, 10, 11);
        string name = CharacterCore.ReadStr(req, 21, 11);
        ushort serverCode = BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(36, 2));
        int cancelResult = -1, deleteResult = -1;
        try
        {
            using var conn = _db.Create();
            using (var chk = (OdbcCommand)conn.CreateCommand())
            {
                chk.CommandText = "EXEC BattleCoreCancelUser ?, ?, ?";
                chk.Parameters.Add(QueryManagerCodec.P("@a", OdbcType.VarChar, account));
                chk.Parameters.Add(QueryManagerCodec.P("@n", OdbcType.VarChar, name));
                chk.Parameters.Add(QueryManagerCodec.P("@sc", OdbcType.Int, (int)serverCode));
                using var r = (OdbcDataReader)await chk.ExecuteReaderAsync(ct).ConfigureAwait(false);
                if (await r.ReadAsync(ct).ConfigureAwait(false))
                    cancelResult = QueryManagerCodec.ColumnAsInt(r, "Result");
            }

            if (cancelResult == 1)
            {
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    cmd.CommandText = "EXEC BattleCoreDeleteCharacter ?, ?, ?";
                    cmd.Parameters.Add(QueryManagerCodec.P("@a", OdbcType.VarChar, account));
                    cmd.Parameters.Add(QueryManagerCodec.P("@n", OdbcType.VarChar, name));
                    cmd.Parameters.Add(QueryManagerCodec.P("@sc", OdbcType.Int, (int)serverCode));
                    using var r = (OdbcDataReader)await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                    if (await r.ReadAsync(ct).ConfigureAwait(false))
                    {
                        try
                        {
                            int o = r.GetOrdinal("Result");
                            deleteResult = r.IsDBNull(o) ? 0 : Convert.ToInt32(r.GetValue(o));
                        }
                        catch { deleteResult = -1; }   // 列缺失 → 保持 -1
                    }
                    // 无行：原版 v8 保持 -1
                }

                if (deleteResult == 1)
                {
                    var gameIds = new string?[10];
                    using (var cmd = (OdbcCommand)conn.CreateCommand())
                    {
                        cmd.CommandText = "SELECT * FROM [BattleCore].[dbo].AccountCharacter WHERE Id=?";
                        cmd.Parameters.Add(QueryManagerCodec.P("@a", OdbcType.VarChar, account));
                        using var r = (OdbcDataReader)await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                        if (await r.ReadAsync(ct).ConfigureAwait(false))
                        {
                            for (int i = 0; i < 10; i++)
                            {
                                string col = $"GameID{i + 1}";
                                try
                                {
                                    int o = r.GetOrdinal(col);
                                    gameIds[i] = r.IsDBNull(o) ? "" : Convert.ToString(r.GetValue(o));
                                }
                                catch { gameIds[i] = null; }   // 列缺失 → 原版零填充（永不匹配）
                            }
                        }
                        // 无行：gameIds 全 null → 不清槽（原版读零缓冲，与 Name 不等价匹配不上）
                    }
                    int slot = Array.FindIndex(gameIds, g => g is not null && string.CompareOrdinal(g, name) == 0);
                    if (slot >= 0)                             // lstrcmpA：区分大小写
                    {
                        using var cmd = (OdbcCommand)conn.CreateCommand();
                        cmd.CommandText = $"UPDATE [BattleCore].[dbo].AccountCharacter SET GameID{slot + 1}=NULL WHERE Id=?";
                        cmd.Parameters.Add(QueryManagerCodec.P("@a", OdbcType.VarChar, account));
                        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    }
                }
            }
            else
            {
                deleteResult = cancelResult;                    // 原版 else 分支 v30 = v9
            }
        }
        catch (Exception ex) { _log.Warn($"[{Name}] db error: {ex.Message}"); }

        var resp = new byte[20];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), 20);
        resp[5] = 0xF9;
        resp[6] = 0x06;     // n15138822=0x00E70006
        resp[8] = 0xE7;
        Buffer.BlockCopy(req, 32, resp, 12, 4);                // 原版回显 req[32..35]
        resp[16] = (byte)cancelResult;
        resp[17] = (byte)deleteResult;
        await connection.SendFrameAsDevsAsync(resp, 0xE7, 0x06, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] cancel Account={account} Name={name} cancel={cancelResult} delete={deleteResult}");
    }

    // ---- 0x07 查真实名（回 48B 恒发）----
    private async Task GetRealName(byte[] req, ServerConnection connection, CancellationToken ct)
    {
        if (req.Length < 27) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }
        GbkInit.Ensure();
        string account = CharacterCore.ReadStr(req, 16, 11);
        string realName = "";
        int serverCode = 0;                                    // 无行=缓冲清零 → atoi("")=0（列缺失才 -1）
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC BattleCoreGetRealName ?";
            cmd.Parameters.Add(QueryManagerCodec.P("@a", OdbcType.VarChar, account));
            using var r = (OdbcDataReader)await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (await r.ReadAsync(ct).ConfigureAwait(false))
            {
                try
                {
                    int o = r.GetOrdinal("RealName");
                    realName = r.IsDBNull(o) ? "" : Convert.ToString(r.GetValue(o)) ?? "";
                }
                catch { realName = ""; }                       // 列缺失 → 11 字节全 0
                try
                {
                    int o = r.GetOrdinal("ServerCode");
                    serverCode = r.IsDBNull(o) ? 0 : Convert.ToInt32(r.GetValue(o));
                }
                catch { serverCode = -1; }                     // atoi 路径列缺失 → -1
            }
        }
        catch (Exception ex) { _log.Warn($"[{Name}] db error: {ex.Message}"); }

        var resp = new byte[48];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), 48);
        resp[5] = 0xF9;
        resp[6] = 0x07;     // n15138823=0x00E70007
        resp[8] = 0xE7;
        Buffer.BlockCopy(req, 12, resp, 12, 4);
        // [16..26] = strcpy_s(req[16..] C 串)；[27..37] = RealName（strncpy_s 0xB/0xA）
        byte[] ab = Encoding.GetEncoding("GBK").GetBytes(string.IsNullOrEmpty(account) ? "" : account);   // P1-1
        Array.Copy(ab, 0, resp, 16, Math.Min(10, ab.Length));
        byte[] nb = System.Text.Encoding.GetEncoding("GBK").GetBytes(realName ?? "");
        Array.Copy(nb, 0, resp, 27, Math.Min(10, nb.Length));
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(40, 4), serverCode);
        resp[44] = 0;
        await connection.SendFrameAsDevsAsync(resp, 0xE7, 0x07, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] realname Account={account} -> '{realName}' SC={serverCode}");
    }
}
