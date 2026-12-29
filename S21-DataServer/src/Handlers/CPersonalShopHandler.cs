using System.Buffers.Binary;
using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CPersonalShop (P2, 实装 2026-09-05)。
///
/// <para><b>sub 分派（原版 <c>sub_1400296E0</c> case 0x7C，帧[6]）</b>：
/// <c>0x00</c> → <c>sub_14005F670</c> 读（2968B 定长帧）·
/// <c>0x01</c> → <c>sub_14005FFC0</c> 登记物品 ·
/// <c>0x02</c> → <c>sub_140060990</c> 删除物品。三个 sub 在 <c>DataServerHost</c>
/// 注册为精确键，<b>不再有 0x7C 的 head 级通配</b>。</para>
///
/// <para><b>0x7C/01 登记物品（2026-10-23 按伪码复核，无回帧）</b>：
/// <c>Account@10 · Name@21 · IsModify@36 · Slot(i32)@40 · 槽块 144B@[40..183]</c>。
/// <c>SELECT * FROM PersonalShopRenewalList WHERE Account=? AND Name=?</c>：
/// 有行 ⇒ 解码 Items 后若 <c>Items[Slot*144] 的首 dword &lt; 20 且 IsModify==0</c> 则
/// 「Item Slot In Used」直接返回，否则把 144B 槽块写入并 <c>UPDATE ... SET Items=?</c>；
/// 无行 ⇒ <c>IsModify==1</c> 时「[IsModify] Zero data」直接返回，否则 2880B 槽区填 0xFF、
/// 写入槽块并 <c>INSERT ... (Account,Name,ShopName,Status,Items) VALUES (?,?,?,?,?)</c>
/// （ShopName 常量 <c>"Sell Item"</c>、Status=0）。所有分支均无回帧 —— 09 报告把
/// 01/02 标成「UPDATE / UPSERT」与分发器映射及函数体不符。</para>
///
/// <para><b>0x7C/02 删除物品（2026-10-23 按伪码复核，回 32B 帧）</b>：
/// <c>Account@10 · Name@21 · Slot(u8)@36</c>。
/// <c>SELECT * ...</c> 有行 ⇒ Items[Slot*144] 首 dword 在 0..19 时抹掉该槽（<see cref="EraseSlot"/>：
/// 前 129 字节 0xFF + 末 12 字节清 0，[129..131] 保持库里原值 —— 2026-11-01 真库 A/B 判出原版就不是整槽 0xFF）
/// 并 <c>UPDATE ... SET Items=?</c>（结果码 0）；槽未使用 ⇒ 结果码 2、不写库；
/// 无行或 SELECT 失败 ⇒ 结果码 1。随后回 32B 帧：
/// <c>[10..20]=请求[10..20] · [24..27]=请求[32..35] · [28]=结果码 · [29]=请求[36]</c>。
/// 旧实现按 head 通配只做读支，01/02 均静默落空（02 还会少回一帧）。</para>
/// </summary>
internal sealed class CPersonalShopHandler : IDataHandler
{
    private readonly byte _sub;
    public byte Head => 0x7C;
    public byte? SubHead => _sub;
    public string Name => "CPersonalShop(0x7C/" + _sub.ToString("X2") + ")";

    private const int SlotCount = 20;
    private const int SlotSize = 144;
    private const int ItemsBlobSize = SlotCount * SlotSize;   // 2880
    private const int SaveMinLength = 0xB8;                   // 槽块 144B 自 [40] 起
    private const int DeleteMinLength = 37;                   // Slot u8@36
    // 原版抹除一个槽并不是「整槽填 0xFF」：真库 A/B 实测（NativeAB 7c-02/7c-02b，2026-11-01）
    // 前 129 字节 0xFF、[129..131] 三个字节保持库里原值、末 12 字节清 0。
    private const int EraseFillLength = 129;
    private const int EraseZeroOffset = 132;
    private const int EraseZeroLength = SlotSize - EraseZeroOffset;   // 12

