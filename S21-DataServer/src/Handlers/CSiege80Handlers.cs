using System.Buffers.Binary;
using System.Data;
using System.Text;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// 0x80/0x03 ReqNpcBuy — 反编译 FUN_140024c20 (L25144)。
///   回包 0x24=36B: [12]=result [16..17]=MapSvrGroup
///                  [20..23]=req[0x0c] [24..27]=req[0x10] [28..31]=req[0x14] [32..35]=req[0x2c]
///   SQL: EXEC WZ_CS_ReqNpcBuy %d×10（@iMapSvrGroup @iNpcNumber @iNpcIndex @iNpcDfLevel
///        @iNpcRgLevel @iNpcMaxHp @iNpcHp @btNpcX @btNpcY @btNpcDIR）
/// </summary>
internal sealed class CSiegeNpcBuyHandler : CSiegeWriteHandlerBase
{
    public CSiegeNpcBuyHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options) : base(log, db, options) { }

    protected override byte SubCode => 0x03;
    protected override int FrameSize => 0x24;
    protected override int MinRequestSize => 0x2B;
    protected override string ProcName => "WZ_CS_ReqNpcBuy";

    protected override object[] BuildArguments(byte[] req) => new object[]
    {
        (int)ReadU16(req, 10),  // @iMapSvrGroup
        ReadI32(req, 0x10),     // @iNpcNumber
        ReadI32(req, 0x14),     // @iNpcIndex
        ReadI32(req, 0x18),     // @iNpcDfLevel
        ReadI32(req, 0x1C),     // @iNpcRgLevel
        ReadI32(req, 0x20),     // @iNpcMaxHp
        ReadI32(req, 0x24),     // @iNpcHp
        req[0x28],              // @btNpcX  (TINYINT)
        req[0x29],              // @btNpcY
        req[0x2A],              // @btNpcDIR
    };

    protected override void FillEcho(byte[] req, byte[] resp)
    {
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(20, 4), ReadI32(req, 0x0C));
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(24, 4), ReadI32(req, 0x10));
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(28, 4), ReadI32(req, 0x14));
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(32, 4), ReadI32(req, 0x2C));
    }
}

/// <summary>
/// 0x80/0x05 ReqNpcUpgrade — 反编译 FUN_140024f00 (L25270)。
///   回包 0x2c=44B: [12]=result [16..17]=MapSvrGroup [20..23]=req[0x0c] [24..27]=req[0x10]
///                  [28..31]=req[0x14] [32..35]=req[0x18] [36..39]=req[0x1c] [40..43]=req[0x20]
///   SQL: EXEC WZ_CS_ReqNpcUpgrade %d×5
///   result 语义与原版一致：有行且 QueryResult != 0 → 1；== 0 → 0；无该列 → 1；无行/失败 → 0
/// </summary>
internal sealed class CSiegeNpcUpgradeHandler : CSiegeWriteHandlerBase
{
    public CSiegeNpcUpgradeHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options) : base(log, db, options) { }

    protected override byte SubCode => 0x05;
    protected override int FrameSize => 0x2C;
    protected override int MinRequestSize => 0x24;
    protected override string ProcName => "WZ_CS_ReqNpcUpgrade";

    protected override object[] BuildArguments(byte[] req) => new object[]
    {
        (int)ReadU16(req, 10),  // @iMapSvrGroup
        ReadI32(req, 0x10),     // @iNpcNumber
        ReadI32(req, 0x14),     // @iNpcIndex
        ReadI32(req, 0x18),     // @iNpcUpType
        ReadI32(req, 0x1C),     // @iNpcUpValue
    };

    protected override void FillEcho(byte[] req, byte[] resp)
    {
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(20, 4), ReadI32(req, 0x0C));
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(24, 4), ReadI32(req, 0x10));
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(28, 4), ReadI32(req, 0x14));
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(32, 4), ReadI32(req, 0x18));
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(36, 4), ReadI32(req, 0x1C));
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(40, 4), ReadI32(req, 0x20));
    }

    protected override int ResolveResult(bool opened, bool rowPresent, bool columnPresent, int columnValue)
    {
        if (!opened || !rowPresent) return 0;
        if (!columnPresent) return 1;
        return columnValue != 0 ? 1 : 0;
    }
}

