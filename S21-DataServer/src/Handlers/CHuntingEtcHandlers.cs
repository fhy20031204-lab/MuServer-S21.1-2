using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Data.Odbc;
using System.Text;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// 尾批（2026-09-14，B 残留 5 项 + A 档 0x71）：狩猎记录 0xBC/10·13·14·15 + 0xE7/08 + 0x71。
/// 证据：主分发器 case 0xBC（底稿 .ida-mcp/_case_0xBC.c）、sub_14004C3A0/14004CF00（_hunt_subs.c）、
/// case 0xE7 分支 8、case 0x71 + helper 14001B2C0/14001B7E0（_x71_helpers.c）。
/// 0xBC/11·12 已由 CLoginNotifyHandler 覆盖，不在本批。
/// </summary>

/// <summary>
/// 0xBC/0x10 狩猎记录读取（sub_14004C3A0）→ 回包 <b>0xBC/0x10</b>（20B 头 + 88×n）。
///   EXEC WZ_HuntingRecordLoad %I64d(CharacterIndex@40), %d(u16@36)。
///   ≤60 行，每行 88B：[0..1]=MapIndex [4..7]=mYear [8]=mMonth [9]=mDay [12..15]=CurrentLevel
///   [16..19]=HuntingAccrueSecond [24..31]=NormalAccrueDamage(i64) [32..39]=PentagramAccrueDamage(i64)
///   [40..43]=HealAccrueValue [44..47]=MonsterKillCount [48..55]=AccrueExp(i64) [56..59]=Class
///   [60..63]=MaxNormalDamage [64..67]=MinNormalDamage [68..71]=MaxPentagramDamage [72..75]=MinPentagramDamage
///   [76..79]=GetNormalAccrueDamage [80..83]=GetPentagramAccrueDamage；空洞 [2..3][10..11][20..23][84..87]=栈残留→约定 0。
///   帧头: [10]=原版栈残留→0，[11]=行数，[12..13]=req[36..37]，[14]=req[38]，[15]=req[39]，[16..19]=req[32..35]。
///   ⚠ 回包头常量 12320784 = 0x00BC0010 → [6]=0x10：**回包 sub 与请求 sub 同码**（曾误记 0x0A，A/B 实测定案）。
///   exec 失败 → 不回包；0 行 → 照发（行数 0）。
/// </summary>
internal sealed class CHuntingRecordLoadHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CHuntingRecordLoadHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public byte Head => 0xBC;
    public byte? SubHead => 0x10;
    public string Name => "CHuntingRecordLoad(0xBC/10)";

    private static int Col(OdbcDataReader r, string col) => ArcaF8Util.ColI32(r, col);

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 48) { _log.Warn($"[{Name}] too short ({req.Length} < 48)"); return; }   // 字段齐至 [47]（i64@40..47）；原版对更短包照读栈残留

        long charIndex = BinaryPrimitives.ReadInt64LittleEndian(req.AsSpan(40, 8));
        try
        {
            var rows = new List<byte[]>();
            using (var conn = _db.Create())
            {
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "EXEC WZ_HuntingRecordLoad ?, ?";
                cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = charIndex });
                cmd.Parameters.Add(new OdbcParameter("@g", OdbcType.Int) { Value = BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(36, 2)) });
                using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (rows.Count < 60 && await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    var row = new byte[88];
                    BinaryPrimitives.WriteInt16LittleEndian(row.AsSpan(0, 2), (short)Col(reader, "MapIndex"));
                    BinaryPrimitives.WriteInt32LittleEndian(row.AsSpan(4, 4), Col(reader, "mYear"));
                    row[8] = unchecked((byte)Col(reader, "mMonth"));
                    row[9] = unchecked((byte)Col(reader, "mDay"));
                    BinaryPrimitives.WriteInt32LittleEndian(row.AsSpan(12, 4), Col(reader, "CurrentLevel"));
                    BinaryPrimitives.WriteInt32LittleEndian(row.AsSpan(16, 4), Col(reader, "HuntingAccrueSecond"));
                    BinaryPrimitives.WriteInt64LittleEndian(row.AsSpan(24, 8), ArcaF8Util.ColI64(reader, "NormalAccrueDamage"));
                    BinaryPrimitives.WriteInt64LittleEndian(row.AsSpan(32, 8), ArcaF8Util.ColI64(reader, "PentagramAccrueDamage"));
                    BinaryPrimitives.WriteInt32LittleEndian(row.AsSpan(40, 4), Col(reader, "HealAccrueValue"));
                    BinaryPrimitives.WriteInt32LittleEndian(row.AsSpan(44, 4), Col(reader, "MonsterKillCount"));
                    BinaryPrimitives.WriteInt64LittleEndian(row.AsSpan(48, 8), ArcaF8Util.ColI64(reader, "AccrueExp"));
                    BinaryPrimitives.WriteInt32LittleEndian(row.AsSpan(56, 4), Col(reader, "Class"));
                    BinaryPrimitives.WriteInt32LittleEndian(row.AsSpan(60, 4), Col(reader, "MaxNormalDamage"));
                    BinaryPrimitives.WriteInt32LittleEndian(row.AsSpan(64, 4), Col(reader, "MinNormalDamage"));
                    BinaryPrimitives.WriteInt32LittleEndian(row.AsSpan(68, 4), Col(reader, "MaxPentagramDamage"));
                    BinaryPrimitives.WriteInt32LittleEndian(row.AsSpan(72, 4), Col(reader, "MinPentagramDamage"));
                    BinaryPrimitives.WriteInt32LittleEndian(row.AsSpan(76, 4), Col(reader, "GetNormalAccrueDamage"));
                    BinaryPrimitives.WriteInt32LittleEndian(row.AsSpan(80, 4), Col(reader, "GetPentagramAccrueDamage"));
                    rows.Add(row);
                }
            }

            var payload = new byte[10 + 88 * rows.Count];
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(2, 2), BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(36, 2)));
            payload[4] = req[38];
            payload[5] = req[39];
            BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(6, 4), BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(32, 4)));
            payload[1] = (byte)rows.Count;   // 帧[11]=行数；帧[10]=原版栈残留→0
            for (int i = 0; i < rows.Count; i++)
            {
                rows[i].CopyTo(payload, 10 + 88 * i);
            }

            await connection.SendFrameAsync(0xBC, 0x10, payload, cancellationToken).ConfigureAwait(false);   // 回包 sub 与请求同码（A/B 定案）
            _log.Info($"[{Name}] charIndex={charIndex} rows={rows.Count} → 0xBC/0A {payload.Length + 10}B");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error → no reply: {ex.Message}");
        }
    }
}

