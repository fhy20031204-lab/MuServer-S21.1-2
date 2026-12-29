using System.Data.Common;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CPlayTimeEvent (P1, 实装 2026-09-05)。★ 2026-10-24（P0-7，G4）把 0x54 从 0x52 的 56B 构帧里拆出：
///
/// <list type="bullet">
/// <item><b>0x52</b>（<c>sub_140061560</c>）：定长 **56B** ——
///   <c>SELECT roundPlay,roundComplete,accumulateTime,rewardState FROM PlayTimeEvent WHERE CharacterIndex=req[40..47]</c>；
///   回帧 <c>[10..20]=req[10..20]</c>、<c>[32..35]=req[32..35]</c>、<c>[36]=notFound</c>、
///   <c>[37]=roundPlay</c>、<c>[38]=roundComplete</c>、<c>[40..47]=accumulateTime</c>、<c>[48]=rewardState</c>。</item>
/// <item><b>0x54</b>（<c>sub_140061870</c>）：定长 **40B** + 四态状态机（旧实现共用 56B ⇒ 多 16B 且状态语义丢失）：
///   <code>
///   [10..20]=req[10..20] 回显  [32..35]=req[32..35] 回显  [36]=状态码
///   状态码：1=无行/SQL失败 · 2=roundComplete==0（未完成） · 3=已完成未领奖
///          · 0=已完成且已领 ⇒ 顺带 UPDATE rewardState=0（原版同拍写回）
///   </code></item>
/// </list>
///
/// ★ 2026-11-04（D-08 落码）：原版两支的**发帧腿都在 exec 失败/无行判定的 if/else 之外** ——
/// <c>ds_all_functions.c:64760-64765</c> 把 exec 失败（<c>cVar2=='\0'</c>）与无行（<c>SQLFetch==100</c>）
/// 合并成 <c>local_44=1</c>，尾腿 <c>:64839 FUN_1400772f0(…,&amp;local_68,0x38)</c>；
/// 0x54 同构（<c>local_34=1</c>，尾腿 <c>FUN_1400772f0(…,&amp;local_58,0x28)</c>）。
/// 旧实现 catch 后直接 return ⇒ 库抖动时 GS 一直等，故本改为：**异常腿按同一"查无"态照常回帧**。
/// 另按伪码订正缺列哨兵：原版逐列名取数，取不到列时 roundComplete/rewardState 落 **-1**（不是 0），
/// 因此"列缺失"不会误落 state 2/3，而是与"已完成且已领"同走 UPDATE 腿回 0；
/// 0x52 的 roundPlay/roundComplete/rewardState 缺列回 0xFF、accumulateTime 缺列回 -1（与既有实现同）。
/// UPDATE 腿原版不判返回值 ⇒ 写失败也回 0（先定态再写）。
/// </summary>
internal sealed class CPlayTimeEventHandler : IDataHandler
{
    private readonly byte _sub;
    public byte Head => 0x10;
    public byte? SubHead => _sub;
    public string Name => "CPlayTimeEvent(0x10/" + _sub.ToString("X2") + ")";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CPlayTimeEventHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _sub = sub; _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        if (packet.Length < 48) { _log.Warn($"[{Name}] too short"); return; }
        byte[] b = packet.ToArray();
        long characterIndex = BitConverter.ToInt64(b, 40);

        // 缺省即原版的"查无"合并态：DB 异常腿落到这里，尾腿仍照常发帧（D-08）。
        byte state54 = 1;
        byte[] resp52 = Build52Frame(b, found: false, 0, 0, 0, 0);

