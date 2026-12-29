using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// 0x90 翅膀兑换（WingExchangeItem）读写两支 —— 原版主分发器 <c>sub_1400296E0</c> case 0x90 的帧[6] 二级分派：
/// <list type="bullet">
/// <item><c>0x90/20</c> → <c>FUN_140069050</c>（ds_all_functions.c:70401）读，恒回包 56B；</item>
/// <item><c>0x90/21</c> → <c>FUN_140069300</c>（:70512）写，**无回包**。</item>
/// </list>
///
/// <para><b>0x90/20 读</b>：<c>SELECT * FROM WingExchangeItem WHERE CharacterIndex=?</c>，参数 i64@<b>48</b>。
/// 回帧 <c>local_6f=0x38</c>（长度 56）· <c>local_6a=0x900020</c> ⇒ <b>[6]=0x20 / [8]=0x90</b> ·
/// <c>local_66=req[10..11]</c> · <c>local_64+uStack_5d=req[12..22]</c>（[23] 原版未写）·
/// <c>local_58=req[24..31]</c> · <c>local_50</c>[32]（**0=有行 / 1=无行**）·
/// 五列取 SQLGetData 第 3..7 列（1 基）⇒ <c>local_4c</c>[36]=HeaderID · <c>local_48</c>[40]=GainOptionCnt ·
/// <c>local_44</c>[44]=ItemIndex · <c>local_40</c>[48]=SelectedItemID · <c>local_3c</c>[52]=OptionID。
/// <para>⚠ 批任务书写的「DB 五字段放 [32..51]」与伪码差 4B：<b>[32] 是结果字节</b>，五字段在 <b>[36..55]</b>
/// （56B 帧的末 4B 正被 OptionID 占满）。本轮按伪码。</para></para>
///
/// <para><b>0x90/21 写</b>：<c>SELECT * FROM WingExchangeItem WHERE CharacterIndex=?</c>（参数 i64@<b>56</b>）判行；
/// 无行 → <c>INSERT INTO WingExchangeItem (Account,Name,HeaderID,GainOptionCnt,ItemIndex,SelectedItemID,OptionID,CharacterIndex)
/// VALUES (?,?,?,?,?,?,?,?)</c>（Account@12 · Name@23 各按 10B 绑定）；有行 →
/// <c>UPDATE WingExchangeItem SET HeaderID=?,GainOptionCnt=?,ItemIndex=?,SelectedItemID=?,OptionID=? WHERE CharacterIndex=?</c>。
/// 五个 int 实参 @36/40/44/48/52，CharacterIndex i64@56；**无回帧**。</para>
/// </summary>
internal sealed class CWingExchangeHandler : IDataHandler
{
    /// <summary>0x90/20 回帧定长：<c>local_6f = 0x38</c>。</summary>
    internal const int ReadFrameLength = 56;

    private readonly byte _sub;
    public byte Head => 0x90;
    public byte? SubHead => _sub;
    public string Name => "CWingExchange(0x90/" + _sub.ToString("X2") + ")";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CWingExchangeHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _sub = sub; _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();

        if (_sub == 0x21)
        {
            await HandleSaveAsync(req, cancellationToken).ConfigureAwait(false);
            return;
        }
        if (_sub != 0x20)
        {
            _log.Warn($"[{Name}] unhandled sub=0x{_sub:X2}; dropped");
            return;
        }
        await HandleReadAsync(req, connection, cancellationToken).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------- 0x90/20 读