/// <summary>
/// 0xBC/0x13 UserOpen 保存（内联 case）。EXEC WZ_HuntingRecordInfoUserOpenSave '%s'(name@10),
///   '%s'(acct@21), %I64d(i64@40), %d(u8@36)。**不回包**（goto LABEL_182 清理路径）。
/// </summary>
internal sealed class CHuntingRecordUserOpenSaveHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CHuntingRecordUserOpenSaveHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public byte Head => 0xBC;
    public byte? SubHead => 0x13;
    public string Name => "CHuntingUserOpenSave(0xBC/13)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 48) { _log.Warn($"[{Name}] too short ({req.Length} < 48)"); return; }

        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC WZ_HuntingRecordInfoUserOpenSave ?, ?, ?, ?";
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = CharacterCore.ReadStr(req, 10, 11) });
            cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = CharacterCore.ReadStr(req, 21, 11) });
            cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = BinaryPrimitives.ReadInt64LittleEndian(req.AsSpan(40, 8)) });
            cmd.Parameters.Add(new OdbcParameter("@f", OdbcType.TinyInt) { Value = req[36] });
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] ok, no reply");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}

/// <summary>
/// 0xBC/0x14 当前狩猎记录读取（sub_14004CF00）→ 回包 <b>0xBC/0x14</b>（帧总长恒 104B，<b>exec 成功恒回包</b>）。
///   ⚠ 回包头常量 12320788 = 0x00BC0014 → [6]=0x14：**回包 sub 与请求 sub 同码**（曾误记 0x0D，A/B 实测定案）。
///   EXEC WZ_HuntingRecordLoad_Current '%s'(name@10), '%s'(acct@21), %d(u16@36), %d(i32@40),
///   %d(u8@44), %d(u8@45), %I64d(i64@48)。
///   多行时后续行覆盖同一组栈变量（**只有最后一行生效**，行数计数照实）。
///   payload（帧[10..103]，94B）: [0..1]=栈残留→0，[2..5]=req[32..35](i32)，[6]=req[46]，[7]=行数，
///   [8..9]=MapIndex(初值 req[36..37]，行覆盖)，[10..13]=mYear，[14]=mMonth，[15]=mDay，
///   [18..21]=CurrentLevel，[22..25]=HuntingAccrueSecond，[30..37]=NormalAccrueDamage(i64)，
///   [38..45]=PentagramAccrueDamage(i64)，[46..49]=HealAccrueValue，[50..53]=MonsterKillCount，
///   [54..61]=AccrueExp(i64)，[62..65]=Class，[66..69]=MaxNormalDamage，[70..73]=MinNormalDamage，
///   [74..77]=MaxPentagramDamage，[78..81]=MinPentagramDamage，[82..85]=GetNormalAccrueDamage，
///   [86..89]=GetPentagramAccrueDamage（padding [16..17][26..27][28..29] = 栈对齐空洞→0）。
///   exec 失败 → 不回包。
/// </summary>
internal sealed class CHuntingRecordLoadCurrentHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CHuntingRecordLoadCurrentHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public byte Head => 0xBC;
    public byte? SubHead => 0x14;
    public string Name => "CHuntingRecordLoadCurrent(0xBC/14)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 49) { _log.Warn($"[{Name}] too short ({req.Length} < 49)"); return; }   // 字段齐至 [48..55]；短包时越界读按 0（原版读栈残留）

        try
        {
            // 请求不足 56B 时垫 0 到 56B，等价原版读接收缓冲残留（短包实测定案）
            if (req.Length < 56)
            {
                var padded = new byte[56];
                req.CopyTo(padded, 0);
                req = padded;
            }

            var payload = new byte[94];
            BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(2, 4), BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(32, 4)));
            payload[6] = req[46];
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(8, 2), BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(36, 2)));

            int rows = 0;
            using (var conn = _db.Create())
            {
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "EXEC WZ_HuntingRecordLoad_Current ?, ?, ?, ?, ?, ?, ?";
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = CharacterCore.ReadStr(req, 10, 11) });
                cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = CharacterCore.ReadStr(req, 21, 11) });
                cmd.Parameters.Add(new OdbcParameter("@g", OdbcType.Int) { Value = BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(36, 2)) });
                cmd.Parameters.Add(new OdbcParameter("@d40", OdbcType.Int) { Value = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(40, 4)) });
                cmd.Parameters.Add(new OdbcParameter("@b44", OdbcType.TinyInt) { Value = req[44] });
                cmd.Parameters.Add(new OdbcParameter("@b45", OdbcType.TinyInt) { Value = req[45] });
                cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = BinaryPrimitives.ReadInt64LittleEndian(req.AsSpan(48, 8)) });
                using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (rows < 60 && await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    // 多行时仅最后一行生效（原版栈变量复用，照抄）
                    BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(8, 2), (short)ArcaF8Util.ColI32(reader, "MapIndex"));
                    BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(10, 4), ArcaF8Util.ColI32(reader, "mYear"));
                    payload[14] = unchecked((byte)ArcaF8Util.ColI32(reader, "mMonth"));
                    payload[15] = unchecked((byte)ArcaF8Util.ColI32(reader, "mDay"));
                    BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(18, 4), ArcaF8Util.ColI32(reader, "CurrentLevel"));
                    BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(22, 4), ArcaF8Util.ColI32(reader, "HuntingAccrueSecond"));
                    BinaryPrimitives.WriteInt64LittleEndian(payload.AsSpan(30, 8), ArcaF8Util.ColI64(reader, "NormalAccrueDamage"));
                    BinaryPrimitives.WriteInt64LittleEndian(payload.AsSpan(38, 8), ArcaF8Util.ColI64(reader, "PentagramAccrueDamage"));
                    BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(46, 4), ArcaF8Util.ColI32(reader, "HealAccrueValue"));
                    BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(50, 4), ArcaF8Util.ColI32(reader, "MonsterKillCount"));
                    BinaryPrimitives.WriteInt64LittleEndian(payload.AsSpan(54, 8), ArcaF8Util.ColI64(reader, "AccrueExp"));
                    BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(62, 4), ArcaF8Util.ColI32(reader, "Class"));
                    BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(66, 4), ArcaF8Util.ColI32(reader, "MaxNormalDamage"));
                    BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(70, 4), ArcaF8Util.ColI32(reader, "MinNormalDamage"));
                    BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(74, 4), ArcaF8Util.ColI32(reader, "MaxPentagramDamage"));
                    BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(78, 4), ArcaF8Util.ColI32(reader, "MinPentagramDamage"));
                    BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(82, 4), ArcaF8Util.ColI32(reader, "GetNormalAccrueDamage"));
                    BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(86, 4), ArcaF8Util.ColI32(reader, "GetPentagramAccrueDamage"));
                    rows++;
                }
            }

            payload[7] = (byte)rows;
            await connection.SendFrameAsync(0xBC, 0x14, payload, cancellationToken).ConfigureAwait(false);   // 回包 sub 与请求同码（A/B 定案）
            _log.Info($"[{Name}] rows={rows} → 0xBC/14 104B");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error → no reply: {ex.Message}");
        }
    }
}

