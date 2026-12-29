using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CBattlePass（0x90）**读/写两支** —— 原版主分发器 <c>sub_1400296E0</c> case 0x90 按帧[6] 二级分派：
/// <list type="bullet">
/// <item><c>0x90/00</c> → <c>FUN_140011A40</c>（ds_all_functions.c:12654）读，**恒回包**（72B 头 + 20B×n）；</item>
/// <item><c>0x90/01</c> → <c>FUN_140012300</c>（:12996）写，**无回包**；</item>
/// <item><c>0x90/02</c> 是服务器注册推送（<see cref="RegistrationPushFrames.BuildBattlePassFrame"/>），不属本类；</item>
/// <item><c>0x90/20·21</c> 翅膀兑换 → <see cref="CWingExchangeHandler"/>。</item>
/// </list>
///
/// <para><b>0x90/00 读（FUN_140011A40）</b>：请求 i32 ID@44 · i64 CharacterIndex@48。
/// ① 先调 <c>FUN_1400113A0</c>（:12318）做每日任务**跨日复位**：
/// <c>SELECT MissionIndex,StartDate … WHERE CharacterIndex=? AND ID=? AND ((SELECT DATEDIFF(DAY, GETDATE(), StartDate)) &lt;&gt; 0)</c>
/// 逐行 <c>UPDATE … SET MissionStatus=0,MissionRequiereCount=0,MissionRepeatCount=0,StartDate=GETDATE() WHERE CharacterIndex=? AND ID=? AND MissionIndex=?</c>；
/// ② <c>SELECT * FROM BattlePassInfo WHERE CharacterIndex=? AND ID=?</c>；
/// ③ 无行（执行失败或 SQLFetch==SQL_NO_DATA）⇒ 置结果字节 1 + <c>DELETE FROM BattlePassDailyMissionInfo WHERE CharacterIndex=?</c>（**无 ID 条件**）；
/// ④ 有行 ⇒ <c>SELECT * FROM BattlePassDailyMissionInfo WHERE CharacterIndex=? AND ID=?</c> 逐行 20B。
/// </para>
///
/// <para><b>0x90/00 回帧（逐字段取伪码局部变量；帧内偏移 = 基址 local_88 − XX）</b>：
/// <c>local_88=0x38</c> · <c>iStack_87=0x48</c>（长度 **72**，每行 +0x14）· <c>uStack_83=0xF9</c> ·
/// <c>uStack_82=0</c>（<b>[6]=0x00</b>）· <c>uStack_80=0x90</c>（[8]=0x90）·
/// <c>uStack_7e=req[10..11]</c> · <c>uStack_7c/uStack_78/uStack_74=req[12..22]</c>（[23] 原版未写）·
/// <c>uStack_70=req[24..31]</c> · <c>local_68</c> 低字节 [32]（0=有行 / 1=无行）·
/// <c>uStack_64=ID@36</c> · <c>uStack_60=cLevel@40</c> · <c>uStack_5c=Experience@44</c> ·
/// <c>local_58=PassTicketCount@48</c> · <c>uStack_54=GoldPassUse!=0@52</c> · <c>uStack_53=PremiumPassUse!=0@53</c> ·
/// <c>uStack_50=NormalPassRewardReclame@56</c> · <c>uStack_4c=GoldPassRewardReclame@60</c> ·
/// <c>local_48=PremiumPassRewardReclame@64</c> · <c>iStack_44=行数@68</c> · 行区自 [72] 起、每行 20B
/// （MissionIndex/MissionStatus/MissionRequiereCount/MissionRepeatCount + 4B 0）。
/// <para>⚠ 旧实现按「56B 头 + [6]=0x20 + BattlePassInfo 当 20B 行放 [48]」发帧 ——
/// 与伪码两处冲突（长度 56 vs 72、sub 0x20 vs 0x00），本轮**以伪码为准**：72B 头、[6]=0x00、
/// BattlePassInfo 八个字段内联在 [36..67]。差异已在批报告登记。</para></para>
///
/// <para><b>0x90/01 写（FUN_140012300）</b>：请求 Account@12 · Name@23 · ID i32@36 · cLevel@40 ·
/// Experience@44 · PassTicketCount@48 · GoldPassUse **u8**@52 · PremiumPassUse **u8**@53 ·
/// NormalPassRewardReclame@56 · GoldPassRewardReclame@60 · PremiumPassRewardReclame@64 ·
/// 任务条数 i32@68 · 任务行自 [80] 起每 20B（MissionIndex/MissionStatus/MissionRequiereCount/MissionRepeatCount）·
/// CharacterIndex i64@72。
/// ① <c>SELECT * FROM BattlePassInfo WHERE CharacterIndex=? AND ID=?</c> 无行 ⇒ INSERT（含 GETDATE()），有行 ⇒ UPDATE；
/// ② 逐条任务 <c>SELECT * … WHERE CharacterIndex=? AND ID=? AND MissionIndex=?</c> 无行 ⇒ INSERT，有行 ⇒ UPDATE；
/// ③ 全支**无回帧**（函数体内无 FUN_1400772f0）。</para>
/// </summary>
internal sealed class CBattlePassHandler : IDataHandler
{
    /// <summary>0x90/00 回帧定长头：<c>iStack_87 = 0x48</c>。</summary>
    internal const int ReadHeaderLength = 72;

