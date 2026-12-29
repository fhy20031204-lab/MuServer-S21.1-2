using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using System.Text;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CCharacterListV2 (实装 2026-09-05)。IDA 还原自原版 sub_1400510B0 (head=0x4B, 无 sub):
///   请求: [12..22]=AccountID, [24..31]=AccountIndex(i64)
///   七个 builder 依次把"账号名下全部物品快照"按 40B 记录追加(type 1..7):
///     1 Inventory(sub_140051520,239×25B,失败→result=2)  2 EventInventory(...51840,32格)
///     3 warehouse(...51C10,240格,name=none)             4 ExtWarehouse Number0..9(...51E80)
///     5 GremoryCase(...52110,多行 ItemInfo 25B)          6 PersonalShopRenewalList(...52410,20行×5格)
///     7 T_RestoreItem_Inventory(...52DC0,5×48B 槽,按 AccountID 文本)
///   回包: [0..9]头(head=0x4B) [10..31]echo [32]=result [33..39]=0
///         [40..] 记录×40B: name16 | ownerID(i64) | type(u8) | extra7(0) | code(i64)
///   原版 extra7(仓库类记录 [25..31])来源未定,置 0 待对拍。
///   result 编码按 <see cref="NativeFailureResult"/>：0 全成；1 首条 SELECT 失败<b>或无行</b>；
///   <b>2 = Inventory 与 EventInventory 两支合用</b>；3/4/5/6/7 = Warehouse/ExtWarehouse/
///   GremoryCase/PersonalShop/RestoreItem。★ 2026-10-30 订正：旧实现按「第 k 支⇒k+1」逐支顺编，
///   从 EventInventory 起整体 +1 偏一位；且失败时把已累计的记录一并发出，原版失败支只发 40B 头。
///   异常（本实现的 ODBC throw）在原生不是独立支：按已进入的支号收敛，不得留在 0。
///
/// <para><b>sub 门（2026-10-30 取证并补）</b>：分发器 <c>sub_1400296E0</c> 的 head 0x4B 支是
/// <b>窄门</b>，不是"整段不读 [6]"——一手反汇编 <c>0x14002e94c</c>：
/// <code>
/// 0x14002e94c  cmp     [rsi+6], r12b          ; r12b = 0；jumptable case 75
/// 0x14002e950  jnz     def_1400297AD          ; ★ sub != 0 → default 支
/// 0x14002e956  mov     r8d, [rdi+218h]
/// 0x14002e95d  mov     rdx, rsi
/// 0x14002e960  call    sub_1400510B0
/// 0x14002e965  jmp     def_1400297AD          ; return 1
/// </code>
/// ⇒ 只有 <c>sub == 0x00</c> 进 <c>sub_1400510B0</c>；<c>def_1400297AD</c> 即伪码
/// <c>default: return 1;</c>，<b>零 SQL、零回帧</b>。本类以 head 通配注册，故非零 sub 会落到
/// 本 handler —— 必须由本类的门负责静默（旧实现无门：任意 sub 都跑七个 builder 并回一帧）。</para>
/// </summary>
internal sealed class CCharacterListV2Handler : IDataHandler
{
    public byte Head => 0x4B;
    public byte? SubHead => null;
    public string Name => "CCharacterListV2(0x4B)";

    /// <summary>原生 case 75 的窄门判据：<c>cmp [rsi+6], 0</c> ⇒ 只有 sub 0x00 有职责。</summary>
    internal static bool SubHasDuty(byte sub) => sub == 0x00;

