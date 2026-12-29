using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using System.Text;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// 攻城战查询族 (实装 2026-09-05)。IDA 还原自分发器 sub_1400296E0 case 0x82/0x83/0x85/0x88
/// + builder sub_1400193F0/1400199F0/140019DA0/14001A3C0:
///   请求: [10..11]=MapSvrGroup (0x83 另有 [12..15] 回显)
///   公共回包: [0..9] DEVS头 [10..11]=echo req10 [12..15]=result(1=有数据 0=SQL失败) [16..17]=MapSvrGroup
///     0x82: len=28+28n [24..27]=count 记录@28: NPC_NUMBER/INDEX/DF_LEVEL/RG_LEVEL/MAXHP/HP(i32)+X/Y/DIR(byte) — 上限200
///     0x83: len=28+16n [20..23]=echo req12 记录@28: 名字8B+REG_MARKS(i32)+IS_GIVEUP/SEQ_NUM(byte) — 上限100
///     0x85: len=24+24n [20..23]=count 记录@24: 名字8B+REG_MARKS/GUILD_MEMBER/GM_LEVEL/SEQ_NUM(i32) — 上限100
///     0x88: len=24+20n [20..23]=count 记录@24: 名字8B+GUILD_ID/GUILD_INVOLVED/GUILD_SCORE(i32) — 上限100
///   result=1 且 0 条 = 无行(正常空);result=0 = SQL 失败(同原版)。
///   头部 [18..23] 原版为未初始化栈值,置 0 待对拍。
/// </summary>
internal abstract class CSiegeListHandlerBase : IDataHandler
{
    protected abstract byte Head { get; }
    protected abstract int MaxRows { get; }
    protected abstract int HeaderSize { get; }
    protected abstract string ProcName { get; }
    protected abstract int RecordSize { get; }
    protected abstract bool EchoCount24 { get; } // false: count 在 [24..27] (0x82/0x83 头 28B); true: [20..23] (0x85/0x88 头 24B)
    /// <summary>回帧 [10..11] 是否回显 req[10..11]（MapSvrGroup）。默认沿用既有行为；已实测不回显的头自己关掉。</summary>
    protected virtual bool EchoGroupAt10 => true;
    protected abstract void FillRecord(byte[] rec, IDataRecord row);

    protected readonly ServerLog _log;
    protected readonly IDbConnectionFactory _db;
    protected readonly DataServerOptions _options;

    protected CSiegeListHandlerBase(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public byte HeadByte => Head;
    byte IDataHandler.Head => Head;
    byte? IDataHandler.SubHead => null;
    string IDataHandler.Name => $"{GetType().Name}(0x{Head:X2})";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{((IDataHandler)this).Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 12) { _log.Warn($"[{((IDataHandler)this).Name}] too short"); return; }
        ushort mapSvrGroup = (ushort)(req[10] | (req[11] << 8));

        int result;
        var records = new List<byte[]>();
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = $"{{ CALL {ProcName}(?) }}";
            cmd.Parameters.Add(new OdbcParameter("@g", OdbcType.Int) { Value = (int)mapSvrGroup });
            using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (records.Count <= MaxRows && await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var rec = new byte[RecordSize];
                FillRecord(rec, reader);
                records.Add(rec);
            }
            result = 1;
        }
        catch (Exception ex)
        {
            _log.Warn($"[{((IDataHandler)this).Name}] db error: {ex.Message}");
            // 原版取行中途失败 ⇒ 丢弃已取行，只回空头（count=0）。
            records.Clear();
            result = 0;
        }

        int total = HeaderSize + records.Count * RecordSize;
        var resp = new byte[total];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), total);
        resp[5] = 0xF9; resp[8] = Head;
        // ★ 是否把 req[10..11]（MapSvrGroup）回显到回帧 [10..11]。2026-11-01 真库 A/B 判出 **0x82 不回显**
        //   （`82-00-rows`/`82-00-norow` 整帧 84/28 位里只有 [10] 这一位不同，组号只落 [16..17]），
        //   `0x81` 同形。未实测的头（0x83/0x84/0x85）保持既有行为，不拿一个头的结果推断整族。
        if (EchoGroupAt10 && req.Length >= 12) Array.Copy(req, 10, resp, 10, 2);
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(12, 4), result);
        BinaryPrimitives.WriteUInt16LittleEndian(resp.AsSpan(16, 2), mapSvrGroup);
        if (EchoCount24)
        {
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(20, 4), records.Count);
        }
        else
        {
            if (Head == 0x83 && req.Length >= 16)
                Array.Copy(req, 12, resp, 20, 4); // 原版 _8_[20..23]=req[12..15] 回显
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(24, 4), records.Count);
        }
        for (int i = 0; i < records.Count; i++)
            records[i].CopyTo(resp, HeaderSize + i * RecordSize);
        await connection.SendFrameAsDevsAsync(resp, Head, 0x00, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{((IDataHandler)this).Name}] mapSvr={mapSvrGroup} result={result} rows={records.Count} len={total}");
    }

    protected internal static void WriteStr8(byte[] rec, int off, IDataRecord row, string col)
    {
        try
        {
            int i = row.GetOrdinal(col);
            if (row.IsDBNull(i)) return;
            // 原版 strncpy 拷 DB 的 ANSI(GBK) 字节；ASCII 会把中文公会名写成 '?'（DS41-A1）。
            byte[] b = row.GetValue(i) as byte[] ?? Encoding.GetEncoding("GBK").GetBytes(Convert.ToString(row[i]) ?? string.Empty);
            Array.Copy(b, 0, rec, off, Math.Min(8, b.Length));
        }
        catch { }
    }

    protected static void WriteI32Col(byte[] rec, int off, IDataRecord row, string col, int def = -1)
    {
        try
        {
            int i = row.GetOrdinal(col);
            if (!row.IsDBNull(i))
                BinaryPrimitives.WriteInt32LittleEndian(rec.AsSpan(off, 4), Convert.ToInt32(row[i]));
            else
                BinaryPrimitives.WriteInt32LittleEndian(rec.AsSpan(off, 4), def);
        }
        catch { BinaryPrimitives.WriteInt32LittleEndian(rec.AsSpan(off, 4), def); }
    }

    protected static void WriteByteCol(byte[] rec, int off, IDataRecord row, string col, byte def = 0xFF)
    {
        try
        {
            int i = row.GetOrdinal(col);
            rec[off] = row.IsDBNull(i) ? def : Convert.ToByte(row[i]);
        }
        catch { rec[off] = def; }
    }
}

