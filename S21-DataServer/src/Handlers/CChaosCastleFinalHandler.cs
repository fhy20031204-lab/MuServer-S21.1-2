using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using System.Text;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CChaosCastleFinal（实装 2026-09-14，替换原 head 级占位）。
/// IDA 还原自主分发器 case 0xE4（按 pkt[6] switch，6 个 sub 全部有 SQL）:
///   0xE4/0x00 读 → sub_14001AAC0: SELECT TOP 50 mName,mRank,mPoint FROM ChaosCastleFinal_Ranking
///       WHERE mCCFType=%d ORDER BY mRank（mCCFType=req[10]）
///       回 812B（帧头由 sub_14001AD80 清零 + 常量 n14942208=0x00E40000、Size=812）:
///         [10]=实际行数 n0x32（≤50） [12+16k]=第 k 行: mName 11B(strncpy_s 0xB/0xA=10 字符+NUL)
///         [12+16k+11]=mRank(u8，列缺失→0xFF，NULL→0) [12+16k+12..15]=mPoint(i32，列缺失→-1，NULL→0)
///         未填行=0（原版 sub_14001AD80 全量清零，非栈残留）；无行→[10]=0 全零行，仍回包
///   0xE4/0x01 写 → EXEC ChaosCastleFinal_Save '%s',%d,%d,%d,%d,%d（Name@10, i32@24/28/32/36, u8@40）无回包
///   0xE4/0x02 读 → EXEC ChaosCastleFinal_GetPermission '%s',%d（Name@16, u8@27）
///       回 20B: [6]=0x02 [12..15]=req[12..15] 回显 [16..19]=结果 i32（无行/失败→-1，有行→atoi 第 1 列）
///   0xE4/0x03 写 → EXEC ChaosCastleFinal_Renew %d（u8@10）无回包
///   0xE4/0x04 写 → EXEC BattleCoreSetChaosCastleSurvivalReward '%s',%d,%d（Name@10, u8@21, u8@22）无回包
///   0xE4/0x05 写 → EXEC BattleCoreSetChaosCastleReward '%s',%d（Name@10, u8@21）无回包
///   其它 sub：原版 default return 1 静默（不注册，交 Census 兜底）。
///   注：0xE4/04 与 0xE7/05、0xE7/04 的 Get/Set 族共用 BattleCore 存储过程（跨族复用，与语义对账 §2.1 一致）。
/// </summary>
internal sealed class CChaosCastleFinalHandler : IDataHandler
{
    private readonly byte _sub;
    public byte Head => 0xE4;
    public byte? SubHead => _sub;
    public string Name => "CChaosCastleFinal(0xE4/0x" + _sub.ToString("X2") + ")";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CChaosCastleFinalHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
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
            case 0x00: await HandleRanking(req, connection, cancellationToken).ConfigureAwait(false); break;
            case 0x01: await ExecSave(req, cancellationToken).ConfigureAwait(false); break;
            case 0x02: await ExecGetPermission(req, connection, cancellationToken).ConfigureAwait(false); break;
            case 0x03: await ExecRenew(req, cancellationToken).ConfigureAwait(false); break;
            case 0x04: await ExecSetSurvivalReward(req, cancellationToken).ConfigureAwait(false); break;
            case 0x05: await ExecSetReward(req, cancellationToken).ConfigureAwait(false); break;
        }
    }

    // ---- 0x00 排行读（回 812B，成功/无行都回包）----
    private async Task HandleRanking(byte[] req, ServerConnection connection, CancellationToken ct)
    {
        if (req.Length < 11) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }
        int ccftype = req[10];
        var rows = new byte[50 * 16];
        int count = 0;
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT TOP 50 mName,mRank,mPoint FROM ChaosCastleFinal_Ranking WHERE mCCFType=? ORDER BY mRank";
            cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.Int) { Value = ccftype });
            using var r = (OdbcDataReader)await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            GbkInit.Ensure();
            while (count < 50 && await r.ReadAsync(ct).ConfigureAwait(false))
            {
                int rowOff = count * 16;
                // mName → 11B 缓冲（strncpy_s(0xB, src, 0xA)：10 字符 + NUL）
                string name = ColName(r, "mName");
                byte[] nb = Encoding.GetEncoding("GBK").GetBytes(name);
                Array.Copy(nb, 0, rows, rowOff, Math.Min(10, nb.Length));
                // mRank：列缺失→-1(0xFF)，NULL→atoi("")=0
                rows[rowOff + 11] = (byte)QueryManagerCodec.ColumnAsInt(r, "mRank");
                // mPoint：列缺失→-1，NULL→0
                BinaryPrimitives.WriteInt32LittleEndian(
                    rows.AsSpan(rowOff + 12, 4), QueryManagerCodec.ColumnAsInt(r, "mPoint"));
                count++;
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        var resp = new byte[812];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), 812);
        resp[5] = 0xF9;
        resp[6] = 0x00;     // n14942208=0x00E40000 → [6]=sub [8]=head
        resp[8] = 0xE4;
        resp[10] = (byte)count;
        Buffer.BlockCopy(rows, 0, resp, 12, rows.Length);
        await connection.SendFrameAsDevsAsync(resp, 0xE4, 0x00, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] ranking mCCFType={ccftype} rows={count}");
    }

    private static string ColName(OdbcDataReader r, string col)
    {
        try
        {
            int i = r.GetOrdinal(col);
            return r.IsDBNull(i) ? "" : Convert.ToString(r[i]) ?? "";
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException)
        {
            return "";                  // 列缺失 → 11 字节全 0（原版 memset 路径）；其余异常交给外层收敛
        }
    }

    // ---- 0x01 存盘（无回包）----
    private async Task ExecSave(byte[] req, CancellationToken ct)
    {
        if (req.Length < 41) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }
        GbkInit.Ensure();
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC ChaosCastleFinal_Save ?, ?, ?, ?, ?, ?";
            cmd.Parameters.Add(QueryManagerCodec.P("@n", OdbcType.VarChar, CharacterCore.ReadStr(req, 10, 14)));
            cmd.Parameters.Add(QueryManagerCodec.P("@d1", OdbcType.Int, BitConverter.ToInt32(req, 24)));
            cmd.Parameters.Add(QueryManagerCodec.P("@d2", OdbcType.Int, BitConverter.ToInt32(req, 28)));
            cmd.Parameters.Add(QueryManagerCodec.P("@d3", OdbcType.Int, BitConverter.ToInt32(req, 32)));
            cmd.Parameters.Add(QueryManagerCodec.P("@d4", OdbcType.Int, BitConverter.ToInt32(req, 36)));
            cmd.Parameters.Add(QueryManagerCodec.P("@b", OdbcType.TinyInt, req[40]));
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            _log.Info($"[{Name}] saved Name={CharacterCore.ReadStr(req, 10, 14)}");
        }
        catch (Exception ex) { _log.Warn($"[{Name}] db error: {ex.Message}"); }
    }

    // ---- 0x02 权限查询（回 20B）----
    private async Task ExecGetPermission(byte[] req, ServerConnection connection, CancellationToken ct)
    {
        if (req.Length < 28) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }
        GbkInit.Ensure();
        int result = -1;    // 原版 [_8_[16] = -1]，fetch 成功才覆写
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC ChaosCastleFinal_GetPermission ?, ?";
            cmd.Parameters.Add(QueryManagerCodec.P("@n", OdbcType.VarChar, CharacterCore.ReadStr(req, 16, 11)));
            cmd.Parameters.Add(QueryManagerCodec.P("@b", OdbcType.TinyInt, req[27]));
            using var r = (OdbcDataReader)await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (await r.ReadAsync(ct).ConfigureAwait(false))
                result = r.IsDBNull(0) ? 0 : Convert.ToInt32(r.GetValue(0));   // atoi(第 1 列)
        }
        catch (Exception ex) { _log.Warn($"[{Name}] db error: {ex.Message}"); }

        var resp = new byte[20];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), 20);
        resp[5] = 0xF9;
        resp[6] = 0x02;     // 14942210=0x00E40002 → [6]=sub [8]=head
        resp[8] = 0xE4;
        Buffer.BlockCopy(req, 12, resp, 12, 4);
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(16, 4), result);
        await connection.SendFrameAsDevsAsync(resp, 0xE4, 0x02, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] permission result={result}");
    }

    private async Task ExecRenew(byte[] req, CancellationToken ct)
    {
        if (req.Length < 11) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC ChaosCastleFinal_Renew ?";
            cmd.Parameters.Add(QueryManagerCodec.P("@b", OdbcType.TinyInt, req[10]));
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            _log.Info($"[{Name}] renewed type={req[10]}");
        }
        catch (Exception ex) { _log.Warn($"[{Name}] db error: {ex.Message}"); }
    }

    private async Task ExecSetSurvivalReward(byte[] req, CancellationToken ct)
    {
        if (req.Length < 23) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }
        GbkInit.Ensure();
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC BattleCoreSetChaosCastleSurvivalReward ?, ?, ?";
            cmd.Parameters.Add(QueryManagerCodec.P("@n", OdbcType.VarChar, CharacterCore.ReadStr(req, 10, 11)));
            cmd.Parameters.Add(QueryManagerCodec.P("@b1", OdbcType.TinyInt, req[21]));
            cmd.Parameters.Add(QueryManagerCodec.P("@b2", OdbcType.TinyInt, req[22]));
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            _log.Info($"[{Name}] set survival reward");
        }
        catch (Exception ex) { _log.Warn($"[{Name}] db error: {ex.Message}"); }
    }

    private async Task ExecSetReward(byte[] req, CancellationToken ct)
    {
        if (req.Length < 22) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }
        GbkInit.Ensure();
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC BattleCoreSetChaosCastleReward ?, ?";
            cmd.Parameters.Add(QueryManagerCodec.P("@n", OdbcType.VarChar, CharacterCore.ReadStr(req, 10, 11)));
            cmd.Parameters.Add(QueryManagerCodec.P("@b", OdbcType.TinyInt, req[21]));
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            _log.Info($"[{Name}] set reward");
        }
        catch (Exception ex) { _log.Warn($"[{Name}] db error: {ex.Message}"); }
    }
}