/// <summary>
/// 0xBC/0x15 狩猎记录删除（内联 case）。EXEC WZ_HuntingRecordDelete %I64d(i64@48), %d(u16@36),
///   %d(i32@40), %d(u8@44), %d(u8@45)。**不回包**（LABEL_182 清理路径）。
/// </summary>
internal sealed class CHuntingRecordDeleteHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CHuntingRecordDeleteHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public byte Head => 0xBC;
    public byte? SubHead => 0x15;
    public string Name => "CHuntingRecordDelete(0xBC/15)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 56) { _log.Warn($"[{Name}] too short ({req.Length} < 56)"); return; }

        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC WZ_HuntingRecordDelete ?, ?, ?, ?, ?";
            cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = BinaryPrimitives.ReadInt64LittleEndian(req.AsSpan(48, 8)) });
            cmd.Parameters.Add(new OdbcParameter("@g", OdbcType.Int) { Value = BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(36, 2)) });
            cmd.Parameters.Add(new OdbcParameter("@d40", OdbcType.Int) { Value = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(40, 4)) });
            cmd.Parameters.Add(new OdbcParameter("@b44", OdbcType.TinyInt) { Value = req[44] });
            cmd.Parameters.Add(new OdbcParameter("@b45", OdbcType.TinyInt) { Value = req[45] });
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] ok, no reply");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}

