using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// <c>0x10/00</c> QuestWorld 读（原版 <c>sub_1400296E0</c> case 0x10 的 <c>case 0</c> 内联体）。
///
/// <para><b>为什么它曾被判成「无 SQL」</b>：主档 <c>sqlgrp</c> 列只认独立 handler 函数里的 SQL，
/// 而这一支的 SQL **内联在 136 路分发器里** ⇒ 旧账把它归成「原版亦无 SQL · 合理」。
/// 实测原版：<c>SELECT QuestWorldList FROM QuestWorld WHERE Name=%s</c>。</para>
///
/// <code>
/// 有行 → 取 QuestWorldList 列（原版经 sub_1400621D0 hex 解码）⇒ 400B
/// 无行/失败 → 400B 全 0xFF
/// 列缺失 → 400B 全 0x00
/// 帧 = 448B：头 10B + 回显 [10..42] + **400B 块 [43..442]** + 尾 [443..447]
///   （原版未初始化，真机为 FF FF 00 …；我方安全归一化为 0）
/// </code>
/// ★ 块起点是 **43**（伪码 <c>n56@rsp+1C20</c> / <c>v566@rsp+1C4B</c>，差 0x2B），不是 48。
/// </summary>
internal sealed class CQuestWorldQueryHandler : IDataHandler
{
    internal const int FrameSize = 448;
    internal const int BlockSize = 400;
    internal const int BlockOffset = 43;

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CQuestWorldQueryHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public byte Head => 0x10;
    public byte? SubHead => 0x00;
    public string Name => "CQuestWorldQuery(0x10/00)";

    internal static string ParseName(byte[] req) => CharacterCore.ReadStr(req, 32, 11);

    internal static byte[] BuildFrame(byte[] req, byte[] block)
    {
        var frame = new byte[FrameSize];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), FrameSize);
        frame[5] = 0xF9;
        frame[6] = 0x00;
        frame[8] = 0x10;
        CopyEcho(req, frame, 10, 12);
        CopyEcho(req, frame, 12, 23);
        CopyEcho(req, frame, 24, 32);
        CopyEcho(req, frame, 32, 43);
        Buffer.BlockCopy(block, 0, frame, BlockOffset, BlockSize);
        return frame;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        if (req.Length < BlockOffset) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }

        string charName = ParseName(req);
        byte[] block = new byte[BlockSize];
        Array.Fill(block, (byte)0xFF);      // 无行/失败 ⇒ 0xFF×400（原版 j_memset(v566,255,0x190)）

        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT QuestWorldList FROM QuestWorld WHERE Name=?";
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = charName });
            using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                Array.Clear(block);        // 有行但列缺失 ⇒ 0（原版 j_memset(v566,0,0x190)）
                int ord;
                try { ord = reader.GetOrdinal("QuestWorldList"); }
                catch { ord = -1; }
                if (ord >= 0 && !reader.IsDBNull(ord))
                {
                    BlobCodec.CopyInto(reader.GetValue(ord), block, BlockSize);
                }
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        byte[] frame = BuildFrame(req, block);
        await connection.SendFrameAsDevsAsync(frame, 0x10, 0x00, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] Name={charName} block[0..3]={block[0]:X2}{block[1]:X2}{block[2]:X2}{block[3]:X2}");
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

/// <summary>
/// <c>0x10/30</c> QuestWorld 写（原版 case 0x10 的 <c>case 0x30</c> 内联体）。
/// <code>
/// SELECT Name FROM QuestWorld WHERE Name=req+23
///   ├ 无行 → INSERT INTO QuestWorld (Name,QuestWorldList) VALUES (req+23, ?400B binary@34)
///   └ 有行 → UPDATE QuestWorld SET QuestWorldList=? WHERE Name=req+23
/// **无回帧**
/// </code>
/// </summary>
internal sealed class CQuestWorldSaveHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CQuestWorldSaveHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public byte Head => 0x10;
    public byte? SubHead => 0x30;
    public string Name => "CQuestWorldSave(0x10/30)";

    internal static (string Name, byte[] Block) ParseRequest(byte[] req)
    {
        var block = new byte[CQuestWorldQueryHandler.BlockSize];
        Buffer.BlockCopy(req, 34, block, 0, Math.Min(CQuestWorldQueryHandler.BlockSize, req.Length - 34));
        return (CharacterCore.ReadStr(req, 23, 11), block);
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        int need = 34 + CQuestWorldQueryHandler.BlockSize;
        if (req.Length < need) { _log.Warn($"[{Name}] too short: {req.Length} < {need}"); return; }

        var (charName, block) = ParseRequest(req);

        try
        {
            using var conn = _db.Create();
            bool hasRow = false;
            try
            {
                using var sel = (OdbcCommand)conn.CreateCommand();
                sel.CommandText = "SELECT Name FROM QuestWorld WHERE Name=?";
                sel.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = charName });
                using var reader = await sel.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                hasRow = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _log.Warn($"[{Name}] SELECT QuestWorld failed: {ex.Message}");
                hasRow = false;
            }

            using var cmd = (OdbcCommand)conn.CreateCommand();
            if (hasRow)
            {
                cmd.CommandText = "UPDATE QuestWorld SET QuestWorldList=? WHERE Name=?";
                cmd.Parameters.Add(new OdbcParameter("@b", OdbcType.Binary) { Value = block });
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = charName });
            }
            else
            {
                cmd.CommandText = "INSERT INTO QuestWorld (Name,QuestWorldList) VALUES (?,?)";
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = charName });
                cmd.Parameters.Add(new OdbcParameter("@b", OdbcType.Binary) { Value = block });
            }
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        _log.Info($"[{Name}] Name={charName} block[0..3]={block[0]:X2}{block[1]:X2}{block[2]:X2}{block[3]:X2} (no reply)");
    }
}

/// <summary>
/// 原版 <c>sub_1400621D0</c> 的等价物：hex 串 → 字节。
/// <para>★ 为什么还要保留它：schema 已实证 <c>Character.Inventory</c> / <c>ASK_*</c> 是 varbinary
/// （.NET 直接给 <c>byte[]</c> ⇒ 原样拷贝即可）；但 <c>QuestWorldList</c> 的列类型未取证，
/// 若它是 varchar 存 hex 文本，就必须解码。**两种形态都认**，才不会在真机上把 400B 写成 800 字符。</para>
/// <para>nibble 公式照抄原版：<c>c &lt; 65 ? c - 48 : c - 55</c>（只认大写十六进制）。</para>
/// </summary>
internal static class BlobCodec
{
    internal static void CopyInto(object? value, byte[] dest, int size)
    {
        if (value is byte[] raw)
        {
            Buffer.BlockCopy(raw, 0, dest, 0, Math.Min(raw.Length, size));
            return;
        }
        if (value is string text)
        {
            int outIndex = 0;
            for (int i = 0; i + 1 < text.Length && outIndex < size; i += 2)
            {
                byte hi = Nibble(text[i]);
                byte lo = Nibble(text[i + 1]);
                dest[outIndex++] = (byte)((hi << 4) | lo);
            }
            return;
        }
        if (value is not null && value is not DBNull)
        {
            string s = Convert.ToString(value) ?? string.Empty;
            CopyInto(s, dest, size);
        }
    }

    private static byte Nibble(char c) => c < 65 ? unchecked((byte)(c - 48)) : unchecked((byte)(c - 55));
}