internal sealed class CSiegeNpcInfoHandler : CSiegeListHandlerBase
{
    protected override byte Head => 0x82;
    protected override int MaxRows => 200;
    protected override int HeaderSize => 28;
    protected override string ProcName => "WZ_CS_GetCastleNpcInfo";
    protected override int RecordSize => 28;
    protected override bool EchoCount24 => false;
    protected override bool EchoGroupAt10 => false;   // ★ 2026-11-01 真库 A/B：`82-00-rows`/`82-00-norow` 里原版 [10..11]=0
    public CSiegeNpcInfoHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options) : base(log, db, options) { }
    protected override void FillRecord(byte[] rec, IDataRecord row)
    {
        WriteI32Col(rec, 0, row, "NPC_NUMBER");
        WriteI32Col(rec, 4, row, "NPC_INDEX");
        WriteI32Col(rec, 8, row, "NPC_DF_LEVEL");
        WriteI32Col(rec, 12, row, "NPC_RG_LEVEL");
        WriteI32Col(rec, 16, row, "NPC_MAXHP");
        WriteI32Col(rec, 20, row, "NPC_HP");
        WriteByteCol(rec, 24, row, "NPC_X");
        WriteByteCol(rec, 25, row, "NPC_Y");
        WriteByteCol(rec, 26, row, "NPC_DIR");
    }
}

internal sealed class CSiegeGuildMarkHandler : CSiegeListHandlerBase
{
    protected override byte Head => 0x83;
    protected override int MaxRows => 100;
    protected override int HeaderSize => 28;
    protected override string ProcName => "WZ_CS_GetAllGuildMarkRegInfo";
    protected override int RecordSize => 16;
    protected override bool EchoCount24 => false;
    public CSiegeGuildMarkHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options) : base(log, db, options) { }
    protected override void FillRecord(byte[] rec, IDataRecord row)
    {
        WriteStr8(rec, 0, row, "REG_SIEGE_GUILD");
        WriteI32Col(rec, 8, row, "REG_MARKS");
        try
        {
            int i = row.GetOrdinal("IS_GIVEUP");
            rec[12] = row.IsDBNull(i) ? (byte)0 : (byte)(Convert.ToInt32(row[i]) > 0 ? 1 : 0);
        }
        catch { rec[12] = 0; }
        WriteByteCol(rec, 13, row, "SEQ_NUM");
    }
}

internal sealed class CSiegeCalcGuildHandler : CSiegeListHandlerBase
{
    protected override byte Head => 0x85;
    protected override int MaxRows => 100;
    protected override int HeaderSize => 24;
    protected override string ProcName => "WZ_CS_GetCalcRegGuildList";
    protected override int RecordSize => 24;
    protected override bool EchoCount24 => true;
    public CSiegeCalcGuildHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options) : base(log, db, options) { }
    protected override void FillRecord(byte[] rec, IDataRecord row)
    {
        WriteStr8(rec, 0, row, "REG_SIEGE_GUILD");
        WriteI32Col(rec, 8, row, "REG_MARKS");
        WriteI32Col(rec, 12, row, "GUILD_MEMBER");
        WriteI32Col(rec, 16, row, "GM_LEVEL");
        WriteI32Col(rec, 20, row, "SEQ_NUM");
    }
}

internal sealed class CSiegeGuildInfoHandler : CSiegeListHandlerBase
{
    protected override byte Head => 0x88;
    protected override int MaxRows => 100;
    protected override int HeaderSize => 24;
    protected override string ProcName => "WZ_CS_GetSiegeGuildInfo";
    protected override int RecordSize => 20;
    protected override bool EchoCount24 => true;
    public CSiegeGuildInfoHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options) : base(log, db, options) { }
    protected override void FillRecord(byte[] rec, IDataRecord row)
    {
        WriteStr8(rec, 0, row, "GUILD_NAME");
        WriteI32Col(rec, 8, row, "GUILD_ID");
        WriteI32Col(rec, 12, row, "GUILD_INVOLVED");
        WriteI32Col(rec, 16, row, "GUILD_SCORE");
    }
}
