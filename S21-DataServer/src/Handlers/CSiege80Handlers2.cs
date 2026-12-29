using System.Buffers.Binary;
using System.Data;
using System.Text;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// 0x80 攻城战族第二批（2026-09-12 实装）：9 个 SQL 业务 + 2 个广播。
///
/// 全部证据来自：
///   · 分发器 case 体：ida_pseudo/ds_pseudo/shard_000.json → "0x1400296e0"（Ghidra 未反出）
///   · case 函数本体：IDA 0x140024BA0/4E50/25120/251A0/254B0/25710/257A0/25B80/25C10
///   · SQL 辅助函数：FUN_140017A80/17D10/17FA0/18510/18700/189D0/18BA0/18F90/191C0
///
/// 族内 result 语义（IDA 比 Ghidra 精确，Ghidra 把条件赋值渲染成了常数）：
///      v = 结果槽; if (辅助函数返回非0) v = 0; 结果槽 = v;
///   即「辅助成功 → 取 QueryResult；失败/无行 → 0」，与本基类 ResolveResult 默认实现一致。
///   两个例外：0x06 = 辅助成功即 1；0x00 = 辅助成功即 1（上一批已实装）。
/// </summary>
internal static class CSiegeName
{
    /// <summary>
    /// 取 req[16..23] 的 8 字节行会名。原版 case 体把它搬进 9 字节缓冲并把第 9 字节清零
    /// （如 sub_1400254B0 的 v7=0 / sub_140025C10 的 v8=0 / sub_140025B80 的 v7=0），
    /// 故按 C 串（首个 0 截断）解析。
    /// </summary>
    public static string Read(byte[] req)
    {
        if (req.Length < 0x18)
        {
            return string.Empty;
        }

        int end = 0x10;
        while (end < 0x18 && req[end] != 0)
        {
            end++;
        }

        GbkInit.Ensure();
        return Encoding.GetEncoding("GBK").GetString(req, 0x10, end - 0x10);
    }

    /// <summary>原版把 9 字节名字缓冲整段写回帧（如 0x0A 的 *(u64*)(param_4+0x18) = *param_3）。</summary>
    public static void WriteFrame(byte[] req, byte[] resp, int offset)
    {
        for (int i = 0; i < 8 && 0x10 + i < req.Length; i++)
        {
            resp[offset + i] = req[0x10 + i];
        }
    }
}

/// <summary>0x80/0x01 GetOwnerGuildMaster — IDA 0x140024BA0 + 辅助 FUN_140017A80。</summary>
internal sealed class CSiegeOwnerGuildMasterHandler : CSiegeWriteHandlerBase
{
    private string _ownerGuild = string.Empty;
    private string _ownerGuildMaster = string.Empty;

    public CSiegeOwnerGuildMasterHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
        : base(log, db, options) { }

    protected override byte SubCode => 0x01;
    protected override int FrameSize => 0x2C;
    protected override int MinRequestSize => 0x10;
    protected override string ProcName => "WZ_CS_GetOwnerGuildMaster";

    protected override object[] BuildArguments(byte[] req) => new object[] { (int)ReadU16(req, 10) };

