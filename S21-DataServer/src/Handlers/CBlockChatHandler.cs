using System.Buffers.Binary;
using System.Data.Odbc;
using System.Data.Common;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CBlockChat（屏蔽名单）。原版 <c>sub_1400296E0</c> case 0xE9 按帧[6] 分派：
/// <list type="bullet">
/// <item><c>0x00</c> → <c>sub_140013800</c> 读：<c>SELECT * FROM BlockChat WHERE CharacterIndex=%I64d</c>
/// （CharacterIndex i64@32），回 28B 头（count@27）+ 12B×N 行（BlockIndex 1B + BlockName 11B），最多 20 行。</item>
/// <item><c>0x01</c> → <c>INSERT INTO BlockChat (Name,BlockIndex,BlockName,CharacterIndex)
/// VALUES ('%s',%d,'%s',%I64d)</c>，偏移 Name@10 · BlockIndex@21 · BlockName@22 · CharacterIndex i64@40，<b>无回帧</b>。</item>
/// <item><c>0x02</c> → <c>DELETE FROM BlockChat WHERE CharacterIndex=%I64d AND BlockIndex=%d</c>，
/// 偏移 CharacterIndex i64@24 · BlockIndex@21，<b>无回帧</b>。</item>
/// <item>其余 sub ⇒ 原版 <c>return 1</c>（丢帧）。</item>
/// </list>
/// 三个 sub 在 <c>DataServerHost</c> 注册为精确键，<b>不再有 0xE9 的 head 级通配</b>。
/// </summary>
internal sealed class CBlockChatHandler : IDataHandler
{
    private readonly byte _sub;
    public byte Head => 0xE9;
    public byte? SubHead => _sub;
    public string Name => "CBlockChat(0xE9/" + _sub.ToString("X2") + ")";

