using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CLabyrinth (P1, 实装 2026-09-05)。IDA 还原自原版 sub_140053800(0x00)/140053D80(0x01)/140053F60(0x08)/140054400(0x09):
///   0x00/0x01: SELECT T_LabyrinthLeague WHERE CharacterIndex(请求+40) → 无则自动 INSERT → 回 88B
///   0x08: SELECT TOP 5 * 排行，按列名扫 Name/LeagueScore/Class（缺列降级）；主查询失败仍回 192B 且 [16]=1
///   0x09: SELECT T_LabyrinthLeagueState
///   回包 88B: LeagueScore 等字段(基础版)
/// </summary>
internal sealed class CLabyrinthHandler : IDataHandler
{
    private readonly byte _sub;
    public byte Head => 0x77;
    public byte? SubHead => _sub;
    public string Name => "CLabyrinth(0x77/" + _sub.ToString("X2") + ")";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CLabyrinthHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _sub = sub; _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] b = packet.ToArray();

        // 0x77/08 的失败方向要求「主查询失败也发满 192B」：建连本身也在失败面内，
        // 故不共用外层的 using conn，单独进 HandleRankingAsync。
        if (_sub == 0x08)
        {
            await HandleRankingAsync(b, connection, cancellationToken).ConfigureAwait(false);
            return;
        }

        try
        {
            using var conn = _db.Create();

            if (_sub == 0x00)
            {
                // ── 原版 sub_140053800（0x77/00）：读 + 缺行即建 + **88B 回包** ──────────────
                if (b.Length < 48) { _log.Warn($"[{Name}] too short"); return; }
                long ci = BitConverter.ToInt64(b, 40);            // 原版 `*(QWORD*)(a2+40)`
                int classId = b.Length > 40 ? BitConverter.ToInt32(b, 36) : 0;   // 原版 `*(DWORD*)(a2+36)`

                bool created = false;
                long leagueScore = 0;
                byte fristPlay = 0;
                byte[] floorFristPlay = new byte[41];
                int leagueType = -1;
                int leagueGroup = -1;

                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    cmd.CommandText =
                        "SELECT LeagueScore, FristPlay, FloorFristPlay, LeagueType, LeagueGroup " +
                        "FROM T_LabyrinthLeague WHERE CharacterIndex=?";
                    AddP(cmd, ci, OdbcType.BigInt);
                    bool hasRow;
                    using (var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
                    {
                        hasRow = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
                        if (hasRow)
                        {
                            leagueScore = reader.IsDBNull(0) ? 0 : Convert.ToInt64(reader[0]);
                            fristPlay = reader.IsDBNull(1) ? (byte)0 : Convert.ToByte(reader[1]);
                            string hex = reader.IsDBNull(2) ? string.Empty : Convert.ToString(reader[2]) ?? string.Empty;
                            HexCodec.Decode(hex, floorFristPlay);
                            leagueType = reader.IsDBNull(3) ? -1 : Convert.ToInt32(reader[3]);
                            leagueGroup = reader.IsDBNull(4) ? -1 : Convert.ToInt32(reader[4]);
                        }
                    }

                    if (!hasRow)
                    {
                        // 原版 INSERT：class 取 req[36]（i32）· LeagueType 恒 0 · LeagueScore 恒 0 ·
                        //             FristPlay 恒 1 · FloorFristPlay = 41 个 0 字节（`memset(rgbValue,0,41)`）
                        created = true;
                        leagueType = 0;
                        leagueGroup = await CountLeagueGroupAsync(conn, cancellationToken).ConfigureAwait(false);
                        fristPlay = 1;
                        leagueScore = 0;
                        floorFristPlay = new byte[41];

                        using var ins = (OdbcCommand)conn.CreateCommand();
                        ins.CommandText =
                            "INSERT INTO T_LabyrinthLeague (Account,Name,Class,LeagueType,LeagueGroup,LeagueScore," +
                            "FristPlay,FloorFristPlay,LastPlayDate,CharacterIndex) " +
                            "VALUES (?,?,?,0,?,0,?,?,GetDate(),?)";
                        AddP(ins, ReadStr(b, 10), OdbcType.VarChar);
                        AddP(ins, ReadStr(b, 21), OdbcType.VarChar);
                        AddP(ins, classId, OdbcType.Int);
                        AddP(ins, leagueGroup, OdbcType.Int);
                        AddP(ins, 1, OdbcType.Int);
                        ins.Parameters.Add(new OdbcParameter("@ffp", OdbcType.Binary) { Value = floorFristPlay });
                        AddP(ins, ci, OdbcType.BigInt);
                        await ins.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                    }
                }

                byte[] frame = BuildQueryFrame(
                    requestEcho: b.Length > 36 ? BitConverter.ToInt32(b, 32) : 0,
                    created: created,
                    leagueScore: leagueScore,
                    fristPlay: fristPlay,
                    floorFristPlay: floorFristPlay,
                    leagueType: leagueType,
                    leagueGroup: leagueGroup);

                _log.Info($"[{Name}] CharacterIndex={ci} created={created} type={leagueType} group={leagueGroup}");
                await connection.SendFrameAsDevsAsync(frame, 0x77, 0x00, cancellationToken).ConfigureAwait(false);

                // 88B 帧之后接奖励领取 —— 原版 FUN_140053800（0x77/00）末尾（伪码 :54219）：
                //   FUN_1400557e0(param_3 /*conn*/, req+10 /*Account*/, req+0x15 /*Name*/,
                //                 *(u32*)(req+0x20) /*echo=req[32..35]*/, param_3 /*slot*/)
                // ⚠ 审计 P1-5 写的「0x77/08 末尾」与伪码不符：0x08 的 FUN_140053f60
                //   在 :54513-54514 发完帧直接 return，**没有** claim 调用。
                await LabyrinthRewardClaim.ClaimAsync(
                    conn,
                    connection,
                    ReadStr(b, 10),
                    ReadStr(b, 21),
                    BitConverter.ToInt32(b, 32),
                    _log,
                    cancellationToken).ConfigureAwait(false);
            }
            else if (_sub == 0x01)
            {
                // ── 原版 sub_140053D80（0x77/01）：只写、**不回包** ─────────────────────────
                //   旧实现把它与 0x00 合并成一个 upsert 分支并回了 88B —— 两处都错。
                if (b.Length < 112) { _log.Warn($"[{Name}] too short ({b.Length})"); return; }
                long ci = BitConverter.ToInt64(b, 104);            // 原版 `*(QWORD*)(a2+104)`
                int classId = b[40];                                // 原版 `*(BYTE*)(a2+40)`
                long leagueScore = BitConverter.ToInt64(b, 48);     // 原版 `*(QWORD*)(a2+48)`
                byte fristPlay = b[56];                             // 原版 `*(BYTE*)(a2+56)`
                byte[] floorFristPlay = b.AsSpan(57, 41).ToArray(); // 原版 SQLBindParameter(…, a2+57, 41)

                bool hasRow;
                using (var chk = (OdbcCommand)conn.CreateCommand())
                {
                    chk.CommandText = "SELECT CharacterIndex FROM T_LabyrinthLeague WHERE CharacterIndex=?";
                    AddP(chk, ci, OdbcType.BigInt);
                    object? got = await chk.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                    hasRow = got is not null && got is not DBNull;
                }

                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    if (hasRow)
                    {
                        cmd.CommandText =
                            "UPDATE T_LabyrinthLeague SET Class=?,LeagueScore=?,FristPlay=?,FloorFristPlay=?," +
                            "LastPlayDate=GetDate() WHERE CharacterIndex=?";
                        AddP(cmd, classId, OdbcType.TinyInt);
                        AddP(cmd, leagueScore, OdbcType.BigInt);
                        AddP(cmd, fristPlay, OdbcType.TinyInt);
                        cmd.Parameters.Add(new OdbcParameter("@ffp", OdbcType.Binary) { Value = floorFristPlay });
                        AddP(cmd, ci, OdbcType.BigInt);
                    }
                    else
                    {
                        cmd.CommandText =
                            "INSERT INTO T_LabyrinthLeague (Account,Name,Class,LeagueType,LeagueGroup,LeagueScore," +
                            "FristPlay,FloorFristPlay,LastPlayDate,CharacterIndex) " +
                            "VALUES (?,?,?,0,?,?,?,?,GetDate(),?)";
                        AddP(cmd, ReadStr(b, 10), OdbcType.VarChar);
                        AddP(cmd, ReadStr(b, 21), OdbcType.VarChar);
                        AddP(cmd, classId, OdbcType.TinyInt);
                        AddP(cmd, await CountLeagueGroupAsync(conn, cancellationToken).ConfigureAwait(false), OdbcType.Int);
                        AddP(cmd, leagueScore, OdbcType.BigInt);
                        AddP(cmd, fristPlay, OdbcType.TinyInt);
                        cmd.Parameters.Add(new OdbcParameter("@ffp", OdbcType.Binary) { Value = floorFristPlay });
                        AddP(cmd, ci, OdbcType.BigInt);
                    }
                    await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                _log.Info($"[{Name}] save CharacterIndex={ci} update={hasRow} score={leagueScore}");
                // ★ 原版此路**不发任何帧**（函数体里没有 sub_1400772F0 调用）
            }
            else if (_sub == 0x09)
            {
                // ── 原版 sub_140054400（0x77/09）：赛季结算，**不回任何帧** ─────────────────
                // 旧实现回 78B `COUNT(*)` 帧是占位；结算本体（状态/升降级/发奖）见 LabyrinthSettlement。
                if (b.Length < 40) { _log.Warn($"[{Name}] too short: {b.Length} < 40"); return; }
                var request = LabyrinthSettlement.ParseRequest(b);
                await LabyrinthSettlement.RunAsync(conn, request, _log, cancellationToken).ConfigureAwait(false);
                _log.Info($"[{Name}] settlement Week={request.Week} Day={request.Day} " +
                          $"type={request.LeagueType} play={request.LeaguePlayType} (no reply)");
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    /// <summary>
    /// <c>0x77/08</c> 排行查询（原版 <c>sub_140053F60</c>）。
    ///
    /// <para>失败方向与原版对齐（DS39-A2）：主查询的建连/执行/取行失败 ⇒ <b>仍发满 192B</b>、<c>[16]=1</c>；
    /// 状态表查询失败或无行 ≠ 主查询失败 ⇒ <c>[16]</c> 保持 0、<c>[184]</c> 按本仓惯例清零。</para>
    /// </summary>
    private async Task HandleRankingAsync(byte[] b, ServerConnection connection, CancellationToken cancellationToken)
    {
        if (b.Length < 44) { _log.Warn($"[{Name}] too short"); return; }
        // 原版 sub_140053F60：v3 = a2[9]（= req+36，LeagueType）· v6 = a2[10]（= req+40，LeagueGroup）
        // ⚠ 旧实现把 req[40] 当 LeagueType —— 那其实是 LeagueGroup。
        int leagueType = BitConverter.ToInt32(b, 36);
        int leagueGroup = BitConverter.ToInt32(b, 40);

        var rows = new List<(string Name, long Score, int Class)>();
        int element = 0;   // 原版未赋值区按本仓惯例清零（同 GuildFrames.cs:231 / AMS 帧 [10..11]）
        bool queryFailed = false;
        try
        {
            using var conn = _db.Create();
            using (var cmd = (DbCommand)conn.CreateCommand())
            {
                // 原版 `SELECT TOP %d *` + 按列名 stricmp 扫 —— 显式列名会让缺列抛异常，失去原版降级。
                cmd.CommandText =
                    "SELECT TOP 5 * FROM T_LabyrinthLeague " +
                    "WHERE LeagueType=? AND LeagueGroup=? ORDER BY LeagueScore DESC, LastPlayDate ASC";
                AddP(cmd, leagueType, OdbcType.Int);
                AddP(cmd, leagueGroup, OdbcType.Int);
                using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                rows = ReadRankingRows(reader);
            }

            // [184] LeagueElement —— 原版 v58 **只在**状态表取到行时才赋值，值取自 v12：
            // v12 在行循环前置 -1、每轮重置，仅当按列名 stricmp 扫到 LeagueElement 才被 atoi 覆盖。
            // ⇒「缺列」= 原版确定的 -1(0xFF)；「查询失败/无行」= 原版 v58 从未赋值（栈残留）。
            try
            {
                using var cmd2 = (DbCommand)conn.CreateCommand();
                cmd2.CommandText = "SELECT * FROM T_LabyrinthLeagueState";
                using var state = await cmd2.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (await state.ReadAsync(cancellationToken).ConfigureAwait(false))
                    element = ResolveLeagueElement(state);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // 状态表失败/无行是「v58 未赋值」，≠ 主查询失败 ⇒ 不得置 [16]、不得丢已取到的行。
                _log.Warn($"[{Name}] LeagueElement query failed: {ex.Message}");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 原版 else 支：SQLExec/建连失败 ⇒ v27 = 1，仍 sub_1400772F0(..., 192)。
            // 旧实现落外层 catch 只 Warn ⇒ 整帧不发（与已修的 0xF8/00 同形病）。
            queryFailed = true;
            rows.Clear();
            element = 0;
            _log.Warn($"[{Name}] ranking query failed: {ex.Message}");
        }

        byte[] frame = BuildRankingFrame(b, rows, element, queryFailed);
        _log.Info($"[{Name}] ranking LeagueType={leagueType} Group={leagueGroup} rows={rows.Count} " +
                  $"element={element} failed={queryFailed}");
        await connection.SendFrameAsDevsAsync(frame, 0x77, 0x08, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// <c>SELECT TOP 5 *</c> 的行读取（<b>纯函数</b>）：按列名扫 <c>Name</c>/<c>LeagueScore</c>/<c>Class</c>
    /// （原版逐列 <c>stricmp</c>），而不是按位置取列 —— 缺列时原版降级：
    /// Name ⇒ 空名（缓冲零填充）、LeagueScore ⇒ <b>-1</b>（<c>LABEL_12: v16 = -1</c>）、
    /// Class ⇒ <b>-1</b>（<c>LABEL_26: v21 = -1</c>，帧内 0xFF）。最多读 5 行（TOP 5）。
    /// </summary>
    internal static List<(string Name, long Score, int Class)> ReadRankingRows(IDataReader reader)
    {
        int iName = -1, iScore = -1, iClass = -1;
        for (int i = 0; i < reader.FieldCount; i++)
        {
            string column = reader.GetName(i);
            if (iName < 0 && string.Equals(column, "Name", StringComparison.OrdinalIgnoreCase)) iName = i;
            else if (iScore < 0 && string.Equals(column, "LeagueScore", StringComparison.OrdinalIgnoreCase)) iScore = i;
            else if (iClass < 0 && string.Equals(column, "Class", StringComparison.OrdinalIgnoreCase)) iClass = i;
        }

        var rows = new List<(string Name, long Score, int Class)>(5);
        while (rows.Count < 5 && reader.Read())
        {
            string nm = iName < 0 || reader.IsDBNull(iName)
                ? string.Empty
                : Convert.ToString(reader.GetValue(iName)) ?? string.Empty;
            long sc = iScore < 0 ? -1L
                : reader.IsDBNull(iScore) ? 0L
                : Convert.ToInt64(reader.GetValue(iScore));
            int kl = iClass < 0 ? -1
                : reader.IsDBNull(iClass) ? 0
                : Convert.ToInt32(reader.GetValue(iClass));
            rows.Add((nm, sc, kl));
        }
        return rows;
    }

    /// <summary>
    /// <c>0x77/08</c> 排行回帧构造器（<b>纯函数</b>，台架逐字节钉住）。
    ///
    /// <para><b>2026-10-17 按原版 <c>sub_140053F60</c> 伪码全文重写</b>：旧实现发的是自己造的 88B
    /// （payload 78B、记录 16B、名/分 + 条数写 payload[0..1]），**与原版差 102 字节且字段全错**。
    /// 原版是 <b>192B</b> 定长：</para>
    /// <code>
    /// [0]=0x38  [1..4]=192(u32)  [5]=0xF9  [6]=sub 0x08  [8]=head 0x77  [9]=0
    /// [12..15] = 请求 [32..35] 回显（原版 `*(_DWORD *)&amp;v26[3] = a2[8];`）
    /// [16]     = 主查询失败标志（原版 else 支 `v27 = 1`；成功——含无行——恒 0，失败支仍发满 192B）
    /// [24 + 32i]  i=0..4 每条记录 **32 字节**：
    ///              +0..9   Name（`strncpy_s(…, 0xB, …, 0xA)` ⇒ 10 字符 + NUL）
    ///              +16..23 LeagueScore（i64，`*(&amp;v31 + 4*n5) = atoi64(…)`）
    ///              +24..25 名次（u16：首条 1；分数与前一条不同则 +1；**分数 &lt; 1 记 0**）
    ///              +26     Class（u8；缺列 0xFF）
    /// [184]    = LeagueElement（i8，来自 `SELECT * FROM T_LabyrinthLeagueState` 的 LeagueElement 列）
    /// [185..191] = 0
    /// </code>
    /// <para><c>element</c> 的三种入值（原版 <c>v58 = v12</c>）：命中列 ⇒ <c>atoi</c> 的值；
    /// <b>缺列 ⇒ -1 = 0xFF</b>（原版确定值）；状态查询失败或无行 ⇒ 原版 <c>v58</c> <b>从未被赋值</b>
    /// （栈残留 UB），本实现按本仓惯例清零，<b>不再</b>与「缺列」共用 0xFF。</para>
    /// </summary>
    internal static byte[] BuildRankingFrame(
        byte[] request,
        IReadOnlyList<(string Name, long Score, int Class)> rows,
        int element,
        bool queryFailed)
    {
        var frame = new byte[192];
        frame[0] = 0x38;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), frame.Length);
        frame[5] = 0xF9;
        frame[6] = 0x08;
        frame[8] = 0x77;
        if (request.Length >= 36)
        {
            Array.Copy(request, 32, frame, 12, 4);
        }

        frame[16] = (byte)(queryFailed ? 1 : 0);
        frame[17] = 32;   // 原版：记录步长 32（零/2/5 行三种数据下实测恒 0x20，且紧挨 [16] 的失败标志）
        // ⚠ 行首三字节与行内两段 0xFF **不复现**（2026-11-01 用 `77-08-five` 把 TOP 5 填满后判定）：
        //   原版槽 0..2 行首给 `F9 00 00`、槽 3..5 给 `FF FF FF`，而槽 3、4 装的是**真实数据行**
        //   （名字/分数/名次逐字节相同）仍是 FF ⇒ 它不随数据走；两处 0xFF 段的分界还互相不一致
        //   （行内 +14..18 从槽 3 起、+30..31 从槽 2 起）⇒ 是栈上缓冲残留的形态，不是写入语义。
        //   抄进实现等于把别人构建的栈垃圾固化 ⇒ 不立项；对拍端把这些位置收出窗口并登记
        //   （`Program.Cases.cs` 的 `LabyrinthPending`）。

        int rank = 1;
        long previous = 0;
        for (int i = 0; i < rows.Count && i < 5; i++)
        {
            int off = 24 + (i * 32);
            // 原版 strncpy_s 直接拷 DB 的 ANSI(GBK) 字节；net8 的 Encoding.Default 是 UTF-8，
            // 中文角色名会变宽并被截断（DS41-A1）。
            byte[] name = System.Text.Encoding.GetEncoding("GBK").GetBytes(rows[i].Name);
            Array.Copy(name, 0, frame, off, Math.Min(10, name.Length));

            System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(off + 16, 8), rows[i].Score);

            if (i > 0 && rows[i].Score != previous)
            {
                rank++;
            }
            previous = rows[i].Score;
            ushort shown = rows[i].Score < 1 ? (ushort)0 : (ushort)rank;
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(off + 24, 2), shown);

            // 原版 `v33[32*n5] = v21` 是 char 赋值：负数取低 8 位（-2 ⇒ 0xFE），不是统一 0xFF（同 A3 语义）。
            frame[off + 26] = unchecked((byte)rows[i].Class);
        }

        frame[184] = unchecked((byte)element); // 原版 (char)atoi：-2 => FE，缺列 -1 => FF（DS39-A3）
        return frame;
    }

    /// <summary>
    /// 原版 <c>sub_140053F60</c> 对 <c>T_LabyrinthLeagueState</c> 的取值方式：拿 <c>SELECT *</c> 的首行，
    /// 用 <c>stricmp</c> 逐列名扫 <c>LeagueElement</c>。扫到 ⇒ <c>atoi</c>（该列为 SQL NULL 时 ODBC 交出空串 ⇒ 0）；
    /// <b>整表扫不到该列名 ⇒ 返回 -1</b>，即原版 <c>v12</c> 停留的初值，最终进帧为 <c>0xFF</c>。
    /// </summary>
    internal static int ResolveLeagueElement(IDataRecord record)
    {
        for (int i = 0; i < record.FieldCount; i++)
        {
            if (!string.Equals(record.GetName(i), "LeagueElement", StringComparison.OrdinalIgnoreCase)) continue;
            return record.IsDBNull(i) ? 0 : Convert.ToInt32(record.GetValue(i));
        }
        return -1;
    }

    /// <summary>
    /// <c>0x77/00</c> 回帧构造器（<b>纯函数</b>）。原版 <c>sub_140053800</c> 是 **88B 定长**：
    /// <code>
    /// [0]=0x38 [1..4]=88 [5]=0xF9 [6]=sub 0 [8]=head 0x77
    /// [12..15] = 请求 [32..35]（原版 `v35 = *(_DWORD *)(a2 + 32)`）
    /// [16]     = 「本次新建了行」标志（原版 `v36`：INSERT 支置 1，读支保持 0）
    /// [24..31] = LeagueScore（i64）
    /// [32]     = FristPlay != 0（原版 `v38 = v15 != 0`）
    /// [33..73] = FloorFristPlay（41B，由 DB 的 hex 串经 <c>sub_1400621D0</c> 解码）
    /// [76..79] = LeagueType（i32）
    /// [80..83] = LeagueGroup（i32）
    /// [84..87] = 0
    /// </code>
    /// <para>⚠ 旧实现发的是一条自己造的 78B payload（`60 00` + 回显 + `[33]=01` + TOP-2 名字列表），
    /// 与原版**每个字段都不对应**。</para>
    /// </summary>
    internal static byte[] BuildQueryFrame(
        int requestEcho,
        bool created,
        long leagueScore,
        byte fristPlay,
        byte[] floorFristPlay,
        int leagueType,
        int leagueGroup)
    {
        var frame = new byte[88];
        frame[0] = 0x38;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), frame.Length);
        frame[5] = 0xF9;
        frame[6] = 0x00;
        frame[8] = 0x77;

        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(12, 4), requestEcho);
        frame[16] = (byte)(created ? 1 : 0);
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(24, 8), leagueScore);
        frame[32] = (byte)(fristPlay != 0 ? 1 : 0);
        Array.Copy(floorFristPlay, 0, frame, 33, Math.Min(41, floorFristPlay.Length));
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(76, 4), leagueType);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(80, 4), leagueGroup);
        return frame;
    }

    /// <summary>
    /// 复刻 <c>sub_140053CC0</c>：**选组** —— 组 1 若已有 ≥5 条（`LeagueType=0 AND LeagueGroup=1`）则用组 2，否则组 1。
    /// <para>原版：<c>n2 = 1</c>；若 `SELECT count(*) … LeagueType=%d AND LeagueGroup=%d`（实参 `0, 1`）
    /// 取到且 `atoi(count) >= 5` ⇒ `n2 = 2`。</para>
    /// </summary>
    private static async Task<int> CountLeagueGroupAsync(System.Data.IDbConnection conn, CancellationToken cancellationToken)
    {
        using var cmd = (OdbcCommand)conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM T_LabyrinthLeague WHERE LeagueType=0 AND LeagueGroup=1";
        object? raw = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        int count = raw is null || raw is DBNull ? 0 : Convert.ToInt32(raw);
        return count >= 5 ? 2 : 1;
    }

    /// <summary>读 NUL 结尾的定宽字符串（账号/角色名，11B，GBK —— 与原版 ANSI 字符串一致）。</summary>
    private static string ReadStr(byte[] packet, int offset, int length = 11)
    {
        if (packet.Length <= offset)
        {
            return string.Empty;
        }
        int take = Math.Min(length, packet.Length - offset);
        string raw = System.Text.Encoding.GetEncoding("GBK").GetString(packet, offset, take);
        int nul = raw.IndexOf('\0');
        return nul >= 0 ? raw[..nul] : raw;
    }

    private static void AddP(DbCommand cmd, object v, OdbcType t) =>
        cmd.Parameters.Add(new OdbcParameter("@" + Guid.NewGuid().ToString("N").Substring(0, 8), t) { Value = v });
}
