using System.Buffers.Binary;
using System.Data.Odbc;
using System.Data.Common;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// <c>0x07</c> CItemSerial（原版 <c>sub_1400296E0</c> 的 <c>case 7</c>）。
///
/// <para><b>本轮（2026-10-19）补的是它前半段</b>：原版在分配 serial 之前先过
/// <c>ItemDropLimit</c> 闸门 <c>sub_1400506C0</c>——命中限流规则且已达上限时
/// **不分配 serial**，回 80B 帧 <c>[78]=1</c> + <c>[40..41]=Index</c>。
/// 旧实现整段缺失 ⇒ 掉率限制器在重写版里从未生效（DB 里 <c>ItemDropLimit</c> 一行都不会有）。</para>
///
/// <code>
/// 请求（≥75B）：DropType=req[74] · Index=u16@36 · Level=req[38]
///              IsLuck=req[41] · IsSkill=req[40] · IsSetItem=req[46] · IsExeItem=req[43] · Socket=req[49..53]
/// 闸门命中 ⇒ [78]=1 · [40..41]=Index（其余保持 0）· 不发 serial
/// 未命中   ⇒ EXEC WZ_GetItemSerial（★ 只有**真取到号**才分配；宠物类 6660/6661/10487..10490/10496
///            在**取到号的那一支**里再 INSERT T_PetItem_Info）
///            [32..35]=req+32 · [36..39]=serial · [40..47]=req+36 · [48..51]=req+44 · [52]=req+48
///            [53..56]=req+49 · [57..58]=req+53 · [60..63]=req+56 · [64..67]=req+60 · [68..69]=req+64
///            [70]=req+66 · [72..75]=req+68 · [76..77]=req+72 · [78]=0
/// 回显：[10..11]=word@10 · [12..22]=qword@12+dword@19 · [24..31]=qword@24
/// </code>
/// ★ 旧实现的两处偏差一并订正：① <c>[78]</c> 从不写（拦截态无法表达）；
/// ② 把会话 AccountIndex 塞进 <c>[24..31]</c>，而原版这里是**请求回显**。
/// ★ 2026-10-23 第三处订正（审计 12 §一 A2）：取号**无行/NULL** 时旧实现把 0 当有效号
/// 并用它落 <c>T_PetItem_Info</c> 行；原版整段位于「EXEC 成功且 SQLFetch != 100」支内，
/// 取不到号时 <c>*param_3</c> 根本不写、宠物补行整段跳过 ⇒ 见 <see cref="ShouldCreatePetRow"/>。
/// </summary>
internal sealed class CItemSerialHandler : IDataHandler
{
    internal const int FrameSize = 80;

    private static readonly int[] PetSerialTypes = { 6660, 6661, 10487, 10488, 10489, 10490, 10496 };

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;
    private readonly ItemDropLimitTable _dropLimit;