    private async Task HandleReadAsync(byte[] req, ServerConnection connection, CancellationToken cancellationToken)
    {
        if (req.Length < 56) { _log.Warn($"[{Name}] read too short: {req.Length} < 56"); return; }
        long characterIndex = BitConverter.ToInt64(req, 48);   // 参数指针 = req+0x30，8 字节

        bool found = false;
        int headerId = 0, gainOptionCnt = 0, itemIndex = 0, selectedItemId = 0, optionId = 0;

        try
        {
            using IDbConnection conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT * FROM WingExchangeItem WHERE CharacterIndex=?";
            cmd.Parameters.Add(QueryManagerCodec.P("@ci", OdbcType.BigInt, characterIndex));
            using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                found = true;
                // SQLGetData 列号 3..7（1 基）—— 表序 Account/Name/HeaderID/GainOptionCnt/ItemIndex/SelectedItemID/OptionID。
                headerId = ColumnAsInt32(reader, 3);
                gainOptionCnt = ColumnAsInt32(reader, 4);
                itemIndex = ColumnAsInt32(reader, 5);
                selectedItemId = ColumnAsInt32(reader, 6);
                optionId = ColumnAsInt32(reader, 7);
            }
        }
        catch (Exception ex)
        {
            // 原版同样回 56B（[32]=1，字段保持原值）。
            _log.Warn($"[{Name}] read db error: {ex.Message}");
        }