    protected override void FillEcho(byte[] req, byte[] resp) =>
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(20, 4), ReadI32(req, 0x0C));

    protected override void OnRow(IDataRecord reader)
    {
        _ownerGuild = ReadText(reader, "OwnerGuild");
        _ownerGuildMaster = ReadText(reader, "OwnerGuildMaster");
    }

    protected override void FillFromRow(byte[] resp)
    {
        // 原版: SQLGetData(&buf, 0x10, .., 0xf) 取 15 字节，再 *(u64*)(frame+0x18) / *(u32*)(frame+0x20)
        //       / *(u32*)(frame+0x24) / *(short*)(frame+0x28) —— 即 OwnerGuild 8B + OwnerGuildMaster 前 10B
        //   这三段都在 SQLFetch 成功分支内（sub_140017A80 的 else）；无行/执行失败整块不写，
        //   否则单例字段会把上一次请求的行会名带进本帧。
        if (!LastSqlOk || !LastRowPresent) return;
        WriteFixed(resp, 24, _ownerGuild, 8);
        WriteFixed(resp, 32, _ownerGuildMaster, 10);
    }

    private static void WriteFixed(byte[] resp, int offset, string value, int count)
    {
        GbkInit.Ensure();
        byte[] raw = Encoding.GetEncoding("GBK").GetBytes(value ?? string.Empty);
        Array.Copy(raw, 0, resp, offset, Math.Min(count, raw.Length));
    }

    internal static string ReadText(IDataRecord reader, string column)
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

    /// <summary>
    /// 取整数列。**列不存在 → fallback；列存在但 NULL → 0**（原版把空串喂 atoi/func 得 0）。
    /// 2026-09-12 修正：原先两者都返回 fallback，实测 WZ_GetResetInfo 的全 NULL 行暴露了这个偏差。
    /// </summary>
    internal static int ReadInt(IDataRecord reader, string column, int fallback = 0)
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

    /// <summary>
    /// 取 64 位整数列，语义同 <see cref="ReadInt"/>；★ 但 `money`/`decimal` 列一律**向零截断**。
    /// 这一支读的正是 <c>MuCastle_DATA.MONEY</c>（schema 型 = money），一手伪码
    /// <c>sub_140018510</c> 对它的取法是 <c>atoi64(文本绑定)</c> ⇒ 在十进制点处截断；
    /// 而 <c>Convert.ToInt64(123456.78m)</c> 给 123457（.NET 对 decimal 走四舍五入）⇒ 帧上逐位可见。
    /// 与 2026-11-01 A/B <c>80-00-row</c> 判出并修掉的那处同类（当时只改了 <c>0x80/00</c> 与 <c>0x81</c>，
    /// 本文件 <c>0x80/04</c> 税率信息与 <c>0x80/08</c> ModifyMoney 两条腿漏在外面）。
    /// </summary>
    internal static long ReadInt64(IDataRecord reader, string column, long fallback = 0)
    {
        try
        {
            int ordinal = reader.GetOrdinal(column);
            return reader.IsDBNull(ordinal) ? 0L
                : CSiegeWriteHandlerBase.TruncateToInteger(reader[ordinal], 0L);
        }
        catch (IndexOutOfRangeException)
        {
            return fallback;
        }
    }
}

/// <summary>0x80/0x04 ReqNpcRepair — IDA 0x140024E50 + 辅助 FUN_140017D10。
///   SQL: EXEC WZ_CS_ReqNpcRepair (MapSvrGroup, req[16], req[20])
///   回包 [20..23]=req[12] [24..27]=req[16] [28..31]=req[20] [32..35]=NPC_MAXHP
///        [36..39]=NPC_HP [40..43]=req[24]
/// </summary>
internal sealed class CSiegeNpcRepairHandler : CSiegeWriteHandlerBase
{
    private int _npcMaxHp;
    private int _npcHp;

    public CSiegeNpcRepairHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
        : base(log, db, options) { }

    protected override byte SubCode => 0x04;
    protected override int FrameSize => 0x2C;
    protected override int MinRequestSize => 0x1C;
    protected override string ProcName => "WZ_CS_ReqNpcRepair";

    protected override object[] BuildArguments(byte[] req) => new object[]
    {
        (int)ReadU16(req, 10),
        ReadI32(req, 0x10),
        ReadI32(req, 0x14),
    };

    protected override void FillEcho(byte[] req, byte[] resp)
    {
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(20, 4), ReadI32(req, 0x0C));
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(24, 4), ReadI32(req, 0x10));
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(28, 4), ReadI32(req, 0x14));
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(40, 4), ReadI32(req, 0x18));
    }

    protected override void OnRow(IDataRecord reader)
    {
        _npcMaxHp = CSiegeOwnerGuildMasterHandler.ReadInt(reader, "NPC_MAXHP", -1);
        _npcHp = CSiegeOwnerGuildMasterHandler.ReadInt(reader, "NPC_HP", -1);
    }

    protected override void FillFromRow(byte[] resp)
    {
        // sub_140017D10: NPC_HP/NPC_MAXHP 的写点都在 SQLFetch 成功分支；无行走 LABEL_26 return 1，
        // 帧 [32..39] 保持 0，不得带出上一请求的 HP 残留。
        if (!LastSqlOk || !LastRowPresent) return;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(32, 4), _npcMaxHp);
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(36, 4), _npcHp);
    }
}