/// <summary>
/// 0x80/0x07 ModifyTaxRate — 反编译 FUN_140018280 (WZ_CS_ModifyTaxRate 辅助函数)。
///   本 case 的分发体与 0x00 一样内联在分发器里（Ghidra 未反出），由 IDA 导出补全：
///     ida_pseudo/ds_pseudo/shard_000.json → "0x1400296e0" → case 0x80 / case 7（L4038-4060）
///   原版原文：
///     strcpy(_8_, "8 ");                        // [0]=0x38 [1]=0x20(帧长32) [2]=0
///     _8_[5] = -7; *(_DWORD*)&_8_[6] = 8388615; // 0x800007 → [6]=0x07 [8]=0x80
///     *(_WORD*)&_8_[16] = *(_WORD*)(v3+10);     // [16..17] = MapSvrGroup
///     *(_DWORD*)&_8_[20] = *(_DWORD*)(v3+12);   // [20..23] = req[12..15] 回显
///     sub_140018280(ctx, MapSvrGroup, *(_DWORD*)(v3+16), *(_DWORD*)(v3+20), _8_, &n10, idx)
///     *(_DWORD*)&_8_[12] = (v288 ? 0 : n10);
///   即：@iTaxKind = req[16..19]、@iTaxRate = req[20..23]（**不是** [0x0c]/[0x10]）。
///   成果列：SP 返回 TaxKind / QueryResult / TaxRate；辅助函数把 TaxKind 写 buf+0x18、TaxRate 写 buf+0x1c。
/// </summary>
internal sealed class CSiegeTaxRateHandler : CSiegeWriteHandlerBase
{
    private int _taxKind;
    private int _taxRate;

    public CSiegeTaxRateHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options) : base(log, db, options) { }

    protected override byte SubCode => 0x07;
    protected override int FrameSize => 0x20;
    protected override int MinRequestSize => 0x18;
    protected override string ProcName => "WZ_CS_ModifyTaxRate";

    protected override object[] BuildArguments(byte[] req) => new object[]
    {
        (int)ReadU16(req, 10),  // @iMapSvrGroup   ← _8_[16] = req[10..11]
        ReadI32(req, 0x10),     // @iTaxKind       ← *(_DWORD*)(v3 + 16)
        ReadI32(req, 0x14),     // @iTaxRate       ← *(_DWORD*)(v3 + 20)
    };

    protected override void FillEcho(byte[] req, byte[] resp)
    {
        // *(_DWORD *)&_8_[20] = *(_DWORD *)(v3 + 12)
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(20, 4), ReadI32(req, 0x0C));
    }

    protected override void OnRow(IDataRecord reader)
    {
        _taxKind = ReadColumn(reader, "TaxKind");
        _taxRate = ReadColumn(reader, "TaxRate");
    }

    protected override void FillFromRow(byte[] resp)
    {
        if (!LastRowPresent) return;   // 无行/失败时帧内保持 0，不残留上一请求的税率字段
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(24, 4), _taxKind);
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(28, 4), _taxRate);
    }

    internal static int ReadColumn(IDataRecord reader, string name)
    {
        try
        {
            int ordinal = reader.GetOrdinal(name);
            return reader.IsDBNull(ordinal) ? 0 : Convert.ToInt32(reader[ordinal]);
        }
        catch (IndexOutOfRangeException)
        {
            return 0;
        }
    }
}