    public CItemSerialHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options, ItemDropLimitTable dropLimit)
    {
        _log = log;
        _db = db;
        _options = options;
        _dropLimit = dropLimit;
    }

    public byte Head => 0x07;
    public byte? SubHead => null;
    public string Name => "CItemSerial(0x07)";

    /// <summary>原版 case 7 的输入向量（顺序照抄调用点，不是 XML 的字段顺序）。</summary>
    internal static (int DropType, int Index, int Level, bool IsLuck, bool IsSkill, bool IsSetItem, bool IsExeItem, byte[] Socket)
        ParseRequest(byte[] req)
    {
        var socket = new byte[5];
        for (int i = 0; i < 5 && 49 + i < req.Length; i++)
        {
            socket[i] = req[49 + i];
        }
        return (req[74],
                BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(36, 2)),
                req[38],
                req[41] != 0,
                req[40] != 0,
                req[46] != 0,
                req[43] != 0,
                socket);
    }

    /// <summary>
    /// 宠物类物品判据（原版 <c>sub_140022D60</c> 的 <c>n10496</c> 分支）：
    /// 入参是 **ItemIndex（u16@36）**，不是信封回显 req+19。
    /// </summary>
    internal static bool IsPetSerialType(int index) => Array.IndexOf(PetSerialTypes, index) >= 0;

    /// <summary>
    /// 序列号分配失败（DB 异常）时的处置决策（审计 P3-5 选项 b）：
    /// 回拦截帧 <c>[78]=1</c>，让 GS 不建物品 —— 优于原版「DB 失败回 serial=0」的静默脏物品。
    /// 无行/零号另由 ItemSerialLegacyZeroReply 控制；默认也回既有失败封套。
    /// </summary>
    internal static bool ShouldBlockOnDbFailure(Exception? failure) => failure is not null;

    /// <summary>
    /// 取号结果判定（原版 <c>FUN_140022d60</c> 的 <c>cVar2 != '\0' &amp;&amp; SQLFetch != 100</c> 门，
    /// <c>reverse-artifacts/analysis_outputs/ds_all_functions.c:23990-24021</c>）：
    /// 只有 EXEC 成功**且取到行**才算拿到号 —— <c>*param_3 = (longlong)iVar4</c> 就在该 <c>if</c> 体内（<c>:24005</c>）。
    /// 失败 / 无行（我方 <c>ExecuteScalar</c> 的 null 或 DBNull）⇒ 返回 false，且 <c>serial</c> 保持 0，
    /// 与原版「不写 param_3 ⇒ 调用点预置的 n10 仍是 0」同形。
    /// ★ 注意 <c>Convert.ToInt64</c> 本身抛异常时不进这一支，走 <see cref="ShouldBlockOnDbFailure"/> 的 DB 异常支。
    /// </summary>
    internal static bool TryTakeSerial(object? scalar, out long serial)
    {
        serial = 0;
        if (scalar is null or DBNull)
        {
            return false;
        }
        serial = Convert.ToInt64(scalar);
        return true;
    }

    /// <summary>
    /// 是否补 <c>T_PetItem_Info</c> 行（审计 12 §一 A2 修法）。
    /// 真值 <c>ds_all_functions.c:24008-24019</c>：<c>SELECT ItemSerial FROM T_PetItem_Info …</c>（<c>:24011</c>）与
    /// <c>INSERT INTO T_PetItem_Info (ItemSerial,Pet_Level,Pet_Exp) VALUES (%I64d,1,0)</c>（<c>:24018</c>）
    /// 整段包在「EXEC WZ_GetItemSerial 成功且 SQLFetch != 100」的 <c>if</c> 里
    /// ⇒ **没取到号就没有宠物行**，0 号绝不会被原版写进 <c>ItemSerial</c>。
    /// <para>为什么这一条要紧：<c>ItemSerial</c> 是全库唯一键，
    /// <c>SqlTemplateHandler</c> 的 MuunPeriodDelete/WingCoreDelete 与
    /// <c>CBattleCoreE7Handler:126</c> 都按 <c>WHERE ItemSerial=?</c> 删行，
    /// <c>DuplicateItemGuard</c> 也按 Serial 全容器查重 ⇒ 多件物品共享 0 号时
    /// 一次删除连带销毁多件、查重把不同物品判成同一件。</para>
    /// <para>登记的第二处原版细节（本轮不扩范围）：原版的 INSERT 还包在
    /// <c>SELECT ItemSerial … WHERE ItemSerial=*param_3</c> 的「失败或无行」支里
    /// （<c>:24011-24019</c>），即**先查重再补行**；我方因为号来自 <c>WZ_GetItemSerial</c>
    /// 全局唯一 SP，直接补行等价，差异登记于此。</para>
    /// </summary>
    internal static bool ShouldCreatePetRow(int index, bool serialTaken) => serialTaken && IsPetSerialType(index);

    /// <summary>80B 回帧。纯函数，供台架逐字节钉住（含拦截态与正常态两支）。</summary>
    internal static byte[] BuildFrame(byte[] req, long serial, bool blocked)
    {
        var frame = new byte[FrameSize];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), FrameSize);
        frame[5] = 0xF9;
        frame[6] = 0x00;
        frame[8] = 0x07;

        CopyEcho(req, frame, 10, 12);   // word@10
        CopyEcho(req, frame, 12, 23);   // qword@12 + dword@19
        CopyEcho(req, frame, 24, 32);   // qword@24（★ 请求回显，不是会话 AccountIndex）

        if (blocked)
        {
            frame[40] = req.Length > 36 ? req[36] : (byte)0;
            frame[41] = req.Length > 37 ? req[37] : (byte)0;
            frame[78] = 1;
            return frame;
        }

        CopyEcho(req, frame, 32, 36);                                   // [32..35] ← req+32
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(36, 4), unchecked((int)serial));
        // ★ 自 [40] 起原版整体比请求**偏移 −4**（帧 [40..47] ← req+36），不能按同址回显。
        CopyShift(req, frame, 36, 40, 8);    // [40..47] ← req+36
        CopyShift(req, frame, 44, 48, 4);    // [48..51] ← req+44
        CopyShift(req, frame, 48, 52, 1);    // [52]     ← req+48
        CopyShift(req, frame, 49, 53, 4);    // [53..56] ← req+49
        CopyShift(req, frame, 53, 57, 2);    // [57..58] ← req+53
        CopyShift(req, frame, 56, 60, 4);    // [60..63] ← req+56
        CopyShift(req, frame, 60, 64, 4);    // [64..67] ← req+60
        CopyShift(req, frame, 64, 68, 2);    // [68..69] ← req+64
        CopyShift(req, frame, 66, 70, 1);    // [70]     ← req+66
        CopyShift(req, frame, 68, 72, 4);    // [72..75] ← req+68
        CopyShift(req, frame, 72, 76, 2);    // [76..77] ← req+72
        frame[78] = 0;
        return frame;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        if (req.Length < 75)
        {
            _log.Warn($"[{Name}] too short: {req.Length} < 75");
            return;
        }

        byte[] frame;
        try
        {
            frame = await AllocateFrameAsync(req, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
            frame = BuildFrame(req, 0, blocked: true);
        }

        // 发送失败不能被误判成 DB 失败再发一帧：部分写入后追加帧会污染同一条 TCP 流。
        // 协议没有 nonce，不能重试 WZ_GetItemSerial，也不自动补发失败帧。
        await connection.SendFrameAsDevsAsync(frame, 0x07, 0x00, cancellationToken).ConfigureAwait(false);
    }

    private async Task<byte[]> AllocateFrameAsync(byte[] req, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (dropType, index, level, isLuck, isSkill, isSetItem, isExeItem, socket) = ParseRequest(req);
        using var conn = _db.Create();

        // ① ItemDropLimit 闸门（原版 sub_1400506C0）
        bool blocked = false;
        if (_dropLimit.Enabled)
        {
            blocked = await _dropLimit.IsBlockedAsync(
                conn, dropType, index, level, isLuck, isSkill, isSetItem, isExeItem, socket,
                _log, cancellationToken, failClosedOnDbError: true).ConfigureAwait(false);
        }
        if (blocked)
        {
            _log.Info($"[{Name}] DROP-LIMIT blocked dropType={dropType} index={index} level={level}");
            return BuildFrame(req, 0, blocked: true);
        }

        // ② 分配 serial（原版 sub_140022D60 → EXEC WZ_GetItemSerial）
        //   ★ 原版把 *param_3 的写入和宠物补行**都**包在「EXEC 成功 && SQLFetch != 100」里，
        //     无行/NULL 时 param_3 保持调用点预置的 0 ⇒ 这里 serialTaken=false 走同一形态。
        long serial;
        bool serialTaken;
        using (var cmd = (DbCommand)conn.CreateCommand())
        {
            cmd.CommandText = "EXEC WZ_GetItemSerial";
            object? scalar = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            serialTaken = TryTakeSerial(scalar, out serial);
        }
        if (!serialTaken)
        {
            _log.Warn($"[{Name}] WZ_GetItemSerial 无行/NULL (index={index} dropType={dropType}) " +
                      $"legacyZeroReply={_options.ItemSerialLegacyZeroReply}");
        }
        else if (serial == 0)
        {
            _log.Warn($"[{Name}] WZ_GetItemSerial returned 0 (index={index} dropType={dropType}) " +
                      $"legacyZeroReply={_options.ItemSerialLegacyZeroReply}");
        }

        // 序列号是线上的 32 位位型：允许 SQL int 的负数以及 uint 的正数表示，禁止截断高位。
        // 例如 0x1_0000_0001 不能回成 1，否则会把不同 DB 号变成同一物品。
        if (serial < int.MinValue || serial > uint.MaxValue)
            throw new InvalidDataException("WZ_GetItemSerial result exceeds the 32-bit wire field");

        if ((!serialTaken || serial == 0) && !_options.ItemSerialLegacyZeroReply)
        {
            return BuildFrame(req, 0, blocked: true);
        }

        // ★ 判据 = ParseRequest 的 Index（u16@36，与闸门同一字段）。
        //   旧实现读 req+19（DEVS 信封回显区）⇒ 宠物永远走不进 INSERT 支。
        if (ShouldCreatePetRow(index, serialTaken))
        {
            using var pet = (DbCommand)conn.CreateCommand();
            pet.CommandText = "INSERT INTO T_PetItem_Info (ItemSerial,Pet_Level,Pet_Exp) VALUES (?,1,0)";
            pet.Parameters.Add(new OdbcParameter("@s", OdbcType.BigInt) { Value = serial });
            int affected = await pet.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (affected == 0)
                throw new InvalidOperationException("Pet serial initialization affected no rows");
        }

        _log.Info($"[{Name}] index={index} serial={serial} dropType={dropType}");
        return BuildFrame(req, serial, blocked: false);
    }

    private static void CopyEcho(byte[] req, byte[] frame, int from, int toExcl)
    {
        int n = Math.Min(toExcl, req.Length) - from;
        if (n > 0)
        {
            Buffer.BlockCopy(req, from, frame, from, n);
        }
    }

    /// <summary>请求偏移 ≠ 帧偏移的搬运（0x07 自 [40] 起整体 −4）。</summary>
    private static void CopyShift(byte[] req, byte[] frame, int reqFrom, int frameTo, int length)
    {
        int n = Math.Min(length, req.Length - reqFrom);
        if (n > 0)
        {
            Buffer.BlockCopy(req, reqFrom, frame, frameTo, n);
        }
    }
}