    private const int InsertMinLength = 48;   // CharacterIndex i64@40
    private const int DeleteMinLength = 32;   // CharacterIndex i64@24
    private const int ReadMinLength = 40;     // CharacterIndex i64@32

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CBlockChatHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _sub = sub; _log = log; _db = db; _options = options;
    }

    /// <summary>0xE9/01 请求（纯 Parse）：Name@10 · BlockIndex@21 · BlockName@22（18B）· CharacterIndex i64@40。</summary>
    internal readonly record struct InsertRequest(string Name, byte BlockIndex, string BlockName, long CharacterIndex);

    /// <summary>0xE9/02 请求（纯 Parse）：BlockIndex@21 · CharacterIndex i64@24。</summary>
    internal readonly record struct DeleteRequest(long CharacterIndex, byte BlockIndex);

    internal static InsertRequest ParseInsertRequest(byte[] b) =>
        new(CharacterCore.ReadStr(b, 10, 11),
            b[21],
            CharacterCore.ReadStr(b, 22, 18),
            BinaryPrimitives.ReadInt64LittleEndian(b.AsSpan(40, 8)));

    internal static DeleteRequest ParseDeleteRequest(byte[] b) =>
        new(BinaryPrimitives.ReadInt64LittleEndian(b.AsSpan(24, 8)),
            b[21]);

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] b = packet.ToArray();

        if (_sub == 0x01)
        {
            if (b.Length < InsertMinLength) { _log.Warn($"[{Name}] insert too short {b.Length} < {InsertMinLength}"); return; }
            InsertRequest req = ParseInsertRequest(b);
            await InsertAsync(req, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (_sub == 0x02)
        {
            if (b.Length < DeleteMinLength) { _log.Warn($"[{Name}] delete too short {b.Length} < {DeleteMinLength}"); return; }
            DeleteRequest req = ParseDeleteRequest(b);
            await DeleteAsync(req, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (_sub != 0x00)
        {
            _log.Warn($"[{Name}] unhandled sub=0x{_sub:X2}; dropped (native case 0xE9 returns 1)");
            return;
        }

        // ---- 0xE9/00 读：28B + 12n（sub_140013800，现有实现保留）----
        if (b.Length < ReadMinLength) { _log.Warn($"[{Name}] too short"); return; }
        long characterIndex = BitConverter.ToInt64(b, 32);

        var rows = new List<byte[]>();
        try
        {
            using var conn = _db.Create();
            using var cmd = (DbCommand)conn.CreateCommand();
            // sub_140013800：SELECT * 后按列名扫描，缺列仍可返回行。
            cmd.CommandText = "SELECT * FROM BlockChat WHERE CharacterIndex=?";
            AddP(cmd, characterIndex, OdbcType.BigInt);
            using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            int indexColumn = -1, nameColumn = -1;
            for (int i = 0; i < reader.FieldCount; i++)
            {
                if (string.Equals(reader.GetName(i), "BlockIndex", StringComparison.OrdinalIgnoreCase)) indexColumn = i;
                if (string.Equals(reader.GetName(i), "BlockName", StringComparison.OrdinalIgnoreCase)) nameColumn = i;
            }
            while (rows.Count < 20 && await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var row = new byte[12];
                row[0] = indexColumn < 0 ? (byte)0xFF : reader.IsDBNull(indexColumn) ? (byte)0
                    : unchecked((byte)Convert.ToInt32(reader[indexColumn]));
                if (nameColumn >= 0 && !reader.IsDBNull(nameColumn))
                {
                    byte[] bn = reader[nameColumn] is byte[] x ? x
                        : System.Text.Encoding.GetEncoding("GBK").GetBytes(Convert.ToString(reader[nameColumn]) ?? "");
                    Array.Copy(bn, 0, row, 1, Math.Min(10, bn.Length));
                }
                rows.Add(row);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 原版失败 else 支：count@27=0，仍发28B，保留请求回显。
            rows.Clear();
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
        await connection.SendFrameAsDevsAsync(BuildFrame(rows, b), 0xE9, 0x00, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] query CharacterIndex={characterIndex} rows={rows.Count}");
    }

    /// <summary>0xE9/01 INSERT（原版 case 内联，无回帧）。</summary>
    private async Task InsertAsync(InsertRequest req, CancellationToken cancellationToken)
    {
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "INSERT INTO BlockChat (Name,BlockIndex,BlockName,CharacterIndex) VALUES (?,?,?,?)";
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = req.Name });
            cmd.Parameters.Add(new OdbcParameter("@bi", OdbcType.TinyInt) { Value = req.BlockIndex });
            cmd.Parameters.Add(new OdbcParameter("@bn", OdbcType.VarChar) { Value = req.BlockName });
            cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = req.CharacterIndex });
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] insert Name={req.Name} BlockIndex={req.BlockIndex} BlockName={req.BlockName} " +
                      $"CharacterIndex={req.CharacterIndex} (no reply)");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] insert db error: {ex.Message}");
        }
    }

    /// <summary>0xE9/02 DELETE（原版 case 内联，无回帧）。</summary>
    private async Task DeleteAsync(DeleteRequest req, CancellationToken cancellationToken)
    {
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "DELETE FROM BlockChat WHERE CharacterIndex=? AND BlockIndex=?";
            cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = req.CharacterIndex });
            cmd.Parameters.Add(new OdbcParameter("@bi", OdbcType.TinyInt) { Value = req.BlockIndex });
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] delete CharacterIndex={req.CharacterIndex} BlockIndex={req.BlockIndex} (no reply)");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] delete db error: {ex.Message}");
        }
    }

    /// <summary>
    /// <c>0xE9/00</c> 回帧构造器（**纯函数**，台架逐字节钉住）。
    /// <para>布局（原版 <c>sub_140013800</c> 全文，2026-10-17 复刻）：</para>
    /// <code>
    /// v15[0]   = 56          // 0x38
    /// v15[5]   = -7          // 0xF9
    /// *(_DWORD*)&amp;v15[6] = 15269888  // 00 00 E9 00 ⇒ [6]=sub 0 · [8]=head 0xE9
    /// *(_DWORD*)&amp;v15[1] = n28       // 长度（收尾时改写为 28 + 12n）
    /// *(_DWORD*)&amp;v15[12] = *(_DWORD*)(a2 + 12);   // 请求 [12..15] 回显
    /// v15[27] = n0x14;       // ★ 行数（≤ 20）
    /// 行 = 12B：Destination[0] = BlockIndex(atoi) · Destination[1..11] = BlockName(strncpy 10)
    /// </code>
    /// </summary>
    internal static byte[] BuildFrame(IReadOnlyList<byte[]> rows, byte[] request)
    {
        var resp = new byte[28 + rows.Count * 12];
        resp[0] = 0x38;
        resp[5] = 0xF9;
        resp[8] = 0xE9;
        resp[6] = 0;

        // ① 计数位 [27] = 行数 —— 原版 `v15[27] = n0x14;`，我方此前把这一句写在注释里，恒 0；
        // ② 长度 [1..4] = 28 + 12n（u32 LE）—— 原版 `*(_DWORD*)&v15[1] = n28;`，
        //    我方此前 `if (resp.Length > 255) resp[1] = 0xFF` 会把 u32 长度写坏（20 行 = 268B 必踩）；
        // ③ [12..15] = 请求 [12..15] 回显 —— 原版 `*(_DWORD*)&v15[12] = *(_DWORD*)(a2 + 12);`。
        resp[27] = (byte)rows.Count;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), resp.Length);
        if (request.Length >= 16)
        {
            Array.Copy(request, 12, resp, 12, 4);
        }

        int offset = 28;
        foreach (byte[] row in rows)
        {
            Array.Copy(row, 0, resp, offset, 12);
            offset += 12;
        }
        return resp;
    }

    private static void AddP(DbCommand cmd, object v, OdbcType t) =>
        cmd.Parameters.Add(new OdbcParameter("@" + Guid.NewGuid().ToString("N").Substring(0, 8), t) { Value = v });
}
