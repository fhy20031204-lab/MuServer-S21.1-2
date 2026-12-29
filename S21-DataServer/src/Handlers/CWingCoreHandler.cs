using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CWingCore (0x75/0x05) — IDA sub_1400679A0 + 原版 golden 实证(2026-09-07)。
/// 请求 56B: CharacterIndex[48..55](i64)  (旧版从 offset 4 读 → 恒查错键)
/// 回包 len=48+rows*64:
///   [6]=0x05回显 [10..11]=GS回显 [12..22]=req回显 [24..31]=req回显 [32..42]=0
///   [43]=SQL成功标志(0=OK,1=失败) [44..47]=行数(u32) [48..]=行×64B
/// 行 64B: coreSerial(i64)@0 coreType(i32)@8 coreSlot@12 coreKey@16 coreInterface@20
///         coreItemIndex@24 coreItemLevel(i32)@28 itemInfo(25B)@32 其余0
///
/// 写侧 0x75/0x06·0x08（2026-10-24 实装，修复 F1 P1-2：原先 06/08 注册成 no-op，翅膀核心保存永不落库）：
///   0x06 = FUN_140067d70（多核保存）：count(i32)@[36..39]、lastCharacterIndex(i64)@[40..47]、行 64B×count 自 [48]；
///   0x08 = FUN_1400686e0（单核保存）：coreSerial(i64)@[40..47]、coreType@[48]、coreSlot@[52]、coreKey@[56]、
///          coreInterface@[60]、coreItemIndex@[64]、coreItemLevel@[68]、itemInfo(25B)@[72..96]、
///          lastCharacterIndex(i64)@[104..111]。
///   两支同构 upsert：SELECT * FROM WingCoreItem WHERE coreSerial=? 探针（原版 SQLFetch==0 有行）→
///   无行 INSERT / 有行 UPDATE，SQL 逐字取自函数体（列序=参数序，WingCoreItem.itemInfo 为 varbinary(25)）：
///     INSERT INTO WingCoreItem (coreSerial,coreType,coreSlot,coreKey,coreInterface,coreItemIndex,itemInfo,lastCharacterIndex,coreItemLevel) VALUES (?,?,?,?,?,?,?,?,?)
///     UPDATE WingCoreItem SET coreType=?,coreSlot=?,coreKey=?,coreInterface=?,coreItemIndex=?,itemInfo=?,lastCharacterIndex=?,coreItemLevel=? WHERE coreSerial=?
///   无回帧（原版 FUN_1400772f0 不调用）。失败语义（2026-10-24 复核函数体修正）：探针 exec 失败/无行
///   均落 INSERT 支（FUN_140067d70 L69612 `(exec==0)||(fetch!=0)` → INSERT）；INSERT/UPDATE exec 结果
///   不判、循环无条件继续（L69948-69950 `FUN_14007a730(); uVar8=uVar8+1;`）——主侧照抄：探针失败视同
///   无行、写入失败仅记日志，批次不中断（break 仅原版 SQL 文本绑定失败支，托管侧无对应态）。
/// </summary>
internal sealed class CWingCoreHandler : IDataHandler
{
    private readonly byte _sub;
    public byte Head => 0x75;
    public byte? SubHead => _sub;
    public string Name => "CWingCore(0x75/" + _sub.ToString("X2") + ")";

    private const int RowSize = 64;

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CWingCoreHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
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
            // 2026-10-24（F1 P1-2）：0x06/0x08 写侧整支原先被 `if (_sub != 0x05) return;` 吞掉 → 按
            // FUN_140067d70(0x06 多核) / FUN_1400686e0(0x08 单核) 各自实装完整 upsert，均无回帧。
            if (_sub == 0x06)
            {
                await SaveWingCoreMultiAsync(b, cancellationToken).ConfigureAwait(false);
                return;
            }
            if (_sub == 0x08)
            {
                await SaveWingCoreSingleAsync(b, cancellationToken).ConfigureAwait(false);
                return;
            }
            if (_sub != 0x05 || b.Length < 56)
            {
                _log.Info($"[{Name}] sub=0x{_sub:X2} no impl, census");
                return;
            }
            long charIdx = BitConverter.ToInt64(b, 48);