/// <summary>0x80/0x06 GetCastleTaxInfo — IDA 0x140025120 + 辅助 FUN_140017FA0。
///   SQL: EXEC WZ_CS_GetCastleTaxInfo (MapSvrGroup)
///   回包 [20..23]=req[12] [24..31]=MONEY(i64) [32..35]=TAX_RATE_CHAOS
///        [36..39]=TAX_RATE_STORE [40..43]=TAX_HUNT_ZONE
///   result 特殊：v8 = (辅助返回 == 0) → 成功即 1
/// </summary>
internal sealed class CSiegeCastleTaxInfoHandler : CSiegeWriteHandlerBase
{
    private long _money;
    private int _taxChaos, _taxStore, _taxHunt;

    public CSiegeCastleTaxInfoHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
        : base(log, db, options) { }

    protected override byte SubCode => 0x06;
    protected override int FrameSize => 0x30;
    protected override int MinRequestSize => 0x10;
    protected override string ProcName => "WZ_CS_GetCastleTaxInfo";

    protected override object[] BuildArguments(byte[] req) => new object[] { (int)ReadU16(req, 10) };

    protected override int ResolveResult(bool opened, bool rowPresent, bool columnPresent, int columnValue) =>
        opened && rowPresent ? 1 : 0;

    protected override void FillEcho(byte[] req, byte[] resp) =>
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(20, 4), ReadI32(req, 0x0C));

    protected override void OnRow(IDataRecord reader)
    {
        _money = CSiegeOwnerGuildMasterHandler.ReadInt64(reader, "MONEY", -1L);
        _taxChaos = CSiegeOwnerGuildMasterHandler.ReadInt(reader, "TAX_RATE_CHAOS", -1);
        _taxStore = CSiegeOwnerGuildMasterHandler.ReadInt(reader, "TAX_RATE_STORE", -1);
        _taxHunt = CSiegeOwnerGuildMasterHandler.ReadInt(reader, "TAX_HUNT_ZONE", -1);
    }

    protected override void FillFromRow(byte[] resp)
    {
        // sub_140017FA0: MONEY/TAX_* 的写点都在 SQLFetch 成功分支；无行/失败走 LABEL_32 return 1，
        // 帧 [24..43] 保持 0，不得带出上一请求的资金与税率残留。
        if (!LastSqlOk || !LastRowPresent) return;
        BinaryPrimitives.WriteInt64LittleEndian(resp.AsSpan(24, 8), _money);
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(32, 4), _taxChaos);
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(36, 4), _taxStore);
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(40, 4), _taxHunt);
    }
}

/// <summary>0x80/0x08 ModifyMoney（另一入口）— IDA 0x1400251A0 + 辅助 FUN_140018510。
///   与 0x18 同样调 WZ_CS_ModifyMoney，但参数取自 req[16] 且回包更长（40B）。
///   回包 [20..23]=req[12] [24..27]=req[16] [32..39]=MONEY(i64)
/// </summary>
internal sealed class CSiegeModifyMoney2Handler : CSiegeWriteHandlerBase
{
    private long _money;

    public CSiegeModifyMoney2Handler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
        : base(log, db, options) { }

    protected override byte SubCode => 0x08;
    protected override int FrameSize => 0x28;
    protected override int MinRequestSize => 0x14;
    protected override string ProcName => "WZ_CS_ModifyMoney";

    protected override object[] BuildArguments(byte[] req) => new object[]
    {
        (int)ReadU16(req, 10),
        ReadI32(req, 0x10),
    };

    protected override void FillEcho(byte[] req, byte[] resp)
    {
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(20, 4), ReadI32(req, 0x0C));
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(24, 4), ReadI32(req, 0x10));
    }

    protected override void OnRow(IDataRecord reader) =>
        _money = CSiegeOwnerGuildMasterHandler.ReadInt64(reader, "MONEY", -1L);

    protected override void FillFromRow(byte[] resp)
    {
        // 原版辅助只在 SQLFetch 取到行后写 [32..39]；无行/失败保持 0，不得带出上一请求的残留。
        if (!LastSqlOk || !LastRowPresent) return;
        BinaryPrimitives.WriteInt64LittleEndian(resp.AsSpan(32, 8), _money);
    }
}