    /// <summary>每日任务行宽：<c>iVar14 += 0x14</c>。</summary>
    internal const int MissionRowSize = 20;

    private readonly byte _sub;
    public byte Head => 0x90;
    public byte? SubHead => _sub;
    public string Name => "CBattlePass(0x90/" + _sub.ToString("X2") + ")";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CBattlePassHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _sub = sub; _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();

        if (_sub == 0x01)
        {
            // 原版 case 0x90 / pkt[6]==1：写支，无回包。
            await HandleWriteAsync(req, cancellationToken).ConfigureAwait(false);
            return;
        }
        if (_sub != 0x00)
        {
            _log.Warn($"[{Name}] unhandled sub=0x{_sub:X2}; dropped");
            return;
        }
        await HandleReadAsync(req, connection, cancellationToken).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------- 0x90/00 读

    /// <summary>BattlePassInfo 行（列缺失 → -1、NULL → 0，同 QueryManager 的 atoi 语义）。</summary>
    internal readonly record struct BattlePassRow(
        int CLevel,
        int Experience,
        int PassTicketCount,
        bool GoldPassUse,
        bool PremiumPassUse,
        int NormalPassRewardReclame,
        int GoldPassRewardReclame,
        int PremiumPassRewardReclame);

    /// <summary>BattlePassDailyMissionInfo 行（回帧 20B，末 4B 恒 0）。</summary>
    internal readonly record struct DailyMissionRow(
        int MissionIndex,
        int MissionStatus,
        int MissionRequiereCount,
        int MissionRepeatCount);

