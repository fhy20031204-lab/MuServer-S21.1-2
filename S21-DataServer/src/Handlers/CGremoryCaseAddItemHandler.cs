using System.Buffers.Binary;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CGremoryCaseAddItemHandler (0xE5/0x03 发放物品入仓) — IDA sub_140047B90
/// + 原版标记值探针实证(2026-09-07, _e503_mark_out.txt)。
/// IGCN/MuEmu 参照: GremoryCaseItem 模型(Auth/GiftId/ExpireTime/GremoryStorage)语义一一对应。
///
/// 请求: [12..15]=回显dword [16..25]=Account(C串) [27..36]=Name(C串)
///   [38]=转换标志(==1 时领新序列号写回 ItemInfo[3..7] 大端 + 宠物类建 T_PetItem_Info)
///   [40]=StorageType [41]=RewardSource [43..67]=ItemInfo(25B) [68..69]=ItemID(u16)
///   [72..75]=ItemPeriodicTime(i32) [88..95]=ReceiveDate(i64) [96..103]=ExpireDate(i64)
///   [104..111]=AccountIndex(i64) [112..119]=CharacterIndex(i64)
/// 动作: EXEC GremoryCaseAddItem(11 参, ItemInfo 为绑定 blob)。
/// 回包定长 80B: [12..15]=req回显 [16]=ok标志(0=OK/1=EXEC失败) [17]=req[38]回显
///   [18..23]与[60..63]=原版栈填充(无写点，2026-11-04 `e5-03-add` 实测残 FF ⇒ 我方保持 0 且不进对拍窗口)
///   [24]=req[40] [25]=req[41] [26]=ItemGUID(SP结果,字节)
///   [27..51]=ItemInfo 回显(含转换) [52..55]=req[72..75] [56..59]=AuthCode(SP结果,i32；**原厂 SP 用 RAND() 取值 ⇒ 两侧必然不同，不可比**)
///   [64..71]=req[88..95] [72..79]=req[96..103]; 其余 0(原版未写, 掩码覆盖)。
/// </summary>
internal sealed class CGremoryCaseAddItemHandler : IDataHandler
{
    public byte Head => 0xE5;
    public byte? SubHead => 0x03;
    public string Name => "CGremoryCaseAddItem(0xE5/03)";