            var rows = new List<byte[]>();
            bool ok = true;
            try
            {
                using var conn = _db.Create();
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "SELECT coreSerial, coreType, coreSlot, coreKey, coreInterface, coreItemIndex, coreItemLevel, itemInfo FROM WingCoreItem WHERE lastCharacterIndex=?";
                cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = charIdx });
                using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    var row = new byte[RowSize];
                    // coreSerial i64@0
                    long serial = reader.IsDBNull(0) ? 0 : Convert.ToInt64(reader[0]);
                    System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(row.AsSpan(0, 8), serial);
                    // 4×i32 @8/12/16/20/24 与 @28
                    for (int i = 0; i < 6; i++)
                    {
                        int v = reader.IsDBNull(i + 1) ? -1 : Convert.ToInt32(reader[i + 1]);
                        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(row.AsSpan(8 + i * 4, 4), v);
                    }
                    // itemInfo 25B @32
                    if (!reader.IsDBNull(7))
                    {
                        byte[] info = reader[7] is byte[] bb ? bb : System.Text.Encoding.ASCII.GetBytes(reader[7].ToString() ?? "");
                        Array.Copy(info, 0, row, 32, Math.Min(25, info.Length));
                    }
                    rows.Add(row);
                }
            }
            catch (Exception ex)
            {
                ok = false;
                _log.Warn($"[{Name}] db error: {ex.Message}");
            }

            int bodyLen = 48 + rows.Count * RowSize;
            var resp = new byte[bodyLen];
            resp[0] = 0x38;
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), bodyLen);
            resp[5] = 0xF9; resp[6] = _sub; resp[8] = 0x75;
            CopyEcho(b, resp, 10, 22);
            CopyEcho(b, resp, 24, 31);
            resp[43] = ok ? (byte)0 : (byte)1;
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(44, 4), rows.Count);
            int off = 48;
            foreach (var r in rows) { Array.Copy(r, 0, resp, off, RowSize); off += RowSize; }
            await connection.SendFrameAsDevsAsync(resp, 0x75, _sub, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] query CharacterIndex={charIdx} rows={rows.Count}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] error: {ex.Message}");
        }
        return;
    }

    /// <summary>
    /// 0x75/0x06 多核保存 — FUN_140067d70 逐字复刻（2026-10-24）。
    /// 请求：count(i32)@[36..39]、lastCharacterIndex(i64)@[40..47]、行 64B 自 [48]（循环 uVar8*0x40+0x30）。
    /// 行内布局（函数体参数偏移）：coreSerial(i64)@+0、coreType(i32)@+8、coreSlot@+0xC、coreKey@+0x10、
    /// coreInterface@+0x14、coreItemIndex@+0x18、coreItemLevel(i32)@+0x1C、itemInfo(25B)@+0x20。
    /// 每行：探针 SELECT * … WHERE coreSerial=?（SQLFetch==0 有行）→ 有行 UPDATE / 无行 INSERT；
    /// 探针失败视同无行、INSERT/UPDATE exec 结果不判（原版 L69948 结果不取、循环无条件 ++ 继续）。
    /// </summary>
    private async Task SaveWingCoreMultiAsync(byte[] b, CancellationToken ct)
    {
        if (b.Length < 48) { _log.Warn($"[{Name}] save too short: {b.Length}"); return; }
        int count = BitConverter.ToInt32(b, 36);
        long lastCharacterIndex = BitConverter.ToInt64(b, 40);
        int saved = 0, failed = 0;
        try
        {
            using var conn = _db.Create();
            for (int i = 0; i < count; i++)
            {
                int row = 48 + i * 0x40;
                if (row + 0x40 > b.Length) { _log.Warn($"[{Name}] row {i} beyond packet, stop"); break; }
                bool ok = await UpsertWingCoreRowAsync(conn, BitConverter.ToInt64(b, row),
                    BitConverter.ToInt32(b, row + 8), BitConverter.ToInt32(b, row + 0xC),
                    BitConverter.ToInt32(b, row + 0x10), BitConverter.ToInt32(b, row + 0x14),
                    BitConverter.ToInt32(b, row + 0x18), BitConverter.ToInt32(b, row + 0x1C),
                    b, row + 0x20, lastCharacterIndex, ct).ConfigureAwait(false);
                // 原版 INSERT/UPDATE exec 结果不判、循环无条件继续（L69949 uVar8=uVar8+1）——失败只计数
                if (ok) saved++; else failed++;
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] save error: {ex.Message}");
        }
        _log.Info($"[{Name}] save-multi count={count} lastCharIdx={lastCharacterIndex} saved={saved} failed={failed}");
    }

    /// <summary>
    /// 0x75/0x08 单核保存 — FUN_1400686e0 逐字复刻（2026-10-24）。
    /// 单行字段直接铺在请求里：coreSerial(i64)@40、coreType@48、coreSlot@52、coreKey@56、
    /// coreInterface@60、coreItemIndex@64、coreItemLevel@68、itemInfo(25B)@72、lastCharacterIndex(i64)@104
    /// （函数体参数偏移 0x28/0x30/0x34/0x38/0x3C/0x40/0x44/0x48/0x68）。探针→INSERT/UPDATE 同 0x06。
    /// </summary>
    private async Task SaveWingCoreSingleAsync(byte[] b, CancellationToken ct)
    {
        if (b.Length < 112) { _log.Warn($"[{Name}] save too short: {b.Length}"); return; }
        long serial = BitConverter.ToInt64(b, 40);
        long lastCharacterIndex = BitConverter.ToInt64(b, 104);
        try
        {
            using var conn = _db.Create();
            bool ok = await UpsertWingCoreRowAsync(conn, serial,
                BitConverter.ToInt32(b, 48), BitConverter.ToInt32(b, 52),
                BitConverter.ToInt32(b, 56), BitConverter.ToInt32(b, 60),
                BitConverter.ToInt32(b, 64), BitConverter.ToInt32(b, 68),
                b, 72, lastCharacterIndex, ct).ConfigureAwait(false);
            _log.Info($"[{Name}] save-single serial={serial} lastCharIdx={lastCharacterIndex} ok={ok}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] save error: {ex.Message}");
        }
    }

    /// <summary>
    /// WingCoreItem 全列 upsert（原版 FUN_140067d70/1400686e0 内联 SQL 逐字钉定，2026-10-24）。
    /// 探针：SELECT * FROM WingCoreItem WHERE coreSerial=?；exec 失败/无行（异常视同）→ INSERT，
    /// 有行 → UPDATE。参数序=SQL 列序（headmap 只登了首条 SELECT，勿照抄）；itemInfo 走 varbinary(25)。
    /// 返回 false = INSERT/UPDATE 写入失败（仅计数/记日志用；原版 exec 结果不判、批次不中断）。
    /// </summary>
    private async Task<bool> UpsertWingCoreRowAsync(
        System.Data.IDbConnection conn, long serial,
        int coreType, int coreSlot, int coreKey, int coreInterface, int coreItemIndex, int coreItemLevel,
        byte[] src, int itemInfoOffset, long lastCharacterIndex, CancellationToken ct)
    {
        bool exists;
        try
        {
            using (var probe = (OdbcCommand)conn.CreateCommand())
            {
                probe.CommandText = "SELECT * FROM WingCoreItem WHERE coreSerial=?";
                probe.Parameters.Add(new OdbcParameter("@s", OdbcType.BigInt) { Value = serial });
                using var reader = await probe.ExecuteReaderAsync(ct).ConfigureAwait(false);
                exists = await reader.ReadAsync(ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            // 原版探针 exec 失败 → `(exec==0)||(fetch!=0)` 成立 → 落 INSERT 支（非中断）——照抄
            _log.Warn($"[{Name}] probe serial={serial} error: {ex.Message}, treat as absent -> INSERT");
            exists = false;
        }

        var itemInfo = new byte[25];
        Array.Copy(src, itemInfoOffset, itemInfo, 0, Math.Min(25, src.Length - itemInfoOffset));
        try
        {
            using var cmd = (OdbcCommand)conn.CreateCommand();
            if (exists)
            {
                // UPDATE WingCoreItem SET coreType,coreSlot,coreKey,coreInterface,coreItemIndex,itemInfo,
                //                        lastCharacterIndex,coreItemLevel WHERE coreSerial=? （列序=函数体参数序）
                cmd.CommandText =
                    "UPDATE WingCoreItem SET coreType=?,coreSlot=?,coreKey=?,coreInterface=?,coreItemIndex=?,itemInfo=?,lastCharacterIndex=?,coreItemLevel=? WHERE coreSerial=?";
                AddI(cmd, coreType); AddI(cmd, coreSlot); AddI(cmd, coreKey); AddI(cmd, coreInterface);
                AddI(cmd, coreItemIndex); AddB(cmd, itemInfo); AddL(cmd, lastCharacterIndex); AddI(cmd, coreItemLevel);
                AddL(cmd, serial);
            }
            else
            {
                // INSERT INTO WingCoreItem (coreSerial,coreType,coreSlot,coreKey,coreInterface,coreItemIndex,
                //                           itemInfo,lastCharacterIndex,coreItemLevel) VALUES (?,?,?,?,?,?,?,?,?)
                cmd.CommandText =
                    "INSERT INTO WingCoreItem (coreSerial,coreType,coreSlot,coreKey,coreInterface,coreItemIndex,itemInfo,lastCharacterIndex,coreItemLevel) VALUES (?,?,?,?,?,?,?,?,?)";
                AddL(cmd, serial); AddI(cmd, coreType); AddI(cmd, coreSlot); AddI(cmd, coreKey);
                AddI(cmd, coreInterface); AddI(cmd, coreItemIndex); AddB(cmd, itemInfo);
                AddL(cmd, lastCharacterIndex); AddI(cmd, coreItemLevel);
            }
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] upsert serial={serial} exists={exists} error: {ex.Message}");
            return false;
        }
    }

    private static void AddI(OdbcCommand cmd, int v) =>
        cmd.Parameters.Add(new OdbcParameter("@" + Guid.NewGuid().ToString("N").Substring(0, 8), OdbcType.Int) { Value = v });

    private static void AddL(OdbcCommand cmd, long v) =>
        cmd.Parameters.Add(new OdbcParameter("@" + Guid.NewGuid().ToString("N").Substring(0, 8), OdbcType.BigInt) { Value = v });

    private static void AddB(OdbcCommand cmd, byte[] v) =>
        cmd.Parameters.Add(new OdbcParameter("@" + Guid.NewGuid().ToString("N").Substring(0, 8), OdbcType.VarBinary, 25) { Value = v });

    private static void CopyEcho(byte[] req, byte[] resp, int start, int endInclusive)
    {
        int len = endInclusive - start + 1;
        if (req.Length >= endInclusive + 1)
            Array.Copy(req, start, resp, start, len);
    }
}
