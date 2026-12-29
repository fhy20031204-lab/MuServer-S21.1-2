using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// <c>0x0E/01</c> 圣诞老人每日状态（原版 <c>sub_14005C570</c>，2026-10-19 刀：
/// 修「head 级通配吞并有 SQL 的子码」—— 旧实现 <see cref="CharacterHandler"/>(0x0E/*) 只分支
/// <c>0x00 / 0x30 / 0x31</c>，0x01 直接落空）。
///
/// <para><b>原版语义</b>（一手伪码逐行）：</para>
/// <code>
/// SELECT Status, CONVERT(date, RewardDate) AS RewardDate FROM EventSantaClaus WHERE Name=%s
///   ├ 失败/无行 → INSERT INTO EventSantaClaus (Name,Status,RewardDate) VALUES('%s',0,GETDATE())
///   │              ⇒ [43]=0，回 48B
///   └ 命中 → 解析 RewardDate 的 年/月/日
///        ├ != 本地今天 → UPDATE EventSantaClaus SET Status=0, RewardDate=GETDATE() WHERE Name=%s
///        │                ⇒ [43]=0，回 48B
///        └ == 本地今天 → [43]=atoi(Status)（缺列 ⇒ -1，NULL ⇒ 0），回 48B
/// </code>
///
/// <para><b>帧</b>：48B 定长（注意不是 56 —— 原版 <c>n48 = 48</c>），
/// <c>[6]=0x01 [8]=0x0E</c>；<c>[10..11]/[12..22]/[24..31]/[32..42]</c> 回显；
/// <c>[43]</c> = 状态；<c>[44..47]</c> 原版未初始化 ⇒ 0。</para>
/// </summary>
internal sealed class CEventSantaClausHandler : IDataHandler
{
    internal const int FrameSize = 48;

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CEventSantaClausHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public byte Head => 0x0E;
    public byte? SubHead => 0x01;
    public string Name => "CEventSantaClaus(0x0E/01)";

    /// <summary>请求：<c>Name</c> 11B@32（GBK，NUL 截断）；其余为回显区。</summary>
    internal static string ParseName(byte[] req) => CharacterCore.ReadStr(req, 32, 11);

    /// <summary>48B 回帧。原版 <c>v28</c> 只写 <c>[43]</c>，<c>[44..47]</c> 无写者。</summary>
    internal static byte[] BuildFrame(byte[] req, byte status)
    {
        var frame = new byte[FrameSize];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), FrameSize);
        frame[5] = 0xF9;
        frame[6] = 0x01;
        frame[8] = 0x0E;
        CopyEcho(req, frame, 10, 12);   // word@10
        CopyEcho(req, frame, 12, 23);   // qword@12 + dword@19（[23] 原版未写）
        CopyEcho(req, frame, 24, 32);   // qword@24
        CopyEcho(req, frame, 32, 43);   // qword@32 + dword@39
        frame[43] = status;
        // [44..47] 原版未初始化 ⇒ 0
        return frame;
    }

    /// <summary>
    /// 原版「今天是否已领过」判据：把 <c>RewardDate</c> 解析成 年/月/日 与 <c>GetLocalTime</c> 比。
    /// 列缺失 / NULL / 解析失败（<c>sub_140062370 != 3</c>）⇒ 三个字段保持 0 ⇒ **一定重置**。
    /// </summary>
    internal static bool ShouldReset(object? rewardDate, DateTime now)
    {
        DateTime? parsed = rewardDate switch
        {
            null or DBNull => null,
            DateTime dt => dt.Date,
            string s when DateTime.TryParse(s, out DateTime p) => p.Date,
            _ => null,
        };
        return parsed is null || parsed.Value.Date != now.Date;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        if (req.Length < 43)
        {
            _log.Warn($"[{Name}] too short: {req.Length} < 43");
            return;
        }

        string charName = ParseName(req);
        byte status = 0;

        try
        {
            using var conn = _db.Create();

            object? rewardDate = null;
            bool hasRow = false;
            // 跨日比较必须用 DB 的“今天”：RewardDate 由 GETDATE() 写入，进程时区不同会错判。
            DateTime today = DateTime.Now.Date;
            try
            {
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText =
                    "SELECT Status, CONVERT(date, RewardDate) AS RewardDate, CONVERT(date, GETDATE()) AS ServerToday " +
                    "FROM EventSantaClaus WHERE Name=?";
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = charName });
                using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    hasRow = true;
                    try
                    {
                        int ord = reader.GetOrdinal("RewardDate");
                        rewardDate = reader.IsDBNull(ord) ? null : reader.GetValue(ord);
                    }
                    catch
                    {
                        rewardDate = null;   // 列缺失 ⇒ 解析失败 ⇒ 重置（同原版）
                    }
                    try
                    {
                        int ord = reader.GetOrdinal("ServerToday");
                        if (!reader.IsDBNull(ord)) today = Convert.ToDateTime(reader.GetValue(ord)).Date;
                    }
                    catch { /* 计算列缺失 ⇒ 保持进程日期 */ }

                    if (!ShouldReset(rewardDate, today))
                    {
                        status = unchecked((byte)GensFrames.ColInt(reader, "Status"));   // 缺列 -1 → 0xFF，NULL 0
                    }
                }
            }
            catch (Exception ex)
            {
                _log.Warn($"[{Name}] SELECT EventSantaClaus failed: {ex.Message}");
                hasRow = false;
            }

            if (!hasRow)
            {
                try
                {
                    using var cmd = (OdbcCommand)conn.CreateCommand();
                    cmd.CommandText =
                        "INSERT INTO EventSantaClaus (Name,Status,RewardDate) VALUES (?,0,GETDATE())";
                    cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = charName });
                    await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                    status = 0;
                }
                catch (Exception ex)
                {
                    _log.Warn($"[{Name}] INSERT EventSantaClaus failed: {ex.Message}");
                    status = 0;   // 原版 INSERT 失败仍走 LABEL_24（[43]=0）
                }
            }
            else if (ShouldReset(rewardDate, today))
            {
                try
                {
                    using var cmd = (OdbcCommand)conn.CreateCommand();
                    cmd.CommandText =
                        "UPDATE EventSantaClaus SET Status=0, RewardDate=GETDATE() WHERE Name=?";
                    cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = charName });
                    await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _log.Warn($"[{Name}] UPDATE EventSantaClaus failed: {ex.Message}");
                }
                status = 0;
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        byte[] frame = BuildFrame(req, status);
        await connection.SendFrameAsDevsAsync(frame, 0x0E, 0x01, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] Name={charName} status={status}");
    }

    private static void CopyEcho(byte[] req, byte[] frame, int from, int toExcl)
    {
        int n = Math.Min(toExcl, req.Length) - from;
        if (n > 0)
        {
            Buffer.BlockCopy(req, from, frame, from, n);
        }
    }
}
