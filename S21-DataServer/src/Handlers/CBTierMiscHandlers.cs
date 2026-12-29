using System.Buffers.Binary;
using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// B 档第一家族批·手工件合集（实装 2026-09-14）。每类单 sub、语义各异，不适合声明式层。
/// 全部照分发器 case 体逐字实装；head/sub 用字面量属性（gap_reconcile 直读）。
/// </summary>

/// <summary>0x0F/02 → sub_1400296E0 内联：UPDATE Character SET CtlCode（按 req[28] 置 1/0），
/// 成功→回包 [29]=1。回包 32B：[6]=0x02 [8]=0x0F [10..20]=req 回显 [24..27]=req[24..27]
/// [28..29]=(u16)req[28]（成功时 [29]=1）。</summary>
internal sealed class CCharCtlCodeHandler : IDataHandler
{
    public byte Head => 0x0F;
    public byte? SubHead => 0x02;
    public string Name => "CCharCtlCode(0x0F/02)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CCharCtlCodeHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 29) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }
        GbkInit.Ensure();

        string name = CharacterCore.ReadStr(req, 10, 11);
        byte mode = req[28];                    // 0 → CtlCode=1（封），1 → CtlCode=0（解）
        bool applied = false;
        if (mode is 0 or 1)
        {
            try
            {
                using var conn = _db.Create();
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "UPDATE Character SET CtlCode = ? WHERE Name = ?";
                cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.Int) { Value = mode == 0 ? 1 : 0 });
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                applied = true;                 // 原版查 DS_SQLExec 返回值（成功=1）
            }
            catch (Exception ex) { _log.Warn($"[{Name}] db error: {ex.Message}"); }
        }

        var resp = new byte[32];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), 32);
        resp[5] = 0xF9;
        resp[6] = 0x02;                         // 983042=0x0F0002
        resp[8] = 0x0F;
        Buffer.BlockCopy(req, 10, resp, 10, 11);   // [10..20]
        Buffer.BlockCopy(req, 24, resp, 24, 4);    // [24..27]
        resp[28] = mode;
        if (applied) resp[29] = 1;                 // 原版 _8_[29]=1
        await connection.SendFrameAsDevsAsync(resp, 0x0F, 0x02, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] Name={name} mode={mode} applied={applied}");
    }
}

/// <summary>0x0F/06 → SELECT * FROM character WHERE Name='%s'（str@12）→ ThirdQuest。
/// 回包 16B：[6..9]=0x00FD0031（回包头是 0xFD/0x31，同 0x0F/08→0xFD/0x33 的换头模式）
/// [10..11]=req 回显 [12..15]=ThirdQuest（缺列→-1，无行→0）。</summary>
internal sealed class CThirdQuestHandler : IDataHandler
{
    public byte Head => 0x0F;
    public byte? SubHead => 0x06;
    public string Name => "CThirdQuest(0x0F/06)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CThirdQuestHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 23) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }
        GbkInit.Ensure();

        string name = CharacterCore.ReadStr(req, 12, 11);
        int thirdQuest = 0;
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT ThirdQuest FROM Character WHERE Name=?";
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
            using var r = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await r.ReadAsync(cancellationToken).ConfigureAwait(false))
                thirdQuest = QueryManagerCodec.ColumnAsInt(r, "ThirdQuest");
            // 无行 → 0（原版 LABEL_119 前 _8_[12]=0）
        }
        catch (Exception ex) { _log.Warn($"[{Name}] db error: {ex.Message}"); }

        var resp = new byte[16];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), 16);
        resp[5] = 0xF9;
        Buffer.BlockCopy(req, 10, resp, 10, 2);
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(12, 4), thirdQuest);
        // 回包头 0xFD/0x31（换头回包）：SendFrameAsDevsAsync 发送前重写 [6]/[8]
        await connection.SendFrameAsDevsAsync(resp, 0xFD, 0x31, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] Name={name} ThirdQuest={thirdQuest}");
    }
}

/// <summary>0x12/30 → 循环 27 次（**5B 步长 @36**，2026-10-24 修 F1 P2-5：原版 `i + (v3+4i) + 36`
/// = 36+5i；旧实现 4B 步进且首空槽 break —— 槽位错读 + 遇空槽丢后面全部）：
/// 槽内 5 字节全 0xFF → **continue 跳过不中断**；否则 INSERT INTO MuRummyCard
/// (Name,Color,Number,Slot,Status,Sequence)（Name=str@21；Color@36+5i、Number@37、Slot@38、
/// Sequence@39、Status@40）。不回包。</summary>
internal sealed class CMuRummyCardLoadHandler : IDataHandler
{
    public byte Head => 0x12;
    public byte? SubHead => 0x30;
    public string Name => "CMuRummyCardLoad(0x12/30)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CMuRummyCardLoadHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 36 + 5 * 0x1B) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }
        GbkInit.Ensure();

