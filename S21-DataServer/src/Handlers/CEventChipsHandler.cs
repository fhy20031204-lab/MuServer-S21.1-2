using System.Buffers.Binary;
using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CEventChips（实装 2026-09-14，A 档手工项）。IDA 还原自主分发器 case 0xEE（按 pkt[6] 四分支）:
///   sub 0x01 查询 → sub_140047310: SELECT EventChips,Check_Code,MuttoNumber FROM T_MU2003_EVENT
///       WHERE AccountID='%s'（str@16）
///       无行 → INSERT INTO T_MU2003_EVENT (AccountID) VALUES → 成功则 chips=0/mutto=0
///       有行 → Check_Code 缺失或 atoi≠0 → chips=0；否则 chips=atoi(EventChips)（缺失→-1，NULL→0）
///             MuttoNumber 查找用原版字符串 "MuttonNumber"（拼写与真列名 MuttoNumber 不符，
///             stricmp 永不命中 → mutto 恒 -1，照抄勿"修正"；★ 已由 A/B `ee-01-chips` 证实：
///             两侧 [32..35] 逐位相同 = FF FF FF FF，库里 MuttoNumber 实值为 7）
///       ★ 回帧 [10..11] 在原版查询命中支是**未初始化栈残留**（实测 5 进程恒 FF FF，但伪码
///         `sub_140047310` 里那两个栈槽只在建行支被赋值，且同族 0xEE/02 的 [10..11] 实测是 00 00）
///         ⇒ 本实现保持 0、不复制 FF（判据见总账 §三），对拍该位不收窗。
///       回包恒发 36B: [6]=0x01 [12..15]=req 回显 [16..26]=req[16..26] 回显
///         [27]=状态(1=SELECT/INSERT 成功) [28..29]=chips(i16) [32..35]=mutto(i32)
///   sub 0x02 自增 → UPDATE T_MU2003_EVENT SET EventChips=EventChips+1 WHERE AccountID(str@17) 成功才
///       SELECT EventChips → 有行 chips=atoi（缺列→-1），flag=1
///       回包恒发 32B: [6]=0x02 [12..15]=req 回显 [16]=req[16] [17..27]=req[17..27] 回显
///         [28]=flag [30..31]=chips(i16)
///   sub 0x06 血堡石 → UPDATE T_BLOOD_CASTLE SET StoneCount=StoneCount+1 WHERE AccountID(str@17) 成功才
///       SELECT StoneCount → 有行 count=atoi（缺列→-1），flag=1（count≠-1 时）
///       回包恒发 36B: [6]=0x06 [12..15]=req 回显 [16..27]=req[16..27] 回显 [28]=flag [32..35]=count(i32)
///       ★ A/B 已证（2026-11-01，三支 `ee-06-missing`/`ee-06-norow`/`ee-06-row`，整帧 36B 无收位）：
///         发行备份恢复出的库里**根本没有** `T_BLOOD_CASTLE`（探针 tableBefore 实测 `BLOOD=0`，线上
///         MuOnline 脚本也只有 `RankingBloodCastle`）⇒ 本部署的真实路径是「SQL 全抛」那支，而原版此时
///         **仍回 36B 且 [28]=0、[32..35]=0**（与我方 catch 后照发一致，两侧逐字节相同）；
///         有表无行 ⇒ 同形状；有表有行 ⇒ [28]=1、count=Seed+1（写腿真的落库）。
///         后两支的表是夹具守卫建的 ⇒ 账面只称「同表同列可比较」，不称原厂 DDL。
///       ⚠ 本 sub 的 [10..11] 入窗未收位，2 个独立进程实测与原版同为 `00 00`（样本还不够，尚不构成
///         「稳定」结论）—— 与 sub 0x01 那两支的 `FF FF` 栈残留不是同一位，不得互相套用结论。
///   sub 0x20 清零 → SELECT EventChips WHERE AccountID(str@10) **成功才** UPDATE … SET EventChips=0
///       （反直觉写法，照抄勿"修正"）→ **不回包**
///   其它 sub：原版静默 return 1。
///   底稿（0xEE家族实装底稿_2026-09-12）的 "0xEE/0x20" 编号与本 case 实际 sub 对应关系已对齐：
///     底稿 0x20=清零流、0x06=血堡流，另有 sub1/2 两流，四支全数在此实装。
/// </summary>
internal sealed class CEventChipsHandler : IDataHandler
{
    public byte Head => 0xEE;
    public byte? SubHead => null;
    public string Name => "CEventChips(0xEE)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CEventChipsHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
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
            case 0x02: await Increment(req, connection, cancellationToken).ConfigureAwait(false); break;
            case 0x06: await BloodStone(req, connection, cancellationToken).ConfigureAwait(false); break;
            case 0x20: await Clear(req, cancellationToken).ConfigureAwait(false); break;
            // 其它 sub：原版静默 return 1
        }
    }

    private static int AtoiCol(DbDataReader r, string col)
    {
        int o;
        try { o = r.GetOrdinal(col); }
        catch { return -1; }
        return r.IsDBNull(o) ? 0 : Convert.ToInt32(r.GetValue(o));
    }

    /// <summary>原版 EGAnsRegEventChipInfo：仅当 chips != -1（列缺失）才置成功位。</summary>
    internal static byte IncrementFlag(short chips) => chips == -1 ? (byte)0 : (byte)1;

    // ---- sub 0x01 查询（36B 恒发）----
    private async Task Query(byte[] req, ServerConnection connection, CancellationToken ct)
    {
        if (req.Length < 27) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }
        string account = CharacterCore.ReadStr(req, 16, 11);
        byte flag = 0;
        short chips = 0;
        int mutto = 0;
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT EventChips, Check_Code, MuttoNumber FROM T_MU2003_EVENT WHERE AccountID=?";
            cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
            using var r = (OdbcDataReader)await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await r.ReadAsync(ct).ConfigureAwait(false))
            {
                // ODBC 单连接无 MARS：先释放 reader 再 INSERT，否则首账号建行失败。
                r.Dispose();
                using var ins = (OdbcCommand)conn.CreateCommand();
                ins.CommandText = "INSERT INTO T_MU2003_EVENT (AccountID) VALUES (?)";
                ins.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                flag = 1;                            // INSERT 成功 → v20=1, chips/mutto=0
            }
            else
            {
                int checkCode;
                try { checkCode = AtoiCol(r, "Check_Code"); }
                catch { checkCode = -1; }
                if (checkCode == 0) chips = (short)AtoiCol(r, "EventChips");   // 缺列→-1，NULL→0
                else chips = 0;
                mutto = AtoiCol(r, "MuttonNumber");  // 原版拼写笔误：与真列名 MuttoNumber 永不匹配 → 恒 -1
                flag = 1;
            }
        }
        catch (Exception ex) { _log.Warn($"[{Name}] db error: {ex.Message}"); }

        var resp = new byte[36];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), 36);
        resp[5] = 0xF9;
        resp[6] = 0x01;                              // 15597569=0x00EE0001
        resp[8] = 0xEE;
        Buffer.BlockCopy(req, 12, resp, 12, 4);
        Buffer.BlockCopy(req, 16, resp, 16, 11);     // AccountID 回显
        resp[27] = flag;
        BinaryPrimitives.WriteInt16LittleEndian(resp.AsSpan(28, 2), chips);
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(32, 4), mutto);
        await connection.SendFrameAsDevsAsync(resp, 0xEE, 0x01, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] query Account={account} flag={flag} chips={chips} mutto={mutto}");
    }

    // ---- sub 0x02 自增（32B 恒发）----
    private async Task Increment(byte[] req, ServerConnection connection, CancellationToken ct)
    {
        if (req.Length < 28) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }
        string account = CharacterCore.ReadStr(req, 17, 11);
        byte flag = 0;
        short chips = 0;
        try
        {
            using var conn = (DbConnection)_db.Create();
            using (var cmd = (DbCommand)conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE T_MU2003_EVENT SET EventChips = EventChips + 1 WHERE AccountID = ?";
                cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            using (var cmd = (DbCommand)conn.CreateCommand())
            {
                cmd.CommandText = "SELECT EventChips FROM T_MU2003_EVENT WHERE AccountID=?";
                cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                using var r = (DbDataReader)await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                if (await r.ReadAsync(ct).ConfigureAwait(false))
                {
                    chips = (short)AtoiCol(r, "EventChips");
                    flag = IncrementFlag(chips);
                }
            }
        }
        catch (Exception ex) { _log.Warn($"[{Name}] db error: {ex.Message}"); }

        var resp = new byte[32];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), 32);
        resp[5] = 0xF9;
        resp[6] = 0x02;                              // 15597570=0x00EE0002
        resp[8] = 0xEE;
        Buffer.BlockCopy(req, 12, resp, 12, 4);
        Buffer.BlockCopy(req, 16, resp, 16, 12);     // [16]=req[16] + [17..27]=req[17..27]
        resp[28] = flag;
        BinaryPrimitives.WriteInt16LittleEndian(resp.AsSpan(30, 2), chips);
        await connection.SendFrameAsDevsAsync(resp, 0xEE, 0x02, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] increment Account={account} flag={flag} chips={chips}");
    }

    // ---- sub 0x06 血堡石自增（36B 恒发）----
    private async Task BloodStone(byte[] req, ServerConnection connection, CancellationToken ct)
    {
        if (req.Length < 28) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }
        string account = CharacterCore.ReadStr(req, 17, 11);
        byte flag = 0;
        int count = 0;
        try
        {
            using var conn = _db.Create();
            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE T_BLOOD_CASTLE SET StoneCount = StoneCount + 1 WHERE AccountID = ?";
                cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                cmd.CommandText = "SELECT StoneCount FROM T_BLOOD_CASTLE WHERE AccountID=?";
                cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                using var r = (OdbcDataReader)await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                if (await r.ReadAsync(ct).ConfigureAwait(false))
                {
                    count = AtoiCol(r, "StoneCount");   // 缺列→-1，NULL→0
                    if (count != -1) flag = 1;
                }
            }
        }
        catch (Exception ex) { _log.Warn($"[{Name}] db error: {ex.Message}"); }

        var resp = new byte[36];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), 36);
        resp[5] = 0xF9;
        resp[6] = 0x06;                              // 15597574=0x00EE0006
        resp[8] = 0xEE;
        Buffer.BlockCopy(req, 12, resp, 12, 4);
        Buffer.BlockCopy(req, 16, resp, 16, 12);     // [16..27] 回显
        resp[28] = flag;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(32, 4), count);
        await connection.SendFrameAsDevsAsync(resp, 0xEE, 0x06, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] stone Account={account} flag={flag} count={count}");
    }

    // ---- sub 0x20 清零（SELECT 成功才 UPDATE，不回包）----
    private async Task Clear(byte[] req, CancellationToken ct)
    {
        if (req.Length < 21) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }
        string account = CharacterCore.ReadStr(req, 10, 11);
        try
        {
            using var conn = _db.Create();
            bool ok;
            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                cmd.CommandText = "SELECT EventChips FROM T_MU2003_EVENT WHERE AccountID=?";
                cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                using var r = (OdbcDataReader)await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                ok = true;                            // 原版只判 DS_SQLExec 返回值（执行成功即可，不查行数）
            }
            if (ok)
            {
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "UPDATE T_MU2003_EVENT SET EventChips=0 WHERE AccountID=?";
                cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            _log.Info($"[{Name}] cleared Account={account} ok={ok}");
        }
        catch (Exception ex) { _log.Warn($"[{Name}] db error: {ex.Message}"); }
    }
}