/// <summary>
/// 0x80/0x09 ModifyCastleSchedule — 反编译 FUN_140025260 (L25423)。
///   回包 0x20=32B: [12]=result [16..17]=MapSvrGroup [20..23]=req[0x0c]
///                  [24..25]=req[0x10](u16) [26]=req[0x12] [27]=req[0x13]
///                  [28..29]=req[0x14](u16) [30]=req[0x16] [31]=req[0x17]
///   SQL: EXEC WZ_CS_ModifyCastleSchedule %d, '%d-%d-%d 00:00:00', '%d-%d-%d 00:00:00'
///        @dtStartDate/@dtEndDate 为 varchar(18)，原版用 %d 无补零
///   result: 成功路径取 QueryResult（无该列 → -1）；SQL 失败路径 → 0
/// </summary>
internal sealed class CSiegeScheduleHandler : CSiegeWriteHandlerBase
{
    public CSiegeScheduleHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options) : base(log, db, options) { }

    protected override byte SubCode => 0x09;
    protected override int FrameSize => 0x20;
    protected override int MinRequestSize => 0x18;
    protected override string ProcName => "WZ_CS_ModifyCastleSchedule";

    protected override object[] BuildArguments(byte[] req) => new object[]
    {
        (int)ReadU16(req, 10),                              // @iMapSvrGroup
        $"{ReadU16(req, 0x10)}-{req[0x12]}-{req[0x13]} 00:00:00",  // @dtStartDate
        $"{ReadU16(req, 0x14)}-{req[0x16]}-{req[0x17]} 00:00:00",  // @dtEndDate
    };

    protected override void FillEcho(byte[] req, byte[] resp)
    {
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(20, 4), ReadI32(req, 0x0C));
        BinaryPrimitives.WriteUInt16LittleEndian(resp.AsSpan(24, 2), ReadU16(req, 0x10));
        resp[26] = req[0x12];
        resp[27] = req[0x13];
        BinaryPrimitives.WriteUInt16LittleEndian(resp.AsSpan(28, 2), ReadU16(req, 0x14));
        resp[30] = req[0x16];
        resp[31] = req[0x17];
    }
}

/// <summary>
/// 0x80/0x0B ModifySiegeEnd — 反编译 FUN_140025560 (L25547)。
///   回包 0x18=24B: [12]=result [16..17]=MapSvrGroup
///   SQL: EXEC WZ_CS_ModifySiegeEnd %d, %d（@iMapSvrGroup @iSiegeEnded=req[0x0c]）
/// </summary>
internal sealed class CSiegeModifySiegeEndHandler : CSiegeWriteHandlerBase
{
    public CSiegeModifySiegeEndHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options) : base(log, db, options) { }

    protected override byte SubCode => 0x0B;
    protected override int FrameSize => 0x18;
    protected override int MinRequestSize => 0x10;
    protected override string ProcName => "WZ_CS_ModifySiegeEnd";

    protected override object[] BuildArguments(byte[] req) => new object[]
    {
        (int)ReadU16(req, 10),  // @iMapSvrGroup
        ReadI32(req, 0x0C),     // @iSiegeEnded
    };
}

/// <summary>
/// 0x80/0x0E ResetCastleSiege — 反编译 FUN_140025840 (L25688)。
///   回包 0x14=20B: [12]=result [16..17]=MapSvrGroup
///   SQL: EXEC WZ_CS_ResetCastleSiege %d（单参 = MapSvrGroup；反编译里 %d 实参被 Ghidra 略去，
///        建库脚本 @iMapSvrGroup 单参可证）
/// </summary>
internal sealed class CSiegeResetCastleSiegeHandler : CSiegeWriteHandlerBase
{
    public CSiegeResetCastleSiegeHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options) : base(log, db, options) { }

    protected override byte SubCode => 0x0E;
    protected override int FrameSize => 0x14;
    protected override string ProcName => "WZ_CS_ResetCastleSiege";

    protected override object[] BuildArguments(byte[] req) => new object[] { (int)ReadU16(req, 10) };
}

/// <summary>
/// 0x80/0x16 ReqNpcRemove — 反编译 FUN_140025cb0 (L25943)。
///   回包 0x1c=28B: [12]=result [16..17]=MapSvrGroup [20..23]=req[0x0c] [24..27]=req[0x10]
///   SQL: EXEC WZ_CS_ReqNpcRemove %d, %d, %d（@iMapSvrGroup @iNpcNumber @iNpcIndex）
/// </summary>
internal sealed class CSiegeNpcRemoveHandler : CSiegeWriteHandlerBase
{
    public CSiegeNpcRemoveHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options) : base(log, db, options) { }

    protected override byte SubCode => 0x16;
    protected override int FrameSize => 0x1C;
    protected override int MinRequestSize => 0x14;
    protected override string ProcName => "WZ_CS_ReqNpcRemove";

    protected override object[] BuildArguments(byte[] req) => new object[]
    {
        (int)ReadU16(req, 10),  // @iMapSvrGroup
        ReadI32(req, 0x0C),     // @iNpcNumber
        ReadI32(req, 0x10),     // @iNpcIndex
    };

    protected override void FillEcho(byte[] req, byte[] resp)
    {
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(20, 4), ReadI32(req, 0x0C));
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(24, 4), ReadI32(req, 0x10));
    }
}