        string name = CharacterCore.ReadStr(req, 21, 11);
        try
        {
            using var conn = _db.Create();
            int n = 0;
            for (int i = 0; i < 0x1B; i++)
            {
                int o = 36 + 5 * i;                    // 原版有效步长 5B（v89=v3+4i, 取址再 +i）
                if (req[o] == 0xFF && req[o + 1] == 0xFF && req[o + 2] == 0xFF
                    && req[o + 3] == 0xFF && req[o + 4] == 0xFF)
                {
                    continue;                          // 全 FF = 空槽：跳过继续（原版不 break）
                }
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "INSERT INTO MuRummyCard (Name,Color,Number,Slot,Status,Sequence) VALUES (?,?,?,?,?,?)";
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
                cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.TinyInt) { Value = req[o] });       // Color   @36+5i
                cmd.Parameters.Add(new OdbcParameter("@num", OdbcType.TinyInt) { Value = req[o + 1] }); // Number  @37+5i
                cmd.Parameters.Add(new OdbcParameter("@sl", OdbcType.TinyInt) { Value = req[o + 2] });  // Slot    @38+5i
                cmd.Parameters.Add(new OdbcParameter("@st", OdbcType.TinyInt) { Value = req[o + 4] });  // Status  @40+5i
                cmd.Parameters.Add(new OdbcParameter("@sq", OdbcType.TinyInt) { Value = req[o + 3] });  // Sequence@39+5i
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                n++;
            }
            _log.Info($"[{Name}] Name={name} cards={n}");
        }
        catch (Exception ex) { _log.Warn($"[{Name}] db error: {ex.Message}"); }
    }
}

/// <summary>0x18/32 → INSERT INTO CashShopInventory（MainItemCode 恒 0）：
/// Account=req[23]≠0 ? str@23 : str@12（条件选择）、InventoryType=u8@34、PackageMainIndex=i32@36、
/// ProductBaseIndex=i32@40、ProductMainIndex=i32@44、CoinValue=f64@48、ProductType=u8@56、
/// GiftName=char(11)@57、GiftText=char(40)@68（SQLBindParameter SQL_C_CHAR→SQL_CHAR）。不回包。</summary>
internal sealed class CCashShopInvInsertHandler : IDataHandler
{
    public byte Head => 0x18;
    public byte? SubHead => 0x32;
    public string Name => "CCashShopInvInsert(0x18/32)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CCashShopInvInsertHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 108) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }
        GbkInit.Ensure();

        int acctOff = req[23] != 0 ? 23 : 12;    // 原版 v119 条件选择
        string account = CharacterCore.ReadStr(req, acctOff, 11);
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "INSERT INTO CashShopInventory (MainItemCode,AccountID,InventoryType,PackageMainIndex,ProductBaseIndex,ProductMainIndex,CoinValue,ProductType,GiftName,GiftText) VALUES (0,?,?,?,?,?,?,?,?,?)";
            cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
            cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.TinyInt) { Value = req[34] });
            cmd.Parameters.Add(new OdbcParameter("@p1", OdbcType.Int) { Value = BitConverter.ToInt32(req, 36) });
            cmd.Parameters.Add(new OdbcParameter("@p2", OdbcType.Int) { Value = BitConverter.ToInt32(req, 40) });
            cmd.Parameters.Add(new OdbcParameter("@p3", OdbcType.Int) { Value = BitConverter.ToInt32(req, 44) });
            cmd.Parameters.Add(new OdbcParameter("@v", OdbcType.Double) { Value = BitConverter.ToDouble(req, 48) });
            cmd.Parameters.Add(new OdbcParameter("@pt", OdbcType.TinyInt) { Value = req[56] });
            cmd.Parameters.Add(new OdbcParameter("@gn", OdbcType.Char, 11) { Value = CharacterCore.ReadStr(req, 57, 11) });
            cmd.Parameters.Add(new OdbcParameter("@gt", OdbcType.Char, 40) { Value = CharacterCore.ReadStr(req, 68, 40) });
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] Account={account}");
        }
        catch (Exception ex) { _log.Warn($"[{Name}] db error: {ex.Message}"); }
    }
}