    private async Task HandleReadAsync(byte[] req, ServerConnection connection, CancellationToken cancellationToken)
    {
        if (req.Length < 56) { _log.Warn($"[{Name}] read too short: {req.Length} < 56"); return; }
        int id = BitConverter.ToInt32(req, 44);
        long characterIndex = BitConverter.ToInt64(req, 48);

        bool found = false;
        BattlePassRow row = default;
        var missions = new List<DailyMissionRow>();

        try
        {
            using IDbConnection conn = _db.Create();
            await ResetStaleDailyMissionsAsync(conn, characterIndex, id, cancellationToken).ConfigureAwait(false);

            // 原版：FUN_140061E40 失败与 SQLFetch==SQL_NO_DATA 走**同一条**无行支（含 DELETE）。
            try
            {
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "SELECT * FROM BattlePassInfo WHERE CharacterIndex=? AND ID=?";
                cmd.Parameters.Add(QueryManagerCodec.P("@ci", OdbcType.BigInt, characterIndex));
                cmd.Parameters.Add(QueryManagerCodec.P("@id", OdbcType.Int, id));
                using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    found = true;
                    row = new BattlePassRow(
                        QueryManagerCodec.ColumnAsInt(reader, "cLevel"),
                        QueryManagerCodec.ColumnAsInt(reader, "Experience"),
                        QueryManagerCodec.ColumnAsInt(reader, "PassTicketCount"),
                        QueryManagerCodec.ColumnAsInt(reader, "GoldPassUse") != 0,
                        QueryManagerCodec.ColumnAsInt(reader, "PremiumPassUse") != 0,
                        QueryManagerCodec.ColumnAsInt(reader, "NormalPassRewardReclame"),
                        QueryManagerCodec.ColumnAsInt(reader, "GoldPassRewardReclame"),
                        QueryManagerCodec.ColumnAsInt(reader, "PremiumPassRewardReclame"));
                }
            }
            catch (Exception ex)
            {
                _log.Warn($"[{Name}] BattlePassInfo query failed: {ex.Message}");
                found = false;
            }

            if (!found)
            {
                // 原版无行支：local_68 低字节 = 1 + DELETE（注意只按 CharacterIndex，不带 ID）。
                try
                {
                    using var del = (OdbcCommand)conn.CreateCommand();
                    del.CommandText = "DELETE FROM BattlePassDailyMissionInfo WHERE CharacterIndex=?";
                    del.Parameters.Add(QueryManagerCodec.P("@ci", OdbcType.BigInt, characterIndex));
                    await del.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _log.Warn($"[{Name}] daily mission delete failed: {ex.Message}");
                }
            }
            else
            {
                try
                {
                    using var cmd = (OdbcCommand)conn.CreateCommand();
                    cmd.CommandText = "SELECT * FROM BattlePassDailyMissionInfo WHERE CharacterIndex=? AND ID=?";
                    cmd.Parameters.Add(QueryManagerCodec.P("@ci", OdbcType.BigInt, characterIndex));
                    cmd.Parameters.Add(QueryManagerCodec.P("@id", OdbcType.Int, id));
                    using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        missions.Add(new DailyMissionRow(
                            QueryManagerCodec.ColumnAsInt(reader, "MissionIndex"),
                            QueryManagerCodec.ColumnAsInt(reader, "MissionStatus"),
                            QueryManagerCodec.ColumnAsInt(reader, "MissionRequiereCount"),
                            QueryManagerCodec.ColumnAsInt(reader, "MissionRepeatCount")));
                    }
                }
                catch (Exception ex)
                {
                    _log.Warn($"[{Name}] daily mission query failed: {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            // 连接都建不起来：原版同样回「无行」帧（结果字节 1）。
            _log.Warn($"[{Name}] read db error: {ex.Message}");
        }

        byte[] resp = BuildReadFrame(req, found, id, row, missions);
        await connection.SendFrameAsDevsAsync(resp, 0x90, 0x00, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] read CharacterIndex={characterIndex} ID={id} found={found} missions={missions.Count}");
    }

    /// <summary>
    /// 每日任务跨日复位（原版 0x90/00 首句 <c>FUN_1400113A0</c>，:12318）：
    /// 只挑 <c>DATEDIFF(DAY, GETDATE(), StartDate) &lt;&gt; 0</c> 的行（NULL StartDate 不入选），逐行清零。
    /// 失败静默（调用方原版也不看返回值）。
    /// </summary>
    private async Task ResetStaleDailyMissionsAsync(IDbConnection conn, long characterIndex, int id, CancellationToken cancellationToken)
    {
        var stale = new List<int>();
        try
        {
            using var sel = (OdbcCommand)conn.CreateCommand();
            sel.CommandText = "SELECT MissionIndex,StartDate FROM BattlePassDailyMissionInfo " +
                              "WHERE CharacterIndex=? AND ID=? AND ((SELECT DATEDIFF(DAY, GETDATE(), StartDate)) <> 0)";
            sel.Parameters.Add(QueryManagerCodec.P("@ci", OdbcType.BigInt, characterIndex));
            sel.Parameters.Add(QueryManagerCodec.P("@id", OdbcType.Int, id));
            using var reader = (OdbcDataReader)await sel.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                // 原版把 4B 缓冲预置为 -1（NULL 保留该值）再 SQLGetData 第 1 列。
                stale.Add(reader.IsDBNull(0) ? -1 : Convert.ToInt32(reader.GetValue(0)));
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] daily reset probe failed: {ex.Message}");
            return;
        }

        foreach (int missionIndex in stale)
        {
            try
            {
                using var upd = (OdbcCommand)conn.CreateCommand();
                upd.CommandText = "UPDATE BattlePassDailyMissionInfo SET MissionStatus=0,MissionRequiereCount=0," +
                                  "MissionRepeatCount=0,StartDate=GETDATE() WHERE CharacterIndex=? AND ID=? AND MissionIndex=?";
                upd.Parameters.Add(QueryManagerCodec.P("@ci", OdbcType.BigInt, characterIndex));
                upd.Parameters.Add(QueryManagerCodec.P("@id", OdbcType.Int, id));
                upd.Parameters.Add(QueryManagerCodec.P("@mi", OdbcType.Int, missionIndex));
                await upd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _log.Warn($"[{Name}] daily reset MissionIndex={missionIndex} failed: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// 0x90/00 回帧（纯函数，供台架逐字节钉死）。长度 = <b>72 + 20×n</b>，[6]=0x00，[8]=0x90。
    /// 无行时 [32]=1，[36..67] 原版未赋值（栈残留）⇒ 本实现写 0。
    /// </summary>
    internal static byte[] BuildReadFrame(
        byte[] req, bool found, int id, BattlePassRow row, IReadOnlyList<DailyMissionRow> missions)
    {
        int length = ReadHeaderLength + missions.Count * MissionRowSize;
        var resp = new byte[length];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), length);
        resp[5] = 0xF9;
        resp[6] = 0x00;     // uStack_82 = 0
        resp[8] = 0x90;     // uStack_80 = 0x90
        Echo(req, resp, 10, 12);    // uStack_7e
        Echo(req, resp, 12, 20);    // uStack_7c + uStack_78
        Echo(req, resp, 20, 23);    // uStack_74（[23] 原版未写）
        Echo(req, resp, 24, 32);    // uStack_70
        resp[32] = found ? (byte)0 : (byte)1;   // local_68 低字节
        if (found)
        {
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(36, 4), id);                                  // uStack_64
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(40, 4), row.CLevel);                          // uStack_60
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(44, 4), row.Experience);                      // uStack_5c
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(48, 4), row.PassTicketCount);                 // local_58
            resp[52] = row.GoldPassUse ? (byte)1 : (byte)0;                                                   // uStack_54
            resp[53] = row.PremiumPassUse ? (byte)1 : (byte)0;                                                // uStack_53
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(56, 4), row.NormalPassRewardReclame);         // uStack_50
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(60, 4), row.GoldPassRewardReclame);           // uStack_4c
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(64, 4), row.PremiumPassRewardReclame);        // local_48
        }
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(68, 4), missions.Count);                          // iStack_44
        int off = ReadHeaderLength;
        foreach (DailyMissionRow m in missions)
        {
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(off, 4), m.MissionIndex);
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(off + 4, 4), m.MissionStatus);
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(off + 8, 4), m.MissionRequiereCount);
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(off + 12, 4), m.MissionRepeatCount);
            // [off+16..off+19] 原版显式写 0
            off += MissionRowSize;
        }
        return resp;
    }

    // ---------------------------------------------------------------- 0x90/01 写

    /// <summary>0x90/01 请求切片（纯数据载体）。偏移逐项取 <c>FUN_140012300</c> 实参。</summary>
    internal readonly record struct WriteRequest(
        string Account,
        string Name,
        int Id,
        int CLevel,
        int Experience,
        int PassTicketCount,
        int GoldPassUse,
        int PremiumPassUse,
        int NormalPassRewardReclame,
        int GoldPassRewardReclame,
        int PremiumPassRewardReclame,
        long CharacterIndex,
        IReadOnlyList<DailyMissionRow> Missions);

    /// <summary>
    /// 0x90/01 纯解析：Account@12 · Name@23 · ID@36 · 各值 40/44/48 · GoldPassUse u8@52 ·
    /// PremiumPassUse u8@53 · 三个 Reclame 56/60/64 · 条数@68 · 任务行@80（步长 20）· CharacterIndex@72。
    /// 任务条数按实际可用字节截断（原版会越界读，这里收紧）；长度守卫由调用方负责（≥80）。
    /// </summary>
    internal static WriteRequest ParseWriteRequest(byte[] req)
    {
        int declared = req.Length >= ReadHeaderLength ? BitConverter.ToInt32(req, 68) : 0;
        int fits = req.Length >= 80 ? (req.Length - 80) / MissionRowSize : 0;
        var missions = new List<DailyMissionRow>();
        for (int i = 0; i < declared && i < fits; i++)
        {
            int off = 80 + i * MissionRowSize;
            missions.Add(new DailyMissionRow(
                BitConverter.ToInt32(req, off),
                BitConverter.ToInt32(req, off + 4),
                BitConverter.ToInt32(req, off + 8),
                BitConverter.ToInt32(req, off + 12)));
        }

        return new WriteRequest(
            CharacterCore.ReadStr(req, 12, 11),
            CharacterCore.ReadStr(req, 23, 13),
            BitConverter.ToInt32(req, 36),
            BitConverter.ToInt32(req, 40),
            BitConverter.ToInt32(req, 44),
            BitConverter.ToInt32(req, 48),
            req[52],                    // u8（原版 *(undefined1*)）
            req[53],                    // u8
            BitConverter.ToInt32(req, 56),
            BitConverter.ToInt32(req, 60),
            BitConverter.ToInt32(req, 64),
            BitConverter.ToInt64(req, 72),
            missions);
    }

    private async Task HandleWriteAsync(byte[] req, CancellationToken cancellationToken)
    {
        // CharacterIndex i64@72 ⇒ 至少 80B；任务行从 80 起。
        if (req.Length < 80) { _log.Warn($"[{Name}] write too short: {req.Length} < 80"); return; }
        WriteRequest w = ParseWriteRequest(req);
        int declared = BitConverter.ToInt32(req, 68);
        if (w.Missions.Count != declared)
        {
            _log.Warn($"[{Name}] write declared missions={declared} but only {w.Missions.Count} fit in {req.Length}B; truncated");
        }

        try
        {
            using IDbConnection conn = _db.Create();

            try
            {
                bool exists;
                try { exists = await HasBattlePassRowAsync(conn, w.CharacterIndex, w.Id, cancellationToken).ConfigureAwait(false); }
                catch (Exception ex) { _log.Warn($"[{Name}] write probe failed: {ex.Message}"); exists = false; }

                using var cmd = (OdbcCommand)conn.CreateCommand();
                if (exists)
                {
                    cmd.CommandText = "UPDATE BattlePassInfo SET cLevel=?,Experience=?,PassTicketCount=?,GoldPassUse=?," +
                                      "PremiumPassUse=?,NormalPassRewardReclame=?,GoldPassRewardReclame=?," +
                                      "PremiumPassRewardReclame=? WHERE CharacterIndex=? AND ID=?";
                    cmd.Parameters.Add(QueryManagerCodec.P("@lv", OdbcType.Int, w.CLevel));
                    cmd.Parameters.Add(QueryManagerCodec.P("@ex", OdbcType.Int, w.Experience));
                    cmd.Parameters.Add(QueryManagerCodec.P("@tk", OdbcType.Int, w.PassTicketCount));
                    cmd.Parameters.Add(QueryManagerCodec.P("@gp", OdbcType.Int, w.GoldPassUse));
                    cmd.Parameters.Add(QueryManagerCodec.P("@pp", OdbcType.Int, w.PremiumPassUse));
                    cmd.Parameters.Add(QueryManagerCodec.P("@nr", OdbcType.Int, w.NormalPassRewardReclame));
                    cmd.Parameters.Add(QueryManagerCodec.P("@gr", OdbcType.Int, w.GoldPassRewardReclame));
                    cmd.Parameters.Add(QueryManagerCodec.P("@pr", OdbcType.Int, w.PremiumPassRewardReclame));
                    cmd.Parameters.Add(QueryManagerCodec.P("@ci", OdbcType.BigInt, w.CharacterIndex));
                    cmd.Parameters.Add(QueryManagerCodec.P("@id", OdbcType.Int, w.Id));
                }
                else
                {
                    cmd.CommandText = "INSERT INTO BattlePassInfo (Account,Name,ID,cLevel,Experience,PassTicketCount," +
                                      "GoldPassUse,PremiumPassUse,NormalPassRewardReclame,GoldPassRewardReclame," +
                                      "PremiumPassRewardReclame,StartDate,CharacterIndex) " +
                                      "VALUES (?,?,?,?,?,?,?,?,?,?,?,GETDATE(),?)";
                    cmd.Parameters.Add(QueryManagerCodec.P("@ac", OdbcType.VarChar, w.Account));
                    cmd.Parameters.Add(QueryManagerCodec.P("@nm", OdbcType.VarChar, w.Name));
                    cmd.Parameters.Add(QueryManagerCodec.P("@id", OdbcType.Int, w.Id));
                    cmd.Parameters.Add(QueryManagerCodec.P("@lv", OdbcType.Int, w.CLevel));
                    cmd.Parameters.Add(QueryManagerCodec.P("@ex", OdbcType.Int, w.Experience));
                    cmd.Parameters.Add(QueryManagerCodec.P("@tk", OdbcType.Int, w.PassTicketCount));
                    cmd.Parameters.Add(QueryManagerCodec.P("@gp", OdbcType.Int, w.GoldPassUse));
                    cmd.Parameters.Add(QueryManagerCodec.P("@pp", OdbcType.Int, w.PremiumPassUse));
                    cmd.Parameters.Add(QueryManagerCodec.P("@nr", OdbcType.Int, w.NormalPassRewardReclame));
                    cmd.Parameters.Add(QueryManagerCodec.P("@gr", OdbcType.Int, w.GoldPassRewardReclame));
                    cmd.Parameters.Add(QueryManagerCodec.P("@pr", OdbcType.Int, w.PremiumPassRewardReclame));
                    cmd.Parameters.Add(QueryManagerCodec.P("@ci", OdbcType.BigInt, w.CharacterIndex));
                }
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _log.Warn($"[{Name}] write BattlePassInfo failed: {ex.Message}");
            }

            foreach (DailyMissionRow m in w.Missions)
            {
                try
                {
                    bool has;
                    try
                    {
                        has = await HasDailyMissionRowAsync(conn, w.CharacterIndex, w.Id, m.MissionIndex, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        _log.Warn($"[{Name}] mission probe MissionIndex={m.MissionIndex} failed: {ex.Message}");
                        has = false;
                    }

                    using var cmd = (OdbcCommand)conn.CreateCommand();
                    if (has)
                    {
                        cmd.CommandText = "UPDATE BattlePassDailyMissionInfo SET MissionIndex=?,MissionStatus=?," +
                                          "MissionRequiereCount=?,MissionRepeatCount=? " +
                                          "WHERE CharacterIndex=? AND ID=? AND MissionIndex=?";
                        cmd.Parameters.Add(QueryManagerCodec.P("@mi", OdbcType.Int, m.MissionIndex));
                        cmd.Parameters.Add(QueryManagerCodec.P("@ms", OdbcType.Int, m.MissionStatus));
                        cmd.Parameters.Add(QueryManagerCodec.P("@mr", OdbcType.Int, m.MissionRequiereCount));
                        cmd.Parameters.Add(QueryManagerCodec.P("@mc", OdbcType.Int, m.MissionRepeatCount));
                        cmd.Parameters.Add(QueryManagerCodec.P("@ci", OdbcType.BigInt, w.CharacterIndex));
                        cmd.Parameters.Add(QueryManagerCodec.P("@id", OdbcType.Int, w.Id));
                        cmd.Parameters.Add(QueryManagerCodec.P("@mw", OdbcType.Int, m.MissionIndex));
                    }
                    else
                    {
                        cmd.CommandText = "INSERT INTO BattlePassDailyMissionInfo (Account,Name,ID,MissionIndex," +
                                          "MissionStatus,MissionRequiereCount,MissionRepeatCount,StartDate,CharacterIndex) " +
                                          "VALUES (?,?,?,?,?,?,?,GETDATE(),?)";
                        cmd.Parameters.Add(QueryManagerCodec.P("@ac", OdbcType.VarChar, w.Account));
                        cmd.Parameters.Add(QueryManagerCodec.P("@nm", OdbcType.VarChar, w.Name));
                        cmd.Parameters.Add(QueryManagerCodec.P("@id", OdbcType.Int, w.Id));
                        cmd.Parameters.Add(QueryManagerCodec.P("@mi", OdbcType.Int, m.MissionIndex));
                        cmd.Parameters.Add(QueryManagerCodec.P("@ms", OdbcType.Int, m.MissionStatus));
                        cmd.Parameters.Add(QueryManagerCodec.P("@mr", OdbcType.Int, m.MissionRequiereCount));
                        cmd.Parameters.Add(QueryManagerCodec.P("@mc", OdbcType.Int, m.MissionRepeatCount));
                        cmd.Parameters.Add(QueryManagerCodec.P("@ci", OdbcType.BigInt, w.CharacterIndex));
                    }
                    await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _log.Warn($"[{Name}] write MissionIndex={m.MissionIndex} failed: {ex.Message}");
                }
            }

            _log.Info($"[{Name}] write CharacterIndex={w.CharacterIndex} ID={w.Id} cLevel={w.CLevel} " +
                      $"missions={w.Missions.Count}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] write db error: {ex.Message}");
        }
    }

    private static async Task<bool> HasBattlePassRowAsync(
        IDbConnection conn, long characterIndex, int id, CancellationToken cancellationToken)
    {
        using var cmd = (OdbcCommand)conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM BattlePassInfo WHERE CharacterIndex=? AND ID=?";
        cmd.Parameters.Add(QueryManagerCodec.P("@ci", OdbcType.BigInt, characterIndex));
        cmd.Parameters.Add(QueryManagerCodec.P("@id", OdbcType.Int, id));
        using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> HasDailyMissionRowAsync(
        IDbConnection conn, long characterIndex, int id, int missionIndex, CancellationToken cancellationToken)
    {
        using var cmd = (OdbcCommand)conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM BattlePassDailyMissionInfo WHERE CharacterIndex=? AND ID=? AND MissionIndex=?";
        cmd.Parameters.Add(QueryManagerCodec.P("@ci", OdbcType.BigInt, characterIndex));
        cmd.Parameters.Add(QueryManagerCodec.P("@id", OdbcType.Int, id));
        cmd.Parameters.Add(QueryManagerCodec.P("@mi", OdbcType.Int, missionIndex));
        using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>绝对偏移回显：请求短于该段时跳过（保持 0）。</summary>
    private static void Echo(byte[] req, byte[] resp, int start, int endExclusive)
    {
        int count = Math.Min(endExclusive, resp.Length) - start;
        if (count <= 0 || req.Length < start + count) return;
        Buffer.BlockCopy(req, start, resp, start, count);
    }
}
