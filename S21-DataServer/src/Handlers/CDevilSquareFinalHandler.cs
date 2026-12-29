using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CDevilSquareFinal (P1, 实装 2026-09-05)。IDA 还原自原版 sub_1400296E0 case 0xFC:
///   0xFC/0x03 RenewPartyRank: 请求 [10]=byte [12]=i32 [16]=byte [17]=byte
///     → EXEC WZ_DevilSquareFinal_RenewPartyRank 4参 → 回 11B([10]=1, sub=0x03, head=0xFC)
///   0xFC/0x07: 回 20B
/// </summary>
internal sealed class CDevilSquareFinalHandler : IDataHandler
{
    private readonly byte _sub;
    public byte Head => 0xFC;
    public byte? SubHead => _sub;
    public string Name => "CDevilSquareFinal(0xFC/" + _sub.ToString("X2") + ")";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CDevilSquareFinalHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _sub = sub; _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] b = packet.ToArray();

        // 原版 case 0xFC/3 先建 11B 帧，再 Exec；Exec 成败都发（伪码 :case 3 尾部无条件
        // sub_1400772F0）。因此本支必须在最外层连接之前处理，连库失败也回帧。
        if (_sub == 0x03)
        {
            if (b.Length < 18) { _log.Warn($"[{Name}] too short"); return; }
            int p1 = b[10];
            int p2 = BitConverter.ToInt32(b, 12);
            int p3 = b[16];
            int p4 = b[17];
            try
            {
                using var conn03 = _db.Create();
                using var cmd = (OdbcCommand)conn03.CreateCommand();
                cmd.CommandText = "EXEC WZ_DevilSquareFinal_RenewPartyRank ?,?,?,?";
                foreach (var v in new[] { p1, p2, p3, p4 })
                    cmd.Parameters.Add(new OdbcParameter("@p" + cmd.Parameters.Count, OdbcType.Int) { Value = v });
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.Warn($"[{Name}] RenewPartyRank error (reply still sent): {ex.Message}");
            }
            var resp = new byte[11];
            resp[0] = 0x38;
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), 11);
            resp[5] = 0xF9; resp[6] = 0x03; resp[8] = 0xFC; resp[10] = 1;
            await connection.SendFrameAsDevsAsync(resp, 0xFC, resp[6], cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] RenewPartyRank {p1},{p2},{p3},{p4}");
            return;
        }

        // 0xFC/05 的纯回显支（mode∉{2,3,4}）不触库：旧实现先 _db.Create()，
        // DB 不可达时连 12B 空表帧都发不出去。这里在建连前处理。
        if (_sub == 0x05 && b.Length >= 11 && (sbyte)b[10] is not (2 or 3 or 4))
        {
            var empty = new byte[12];
            empty[0] = 0x38;
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(empty.AsSpan(1, 4), 12);
            empty[5] = 0xF9; empty[6] = 0x05; empty[8] = 0xFC;
            empty[10] = 0; empty[11] = b[10];
            await connection.SendFrameAsDevsAsync(empty, 0xFC, 0x05, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] GetFinalPartyList type={b[10]} mode-no-SQL → 12B empty");
            return;
        }

        try
        {
            using var conn = _db.Create();
            if (_sub == 0x05)
            {
                // 2026-10-24 修 F1 P1-10：原版 FUN_1400279f0 + FUN_140028540 为**变长 12+40n 行表**，
                // 旧实现恒回 12B（有行时 GS 收到截断帧）。SQL 面沿用现有 SP。
                // 原版结构：
                //   mode = req[10]（signed char，FUN_1400279f0 L27736）；mode∈{2,3,4} 才打 SQL：
                //     EXEC WZ_DevilSquareFinal_GetFinalPartyList %d,%d,%d,%d
                //       = (mode, i32@req[12..15], u8@req[16], u8@req[17])   （FUN_140028540 L27834 实参序）
                //   行 40B×count（80 行缓冲；count 上限 80，原版无界为潜在溢出，主侧封顶申报）：
                //     +0x00 mUserName1 (11B，≤10 字符 NUL 补零)   +0x0B mUserName2 (11B)
                //     +0x16 mServerCode1 (u16, 缺列 0xFFFF)        +0x18 mServerCode2 (u16, 缺列 0xFFFF)
                //     +0x1A mRank (u8, 缺列 0xFF)                  +0x1B = mode（原版 param_4 原样落位）
                //     +0x1C mPoint (i32, 缺列 -1)                  +0x20 mEnterYear (i32, 缺列 -1)
                //     +0x24 mEnterMonth (u8, 缺列 0xFF)            +0x25 mEnterDay (u8, 缺列 0xFF)
                //     +0x26..0x27 预填 0（原版 80 行 0x28 步进预填的残留位）
                //   帧：len=12+40n · [10]=行数 · [11]=req[10] 回显 · 行区自 [12]。
                //   发送条件：mode∉{2,3,4} → 12B 空表帧恒发；SQL 执行失败 → **不发**（原版 return -1
                //   跳过 FUN_1400772f0）；取行中出错 → 以已取行数照发（原版 fetch!=100/-1 早退同发）。
                if (b.Length < 18) { _log.Warn($"[{Name}] too short"); return; }
                int mode = (sbyte)b[10];

                var rows = new List<byte[]>();
                if (mode is 2 or 3 or 4)
                {
                    try
                    {
                        using var cmd = (OdbcCommand)conn.CreateCommand();
                        cmd.CommandText = "EXEC WZ_DevilSquareFinal_GetFinalPartyList ?,?,?,?";
                        AddPartyParam(cmd, mode);
                        AddPartyParam(cmd, BitConverter.ToInt32(b, 12));
                        AddPartyParam(cmd, b[16]);
                        AddPartyParam(cmd, b[17]);
                        using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                        while (true)
                        {
                            bool has;
                            try { has = await reader.ReadAsync(cancellationToken).ConfigureAwait(false); }
                            catch (Exception ex)
                            {
                                // 原版 SQLFetch 返回 -1（取行出错）→ 停止取行、仍按已取行数回帧
                                _log.Warn($"[{Name}] fetch error: {ex.Message}");
                                break;
                            }
                            if (!has) break;   // SQL_NO_DATA(100) → 正常结束

                            var row = new byte[40];
                            CopyName10(reader, "mUserName1", row, 0x00);
                            CopyName10(reader, "mUserName2", row, 0x0B);
                            WriteU16Col(row, 0x16, ReadIntCol(reader, "mServerCode1", 0xFFFF));
                            WriteU16Col(row, 0x18, ReadIntCol(reader, "mServerCode2", 0xFFFF));
                            row[0x1A] = (byte)ReadIntCol(reader, "mRank", 0xFF);
                            row[0x1B] = (byte)mode;
                            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(row.AsSpan(0x1C, 4), ReadIntCol(reader, "mPoint", -1));
                            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(row.AsSpan(0x20, 4), ReadIntCol(reader, "mEnterYear", -1));
                            row[0x24] = (byte)ReadIntCol(reader, "mEnterMonth", 0xFF);
                            row[0x25] = (byte)ReadIntCol(reader, "mEnterDay", 0xFF);
                            rows.Add(row);
                            if (rows.Count >= 80)
                            {
                                _log.Warn($"[{Name}] row cap 80 reached (原版 80 行缓冲), stop");
                                break;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        // 原版 SQLExec 失败 → 不回帧（FUN_140028540 return 0xffffffff → 跳过发送）
                        _log.Warn($"[{Name}] GetFinalPartyList exec error: {ex.Message}");
                        return;
                    }
                }

                int bodyLen = 12 + rows.Count * 40;
                var resp = new byte[bodyLen];
                resp[0] = 0x38;
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), bodyLen);
                resp[5] = 0xF9; resp[6] = 0x05; resp[8] = 0xFC;
                resp[10] = (byte)rows.Count;
                resp[11] = b[10];
                for (int i = 0; i < rows.Count; i++)
                {
                    Array.Copy(rows[i], 0, resp, 12 + i * 40, 40);
                }
                await connection.SendFrameAsDevsAsync(resp, 0xFC, 0x05, cancellationToken).ConfigureAwait(false);
                _log.Info($"[{Name}] GetFinalPartyList type={b[10]} rows={rows.Count}");
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] error: {ex.Message}");
        }
    }

    /// <summary>GetFinalPartyList EXEC 参数（原版 printf %d 逐参落 int）。</summary>
    private static void AddPartyParam(OdbcCommand cmd, int v) =>
        cmd.Parameters.Add(new OdbcParameter("@p" + cmd.Parameters.Count, OdbcType.Int) { Value = v });

    /// <summary>名字列 → 11B NUL 补零槽（原版 strncpy(dst,0xb,src,10)，≤10 字节 ANSI/GBK）。</summary>
    internal static void CopyName10(System.Data.Common.DbDataReader reader, string column, byte[] row, int offset)
    {
        try
        {
            int ordinal = reader.GetOrdinal(column);
            if (reader.IsDBNull(ordinal))
            {
                return;   // 列存在但 NULL → 11B 保持 0（原版拷空串后整槽清零语义一致）
            }
            string s = Convert.ToString(reader[ordinal]) ?? string.Empty;
            byte[] raw = System.Text.Encoding.GetEncoding("GBK").GetBytes(s);   // DS41-A1：ASCII 会把中文名写成 '?'
            Array.Copy(raw, 0, row, offset, Math.Min(10, raw.Length));
        }
        catch (IndexOutOfRangeException)
        {
            // 缺列 → 原版把整槽清零（L27887-27889 / L27909-27911）
        }
    }

    /// <summary>按列名取 int：缺列 → fallback；NULL → 0（原版空值缓冲 atoi=0）。</summary>
    private static int ReadIntCol(System.Data.Common.DbDataReader reader, string column, int fallback)
    {
        try
        {
            int ordinal = reader.GetOrdinal(column);
            return reader.IsDBNull(ordinal) ? 0 : Convert.ToInt32(reader[ordinal]);
        }
        catch (IndexOutOfRangeException)
        {
            return fallback;
        }
    }

    private static void WriteU16Col(byte[] row, int offset, int v)
    {
        row[offset] = (byte)v;
        row[offset + 1] = (byte)(v >> 8);
    }
}