/// <summary>
/// 0xE7/0x08 —— 原版 28B 定向回包（内联 case，<b>无 SQL</b>）。帧头常量 15138824 = 0x00E70008
///   → [6]=0x08、[8]=0xE7（回包与请求同码）。payload: [2..5]=req[12..15](i32)，[6]=0（原版 _8_[16]=0），
///   [7..8]=req[42..43](u16)，[10..13]=req[44..47](i32)，[14]=req[48]。
/// </summary>
internal sealed class CBattleCoreE7BroadcastHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly DataServerOptions _options;

    public CBattleCoreE7BroadcastHandler(ServerLog log, DataServerOptions options)
    { _log = log; _options = options; }

    public byte Head => 0xE7;
    public byte? SubHead => 0x08;
    public string Name => "CBattleCoreE7Broadcast(0xE7/08)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 49) { _log.Warn($"[{Name}] too short ({req.Length} < 49)"); return; }

        var payload = new byte[18];
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(2, 4), BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(12, 4)));
        payload[6] = 0;   // 原版 _8_[16] = 0
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(7, 2), BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(42, 2)));
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(10, 4), BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(44, 4)));
        payload[14] = req[48];
        await connection.SendFrameAsync(0xE7, 0x08, payload, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] → 0xE7/08 28B (无 SQL，原版构造即回)");
    }
}