/// <summary>
/// 0x80/0x19 ResetCastleTaxInfo — 反编译 FUN_140025f20 (L26059)。
///   回包 0x14=20B: [12]=result [16..17]=MapSvrGroup
///   SQL: EXEC WZ_CS_ResetCastleTaxInfo %d（@iMapSvrGroup）
/// </summary>
internal sealed class CSiegeResetCastleTaxHandler : CSiegeWriteHandlerBase
{
    public CSiegeResetCastleTaxHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options) : base(log, db, options) { }

    protected override byte SubCode => 0x19;
    protected override int FrameSize => 0x14;
    protected override string ProcName => "WZ_CS_ResetCastleTaxInfo";

    protected override object[] BuildArguments(byte[] req) => new object[] { (int)ReadU16(req, 10) };
}

/// <summary>
/// 0x80/0x1A ResetSiegeGuildInfo — 反编译 FUN_1400260d0 (L26131)。
///   回包 0x14=20B: [12]=result [16..17]=MapSvrGroup
///   SQL: EXEC WZ_CS_ResetSiegeGuildInfo %d（@iMapSvrGroup）
/// </summary>
internal sealed class CSiegeResetSiegeGuildHandler : CSiegeWriteHandlerBase
{
    public CSiegeResetSiegeGuildHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options) : base(log, db, options) { }

    protected override byte SubCode => 0x1A;
    protected override int FrameSize => 0x14;
    protected override string ProcName => "WZ_CS_ResetSiegeGuildInfo";

    protected override object[] BuildArguments(byte[] req) => new object[] { (int)ReadU16(req, 10) };
}