/// <summary>0x18/34 → 循环 count=req[23]（8B 步长 @24）：probe CashShopPeriodicItem
/// → 无行 INSERT(serial,time) / 有行 UPDATE Time。不回包。
/// ★ A/B 已证（2026-11-01 `18-34-mixed`/`18-34-none`，零回帧 + DB 终态）：三条一发的例里第 1 条库里已有
/// ⇒ 走 UPDATE、第 2/3 条没有 ⇒ 走 INSERT，两侧终态三行逐字段相同（8B 步长同时被钉住：步长错会把 time
/// 当 serial 写）；count=0 时两侧都一条不动。两张表在发行备份里**都存在**（tableBefore 实测 1）⇒ 原厂 schema。
/// 同构的 <c>CMuunPeriodItemHandler</c>（0x27/02 → MuunPeriodItem）另有一支对拍。</summary>
internal sealed class CCashShopPeriodicItemHandler : IDataHandler
{
    public byte Head => 0x18;
    public byte? SubHead => 0x34;
    public string Name => "CCashShopPeriodicItem(0x18/34)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CCashShopPeriodicItemHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 24) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }

        int count = req[23];
        try
        {
            using var conn = (DbConnection)_db.Create();
            for (int i = 0; i < count; i++)
            {
                int off = 24 + 8 * i;
                if (off + 8 > req.Length) break;
                int serial = BitConverter.ToInt32(req, off);
                int time = BitConverter.ToInt32(req, off + 4);
                // 原版逐条忽略 sub_140061E40 返回值并继续；异常收敛到条目级，
                // 避免单条坏行中断其余条目的落库（旧实现整轮中断）。
                try
                {
                    bool exists;
                    using (var chk = (DbCommand)conn.CreateCommand())
                    {
                        chk.CommandText = "SELECT ItemSerial FROM CashShopPeriodicItem WHERE ItemSerial=?";
                        chk.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = serial });
                        using var r = (DbDataReader)await chk.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                        exists = await r.ReadAsync(cancellationToken).ConfigureAwait(false);
                    }
                    using var cmd = (DbCommand)conn.CreateCommand();
                    if (exists)
                    {
                        cmd.CommandText = "UPDATE CashShopPeriodicItem SET Time=? WHERE ItemSerial=?";
                        cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.Int) { Value = time });
                        cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = serial });
                    }
                    else
                    {
                        cmd.CommandText = "INSERT INTO CashShopPeriodicItem (ItemSerial,Time) VALUES (?,?)";
                        cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = serial });
                        cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.Int) { Value = time });
                    }
                    await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _log.Warn($"[{Name}] item {i} serial={serial} error: {ex.Message}");
                }
            }
            _log.Info($"[{Name}] {count} periodic item(s)");
        }
        catch (Exception ex) { _log.Warn($"[{Name}] db error: {ex.Message}"); }
    }
}

/// <summary>0x27/02 → 循环 count=req[23]（8B 步长 @24）：probe MuunPeriodItem
/// → 无行 INSERT(serial,time) / 有行 UPDATE Time。不回包。
/// ★ A/B 已证（2026-11-01 `27-02-mixed`/`27-02-none`）：与 <c>CCashShopPeriodicItemHandler</c> 同构，
/// 列名 <c>ItemSerial</c>/<c>Time</c> 实测可用（<c>Time</c> 可空 ⇒ 终态读取用 ISNULL 归 -1），
/// `MuunPeriodItem` 在发行备份里同样存在（tableBefore 实测 1）；三个 serial 发完各剩一行。</summary>
internal sealed class CMuunPeriodItemHandler : IDataHandler
{
    public byte Head => 0x27;
    public byte? SubHead => 0x02;
    public string Name => "CMuunPeriodItem(0x27/02)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CMuunPeriodItemHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 24) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }

        int count = req[23];
        try
        {
            using var conn = (DbConnection)_db.Create();
            for (int i = 0; i < count; i++)
            {
                int off = 24 + 8 * i;
                if (off + 8 > req.Length) break;
                int serial = BitConverter.ToInt32(req, off);
                int time = BitConverter.ToInt32(req, off + 4);
                try
                {
                    bool exists;
                    using (var chk = (DbCommand)conn.CreateCommand())
                    {
                        chk.CommandText = "SELECT ItemSerial FROM MuunPeriodItem WHERE ItemSerial=?";
                        chk.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = serial });
                        using var r = (DbDataReader)await chk.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                        exists = await r.ReadAsync(cancellationToken).ConfigureAwait(false);
                    }
                    using var cmd = (DbCommand)conn.CreateCommand();
                    if (exists)
                    {
                        cmd.CommandText = "UPDATE MuunPeriodItem SET Time=? WHERE ItemSerial=?";
                        cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.Int) { Value = time });
                        cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = serial });
                    }
                    else
                    {
                        cmd.CommandText = "INSERT INTO MuunPeriodItem (ItemSerial,Time) VALUES (?,?)";
                        cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = serial });
                        cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.Int) { Value = time });
                    }
                    await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _log.Warn($"[{Name}] item {i} serial={serial} error: {ex.Message}");
                }
            }
            _log.Info($"[{Name}] {count} muun periodic item(s)");
        }
        catch (Exception ex) { _log.Warn($"[{Name}] db error: {ex.Message}"); }
    }
}