/// <summary>0x80/0x0A GetGuildMarkRegInfo — IDA 0x1400254B0 + 辅助 FUN_140018700（全文 119 行已读）。
///   SQL: EXEC WZ_CS_GetGuildMarkRegInfo (MapSvrGroup, name=req[16..23])
///   回包 0x28=40B: [12]=result [16..17]=MapSvrGroup [20..23]=req[12]
///                  [24..31]=行会名（**无行也写**） [32..35]=REG_MARKS [36]=IS_GIVEUP [37]=SEQ_NUM
///   名字合法性与分支见 ResolveResult/FillFromRow 的注释。
///   原版前置名字门：FUN_140018700 L17471 命中黑名单即 return 1（不触库，result=0）。
/// </summary>
internal sealed class CSiegeGuildMarkRegInfoHandler : CSiegeWriteHandlerBase
{
    private int _regMarks, _isGiveUp, _seqNum;

    public CSiegeGuildMarkRegInfoHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
        : base(log, db, options) { }

    protected override byte SubCode => 0x0A;
    protected override int FrameSize => 0x28;
    protected override int MinRequestSize => 0x18;
    protected override string ProcName => "WZ_CS_GetGuildMarkRegInfo";
    // 回包布局（对 55960 实测）: [12]=result [16..17]=MapSvrGroup(回显) [20..23]=req[0x0c]
    //   有行时: [24..31]=行会名 [32..35]=REG_MARKS [36]=IS_GIVEUP [37]=SEQ_NUM

    protected override object[] BuildArguments(byte[] req) => new object[]
    {
        (int)ReadU16(req, 10),
        CSiegeName.Read(req),
    };

    protected override bool TryAccept(byte[] req, out string reason) =>
        TryAcceptSiegeGuildName(req, "FUN_140018700", out reason);

    protected override void FillEcho(byte[] req, byte[] resp) =>
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(20, 4), ReadI32(req, 0x0C));

    /// <summary>
    /// result 语义（IDA 0x140018700 原文 + 对运行中原版 55960 实测）：
    ///   名字非法 / SQL 执行失败 / fetch 出错 → 辅助函数 return 1 → **0**
    ///   SQL 成功但无行                      → *a5 = 2 → **2**
    ///   SQL 成功有行                        → *a5 = 1（硬编码，**不读 QueryResult**）→ **1**
    /// </summary>
    protected override int ResolveResult(bool opened, bool rowPresent, bool columnPresent, int columnValue) =>
        !opened ? 0 : rowPresent ? 1 : 2;

    protected override void OnRow(IDataRecord reader)
    {
        _regMarks = CSiegeOwnerGuildMasterHandler.ReadInt(reader, "REG_MARKS", -1);
        _isGiveUp = CSiegeOwnerGuildMasterHandler.ReadInt(reader, "IS_GIVEUP", 0);
        _seqNum = CSiegeOwnerGuildMasterHandler.ReadInt(reader, "SEQ_NUM", -1);
    }

    protected override void FillFromRow(byte[] resp)
    {
        if (!LastSqlOk)
        {
            return;   // 原版在写名字之前就已经 return 1，整块不碰
        }

        // *((_QWORD *)p_n56 + 3) = *(_QWORD *)a3 —— 在 n100==100 判定**之前**，所以无行也写
        CSiegeName.WriteFrame(LastRequest, resp, 24);

        if (!LastRowPresent)
        {
            return;   // 无行分支只把 [32..35] 清零（帧本就是 0）
        }

        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(32, 4), _regMarks);
        resp[36] = (byte)(_isGiveUp > 0 ? 1 : 0);
        resp[37] = (byte)_seqNum;
    }
}