    private const int Len = 80;
    private const int ItemInfoSize = 25;

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CGremoryCaseAddItemHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] b = packet.ToArray();
        if (b.Length < 120) { _log.Warn($"[{Name}] too short {b.Length}"); return; }

        string acct = LoginChainUtil.ReadStr(b, 16, 11);
        string charName = LoginChainUtil.ReadStr(b, 27, 11);
        byte convertFlag = b[38];
        int itemId = BitConverter.ToUInt16(b, 68);

        try
        {
            using var conn = _db.Create();

            // StorageType 分支(原版 req[38]==1): 领新序列号(大端写回 ItemInfo[3..7]) + 宠物类建表
            if (convertFlag == 1)
            {
                long serial = await GetItemSerialAsync(conn, cancellationToken).ConfigureAwait(false);
                b[46] = (byte)(serial >> 24);
                b[47] = (byte)(serial >> 16);
                b[48] = (byte)(serial >> 8);
                b[49] = (byte)serial;
                if (IsPetItem(itemId))
                    await EnsurePetItemAsync(conn, serial, cancellationToken).ConfigureAwait(false);
                _log.Info($"[{Name}] convertFlag=1 serial={serial} itemId={itemId}");
            }

            byte[] itemInfo = new byte[ItemInfoSize];
            Array.Copy(b, 43, itemInfo, 0, ItemInfoSize);

            int itemGuid = -1, authCode = -1;
            bool ok = true;
            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                cmd.CommandText = "EXEC GremoryCaseAddItem ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?";
                cmd.Parameters.Add(new OdbcParameter("@acc", OdbcType.VarChar, 11) { Value = acct });
                cmd.Parameters.Add(new OdbcParameter("@nm", OdbcType.VarChar, 11) { Value = charName });
                cmd.Parameters.Add(new OdbcParameter("@ai", OdbcType.BigInt) { Value = BitConverter.ToInt64(b, 104) });
                cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = BitConverter.ToInt64(b, 112) });
                cmd.Parameters.Add(new OdbcParameter("@st", OdbcType.TinyInt) { Value = b[40] });
                cmd.Parameters.Add(new OdbcParameter("@rs", OdbcType.TinyInt) { Value = b[41] });
                cmd.Parameters.Add(new OdbcParameter("@id", OdbcType.Int) { Value = itemId });
                cmd.Parameters.Add(new OdbcParameter("@pt", OdbcType.Int) { Value = BitConverter.ToInt32(b, 72) });
                cmd.Parameters.Add(new OdbcParameter("@info", OdbcType.VarBinary, ItemInfoSize) { Value = itemInfo });
                cmd.Parameters.Add(new OdbcParameter("@rd", OdbcType.BigInt) { Value = BitConverter.ToInt64(b, 88) });
                cmd.Parameters.Add(new OdbcParameter("@ed", OdbcType.BigInt) { Value = BitConverter.ToInt64(b, 96) });
                try
                {
                    using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        for (int i = 0; i < reader.FieldCount; i++)
                        {
                            string cn = reader.GetName(i);
                            if (string.Equals(cn, "ItemGUID", StringComparison.OrdinalIgnoreCase)) itemGuid = reader.IsDBNull(i) ? -1 : Convert.ToInt32(reader[i]);
                            else if (string.Equals(cn, "AuthCode", StringComparison.OrdinalIgnoreCase)) authCode = reader.IsDBNull(i) ? -1 : Convert.ToInt32(reader[i]);
                        }
                    }
                }
                catch (Exception ex)
                {
                    ok = false;
                    _log.Warn($"[{Name}] EXEC failed: {ex.Message}");
                }
            }

            var resp = new byte[Len];
            resp[0] = 0x38;
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), Len);
            resp[5] = 0xF9; resp[6] = 0x03; resp[8] = 0xE5;
            if (b.Length >= 16) Array.Copy(b, 12, resp, 12, 4);      // [12..15]
            resp[16] = ok ? (byte)0 : (byte)1;
            resp[17] = convertFlag;                                   // [17] = req[38]
            // [18..23] 保持 0：伪码 `FUN_140047b90` 里 `local_87` 只占 [17]、`local_80` 起于 [24] ⇒ 这六位无写点。
            // 旧实现按「原版栈区恒定值」只填 [20..23]（把同一段的前两位留 0）——2026-11-04 的 `e5-03-add`
            // 真库对拍实测原版 [18..23] 与 [60..63] 整段残 `FF`、而 [10..11] 同段也残 `FF` ⇒ 与 D-10 同族，
            // 一律归零 + 出窗。
            resp[24] = b[40];                                         // StorageType
            resp[25] = b[41];                                         // RewardSource
            resp[26] = (byte)itemGuid;                                // ItemGUID 字节
            Array.Copy(itemInfo, 0, resp, 27, ItemInfoSize);          // [27..51]
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(52, 4), BitConverter.ToInt32(b, 72));
            BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(56, 4), authCode);
            BinaryPrimitives.WriteInt64LittleEndian(resp.AsSpan(64, 8), BitConverter.ToInt64(b, 88));
            BinaryPrimitives.WriteInt64LittleEndian(resp.AsSpan(72, 8), BitConverter.ToInt64(b, 96));
            await connection.SendFrameAsDevsAsync(resp, 0xE5, 0x03, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] added Account={acct} Name={charName} StorageType={b[40]} ItemID={itemId} GUID={itemGuid} Auth={authCode}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    /// <summary>EXEC WZ_GetItemSerial 领新序列号(原版 sub_140022D60 前半)。</summary>
    private async Task<long> GetItemSerialAsync(System.Data.IDbConnection conn, CancellationToken ct)
    {
        using var cmd = (OdbcCommand)conn.CreateCommand();
        cmd.CommandText = "EXEC WZ_GetItemSerial";
        var result = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return result is null or DBNull ? 0 : Convert.ToInt64(result);
    }

    /// <summary>宠物类 ItemID(6660/6661, 10487..10490, 10496): 无行则 INSERT T_PetItem_Info(原版 sub_140022D60 后半)。</summary>
    private static bool IsPetItem(int itemId) =>
        itemId is 6660 or 6661 or 10487 or 10488 or 10489 or 10490 or 10496;

    private async Task EnsurePetItemAsync(System.Data.IDbConnection conn, long serial, CancellationToken ct)
    {
        var dbConn = (System.Data.Common.DbConnection)conn;
        using var tx = dbConn.BeginTransaction();   // 查重+补行原子化，防同 serial 并发撞主键
        bool exists;
        using (var cmd = (System.Data.Common.DbCommand)conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT ItemSerial FROM T_PetItem_Info WITH (UPDLOCK,HOLDLOCK) WHERE ItemSerial=?";
            cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.BigInt) { Value = serial });
            using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            exists = await r.ReadAsync(ct).ConfigureAwait(false);
        }
        if (!exists)
        {
            using var cmd = (System.Data.Common.DbCommand)conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO T_PetItem_Info (ItemSerial,Pet_Level,Pet_Exp) VALUES (?,1,0)";
            cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.BigInt) { Value = serial });
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        tx.Commit();
    }
}