    /// <summary>
    /// 原生 <c>sub_1400510B0</c>（shard_001，:39-196）的失败码表，按 builder 支号（0..6）取：
    /// <code>
    /// if ( !sub_140061E40("SELECT * FROM AccountCharacter WHERE AccountIndex=%I64d") || SQLFetch()==100 )
    ///     { result = 1; send(&amp;hdr, 40); }                       // 执行失败与无行同支
    /// else if ( sub_140051520(..) &amp;&amp; sub_140051840(..) )        // ★ 两支合用一个 else
    ///         { if (51C10) { if (51E80) { if (52110) { if (52410) { if (52DC0) result=0 else result=7 }
    ///                        else 6 } else 5 } else 4 } else 3 }
    ///     else result = 2;
    /// </code>
    /// 每条失败支都 <c>send(&amp;hdr, 40)</c> —— 帧长字段仍是 40，<b>已累计的记录不进帧</b>。
    /// <c>builderOrdinal &lt; 0</c> 表示还没进任何 builder（首条 SELECT 就失败/无行）⇒ 1。
    /// </summary>
    internal static byte NativeFailureResult(int builderOrdinal) => builderOrdinal switch
    {
        < 0 => 1,
        0 or 1 => 2,
        >= 2 and <= 6 => (byte)(builderOrdinal + 1),
        _ => 0,
    };

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CCharacterListV2Handler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        // 原生 case 75：sub != 0 → default return 1（零 SQL、零回帧），见类头反汇编。
        if (obs.SubHead is null || !SubHasDuty(obs.SubHead.Value)) return;
        byte[] req = packet.ToArray();
        if (req.Length < 32) { _log.Warn($"[{Name}] too short"); return; }
        GbkInit.Ensure();

        string account = CharacterCore.ReadStr(req, 12, 11);
        long accountIndex = BitConverter.ToInt64(req, 24);
        byte result = 0;
        int stage = -1;
        var records = new List<byte[]>();

