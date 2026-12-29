using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using System.Text;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CCharacterList (实装 2026-09-05)。IDA 还原自原版 sub_14001F380 (head=0x01, 无 sub):
///   请求: [12..22]=AccountID, [24..31]=AccountIndex(i64)
///   流程: 无行则 INSERT AccountCharacter(Id) → 读槽位 → 同步 Character.Name 回 GameIDn
///         → CreacteCharacterLimit 每日重置(DATEDIFF≠0 → CreateCount=0,Date=GETDATE(),原版无 WHERE)
///         → 逐槽: SELECT cLevel,Class,Inventory,CtlCode,PkLevel → 96B 记录
///   回包 48B 头 + N×96B 记录:
///     [32]=MoveCnt [34..35]=ExtClass [36]=ExtWarehouse [40..43]=CreateCount [44]=记录数
///     记录: [0]槽位 [1..11]名 [12..13]cLevel+MasterLevel [14]Class [15]CtlCode
///           [16..75]装备12槽×5B(b0,b1,b7,b8,b9; 核心物品槽=FF×5)
///           [76]G_Status [77..87]名副本 [90]PkLevel [92..93]coreItemIndex(i16,-1) [94]coreItemLevel
///   已知待对拍: [33]/[37..39]/[45..47] 原版为未初始化栈值,置 0。
/// </summary>
internal sealed class CCharacterListHandler : IDataHandler
{
    public byte Head => 0x01;
    public byte? SubHead => null;
    public string Name => "CCharacterList(0x01)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CCharacterListHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 32) { _log.Warn($"[{Name}] too short"); return; }
        GbkInit.Ensure();

        string account = CharacterCore.ReadStr(req, 12, 11);
        long accountIndex = BitConverter.ToInt64(req, 24);

        int moveCnt = -1, extClass = -1, extWarehouse = -1, createCount = 0;
        string[] gameIds = new string[10];
        long[] indices = new long[10];
        var records = new List<byte[]>();