/// <summary>0x80/0x0C ModifyCastleOwnerInfo — IDA 0x140025710 + 辅助 FUN_1400189D0。
///   SQL: EXEC WZ_CS_ModifyCastleOwnerInfo (MapSvrGroup, req[12], name=req[16..23])
///   回包 [20..23]=req[12] [24..31]=name
///   原版前置名字门：FUN_1400189d0 L17591（名字先搬 8B 到 9B 缓冲、第 9 字节写 0）命中即 return 1。
/// </summary>
internal sealed class CSiegeModifyOwnerHandler : CSiegeWriteHandlerBase
{
    public CSiegeModifyOwnerHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
        : base(log, db, options) { }

    protected override byte SubCode => 0x0C;
    protected override int FrameSize => 0x20;
    protected override int MinRequestSize => 0x18;
    protected override string ProcName => "WZ_CS_ModifyCastleOwnerInfo";

    protected override object[] BuildArguments(byte[] req) => new object[]
    {
        (int)ReadU16(req, 10),
        ReadI32(req, 0x0C),
        CSiegeName.Read(req),
    };

    protected override bool TryAccept(byte[] req, out string reason) =>
        TryAcceptSiegeGuildName(req, "FUN_1400189d0", out reason);

    protected override void FillEcho(byte[] req, byte[] resp)
    {
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(20, 4), ReadI32(req, 0x0C));
        CSiegeName.WriteFrame(req, resp, 24);
    }
}

/// <summary>0x80/0x0D ReqRegAttackGuild — IDA 0x1400257A0 + 辅助 FUN_140018BA0。
///   SQL: EXEC WZ_CS_ReqRegAttackGuild (MapSvrGroup, name=req[16..23])
///   回包 [20..23]=req[12]
///   原版前置名字门：FUN_140018ba0 L17670 命中即 return 1（不触库）；名字源同为 req+0x10 的 9B 缓冲。
/// </summary>
internal sealed class CSiegeRegAttackGuildHandler : CSiegeWriteHandlerBase
{
    public CSiegeRegAttackGuildHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
        : base(log, db, options) { }

    protected override byte SubCode => 0x0D;
    protected override int FrameSize => 0x20;
    protected override int MinRequestSize => 0x14;
    protected override string ProcName => "WZ_CS_ReqRegAttackGuild";

    protected override object[] BuildArguments(byte[] req) => new object[]
    {
        (int)ReadU16(req, 10),
        CSiegeName.Read(req),
    };

    protected override bool TryAccept(byte[] req, out string reason) =>
        TryAcceptSiegeGuildName(req, "FUN_140018ba0", out reason);

    protected override void FillEcho(byte[] req, byte[] resp) =>
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(20, 4), ReadI32(req, 0x0C));
}

/// <summary>0x80/0x11 ModifyGuildMarkReset — IDA 0x140025B80 + 辅助 FUN_140018F90。
///   SQL: EXEC WZ_CS_ModifyGuildMarkReset (MapSvrGroup, name=req[16..23])
///   回包 [24..31]=name [32..35]=DEL_MARKS
///   原版前置名字门：FUN_140018f90 L17847 命中即 return 1（不触库）。
/// </summary>
internal sealed class CSiegeGuildMarkResetHandler : CSiegeWriteHandlerBase
{
    private int _delMarks;

    public CSiegeGuildMarkResetHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
        : base(log, db, options) { }

    protected override byte SubCode => 0x11;
    protected override int FrameSize => 0x24;
    protected override int MinRequestSize => 0x18;
    protected override string ProcName => "WZ_CS_ModifyGuildMarkReset";

    protected override object[] BuildArguments(byte[] req) => new object[]
    {
        (int)ReadU16(req, 10),
        CSiegeName.Read(req),
    };

    protected override bool TryAccept(byte[] req, out string reason) =>
        TryAcceptSiegeGuildName(req, "FUN_140018f90", out reason);

    protected override void FillEcho(byte[] req, byte[] resp) => CSiegeName.WriteFrame(req, resp, 24);

    protected override void OnRow(IDataRecord reader) =>
        _delMarks = CSiegeOwnerGuildMasterHandler.ReadInt(reader, "DEL_MARKS", -1);

