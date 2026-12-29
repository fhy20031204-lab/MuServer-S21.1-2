using System.Data.Odbc;
using System.Data.Common;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// WarehouseFamily (P0, 实装 2026-09-05)。IDA 还原自原版 sub_140066F60:
///   0x05 读: SELECT warehouse(Items 6000B, Money, pw) WHERE AccountIndex(a2+32)
///   回包 C2 6040B: Items(6000B) + Money(i32) + pw; 无记录 Items=0xFF 填充 Money=0 pw=0
///   自动建行: INSERT warehouse(AccountID,Money=0,EndUseDate=getdate(),DbVersion=3) + Items 全 0xFF
///
/// <para><b>sub 分派（原版 sub_1400296E0 case 5，帧[6]）</b>：
/// <c>0x00</c> 读（上文，6040B 回帧）· <c>0x30</c> 写（Items/Money → warehouse 或 ExtWarehouse(Number≠0)，
/// 随后无条件写 warehouse.pw，<b>不回帧</b>）· <c>0x40</c> 罚金（只写不回帧）；其余 sub 原版 <c>return 1</c> ⇒ 丢帧。
/// 三个 sub 由 <c>DataServerHost</c> 注册为精确键，<b>不再有 0x05 的 head 级通配</b>。</para>
///
/// <para><b>sub=0x40 罚金支（第九十六轮补，2026-09-25）</b>：主分发器 <c>sub_1400296E0</c> 的
/// <c>case 5</c> 按 帧[6] 二级分派 —— sub==0x40 走罚金支（GS 侧来源 = Lua
/// <c>GDWareHouseReducePenaltyMoney</c> 的 40B 帧，见 S21-GameServer LuaCalcHostApi）：
/// <c>SELECT Money FROM warehouse WHERE AccountIndex=帧[32..39]</c> →
/// <c>新Money = rate(帧[24..27]) × Money / 100</c>（乘法 int 回绕、除法**无符号**；&lt;1 归 0）→
/// <c>UPDATE warehouse SET Money=新Money</c>，<b>无回帧</b>（原版 handler 直接收尾 return 1）。
/// 无行（SQLFetch = SQL_NO_DATA）⇒ 跳过 UPDATE。</para>
/// </summary>
internal sealed class WarehouseHandler : IDataHandler
{
    private readonly byte _sub;
    public byte Head => 0x05;
    public byte? SubHead => _sub;
    public string Name => "Warehouse(0x05/" + _sub.ToString("X2") + ")";

    private const int ItemsLen = 6000;

    /// <summary>0x05/0x30 最长读取偏移：AccountIndex i64@6040 ⇒ 至少 6048B。</summary>
    private const int SaveMinLength = 6048;

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public WarehouseHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _sub = sub; _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;

        // 原版 case 5：sub 0x30 是写支，先于读支分派（长度守卫 6048 才有 AccountIndex i64@6040）。
        if (_sub == 0x30)
        {
            if (packet.Length < SaveMinLength)
            {
                _log.Warn($"[{Name}] save too short: {packet.Length} < {SaveMinLength}");
                return;
            }
            await HandleSaveAsync(ParseSaveRequest(packet.ToArray()), cancellationToken).ConfigureAwait(false);
            return;
        }
        if (_sub != 0x00 && _sub != 0x40)
        {
            _log.Warn($"[{Name}] unhandled sub=0x{_sub:X2}; dropped (native case 5 returns 1)");
            return;
        }

        if (packet.Length < 40) { _log.Warn($"[{Name}] too short"); return; }
        byte[] b = packet.ToArray();

        // sub=0x40 罚金支（第九十六轮）：只写不回帧；与 sub=0 的读取支共用 head=0x05 分发位。
        if (_sub == 0x40)
        {
            await HandlePenaltyAsync(b, cancellationToken).ConfigureAwait(false);
            return;
        }

