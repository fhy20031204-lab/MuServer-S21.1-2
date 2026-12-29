using System.Buffers.Binary;
using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CMonsterSoulConverter（实装 2026-09-14，A 档收尾，替换 head 级占位与 0x01/0x05 回显模板）。
/// IDA 还原自主分发器 case 0xF2（按 pkt[6] 四分支；其它 sub 静默 return 1）:
///
///   sub 0x01 查询 → sub_140058AC0（回包 20B 或 20+64n）:
///     SELECT * FROM MonsterSoulConverterWeeklyPurchases WHERE CharacterIndex=req[40..47](i64)
///       无行/失败 → INSERT (Account=str@12, Name=str@23, 0, CharacterIndex) → purchases=0
///       有行 → purchases=atoi(CurrentlyPurchases)（缺列→-1，NULL→0）
///     SELECT * FROM MonsterSoulConverterItem WHERE CharacterIndex=… 逐行打包 64B:
///       [0..3]=MonsterSoulLevel [4..7]=MonsterSoulItemIndex [8]=MonsterSoulSlot(char)
///       [9..11]=原版栈残留→0 [12..15]=MonsterSoulSerial [16..47]=hex解码(MonsterSoulMissionInfo,32B)
///       [48]=MonsterMissionState(char) [49..55]=原版栈残留→0 [56..63]=ExpireTime(atoi64)
///       （atoi/atoi64 列缺失→-1，NULL→0；v40/v41/v46/v47/v48 无赋值=残留→0）
///     回包头: [1..4]=20+64n [6]=0x01 [10..11]=req 回显 [12..15]=purchases [16..17]=打包条数(u16) [18..19]=残留→0
///     真帧对照（4 组捕获）：无条目时 20B，[18..19] 原版恒 FF（残留）→ 约定写 0
///
///   sub 0x02 落盘 → 不回包:
///     UPDATE MonsterSoulConverterWeeklyPurchases SET CurrentlyPurchases=req[32..35] WHERE CharacterIndex=req[40..47]
///     DELETE FROM MonsterSoulConverterItem WHERE CharacterIndex=req[40..47]
///     条目数=req[36..37](u16)，条目 64B 步长自 [48]:
///       INSERT INTO MonsterSoulConverterItem (Account,Name,MonsterSoulLevel,MonsterSoulItemIndex,MonsterSoulSlot,
///         MonsterSoulSerial,MonsterSoulMissionInfo,MonsterMissionState,ExpireTime,CharacterIndex)
///       VALUES (str@10, str@21, i32@48+64i, i32@52+64i, u8@56+64i, i32@60+64i, blob32@64+64i, u8@96+64i, i64@104+64i, i64@40)
///
///   sub 0x05 死亡经验恢复读 → sub_1400268A0（回包恒 208B）:
///     SELECT * FROM DeathExpRecovery WHERE CharacterIndex=req[48..55]
///       无行 → flag=1（cnt/lastTime 为原版残留→0，list=全 0）
///       有行 → flag=0，cnt=atoi(FreeRecoveryUseCnt)，lastTime=atoi64(FreeRecoveryUseLastTime)（缺列→-1），
///              list=hex解码(RecoveryList,160B)（缺列→memset 0）
///     回包: [10..11]+[12..22]+[24..31]=req 回显（[23] 残留→0，真帧实测该字节原版=FF）
///       [32]=flag [33..35]=残留→0 [36..39]=cnt [40..47]=lastTime [48..207]=list
///
///   sub 0x06 死亡经验恢复写 → sub_140026B70（不回包）:
///     probe SELECT * FROM DeathExpRecovery WHERE CharacterIndex=req[48..55]
///       无行 → INSERT (Account=str@12, Name=str@32, CharacterIndex=i64@48, cnt=i32@56, lastTime=i64@64,
///              RecoveryList=零 blob 160B——注意是全 0，非包内数据)
///       有行 → UPDATE SET cnt=i32@56, lastTime=i64@64, RecoveryList=blob160@72 WHERE CharacterIndex=i64@48
/// </summary>
internal sealed class CMonsterSoulConverterHandler : IDataHandler
{
    public byte Head => 0xF2;
    public byte? SubHead => null;
    public string Name => "CMonsterSoulConverter(0xF2)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CMonsterSoulConverterHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        GbkInit.Ensure();