/// <summary>0x75/01 → DELETE FROM ArtifactSystem WHERE CharacterIndex=i64@40 →
/// 循环 count=i32@36（29B 步长 @52）：INSERT (Account=str@12, Name=str@23,
/// group=u8@48+29i, slot=u8@49+29i, level=u8@50+29i, color=u8@51+29i,
/// ItemInfo=blob25@52+29i, CharacterIndex)。不回包。
/// <para>★ 2026-11-01 真库对拍（NativeAB <c>75-01-two</c>/<c>75-01-empty</c>）：正常帧两支都同形 ——
/// 替换后的行连 25B <c>ItemInfo</c> 都逐字节相同（blob 里含 00/FF/80/27，文本绑定必出事）。</para>
/// <para>⚠ <b>越界 count 是本实现有意强于原版的一支，不做对拍</b>：探针实测（发 count=99 而帧只容得下 2 行）
/// 原版照样 <c>DELETE</c> 后跑满 99 次循环，把<b>帧外的自身内存</b>当行写库 ⇒ 落了 22 行（其余撞
/// PK(CharacterIndex,Slot) 失败），其中一行的 ItemInfo 里能看见 UTF-16 文本字节；我方 count 门整支不执行
/// ⇒ 库里三行原样未动。证据 <c>build/ds-native-ab/20261101-033948_ce8674/</c>，账面见总账 §四；
/// 我方行为由 <c>SelfTest.BatchX</c> X17 钉住。</para></summary>
internal sealed class CArtifactSaveHandler : IDataHandler
{
    public byte Head => 0x75;
    public byte? SubHead => 0x01;
    public string Name => "CArtifactSave(0x75/01)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CArtifactSaveHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 52) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }
        GbkInit.Ensure();

        string account = CharacterCore.ReadStr(req, 12, 11);
        string name = CharacterCore.ReadStr(req, 23, 11);
        long characterIndex = BitConverter.ToInt64(req, 40);
        int count = BitConverter.ToInt32(req, 36);
        // 行跨度 = 29B（GroupIndex@48+29i … ItemInfo 25B@52+29i..76+29i）⇒ 上界 (len-48)/29。
        // 原版不校验且 DELETE 先提交；这里用除法门挡住负数/溢出帧，整支并入事务（数据保全加固）。
        if (count < 0 || count > (req.Length - 48) / 29)
        {
            _log.Warn($"[{Name}] bad count {count} (frame {req.Length})");
            return;
        }
        try
        {
            using var conn = (DbConnection)_db.Create();
            using var tx = conn.BeginTransaction();
            using (var del = (DbCommand)conn.CreateCommand())
            {
                del.Transaction = tx;
                del.CommandText = "DELETE FROM ArtifactSystem WHERE CharacterIndex=?";
                del.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
                await del.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            for (int i = 0; i < count; i++)
            {
                int o = 52 + 29 * i;
                if (o + 25 > req.Length) break;   // ItemInfo 25B 是行内最后一段；紧凑帧 48+29n 合法
                var blob = new byte[25];
                Buffer.BlockCopy(req, o, blob, 0, 25);
                using var cmd = (DbCommand)conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO ArtifactSystem (Account,Name,GroupIndex,Slot,ArtifactLevel,ArtifactColor,ItemInfo,CharacterIndex) VALUES (?,?,?,?,?,?,?,?)";
                cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
                cmd.Parameters.Add(new OdbcParameter("@g", OdbcType.TinyInt) { Value = req[48 + 29 * i] });
                cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.TinyInt) { Value = req[49 + 29 * i] });
                cmd.Parameters.Add(new OdbcParameter("@l", OdbcType.TinyInt) { Value = req[50 + 29 * i] });
                cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.TinyInt) { Value = req[51 + 29 * i] });
                cmd.Parameters.Add(new OdbcParameter("@ii", OdbcType.VarBinary, 25) { Value = blob });  // 原版 SQL_C_BINARY / cbColDef=25
                cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = characterIndex });
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            tx.Commit();
            _log.Info($"[{Name}] Name={name} {count} artifact(s)");
        }
        catch (Exception ex) { _log.Warn($"[{Name}] db error: {ex.Message}"); }
    }
}
