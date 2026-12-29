using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using System.Text;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CCharacterSave (实装 2026-09-05)。IDA 还原自原版 sub_1400239D0 (head=0x30, 无 sub):
///   角色存档回写,原版为 printf 拼接 + ODBC blob 绑定,此处等价参数化:
///   请求字段(偏移=包内绝对):
///     [12..22]=AccountID [23..33]=Name
///     cLevel@34(u16) Class@36(u8) LevelUpPoint@40 Exp@44 Str@52 Dex@56 Vit@60 Ene@64 Lead@68 Money@48(09-07修正)
///     Lead@64 Money@68 Life@72 MaxLife@76 Mana@80 MaxMana@84 BP@88 MaxBP@92 Shield@96 MaxShield@100(f32)
///     Inventory@104(5975B) MagicList@6079(246B)
///     MapNumber@6326(u16) MapPosX@6328 MapPosY@6329 MapDir@6330
///     PkCount@6332 PkLevel@6336 PkTime@6340(i32)
///     Quest@6344(50B) EffectList@6398(1008B) FruitAddPoint@6394(u16) FruitSubPoint@6396(u16)
///     ExtInventory@7406(u8) ExtWarehouse@7407(u8) InventoryCoint@7408(1673B)
///     LastGateIndex@9084(i32) GiantMountType@9088(u8) GiantMountStatus@9089(u8)
///   UPDATE Character SET ... WHERE AccountID AND Name + UPDATE AccountCharacter SET ExtWarehouse
///   无回包(原版只执行 UPDATE)。
/// </summary>
internal sealed class CCharacterSaveHandler : IDataHandler
{
    public byte Head => 0x30;
    public byte? SubHead => null;
    public string Name => "CCharacterSave(0x30)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CCharacterSaveHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection cancellationToken2, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={cancellationToken2.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] b = packet.ToArray();
        // ★ 2026-10-25（P1-7 修复，取代 2026-10-24 P1-14 的「字段级零填充」取向）：
        //   原版 sub_1400239D0 无长度门（固定偏移裸读，越界是 UB）。上一轮为避免「整包丢弃」
        //   改成短帧字段级零填充照常入库 —— 但 40..9088B 的截断/坏帧会把 Inventory/MagicList/
        //   Life… 全写 0 ⇒ **整行清零**（比丢档更坏：丢档只丢进度，清零污染好行）。
        //   本轮回改文档 27 册 §五.2 的取向：**完整帧长度门 + 拒收/WARN** —— 不足消费下界 9090B
        //   （最后读取点 GiantMountStatus@9089 + 1）一律拒收不写库，坏帧不得静默污染数据行。
        //   ★2026-10-30：原版声明帧长已取证为 9092（GS sub_14034D990 Size=9092），门仍按消费下界判，
        //   否则原版的 9092 帧与只到 9090 的等价帧会被误拒。
        if (!IsCompleteSaveFrame(b.Length))
        {
            _log.Warn($"[{Name}] frame too short ({b.Length} < {CharacterSaveLayout.SaveConsumeLowerBound}) — "
                      + "截断/坏帧拒收（不写库）：完整帧长度门，见 P1-7");
            return;
        }
        CharacterSaveLayout.TryReadSaveTail(b, out var saveTail);
        if (b.Length < 40)
        {
            _log.Warn($"[{Name}] frame too short to identify account ({b.Length})");
            return;
        }
        GbkInit.Ensure();
        var gbk = Encoding.GetEncoding("GBK");

        string account = CharacterCore.ReadStr(b, 12, 11);
        string name = CharacterCore.ReadStr(b, 23, 11);

        // 越界安全读（原版裸读固定偏移；短帧 ⇒ 0，与「存垃圾」方向一致但不越界）。
        int I16(int off) => b.Length >= off + 2 ? b[off] | (b[off + 1] << 8) : 0;
        int I32(int off) => b.Length >= off + 4 ? (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(off, 4)) : 0;
        // ★ 2026-10-25（P1-4/T1）：原版 SQL 绑定是「整数 → 浮点」的**数值转换**，不是 IEEE 位模式重解释。
        //   锚：S12 GJSetCharacterInfo@1950 / S13 GDCharacterInfoSaveRecv@1691 的 SQL 参数是 `(float)Life`，
        //   而 GS 侧送来的就是 `(DWORD)lpObj->Life` 截断后的整数 ⇒ 落库值 = (float)int。
        //   旧实现 BitConverter.Int32BitsToSingle 把 0x0000012C(300) 读成 4.2E-43，八个字段全错。
        float F32(int off) => SqlRealFromInt(I32(off));
        byte B8(int off) => b.Length > off ? b[off] : (byte)0;
        byte[] Blob(int off, int len) =>
            b.Length >= off + len ? b[off..(off + len)] : (b.Length > off ? b[off..] : Array.Empty<byte>());