    protected override void FillFromRow(byte[] resp)
    {
        if (!LastSqlOk || !LastRowPresent) return;   // 取到行才写 DEL_MARKS，避免跨请求残留
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(32, 4), _delMarks);
    }
}

/// <summary>0x80/0x12 ModifyGuildGiveUp — IDA 0x140025C10 + 辅助 sub_1400191C0（91 行已读）。
///   SQL: EXEC WZ_CS_ModifyGuildGiveUp %d, '%s', %d = (MapSvrGroup, name=req[16..23], req[24])
///   回包 0x28=40B：[12..15]=result  [16..17]=MapSvrGroup  [20..23]=req[12]
///                  [24..31]=行会名    [32..35]=req[24]       [36..39]=DEL_MARKS
///   辅助在 SQLFetch 的无行/出错早退**之后**才写名字与 [32..35]/[36..39]，所以这几块都是**取到行才写**。
///   2026-09-12 修正：原实现只写了 [20..23]，漏了名字与 [32..35]（落库一致但回包不同）。
///   2026-10-24 修 F1 P2-1：补第三段 [36..39]=DEL_MARKS（sub_1400191C0 L17979
///   `*(undefined4 *)(param_5 + 0x24) = uVar7;`，缺列 → -1；与 [24..31]/[32..35] 同一取行分支）。
///   原版前置名字门：sub_1400191c0 / FUN_1400191c0 L17938 命中即 return 1（不触库）。
/// </summary>
internal sealed class CSiegeGuildGiveUpHandler : CSiegeWriteHandlerBase
{
    private int _delMarks = -1;

    public CSiegeGuildGiveUpHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
        : base(log, db, options) { }

    protected override byte SubCode => 0x12;
    protected override int FrameSize => 0x28;
    protected override int MinRequestSize => 0x1C;
    protected override string ProcName => "WZ_CS_ModifyGuildGiveUp";

    protected override object[] BuildArguments(byte[] req) => new object[]
    {
        (int)ReadU16(req, 10),
        CSiegeName.Read(req),
        ReadI32(req, 0x18),
    };

    protected override bool TryAccept(byte[] req, out string reason) =>
        TryAcceptSiegeGuildName(req, "FUN_1400191c0", out reason);

    protected override void FillEcho(byte[] req, byte[] resp) =>
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(20, 4), ReadI32(req, 0x0C));

    protected override void OnRow(IDataRecord reader) =>
        _delMarks = CSiegeOwnerGuildMasterHandler.ReadInt(reader, "DEL_MARKS", -1);

    protected override void FillFromRow(byte[] resp)
    {
        // 辅助 sub_1400191C0（仅在取到行时执行）三段写点：
        //   *((_QWORD *)p_n56 + 3) = *(_QWORD *)a3;   ← 帧[24..31] = 行会名
        //   *((_DWORD *)p_n56 + 8) = a4;              ← 帧[32..35] = req[24]
        //   *((_DWORD *)p_n56 + 9) = DEL_MARKS;       ← 帧[36..39] = DEL_MARKS 列（缺列 -1）
        if (LastSqlOk && LastRowPresent && LastRequest.Length >= 0x1C)
        {
            Array.Copy(LastRequest, 0x10, resp, 24, 8);
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(32, 4), ReadI32(LastRequest, 0x18));
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(36, 4), _delMarks);
        }
    }
}

/// <summary>0x80/0x17 36B 广播 — 分发器内联（IDA case 0x80 / case 0x17，L4097-4118）。
///   帧 0x24=36B：把 req[10..35]（26 字节）整段搬进帧 [10..35]，然后广播。
///   ⚠ 同 0x0F：原版槽位过滤字段不可辨识，本实现广播给所有已注册 GS。
/// </summary>
internal sealed class CSiegeBroadcast17Handler : IDataHandler
{
    private const int FrameSize = 0x24;

    private readonly ServerLog _log;
    private readonly DataServerOptions _options;
    private readonly CSiegeBroadcastDelegate _broadcast;

    public CSiegeBroadcast17Handler(ServerLog log, DataServerOptions options, CSiegeBroadcastDelegate broadcast)
    {
        _log = log;
        _options = options;
        _broadcast = broadcast;
    }