    /// <summary>
    /// 把一个 144B 槽抹成「未使用」，逐字节复刻原版形状（首 dword 随之变成 -1）。
    /// 纯函数 ⇒ 自检与对拍夹具共用同一真值来源。
    /// </summary>
    internal static void EraseSlot(byte[] blob, int slot)
    {
        int offset = slot * SlotSize;
        blob.AsSpan(offset, EraseFillLength).Fill(0xFF);
        Array.Clear(blob, offset + EraseZeroOffset, EraseZeroLength);
    }

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CPersonalShopHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _sub = sub; _log = log; _db = db; _options = options;
    }

    /// <summary>0x7C/01 请求（纯 Parse）：Account@10 · Name@21 · IsModify@36 · Slot i32@40 · 槽块 144B@40。</summary>
    internal readonly record struct SaveRequest(string Account, string Name, byte IsModify, int Slot, byte[] ItemBlock);

    /// <summary>0x7C/02 请求（纯 Parse）：Account@10 · Name@21 · Slot u8@36。</summary>
    internal readonly record struct DeleteRequest(string Account, string Name, byte Slot);

    internal static SaveRequest ParseSaveRequest(byte[] b) =>
        new(CharacterCore.ReadStr(b, 10, 11),
            CharacterCore.ReadStr(b, 21, 11),
            b[36],
            BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(40, 4)),
            b.AsSpan(40, SlotSize).ToArray());

    internal static DeleteRequest ParseDeleteRequest(byte[] b) =>
        new(CharacterCore.ReadStr(b, 10, 11),
            CharacterCore.ReadStr(b, 21, 11),
            b[36]);

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;

        if (_sub == 0x01)
        {
            if (packet.Length < SaveMinLength) { _log.Warn($"[{Name}] save too short {packet.Length} < {SaveMinLength}"); return; }
            await HandleSaveItemAsync(ParseSaveRequest(packet.ToArray()), cancellationToken).ConfigureAwait(false);
            return;
        }

        if (_sub == 0x02)
        {
            if (packet.Length < DeleteMinLength) { _log.Warn($"[{Name}] delete too short {packet.Length} < {DeleteMinLength}"); return; }
            byte[] b = packet.ToArray();
            await HandleDeleteItemAsync(ParseDeleteRequest(b), b, connection, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (_sub != 0x00)
        {
            _log.Warn($"[{Name}] unhandled sub=0x{_sub:X2}; dropped (native case 0x7C has no such branch)");
            return;
        }

        // ---- 0x7C/00 读：2968B 定长帧（sub_14005F670，现有实现保留）----
        if (packet.Length < 56) { _log.Warn($"[{Name}] too short"); return; }
        byte[] req = packet.ToArray();
        long characterIndex = BitConverter.ToInt64(req, 48);

        try
        {
            using var conn = _db.Create();
            using var cmd = (DbCommand)conn.CreateCommand();
            // 原版是 `SELECT * ... WHERE CharacterIndex=%I64d` 后按列名找 ShopName / Status / Items；
            // 这里显式选三列，语义等价且不依赖列序。
            cmd.CommandText = "SELECT ShopName, Status, Items FROM PersonalShopRenewalList WHERE CharacterIndex=?";
            cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = characterIndex });

            bool hasRow = false;
            string shopName = string.Empty;
            int status = -1;
            string? itemsHex = null;
            using (var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                // ★ 原版只取**第一行**（`SQLFetch(...) != 100` 才进分支，进去后不再循环）——
                //   它不是"商店列表"，而是"这个角色的商店状态 + 槽区快照"。
                if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    hasRow = true;
                    shopName = reader.IsDBNull(0) ? string.Empty : Convert.ToString(reader[0]) ?? string.Empty;
                    status = reader.IsDBNull(1) ? -1 : Convert.ToInt32(reader[1]);
                    if (!reader.IsDBNull(2))
                    {
                        // Items 是 varbinary(2880)：ODBC 返回原始字节。原版读侧用 SQL_C_CHAR 取到
                        // hex 文本再 sub_1400621D0 解码，等价于「原始字节」。这里显式转 hex 走同一条
                        // DecodeItemsHex，保持与既有帧构造/测试一致；旧实现直接 ASCII(blob) 再把任意
                        // 字节当 hex 解析，非 ASCII 内容会被损坏或截断。
                        itemsHex = reader[2] is byte[] blob
                            ? Convert.ToHexString(blob)
                            : Convert.ToString(reader[2]);
                    }
                }
            }

            // ── 2968B 定长帧，逐字段按原版 sub_14005F670 / sub_14005F980 复刻（2026-10-17）──
            //   [0]=0x38 [1..4]=2968(LE u32) [5]=0xF9 [6]=0 [7]=0 [8]=0x7C [9]=0
            //   [10..20]  = 请求 [10..20] 回显（11B，原版 `*(_QWORD*)(a2+10)` + `*(_DWORD*)(a2+17)`）
            //   [24..31]  = 请求 [24..31] 回显（原版 `*(_QWORD*)(a2+24)`）
            //   [32..35]  = 请求 [44..47] 回显（原版 `v21 = *(_DWORD *)(a2 + 44)`）
            //   [36]      = 有无行标志（原版 `v22` = 0/1）
            //   [37..81]  = ShopName（原版 `strncpy_s(Destination, 0x2D, …, 0x2C)` ⇒ 上限 44 字符）
            //   [82]      = Status（原版 `v24[29] = atoi(Status)`，缺列 ⇒ 0xFF）
            //   [84..2963]= 槽区 2880B：无行 ⇒ 0xFF×2880（原版先 `j_memset(v25,255,2880)`）；
            //               有行 ⇒ 先清零再由 `sub_1400621D0` 把 Items 的 **hex 串**解码进来
            //   ⚠ 旧实现把槽区起点写成 80、并在 [64]/[72] 写 1/7 两个 u64 —— 原版这两处在 ShopName 字段内，
            //     且 `sub_14005F980` 填的 20×144B 图案随后被 `j_memset(…,255,…)` 整个覆盖 ⇒ 槽区就是纯 FF。
            byte[] resp = BuildFrame(hasRow, shopName, status, itemsHex, req);
            await connection.SendFrameAsDevsAsync(resp, 0x7C, 0x00, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] CharacterIndex={characterIndex} hasRow={hasRow} shop={shopName} status={status}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex}");
        }
    }

    /// <summary>
    /// 0x7C/01 登记物品（原版 <c>sub_14005FFC0</c>）。**无回帧**：
    /// SELECT 有行 ⇒ 槽位已用且非 IsModify 时拒绝，否则 UPDATE；
    /// 无行 ⇒ IsModify 时拒绝，否则 0xFF 槽区 + INSERT。
    /// </summary>
    private async Task HandleSaveItemAsync(SaveRequest req, CancellationToken cancellationToken)
    {
        // 原版对 Slot 不做边界检查（越界读写栈），这里按协议 0..19 收口，避免复制 OOB。
        if ((uint)req.Slot >= SlotCount)
        {
            _log.Warn($"[{Name}] slot {req.Slot} out of range 0..{SlotCount - 1}; dropped (native indexes OOB)");
            return;
        }

        try
        {
            using var conn = _db.Create();
            bool hasRow = false;
            byte[] blob = new byte[ItemsBlobSize];

            try
            {
                using var sel = (OdbcCommand)conn.CreateCommand();
                sel.CommandText = "SELECT * FROM PersonalShopRenewalList WHERE Account=? AND Name=?";
                AddP(sel, "@a", OdbcType.VarChar, req.Account);
                AddP(sel, "@n", OdbcType.VarChar, req.Name);
                using var reader = await sel.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    hasRow = true;
                    blob = ReadItemsBlob(reader);
                }
            }
            catch (Exception ex)
            {
                // 原版 sub_140061E40 返回 0 时同样关游标后走「无行」支（IsModify==0 ⇒ INSERT）。
                _log.Warn($"[{Name}] select failed; fall through to insert branch: {ex.Message}");
            }

            int offset = req.Slot * SlotSize;

            if (hasRow)
            {
                // 原版 `uVar2 = local_b88[slot*0x24]`（uint）< 0x14 且 IsModify==0 ⇒ "Item Slot In Used"。
                uint marker = BinaryPrimitives.ReadUInt32LittleEndian(blob.AsSpan(offset, 4));
                if (marker < SlotCount && req.IsModify == 0)
                {
                    _log.Info($"[{Name}] [GDPersonalShopRenewalRegisterItemRecv] Item Slot In Used " +
                              $"[Account:{req.Account}][Name:{req.Name}][Slot:{req.Slot}] [Slot:{marker}]");
                    return;
                }

                Array.Copy(req.ItemBlock, 0, blob, offset, SlotSize);
                using var upd = (OdbcCommand)conn.CreateCommand();
                upd.CommandText = "UPDATE PersonalShopRenewalList SET Items=? WHERE Account=? AND Name=?";
                AddP(upd, "@items", OdbcType.VarBinary, blob, ItemsBlobSize);
                AddP(upd, "@a", OdbcType.VarChar, req.Account);
                AddP(upd, "@n", OdbcType.VarChar, req.Name);
                await upd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                _log.Info($"[{Name}] update Account={req.Account} Name={req.Name} Slot={req.Slot} blob={ItemsBlobSize}B (no reply)");
                return;
            }

            if (req.IsModify == 1)
            {
                _log.Info($"[{Name}] [GDPersonalShopRenewalRegisterItemRecv][IsModify] Zero data " +
                          $"[Account:{req.Account}][Name:{req.Name}][Slot:{req.Slot}]");
                return;
            }

            Array.Fill(blob, (byte)0xFF);   // 原版 `FUN_14008048E(local_b88, 0xFF, 0xB40)`
            Array.Copy(req.ItemBlock, 0, blob, offset, SlotSize);

            using var ins = (OdbcCommand)conn.CreateCommand();
            ins.CommandText = "INSERT INTO PersonalShopRenewalList (Account,Name,ShopName,Status,Items) VALUES (?,?,?,?,?)";
            AddP(ins, "@a", OdbcType.VarChar, req.Account);
            AddP(ins, "@n", OdbcType.VarChar, req.Name);
            AddP(ins, "@shop", OdbcType.VarChar, "Sell Item");
            AddP(ins, "@status", OdbcType.Int, 0);
            AddP(ins, "@items", OdbcType.VarBinary, blob, ItemsBlobSize);
            await ins.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] insert Account={req.Account} Name={req.Name} Slot={req.Slot} blob={ItemsBlobSize}B (no reply)");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] save db error: {ex}");
        }
    }

    /// <summary>
    /// 0x7C/02 删除物品（原版 <c>sub_140060990</c>）。**回 32B 帧**：
    /// 结果码 = 0 成功 / 1 无行或 SELECT 失败 / 2 槽未使用；[29] 回显请求 [36]。
    /// </summary>
    private async Task HandleDeleteItemAsync(DeleteRequest req, byte[] request, ServerConnection connection, CancellationToken cancellationToken)
    {
        byte status = 1;   // 原版 local_b8c 初值 0，但无行/SELECT 失败支最后写 1
        try
        {
            using var conn = _db.Create();
            bool hasRow = false;
            byte[] blob = new byte[ItemsBlobSize];

            try
            {
                using var sel = (OdbcCommand)conn.CreateCommand();
                sel.CommandText = "SELECT * FROM PersonalShopRenewalList WHERE Account=? AND Name=?";
                AddP(sel, "@a", OdbcType.VarChar, req.Account);
                AddP(sel, "@n", OdbcType.VarChar, req.Name);
                using var reader = await sel.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    hasRow = true;
                    blob = ReadItemsBlob(reader);
                }
            }
            catch (Exception ex)
            {
                _log.Warn($"[{Name}] delete select failed: {ex.Message}");
            }

            if (hasRow)
            {
                int slot = req.Slot;
                int offset = slot * SlotSize;
                int marker = slot < SlotCount
                    ? BinaryPrimitives.ReadInt32LittleEndian(blob.AsSpan(offset, 4))
                    : -1;

                // 原版 `iVar5 < 0 || 0x13 < iVar5` ⇒ "Slot Dont Used" + 结果码 2。
                if (slot >= SlotCount || marker < 0 || marker > SlotCount - 1)
                {
                    status = 2;
                    _log.Info($"[{Name}] [PersonalShopRenewalDeleteItem] Slot Dont Used... [Slot:{slot}]");
                }
                else
                {
                    EraseSlot(blob, slot);   // 首 dword 随之变成 -1 ⇒ 「未使用」
                    status = 0;                                  // 原版不检查 UPDATE 返回值，失败也回 0
                    try
                    {
                        using var upd = (OdbcCommand)conn.CreateCommand();
                        upd.CommandText = "UPDATE PersonalShopRenewalList SET Items=? WHERE Account=? AND Name=?";
                        AddP(upd, "@items", OdbcType.VarBinary, blob, ItemsBlobSize);
                        AddP(upd, "@a", OdbcType.VarChar, req.Account);
                        AddP(upd, "@n", OdbcType.VarChar, req.Name);
                        await upd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        _log.Warn($"[{Name}] delete update failed (native ignores result): {ex.Message}");
                    }
                    _log.Info($"[{Name}] delete item Account={req.Account} Name={req.Name} Slot={slot} (reply 32B)");
                }
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] delete db error: {ex}");
            status = 1;
        }

        try
        {
            await connection.SendFrameAsDevsAsync(BuildDeleteFrame(request, status), 0x7C, 0x02, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] delete reply error: {ex.Message}");
        }
    }

    /// <summary>
    /// 从 SELECT * 行里取 Items 槽区（2880B）。varbinary 列按原样拷贝；若驱动按字符串返回
    /// （原版用 SQL_C_CHAR 取到 hex 串再 <c>sub_1400621D0</c> 解码）则走 <see cref="HexCodec"/>。
    /// </summary>
    private static byte[] ReadItemsBlob(IDataRecord reader)
    {
        var blob = new byte[ItemsBlobSize];
        int ordinal;
        try
        {
            ordinal = reader.GetOrdinal("Items");
        }
        catch (IndexOutOfRangeException)
        {
            return blob;   // 原版列缺失 ⇒ FUN_14008048E(...,0,0xB40)
        }

        if (reader.IsDBNull(ordinal)) return blob;

        object value = reader.GetValue(ordinal);
        if (value is byte[] raw)
        {
            Array.Copy(raw, blob, Math.Min(raw.Length, blob.Length));
        }
        else if (value is string hex)
        {
            HexCodec.Decode(hex, blob);
        }
        else
        {
            HexCodec.Decode(Convert.ToString(value) ?? string.Empty, blob);
        }
        return blob;
    }

    /// <summary>
    /// <c>0x7C/02</c> 回帧构造器（**纯函数**，台架逐字节钉住）。32B：
    /// <code>
    /// [0]=0x38 [1..4]=32 [5]=0xF9 [6]=0x02 [7]=0 [8]=0x7C [9]=0
    /// [10..20] = 请求 [10..20] 回显（11B）
    /// [24..27] = 请求 [32..35] 回显
    /// [28]     = 结果码（0 成功 / 1 无行或 SELECT 失败 / 2 槽未使用）
    /// [29]     = 请求 [36] 回显（Slot）
    /// </code>
    /// </summary>
    internal static byte[] BuildDeleteFrame(byte[] request, byte status)
    {
        var resp = new byte[32];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), resp.Length);
        resp[5] = 0xF9;
        resp[6] = 0x02;
        resp[8] = 0x7C;

        if (request.Length >= 21) Array.Copy(request, 10, resp, 10, 11);
        if (request.Length >= 36) Array.Copy(request, 32, resp, 24, 4);
        resp[28] = status;
        if (request.Length >= 37) resp[29] = request[36];
        return resp;
    }

    private static void AddP(OdbcCommand cmd, string name, OdbcType type, object value, int? size = null)
    {
        var p = size.HasValue ? new OdbcParameter(name, type, size.Value) : new OdbcParameter(name, type);
        p.Value = value;
        cmd.Parameters.Add(p);
    }

    /// <summary>
    /// <c>0x7C/00</c> 回帧构造器（**纯函数**，台架逐字节钉住）。2968B 定长帧，
    /// 逐字段按原版 <c>sub_14005F670</c> / <c>sub_14005F980</c> 复刻（2026-10-17）：
    /// <code>
    /// [0]=0x38  [1..4]=2968(LE u32)  [5]=0xF9  [6]=0  [7]=0  [8]=0x7C  [9]=0
    /// [10..20]   = 请求 [10..20] 回显（11B，原版 `*(_QWORD*)(a2+10)` + `*(_DWORD*)(a2+17)`）
    /// [24..31]   = 请求 [24..31] 回显（原版 `*(_QWORD*)(a2+24)`）
    /// [32..35]   = 请求 [44..47] 回显（原版 `v21 = *(_DWORD *)(a2 + 44)`）
    /// [36]       = 有无行标志（原版 `v22` = 0/1）
    /// [37..81]   = ShopName（原版 `strncpy_s(Destination, 0x2D, …, 0x2C)` ⇒ 上限 44 字符）
    /// [82]       = Status（原版 `v24[29] = atoi(Status)`，缺列 ⇒ 0xFF）
    /// [84..2963] = 槽区 2880B：无行 ⇒ 0xFF×2880（原版先 `j_memset(v25,255,2880)`）；
    ///              有行 ⇒ 先清零再由 `sub_1400621D0` 把 Items 的 **hex 串**解码进来
    /// </code>
    /// <para>⚠ 旧实现把槽区起点写成 80、并在 [64]/[72] 写 1/7 两个 u64 —— 原版这两处在 ShopName 字段内；
    /// 且 `sub_14005F980` 先填的 20×144B 图案**随后被 `j_memset(v25, 255, 2880)` 整个覆盖**
    /// ⇒ 槽区在无行时就是纯 0xFF，不存在「每 144B 有 12 个零」的形态。</para>
    /// </summary>
    internal static byte[] BuildFrame(bool hasRow, string shopName, int status, string? itemsHex, byte[] request)
    {
        var resp = new byte[2968];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), resp.Length);
        resp[5] = 0xF9;
        resp[8] = 0x7C;

        if (request.Length >= 21) Array.Copy(request, 10, resp, 10, 11);
        if (request.Length >= 32) Array.Copy(request, 24, resp, 24, 8);
        if (request.Length >= 48) Array.Copy(request, 44, resp, 32, 4);

        resp[36] = (byte)(hasRow ? 1 : 0);

        if (!string.IsNullOrEmpty(shopName))
        {
            // 原版 strncpy_s 拷 DB 的 ANSI(GBK) 字节；net8 的 Encoding.Default 是 UTF-8（DS41-A1）。
            byte[] nb = System.Text.Encoding.GetEncoding("GBK").GetBytes(shopName);
            Array.Copy(nb, 0, resp, 37, Math.Min(44, nb.Length));
        }

        resp[82] = status < 0 ? (byte)0xFF : (byte)status;

        if (!hasRow)
        {
            resp.AsSpan(84, 2880).Fill(0xFF);
        }
        else if (itemsHex is not null)
        {
            DecodeItemsHex(itemsHex, resp.AsSpan(84, 2880));
        }
        // Items 列为 NULL ⇒ 原版走 `j_memset(v25, 0, 2880)` ⇒ 全 0（resp 新建即 0，无需再清）
        return resp;
    }

    /// <summary>
    /// 复刻 <c>sub_1400621D0</c>：hex 串 → 字节。**全服通用件已提到 <see cref="HexCodec"/>**，
    /// 本方法只是保持本族调用点可读的薄封装。
    /// <para>★ 该函数 IDA 实测有 **60+ 调用者**（`Handler_0x01/04/08` · `0xF9` · `0x75_00` ·
    /// `0x77_sub_A` · `ProtocolCore` 等），不是 Items 专用。</para>
    /// </summary>
    private static void DecodeItemsHex(string hex, Span<byte> destination) =>
        HexCodec.Decode(hex, destination);
}
