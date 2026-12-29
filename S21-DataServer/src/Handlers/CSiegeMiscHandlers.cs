using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CSiegeGuildSet (实装 2026-09-05)。IDA 还原自分发器 case 0x87 → sub_140026600:
///   请求: [10..11]=MapSvrGroup [12..15]=行会数(n) [16+20k]=表项: 名字8B(0xCC 兜底截断) + 3×i32
///   流程: DELETE MuCastle_SIEGE_GUILDLIST WHERE MAP_SVR_GROUP
///         → 逐项 EXEC WZ_CS_SetSiegeGuildInfo(group,name,a2,a3,a4) → EXEC WZ_CS_SetSiegeGuildOK(group)
///   回包 20B: [12..15]=result(1=OK 0=DELETE失败) [16..17]=MapSvrGroup, 总是回包。
/// </summary>
internal sealed class CSiegeGuildSetHandler : IDataHandler
{
    public byte Head => 0x87;
    public byte? SubHead => null;
    public string Name => "CSiegeGuildSet(0x87)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CSiegeGuildSetHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 16) { _log.Warn($"[{Name}] too short"); return; }
        ushort mapSvrGroup = (ushort)(req[10] | (req[11] << 8));
        int count = BitConverter.ToInt32(req, 12);

        int result = 0;
        try
        {
            using var conn = _db.Create();
            await SqlBind.ExecuteNonQueryAsync(conn, cancellationToken,
                "DELETE FROM MuCastle_SIEGE_GUILDLIST WHERE MAP_SVR_GROUP=?", mapSvrGroup);
            for (int i = 0; i < count; i++)
            {
                int off = 16 + 20 * i;
                if (off + 20 > req.Length) break;
                // 原版 sub_140026600 :26423-26437：0xCC 只替换成 NUL，随后照常 EXEC（空名也下发）。
                string name = ReadEntryName(req, off);
                int a2 = BitConverter.ToInt32(req, off + 8);
                int a3 = BitConverter.ToInt32(req, off + 12);
                int a4 = BitConverter.ToInt32(req, off + 16);
                await SqlBind.ExecuteNonQueryAsync(conn, cancellationToken,
                    "EXEC WZ_CS_SetSiegeGuildInfo ?,?,?,?,?", mapSvrGroup, name, a2, a3, a4);
            }
            await SqlBind.ExecuteNonQueryAsync(conn, cancellationToken,
                "EXEC WZ_CS_SetSiegeGuildOK ?", mapSvrGroup);
            result = 1;
            _log.Info($"[{Name}] mapSvr={mapSvrGroup} guilds={count} result=1");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        var resp = BuildResponse(mapSvrGroup, result);
        await connection.SendFrameAsDevsAsync(resp, 0x87, 0x00, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] resp group={mapSvrGroup} result={result}");
    }

    /// <summary>
    /// 20B 回帧（<c>sub_140026600</c> 栈帧）：<c>[12..15]=result</c>、<c>[16..17]=MapSvrGroup</c>。
    /// 旧实现把组号写在 [10..11]，GS 读到的组号恒为帧头区。
    /// </summary>
    internal static byte[] BuildResponse(ushort mapSvrGroup, int result)
    {
        var resp = new byte[20];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), 20);
        resp[5] = 0xF9; resp[8] = 0x87;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(12, 4), result);
        BinaryPrimitives.WriteUInt16LittleEndian(resp.AsSpan(16, 2), mapSvrGroup);
        return resp;
    }

    /// <summary>
    /// 原版只检查<b>首字节</b>：0xCC ⇒ 置 NUL（空名）；其余按 C 串读到 NUL。
    /// 旧实现扫描全部 8 字节，会把含 0xCC 尾字节的 GBK 名误截。
    /// </summary>
    private static string ReadEntryName(byte[] req, int off)
    {
        GbkInit.Ensure();
        var buf = new byte[8];
        Array.Copy(req, off, buf, 0, 8);
        if (buf[0] == 0xCC) return string.Empty;
        int end = Array.IndexOf(buf, (byte)0);
        if (end < 0) end = 8;
        return System.Text.Encoding.GetEncoding("GBK").GetString(buf, 0, end);
    }
}

/// <summary>
/// CCryWolfInfo (实装 2026-09-05)。IDA 还原自分发器 case 0x1F → sub_1400237D0:
///   请求: [10..11]=MapSvrGroup。EXEC WZ_CW_InfoLoad '%d'
///   回包 20B: [10..11]=MapSvrGroup [12..15]=CRYWOLF_STATE [16..19]=CRYWOLF_OCCUFY(无行=0,0)
/// </summary>
internal sealed class CCryWolfInfoHandler : IDataHandler
{
    public byte Head => 0x1F;
    public byte? SubHead => null;
    public string Name => "CCryWolfInfo(0x1F)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CCryWolfInfoHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 12) { _log.Warn($"[{Name}] too short"); return; }
        ushort mapSvrGroup = (ushort)(req[10] | (req[11] << 8));

        int state = 0, occupy = 0;
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "{ CALL WZ_CW_InfoLoad(?) }";
            cmd.Parameters.Add(new OdbcParameter("@g", OdbcType.Int) { Value = (int)mapSvrGroup });
            using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                TryInt(reader, "CRYWOLF_STATE", ref state);
                TryInt(reader, "CRYWOLF_OCCUFY", ref occupy);
            }
            _log.Info($"[{Name}] mapSvr={mapSvrGroup} state={state} occupy={occupy}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        var resp = new byte[20];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), 20);
        resp[5] = 0xF9; resp[8] = 0x1F;
        BinaryPrimitives.WriteUInt16LittleEndian(resp.AsSpan(10, 2), mapSvrGroup);
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(12, 4), state);
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(16, 4), occupy);
        await connection.SendFrameAsDevsAsync(resp, 0x1F, 0x00, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] resp state={state} occupy={occupy}");
    }

    private static void TryInt(IDataRecord r, string col, ref int v)
    {
        try
        {
            int i = r.GetOrdinal(col);
            if (!r.IsDBNull(i)) v = Convert.ToInt32(r[i]);
        }
        catch { }
    }
}