        try
        {
            using var conn = _db.Create();
            // AccountCharacter 槽位
            long[] indices = new long[10];
            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                cmd.CommandText = "SELECT * FROM AccountCharacter WHERE AccountIndex=?";
                cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.BigInt) { Value = accountIndex });
                using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    result = 1;
                }
                else
                {
                    for (int i = 0; i < 10; i++)
                        indices[i] = CharacterCore.ColI64(reader, $"CharacterIndex_{i + 1}", -1);
                }
            }

            if (result == 0)
            {
                // 原生是一串短路 && ：每支执行前记下支号，catch 也按同一张表收敛（见 NativeFailureResult）。
                async Task<bool> Step(int ordinal, Func<Task<bool>> run)
                {
                    stage = ordinal;
                    bool ok = await run().ConfigureAwait(false);
                    if (!ok) result = NativeFailureResult(ordinal);
                    return ok;
                }

                _ = await Step(0, () => BuilderInventory(conn, indices, records, cancellationToken))
                    && await Step(1, () => BuilderEventInventory(conn, indices, records, cancellationToken))
                    && await Step(2, () => BuilderWarehouse(conn, accountIndex, records, cancellationToken))
                    && await Step(3, () => BuilderExtWarehouse(conn, accountIndex, records, cancellationToken))
                    && await Step(4, () => BuilderGremoryCase(conn, accountIndex, records, cancellationToken))
                    && await Step(5, () => BuilderPersonalShop(conn, accountIndex, records, cancellationToken))
                    && await Step(6, () => BuilderRestoreItem(conn, accountIndex, account, records, cancellationToken));
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
            // 原生没有异常支：首条 SELECT 执行失败与「无行」共用 result=1，builder 层失败表现为该支返回 false。
            // ⇒ 异常必须按已进入的支号收敛，不得停在 result=0（那等于向 GS 宣告快照完整成功）。
            if (result == 0) result = NativeFailureResult(stage);
        }

        // 原生每条失败支发的都是「长度字段仍为 40」的头，已累计的记录不进帧 ⇒ 失败即清空。
        if (result != 0) records.Clear();

        int total = 40 + records.Count * 40;
        var resp = new byte[total];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), total);
        resp[5] = 0xF9; resp[6] = 0; resp[8] = 0x4B;
        Array.Copy(req, 10, resp, 10, 2);
        Array.Copy(req, 12, resp, 12, 8);
        Array.Copy(req, 19, resp, 19, 4);
        Array.Copy(req, 24, resp, 24, 8);
        resp[32] = result;
        for (int i = 0; i < records.Count; i++)
            records[i].CopyTo(resp, 40 + 40 * i);
        await connection.SendFrameAsDevsAsync(resp, 0x4B, 0x00, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] Account={account} result={result} items={records.Count} len={total}");
    }

    /// <summary>通用物品流: blob 25B/格,过滤后以 (name, owner, type) 追加。</summary>
    private static void EmitBlobItems(List<byte[]> records, byte[] blob, int count, string name, long owner, byte type)
    {
        for (int s = 0; s < count; s++)
        {
            int off = 25 * s;
            if (off + 25 > blob.Length) break;
            if (CharacterCore.IsCoreItem(blob, off)) continue;
            if (CharacterCore.ItemFlagValue(blob, off) >= 0x2A00) continue;
            int code = CharacterCore.ItemCode(blob, off);
            if (code == 0) continue;
            CharacterCore.AppendItemRecord(records, name, owner, type, code);
        }
    }

    private static async Task<byte[]> ReadBlob(OdbcCommand cmd, int maxLen, CancellationToken ct)
    {
        using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false)) return Array.Empty<byte>();
        try
        {
            int i = reader.GetOrdinal("Items");
            if (reader.IsDBNull(i)) return Array.Empty<byte>();
            byte[] raw = (byte[])reader[i];
            return raw.Length <= maxLen ? raw : raw.AsSpan(0, maxLen).ToArray();
        }
        catch { return Array.Empty<byte>(); }
    }

    private static async Task<string> ReadName(OdbcCommand cmd, CancellationToken ct)
    {
        using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false)) return string.Empty;
        try
        {
            int i = reader.GetOrdinal("Name");
            return reader.IsDBNull(i) ? string.Empty : Convert.ToString(reader[i]) ?? string.Empty;
        }
        catch { return string.Empty; }
    }

    // builder 1: Character.Inventory (type=1)
    private async Task<bool> BuilderInventory(IDbConnection conn, long[] indices, List<byte[]> records, CancellationToken ct)
    {
        foreach (long idx in indices)
        {
            if (idx == -1) continue;
            string name;
            byte[] inv;
            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                cmd.CommandText = "SELECT Name,Inventory FROM Character WHERE CharacterIndex=?";
                cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.BigInt) { Value = idx });
                using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                if (!await reader.ReadAsync(ct).ConfigureAwait(false)) return false; // 原版: 查无此行→result=2
                inv = reader.IsDBNull(reader.GetOrdinal("Inventory")) ? Array.Empty<byte>() : (byte[])reader["Inventory"];
                name = Convert.ToString(reader["Name"]) ?? string.Empty;
            }
            EmitBlobItems(records, inv, 239, name, idx, 1);
        }
        return true;
    }

    // builder 2: EventInventory.Items (type=2)
    private async Task<bool> BuilderEventInventory(IDbConnection conn, long[] indices, List<byte[]> records, CancellationToken ct)
    {
        foreach (long idx in indices)
        {
            if (idx == -1) continue;
            try
            {
                string name; byte[] blob;
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT Name,Items FROM EventInventory WHERE CharacterIndex=?";
                    cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.BigInt) { Value = idx });
                    using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                    if (!await reader.ReadAsync(ct).ConfigureAwait(false)) continue;
                    blob = reader.IsDBNull(reader.GetOrdinal("Items")) ? Array.Empty<byte>() : (byte[])reader["Items"];
                    name = Convert.ToString(reader["Name"]) ?? string.Empty;
                }
                EmitBlobItems(records, blob, 32, name, idx, 2);
            }
            catch (Exception ex) { _log.Warn($"[{Name}] EventInventory skip: {ex.Message}"); }
        }
        return true;
    }

    // builder 3: warehouse.Items (type=3, name="none")
    private async Task<bool> BuilderWarehouse(IDbConnection conn, long accountIndex, List<byte[]> records, CancellationToken ct)
    {
        try
        {
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT Items FROM warehouse WHERE AccountIndex=?";
            cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.BigInt) { Value = accountIndex });
            var blob = await ReadBlob(cmd, 6000, ct).ConfigureAwait(false);
            EmitBlobItems(records, blob, 240, "none", accountIndex, 3);
        }
        catch (Exception ex) { _log.Warn($"[{Name}] warehouse skip: {ex.Message}"); }
        return true;
    }

    // builder 4: ExtWarehouse Number=0..9 (type=4)
    private async Task<bool> BuilderExtWarehouse(IDbConnection conn, long accountIndex, List<byte[]> records, CancellationToken ct)
    {
        for (int n = 0; n < 10; n++)
        {
            try
            {
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "SELECT Items FROM ExtWarehouse WHERE AccountIndex=? AND Number=?";
                cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.BigInt) { Value = accountIndex });
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.Int) { Value = n });
                var blob = await ReadBlob(cmd, 6000, ct).ConfigureAwait(false);
                EmitBlobItems(records, blob, 240, "none", accountIndex, 4);
            }
            catch (Exception ex) { _log.Warn($"[{Name}] ExtWarehouse#{n} skip: {ex.Message}"); }
        }
        return true;
    }

    // builder 5: GremoryCase.ItemInfo 多行 (type=5)
    private async Task<bool> BuilderGremoryCase(IDbConnection conn, long accountIndex, List<byte[]> records, CancellationToken ct)
    {
        try
        {
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT ItemInfo,Name FROM GremoryCase WHERE AccountIndex=?";
            cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.BigInt) { Value = accountIndex });
            using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                byte[] it;
                string name;
                try
                {
                    int i = reader.GetOrdinal("ItemInfo");
                    it = reader.IsDBNull(i) ? new byte[25] : (byte[])reader["ItemInfo"];
                    name = Convert.ToString(reader["Name"]) ?? string.Empty;
                }
                catch { continue; }
                if (it.Length < 25) continue;
                bool skipCore = it[0] == 0xFF && (it[7] & 0x80) != 0 &&
                                (it[9] & 0xF0) == 0xF0 && (it[9] & 1) != 0;
                if (skipCore) continue;
                if (CharacterCore.ItemFlagValue(it, 0) >= 0x2A00) continue;
                int code = CharacterCore.ItemCode(it, 0);
                if (code == 0) continue;
                CharacterCore.AppendItemRecord(records, name, accountIndex, 5, code);
            }
        }
        catch (Exception ex) { _log.Warn($"[{Name}] GremoryCase skip: {ex.Message}"); }
        return true;
    }

    // builder 6: PersonalShopRenewalList 多行 (type=6, Items 2880B = 20 行×(4 头+5×25B))
    private async Task<bool> BuilderPersonalShop(IDbConnection conn, long accountIndex, List<byte[]> records, CancellationToken ct)
    {
        try
        {
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT Items,Name FROM PersonalShopRenewalList WHERE AccountIndex=?";
            cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.BigInt) { Value = accountIndex });
            using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                byte[] blob;
                string name;
                try
                {
                    int i = reader.GetOrdinal("Items");
                    blob = reader.IsDBNull(i) ? Array.Empty<byte>() : (byte[])reader["Items"];
                    name = Convert.ToString(reader["Name"]) ?? string.Empty;
                }
                catch { continue; }
                for (int row = 0; row < 20; row++)
                {
                    int baseOff = 144 * row + 4;
                    for (int s = 0; s < 5; s++)
                    {
                        int off = baseOff + 25 * s;
                        if (off + 25 > blob.Length) break;
                        if (CharacterCore.IsCoreItem(blob, off)) continue;
                        if (CharacterCore.ItemFlagValue(blob, off) >= 0x2A00) continue;
                        int code = CharacterCore.ItemCode(blob, off);
                        if (code == 0) continue;
                        CharacterCore.AppendItemRecord(records, name, accountIndex, 6, code);
                    }
                }
            }
        }
        catch (Exception ex) { _log.Warn($"[{Name}] PersonalShop skip: {ex.Message}"); }
        return true;
    }

    // builder 7: T_RestoreItem_Inventory (type=7, RestoreInven 240B = 5×48B 槽, 物品@+16)
    private async Task<bool> BuilderRestoreItem(IDbConnection conn, long accountIndex, string account, List<byte[]> records, CancellationToken ct)
    {
        try
        {
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT RestoreInven,Name FROM T_RestoreItem_Inventory WHERE AccountID=?";
            cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
            using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                byte[] blob;
                string name;
                try
                {
                    int i = reader.GetOrdinal("RestoreInven");
                    blob = reader.IsDBNull(i) ? Array.Empty<byte>() : (byte[])reader["RestoreInven"];
                    name = Convert.ToString(reader["Name"]) ?? string.Empty;
                }
                catch { continue; }
                for (int slot = 0; slot < 5; slot++)
                {
                    int off = 48 * slot + 16;
                    if (off + 25 > blob.Length) break;
                    if (CharacterCore.IsCoreItem(blob, off)) continue;
                    if (CharacterCore.ItemFlagValue(blob, off) >= 0x2A00) continue;
                    int code = CharacterCore.ItemCode(blob, off);
                    if (code == 0) continue;
                    CharacterCore.AppendItemRecord(records, name, accountIndex, 7, code);
                }
            }
        }
        catch (Exception ex) { _log.Warn($"[{Name}] RestoreItem skip: {ex.Message}"); }
        return true;
    }
}