        long accountIndex = BitConverter.ToInt64(b, 32);
        // ★ 2026-10-24（P0-3，G2+G4 双证）：Number=req[24..27] 分流 —— 原版 FUN_140066F60
        //   （ds_all_functions.c:69040/69117-69224）：Number≠0 走 ExtWarehouse（pw 从主仓库另查）；
        //   探测无行 ⇒ INSERT 建行 + Items=0xFF ⇒ 回 **32B ack（[6]=0x01，回帧 sub=0x01）**，
        //   不是 6040B 数据帧。旧实现恒走主仓库 6040B ⇒ GS 开扩展仓拿到主仓库内容（数据串号）。
        int number = BitConverter.ToInt32(b, 24);

        try
        {
            using var conn = (DbConnection)_db.Create();
            // Intentional persistence hardening over the native statement sequence: keep the
            // existence check and two-step row initialization together. Serializable range
            // locking also prevents concurrent first opens from both creating the row.
            using var tx = conn.BeginTransaction(System.Data.IsolationLevel.Serializable);
            GbkInit.Ensure();
            string accountId = System.Text.Encoding.GetEncoding("GBK").GetString(b, 12, Math.Min(11, b.Length - 12)).TrimEnd('\0');

            // ① 行探测（原版 SELECT AccountID FROM <表> WHERE AccountIndex[ AND Number]）。
            bool rowExists;
            using (var probe = conn.CreateCommand())
            {
                probe.Transaction = tx;
                probe.CommandText = number == 0
                    ? "SELECT AccountID FROM warehouse WITH (UPDLOCK,HOLDLOCK) WHERE AccountIndex=?"
                    : "SELECT AccountID FROM ExtWarehouse WITH (UPDLOCK,HOLDLOCK) WHERE AccountIndex=? AND Number=?";
                AddP(probe, accountIndex, OdbcType.BigInt);
                if (number != 0) AddP(probe, number, OdbcType.Int);
                using var pr = await probe.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                rowExists = await pr.ReadAsync(cancellationToken).ConfigureAwait(false);
            }

            if (!rowExists)
            {
                // ② 建行支（原版 :69117-69151 主仓库 / :69205-69210 扩展仓）：INSERT + Items=0xFF，
                //    随后**不读内容**，直接回 32B ack（local_1802=0x50001 ⇒ [6]=0x01/[8]=0x05）。
                if (number == 0)
                {
                    using var ins = conn.CreateCommand();
                    ins.Transaction = tx;
                    ins.CommandText = "INSERT INTO warehouse (AccountID,Money,EndUseDate,DbVersion,AccountIndex) VALUES (?,0,getdate(),3,?)";
                    AddP(ins, accountId, OdbcType.VarChar);
                    AddP(ins, accountIndex, OdbcType.BigInt);
                    int insertRows = await ins.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                    if (insertRows == 0)
                    {
                        tx.Rollback();
                        _log.Warn($"[{Name}] create skipped acknowledgment: warehouse insert affected 0 rows AccountIndex={accountIndex}");
                        return;
                    }
                    using var upd = conn.CreateCommand();
                    upd.Transaction = tx;
                    upd.CommandText = "UPDATE warehouse SET Items=CONVERT(varbinary(6000),REPLICATE(char(0xFF),6000)) WHERE AccountIndex=?";
                    AddP(upd, accountIndex, OdbcType.BigInt);
                    int itemRows = await upd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                    if (itemRows == 0)
                    {
                        tx.Rollback();
                        _log.Warn($"[{Name}] create skipped acknowledgment: warehouse item initialization affected 0 rows AccountIndex={accountIndex}");
                        return;
                    }
                }
                else
                {
                    using var ins = conn.CreateCommand();
                    ins.Transaction = tx;
                    ins.CommandText = "INSERT INTO ExtWarehouse (AccountID,Money,Number,AccountIndex) VALUES (?,0,?,?)";
                    AddP(ins, accountId, OdbcType.VarChar);
                    AddP(ins, number, OdbcType.Int);
                    AddP(ins, accountIndex, OdbcType.BigInt);
                    int insertRows = await ins.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                    if (insertRows == 0)
                    {
                        tx.Rollback();
                        _log.Warn($"[{Name}] create skipped acknowledgment: ExtWarehouse insert affected 0 rows AccountIndex={accountIndex} Number={number}");
                        return;
                    }
                    using var upd = conn.CreateCommand();
                    upd.Transaction = tx;
                    upd.CommandText = "UPDATE ExtWarehouse SET Items=CONVERT(varbinary(6000),REPLICATE(char(0xFF),6000)) WHERE AccountIndex=? AND Number=?";
                    AddP(upd, accountIndex, OdbcType.BigInt);
                    AddP(upd, number, OdbcType.Int);
                    int itemRows = await upd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                    if (itemRows == 0)
                    {
                        tx.Rollback();
                        _log.Warn($"[{Name}] create skipped acknowledgment: ExtWarehouse item initialization affected 0 rows AccountIndex={accountIndex} Number={number}");
                        return;
                    }
                }
                tx.Commit();

                // 32B ack：[10..11]=req[10..11]、[12..22]=req[12..22]、[24..31]=req[32..39](AccountIndex)。
                var ack = new byte[32];
                ack[0] = 0x38;
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(ack.AsSpan(1, 4), 32);
                ack[5] = 0xF9; ack[6] = 0x01; ack[8] = 0x05;
                if (b.Length >= 23) Array.Copy(b, 10, ack, 10, 13);   // req[10..22] → ack[10..22]
                if (b.Length >= 40) Array.Copy(b, 32, ack, 24, 8);    // req[32..39] → ack[24..31]
                await connection.SendFrameAsDevsAsync(ack, 0x05, 0x01, cancellationToken).ConfigureAwait(false);
                _log.Info($"[{Name}] created row AccountIndex={accountIndex} Number={number} → 32B ack (sub=0x01)");
                return;
            }
            // ③ 有行：读内容。主仓库支 SELECT Items,Money,pw；扩展仓支 SELECT Items,Money（ExtWarehouse）
            //    + 另查 SELECT pw FROM warehouse（原版 :69340，pw 恒取主仓库）。
            byte[] items;
            int money;
            int pw;
            bool contentRow;
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                if (number == 0)
                {
                    cmd.CommandText = "SELECT Items, Money, pw FROM warehouse WHERE AccountIndex=?";
                    AddP(cmd, accountIndex, OdbcType.BigInt);
                }
                else
                {
                    cmd.CommandText = "SELECT Items, Money FROM ExtWarehouse WHERE AccountIndex=? AND Number=?";
                    AddP(cmd, accountIndex, OdbcType.BigInt);
                    AddP(cmd, number, OdbcType.Int);
                }
                using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    contentRow = true;
                    items = reader.IsDBNull(0) ? new byte[0] : (byte[])reader[0];
                    money = reader.IsDBNull(1) ? 0 : Convert.ToInt32(reader[1]);
                    pw = number == 0
                        ? (reader.FieldCount > 2 && !reader.IsDBNull(2) ? Convert.ToInt16(reader[2]) : (short)0)
                        : 0;
                }
                else
                {
                    // 内层无行（行存在但内容读不到）：Items=0xFF、Money=0、pw=0（原版 :69160/:69270）。
                    contentRow = false;
                    items = System.Linq.Enumerable.Repeat((byte)0xFF, 6000).ToArray();
                    money = 0; pw = 0;
                }
            }
            if (number != 0 && contentRow)
            {
                // 扩展仓支：pw 从主仓库取（原版 :69348-69380）。
                using var pwCmd = conn.CreateCommand();
                pwCmd.Transaction = tx;
                pwCmd.CommandText = "SELECT pw FROM warehouse WHERE AccountIndex=?";
                AddP(pwCmd, accountIndex, OdbcType.BigInt);
                using var pr = await pwCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                pw = await pr.ReadAsync(cancellationToken).ConfigureAwait(false)
                    ? (pr.IsDBNull(0) ? 0 : Convert.ToInt16(pr[0]))
                    : 0;
            }
            if (items.Length == 0)
            {
                items = System.Linq.Enumerable.Repeat((byte)0xFF, 6000).ToArray();
            }
            tx.Commit();

            // 0x38 帧 6040B(2026-09-06 实机 diff 校准, 与原版仅 2 字节差异修正):
            //   头10 + 会话区[10..31](GS号+Account+AccountIndex) + Items(6000B)@32 + Money(4)@6032 + pw(2)@6036
            var resp = new byte[6040];
            resp[0] = 0x38;
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), resp.Length);
            resp[5] = 0xF9; resp[6] = 0x00; resp[8] = 0x05;
            if (b.Length >= 33) Array.Copy(b, 10, resp, 10, 22);
            // Native warehouse replies place the request's AccountIndex at [24..31]. The
            // SQL key is req[32..39]; SessionStore is connection-scoped and can be stale.
            if (b.Length >= 40) Array.Copy(b, 32, resp, 24, 8);
            Array.Copy(items, 0, resp, 32, Math.Min(6000, items.Length));
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(6032, 4), money);
            System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(resp.AsSpan(6036, 2), (short)pw);
            await connection.SendFrameAsDevsAsync(resp, 0x05, 0x00, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] read AccountIndex={accountIndex} Number={number} items={items.Length} money={money} pw={pw}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    /// <summary>
    /// 0x05/0x30 写支的请求切片（纯数据载体，供台架钉偏移）。
    /// 偏移逐项取原版 <c>sub_1400296E0</c> case 5 写支：
    /// Items 6000B@23 · Money i32@6024 · pw i32@6028 · Number i32@6032 · AccountIndex i64@6040。
    /// </summary>
    internal readonly record struct SaveRequest(byte[] Items, int Money, int Pw, int Number, long AccountIndex);

    /// <summary>
    /// 0x05/0x30 纯解析函数：只按上述偏移切片，不碰 DB、不改入参。
    /// 长度守卫（≥6048）由 <see cref="HandleAsync"/> 负责。
    /// </summary>
    internal static SaveRequest ParseSaveRequest(byte[] req)
    {
        var items = new byte[ItemsLen];
        Array.Copy(req, 23, items, 0, ItemsLen);
        return new SaveRequest(
            items,
            BitConverter.ToInt32(req, 6024),
            BitConverter.ToInt32(req, 6028),
            BitConverter.ToInt32(req, 6032),
            BitConverter.ToInt64(req, 6040));
    }

    /// <summary>
    /// 0x05/0x30 写支（原版 case 5 / sub==48）：
    /// ① <c>SQLBindParameter(Items, 6000B)</c> + <c>UPDATE warehouse SET Items=?,Money=? WHERE AccountIndex=?</c>；
    /// ② <c>Number(v3+6032) != 0</c> 时改走 <c>UPDATE ExtWarehouse SET Items=?,Money=? WHERE AccountIndex=? AND Number=?</c>；
    /// ③ **无条件** <c>UPDATE warehouse SET pw=? WHERE AccountIndex=?</c>（原版 ExtWarehouse 支后同样执行）；
    /// ④ 写支不回帧（伪码 <c>goto LABEL_182</c> → 只关游标/释放 stmt）。
    /// </summary>
    private async Task HandleSaveAsync(SaveRequest request, CancellationToken cancellationToken)
    {
        try
        {
            using var conn = (DbConnection)_db.Create();
            // Intentional persistence hardening: native writes are separate statements; commit
            // the item/money and password fields together so either the full save lands or none does.
            using var tx = conn.BeginTransaction();

            int itemsRows;
            if (request.Number != 0)
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE ExtWarehouse SET Items=?,Money=? WHERE AccountIndex=? AND Number=?";
                AddBinary(cmd, request.Items);
                AddP(cmd, request.Money, OdbcType.Int);
                AddP(cmd, request.AccountIndex, OdbcType.BigInt);
                AddP(cmd, request.Number, OdbcType.Int);
                itemsRows = await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE warehouse SET Items=?,Money=? WHERE AccountIndex=?";
                AddBinary(cmd, request.Items);
                AddP(cmd, request.Money, OdbcType.Int);
                AddP(cmd, request.AccountIndex, OdbcType.BigInt);
                itemsRows = await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            if (itemsRows == 0)
            {
                tx.Rollback();
                _log.Warn($"[{Name}] save skipped password update: no warehouse row AccountIndex={request.AccountIndex} Number={request.Number}");
                return;
            }

            int pwRows;
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE warehouse SET pw=? WHERE AccountIndex=?";
                AddP(cmd, request.Pw, OdbcType.Int);
                AddP(cmd, request.AccountIndex, OdbcType.BigInt);
                pwRows = await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            if (pwRows == 0)
            {
                tx.Rollback();
                _log.Warn($"[{Name}] save rolled back: password update affected 0 rows AccountIndex={request.AccountIndex}");
                return;
            }
            tx.Commit();

            _log.Info($"[{Name}] save AccountIndex={request.AccountIndex} Number={request.Number} " +
                      $"Money={request.Money} pw={request.Pw} itemsLen={request.Items.Length} " +
                      $"itemsRows={itemsRows} pwRows={pwRows}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] save db error: {ex.Message}");
        }
    }

    private async Task HandlePenaltyAsync(byte[] b, CancellationToken cancellationToken)
    {
        long accountIndex = BitConverter.ToInt64(b, 32);
        int rate = BitConverter.ToInt32(b, 24);
        try
        {
            using var conn = (DbConnection)_db.Create();
            using var tx = conn.BeginTransaction(System.Data.IsolationLevel.Serializable);
            int? current;
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "SELECT Money FROM warehouse WITH (UPDLOCK,HOLDLOCK) WHERE AccountIndex=?";
                AddP(cmd, accountIndex, OdbcType.BigInt);
                using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                // 原版：sub_140061E40(...) && SQLFetch(...) != SQL_NO_DATA(100) 才进 UPDATE ⇒ 无行即跳过。
                current = await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
                    ? (reader.IsDBNull(0) ? 0 : Convert.ToInt32(reader[0]))
                    : null;
            }

            if (current is null)
            {
                tx.Commit();
                _log.Warn($"[{Name}] penalty: no warehouse row for AccountIndex={accountIndex}; skip (native same)");
                return;
            }

            int newMoney = ComputePenaltyMoney(rate, current.Value);
            using var upd = conn.CreateCommand();
            upd.Transaction = tx;
            upd.CommandText = "UPDATE warehouse SET Money=? WHERE AccountIndex=?";
            AddP(upd, newMoney, OdbcType.Int);
            AddP(upd, accountIndex, OdbcType.BigInt);
            await upd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            tx.Commit();
            _log.Info($"[{Name}] penalty AccountIndex={accountIndex} rate={rate} money={current} -> {newMoney}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] penalty db error: {ex.Message}");
        }
    }

    /// <summary>
    /// 罚金算式（原版 sub_1400296E0 case 5 / sub=0x40 支逐式复刻）：
    /// <c>v12 = (uint)(rate * money) / 100u; if (v12 &lt; 1) v12 = 0;</c>
    /// —— 乘法按 int 回绕（C 同语义），除法**无符号**，<c>&lt;1 归 0</c> 在乘除之后判。
    /// <para>★ <b>变异留档（第九十六轮）</b>：摘除 <c>&lt;1 → 0</c> 钳 ⇒ 变异**首跑 GREEN（等价变异）** ——
    /// 在「回绕 + 无符号除」下商最大 42949672（永不为负），钳只在商恰为 0 时触发而那时除法已返 0
    /// ⇒ <b>原版这行钳在无符号语义下是死代码</b>（第 78 轮「语义等价变异」同族）。
    /// 保留它只为逐式忠实；<b>不主张它是有效覆盖增量</b>。</para>
    /// </summary>
    internal static int ComputePenaltyMoney(int rate, int money)
    {
        int product = unchecked(rate * money);
        int divided = (int)((uint)product / 100u);
        return divided < 1 ? 0 : divided;
    }

    private static void AddP(DbCommand cmd, object v, OdbcType t) =>
        cmd.Parameters.Add(new OdbcParameter("@" + Guid.NewGuid().ToString("N").Substring(0, 8), t) { Value = v });

    private static void AddBinary(DbCommand cmd, byte[] value) =>
        cmd.Parameters.Add(new OdbcParameter("@" + Guid.NewGuid().ToString("N").Substring(0, 8), OdbcType.Binary, ItemsLen)
        {
            Value = value,
        });
}
