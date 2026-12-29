using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CCashShop18 (0x18 家族)。0x03/0x00/0x01 沿用既有实现；其余四个 sub 于 2026-10-24 按
/// D 轮 G4 一手伪码重写（P0-5/P0-6/P1-1）：
///
/// <list type="bullet">
/// <item><b>0x06</b>（<c>sub_140015950</c>）：**64B 纯读** —— <c>SELECT * FROM CashShopData WHERE AccountID=?</c>，
///   无行/失败 ⇒ 三币全 0（**不自动建行、不 UPDATE**）；[52..55]=WCoinC、[56..59]=WCoinP、[60..63]=GoblinPoint。</item>
/// <item><b>0x08</b>（<c>sub_140015C10</c>）：**72B 纯读**，同 06 布局后移 8B（[52..59]=req 回显、
///   [60..63]/[64..67]/[68..71]=三币）。</item>
/// <item><b>0x85</b>（<c>sub_140016EC0</c>）：**120B** —— [32]=SQL 标志(0=有行/1=无行)、
///   [40..47]/[48..55]/[56..63]=三币(i64，(longlong)(int) 符号扩展——V 轮 F6 订正)、[64..67]=req[32..35]、
///   [65]=req[36]、[72..87]=req[40..55]、[88..91]=req[56..59]、[92..100]=req[60..68]、[101..116]=req[69..84]。</item>
/// <item><b>0x10</b>（<c>sub_140015EE0</c>）：**1160B**（旘认 1112B 与 0x03 共用 ⇒ 帧尾 48B 被截）：
///   行区基址 [104]（12 行×88B）；请求带 MainItemCode 白名单（count=req[92]、列表 i32@req[96..]），
///   页号=req[84..87]（白名单命中序号/12+1）；[83]=SQL 标志、[92..99]=i64（高 32=落帧行数、
///   低 32=白名单命中数，FUN_140015EE0 local_47c——V 轮 F2 订正）。</item>
/// </list>
/// 旧实现把 06/08/85 三个 sub 塞进一条「56B + 先 UPDATE 再 INSERT」的旧支 —— 长度、方向双错
/// （原版纯读），且对 CashShopData 多做一次写。
/// </summary>
internal sealed class CCashShop18Handler : IDataHandler
{
    private readonly byte _sub;
    public byte Head => 0x18;
    public byte? SubHead => _sub;
    public string Name => "CCashShop18(0x18/" + _sub.ToString("X2") + ")";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CCashShop18Handler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _sub = sub; _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        if (packet.Length < 23) { _log.Warn($"[{Name}] too short"); return; }
        byte[] b = packet.ToArray();
        GbkInit.Ensure();
        var gbk = System.Text.Encoding.GetEncoding("GBK");
        // ★ 2026-10-24（P1-1/G3）：AccountID 是玩家文本（中文账号 GBK 高位字节被 ASCII 解成 '?' ⇒ WHERE 失配）。
        string account = gbk.GetString(b, 12, Math.Min(11, b.Length - 12)).TrimEnd('\0');
        int inventoryType = packet.Length > 36 ? b[36] : 0;