/// <summary>
/// 0x80/0x1B ResetRegSiegeInfo — 反编译 FUN_140026280 (L26203)。
///   回包 0x14=20B: [12]=result [16..17]=MapSvrGroup
///   SQL: EXEC WZ_CS_ResetRegSiegeInfo %d（@iMapSvrGroup）
/// </summary>
internal sealed class CSiegeResetRegSiegeHandler : CSiegeWriteHandlerBase
{
    public CSiegeResetRegSiegeHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options) : base(log, db, options) { }

    protected override byte SubCode => 0x1B;
    protected override int FrameSize => 0x14;
    protected override string ProcName => "WZ_CS_ResetRegSiegeInfo";

    protected override object[] BuildArguments(byte[] req) => new object[] { (int)ReadU16(req, 10) };
}
/// <summary>
/// 0x80/0x00 GetCastleTotalInfo — 分发体内联在分发器里（Ghidra 未反出），由 IDA 导出补全：
///   ida_pseudo/ds_pseudo/shard_000.json → "0x1400296e0" → case 0x80 / case 0（L3995-4022）
///   辅证：sub_140017250 完整反编译（IDA 0x140017250，333 行）
///
///   原版原文：
///     strcpy(_8P, "8@");                        // [0]=0x38 [1]=0x40(帧长 64) [2]=0
///     _8P[5] = -7; *(_DWORD*)&_8P[6] = 0x800000;// [5]=0xF9 [6]=0x00 [8]=0x80
///     *(_WORD*)&_8P[3] = 0;                     // [3..4] = 0
///     *(_WORD*)&_8P[16] = *(_WORD*)(v3 + 10);   // [16..17] = MapSvrGroup
///     v285 = sub_140017250(v5, MapSvrGroup, *(_DWORD*)(v3 + 12), &v534, idx);
///     if (v285) { _8P[12] = 0; }                // SP 失败 → result 0，结构体不拷贝
///     else { _8P[12] = 1; &_8P[18] ← &v534 起 46 字节; }
///     sub_1400772F0(conn, _8P, 64);
///
///   SQL: EXEC WZ_CS_GetCastleTotalInfo %d, %d
///        = (MapSvrGroup, req[12..15])；建库脚本：@iMapSvrGroup SMALLINT, @iCastleEventCycle INT
///
///   结构体逐列取自 sub_140017250 的写入点（a4 偏移 = 帧偏移 − 18）：
///     a4+0  u16  SYEAR                  → 帧 [18..19]   无列 = -1 (0xFFFF)
///     a4+2  u8   SMONTH                 → 帧 [20]       无列 = 0xFF
///     a4+3  u8   SDAY                   → 帧 [21]       0xFF
///     a4+4  u16  EYEAR                  → 帧 [22..23]   0xFFFF
///     a4+6  u8   EMONTH                 → 帧 [24]       0xFF
///     a4+7  u8   EDAY                   → 帧 [25]       0xFF
///     a4+8  u8   SIEGE_GUILDLIST_SETTED → 帧 [26]       0xFF
///     a4+9  u8   SIEGE_ENDED            → 帧 [27]       0xFF
///     a4+10 u8   CASTLE_OCCUPY          → 帧 [28]       0xFF
///     a4+11 char[9] OWNER_GUILD         → 帧 [29..37]   无列 = 9 字节全 0
///     a4+24 i64  MONEY                  → 帧 [40..47]   无列 = -1
///     a4+32 i32  TAX_RATE_CHAOS         → 帧 [48..51]   -1
///     a4+36 i32  TAX_RATE_STORE         → 帧 [52..55]   -1
///     a4+40 i32  TAX_HUNT_ZONE          → 帧 [56..59]   -1
///     a4+44 i32  FIRST_CREATE           → 帧 [60..63]
///
///   ★ 2026-11-01 真库 A/B（`80-00-row`）改掉了本档旧的三处抄录错误（**以实测帧为准**）：
///     ① 尾部整段**不是** [42..49]/[50..61]/[62..63]，而是与 `0x81` 同一份结构块 ⇒ MONEY [40..47]、
///        税率 [48/52/56]、FIRST_CREATE **完整 i32** @ [60..63]（旧文本说的「分发器只拷 46 字节 ⇒ 高 2 字节
///        被 64B 截断」不成立，实测原版第一创建支就在 [60] 给 1、[61..63] 给 0）；
///     ② `money` 列**向零截断**不是四舍五入（123456.78 ⇒ 原版 123456，`Convert.ToInt64` 会给 123457）；
///     ③ 回帧 [10..11] 本 head 就是 0（不回显 req[10..11]）——同族的 `0x81`/`0x82` 实测同样不回显。
///   ⚠ 自建支（库里无该组行 ⇒ SP 自己 INSERT 今天那行、FIRST_CREATE=1）的 [30..36] 在原版是**上一帧公会名的残留**：
///     同进程先跑过带名字的行走这条 ⇒ 那里给 "BSiegeA"；单独跑这条 ⇒ 全 00。值随进程先前处理过什么变 ⇒ 未初始化，
///     对拍把 [30..36] 收出窗口，本实现保持 0（两种跑法下 [29] 与 [37] 都是 00 ⇒ 那两位仍在窗口逐字节比）。
///   result：SP 取到行 → 1；无行 / SQL 失败 → 0（**不是** QueryResult 语义，见分发器 v285 分支）。
/// </summary>
internal sealed class CSiegeCastleTotalInfoHandler : CSiegeWriteHandlerBase
{
    private const int StructBase = 18;

    private bool _hasRow;
    private int _sYear, _sMonth, _sDay, _eYear, _eMonth, _eDay;
    private int _guildListSetted, _siegeEnded, _castleOccupy;
    private string _ownerGuild = string.Empty;
    private long _money;
    private int _taxRateChaos, _taxRateStore, _taxHuntZone, _firstCreate;
    private readonly byte[] _ownerGuildBytes = new byte[8];

    public CSiegeCastleTotalInfoHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
        : base(log, db, options) { }

    protected override byte SubCode => 0x00;
    protected override int FrameSize => 0x40;          // 64
    protected override int MinRequestSize => 0x10;
    protected override string ProcName => "WZ_CS_GetCastleTotalInfo";

    protected override object[] BuildArguments(byte[] req) => new object[]
    {
        (int)ReadU16(req, 10),  // @iMapSvrGroup     ← _8P[16] = req[10..11]
        ReadI32(req, 0x0C),     // @iCastleEventCycle ← *(_DWORD *)(v3 + 12)
    };

    /// <summary>原版：sub_140017250 返回 0（取到行）→ result 1；返回 1（无行/失败）→ result 0。</summary>
    protected override int ResolveResult(bool opened, bool rowPresent, bool columnPresent, int columnValue) =>
        opened && rowPresent ? 1 : 0;