        try
        {
            using var conn = _db.Create();

            if (_sub == 0x54)
            {
                // 状态机支（sub_140061870）：40B，n3 ∈ {0,1,2,3}。
                // ★ 次序照抄原版：先取值 → **关游标** → 再判态与 UPDATE
                //   （`ds_all_functions.c` 里 `0x7ffaee987550`(close)/`0x7ffaee9bcbd0`(free,2) 落在
                //   `if (iVar7==0) … else UPDATE` **之前**）。旧写法在 reader 还开着时同连接发第二条命令，
                //   ODBC 直接抛 ⇒ UPDATE 被外层 catch 吞掉 ⇒ 回了 0 却没写回，
                //   2026-11-04 NativeAB `10-54-claim` 判出（原版 rewardState 1→0、我方停在 1）。
                int roundComplete = -1, rewardState = -1;
                bool row = false;
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT * FROM PlayTimeEvent WHERE CharacterIndex=?";
                    AddP(cmd, characterIndex, OdbcType.BigInt);
                    using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    if (row = await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        roundComplete = ReadIntCol(reader, "roundComplete", -1);
                        rewardState = ReadIntCol(reader, "rewardState", -1);
                    }
                    else
                    {
                        state54 = 1;      // 无行
                    }
                }

                if (row)
                {
                    if (roundComplete == 0)
                    {
                        state54 = 2;
                    }
                    else if (rewardState == 0)
                    {
                        state54 = 3;
                    }
                    else
                    {
                        // 已完成且已领 ⇒ 原版同拍 UPDATE rewardState=0 后回 0；UPDATE 失败不改态（原版不判返回值）。
                        state54 = 0;
                        using var upd = (OdbcCommand)conn.CreateCommand();
                        upd.CommandText = "UPDATE PlayTimeEvent SET rewardState=0 WHERE CharacterIndex=?";
                        AddP(upd, characterIndex, OdbcType.BigInt);
                        await upd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                    }
                }
            }
            else
            {
                // 0x52 支：56B（sub_140061560）。旧实现把四字段写在 [10..13]/[16..23]，与伪码栈帧错位。
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "SELECT * FROM PlayTimeEvent WHERE CharacterIndex=?";
                AddP(cmd, characterIndex, OdbcType.BigInt);
                using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    resp52 = Build52Frame(b, found: true,
                        roundPlay: ReadIntCol(reader, "roundPlay", 0xFF),
                        roundComplete: ReadIntCol(reader, "roundComplete", 0xFF),
                        accumulateTime: ReadInt64Col(reader, "accumulateTime", -1),
                        rewardState: ReadIntCol(reader, "rewardState", 0xFF));
                }
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message} (replying查无帧)");
        }

        byte[] resp = _sub == 0x54 ? Build54Frame(b, state54) : resp52;
        await connection.SendFrameAsDevsAsync(resp, 0x10, _sub, cancellationToken).ConfigureAwait(false);
        if (_sub == 0x54)
            _log.Info($"[{Name}] state54 CharacterIndex={characterIndex} state={state54} (40B)");
        else
            _log.Info($"[{Name}] query CharacterIndex={characterIndex} found={resp52[36] == 0} (56B)");
    }

    /// <summary>
    /// 0x10/0x52 56B 回帧（<c>sub_140061560</c> 栈帧逐偏移）：
    /// <c>[10..20]=req[10..20]</c>、<c>[32..35]=req[32..35]</c>、<c>[36]=notFound</c>、
    /// <c>[37]=roundPlay</c>、<c>[38]=roundComplete</c>、<c>[40..47]=accumulateTime(i64)</c>、<c>[48]=rewardState</c>。
    /// </summary>
    internal static byte[] Build52Frame(byte[] req, bool found,
        int roundPlay, int roundComplete, long accumulateTime, int rewardState)
    {
        var resp = new byte[56];
        resp[0] = 0x38;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), resp.Length);
        resp[5] = 0xF9; resp[8] = 0x10;
        if (req.Length >= 21) Array.Copy(req, 10, resp, 10, 11);
        if (req.Length >= 36) Array.Copy(req, 32, resp, 32, 4);
        resp[36] = found ? (byte)0 : (byte)1;
        if (!found) return resp;
        resp[37] = (byte)roundPlay;
        resp[38] = (byte)roundComplete;
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(resp.AsSpan(40, 8), accumulateTime);
        resp[48] = (byte)rewardState;
        return resp;
    }

    /// <summary>
    /// 0x10/0x54 40B 回帧（<c>sub_140061870</c> 的 local_58 帧）：<c>[10..20]</c>/<c>[32..35]</c> 回显、
    /// <c>[36]=状态码</c>（1=无行/SQL失败 · 2=未完成 · 3=未领奖 · 0=已领并写回）。
    /// </summary>
    internal static byte[] Build54Frame(byte[] req, byte state)
    {
        var resp = new byte[40];
        resp[0] = 0x38;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), resp.Length);
        resp[5] = 0xF9; resp[6] = 0x54; resp[8] = 0x10;
        if (req.Length >= 21) Array.Copy(req, 10, resp, 10, 11);
        if (req.Length >= 36) Array.Copy(req, 32, resp, 32, 4);
        resp[36] = state;
        return resp;
    }

    /// <summary>原版按列名逐列取数：无此列或 NULL ⇒ 用伪码里的缺省哨兵，不按 0 参与判定。</summary>
    private static int ReadIntCol(DbDataReader reader, string name, int missing)
    {
        int ord = Ordinal(reader, name);
        return ord < 0 || reader.IsDBNull(ord) ? missing : Convert.ToInt32(reader[ord]);
    }

    private static long ReadInt64Col(DbDataReader reader, string name, long missing)
    {
        int ord = Ordinal(reader, name);
        return ord < 0 || reader.IsDBNull(ord) ? missing : Convert.ToInt64(reader[ord]);
    }

    private static int Ordinal(DbDataReader reader, string name)
    {
        try { return reader.GetOrdinal(name); }
        catch (IndexOutOfRangeException) { return -1; }
    }

    private static void AddP(OdbcCommand cmd, object v, OdbcType t) =>
        cmd.Parameters.Add(new OdbcParameter("@" + Guid.NewGuid().ToString("N").Substring(0, 8), t) { Value = v });
}