        switch (obs.SubHead)
        {
            case 0x01: await Query(req, connection, cancellationToken).ConfigureAwait(false); break;
            case 0x02: await Save(req, cancellationToken).ConfigureAwait(false); break;
            case 0x05: await DeathExpRead(req, connection, cancellationToken).ConfigureAwait(false); break;
            case 0x06: await DeathExpWrite(req, cancellationToken).ConfigureAwait(false); break;
            // 其它 sub：原版静默 return 1
        }
    }

    // ---- sub 0x01 查询（动态回包）----
    private async Task Query(byte[] req, ServerConnection connection, CancellationToken ct)
    {
        if (req.Length < 48) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }
        long characterIndex = BitConverter.ToInt64(req, 40);
        int purchases = 0;
        var entries = new List<byte[]>();
        try
        {
            using var conn = _db.Create();
            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                cmd.CommandText = "SELECT * FROM MonsterSoulConverterWeeklyPurchases WHERE CharacterIndex=?";
                cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
                using var r = (OdbcDataReader)await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                if (!await r.ReadAsync(ct).ConfigureAwait(false))
                {
                    using var ins = (OdbcCommand)conn.CreateCommand();
                    ins.CommandText = "INSERT INTO MonsterSoulConverterWeeklyPurchases (Account,Name,CurrentlyPurchases,CharacterIndex) VALUES (?,?,0,?)";
                    ins.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = CharacterCore.ReadStr(req, 12, 11) });
                    ins.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = CharacterCore.ReadStr(req, 23, 11) });
                    ins.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
                    await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
                else purchases = QueryManagerCodec.ColumnAsInt(r, "CurrentlyPurchases");
            }

            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                cmd.CommandText = "SELECT * FROM MonsterSoulConverterItem WHERE CharacterIndex=?";
                cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
                using var r = (OdbcDataReader)await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await r.ReadAsync(ct).ConfigureAwait(false))
                {
                    var e = new byte[64];
                    BinaryPrimitives.WriteInt32LittleEndian(e.AsSpan(0, 4), QueryManagerCodec.ColumnAsInt(r, "MonsterSoulLevel"));
                    BinaryPrimitives.WriteInt32LittleEndian(e.AsSpan(4, 4), QueryManagerCodec.ColumnAsInt(r, "MonsterSoulItemIndex"));
                    e[8] = (byte)QueryManagerCodec.ColumnAsInt(r, "MonsterSoulSlot");
                    // [9..11] 原版栈残留 → 0
                    BinaryPrimitives.WriteInt32LittleEndian(e.AsSpan(12, 4), QueryManagerCodec.ColumnAsInt(r, "MonsterSoulSerial"));
                    var mi = new byte[32];
                    QueryManagerCodec.HexDecodeColumn(r, "MonsterSoulMissionInfo", mi); // 缺列→全0
                    Buffer.BlockCopy(mi, 0, e, 16, 32);                                // [16..47]
                    e[48] = (byte)QueryManagerCodec.ColumnAsInt(r, "MonsterMissionState");
                    // [49..55] 原版栈残留 → 0
                    BinaryPrimitives.WriteInt64LittleEndian(e.AsSpan(56, 8), Atoi64Col(r, "ExpireTime"));
                    entries.Add(e);
                }
            }
        }
        catch (Exception ex) { _log.Warn($"[{Name}] db error: {ex.Message}"); }

        int total = 20 + entries.Count * 64;
        var resp = new byte[total];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), total);
        resp[5] = 0xF9;
        resp[6] = 0x01;                              // 15859713=0x00F20001
        resp[8] = 0xF2;
        Buffer.BlockCopy(req, 10, resp, 10, 2);
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(12, 4), purchases);
        BinaryPrimitives.WriteUInt16LittleEndian(resp.AsSpan(16, 2), (ushort)entries.Count);
        // [18..19] 原版残留（真帧恒 FF）→ 0
        for (int i = 0; i < entries.Count; i++)
            Buffer.BlockCopy(entries[i], 0, resp, 20 + i * 64, 64);
        await connection.SendFrameAsDevsAsync(resp, 0xF2, 0x01, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] query CharacterIndex={characterIndex} purchases={purchases} items={entries.Count}");
    }

    private static long Atoi64Col(OdbcDataReader r, string col)
    {
        int o;
        try { o = r.GetOrdinal(col); }
        catch { return -1; }
        return r.IsDBNull(o) ? 0 : Convert.ToInt64(r.GetValue(o));
    }

    // ---- sub 0x02 落盘（不回包）----
    private async Task Save(byte[] req, CancellationToken ct)
    {
        if (req.Length < 112) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }
        string account = CharacterCore.ReadStr(req, 10, 11);
        string name = CharacterCore.ReadStr(req, 21, 11);
        ushort count = BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(36, 2));
        long characterIndex = BitConverter.ToInt64(req, 40);
        try
        {
            using var conn = (DbConnection)_db.Create();
            using var tx = conn.BeginTransaction();
            using (var cmd = (DbCommand)conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE MonsterSoulConverterWeeklyPurchases SET CurrentlyPurchases=? WHERE CharacterIndex=?";
                cmd.Parameters.Add(new OdbcParameter("@p", OdbcType.Int) { Value = BitConverter.ToInt32(req, 32) });
                cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            using (var cmd = (DbCommand)conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "DELETE FROM MonsterSoulConverterItem WHERE CharacterIndex=?";
                cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            for (int i = 0; i < count; i++)
            {
                int o = 48 + 64 * i;
                if (o + 64 > req.Length) break;       // 条目步长 64B：Level@o ItemIndex@o+4 Slot@o+8 Serial@o+12 MissionInfo@o+16(32B) State@o+48 Expire@o+56
                var blob = new byte[32];
                Buffer.BlockCopy(req, 64 + 64 * i, blob, 0, 32);
                using var cmd = (DbCommand)conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO MonsterSoulConverterItem (Account,Name,MonsterSoulLevel,MonsterSoulItemIndex,MonsterSoulSlot," +
                    "MonsterSoulSerial,MonsterSoulMissionInfo,MonsterMissionState,ExpireTime,CharacterIndex) VALUES (?,?,?,?,?,?,?,?,?,?)";
                cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
                cmd.Parameters.Add(new OdbcParameter("@l", OdbcType.Int) { Value = BitConverter.ToInt32(req, o) });
                cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.Int) { Value = BitConverter.ToInt32(req, o + 4) });
                cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.TinyInt) { Value = req[o + 8] });
                cmd.Parameters.Add(new OdbcParameter("@sr", OdbcType.Int) { Value = BitConverter.ToInt32(req, o + 12) });
                // 列型是 varbinary(32)，原版按 SQL_C_BINARY + 显式长度 32 绑定 ⇒ 内含 0x00/≥0x80 原样入库。
                // ⚠ 这里曾写 OdbcType.VarChar：System.Data.Odbc 对 VarChar 期望 string/char[]，
                //   交 byte[] 会在 ExecuteNonQuery 当场抛 InvalidCastException
                //   （真库实测 `Unable to cast object of type 'System.Byte[]' to type 'System.Char[]'`），
                //   而本支已单事务 ⇒ 异常把 UPDATE/DELETE 一起回滚，0xF2/02 在真 SQL Server 上零写入。
                //   NativeAB `f2-02` 用含 0x00/0x80/0xFF 的 32B 探针钉住这里的绑定型。
                cmd.Parameters.Add(new OdbcParameter("@mi", OdbcType.VarBinary, 32) { Value = blob });
                cmd.Parameters.Add(new OdbcParameter("@st", OdbcType.TinyInt) { Value = req[o + 48] });
                cmd.Parameters.Add(new OdbcParameter("@e", OdbcType.BigInt) { Value = BitConverter.ToInt64(req, o + 56) });
                cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            tx.Commit();
            _log.Info($"[{Name}] saved purchases cnt={count} CharacterIndex={characterIndex}");
        }
        catch (Exception ex) { _log.Warn($"[{Name}] db error: {ex.Message}"); }
    }

    // ---- sub 0x05 死亡经验恢复读（208B 恒发）----
    private async Task DeathExpRead(byte[] req, ServerConnection connection, CancellationToken ct)
    {
        if (req.Length < 56) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }
        long characterIndex = BitConverter.ToInt64(req, 48);
        byte flag;
        int cnt = 0;
        long lastTime = 0;
        var list = new byte[160];
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT * FROM DeathExpRecovery WHERE CharacterIndex=?";
            cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
            using var r = (OdbcDataReader)await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await r.ReadAsync(ct).ConfigureAwait(false))
            {
                flag = 1;                              // 无行：cnt/lastTime 原版残留 → 0
            }
            else
            {
                flag = 0;
                cnt = QueryManagerCodec.ColumnAsInt(r, "FreeRecoveryUseCnt");
                lastTime = QueryManagerCodec.ColumnAsInt64(r, "FreeRecoveryUseLastTime");
                // 原版 SQLBindParameter 用 SQL_C_BINARY(-2)/SQL_VARBINARY(-3) 绑定 160B
                // ⇒ RecoveryList 是原始字节，不是十六进制文本（与 CDeathPenaltyEXPRecoveryHandler 一致）。
                try
                {
                    int ord = r.GetOrdinal("RecoveryList");
                    if (!r.IsDBNull(ord) && r.GetValue(ord) is byte[] blob)
                        Array.Copy(blob, list, Math.Min(160, blob.Length));
                }
                catch { /* 缺列 → 保持全 0 */ }
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
            flag = 0;
        }

        var resp = new byte[208];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), 208);
        resp[5] = 0xF9;
        resp[6] = 0x05;                              // 15859717=0x00F20005
        resp[8] = 0xF2;
        Buffer.BlockCopy(req, 10, resp, 10, 13);     // [10..22]
        // [23] 原版残留（真帧=FF）→ 0
        Buffer.BlockCopy(req, 24, resp, 24, 8);      // [24..31]
        resp[32] = flag;
        // [33..35] 原版残留 → 0
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(36, 4), cnt);
        BinaryPrimitives.WriteInt64LittleEndian(resp.AsSpan(40, 8), lastTime);
        Buffer.BlockCopy(list, 0, resp, 48, 160);
        await connection.SendFrameAsDevsAsync(resp, 0xF2, 0x05, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] deathExp read CharacterIndex={characterIndex} flag={flag} cnt={cnt}");
    }

    // ---- sub 0x06 死亡经验恢复写（不回包）----
    private async Task DeathExpWrite(byte[] req, CancellationToken ct)
    {
        if (req.Length < 232) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }
        string account = CharacterCore.ReadStr(req, 12, 11);
        string name = CharacterCore.ReadStr(req, 32, 11);
        long characterIndex = BitConverter.ToInt64(req, 48);
        int cnt = BitConverter.ToInt32(req, 56);
        long lastTime = BitConverter.ToInt64(req, 64);
        var list = new byte[160];
        Buffer.BlockCopy(req, 72, list, 0, 160);
        try
        {
            using var conn = _db.Create();
            bool exists;
            using (var chk = (OdbcCommand)conn.CreateCommand())
            {
                chk.CommandText = "SELECT * FROM DeathExpRecovery WHERE CharacterIndex=?";
                chk.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
                using var r = (OdbcDataReader)await chk.ExecuteReaderAsync(ct).ConfigureAwait(false);
                exists = await r.ReadAsync(ct).ConfigureAwait(false);
            }
            using var cmd = (OdbcCommand)conn.CreateCommand();
            if (exists)
            {
                cmd.CommandText = "UPDATE DeathExpRecovery SET FreeRecoveryUseCnt=?,FreeRecoveryUseLastTime=?,RecoveryList=? WHERE CharacterIndex=?";
                cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.Int) { Value = cnt });
                cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.BigInt) { Value = lastTime });
                cmd.Parameters.Add(new OdbcParameter("@l", OdbcType.VarBinary, 160) { Value = list });
                cmd.Parameters.Add(new OdbcParameter("@c2", OdbcType.BigInt) { Value = characterIndex });
            }
            else
            {
                var zeros = new byte[160];           // 原版 INSERT 绑定全 0 blob（memset 后 bind），非包内数据
                cmd.CommandText = "INSERT INTO DeathExpRecovery (Account,Name,CharacterIndex,FreeRecoveryUseCnt,FreeRecoveryUseLastTime,RecoveryList) VALUES (?,?,?,?,?,?)";
                cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
                cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
                cmd.Parameters.Add(new OdbcParameter("@c3", OdbcType.Int) { Value = cnt });
                cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.BigInt) { Value = lastTime });
                cmd.Parameters.Add(new OdbcParameter("@l", OdbcType.VarBinary, 160) { Value = zeros });
            }
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            _log.Info($"[{Name}] deathExp write CharacterIndex={characterIndex} exists={exists}");
        }
        catch (Exception ex) { _log.Warn($"[{Name}] db error: {ex.Message}"); }
    }
}