    protected override void OnRow(IDataRecord reader)
    {
        _hasRow = true;
        _sYear = ReadInt(reader, "SYEAR", -1);
        _sMonth = ReadInt(reader, "SMONTH", -1);
        _sDay = ReadInt(reader, "SDAY", -1);
        _eYear = ReadInt(reader, "EYEAR", -1);
        _eMonth = ReadInt(reader, "EMONTH", -1);
        _eDay = ReadInt(reader, "EDAY", -1);
        _guildListSetted = ReadInt(reader, "SIEGE_GUILDLIST_SETTED", -1);
        _siegeEnded = ReadInt(reader, "SIEGE_ENDED", -1);
        _castleOccupy = ReadInt(reader, "CASTLE_OCCUPY", -1);
        _ownerGuild = ReadText(reader, "OWNER_GUILD");
        _money = ReadInt64(reader, "MONEY", -1L);
        _taxRateChaos = ReadInt(reader, "TAX_RATE_CHAOS", -1);
        _taxRateStore = ReadInt(reader, "TAX_RATE_STORE", -1);
        _taxHuntZone = ReadInt(reader, "TAX_HUNT_ZONE", -1);
        _firstCreate = ReadInt(reader, "FIRST_CREATE", -1);
    }

    protected override void FillFromRow(byte[] resp)
    {
        if (!_hasRow)
        {
            return; // 原版 SP 失败时不拷贝结构体（栈残留），本实现保持全 0
        }

        Array.Clear(_ownerGuildBytes);
        if (_ownerGuild.Length > 0)
        {
            GbkInit.Ensure();
            byte[] encoded = Encoding.GetEncoding("GBK").GetBytes(_ownerGuild);
            Array.Copy(encoded, _ownerGuildBytes, Math.Min(8, encoded.Length));
        }

        BinaryPrimitives.WriteUInt16LittleEndian(resp.AsSpan(StructBase + 0, 2), (ushort)_sYear);
        resp[StructBase + 2] = (byte)_sMonth;
        resp[StructBase + 3] = (byte)_sDay;
        BinaryPrimitives.WriteUInt16LittleEndian(resp.AsSpan(StructBase + 4, 2), (ushort)_eYear);
        resp[StructBase + 6] = (byte)_eMonth;
        resp[StructBase + 7] = (byte)_eDay;
        resp[StructBase + 8] = (byte)_guildListSetted;
        resp[StructBase + 9] = (byte)_siegeEnded;
        resp[StructBase + 10] = (byte)_castleOccupy;
        _ownerGuildBytes.CopyTo(resp, StructBase + 11);          // [29..36] 8 字节
        resp[StructBase + 19] = 0;                               // [37] 字符串终止位
        // ★ 2026-11-01 真库 A/B（`80-00-row`）改掉了旧抄录的整段尾部偏移：原版把 MONEY 放在 **[40..47]**、
        //   三根税率在 **[48]/[52]/[56]**、FIRST_CREATE 是**完整 i32 @ [60..63]**（旧抄录写 [42..49]/[50..61]
        //   并说「分发器只拷 46 字节 ⇒ FIRST_CREATE 高 2 字节被截断」，实测原版不截；[38..39] 两侧都是 0）。
        //   这与 `0x81` 的合体帧用的是**同一份结构块**（那边抄录本来就是 40/48/52/56/60）⇒ 两个 head 归一。
        BinaryPrimitives.WriteInt64LittleEndian(resp.AsSpan(40, 8), _money);
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(48, 4), _taxRateChaos);
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(52, 4), _taxRateStore);
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(56, 4), _taxHuntZone);
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(60, 4), _firstCreate);
    }

    private static int ReadInt(IDataRecord reader, string column, int fallback)
    {
        try
        {
            int ordinal = reader.GetOrdinal(column);
            return reader.IsDBNull(ordinal) ? fallback : Convert.ToInt32(reader[ordinal]);
        }
        catch (IndexOutOfRangeException)
        {
            return fallback;
        }
    }

    private static long ReadInt64(IDataRecord reader, string column, long fallback)
    {
        try
        {
            int ordinal = reader.GetOrdinal(column);
            return reader.IsDBNull(ordinal) ? fallback : TruncateToInteger(reader[ordinal], fallback);
        }
        catch (IndexOutOfRangeException)
        {
            return fallback;
        }
    }

    private static string ReadText(IDataRecord reader, string column)
    {
        try
        {
            int ordinal = reader.GetOrdinal(column);
            return reader.IsDBNull(ordinal) ? string.Empty : Convert.ToString(reader[ordinal]) ?? string.Empty;
        }
        catch (IndexOutOfRangeException)
        {
            return string.Empty;
        }
    }
}
/// <summary>
/// 0x80/0x10 ReqRegGuildMark — 反编译 FUN_140025ad0 (L25831) + 辅助 FUN_140018d60 (L17719)。
///   回包 0x28=40B，帧头常量 0x800010：
///     [12..15] = result（辅助函数 *param_5 = QueryResult；辅助失败 → 0）
///     [16..17] = MapSvrGroup  ← req[10..11]
///     [20..23] = req[0x0c]
///     [24..31] = 行会名 8B（辅助函数 *(u64*)(param_4+0x18) = *param_3，仅在取到行时写入）
///     [32..35] = req[0x18]
///     [36..39] = REG_MARKS（辅助函数 *(u32*)(param_4+0x24)）
///   SQL: EXEC WZ_CS_ReqRegGuildMark %d, 单引号包裹的 %s = (MapSvrGroup, 行会名)
///
///   行会名来源：分发体先把 req[0x10..0x17] 8 字节搬进 9 字节缓冲并把第 9 字节清零（local_40 = 0），
///   再作为 C 串传进辅助函数。
///
///   **原版的前置黑名单校验**（FUN_140018d60 L17741-17753）：
///     for (i = 0; i < strlen(name); i++)
///         if (name[i] < 0x28 && ((0x8500000000ULL >> (name[i] & 0x3f)) & 1))
///             return 1;   // 直接回 result=0，不碰数据库
///   掩码 0x8500000000 置位在 bit39 / bit34 / bit32 → 即**拒绝字节 0x27 单引号、0x22 双引号、0x20 空格**。
///   原版 SQL 裸拼 '%s'，这条就是它自己的注入/空格防护；本实现 1:1 复刻（虽然我们改用参数化）。
/// </summary>
internal sealed class CSiegeNpcMarkHandler : CSiegeWriteHandlerBase
{
    private int _regMarks;

