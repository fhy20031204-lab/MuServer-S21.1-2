using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CPKLimit 读侧（实装 2026-09-14）。IDA 还原自原版 sub_1400612A0 (head=0xFD, sub=0x30):
///   请求: [16..26]=AccountID(11B) [27..37]=Name(11B)  ← 注意与写侧 0x31 布局不同（写侧 AccountID@10）
///   SQL:  SELECT PkLimitBlock,PkLimitServerCode FROM Character WHERE AccountID='%s' AND Name='%s'
///   无行 / SQL 失败: 关游标，静默返回，不回包。
///   有行: 回 20B（原版栈帧常量 n56=0x38, n20=20, v15=0xF9, n16580656=0x00FD0030）:
///     [12..15]=请求 [12..15] 原样回显（v17 = *(a2+12)）
///     [16]   = PkLimitBlock（atoi 语义：列不存在→-1，列存在但 NULL→0）
///     [17]   = 未初始化栈残留 → 按项目约定写 0
///     [18..19]= PkLimitServerCode（i16，列不存在→-1）
///   写侧 0x31 由 CPkLimitWriteHandler 覆盖。
/// </summary>
internal sealed class CPKLimitHandler : IDataHandler
{
    public byte Head => 0xFD;
    public byte? SubHead => 0x30;
    public string Name => "CPKLimit(0xFD/0x30)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CPKLimitHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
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
        if (req.Length < 38) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }
        GbkInit.Ensure();

        string account = CharacterCore.ReadStr(req, 16, 11);
        string name = CharacterCore.ReadStr(req, 27, 11);

        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT PkLimitBlock,PkLimitServerCode FROM Character WHERE AccountID=? AND Name=?";
            cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
            using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                // 原版 SQLFetch==100 (SQL_NO_DATA): 关游标，不回包
                _log.Info($"[{Name}] no row Account={account} Name={name}");
                return;
            }

            // 列不存在 → -1；列存在但 NULL → 0（atoi("")）；否则取值
            int block = ReadColumnAsInt(reader, "PkLimitBlock", fallback: -1);
            short serverCode = (short)ReadColumnAsInt(reader, "PkLimitServerCode", fallback: -1);

            var resp = new byte[20];
            resp[0] = 0x38;
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), 20);
            resp[5] = 0xF9;
            resp[6] = 0x30;             // n16580656 = 0x00FD0030 → [6]=sub [8]=head
            resp[8] = 0xFD;
            // [10..11] 未初始化栈残留 → 保持 0（项目约定）
            Buffer.BlockCopy(req, 12, resp, 12, 4);   // v17 = *(a2+12) 原样回显
            resp[16] = (byte)block;
            BinaryPrimitives.WriteInt16LittleEndian(resp.AsSpan(18, 2), serverCode);
            await connection.SendFrameAsDevsAsync(resp, 0xFD, 0x30, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] Account={account} Name={name} block={block} serverCode={serverCode}");
        }
        catch (Exception ex)
        {
            // 原版 DS_SQLExec 失败同样静默；这里只记日志不回包
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    /// <summary>复刻原版 QueryManager 列查找语义：列缺失=回退值，NULL=0（atoi("")），否则解析为 int。</summary>
    private static int ReadColumnAsInt(OdbcDataReader reader, string column, int fallback)
    {
        int ord;
        try { ord = reader.GetOrdinal(column); }
        catch { return fallback; }          // 列不存在 → 原版 stricmp 找不到列名 → -1
        return reader.IsDBNull(ord) ? 0 : Convert.ToInt32(reader.GetValue(ord));
    }
}