/// <summary>
/// 0x71 —— 离线数据内存 map 查找+删除（_disp case 0x71 L3694-3704 + helper sub_14001B2C0/14001B7E0，<b>无 SQL、无回包</b>）。
///   原版行为：进程内 std::map（qword_1400B23A8）以 <c>sub_14001B2C0(v5, _80, v3+23)</c> 查找——
///   key = <b>req[23..]</b> 起 C 字符串（小写化，本侧 OrdinalIgnoreCase 等价）；值 40B（sub_14001B2C0 拷出 0x28B）。
///   命中且 <c>*(_DWORD*)&amp;_80[32] == __PAIR32__(WORD2(conn[7]), *(WORD*)(v3+10))</c> 时整条删除：
///   即 value[32..35] 4B dword == (发送方 ServerCode&lt;&lt;16 | req[10..11])
///   （★2026-10-24 订正：旧实现只比 value[34..35] u16 == req[10..11] —— 比的是"槽字 vs userIndex"错位字段）。
///   按 L1 定案的 48B 记录布局（0x70 写侧 <c>CLoginChainHandlers.OfflineMapInsert</c>，2026-10-24 接入）：
///   userIndex@[32..33]、发送方 ServerCode@[34..35]。
///   <para><b>★ 2026-10-25 P1-3 升级完成（全 dword 判据）</b>：写侧 0x70 自
///   <c>CLoginChainHandlers.cs:1022-1023</c> 起已注入真值 ServerCode（<c>ServerCodeOf</c> →
///   <c>GameServerSlotTable</c>），读侧原先只比低字 <c>value[32..33]==req[10..11]</c>
///   ⇒ <b>跨 GS 同 userIndex 会误删/漏删</b>。现改为逐字对齐原版的
///   <c>ReadUInt32LE(value[32..35]) == (senderServerCode &lt;&lt; 16 | req[10..11])</c>：
///   高字即写侧自存的发送方 ServerCode（0x70/0x71 同连接恒等），低字为 userIndex。
///   未注册连接（<c>ServerCodeOf</c> 返回 null）按 0 参与比较并记 WARN —— 不退回"只比低字"，
///   否则等于把 P1-3 的错删风险原样保留。</para>
///   **map miss / 不匹配 → 直接 return，无任何输出**。
///
/// <para><b>★2026-10-25（P1-3 修复）：删除同步 map C</b> —— 原版只有一张 map
/// （<c>DAT_1400b23a8</c>，见 <c>ds_all_functions.c</c> 的 FUN_14001b2c0/470/7e0 与
/// sub_14004C0D0/b2c0 全部指向同一全局）：0x70 插入、0x71 查找+擦除、0x28 map C 读取同表。
/// 主侧因 0x28/06 的目录读取拆出了 <see cref="CQueryManagerHandler.ServerDirectory"/>（map C），
/// 0x70 写侧双表同喂 ⇒ 本读侧删除时同步擦 ServerDirectory，否则下线/删离线记录后
/// 0x28/06 仍命中旧目录并回 0 + 发定向通知给已下线角色。</para>
/// </summary>
internal sealed class COfflineDataMapHandler : IDataHandler
{
    /// <summary>进程内离线数据 map（key 小写化，value 40B：Name[0..10]/Account[11..21]/[24..31]/userIndex[32..33]/ServerCode[34..35]，生产者 = 0x70 写侧 OfflineMapInsert）。供未来写入侧复用。</summary>
    internal static readonly ConcurrentDictionary<string, byte[]> OfflineMap = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// <see cref="OfflineMap"/> 的归属连接表。★2026-11-02 与 map C 同批加上：原版这**是一张表**
    /// （<c>DAT_1400b23a8</c>，0x70 插 / 0x71 查删 / 0x72 查 / <c>0x28</c> 也查），寿命 = 注册它的 GS 会话；
    /// 主侧当年把它拆成 <c>OfflineMap</c> + <c>ServerDirectory</c> 两张，只给后者配了收回 ⇒ 前者的
    /// ServerCode 会停在死连接上，`73-directed` 实测「原版定向 120B 帧乙、我方一帧不发」。
    /// 现在两张表同一寿命（拆表本身留作结构差，等统一重构再并）。
    /// </summary>
    internal static readonly ConcurrentDictionary<string, int> OfflineMapOwner = new(StringComparer.OrdinalIgnoreCase);

    private readonly ServerLog _log;
    private readonly DataServerOptions _options;
    /// <summary>连接 → 发送方 ServerCode（<c>DataServerHost.ServerCodeOf</c>，与 0x70 写侧同一注入面）。
    /// null = 宿主未接线（单测/台架），此时按 0 参与全 dword 比较并记 WARN。</summary>
    private readonly Func<int, ushort?>? _serverCodeOf;

    public COfflineDataMapHandler(ServerLog log, DataServerOptions options, Func<int, ushort?>? serverCodeOf = null)
    { _log = log; _options = options; _serverCodeOf = serverCodeOf; }