    public byte Head => 0x80;
    public byte? SubHead => 0x17;
    public string Name => "CSiegeBroadcast(0x80/0x17)";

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
        Array.Copy(req, 10, frame, 10, FrameSize - 10);
        await _broadcast(frame, 0x80, 0x17, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] relayed {FrameSize}B payload from conn={connection.Id}");
    }
}

/// <summary>0x80/0x1C 变长多播 — 分发器内联（IDA case 0x80 / case 0x1C，L4132-4177）。
///   原版：
///     len = *(u32*)(req+16);  if (len >= 2048) { 报 overflow; 放弃; }
///     frame[0]=0x38; *(u32*)(frame+1) = len+20; frame[5]=0xF9; *(u32*)(frame+6)=0x80001C;
///     *(u16*)(frame+10)=req[10..11]; *(u32*)(frame+12)=req[12..15]; *(u32*)(frame+16)=len;
///     memcpy(frame+20, req+20, len);
///   帧长 = 20 + len（len==0 时就是 20）。
///   发送（L4163-4173）：遍历 20 槽，仅向「槽记录分组字段 == req[10..11]（MapSvrGroup）」的 GS 发，
///   无匹配一台都不发。2026-10-24 修 F1 P1-1：主侧原先 BroadcastDevsFrameAsync 全广播 → 改调
///   BroadcastDevsFrameToGroupAsync 定向组播。分组值按注册帧 Extra 字段承接（原版槽记录 +0x3C 落位
///   不可静态辨识，主控已申报）。
/// </summary>
internal delegate Task<int> GroupMulticastDelegate(byte[] frame, byte head, byte sub, ushort group, CancellationToken ct);

internal sealed class CSiegeMulticastHandler : IDataHandler
{
    private const int MaxArg = 2048;

    private readonly ServerLog _log;
    private readonly DataServerOptions _options;
    private readonly GroupMulticastDelegate _broadcastToGroup;

    /// <summary>
    /// 0x1C 是本类唯一分支且原版只做组播，故仅保留 <paramref name="broadcastToGroup"/>；
    /// <paramref name="broadcast"/> 形参仅为对齐 DataServerHost 注册行签名（两委托实参）保留不落字段。
    /// </summary>
    public CSiegeMulticastHandler(ServerLog log, DataServerOptions options, CSiegeBroadcastDelegate broadcast, GroupMulticastDelegate broadcastToGroup)
    {
        _log = log;
        _options = options;
        _broadcastToGroup = broadcastToGroup;
    }

    public byte Head => 0x80;
    public byte? SubHead => 0x1C;
    public string Name => "CSiegeMulticast(0x80/0x1C)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        if (req.Length < 20)
        {
            _log.Warn($"[{Name}] request too short ({req.Length} < 20)");
            return;
        }

        int argLen = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(16, 4));
        if ((uint)argLen >= MaxArg)   // 原版按 u32 比较：负数视为超大长度，同样 overflow 放弃
        {
            // 原版: sub_140066D20(1, "[GS_GDReqMapSvrMsgMultiCastIndex] CompleteArg length overflow " ...) → 放弃广播
            _log.Warn($"[{Name}] CompleteArg length overflow [Index:{BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(12, 4))}][max:{MaxArg}/len:{argLen}]");
            return;
        }

        int total = 20 + argLen;
        if (req.Length < total)
        {
            _log.Warn($"[{Name}] payload short: have {req.Length}, need {total}");
            return;
        }

        byte[] frame = new byte[total];
        Array.Copy(req, 10, frame, 10, 10);          // MapSvrGroup + req[12..15]
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(16, 4), argLen);
        if (argLen > 0)
        {
            Array.Copy(req, 20, frame, 20, argLen);
        }

        // 原版 L4169：HIWORD(槽记录+7) == req[10..11] 才发 —— 组值取请求方 MapSvrGroup(u16 LE)
        ushort group = (ushort)(req[10] | (req[11] << 8));
        await _broadcastToGroup(frame, 0x80, 0x1C, group, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] relayed {total}B (argLen={argLen}) to MapSvrGroup={group} from conn={connection.Id}");
    }
}