    public CSiegeNpcMarkHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
        : base(log, db, options) { }

    protected override byte SubCode => 0x10;
    protected override int FrameSize => 0x28;
    protected override int MinRequestSize => 0x1C;
    protected override string ProcName => "WZ_CS_ReqRegGuildMark";

    protected override object[] BuildArguments(byte[] req) => new object[]
    {
        (int)ReadU16(req, 10),   // @iMapSvrGroup
        ReadGuildName(req),      // 行会名（原版 '%s'）
    };

    protected override bool TryAccept(byte[] req, out string reason) =>
        // 同一段门与 0x0A/0x0C/0x0D/0x11/0x12 共用（基类 TryAcceptSiegeGuildName，掩码 0x8500000000）。
        TryAcceptSiegeGuildName(req, "FUN_140018d60", out reason);

    protected override void FillEcho(byte[] req, byte[] resp)
    {
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(20, 4), ReadI32(req, 0x0C));
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(32, 4), ReadI32(req, 0x18));
    }

    protected override void OnRow(IDataRecord reader)
    {
        _regMarks = CSiegeTaxRateHandler.ReadColumn(reader, "REG_MARKS");
    }

    protected override void FillFromRow(byte[] resp)
    {
        // 辅助函数 sub_140018D60（IDA，92 行已读）:
        //   n100 = SQLFetch(...);
        //   if (n100 == 100 || n100 == -1) { close; return 1; }   ← 无行/出错时整块不写
        //   *((_QWORD *)p_n56 + 3) = *(_QWORD *)a3;               ← 帧[24..31] = 行会名
        //   *((_DWORD *)p_n56 + 9) = REG_MARKS;                   ← 帧[36..39]
        // 2026-09-12 修正：原先这里写的是 _name 字段，但该字段是 new byte[8] 且**从未被赋值**，
        // 于是永远回 8 个 0 —— 实测原版这里回的是真实行会名，落库一致但回包不同。
        if (LastSqlOk && LastRowPresent && LastRequest.Length >= 0x18)
        {
            Array.Copy(LastRequest, 0x10, resp, 24, 8);
        }

        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(36, 4), _regMarks);
    }

    private static byte[] ReadNameBytes(byte[] req)
    {
        var buf = new byte[8];
        if (req.Length >= 0x18)
        {
            Array.Copy(req, 0x10, buf, 0, 8);
        }
        return buf;
    }

    private static string ReadGuildName(byte[] req)
    {
        byte[] raw = ReadNameBytes(req);
        int end = Array.IndexOf(raw, (byte)0);
        if (end < 0)
        {
            end = raw.Length;
        }

        GbkInit.Ensure();
        return Encoding.GetEncoding("GBK").GetString(raw, 0, end);
    }
}