        try
        {
            using var conn = _db.Create();

            // 1) 无行补行(原版: SELECT Id WHERE AccountIndex → INSERT(Id))
            bool hasRow;
            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                cmd.CommandText = "SELECT Id FROM AccountCharacter WHERE AccountIndex=?";
                cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.BigInt) { Value = accountIndex });
                var r = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                hasRow = r is not null && r is not DBNull;
            }
            if (!hasRow)
            {
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "INSERT INTO AccountCharacter (Id) VALUES (?)";
                cmd.Parameters.Add(new OdbcParameter("@id", OdbcType.VarChar) { Value = account });
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            // 2) 读槽位
            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                cmd.CommandText = "SELECT * FROM AccountCharacter WHERE AccountIndex=?";
                cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.BigInt) { Value = accountIndex });
                using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    moveCnt = (int)CharacterCore.ColI64(reader, "MoveCnt", -1);
                    extClass = (int)CharacterCore.ColI64(reader, "ExtClass", -1);
                    extWarehouse = (int)CharacterCore.ColI64(reader, "ExtWarehouse", -1);
                    for (int i = 0; i < 10; i++)
                    {
                        gameIds[i] = CharacterCore.ColStr(reader, $"GameID{i + 1}");
                        indices[i] = CharacterCore.ColI64(reader, $"CharacterIndex_{i + 1}", -1);
                    }
                }
            }

            // 3) 名字同步: Character.Name → GameIDn
            for (int i = 0; i < 10; i++)
            {
                if (string.IsNullOrEmpty(gameIds[i]) || indices[i] == -1) continue;
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "SELECT Name FROM Character WHERE CharacterIndex=?";
                cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.BigInt) { Value = indices[i] });
                var r = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                if (r is null || r is DBNull) { gameIds[i] = string.Empty; continue; }
                string cname = Convert.ToString(r) ?? string.Empty;
                if (!string.Equals(cname, gameIds[i], StringComparison.OrdinalIgnoreCase))
                {
                    using var up = (OdbcCommand)conn.CreateCommand();
                    up.CommandText = $"UPDATE AccountCharacter SET GameID{i + 1}=? WHERE AccountIndex=? AND CharacterIndex_{i + 1}=?";
                    up.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = cname });
                    up.Parameters.Add(new OdbcParameter("@a", OdbcType.BigInt) { Value = accountIndex });
                    up.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = indices[i] });
                    await up.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
                gameIds[i] = cname;
            }

            // 4) CreacteCharacterLimit 每日重置(原版 DATEDIFF≠0 → 无 WHERE 全表重置,1:1 复刻)
            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                cmd.CommandText = "SELECT DATEDIFF(DAY, (SELECT DATE FROM CreacteCharacterLimit WHERE AccountIndex=?), GETDATE())";
                cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.BigInt) { Value = accountIndex });
                var r = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                if (r is not null && r is not DBNull && Convert.ToInt64(r) != 0)
                {
                    using var up = (OdbcCommand)conn.CreateCommand();
                    up.CommandText = "UPDATE CreacteCharacterLimit SET CreateCount=0,Date=GETDATE()";
                    await up.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
            }
            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                cmd.CommandText = "SELECT CreateCount FROM CreacteCharacterLimit WHERE AccountIndex=?";
                cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.BigInt) { Value = accountIndex });
                var r = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                if (r is not null && r is not DBNull) createCount = Convert.ToInt32(r);
            }

            // 5) 逐槽建 96B 记录
            for (int i = 0; i < 10; i++)
            {
                if (string.IsNullOrEmpty(gameIds[i]) || indices[i] == -1) continue;
                byte[] inv;
                int cLevel, cls, ctlCode, pkLevel;
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT cLevel,Class,Inventory,CtlCode,PkLevel FROM Character WHERE CharacterIndex=?";
                    cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.BigInt) { Value = indices[i] });
                    using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) continue;
                    cLevel = (int)CharacterCore.ColI64(reader, "cLevel", -1);
                    cls = (int)CharacterCore.ColI64(reader, "Class", -1);
                    ctlCode = (int)CharacterCore.ColI64(reader, "CtlCode", -1);
                    pkLevel = (int)CharacterCore.ColI64(reader, "PkLevel", -1);
                    inv = reader.IsDBNull(reader.GetOrdinal("Inventory"))
                        ? new byte[5975]
                        : (byte[])reader["Inventory"];
                }
                if (inv.Length < 5975) Array.Resize(ref inv, 5975);

                var rec = new byte[96];
                rec[0] = (byte)i;
                WriteName(rec, 1, gameIds[i]);
                int masterLevel = 0;
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT MasterLevel FROM MasterSkillTree WHERE Name=?";
                    cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = gameIds[i] });
                    var r = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                    if (r is not null && r is not DBNull) masterLevel = Convert.ToInt32(r);
                }
                BinaryPrimitives.WriteInt16LittleEndian(rec.AsSpan(12, 2), (short)(cLevel + masterLevel));
                rec[14] = (byte)cls;
                rec[15] = (byte)ctlCode;

                // 装备 12 槽 × 5B; 第 8 槽(n7==7)做 WingCore 查询(serial=该槽 b3..b6)
                short coreIndex = -1; byte coreLevel = 0;
                for (int s = 0; s < 12; s++)
                {
                    int io_ = 25 * s;
                    int dst = 16 + 5 * s;
                    if (CharacterCore.IsCoreItem(inv, io_))
                    {
                        rec[dst] = rec[dst + 1] = rec[dst + 2] = rec[dst + 3] = rec[dst + 4] = 0xFF;
                    }
                    else
                    {
                        rec[dst] = inv[io_]; rec[dst + 1] = inv[io_ + 1]; rec[dst + 2] = inv[io_ + 7]; rec[dst + 3] = inv[io_ + 8]; rec[dst + 4] = inv[io_ + 9];
                    }
                    if (s == 7)
                    {
                        int serial = inv[181] | (inv[180] << 8) | (inv[179] << 16) | (inv[178] << 24);
                        using var cmd = (OdbcCommand)conn.CreateCommand();
                        cmd.CommandText = "SELECT coreItemIndex,coreItemLevel FROM WingCoreItem WHERE coreSerial=?";
                        cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.BigInt) { Value = (long)serial });
                        using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                        if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                        {
                            coreIndex = (short)CharacterCore.ColI64(reader, "coreItemIndex", -1);
                            coreLevel = (byte)CharacterCore.ColI64(reader, "coreItemLevel", 0);
                        }
                    }
                }
                byte gStatus = 0xFF;
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT G_Status FROM GuildMember WHERE Name=?";
                    cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = gameIds[i] });
                    var r = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                    if (r is not null && r is not DBNull) gStatus = Convert.ToByte(r);
                }
                rec[76] = gStatus;
                // 原版重叠写顺序(A/B 实测): 名字副本(只写 len+1 字节)→[86..89]=0→
                // coreIdx[92..93](v74.WORD6)/coreLvl[94]→PkLevel[90]
                WriteNamePartial(rec, 77, gameIds[i]);
                rec[86] = rec[87] = rec[88] = rec[89] = 0;
                BinaryPrimitives.WriteInt16LittleEndian(rec.AsSpan(92, 2), coreIndex);
                rec[94] = coreLevel;
                rec[90] = (byte)pkLevel;
                records.Add(rec);
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        // 回包
        var resp = BuildListFrame(req, moveCnt, extClass, extWarehouse, createCount, records);
        await connection.SendFrameAsDevsAsync(resp, 0x01, 0x00, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] Account={account} chars={records.Count} createCount={createCount} len={resp.Length}");
    }

    /// <summary>
    /// 0x01 回包：48B 头 + N×96B 记录。按原版 <c>sub_14001F380</c> :580-597 的头部写序复原：
    /// <code>
    /// [0]=0x38 [1..4]=总长 [5]=0xF9 [6..9]=0x00010000(⇒ sub@6=0, head@8=0x01)
    /// [10..11]=req[10..11] [12..19]=req[12..19] [20..23]=req[20..23] [24..31]=AccountIndex
    /// [32]=MoveCnt [33]=v78 [34..35]=ExtClass [36]=ExtWarehouse [37..38]=v79 [39]=v80
    /// [40..43]=CreateCount [44]=记录数 [45..46]=v81 [47]=v82   (v78/v79/v80/v81/v82 原版未初始化 ⇒ 0)
    /// 记录 0 起 @[48]，每条 96B。
    /// </code>
    /// ★ 2026-10-25（P1-4/T3）：<b>删掉旧实现 `resp[140]=0; resp[141]=0;` 的硬写。</b>
    ///   伪码里头部写序止于 [47]，[140]/[141] 恰是记录 0 的 `rec[92..93]` = coreItemIndex(i16)
    ///   （对照 :215 的 <c>WORD6(v74)</c> 与 :567 的 <c>*(_OWORD *)&amp;v57[n48 + 80]</c>）。
    ///   硬写会把这名的核心物品下标无条件抹成 0，GS 侧整条核心属性丢失；
    ///   旧注释里那次「原版 = 00 00」的实测，其样本本身就是 coreItemIndex=0。
    /// </summary>
    internal static byte[] BuildListFrame(byte[] req, int moveCnt, int extClass, int extWarehouse,
        int createCount, IReadOnlyList<byte[]> records)
    {
        int total = 48 + records.Count * 96;
        var resp = new byte[total];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), total);
        resp[5] = 0xF9; resp[6] = 0; resp[8] = 0x01;
        Array.Copy(req, 10, resp, 10, 2);
        Array.Copy(req, 12, resp, 12, 8);
        Array.Copy(req, 19, resp, 19, 4);
        Array.Copy(req, 24, resp, 24, 8);
        resp[32] = (byte)moveCnt;
        BinaryPrimitives.WriteInt16LittleEndian(resp.AsSpan(34, 2), (short)extClass);
        resp[36] = (byte)extWarehouse;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(40, 4), createCount);
        resp[44] = (byte)records.Count;
        for (int i = 0; i < records.Count; i++)
            records[i].CopyTo(resp, 48 + 96 * i);
        return resp;
    }

    private static void WriteName(byte[] buf, int off, string name)
    {
        GbkInit.Ensure();
        byte[] nb = Encoding.GetEncoding("GBK").GetBytes(name);
        Array.Clear(buf, off, 11);
        Array.Copy(nb, 0, buf, off, Math.Min(11, nb.Length));
    }

    /// <summary>原版 strcpy_s 语义: 只写 len+1 字节,不动后续(核心物品字段等保留)。</summary>
    private static void WriteNamePartial(byte[] buf, int off, string name)
    {
        GbkInit.Ensure();
        byte[] nb = Encoding.GetEncoding("GBK").GetBytes(name);
        int n = Math.Min(10, nb.Length);
        Array.Copy(nb, 0, buf, off, n);
        buf[off + n] = 0;
    }
}
