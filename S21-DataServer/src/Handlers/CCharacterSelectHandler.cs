using System.Buffers.Binary;
using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using System.Text;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CCharacterSelect (实装 2026-09-05)。IDA 还原自原版 sub_1400210D0 (head=0x04, 无 sub):
///   请求: [12..22]=AccountID [32..42]=Name
///   门:   :235-255 主查询前先对 [32..42] **全宽**逐字节查位图 0x8500000000（0x20/0x22/0x27），
///         命中 ⇒ :248 置 [43]=0 并跳 LABEL_303，主 SELECT 不执行
///   流程: SELECT * Character(AccountID,Name) → 读全列(Inventory 5975/MagicList 246/Quest 50/EffectList 1008 blob)
///         → SELECT ExtWarehouse FROM AccountCharacter → EXEC WZ_GetResetInfo/MasterResetInfo/EnhanceResetInfo
///         → MasterSkillTree.MasterLevel → 公会成员表扫所属公会 + 0x28 map A/B 寻队旗标
///         → (feature18) DngPvP.Point → UPDATE AccountCharacter.GameIDC=Name
///         → (feature37) BanChatInfo/BanPostInfo 存在时另发 20B 帧(0xFD/08、0xFD/09)
///   回包 9152B(布局按栈序回推,尾部 ±4 待对拍):
///     [43]=found [44]=Class [46..47]=cLevel [48..49]=MasterLevel [52..83]=LevelUpPoint..Leadership
///     [84..115]=Life..MaxShield(i32 截断) [116..6090]=Inventory [6091..6336]=MagicList
///     [6338..6342]=MapNumber..MapDir [6344..6355]=PkCount/PkLevel/PkTime [6356]=CtlCode
///     [6357..6406]=Quest [6408..6411]=FruitAdd/SubPoint [6412..7419]=EffectList
///     [7420]=ExtInventory [7421]=ExtWarehouse [7424..7455]=RuudMoney/Reset/MasterReset/EnhanceReset
///            /[7440]寻队公会旗标/[7444]寻队角色旗标/GiftNewbies/DngPvP
///     [7456..9129)=InventoryCoint 1673B（★ D-01 2026-11-04 恢复：原版 feature45=1 时读列入帧，
///            门控判据与保存端 HasInventoryCoint 同一条=列存在；门关时该段原版发的是栈残留 ⇒ 保持 0）
///            /[9132..9135]=LastGateIndex [9136..9137]=GiantMountType/Status [9144..9151]=CharacterIndex
/// </summary>
internal sealed class CCharacterSelectHandler : IDataHandler
{
    private const int Total = 9152;    public byte Head => 0x04;
    public byte? SubHead => null;
    public string Name => "CCharacterSelect(0x04)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CCharacterSelectHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 43) { _log.Warn($"[{Name}] too short"); return; }
        GbkInit.Ensure();