        byte[] resp = BuildReadFrame(req, found, headerId, gainOptionCnt, itemIndex, selectedItemId, optionId);
        await connection.SendFrameAsDevsAsync(resp, 0x90, 0x20, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] read CharacterIndex={characterIndex} found={found} HeaderID={headerId}");
    }

    /// <summary>
    /// 0x90/20 回帧（纯函数）：<b>定长 56B</b>，[6]=0x20 / [8]=0x90。
    /// [32]=结果字节（0 有行 / 1 无行）；五字段 [36..55]；无行时原版未赋值（栈残留）⇒ 本实现写 0。
    /// </summary>
    internal static byte[] BuildReadFrame(
        byte[] req, bool found, int headerId, int gainOptionCnt, int itemIndex, int selectedItemId, int optionId)
    {
        var resp = new byte[ReadFrameLength];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), ReadFrameLength);
        resp[5] = 0xF9;
        resp[6] = 0x20;     // local_6a = 0x00900020
        resp[8] = 0x90;
        Echo(req, resp, 10, 12);    // local_66
        Echo(req, resp, 12, 23);    // local_64(7B) + uStack_5d(4B)（[23] 原版未写）
        Echo(req, resp, 24, 32);    // local_58
        resp[32] = found ? (byte)0 : (byte)1;   // local_50
        if (found)
        {
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(36, 4), headerId);          // local_4c
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(40, 4), gainOptionCnt);     // local_48
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(44, 4), itemIndex);         // local_44
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(48, 4), selectedItemId);    // local_40
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(52, 4), optionId);          // local_3c
        }
        return resp;
    }

    // ---------------------------------------------------------------- 0x90/21 写

    /// <summary>0x90/21 请求切片。偏移逐项取 <c>FUN_140069300</c> 的 SQLBindParameter 实参。</summary>
    internal readonly record struct SaveRequest(
        string Account,
        string Name,
        int HeaderId,
        int GainOptionCnt,
        int ItemIndex,
        int SelectedItemId,
        int OptionId,
        long CharacterIndex);

    /// <summary>
    /// 0x90/21 纯解析：Account@12（原版按 10B 绑定）· Name@23（10B）· HeaderID@36 · GainOptionCnt@40 ·
    /// ItemIndex@44 · SelectedItemID@48 · OptionID@52 · CharacterIndex i64@<b>56</b>。长度守卫由调用方负责（≥64）。
    /// </summary>
    internal static SaveRequest ParseSaveRequest(byte[] req) => new(
        CharacterCore.ReadStr(req, 12, 10),
        CharacterCore.ReadStr(req, 23, 10),
        BitConverter.ToInt32(req, 36),
        BitConverter.ToInt32(req, 40),
        BitConverter.ToInt32(req, 44),
        BitConverter.ToInt32(req, 48),
        BitConverter.ToInt32(req, 52),
        BitConverter.ToInt64(req, 56));

    private async Task HandleSaveAsync(byte[] req, CancellationToken cancellationToken)
    {
        if (req.Length < 64) { _log.Warn($"[{Name}] save too short: {req.Length} < 64"); return; }
        SaveRequest s = ParseSaveRequest(req);

        try
        {
            using IDbConnection conn = _db.Create();

            bool exists;
            try { exists = await HasRowAsync(conn, s.CharacterIndex, cancellationToken).ConfigureAwait(false); }
            catch (Exception ex) { _log.Warn($"[{Name}] save probe failed: {ex.Message}"); exists = false; }

            using var cmd = (OdbcCommand)conn.CreateCommand();
            if (exists)
            {
                cmd.CommandText = "UPDATE WingExchangeItem SET HeaderID=?,GainOptionCnt=?,ItemIndex=?," +
                                  "SelectedItemID=?,OptionID=? WHERE CharacterIndex=?";
                cmd.Parameters.Add(QueryManagerCodec.P("@hd", OdbcType.Int, s.HeaderId));
                cmd.Parameters.Add(QueryManagerCodec.P("@go", OdbcType.Int, s.GainOptionCnt));
                cmd.Parameters.Add(QueryManagerCodec.P("@it", OdbcType.Int, s.ItemIndex));
                cmd.Parameters.Add(QueryManagerCodec.P("@si", OdbcType.Int, s.SelectedItemId));
                cmd.Parameters.Add(QueryManagerCodec.P("@op", OdbcType.Int, s.OptionId));
                cmd.Parameters.Add(QueryManagerCodec.P("@ci", OdbcType.BigInt, s.CharacterIndex));
            }
            else
            {
                cmd.CommandText = "INSERT INTO WingExchangeItem (Account,Name,HeaderID,GainOptionCnt,ItemIndex," +
                                  "SelectedItemID,OptionID,CharacterIndex) VALUES (?,?,?,?,?,?,?,?)";
                cmd.Parameters.Add(QueryManagerCodec.P("@ac", OdbcType.VarChar, s.Account));
                cmd.Parameters.Add(QueryManagerCodec.P("@nm", OdbcType.VarChar, s.Name));
                cmd.Parameters.Add(QueryManagerCodec.P("@hd", OdbcType.Int, s.HeaderId));
                cmd.Parameters.Add(QueryManagerCodec.P("@go", OdbcType.Int, s.GainOptionCnt));
                cmd.Parameters.Add(QueryManagerCodec.P("@it", OdbcType.Int, s.ItemIndex));
                cmd.Parameters.Add(QueryManagerCodec.P("@si", OdbcType.Int, s.SelectedItemId));
                cmd.Parameters.Add(QueryManagerCodec.P("@op", OdbcType.Int, s.OptionId));
                cmd.Parameters.Add(QueryManagerCodec.P("@ci", OdbcType.BigInt, s.CharacterIndex));
            }
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

            _log.Info($"[{Name}] save CharacterIndex={s.CharacterIndex} HeaderID={s.HeaderId} " +
                      $"GainOptionCnt={s.GainOptionCnt} ItemIndex={s.ItemIndex} SelectedItemID={s.SelectedItemId} " +
                      $"OptionID={s.OptionId} exists={exists}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] save db error: {ex.Message}");
        }
    }

    private static async Task<bool> HasRowAsync(IDbConnection conn, long characterIndex, CancellationToken cancellationToken)
    {
        using var cmd = (OdbcCommand)conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM WingExchangeItem WHERE CharacterIndex=?";
        cmd.Parameters.Add(QueryManagerCodec.P("@ci", OdbcType.BigInt, characterIndex));
        using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>按 1 基列号取 i32；列不存在或 NULL ⇒ 0（原版 SQLGetData 失败时缓冲保持原值）。</summary>
    private static int ColumnAsInt32(IDataRecord r, int oneBasedOrdinal)
    {
        int ordinal = oneBasedOrdinal - 1;
        if (ordinal < 0 || ordinal >= r.FieldCount) return 0;
        return r.IsDBNull(ordinal) ? 0 : Convert.ToInt32(r.GetValue(ordinal));
    }

    /// <summary>绝对偏移回显：请求短于该段时跳过（保持 0）。</summary>
    private static void Echo(byte[] req, byte[] resp, int start, int endExclusive)
    {
        int count = Math.Min(endExclusive, resp.Length) - start;
        if (count <= 0 || req.Length < start + count) return;
        Buffer.BlockCopy(req, start, resp, start, count);
    }
}