        // 0x18/0x00 货币查询 — 2026-09-07 依 IDA sub_140013D90 重写 + golden 实证(probe01/cash01/自动建行):
        // 请求: AccountID[12..](C 串)。回包定长 64B:
        //   [6]=0x00回显 [10..11]=GS回显 [12..31]=req回显 [32]=标志(0=OK含自动建行,1=SELECT+INSERT都失败)
        //   [33..39]=原版栈垃圾(掩码) [40..47]=WCoinC(i64) [48..55]=WCoinP(i64) [56..63]=GoblinPoint(i64)
        // 逻辑: 无行→INSERT(AccountID,0,0,0)回0; 有行→负值→AntiHack置0并UPDATE回写。
        if (_sub == 0x00)
        {
            byte[] b0 = packet.ToArray();
            if (b0.Length < 23) { _log.Warn($"[{Name}] 00 too short"); return; }
            string acct0 = gbk.GetString(b0, 12, Math.Min(11, b0.Length - 12)).TrimEnd('\0');
            int wc = 0, wp = 0, gp = 0;
            bool ok0 = true, corrupted = false;
            try
            {
                using var conn0 = _db.Create();
                bool hasRow;
                using (var cmd0 = (OdbcCommand)conn0.CreateCommand())
                {
                    cmd0.CommandText = "SELECT WCoinC, WCoinP, GoblinPoint FROM CashShopData WHERE AccountID=?";
                    AddP(cmd0, acct0, OdbcType.VarChar);
                    using var r0 = await cmd0.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    hasRow = await r0.ReadAsync(cancellationToken).ConfigureAwait(false);
                    if (hasRow)
                    {
                        wc = r0.IsDBNull(0) ? -1 : Convert.ToInt32(r0[0]);
                        wp = r0.IsDBNull(1) ? -1 : Convert.ToInt32(r0[1]);
                        gp = r0.IsDBNull(2) ? -1 : Convert.ToInt32(r0[2]);
                    }
                }
                if (!hasRow)
                {
                    using var ins = (OdbcCommand)conn0.CreateCommand();
                    ins.CommandText = "INSERT INTO CashShopData (AccountID,WCoinC,WCoinP,GoblinPoint) VALUES (?,0,0,0)";
                    AddP(ins, acct0, OdbcType.VarChar);
                    await ins.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    if (wc < 0) { wc = 0; corrupted = true; }
                    if (wp < 0) { wp = 0; corrupted = true; }
                    if (gp < 0) { gp = 0; corrupted = true; }
                    if (corrupted)
                    {
                        using var upd = (OdbcCommand)conn0.CreateCommand();
                        upd.CommandText = "UPDATE CashShopData SET WCoinC=?,WCoinP=?,GoblinPoint=? WHERE AccountID=?";
                        AddP(upd, wc, OdbcType.Int);
                        AddP(upd, wp, OdbcType.Int);
                        AddP(upd, gp, OdbcType.Int);
                        AddP(upd, acct0, OdbcType.VarChar);
                        await upd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                        _log.Warn($"[{Name}] AntiHack corrupted points reset Account={acct0}");
                    }
                }
            }
            catch (Exception ex)
            {
                ok0 = false;
                _log.Warn($"[{Name}] db error: {ex.Message}");
            }
            const int Len00 = 64;
            var resp00 = new byte[Len00];
            resp00[0] = 0x38;
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp00.AsSpan(1, 4), Len00);
            resp00[5] = 0xF9; resp00[6] = 0x00; resp00[8] = 0x18;
            CopyEcho(b0, resp00, 10, 22);
            CopyEcho(b0, resp00, 24, 31);
            resp00[32] = ok0 ? (byte)0 : (byte)1;
            System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(resp00.AsSpan(40, 8), wc);
            System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(resp00.AsSpan(48, 8), wp);
            System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(resp00.AsSpan(56, 8), gp);
            await connection.SendFrameAsDevsAsync(resp00, 0x18, _sub, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] currency00 Account={acct0} WCoinC={wc} WCoinP={wp} GoblinPoint={gp}");
            return;
        }

        // 0x18/0x01 商城页信息 — 2026-09-07 依 IDA sub_140014180 重写；2026-11-04 起有真库对拍例 `18-01-row`/`18-01-norow`。
        // 请求: AccountID[12..](C串) + 回显区 req[32..52]。
        // 回包定长 96B: [10..22]/[24..31]=req回显 [32]=标志(0=两查询OK,1=CashShopData无行/SQL失败——**无行不自动建**)
        //   [36..39]=req[32..35] [40..43]=req[36..39] [44..47]=req[40..43] [48..49]=req[44..45]
        //   [52..55]=req[48..51] [56]=req[52] [64..71]=WCoinC(i64) [72..79]=WCoinP(i64) [80..87]=GoblinPoint(i64)
        //   [88..91]=CashShopInventory count(InventoryType=83)。
        //   未写位（归零 + 对拍不收）：[23] [33..35] [50..51] [57..63] [92..95]；失败支连 [64..91] 也不写。
        if (_sub == 0x01)
        {
            byte[] b1 = packet.ToArray();
            if (b1.Length < 53) { _log.Warn($"[{Name}] 01 too short {b1.Length}"); return; }
            string acct1 = gbk.GetString(b1, 12, Math.Min(11, b1.Length - 12)).TrimEnd('\0');
            int wc = 0, wp = 0, gp = 0, cnt = 0;
            bool ok1 = true;
            try
            {
                using var conn1 = _db.Create();
                bool hasRow;
                using (var c1 = (OdbcCommand)conn1.CreateCommand())
                {
                    c1.CommandText = "SELECT WCoinC, WCoinP, GoblinPoint FROM CashShopData WHERE AccountID=?";
                    AddP(c1, acct1, OdbcType.VarChar);
                    using var r1 = await c1.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    hasRow = await r1.ReadAsync(cancellationToken).ConfigureAwait(false);
                    if (hasRow)
                    {
                        wc = r1.IsDBNull(0) ? 0 : Convert.ToInt32(r1[0]);
                        wp = r1.IsDBNull(1) ? 0 : Convert.ToInt32(r1[1]);
                        gp = r1.IsDBNull(2) ? 0 : Convert.ToInt32(r1[2]);
                    }
                }
                if (!hasRow)
                {
                    ok1 = false; // 原版: 无行不自动建, flag=1, 数值为栈垃圾(掩码)
                }
                else
                {
                    using var c2 = (OdbcCommand)conn1.CreateCommand();
                    c2.CommandText = "SELECT count(*) FROM CashShopInventory WHERE AccountID=? AND InventoryType=83";
                    AddP(c2, acct1, OdbcType.VarChar);
                    var o = await c2.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                    cnt = o is null ? 0 : Convert.ToInt32(o);
                }
            }
            catch (Exception ex)
            {
                ok1 = false;
                _log.Warn($"[{Name}] db error: {ex.Message}");
            }
            const int Len01 = 96;
            var resp01 = new byte[Len01];
            resp01[0] = 0x38;
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp01.AsSpan(1, 4), Len01);
            resp01[5] = 0xF9; resp01[6] = 0x01; resp01[8] = 0x18;
            CopyEcho(b1, resp01, 10, 22);
            CopyEcho(b1, resp01, 24, 31);
            resp01[32] = ok1 ? (byte)0 : (byte)1;
            CopyEcho(b1, resp01, 32, 35, 36);
            CopyEcho(b1, resp01, 36, 39, 40);
            CopyEcho(b1, resp01, 40, 43, 44);
            CopyEcho(b1, resp01, 44, 45, 48);
            CopyEcho(b1, resp01, 48, 51, 52);
            if (b1.Length >= 53) resp01[56] = b1[52];
            // [23] [33..35] [50..51] [57..63] [92..95] 保持 0：伪码 FUN_140014180 里这些位**一字节不写**
            // （相邻栈槽之间的对齐填充）。旧实现按两张金样把 [33..35]/[60..63] 硬写成 0xFF，属「采样当契约」；
            // 2026-11-04 的 `18-01-row`/`18-01-norow` 真库对拍实测：同一批填充位原版给 FF，而 [92..95] 给 00、
            // 失败支 [64..71] 给 FF 而 [72..79] 给 00 ⇒ 取值随进程前序流量走 ⇒ 一律归零 + 出窗（总账 §三/§3.1 D-10）。
            System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(resp01.AsSpan(64, 8), wc);
            System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(resp01.AsSpan(72, 8), wp);
            System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(resp01.AsSpan(80, 8), gp);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp01.AsSpan(88, 4), cnt);
            await connection.SendFrameAsDevsAsync(resp01, 0x18, _sub, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] page01 Account={acct1} WCoinC={wc} WCoinP={wp} GoblinPoint={gp} InvCount={cnt}");
            return;
        }

        // ★ 2026-10-24（P0-5）：0x06/0x08 —— 纯读货币帧（64B/72B）。无行/失败 ⇒ 三币 0，不建行、不 UPDATE。
        if (_sub == 0x06 || _sub == 0x08)
        {
            int len = _sub == 0x06 ? 64 : 72;
            int wc = 0, wp = 0, gp = 0;
            try
            {
                using var conn = _db.Create();
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "SELECT WCoinC, WCoinP, GoblinPoint FROM CashShopData WHERE AccountID=?";
                AddP(cmd, account, OdbcType.VarChar);
                using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    wc = reader.IsDBNull(0) ? 0 : Convert.ToInt32(reader[0]);
                    wp = reader.IsDBNull(1) ? 0 : Convert.ToInt32(reader[1]);
                    gp = reader.IsDBNull(2) ? 0 : Convert.ToInt32(reader[2]);
                }
            }
            catch (Exception ex)
            {
                _log.Warn($"[{Name}] db error: {ex.Message}");
            }

            var resp = new byte[len];
            resp[0] = 0x38;
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), len);
            resp[5] = 0xF9; resp[6] = _sub; resp[8] = 0x18;
            CopyEcho(b, resp, 10, 22);
            CopyEcho(b, resp, 24, len - 1);
            // 06：[52..55]/[56..59]/[60..63]；08：回显区多 8B，[60..63]/[64..67]/[68..71]。
            int coinBase = _sub == 0x06 ? 52 : 60;
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(coinBase, 4), wc);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(coinBase + 4, 4), wp);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(coinBase + 8, 4), gp);
            await connection.SendFrameAsDevsAsync(resp, 0x18, _sub, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] currency{_sub:X2} Account={account} WCoinC={wc} WCoinP={wp} GoblinPoint={gp} ({len}B)");
            return;
        }

        // ★ 2026-10-24（P0-5）：0x85 —— 120B 货币+回显混合帧。
        if (_sub == 0x85)
        {
            int wc = 0, wp = 0, gp = 0;
            bool hasRow = true;
            try
            {
                using var conn = _db.Create();
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "SELECT WCoinC, WCoinP, GoblinPoint FROM CashShopData WHERE AccountID=?";
                AddP(cmd, account, OdbcType.VarChar);
                using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    wc = reader.IsDBNull(0) ? 0 : Convert.ToInt32(reader[0]);
                    wp = reader.IsDBNull(1) ? 0 : Convert.ToInt32(reader[1]);
                    gp = reader.IsDBNull(2) ? 0 : Convert.ToInt32(reader[2]);
                }
                else
                {
                    hasRow = false;
                }
            }
            catch (Exception ex)
            {
                hasRow = false;
                _log.Warn($"[{Name}] db error: {ex.Message}");
            }

            const int len85 = 120;
            var resp = new byte[len85];
            resp[0] = 0x38;
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), len85);
            resp[5] = 0xF9; resp[6] = 0x85; resp[8] = 0x18;
            resp[32] = hasRow ? (byte)0 : (byte)1;   // 原版 v26：0=有行 / 1=无行或失败
            WriteEcho85(b, resp);
            // ★ 2026-10-24（V 轮 F6/P2 微）：原版三币以 (longlong)(int)value 存 i64——
            //   FUN_140016EC0 :16547/:16565/:16580 local_70/68/60 = (longlong)列值(int)，负值高位 0xFF。
            //   旧实现 i32 零扩展，负币值时 [44..47]/[52..55]/[60..63] 恒 0 与原版不符（C# int→long 强转符号扩展同式）。
            System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(resp.AsSpan(40, 8), (long)wc);
            System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(resp.AsSpan(48, 8), (long)wp);
            System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(resp.AsSpan(56, 8), (long)gp);
            await connection.SendFrameAsDevsAsync(resp, 0x18, _sub, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] currency85 Account={account} WCoinC={wc} WCoinP={wp} GoblinPoint={gp} (120B)");
            return;
        }

        // 0x18/0x03 CashShopInventory 分页列表 — 2026-09-07 依 IDA sub_1400149C0 重写 + golden 实证:
        // 请求: Account[12..](C串) 页号[32..35](u32,12行/页) InventoryType[36](u8)
        // 回包定长 1112B: [6]=sub回显 [10..11]=GS回显 [12..31]=req回显 [32]=SQL标志(0=OK,1=失败)
        //   [36..39]=页号回显 [40]=InventoryType [44..47]=已遍历行数 [48..51]=写入行数 [56..]=行×88B
        if (_sub == 0x03)
        {
            await HandleInventoryPageAsync(b, account, connection, cancellationToken).ConfigureAwait(false);
            return;
        }

        // ★ 2026-10-24（P0-6）：0x18/0x10 —— 1160B 白名单分页（sub_140015EE0）。
        if (_sub == 0x10)
        {
            await HandleInventoryWhitelistPageAsync(b, account, connection, cancellationToken).ConfigureAwait(false);
            return;
        }

        _log.Warn($"[{Name}] unhandled sub=0x{_sub:X2}");
    }

    /// <summary>0x18/0x03：普通分页（行区 [56..]，12 行/页，无白名单）。</summary>
    private async Task HandleInventoryPageAsync(byte[] b, string account, ServerConnection connection, CancellationToken cancellationToken)
    {
        if (b.Length < 37) { _log.Warn($"[{Name}] too short for 03"); return; }
        int page = BitConverter.ToInt32(b, 32);
        int inventoryType = b[36];

        var rows = new List<byte[]>();
        bool ok = true;
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT BaseItemCode, MainItemCode, PackageMainIndex, ProductBaseIndex, ProductMainIndex, CoinValue, ProductType, GiftName, GiftText " +
                              "FROM CashShopInventory WHERE AccountID=? AND InventoryType=?";
            AddP(cmd, account, OdbcType.VarChar);
            AddP(cmd, inventoryType, OdbcType.Int);
            using (var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    rows.Add(await BuildInventoryRowAsync(reader, cancellationToken).ConfigureAwait(false));
                }
            }
        }
        catch (Exception ex)
        {
            ok = false;
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        const int FrameLen = 1112;
        var resp = new byte[FrameLen];
        resp[0] = 0x38;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), FrameLen);
        resp[5] = 0xF9; resp[6] = 0x03; resp[8] = 0x18;
        CopyEcho(b, resp, 10, 22);
        CopyEcho(b, resp, 24, 31);
        resp[32] = ok ? (byte)0 : (byte)1;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(36, 4), page);
        resp[40] = (byte)inventoryType;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(44, 4), rows.Count); // 已遍历行数
        int written = 0, off = 56;
        for (int i = 0; i < rows.Count && off + 88 <= FrameLen; i++)
        {
            if ((i / 12) + 1 != page) continue;
            Array.Copy(rows[i], 0, resp, off, 88);
            off += 88; written++;
        }
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(48, 4), written);
        await connection.SendFrameAsDevsAsync(resp, 0x18, 0x03, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] Account={account} InvType={inventoryType} page={page} fetched={rows.Count} written={written}");
    }

    /// <summary>
    /// 0x18/0x10（<c>sub_140015EE0</c>）：1160B 白名单分页。
    /// 请求：白名单 count=req[92]（i32）、列表 req[96..96+4*count]（MainItemCode i32）、
    /// 页号=req[84..87]、InventoryType=req[88]。
    /// 帧：[10..22]=req 回显、[24..82]=req 回显、[83]=SQL 标志、[84..87]=req 回显、[88]=InventoryType、
    /// [92..99]=i64（高 32=落帧行数、低 32=白名单命中数；V 轮 F2 订正）、行区 [104..1159]（12 行×88B；页号=命中序号/12+1）。
    /// </summary>
    private async Task HandleInventoryWhitelistPageAsync(byte[] b, string account, ServerConnection connection, CancellationToken cancellationToken)
    {
        // ★ D-07（2026-11-03 动态实测改判）：对打包原版直发 93B 帧 ⇒ 原版照回 1160B 且进程存活，
        //   既不是吞帧也不是拒绝。旧实现在此 return ⇒ 该请求永不回帧，行为与原版分叉，故改为
        //   "字段按存在的字节取、缺的按 0 夹取"后照常发帧（收紧守卫到 <96 仍是不回帧，不采纳）。
        if (b.Length < 96)
            _log.Warn($"[{Name}] short frame for 10 ({b.Length} < 96), clamp fields and reply 1160B");
        int page = ReadInt32Clamped(b, 84);
        int inventoryType = b.Length > 88 ? b[88] : 0;
        int listCount = ReadInt32Clamped(b, 92);
        var whitelist = new HashSet<int>();
        for (int i = 0; i < listCount && 96 + 4 * (i + 1) <= b.Length; i++)
        {
            whitelist.Add(BitConverter.ToInt32(b, 96 + 4 * i));
        }

        var matched = new List<byte[]>();
        bool ok = true;
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT BaseItemCode, MainItemCode, PackageMainIndex, ProductBaseIndex, ProductMainIndex, CoinValue, ProductType, GiftName, GiftText " +
                              "FROM CashShopInventory WHERE AccountID=? AND InventoryType=?";
            AddP(cmd, account, OdbcType.VarChar);
            AddP(cmd, inventoryType, OdbcType.Int);
            using (var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    // 先按 MainItemCode 查白名单（原版先建 map 再逐行查）。
                    int mainItemCode = reader.IsDBNull(1) ? -1 : Convert.ToInt32(reader[1]);
                    if (!whitelist.Contains(mainItemCode))
                    {
                        continue;
                    }
                    matched.Add(await BuildInventoryRowAsync(reader, cancellationToken).ConfigureAwait(false));
                }
            }
        }
        catch (Exception ex)
        {
            ok = false;
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        const int FrameLen = 1160;
        var resp = new byte[FrameLen];
        resp[0] = 0x38;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), FrameLen);
        resp[5] = 0xF9; resp[6] = 0x10; resp[8] = 0x18;
        // 头部回显：[10..22]、[24..82]（v62/v63..v66：req[10..82] 连续段）、[84..87]、[88]。
        if (b.Length >= 83) Array.Copy(b, 10, resp, 10, Math.Min(73, b.Length - 10));
        resp[83] = ok ? (byte)0 : (byte)1;
        if (b.Length >= 88) Array.Copy(b, 84, resp, 84, 4);
        resp[88] = (byte)inventoryType;
        int written = 0, off = 104;
        for (int i = 0; i < matched.Count && off + 88 <= FrameLen; i++)
        {
            if ((i / 12) + 1 != page) continue;
            Array.Copy(matched[i], 0, resp, off, 88);
            off += 88; written++;
        }
        // ★ 2026-10-24（V 轮 F2/P2）：[92..99] i64 =（实际落帧行数 << 32）| 白名单命中数——
        //   原版 local_47c（FUN_140015EE0）低 32 位每命中一行 +1（:15992-15993）、高 32 位仅在
        //   行真正落帧处 +1（LAB_1400165B4 :16160-16161），整 64 位落帧头 +0x5c。旧实现只写命中数，高位恒 0。
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(resp.AsSpan(92, 8),
            ((long)written << 32) | (uint)matched.Count);
        await connection.SendFrameAsDevsAsync(resp, 0x18, 0x10, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] wlPage Account={account} InvType={inventoryType} page={page} " +
                  $"whitelist={whitelist.Count} matched={matched.Count} written={written} (1160B)");
    }

    /// <summary>
    /// 行 88B（0x03 与 0x10 同构）：[+0]=BaseItemCode、[+4]=MainItemCode、[+8]=PackageMainIndex、
    /// [+12]=ProductBaseIndex、[+16]=ProductMainIndex、[+24..31]=CoinValue(double)、[+32]=ProductType、
    /// [+33..42]=GiftName(10B)、[+44..83]=GiftText(40B)。
    /// ★ GiftName/GiftText 按 GBK 编码落帧（P1-1：原版 strncpy 原始字节，中文文案不得 '?' 化）。
    /// </summary>
    private static Task<byte[]> BuildInventoryRowAsync(System.Data.Common.DbDataReader reader, CancellationToken ct)
    {
        var row = new byte[88];
        for (int i = 0; i < 5; i++)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(row.AsSpan(i * 4, 4),
                reader.IsDBNull(i) ? -1 : Convert.ToInt32(reader[i]));
        }
        float coin = reader.IsDBNull(5) ? -1f : Convert.ToSingle(reader[5]);
        System.Buffers.Binary.BinaryPrimitives.WriteDoubleLittleEndian(row.AsSpan(24, 8), coin);
        row[32] = reader.IsDBNull(6) ? (byte)0xFF : Convert.ToByte(reader[6]);
        GbkInit.Ensure();
        if (!reader.IsDBNull(7))
        {
            byte[] gn = System.Text.Encoding.GetEncoding("GBK").GetBytes(reader[7].ToString() ?? "");
            Array.Copy(gn, 0, row, 33, Math.Min(10, gn.Length));
        }
        if (!reader.IsDBNull(8))
        {
            byte[] gt = System.Text.Encoding.GetEncoding("GBK").GetBytes(reader[8].ToString() ?? "");
            Array.Copy(gt, 0, row, 44, Math.Min(39, gt.Length));
        }
        return Task.FromResult(row);
    }

    /// <summary>
    /// 0x18/0x85 帧的<b>请求回显区</b>（纯函数，供台架断言）—— 原版 <c>sub_140016EC0</c> 栈布局反推：
    /// <code>
    /// [10..11]   = req[10..11]   v24 @[rsp+2Ah]
    /// [12..19]   = req[12..19]   *(_QWORD*)v25  @[rsp+2Ch]
    /// [19..22]   = req[19..22]   *(DWORD*)((char*)&amp;v25[1]+3)
    /// [24..31]   = req[24..31]   *(_QWORD*)&amp;v25[3]
    /// [32]       = SQL 标志（调用方写）
    /// [64..67]   = req[32..35]   v30 @[rsp+60h]
    /// [68]       = req[36]       v31 @[rsp+64h]   ← **不是 [65]**
    /// [72..87]   = req[40..55]   v32 @[rsp+68h]
    /// [88..91]   = req[56..59]   v33 @[rsp+78h]
    /// [92..100]  = req[60..68]   v34[0] 的低 9B（v34 @[rsp+7Ch]）
    /// [101..116] = req[69..84]   *(_OWORD*)((char*)v34+9)
    /// </code>
    /// 三币字段由调用方另写（[40..47]/[48..55]/[56..63]）。
    /// </summary>
    internal static void WriteEcho85(byte[] b, byte[] resp)
    {
        CopyEcho(b, resp, 10, 22);
        CopyEcho(b, resp, 24, 31);
        if (b.Length >= 36) Array.Copy(b, 32, resp, 64, 4);
        if (b.Length >= 37) resp[68] = b[36];
        if (b.Length >= 56) Array.Copy(b, 40, resp, 72, 16);
        if (b.Length >= 60) Array.Copy(b, 56, resp, 88, 4);
        if (b.Length >= 69) Array.Copy(b, 60, resp, 92, 9);
        if (b.Length >= 85) Array.Copy(b, 69, resp, 101, 16);
    }

    private static void CopyEcho(byte[] req, byte[] resp, int start, int endInclusive)
    {
        int len = endInclusive - start + 1;
        if (req.Length >= endInclusive + 1)
            Array.Copy(req, start, resp, start, len);
    }
    /// <summary>回包[dstStart..] = 请求[srcStart..srcEnd]（跨偏移回显）。</summary>
    private static void CopyEcho(byte[] req, byte[] resp, int srcStart, int srcEnd, int dstStart)
    {
        int len = srcEnd - srcStart + 1;
        if (req.Length >= srcEnd + 1)
            Array.Copy(req, srcStart, resp, dstStart, len);
    }

    /// <summary>D-07：短帧取 i32 —— 只按帧内实际存在的字节组装，缺的补 0（不抛越界）。</summary>
    internal static int ReadInt32Clamped(byte[] b, int off)
    {
        int v = 0;
        for (int i = 0; i < 4 && off + i < b.Length; i++)
            v |= b[off + i] << (8 * i);
        return v;
    }

    private static void AddP(OdbcCommand cmd, object v, OdbcType t) =>
        cmd.Parameters.Add(new OdbcParameter("@" + Guid.NewGuid().ToString("N").Substring(0, 8), t) { Value = v });
}