        string account = CharacterCore.ReadStr(req, 12, 11);
        string name = CharacterCore.ReadStr(req, 32, 11);
        var resp = new byte[Total];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), Total);
        resp[5] = 0xF9; resp[6] = 0; resp[8] = 0x04;
        Array.Copy(req, 10, resp, 10, 2);
        Array.Copy(req, 12, resp, 12, 8);
        Array.Copy(req, 19, resp, 19, 4);
        Array.Copy(req, 24, resp, 24, 8);
        Array.Copy(req, 32, resp, 32, 11);

        bool found = false;
        // 原版 :235-255 —— 主角色 SELECT **之前**先对 req[32..42] 全宽逐字节查位图，
        // 命中即 :248 把 [43] 清零并直接 goto LABEL_303（发主帧 + 照走 feature37 尾链），
        // 主查询根本不执行。⇒ 被拒支是「跳过主 SELECT」而不是「整条请求零 SQL」。
        bool nameRejected = CharacterCore.HasForbiddenNameSlotByte(req.AsSpan(32, 11));
        try
        {
            using var conn = _db.Create();
            if (nameRejected)
            {
                _log.Warn($"[{Name}] name slot rejected (0x20/0x22/0x27) conn={connection.Id}");
            }
            else
            {
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT * FROM Character WHERE AccountID=? AND Name=?";
                    cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                    cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
                    using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        found = true;
                        resp[44] = (byte)CharacterCore.ColI64(reader, "Class", 0);
                        BinaryPrimitives.WriteUInt16LittleEndian(resp.AsSpan(46, 2), (ushort)CharacterCore.ColI64(reader, "cLevel", 0));
                        WriteI32(resp, 52, "LevelUpPoint", reader, 0);
                        WriteI32(resp, 56, "Experience", reader, 0);
                        WriteI32(resp, 60, "Money", reader, 0);
                        WriteI32(resp, 64, "Strength", reader, 0);
                        WriteI32(resp, 68, "Dexterity", reader, 0);
                        WriteI32(resp, 72, "Vitality", reader, 0);
                        WriteI32(resp, 76, "Energy", reader, 0);
                        WriteI32(resp, 80, "Leadership", reader, 0);
                        WriteI32f(resp, 84, "Life", reader);
                        WriteI32f(resp, 88, "MaxLife", reader);
                        WriteI32f(resp, 92, "Mana", reader);
                        WriteI32f(resp, 96, "MaxMana", reader);
                        WriteI32f(resp, 100, "BP", reader);
                        WriteI32f(resp, 104, "MaxBP", reader);
                        WriteI32f(resp, 108, "Shield", reader);
                        WriteI32f(resp, 112, "MaxShield", reader);
                        CopyBlob(resp, 116, 5975, reader, "Inventory");
                        CopyBlob(resp, 6091, 246, reader, "MagicList");
                        BinaryPrimitives.WriteUInt16LittleEndian(resp.AsSpan(6338, 2), (ushort)CharacterCore.ColI64(reader, "MapNumber", 0));
                        resp[6340] = (byte)CharacterCore.ColI64(reader, "MapPosX", 0);
                        resp[6341] = (byte)CharacterCore.ColI64(reader, "MapPosY", 0);
                        resp[6342] = (byte)CharacterCore.ColI64(reader, "MapDir", 0);
                        WriteI32(resp, 6344, "PkCount", reader, 0);
                        WriteI32(resp, 6348, "PkLevel", reader, 0);
                        WriteI32(resp, 6352, "PkTime", reader, 0);
                        resp[6356] = (byte)CharacterCore.ColI64(reader, "CtlCode", 0);
                        CopyBlob(resp, 6357, 50, reader, "Quest");
                        BinaryPrimitives.WriteUInt16LittleEndian(resp.AsSpan(6408, 2), (ushort)CharacterCore.ColI64(reader, "FruitAddPoint", 0));
                        BinaryPrimitives.WriteUInt16LittleEndian(resp.AsSpan(6410, 2), (ushort)CharacterCore.ColI64(reader, "FruitSubPoint", 0));
                        CopyBlob(resp, 6412, 1008, reader, "EffectList");
                        resp[7420] = (byte)CharacterCore.ColI64(reader, "ExtInventory", 0);
                        WriteI32(resp, MuServer.Protocol.CharacterWireLayout.Ruud, "RuudMoney", reader, 0);
                        resp[7448] = (byte)CharacterCore.ColI64(reader, "GiftNewbiesStatus", 0);
                        // ★ D-01（2026-11-04 落码）：InventoryCoint 必须读进回帧 [7456..9129)。
                        //   原版 sub_1400210D0 在 feature45=1 时查该列并把 1673B 落到 rsp+0x1DA0（v193），
                        //   业务区基址 rsp+0x80 ⇒ 帧内 [7456..9129)；2026-11-03 动态实测：夹具列填 0x11 后
                        //   强制 feature45=1 ⇒ 该窗口 1673/1673 全 0x11，门关时零 0x11。
                        //   旧的「读而不入」结论（BatchS 四列集 + 11 轮对拍的指针残值样本）只对**门关**成立
                        //   （D-03），而 GS CharacterSaveProtocol 把选角币栏原样带回保存帧 ⇒ 不读就是
                        //   「选角清零 → 保存覆盖原币栏」。门控判据与保存端 HasInventoryCoint 取同一条
                        //   （列存在 = feature-45 门在我方库上的等价物），读写两侧必须一致。
                        if (HasColumn(reader, "InventoryCoint"))
                            CopyBlob(resp, MuServer.Protocol.CharacterWireLayout.CoinInventory,
                                     MuServer.Protocol.CharacterWireLayout.CoinInventoryLength,
                                     reader, "InventoryCoint");
                        // Reply layout proven from the CONSUMER side: GS sub_140405210 reads
                        // a2+9132 (DWORD LastGateIndex) / a2+9136 / a2+9137 (BYTE mount type/status).
                        // The pre-fix code wrote mount to 9140/9141, which that loader never reads.
                        CharacterSaveLayout.WriteSelectTail(
                            resp,
                            (int)CharacterCore.ColI64(reader, "LastGateIndex", 0),
                            (byte)CharacterCore.ColI64(reader, "GiantMountType", 0),
                            (byte)(CharacterCore.ColI64(reader, "GiantMountStatus", 0) != 0 ? 1 : 0));
                        BinaryPrimitives.WriteInt64LittleEndian(resp.AsSpan(9144, 8), CharacterCore.ColI64(reader, "CharacterIndex", -1));

                        // ⚠ 2026-09-11 晚：此前基于单次样本填的 0xFF 哨兵**已全部回退**。
                        //   经「回放对拍工具」实测（replay_diff.py / replay_bytes.py），原版这些位置是:
                        //     [45]=0x00 [6337]=真实列值(如 0xC7) [6343]=0x00 [6407]=0x00
                        //     [7422..7423]=0x00 [7453..9131]=多为 0x00
                        //   ⇒ 原版该区多为 0；我此前填 0xFF 造成约 1500 字节差异，故全部撤销。
                        //   [50..51] / [7449..7451] 是**变动值**（实测跨查询 0x04D00A → 0x00401E），
                        //   疑为时间/会话相关；暂不臆造，留待回放工具反复采样定位。
                    }
                }
                if (found)
                {
                    resp[43] = 1;
                    // 会话上下文(0x7C/0x10/0x90 回包需要;原版从登录态取,GS 缺失判 Invalid Account)
                    SessionStore.Track(connection.Id, new SessionCtx(account, BitConverter.ToInt64(req, 24), name,
                        BinaryPrimitives.ReadInt64LittleEndian(resp.AsSpan(MuServer.Protocol.CharacterWireLayout.CharacterIndex, 8))));

                    // ★ D-02（2026-11-04 落码）：原版 final-select.c:865-998 把 ExtWarehouse / Reset 族 /
                    //   MasterLevel / 寻队 / DngPvP / GameIDC 写成**逐条独立**的 exec 腿 —— 任一失败只让
                    //   该字段保持默认，后面的腿照走。旧实现只有 Reset 族与 DngPvP 有容错，另外三条
                    //   （ExtWarehouse/MasterLevel/GameIDC）异常直插外层 catch ⇒ 主行已找到却发 found=1 的
                    //   部分帧（MasterLevel 坏 ⇒ 寻队旗标/DngPvP/GameIDC 全丢；ExtWarehouse 坏 ⇒ 三类 Reset 也丢）。
                    await TryLegAsync(_log, Name, "ExtWarehouse",
                        () => FillExtWarehouseAsync(conn, account, resp, cancellationToken));
                    // Reset 家族(存储过程首列)。每个过程独立容错：目标库缺某个过程时，
                    // 原版只让该字段保持默认，不能因此跳过 MasterLevel/寻队/DngPvP/GameIDC。
                    if (!await TryFillProcInt(conn, "WZ_GetResetInfo", account, name, resp, MuServer.Protocol.CharacterWireLayout.Reset, cancellationToken).ConfigureAwait(false))
                        _log.Warn($"[{Name}] WZ_GetResetInfo skip");
                    if (!await TryFillProcInt(conn, "WZ_GetMasterResetInfo", account, name, resp, MuServer.Protocol.CharacterWireLayout.MasterReset, cancellationToken).ConfigureAwait(false))
                        _log.Warn($"[{Name}] WZ_GetMasterResetInfo skip");
                    if (!await TryFillProcInt(conn, "WZ_GetEnhanceResetInfo", account, name, resp, MuServer.Protocol.CharacterWireLayout.EnhanceReset, cancellationToken).ConfigureAwait(false))
                        _log.Warn($"[{Name}] WZ_GetEnhanceResetInfo skip");
                    // MasterLevel → [48..49]（D-02：本腿坏了仍要走到寻队/DngPvP/GameIDC，原版同形）
                    await TryLegAsync(_log, Name, "MasterLevel",
                        () => FillMasterLevelAsync(conn, name, resp, cancellationToken));
                    // 寻队旗标 [7440]/[7444]（原版 sub_1400210D0 :960-970，在 MasterLevel 查询之后、feature18/DngPvP 之前）
                    await WritePartyMatchingFlagsAsync(conn, resp, name, cancellationToken);
                    // DngPvP.Point(原版 feature18 门控;列/表缺失即 0)
                    await TryLegAsync(_log, Name, "DngPvP",
                        () => FillDngPvPointAsync(conn, account, name, resp, cancellationToken));
                    // GameIDC 回写（D-02：写失败只影响该列，不吞掉后续腿）
                    await TryLegAsync(_log, Name, "GameIDC",
                        () => WriteGameIdcAsync(conn, account, name, cancellationToken));
                }
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
        await connection.SendFrameAsDevsAsync(resp, 0x04, 0x00, cancellationToken).ConfigureAwait(false);
        if (!found)
            _log.Warn($"[{Name}] char not found [Account:{account}][Name:{name}]");
        else
            _log.Info($"[{Name}] Account={account} Name={name} found={found}");

        // BanChat/BanPost 推送(原版 feature37; 存在封禁行才发 20B 帧 0xFD/08、0xFD/09)
        try
        {
            using var conn = _db.Create();
            await SendBanFrame(conn, "BanChatInfo", 0x08, req, connection, cancellationToken);
            await SendBanFrame(conn, "BanPostInfo", 0x09, req, connection, cancellationToken);
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] ban-frame error: {ex.Message}");
        }
    }

    /// <summary>
    /// [7440]/[7444] 寻队旗标。原版先扫公会内存表成员区取所属公会（<c>sub_140048A20</c>，
    /// 公会桶由 <c>SELECT * FROM Guild</c> 装载），再按公会名/角色名查 0x28 的 map A/map B。
    /// 主侧公会归属改走等价的一条 JOIN（成员行与公会行都存在才算「在会」，与「桶不存在 ⇒ 未命中」同形）；
    /// 两张 map 就是 <see cref="CQueryManagerHandler"/> 的 map A/B 本体，故 0x28 注册后本帧自动跟上。
    /// ⚠ 现栈 GS 侧没有 0x28 请求生产点（只消费 /09·/0A），所以两槽当前仍取 0；
    ///   这条与「常量 0」的区别是机制在位、有生产者即生效，不再靠默认零冒充缓存结果。
    /// </summary>
    private async Task WritePartyMatchingFlagsAsync(IDbConnection conn, byte[] resp, string name, CancellationToken ct)
    {
        string? guild = null;
        try
        {
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT gm.G_Name FROM GuildMember gm JOIN Guild g ON g.G_Name = gm.G_Name WHERE gm.Name=?";
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
            var r = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            guild = r is null || r is DBNull ? null : Convert.ToString(r);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] party-matching guild lookup skip: {ex.Message}");
        }

        bool hasGuild = !string.IsNullOrEmpty(guild);
        bool guildRegistered = hasGuild && CQueryManagerHandler.NameRegistry.ContainsKey(guild!);
        bool charRegistered = CQueryManagerHandler.EntryRegistry.ContainsKey(name);
        CharacterSaveLayout.WritePartyMatchingFlags(resp, hasGuild, guildRegistered, charRegistered);
        if (hasGuild || guildRegistered || charRegistered)
            _log.Info($"[{Name}] party-matching name={name} guild={guild} [7440]={(guildRegistered ? 1 : 0)} [7444]={(charRegistered ? 1 : 0)}");
    }

    /// <remarks>internal 仅为让 <c>--isolated-db-test</c> 能用真 ODBC 直连打这条支（它按 OdbcCommand 强绑，
    /// 脚本化自检喂不进去）；除可见性外语义未变，勿从外部业务调用。</remarks>
    /// <remarks>★2026-10-30：SQL 执行失败在本支内收敛掉。原版 <c>sub_1400210D0:1108/1143</c> 是两条
    /// 各自独立的 <c>if (!sub_140061E40("SELECT * FROM BanChatInfo/BanPostInfo…") || SQLFetch==100)</c> ——
    /// 「执行失败」与「无行」合用同一条**无帧但继续**的支，BanChat 查询坏了不会妨碍 BanPost。
    /// 旧写法把两次调用放在 HandleAsync 的同一个 try 里 ⇒ <c>BanChatInfo</c> 不可用就把
    /// <c>BanPostInfo</c> 那帧一起吃掉（比原版少发一帧）。⇒ 表名单也按调用点固定为两支字面量。</remarks>
    internal async Task SendBanFrame(IDbConnection conn, string table, byte sub, byte[] req,
        ServerConnection connection, CancellationToken ct)
    {
        string account = DataProtocol.ReadFixedString(req.AsSpan(12, 11));
        string name = DataProtocol.ReadFixedString(req.AsSpan(32, 11));
        int banTime;
        try
        {
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = $"SELECT BanTime FROM {table} WHERE Account=? AND Name=?";
            cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
            var r = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            if (r is null || r is DBNull) return;          // 无行 ⇒ 原版同形：不发帧、继续下一支
            banTime = Convert.ToInt32(r);
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] {table} 查询失败，按原版跳过本支（不影响另一支）: {ex.Message}");
            return;
        }
        var f = new byte[20];
        Array.Copy(req, 10, f, 10, 2);
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(12, 4), banTime);
        await connection.SendFrameAsDevsAsync(f, 0xFD, sub, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] {table} BanTime={banTime} frame sent (0xFD/0x{sub:X2})");
    }

    /// <summary>
    /// D-02：单腿容错 —— 与 <see cref="TryFillProcInt"/> 同形态。原版 <c>final-select.c:865-998</c> 的
    /// 每条辅助腿各自判 exec 结果、失败只让对应字段保持默认，后面的腿照走；取消不得吞掉。
    /// </summary>
    internal static async Task<bool> TryLegAsync(ServerLog log, string handlerName, string leg, Func<Task> body)
    {
        try
        {
            await body().ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.Warn($"[{handlerName}] {leg} skip: {ex.Message}（D-02：本腿失败不影响后续腿）");
            return false;
        }
    }

    /// <summary>ExtWarehouse（<c>AccountCharacter</c>）⇒ 回帧 <c>[7421]</c>。</summary>
    internal static async Task FillExtWarehouseAsync(IDbConnection conn, string account, byte[] resp, CancellationToken ct)
    {
        using var cmd = (DbCommand)conn.CreateCommand();
        cmd.CommandText = "SELECT ExtWarehouse FROM AccountCharacter WHERE Id=?";
        cmd.Parameters.Add(new OdbcParameter("@id", OdbcType.VarChar) { Value = account });
        var r = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        resp[7421] = r is null || r is DBNull ? (byte)0 : Convert.ToByte(r);
    }

    /// <summary>MasterLevel（<c>MasterSkillTree</c>）⇒ 回帧 <c>[48..49]</c>。</summary>
    internal static async Task FillMasterLevelAsync(IDbConnection conn, string name, byte[] resp, CancellationToken ct)
    {
        using var cmd = (DbCommand)conn.CreateCommand();
        cmd.CommandText = "SELECT MasterLevel FROM MasterSkillTree WHERE Name=?";
        cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
        var r = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        short ml = r is null || r is DBNull ? (short)0 : Convert.ToInt16(r);
        BinaryPrimitives.WriteUInt16LittleEndian(resp.AsSpan(48, 2), (ushort)ml);
    }

    /// <summary>DngPvP.Point（原版 feature18 门控）⇒ 回帧 <c>[DngPvpPoint]</c>；无行不写。</summary>
    internal static async Task FillDngPvPointAsync(IDbConnection conn, string account, string name, byte[] resp, CancellationToken ct)
    {
        using var cmd = (DbCommand)conn.CreateCommand();
        cmd.CommandText = "SELECT Point FROM DngPvP WHERE Account=? AND Name=?";
        cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
        cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
        var r = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        if (r is not null && r is not DBNull)
            BinaryPrimitives.WriteInt32LittleEndian(
                resp.AsSpan(MuServer.Protocol.CharacterWireLayout.DngPvpPoint, 4), Convert.ToInt32(r));
    }

    /// <summary>GameIDC 回写（原版选角尾腿）。</summary>
    internal static async Task WriteGameIdcAsync(IDbConnection conn, string account, string name, CancellationToken ct)
    {
        using var cmd = (DbCommand)conn.CreateCommand();
        cmd.CommandText = "UPDATE AccountCharacter SET GameIDC=? WHERE Id=?";
        cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
        cmd.Parameters.Add(new OdbcParameter("@id", OdbcType.VarChar) { Value = account });
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task FillProcInt(IDbConnection conn, string proc, string a1, string a2,
        byte[] resp, int off, CancellationToken ct)
    {
        using var cmd = (DbCommand)conn.CreateCommand();
        cmd.CommandText = $"{{ CALL {proc}(?,?) }}";
        cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = a1 });
        cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = a2 });
        var r = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        if (r is not null && r is not DBNull)
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(off, 4), Convert.ToInt32(r));
    }

    /// <summary>单过程容错：缺过程/调用失败只影响该字段，不让整条选角回帧中断。</summary>
    internal static async Task<bool> TryFillProcInt(IDbConnection conn, string proc, string a1, string a2,
        byte[] resp, int off, CancellationToken ct)
    {
        try
        {
            await FillProcInt(conn, proc, a1, a2, resp, off, ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    private static void WriteI32(byte[] resp, int off, string col, IDataRecord reader, int def = 0) =>
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(off, 4), (int)CharacterCore.ColI64(reader, col, def));

    /// <summary>Life 等浮点列: 原版 atof 后 (int) 截断写入。</summary>
    private static void WriteI32f(byte[] resp, int off, string col, IDataRecord reader)
    {
        try
        {
            int i = reader.GetOrdinal(col);
            double v = reader.IsDBNull(i) ? 0.0 : Convert.ToDouble(reader[i]);
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(off, 4), (int)v);
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException or InvalidCastException or FormatException or OverflowException)
        {
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(off, 4), 0);   // 缺列/脏值；ODBC 读错误交外层
        }
    }

    private static void CopyBlob(byte[] resp, int off, int len, IDataRecord reader, string col)
    {
        try
        {
            int i = reader.GetOrdinal(col);
            if (reader.IsDBNull(i)) return;
            object value = reader.GetValue(i);
            byte[]? bytes = value as byte[];
            // Some ODBC providers expose binary columns as SQL hex literals. Only
            // accept that representation when metadata also declares a binary type.
            if (bytes is null && value is string hex && hex.StartsWith("X'", StringComparison.OrdinalIgnoreCase)
                && hex.EndsWith('\'') && reader.GetDataTypeName(i).ToLowerInvariant() is "blob" or "binary" or "varbinary" or "image")
                bytes = Convert.FromHexString(hex.AsSpan(2, hex.Length - 3));
            if (bytes is not null) Array.Copy(bytes, 0, resp, off, Math.Min(len, bytes.Length));
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException or InvalidCastException or FormatException)
        {
            /* 列缺失/脏值按全 0；ODBC 读错误交外层 */
        }
    }

    private static bool HasColumn(IDataRecord reader, string col)
    {
        try { reader.GetOrdinal(col); return true; }
        catch (IndexOutOfRangeException) { return false; }
    }
}