/// <summary>
/// 0x80/0x18 ModifyMoney — 反编译 FUN_140025e70 (L26020) + 辅助 FUN_140018510 (L17367)。
///   回包 0x14=20B，帧头常量 0x800018：[12..15]=result [16..17]=MapSvrGroup
///   SQL: EXEC WZ_CS_ModifyMoney %d, %d = (MapSvrGroup, req[0x0c])
///   原版前置守卫：*(int*)(req + 0xc) < 0 → 直接 result=0，不打 SQL。
///   辅助函数还会取 MONEY 列写进 local_res18，但分发体从不把它写进帧（20 字节里没这个位置），
///   故本实现同样丢弃该列。
/// </summary>
internal sealed class CSiegeModifyMoneyHandler : CSiegeWriteHandlerBase
{
    public CSiegeModifyMoneyHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
        : base(log, db, options) { }

    protected override byte SubCode => 0x18;
    protected override int FrameSize => 0x14;
    protected override int MinRequestSize => 0x10;
    protected override string ProcName => "WZ_CS_ModifyMoney";

    protected override object[] BuildArguments(byte[] req) => new object[]
    {
        (int)ReadU16(req, 10),  // @iMapSvrGroup
        ReadI32(req, 0x0C),     // @iMoney
    };

    protected override bool TryAccept(byte[] req, out string reason)
    {
        if (ReadI32(req, 0x0C) < 0)
        {
            reason = "req[0x0c] < 0（原版 (*(int*)(param_1 + 0xc) < 0) → 直接 result=0）";
            return false;
        }

        reason = string.Empty;
        return true;
    }
}

/// <summary>0x80/0x0F 广播用的发送委托（由 DataServerHost 注入，遍历已注册的 GS 连接）。</summary>
internal delegate Task CSiegeBroadcastDelegate(byte[] frame, byte head, byte sub, CancellationToken cancellationToken);

/// <summary>
/// 0x80/0x0F 城堡主人信息广播 — 反编译 FUN_1400259f0 (L25760)。
///   回包 0x8c=140B，帧头常量 0x80000f：**整段原样回显** req[10..0x8b]（130 字节）到帧 [10..0x8b]。
///   然后遍历 20 个服务器槽位广播给所有在线 GS（首个接收者之后复用帧内长度字段）。
///   本 case 无 SQL、不回单连接，是纯中继。
///   ⚠️ 原版循环条件含一个槽位字段过滤 (&DAT_142e71c08)[slot*0x1e] &lt; 0x14
///      （与 case 0x17 的 &lt;= 0x13 是同一字段）。该字段在本 case 的反编译里没有可辨识来源，
///      ServerCode 也对不上（正常 GS = 20 会被排除），故**不臆造过滤**：本实现广播给所有已注册的
///      GS 连接，并把收发计数写日志，待实况抓包后按原版补上过滤条件。
/// </summary>
internal sealed class CSiegeBroadcastHandler : IDataHandler
{
    private const int FrameSize = 0x8C;

    private readonly ServerLog _log;
    private readonly DataServerOptions _options;
    private readonly CSiegeBroadcastDelegate _broadcast;

    public CSiegeBroadcastHandler(ServerLog log, DataServerOptions options, CSiegeBroadcastDelegate broadcast)
    {
        _log = log;
        _options = options;
        _broadcast = broadcast;
    }

    public byte Head => 0x80;
    public byte? SubHead => 0x0F;
    public string Name => "CSiegeBroadcast(0x80/0x0F)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        if (req.Length < FrameSize)
        {
            _log.Warn($"[{Name}] request too short ({req.Length} < {FrameSize})");
            return;
        }

        byte[] frame = new byte[FrameSize];
        Array.Copy(req, 10, frame, 10, FrameSize - 10);   // 帧头由 SendFrameAsDevsAsync 统一重写
        await _broadcast(frame, 0x80, 0x0F, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] relayed {FrameSize}B payload from conn={connection.Id}");
    }
}
