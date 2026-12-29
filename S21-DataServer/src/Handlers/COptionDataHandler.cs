using System.Buffers.Binary;
using System.Data.Common;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// COptionData (0x08 · head 级) —— 原版 <c>sub_140022E90</c>。
///
/// <para><b>帧</b>：定长 <b>80B</b> · <c>[0]=0x38 [1..4]=80 [5]=0xF9 [6]=0x00 [8]=0x08</c>；
/// 回显 <c>[10..22]=req[10..22]</c>、<c>[24..42]=req[24..42]</c>；
/// <c>[43..62] SkillKey(20B)</c> · <c>[63..68] GameOption/Qkey/Wkey/Ekey/ChatWindow/Rkey</c> ·
/// <c>[72..75] QWERLevel(i32)</c> · <c>[76] ChangeSkin</c>；[23]/[69..71]/[77..79] 原版未赋值（写 0）。</para>
///
/// <para><b>SQL</b>：<c>SELECT * FROM OptionData WHERE CharacterIndex=req+48</c>（i64）。</para>
///
/// <para><b>无行默认</b>（原版常量，非栈垃圾）：<c>[43..68]=FF×26</c> · <c>[72..75]=FF×4</c> · <c>[76]=0</c>。</para>
///
/// <para>★ 2026-10-17 子 agent 核对 + 主线复核，修两处：
/// ① <b>NULL ≠ 0xFF</b> —— 原版 <c>SQL_C_CHAR</c> + 缓冲 memset ⇒ NULL 时 <c>atoi("")=0</c>、
/// SkillKey 解码遇 NUL 即停 ⇒ <b>全 0</b>；0xFF/-1 只是「无行」哨兵。
/// ② <b>DB 异常仍必须回 80B 默认帧</b> —— 原版查询失败与无行走同一分支；旧实现 catch 后静默丢帧。</para>
/// </summary>
internal sealed class COptionDataHandler : IDataHandler
{
    private const int FrameLen = 80;

    public byte Head => 0x08;
    public byte? SubHead => null;
    public string Name => "COptionData(0x08/*)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public COptionDataHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        if (packet.Length < 56) { _log.Warn($"[{Name}] too short"); return; }

        byte[] b = packet.ToArray();
        long characterIndex = BitConverter.ToInt64(b, 48);
        byte[] resp = BuildFrame(b);
        bool found = false;

        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText =
                "SELECT SkillKey, GameOption, Qkey, Wkey, Ekey, ChatWindow, Rkey, QWERLevel, ChangeSkin " +
                "FROM OptionData WHERE CharacterIndex=?";
            cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = characterIndex });
            using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                found = true;
                // NULL ⇒ 全 0（原版：空串 atoi=0、hex 解码遇 NUL 即停）；只有「无行」才填 0xFF。
                if (!reader.IsDBNull(0))
                {
                    byte[] skillKey = reader[0] is byte[] bb
                        ? bb
                        : System.Text.Encoding.ASCII.GetBytes(Convert.ToString(reader[0]) ?? string.Empty);
                    Array.Copy(skillKey, 0, resp, 43, Math.Min(20, skillKey.Length));
                }

                resp[63] = GetByte(reader, 1);  // GameOption
                resp[64] = GetByte(reader, 2);  // Qkey
                resp[65] = GetByte(reader, 3);  // Wkey
                resp[66] = GetByte(reader, 4);  // Ekey
                resp[67] = GetByte(reader, 5);  // ChatWindow
                resp[68] = GetByte(reader, 6);  // Rkey
                int qwer = reader.IsDBNull(7) ? 0 : Convert.ToInt32(reader[7]);
                BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(72, 4), qwer);
                resp[76] = GetByte(reader, 8);  // ChangeSkin
            }
        }
        catch (Exception ex)
        {
            // 原版：查询失败与无行走同一默认分支 ⇒ 仍要回 80B。
            _log.Warn($"[{Name}] db error: {ex.Message} -> default frame");
        }

        if (!found)
        {
            ApplyNoRowDefaults(resp);
        }

        await connection.SendFrameAsDevsAsync(resp, 0x08, 0x00, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] query CharacterIndex={characterIndex} found={found}");
    }

    /// <summary>80B 帧头 + 两段回显（[43..] 留给行数据/默认值）。</summary>
    internal static byte[] BuildFrame(byte[] req)
    {
        var resp = new byte[FrameLen];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), FrameLen);
        resp[5] = 0xF9;
        resp[6] = 0x00;
        resp[8] = 0x08;
        CopyEcho(req, resp, 10, 22);
        CopyEcho(req, resp, 24, 42);
        return resp;
    }

    /// <summary>无行默认（原版常量）：[43..68]=FF×26 · [72..75]=FF×4 · [76]=0。</summary>
    internal static void ApplyNoRowDefaults(byte[] resp)
    {
        for (int i = 43; i < 69; i++) resp[i] = 0xFF;
        for (int i = 72; i < 76; i++) resp[i] = 0xFF;
        resp[76] = 0x00;
    }

    private static byte GetByte(DbDataReader reader, int i)
    {
        object v = reader[i];
        return v is DBNull ? (byte)0x00 : unchecked((byte)Convert.ToInt64(v));
    }

    private static void CopyEcho(byte[] req, byte[] resp, int start, int endInclusive)
    {
        int len = endInclusive - start + 1;
        if (req.Length >= endInclusive + 1)
            Array.Copy(req, start, resp, start, len);
    }
}
