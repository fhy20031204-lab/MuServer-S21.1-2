using System.Buffers.Binary;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CharacterFamily (P0, 2026-09-05 实装，2026-10-19 按分发器原文重写)。原版 <c>sub_1400296E0</c> case 0xE：
/// <code>
/// 0x0E/0x00: SELECT Status FROM EventLeoTheHelper WHERE Name=@32
///              ├ 无行/失败 → INSERT INTO EventLeoTheHelper (Name,Status) VALUES(@32,0) ⇒ [43]=0
///              └ 有行     → [43]=atoi(Status)（缺列 -1 / NULL 0）
///            **48B** 回帧（原版 `strcpy(_80,"80")` + `*(WORD*)&_80[3]=0` ⇒ [1..4]=48）
/// 0x0E/0x30: SELECT Name FROM EventLeoTheHelper WHERE Name=@23 → 无行 INSERT(Name,Status=@34) / 有行 UPDATE SET Status=@34；**无回帧**
/// 0x0E/0x31: SELECT Name FROM EventSantaClaus  WHERE Name=@23 → 无行 INSERT(Name,Status=@34,RewardDate=GETDATE())
///                                                             / 有行 UPDATE SET Status=@34,RewardDate=GETDATE()；**无回帧**
/// </code>
/// ★ 2026-10-19 刀：<b>0x0E/01 已拆出</b>到 <see cref="CEventSantaClausHandler"/>（原版 <c>sub_14005C570</c>）。
/// 本类只兜 00 / 30 / 31 三个子码。
/// ⚠ 旧实现三处偏差（本轮订正）：① 0x00 回的是 **44B**（原版 48B）；② 0x00 的
/// <c>ExecuteNonQueryAsync</c> 没 await（fire-and-forget 竞态）；③ 30/31 用「UPDATE + @@ROWCOUNT」批处理，
/// 而原版是 **SELECT 探针 → INSERT/UPDATE**，且 0x31 的 UPDATE **必须带 RewardDate=GETDATE()**。
/// </summary>
internal sealed class CharacterHandler : IDataHandler
{
    internal const int LeoFrameSize = 48;

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CharacterHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public byte Head => 0x0E;
    public byte? SubHead => null; // 族处理器（00 / 30 / 31；01 走精确键）
    public string Name => "CharacterFamily(0x0E/*)";

    /// <summary>0x0E/00 的 48B 回帧：回显 + [43]=Status；[44..47] 原版未初始化 ⇒ 0。</summary>
    internal static byte[] BuildLeoFrame(byte[] req, byte status)
    {
        var frame = new byte[LeoFrameSize];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), LeoFrameSize);
        frame[5] = 0xF9;
        frame[6] = 0x00;
        frame[8] = 0x0E;
        CopyEcho(req, frame, 10, 12);
        CopyEcho(req, frame, 12, 23);
        CopyEcho(req, frame, 24, 32);
        CopyEcho(req, frame, 32, 43);
        frame[43] = status;
        return frame;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        byte sub = obs.SubHead ?? 0x00;
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{sub:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] b = packet.ToArray();

        try
        {
            using var conn = _db.Create();
            if (sub == 0x00)
            {
                if (b.Length < LeoFrameSize) { _log.Warn($"[{Name}] too short: {b.Length}"); return; }
                string name = CharacterCore.ReadStr(b, 32, 11);
                byte status = 0;
                bool hasRow = false;

                try
                {
                    using var sel = (OdbcCommand)conn.CreateCommand();
                    sel.CommandText = "SELECT Status FROM EventLeoTheHelper WHERE Name=?";
                    AddP(sel, name, OdbcType.VarChar);
                    using var reader = await sel.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        hasRow = true;
                        int ord = 0;
                        status = reader.IsDBNull(ord) ? (byte)0 : unchecked((byte)Convert.ToInt32(reader.GetValue(ord)));
                    }
                }
                catch (Exception ex)
                {
                    _log.Warn($"[{Name}] SELECT Leo failed: {ex.Message}");
                    hasRow = false;
                }

                if (!hasRow)
                {
                    try
                    {
                        using var ins = (OdbcCommand)conn.CreateCommand();
                        ins.CommandText = "INSERT INTO EventLeoTheHelper (Name,Status) VALUES (?,0)";
                        AddP(ins, name, OdbcType.VarChar);
                        await ins.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        _log.Warn($"[{Name}] INSERT Leo failed: {ex.Message}");
                    }
                    status = 0;   // 原版 INSERT 后 [43]=0
                }

                byte[] frame = BuildLeoFrame(b, status);
                await connection.SendFrameAsDevsAsync(frame, 0x0E, 0x00, cancellationToken).ConfigureAwait(false);
                _log.Info($"[{Name}] LeoTheHelper Name={name} Status={status}");
                return;
            }

            if (sub == 0x30 || sub == 0x31)
            {
                if (b.Length < 35) { _log.Warn($"[{Name}] too short: {b.Length}"); return; }
                string name = CharacterCore.ReadStr(b, 23, 11);
                byte status = b[34];
                string table = sub == 0x30 ? "EventLeoTheHelper" : "EventSantaClaus";

                bool hasRow = false;
                try
                {
                    using var sel = (OdbcCommand)conn.CreateCommand();
                    sel.CommandText = $"SELECT Name FROM {table} WHERE Name=?";
                    AddP(sel, name, OdbcType.VarChar);
                    using var reader = await sel.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    hasRow = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _log.Warn($"[{Name}] SELECT {table} failed: {ex.Message}");
                    hasRow = false;
                }

                try
                {
                    using var cmd = (OdbcCommand)conn.CreateCommand();
                    if (hasRow)
                    {
                        cmd.CommandText = sub == 0x30
                            ? "UPDATE EventLeoTheHelper SET Status=? WHERE Name=?"
                            : "UPDATE EventSantaClaus SET Status=?,RewardDate=GETDATE() WHERE Name=?";
                        AddP(cmd, status, OdbcType.TinyInt);
                        AddP(cmd, name, OdbcType.VarChar);
                    }
                    else
                    {
                        cmd.CommandText = sub == 0x30
                            ? "INSERT INTO EventLeoTheHelper (Name,Status) VALUES (?,?)"
                            : "INSERT INTO EventSantaClaus (Name,Status,RewardDate) VALUES (?,?,GETDATE())";
                        AddP(cmd, name, OdbcType.VarChar);
                        AddP(cmd, status, OdbcType.TinyInt);
                    }
                    await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _log.Warn($"[{Name}] {(hasRow ? "UPDATE" : "INSERT")} {table} failed: {ex.Message}");
                }

                _log.Info($"[{Name}] {table} Name={name} Status={status} ({(hasRow ? "UPDATE" : "INSERT")})");
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    private static void CopyEcho(byte[] req, byte[] frame, int from, int toExcl)
    {
        int n = Math.Min(toExcl, req.Length) - from;
        if (n > 0)
        {
            Buffer.BlockCopy(req, from, frame, from, n);
        }
    }

    private static void AddP(OdbcCommand cmd, object v, OdbcType t) =>
        cmd.Parameters.Add(new OdbcParameter("@" + Guid.NewGuid().ToString("N").Substring(0, 8), t) { Value = v });
}