        try
        {
            using var conn = _db.Create();
            bool hasInventoryCoint = HasInventoryCoint(conn); // 原版 sub_1400239D0 feature-45 门只控 InventoryCoint
            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                string cointSet = hasInventoryCoint ? "InventoryCoint=?," : "";
                cmd.CommandText =
                    "UPDATE Character SET cLevel=?,Class=?,LevelUpPoint=?,Experience=?,Strength=?,Dexterity=?,Vitality=?," +
                    "Energy=?,Leadership=?,Inventory=?,MagicList=?,Money=?,Life=?,MaxLife=?,Mana=?,MaxMana=?,BP=?,MaxBP=?," +
                    "Shield=?,MaxShield=?,MapNumber=?,MapPosX=?,MapPosY=?,MapDir=?,PkCount=?,PkLevel=?,PkTime=?,Quest=?," +
                    "EffectList=?,FruitAddPoint=?,FruitSubPoint=?,ExtInventory=?," + cointSet +
                    "LastGateIndex=?,GiantMountType=?,GiantMountStatus=? WHERE AccountID=? AND Name=?";
                void P(object v, OdbcType t) =>
                    cmd.Parameters.Add(new OdbcParameter("@" + cmd.Parameters.Count, t) { Value = v });

                P(I16(34), OdbcType.Int);                 // cLevel
                P(B8(36), OdbcType.TinyInt);               // Class
                P(I32(40), OdbcType.Int);                 // LevelUpPoint
                P(I32(44), OdbcType.Int);                 // Experience
                P(I32(52), OdbcType.Int);                 // Strength   (09-07 落库 A/B 修正: 原版 52, 旧版 48 错位)
                P(I32(56), OdbcType.Int);                 // Dexterity  (原版 56)
                P(I32(60), OdbcType.Int);                 // Vitality   (原版 60)
                P(I32(64), OdbcType.Int);                 // Energy     (原版 64)
                P(I32(68), OdbcType.Int);                 // Leadership (原版 68)
                P(Blob(104, 5975), OdbcType.VarBinary);   // Inventory
                P(Blob(6079, 246), OdbcType.VarBinary);   // MagicList
                P(I32(48), OdbcType.Int);                 // Money      (09-07 落库 A/B 修正: 原版 48, 旧版 68 错位)
                P(F32(72), OdbcType.Real);                // Life
                P(F32(76), OdbcType.Real);                // MaxLife
                P(F32(80), OdbcType.Real);                // Mana
                P(F32(84), OdbcType.Real);                // MaxMana
                P(F32(88), OdbcType.Real);                // BP
                P(F32(92), OdbcType.Real);                // MaxBP
                P(F32(96), OdbcType.Real);                // Shield
                P(F32(100), OdbcType.Real);               // MaxShield
                P(I16(6326), OdbcType.Int);               // MapNumber
                P(B8(6328), OdbcType.TinyInt);             // MapPosX
                P(B8(6329), OdbcType.TinyInt);             // MapPosY
                P(B8(6330), OdbcType.TinyInt);             // MapDir
                P(I32(6332), OdbcType.Int);               // PkCount
                P(I32(6336), OdbcType.Int);               // PkLevel
                P(I32(6340), OdbcType.Int);               // PkTime
                P(Blob(6344, 50), OdbcType.VarBinary);    // Quest
                P(Blob(6398, 1008), OdbcType.VarBinary);  // EffectList
                P(I16(6394), OdbcType.Int);               // FruitAddPoint
                P(I16(6396), OdbcType.Int);               // FruitSubPoint
                P(B8(7406), OdbcType.TinyInt);             // ExtInventory
                if (hasInventoryCoint) P(Blob(7408, 1673), OdbcType.VarBinary); // InventoryCoint (列存在才写)
                P(saveTail.LastGateIndex, OdbcType.Int);          // feature-45 independent
                P(saveTail.GiantMountType, OdbcType.TinyInt);
                P(saveTail.GiantMountStatus, OdbcType.TinyInt);
                P(account, OdbcType.VarChar);
                P(name, OdbcType.VarChar);
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE AccountCharacter SET ExtWarehouse=? WHERE Id=?";
                cmd.Parameters.Add(new OdbcParameter("@e", OdbcType.TinyInt) { Value = B8(7407) });
                cmd.Parameters.Add(new OdbcParameter("@id", OdbcType.VarChar) { Value = account });
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            _log.Info($"[{Name}] saved Account={account} Name={name} cLevel={I16(34)} Map={I16(6326)} ExtWarehouse={B8(7407)}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    /// <summary>
    /// Life/Mana/BP/Shield 八个 REAL 字段的取值语义（纯函数，供台架断言）。
    /// <para>原版：SQL 里写 <c>(float)Life</c>，即「整数 → 浮点」数值转换。GS 侧早已把
    /// <c>lpObj-&gt;Life</c> 截成 <c>(DWORD)</c> 再落帧，所以这里收到的就是整数原值。
    /// <b>不是</b> IEEE 位模式重解释 —— 两者对 0x3F800000 这类位型会给出截然不同的值。</para>
    /// </summary>
    internal static float SqlRealFromInt(int raw) => raw;

    /// <summary>
    /// 0x30 完整帧长度门（纯函数，供台架断言；★2026-10-25 P1-7）。
    /// 原版 <c>sub_1400239D0</c> 无长度门、固定偏移裸读（最后读取点 <c>a1+9089</c>
    /// = GiantMountStatus）⇒ 消费下界 = 9090B；不足即截断/坏帧，拒收不写库
    /// （字段级零填充照常入库会把 Inventory/MagicList/Life… 整行写空，比丢档更坏）。
    /// 原版 GS 的声明帧长是 9092（<c>sub_14034D990</c> <c>Size = 9092</c>），门取下界而非它，
    /// 两种长度都放行 —— 见 <see cref="CharacterSaveLayout.SaveConsumeLowerBound"/>。
    /// </summary>
    internal static bool IsCompleteSaveFrame(int length) => length >= CharacterSaveLayout.SaveConsumeLowerBound;

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _cointCache = new();

    /// <summary>原版 feature-45 门控等价: InventoryCoint 列存在才启用该列(缓存探测结果)。</summary>
    private static bool HasInventoryCoint(IDbConnection conn)
    {
        return _cointCache.GetOrAdd(conn.ConnectionString, cs =>
        {
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME='Character' AND COLUMN_NAME='InventoryCoint'";
            var r = cmd.ExecuteScalar();
            return r is int i ? i > 0 : Convert.ToInt32(r) > 0;
        });
    }
}