    /// <summary>纯函数：按原版判据构造期望 dword（<c>ServerCode&lt;&lt;16 | userIndex</c>），便于台架断言。</summary>
    internal static uint BuildExpectedKey(ushort userIndex, ushort serverCode)
        => ((uint)serverCode << 16) | userIndex;

    /// <summary>纯函数：从 48B 记录取出待比较 dword（<c>value[32..35]</c> LE）。</summary>
    internal static uint ReadRecordKey(ReadOnlySpan<byte> value)
        => BinaryPrimitives.ReadUInt32LittleEndian(value.Slice(32, 4));

    public byte Head => 0x71;
    public byte? SubHead => null;
    public string Name => "COfflineDataMap(0x71)";

    public Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        byte[] req = packet.ToArray();
        // ★2026-10-25（P2-4）：入口长度门 —— 原版对 req[10..11] 是裸读（无门），C# 侧
        // req.AsSpan(10,2) 对 <12B 帧直接抛 ArgumentException（坏帧不得中断连接）。
        if (req.Length < 12)
        {
            _log.Warn($"[{Name}] conn={connection.Id} too short ({req.Length} < 12) — 取不到 pkt[10..11] userIndex");
            return Task.CompletedTask;
        }
        // key 起点 [23]：CharacterCore.ReadStr 已把 off/len 夹到缓冲内（off≥len ⇒ 空串），
        // 短包不会抛；空 key 走下面的 map miss 分支。
        string key = CharacterCore.ReadStr(req, 23, req.Length - 23);
        if (key.Length == 0)
        {
            _log.Info($"[{Name}] conn={connection.Id} empty key → return 1 (原版 map miss)");
            return Task.CompletedTask;
        }

        ushort userIndex = BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(10, 2));
        ushort? senderServerCode = _serverCodeOf?.Invoke(connection.Id);
        if (senderServerCode is null)
        {
            _log.Warn($"[{Name}] conn={connection.Id} 发送方未在 20 槽表登记，ServerCode 取不到 ⇒ 按 0 参与全 dword 比较");
        }
        uint expected = BuildExpectedKey(userIndex, senderServerCode ?? 0);
        if (OfflineMap.TryGetValue(key, out byte[]? value)
            && value.Length >= 36
            // ★2026-10-25 P1-3：原版 case 0x71 判 value[32..35] dword == (ServerCode<<16 | req[10..11])。
            && ReadRecordKey(value) == expected)
        {
            // 读-改-写必须原子：TryRemove(key) 会把并发写入的新值一起删掉。
            // ICollection<KeyValuePair>.Remove 按 (key, value) 精确匹配，byte[] 是引用相等，
            // 正好对应“我读到的这一条”。
            bool removed = ((ICollection<KeyValuePair<string, byte[]>>)OfflineMap)
                .Remove(new KeyValuePair<string, byte[]>(key, value));            // ★2026-10-25（P1-3 修复）：原版只有**一张** map（DAT_1400b23a8）——0x70 插入
            //   （sub_14001B470）、0x71 查找+擦除（sub_14001B2C0/sub_14001B7E0）、0x28 map C
            //   读取（sub_14004C0D0 / b2c0）全都走它。主侧因 0x28 拆出 ServerDirectory 且 0x70
            //   双表同喂 ⇒ 删除必须同步，否则 0x28/06 仍命中旧目录、回 0 并给已下线角色发定向通知。
            if (removed) OfflineMapOwner.TryRemove(key, out _);                   // 归属与记录同批（DropSession 才不会替已删的条目留住归属）
            bool mapCRemoved = removed && CQueryManagerHandler.RemoveOwned(
                CQueryManagerHandler.ServerDirectory, CQueryManagerHandler.DirectoryOwner, key);
            _log.Info($"[{Name}] conn={connection.Id} key={key} userIndex={userIndex} serverCode={senderServerCode ?? 0}"
                      + $" → matched & removed={removed} (ServerDirectory(mapC)={mapCRemoved}，无回包)");
        }
        else
        {
            _log.Info($"[{Name}] conn={connection.Id} key={key} userIndex={userIndex} serverCode={senderServerCode ?? 0} → map miss / key mismatch → return 1 (无回包)");
        }

        return Task.CompletedTask;
    }
}
