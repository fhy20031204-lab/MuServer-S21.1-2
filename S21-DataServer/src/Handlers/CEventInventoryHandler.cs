using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CEventInventory (0xE7/0x02) — 2026-10-24 按 FUN_14000d580 函数体重写
/// （修复 F1 P1-8：旧实现新旧名读反、无 20B 回帧、AccountCharacter 双槽无条件 UPDATE）。
/// 2026-10-25 P1-2 补完：第二步 <c>FUN_14000eb70</c> 主体（<c>[BattleCore].[dbo].Character</c>
/// 整行 34 列 INSERT + UPDATE Name）已实装，见 <see cref="BattleCoreCharacterCopy"/>；
/// ServerCode 实参由「推断 u16@12」改为**反汇编取证的 u16@38**（见下文 0x14000D5DC 锚点）。
///
/// 请求：[12..15] 回显段 · AccountID=str@16（WHERE Id / AccountID 键）· 旧名=str@27（迁移源行键）
/// · ServerCode=u16@38（BattleCoreInfo 键，<b>取证偏移</b>）。
///
/// 原版流程（函数体逐段）：
///  1. FUN_14000e8e0 空槽探测：SELECT GameID1,GameID2 FROM [BattleCore].[dbo].AccountCharacter WHERE Id=account；
///     atoi(GameID1)==0 → 槽 1，否则 atoi(GameID2)==0 → 槽 2，都占 → 返回 2（SQL 失败同落 2）→ 回帧。
///  2. FUN_14000eb70（BattleCoreCopyCharacterInfo）整支 —— 见 <see cref="BattleCoreCharacterCopy"/>：
///     2a. SELECT Name FROM [BattleCore].[dbo].BattleCoreInfo
///         WHERE AccountID=@16 AND UBFName=@27 AND ServerCode=u16@38 → 拷 Name(≤10 字节) 为**改名目标值**
///         （全局 DAT_1401b63e0）；无行/失败 → 返回 4 → 回帧。
///     2b. SELECT * FROM Character WHERE AccountID=@16 AND Name=@27 → 无行 → 返回 5 → 回帧；
///         有行 → 按列名逐列取值装配 34 列 → INSERT INTO [BattleCore].[dbo].Character（整行；
///         Inventory/MagicList/Quest/EffectList 四列为二进制参数，绑定序 = 原版 1..4）。
///     2c. UPDATE [BattleCore].[dbo].Character SET Name=改名目标 WHERE AccountID=@16 AND Name=@27。
///  3. 六表迁移：INSERT INTO [BattleCore].[dbo].T SELECT * FROM T WHERE Name=旧名；UPDATE … SET Name=新名。
///     各表失败码（原版 local_38）：EventInventory=6、MuunInventory=7、PentagramJewel=8（另有
///     SQLFetch==100=源无行即失败）、OptionData=9、MasterSkillTree=12、EnhanceSkillTree=11。
///     任一失败 → 立即回帧，不再迁移后续表。
///  4. AccountCharacter：DAT_1401b63eb==1 → UPDATE SET GameID1=新名 WHERE Id=account；==2 → GameID2；
///     都不是 → 结果码 10（死代码支，保留判形）。
///  5. 回帧恒发 20B（0x00E70002）：[12..15]=req[12..15] 回显、[16]=结果码（0=成功）；
///     [10..11]/[17..19] 原版栈残留 → 主侧 0。
/// </summary>
internal sealed class CEventInventoryHandler : IDataHandler
{
    public byte Head => 0xE7;
    public byte? SubHead => 0x02;
    public string Name => "CEventInventory(0xE7/02)";

    /// <summary>迁移表与其失败码（原版逐表 if (exec==0) local_38=码 → 回帧）。</summary>
    private static readonly (string Table, byte FailCode)[] Tables =
    {
        ("EventInventory", 6),
        ("MuunInventory", 7),
        ("PentagramJewel", 8),
        ("OptionData", 9),
        ("MasterSkillTree", 12),
        ("EnhanceSkillTree", 11),
    };

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CEventInventoryHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        if (packet.Length < 38) { _log.Warn($"[{Name}] too short"); return; }
        byte[] b = packet.ToArray();

        // 回帧 20B：[12..15] 回显无条件先写（原版 local_3c 在进入业务前已落帧）
        var resp = new byte[20];
        resp[0] = 0x38;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), 20);
        resp[5] = 0xF9; resp[6] = 0x02; resp[8] = 0xE7;
        Buffer.BlockCopy(b, 12, resp, 12, 4);

        // 三要素全部来自请求绝对偏移（取证见 BattleCoreCharacterCopy 类注释的反汇编锚点）
        var ctx = BattleCoreCharacterCopy.ReadRequestContext(b);
        string account = ctx.AccountId;   // @16：原版 WHERE Id='%s' / AccountID='%s' 键
        string oldName = ctx.Name;        // @27：原版迁移源行键 WHERE Name='%s'
        ushort serverCode = ctx.ServerCode;   // @38：**取证**（旧实现按 u16@12 推断 → 现纠正）

        int result = await MigrateAsync(ctx, cancellationToken).ConfigureAwait(false);
        resp[16] = (byte)result;
        try
        {
            await connection.SendFrameAsDevsAsync(resp, 0xE7, 0x02, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] send error: {ex.Message}");
        }
        _log.Info($"[{Name}] migrate {account} {oldName} -> BattleCore ServerCode={serverCode} result={result}");
    }

    /// <summary>FUN_14000d580 主体。返回值 = 原版 local_38 结果码（0=成功）。</summary>
    private async Task<int> MigrateAsync(BattleCoreCharacterCopy.RequestContext ctx, CancellationToken ct)
    {
        string account = ctx.AccountId;
        string oldName = ctx.Name;
        try
        {
            using var conn = _db.Create();

            // ── 1. FUN_14000e8e0：空槽探测（atoi(列值)==0 视为空闲，非数字串 atoi=0 —— 照抄原版判定）
            //   ★2026-10-25（P2-3 订正）：原版三态是**区分的**，旧实现把 SQL 失败也混成 2：
            //     ① SQL 执行失败（sub_140061E40 返回 0）⇒ 原版 :22 n2=1 ⇒ **回 1**；
            //     ② 无行（列未绑定/列计数 0）⇒ 走 :64 的 uVar7=2 ⇒ 回 2；
            //     ③ GameID1 空 ⇒ DAT_1401b63eb=1（全局槽位）回 0；GameID1 占+GameID2 空 ⇒ 槽位 2 回 0；
            //        双槽均占 ⇒ 回 2（:108-109 之后 n2=2 支）。
            //     （原版 :89-90 的 uVar7=3 支要求「GameID1 先占后空」的自相矛盾重查，静态不可达 ⇒ 不建模。）
            int slot = 0;
            try
            {
                using (var probe = (OdbcCommand)conn.CreateCommand())
                {
                    probe.CommandText = "SELECT GameID1,GameID2 FROM [BattleCore].[dbo].AccountCharacter WHERE Id=?";
                    AddP(probe, account, OdbcType.VarChar);
                    using var reader = await probe.ExecuteReaderAsync(ct).ConfigureAwait(false);
                    if (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        if (Atoi(reader, 0) == 0)
                        {
                            slot = 1;
                        }
                        else if (Atoi(reader, 1) == 0)
                        {
                            slot = 2;
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // 原版 :16-23：SQL 执行失败 ⇒ n2=1（日志 "[BattleCore][BattleCoreCheckHaveData][Error]
                //   Account[%s] No Have Information" 同向）—— 不是 2，也不是静默。
                _log.Warn($"[{Name}] slot probe SQL failed → result 1（原版 :22 n2=1）: {ex.Message}");
                return 1;
            }

            if (slot == 0)
            {
                return 2;   // 无行 / 双槽均占 —— 原版 e8e0 落点均为 2
            }

            // ── 2. FUN_14000eb70 整支：BattleCoreInfo 改名值 + Character 整行 34 列 INSERT + UPDATE Name
            BattleCoreCharacterCopy.CopyOutcome copy =
                await BattleCoreCharacterCopy.ExecuteAsync(conn, ctx, _log, Name, ct).ConfigureAwait(false);
            if (copy.Result != 0)
            {
                return copy.Result;   // 4 = BattleCoreInfo 无行；5 = 源 Character 无行
            }

            string newName = copy.NewName;
            if (newName.Length == 0)
            {
                // 原版缺列/空名 → 全局缓冲清零后继续（SET Name='' 落库），照抄不早退
                _log.Warn($"[{Name}] BattleCoreInfo.Name empty for {account}/{oldName}");
            }

            // ── 3. 六表迁移：INSERT SELECT + UPDATE 改名，逐表失败码见 Tables
            foreach (var (table, failCode) in Tables)
            {
                try
                {
                    using var ins = (OdbcCommand)conn.CreateCommand();
                    ins.CommandText =
                        $"INSERT INTO [BattleCore].[dbo].{table} SELECT * FROM {table} WHERE Name=?";
                    AddP(ins, oldName, OdbcType.VarChar);
                    await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    if (table == "PentagramJewel")
                    {
                        // 原版 PentagramJewel 在 INSERT 后多一道 SQLFetch==100 判定（源无行=失败）
                        using var chk = (OdbcCommand)conn.CreateCommand();
                        chk.CommandText = "SELECT 1 FROM PentagramJewel WHERE Name=?";
                        AddP(chk, oldName, OdbcType.VarChar);
                        using var r = await chk.ExecuteReaderAsync(ct).ConfigureAwait(false);
                        if (!await r.ReadAsync(ct).ConfigureAwait(false))
                        {
                            return failCode;
                        }
                    }
                }
                catch (Exception ex)
                {
                    _log.Warn($"[{Name}] {table} insert error: {ex.Message}");
                    return failCode;
                }

                try
                {
                    using var upd = (OdbcCommand)conn.CreateCommand();
                    upd.CommandText =
                        $"UPDATE [BattleCore].[dbo].{table} SET Name=? WHERE Name=?";
                    AddP(upd, newName, OdbcType.VarChar);
                    AddP(upd, oldName, OdbcType.VarChar);
                    await upd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    // 原版 UPDATE 结果不判（仅执行），此处只记日志不改变结果码
                    _log.Warn($"[{Name}] {table} rename error: {ex.Message}");
                }
            }

            // ── 4. AccountCharacter 空槽落名（原版 DAT_1401b63eb 判 1/2，slot==0 已在第 1 步早退）
            try
            {
                using var acc = (OdbcCommand)conn.CreateCommand();
                acc.CommandText =
                    $"UPDATE [BattleCore].[dbo].AccountCharacter SET GameID{slot}=? WHERE Id=?";
                AddP(acc, newName, OdbcType.VarChar);
                AddP(acc, account, OdbcType.VarChar);
                await acc.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _log.Warn($"[{Name}] AccountCharacter error: {ex.Message}");
            }

            return 0;
        }
        catch (Exception ex)
        {
            // 探测支的 SQL 失败已在上面的专用 catch 里按原版 :22 回 1；此处只兜
            // **后续阶段**（eb70 复制 / 六表迁移 / AccountCharacter 落名）的未预期异常。
            // 原版对应落点各有其码（4=BattleCoreInfo 无行 · 5=源 Character 无行 · 10=槽位全局无效 ·
            // 11·12=逐表失败），能映射的都已映射；映射不了的按 2 落（探测语义的最接近失败码）。
            _log.Warn($"[{Name}] db error: {ex.Message}");
            return 2;
        }
    }

    /// <summary>原版 atoi 判定：非数字/NULL → 0（"已占用字符名" 也会被判 0 —— 原版语义照抄，不做"修正"）。</summary>
    private static int Atoi(System.Data.Common.DbDataReader reader, int ordinal)
    {
        if (reader.IsDBNull(ordinal))
        {
            return 0;
        }

        return BattleCoreCharacterCopy.Atoi(Convert.ToString(reader[ordinal]));
    }

    private static void AddP(OdbcCommand cmd, object v, OdbcType t) =>
        cmd.Parameters.Add(new OdbcParameter("@" + Guid.NewGuid().ToString("N").Substring(0, 8), t) { Value = v });
}

/// <summary>
/// <c>FUN_14000eb70</c>（BattleCoreCopyCharacterInfo）等价物 —— 0xE7/02 写支（`FUN_14000d580` 第二步）
/// 的唯一调用点。<c>BattleCore.dbo.Character</c> 整行 34 列 INSERT + UPDATE Name 在此实装（P1-2）。
///
/// <para><b>① ServerCode 实参取证（一手反汇编，非推断）</b> —— 反编译里
/// <c>local_38 = FUN_14000eb70();</c> 实参被 Hex-Rays 全吞，从镜像
/// <c>S21\_s21_re\dumps\DataServer\process_28680\140000000.DataServer.exe</c>（映像基址 0x140000000，
/// 节区 VA==RawOffset，恒等映射）反汇编 <c>FUN_14000d580</c> 调用点取得：</para>
/// <code>
/// 14000D594  8b 42 0c              mov  eax, [rdx+0xc]          ; 回显 dword = pkt[12..15]
/// 14000D597  4c 8d 6a 10           lea  r13, [rdx+0x10]         ; r13 = pkt+16（AccountID）
/// 14000D5C1  e8 1a 13 00 00        call 0x14000e8e0             ; 第一步空槽探测
/// 14000D5DC  44 0f b7 4f 26        movzx r9d, word [rdi+0x26]   ; ★ a4 = ServerCode = u16 @ pkt+38
/// 14000D5E4  48 89 b4 24 80 00 00 00  mov [rsp+0x80], rsi          ; 非参数（被调方保存 rsi）
/// 14000D5EC  48 8d 77 1b           lea  rsi, [rdi+0x1b]         ; a3 = pkt+27（旧名 Name）
/// 14000D5F0  4c 8b c6              mov  r8, rsi                 ; a3 入参 r8
/// 14000D5F3  44 89 7c 24 20        mov  [rsp+0x20], r15d        ; a5 = 槽位 param_3（第 5 实参，栈传）
/// 14000D5F8  e8 73 15 00 00        call 0x14000eb70             ; → rcx=a1(DB 上下文) rdx=r13
/// </code>
/// <para>即 <c>eb70(a1, pkt+16, pkt+27, (u16)pkt[38], 槽位)</c>。与帧布局自洽：AccountID 占 16..26、
/// Name 占 27..37、ServerCode 紧接 38..39 —— 三个字段首尾相接，无填充。全镜像交叉引用扫描
/// （E8 rel32 全量 + 8 字节直接指针）确认 <c>FUN_14000eb70</c> **只有一个调用点** = 0x14000D5F8。</para>
///
/// <para><b>② 34 列清单</b>（列序 = 原版 INSERT 列序 = VALUES 实参序；伪码 <c>ds_all_functions.c:884-917</c>；
/// "源行"= 2b 步 <c>SELECT * FROM Character</c> 的结果集，取值方式照抄原版「列名 stricmp + atoi/atof/hex 解码」）：</para>
/// <code>
///  # | 列名           | 绑定类型        | 值来源（请求偏移 / 源行列名 + 解析）        | 原版变量
/// ---+----------------+-----------------+---------------------------------------------+-------------------
///  1 | AccountID      | VarChar         | 请求绝对偏移 16（a2，GBK ≤11B）             | a2
///  2 | Name           | VarChar         | 请求绝对偏移 27（a3，GBK ≤11B）             | a3
///  3 | cLevel         | Int  (u16 截断) | 源行 cLevel   atoi →(short)                 | v126 ← v12
///  4 | Class          | TinyInt (u8)    | 源行 Class    atoi →(sbyte)                 | v125 ← v14
///  5 | LevelUpPoint   | Int             | 源行 LevelUpPoint                           | v127 ← v17
///  6 | Experience     | Int             | 源行 Experience                             | v128 ← v20
///  7 | Strength       | Int             | 源行 Strength                               | v130 ← v23
///  8 | Dexterity      | Int             | 源行 Dexterity                              | v131 ← v26
///  9 | Vitality       | Int             | 源行 Vitality                               | v132 ← v29
/// 10 | Energy         | Int             | 源行 Energy                                 | v133 ← v32
/// 11 | Leadership     | Int             | 源行 Leadership                             | v134 ← v35
/// 12 | Inventory      | VarBinary(5975) | 源行 Inventory    hex 解码 5975B   ★参数 1   | rgbValue
/// 13 | MagicList      | VarBinary(246)  | 源行 MagicList    hex 解码 246B    ★参数 2   | rgbValue_1
/// 14 | Money          | Int             | 源行 Money                                  | v129 ← v50
/// 15 | Life           | Real            | 源行 Life   atof →(int)→f32                 | v135
/// 16 | MaxLife        | Real            | 源行 MaxLife 同上                           | v136
/// 17 | Mana           | Real            | 源行 Mana    同上                           | v137
/// 18 | MaxMana        | Real            | 源行 MaxMana 同上                           | v138
/// 19 | BP             | Real            | 源行 BP      同上                           | v139
/// 20 | MaxBP          | Real            | 源行 MaxBP   同上                           | v140
/// 21 | Shield         | Real            | 源行 Shield  同上                           | v72
/// 22 | MaxShield      | Real            | 源行 MaxShield 同上                         | v51（重赋）
/// 23 | MapNumber      | Int  (u16 截断) | 源行 MapNumber  atoi →(short)               | v143 ← v77
/// 24 | MapPosX        | TinyInt (u8)    | 源行 MapPosX    atoi →(sbyte)               | v144 ← v80
/// 25 | MapPosY        | TinyInt (u8)    | 源行 MapPosY    atoi →(sbyte)               | v145 ← v83
/// 26 | MapDir         | TinyInt (u8)    | 源行 MapDir     atoi →(sbyte)               | v146 ← v86
/// 27 | PkCount        | Int             | 源行 PkCount                                | v147 ← v89
/// 28 | PkLevel        | Int             | 源行 PkLevel                                | v148 ← v92
/// 29 | PkTime         | Int             | 源行 PkTime                                 | v149 ← v95
/// 30 | Quest          | VarBinary(50)   | 源行 Quest        hex 解码 50B     ★参数 3   | rgbValue_2
/// 31 | EffectList     | VarBinary(1008) | 源行 EffectList   hex 解码 1008B   ★参数 4   | rgbValue_3
/// 32 | FruitAddPoint  | Int  (u16 截断) | 源行 FruitAddPoint atoi →(short)            | v153 ← v109
/// 33 | FruitSubPoint  | Int  (u16 截断) | 源行 FruitSubPoint atoi →(short)            | v154 ← v112
/// 34 | ExtInventory   | TinyInt (u8)    | 源行 ExtInventory  atoi →(sbyte)            | v156 ← v115
/// </code>
/// <para><b>读而不入源行列（4 列，原版读了但值弃用，本实现不读 —— 无可观测差异）</b>：
/// <c>InventoryCoint</c>（feature-45 门控内才读，v159）、<c>CtlCode</c>（v150）、
/// <c>RuudMoney</c>（v157）、<c>GiftNewbiesStatus</c>（v158）。故源行实读 36 列 = 32 列入表 + 4 列弃用，
/// 再加 AccountID/Name 两列（来自请求）凑成 34。</para>
///
/// <para><b>③ 缺列/空值语义照抄</b>：atoi 路径列缺失 → -1（再按 u16/u8 截断：cLevel/MapNumber/Fruit*
/// → 65535，Class/MapPos*/MapDir/ExtInventory → 255）；列存在但 NULL → 空串 → atoi=0；
/// atof 路径列缺失 → <c>dword_1400A1C9C</c> = <b>-1.0f</b>（镜像取值 0x000080BF 实测）；
/// blob 列缺失/NULL → 全 0 缓冲（原版先 memset 再解码）。
/// 浮点列另有原版怪癖：<c>(float)(int)atof(...)</c> —— 先截断成整数再转 float，照抄不"修正"。</para>
///
/// <para><b>④ 参数绑定序</b>：原版 4 个 <c>?</c> 依次占 12/13/30/31 列位，绑定序号 1=Inventory
/// （ColumnSize 0x1757=5975）、2=MagicList（0xF6=246）、3=Quest（0x32=50）、4=EffectList
/// （0x3F0=1008），fCType=SQL_C_BINARY(-2)/fSqlType=SQL_VARBINARY(-3)。本实现按 34 列序整体
/// 参数化，四列的位次与原版逐一对应（<see cref="BlobBindings"/> 自测钉死）。</para>
/// </summary>
internal static class BattleCoreCharacterCopy
{
    // ===== 请求绝对偏移（0x14000D5DC..0x14000D5F8 反汇编取证，见类注释 ①） =====
    internal const int AccountOffset = 16;      // lea r13,[rdx+0x10]
    internal const int NameOffset = 27;         // lea rsi,[rdi+0x1b]
    internal const int ServerCodeOffset = 38;   // movzx r9d, word [rdi+0x26]
    internal const int NameMaxBytes = 10;       // BattleCoreInfo.Name strncpy_s(dst,0xB,src,0xA)

    /// <summary>34 列名，顺序 = 原版 INSERT 列序；自测逐字钉死，<b>改动即写坏库</b>。</summary>
    internal static readonly string[] Columns =
    {
        "AccountID", "Name", "cLevel", "Class", "LevelUpPoint", "Experience", "Strength", "Dexterity",
        "Vitality", "Energy", "Leadership", "Inventory", "MagicList", "Money", "Life", "MaxLife", "Mana",
        "MaxMana", "BP", "MaxBP", "Shield", "MaxShield", "MapNumber", "MapPosX", "MapPosY", "MapDir",
        "PkCount", "PkLevel", "PkTime", "Quest", "EffectList", "FruitAddPoint", "FruitSubPoint", "ExtInventory",
    };

    internal const int ColumnCount = 34;

    /// <summary>每列的取值种类（与 <see cref="Columns"/> 同长同序）—— 决定解析方式与绑定类型。</summary>
    internal static readonly ColumnKind[] Kinds =
    {
        ColumnKind.Text, ColumnKind.Text,   // 1 AccountID, 2 Name（来自请求）
        ColumnKind.U16, ColumnKind.U8,      // 3 cLevel, 4 Class
        ColumnKind.Int, ColumnKind.Int, ColumnKind.Int, ColumnKind.Int, ColumnKind.Int, ColumnKind.Int, // 5..10
        ColumnKind.Int,                     // 11 Leadership
        ColumnKind.Blob, ColumnKind.Blob,   // 12 Inventory, 13 MagicList
        ColumnKind.Int,                     // 14 Money
        ColumnKind.Float, ColumnKind.Float, ColumnKind.Float, ColumnKind.Float,  // 15..18
        ColumnKind.Float, ColumnKind.Float, ColumnKind.Float, ColumnKind.Float,  // 19..22
        ColumnKind.U16,                     // 23 MapNumber
        ColumnKind.U8, ColumnKind.U8, ColumnKind.U8,                             // 24..26
        ColumnKind.Int, ColumnKind.Int, ColumnKind.Int,                          // 27..29
        ColumnKind.Blob, ColumnKind.Blob,   // 30 Quest, 31 EffectList
        ColumnKind.U16, ColumnKind.U16,     // 32..33 Fruit*
        ColumnKind.U8,                      // 34 ExtInventory
    };

    /// <summary>blob 列长度（与 <see cref="Columns"/> 同长同序；非 blob 位为 0）。原版 ColumnSize 原值。</summary>
    internal static readonly int[] BlobSizes =
    {
        0, 0,             //  1 AccountID,  2 Name
        0, 0,             //  3 cLevel,     4 Class
        0, 0, 0, 0, 0, 0, //  5..10
        0,                // 11 Leadership
        5975, 246,        // 12 Inventory(0x1757), 13 MagicList(0xF6)
        0,                // 14 Money
        0, 0, 0, 0,       // 15..18 Life/MaxLife/Mana/MaxMana
        0, 0, 0, 0,       // 19..22 BP/MaxBP/Shield/MaxShield
        0,                // 23 MapNumber
        0, 0, 0,          // 24..26 MapPosX/MapPosY/MapDir
        0, 0, 0,          // 27..29 PkCount/PkLevel/PkTime
        50, 1008,         // 30 Quest(0x32), 31 EffectList(0x3F0)
        0, 0,             // 32..33 FruitAddPoint/FruitSubPoint
        0,                // 34 ExtInventory
    };

    /// <summary>原版 4 个 ? 的绑定序：(绑定序号, 列名, 字节长, 在 34 列中的 1-based 位次)。</summary>
    internal static readonly (int BindOrder, string Column, int Size, int Column1Based)[] BlobBindings =
    {
        (1, "Inventory", 5975, 12),
        (2, "MagicList", 246, 13),
        (3, "Quest", 50, 30),
        (4, "EffectList", 1008, 31),
    };

    /// <summary>原版按名读取但**不入表**的源行列（值弃用；本实现不读，仅作文档与自测锚点）。</summary>
    internal static readonly string[] ReadButUnused =
    {
        "InventoryCoint", "CtlCode", "RuudMoney", "GiftNewbiesStatus",
    };

    /// <summary>原版 <c>atoi</c> 列缺失哨兵：u16 截断列（cLevel/MapNumber/Fruit*）。</summary>
    internal const int MissingU16 = 0xFFFF;   // -1 → (unsigned __int16)

    /// <summary>原版 <c>atoi</c> 列缺失哨兵：u8 截断列（Class/MapPos*/MapDir/ExtInventory）。</summary>
    internal const int MissingU8 = 0xFF;      // -1 → (unsigned __int8)

    /// <summary>原版 atof 列缺失默认值 <c>dword_1400A1C9C</c> = 0x000080BF = -1.0f（镜像实测）。</summary>
    internal const float MissingFloat = -1.0f;

    /// <summary>原版 INSERT 语句（列名逐字，参数全为 ?）。</summary>
    internal static readonly string InsertSql =
        "INSERT INTO [BattleCore].[dbo].Character (" + string.Join(",", Columns) + ") VALUES (" +
        string.Join(",", System.Linq.Enumerable.Repeat("?", ColumnCount)) + ")";

    /// <summary>原版 UPDATE Name 语句（参数序：改名目标、AccountID、旧名）。</summary>
    internal const string UpdateNameSql =
        "UPDATE [BattleCore].[dbo].Character SET Name=? WHERE AccountID=? AND Name=?";

    /// <summary>2a 步：BattleCoreInfo 取改名目标值。</summary>
    internal const string SelectTargetNameSql =
        "SELECT Name FROM [BattleCore].[dbo].BattleCoreInfo WHERE AccountID=? AND UBFName=? AND ServerCode=?";

    /// <summary>2b 步：源行（本库 Character）整行 —— 原版就是 <c>SELECT *</c>，按列名取值。</summary>
    internal const string SelectSourceRowSql = "SELECT * FROM Character WHERE AccountID=? AND Name=?";

    /// <summary>请求三要素（纯函数抽取，自测直接断言偏移）。</summary>
    internal readonly record struct RequestContext(string AccountId, string Name, ushort ServerCode);

    /// <summary>FUN_14000eb70 返回码：0=成功 / 4=BattleCoreInfo 无行 / 5=源 Character 无行。</summary>
    internal readonly record struct CopyOutcome(int Result, string NewName);

    /// <summary>请求 → (AccountID@16, Name@27, ServerCode=u16@38)。短帧时 ServerCode 取 0（防溢申报）。</summary>
    internal static RequestContext ReadRequestContext(byte[] req)
    {
        string account = CharacterCore.ReadStr(req, AccountOffset, 11);
        string name = CharacterCore.ReadStr(req, NameOffset, 11);
        ushort serverCode = req.Length >= ServerCodeOffset + 2
            ? BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(ServerCodeOffset, 2))
            : (ushort)0;
        return new RequestContext(account, name, serverCode);
    }

    /// <summary>
    /// 纯函数：请求三要素 + 源行取值委托 → 34 列装配结果（无 DB、无副作用，自测主入口）。
    /// <paramref name="cell"/> 返回列的**原始文本**：null = 列缺失（原版 stricmp 找不到列名），
    /// "" = 列存在但 NULL / 空（原版缓冲区的 C 串首字节 0）。
    /// </summary>
    internal static BattleCoreCharacterRow Assemble(string account, string name, Func<string, string?> cell)
    {
        ArgumentNullException.ThrowIfNull(cell);
        var values = new object[ColumnCount];
        for (int i = 0; i < ColumnCount; i++)
        {
            values[i] = Kinds[i] switch
            {
                // 1 AccountID / 2 Name 来自请求（不读源行：原版这两列是 printf 的 '%s' 实参，非列名查找）
                ColumnKind.Text => Columns[i] == "AccountID" ? account : name,
                ColumnKind.Int => IntCol(cell, Columns[i]),
                ColumnKind.U16 => U16Col(cell, Columns[i]),
                ColumnKind.U8 => U8Col(cell, Columns[i]),
                ColumnKind.Float => FloatCol(cell, Columns[i]),
                ColumnKind.Blob => BlobCol(cell, Columns[i], BlobSizes[i]),
                _ => throw new InvalidOperationException("unknown column kind"),
            };
        }
        return new BattleCoreCharacterRow(account, name, values);
    }

    /// <summary>
    /// FUN_14000eb70 全支：2a 取改名值 → 2b 读源行 + INSERT 34 列 → 2c UPDATE Name。
    /// 返回码照抄原版（INSERT/UPDATE 的 exec 结果原版本就不判，这里只记日志不改变返回码）。
    /// </summary>
    internal static async Task<CopyOutcome> ExecuteAsync(
        IDbConnection conn, RequestContext ctx, ServerLog log, string tag, CancellationToken ct)
    {
        // ── 2a SELECT Name FROM [BattleCore].[dbo].BattleCoreInfo WHERE AccountID/UBFName/ServerCode
        string newName;
        using (var info = (OdbcCommand)conn.CreateCommand())
        {
            info.CommandText = SelectTargetNameSql;
            info.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = ctx.AccountId });
            info.Parameters.Add(new OdbcParameter("@u", OdbcType.VarChar) { Value = ctx.Name });
            info.Parameters.Add(new OdbcParameter("@sc", OdbcType.Int) { Value = (int)ctx.ServerCode });
            using var reader = await info.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                return new CopyOutcome(4, string.Empty);   // "[BattleCoreCopyCharacterInfo][BattleCore][Error] Not Exist"
            }
            newName = ReadName10(reader, 0);
        }

        // ── 2b SELECT * FROM Character WHERE AccountID=? AND Name=? → 无行 = 5；有行 → 装配 34 列
        BattleCoreCharacterRow row;
        using (var src = (OdbcCommand)conn.CreateCommand())
        {
            src.CommandText = SelectSourceRowSql;
            src.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = ctx.AccountId });
            src.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = ctx.Name });
            using var reader = await src.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                return new CopyOutcome(5, newName);   // "[BattleCoreCopyCharacterInfo][Normal][Error] Not Exist"
            }
            // 委托在 reader 打开期间逐列求值（列缺失 → null，NULL → 空串），与原版列名 stricmp 语义一致
            row = Assemble(ctx.AccountId, ctx.Name, column => CellText(reader, column));
        }

        // ── 2b' INSERT INTO [BattleCore].[dbo].Character：整行 34 列，绑定序 = 列序（原版 4 个 ? 位次不变）
        try
        {
            using var ins = (OdbcCommand)conn.CreateCommand();
            ins.CommandText = InsertSql;
            for (int i = 0; i < ColumnCount; i++)
            {
                OdbcType type = OdbcTypeOf(Kinds[i]);
                OdbcParameter p = Kinds[i] == ColumnKind.Blob
                    ? new OdbcParameter("@" + Columns[i], type, BlobSizes[i]) { Value = row.Values[i] }
                    : new OdbcParameter("@" + Columns[i], type) { Value = row.Values[i] };
                ins.Parameters.Add(p);
            }
            await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // 原版 sub_140061E40 的返回值不判 → 失败也继续走 2c（照抄，不提前返回）
            log.Warn($"[{tag}] Character INSERT error: {ex.Message}");
        }

        // ── 2c UPDATE [BattleCore].[dbo].Character SET Name=改名目标 WHERE AccountID/旧名
        try
        {
            using var upd = (OdbcCommand)conn.CreateCommand();
            upd.CommandText = UpdateNameSql;
            upd.Parameters.Add(new OdbcParameter("@new", OdbcType.VarChar) { Value = newName });
            upd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = ctx.AccountId });
            upd.Parameters.Add(new OdbcParameter("@old", OdbcType.VarChar) { Value = ctx.Name });
            await upd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            log.Warn($"[{tag}] Character rename error: {ex.Message}");
        }

        return new CopyOutcome(0, newName);
    }

    /// <summary>按列名读原始文本：列缺失 → null；NULL → ""；否则驱动给出的字符串。</summary>
    internal static string? CellText(IDataRecord reader, string column)
    {
        int ordinal;
        try
        {
            ordinal = reader.GetOrdinal(column);
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException)
        {
            return null;                 // 列不存在（原版 stricmp 找不到 → 走哨兵分支）
        }
        return reader.IsDBNull(ordinal) ? string.Empty : Convert.ToString(reader.GetValue(ordinal)) ?? string.Empty;
    }

    /// <summary>列种类 → ODBC 绑定类型（Int 覆盖 int 与 u16 截断列；Real 对应原版 %f 的 double 实参）。</summary>
    internal static OdbcType OdbcTypeOf(ColumnKind kind) => kind switch
    {
        ColumnKind.Text => OdbcType.VarChar,
        ColumnKind.Int => OdbcType.Int,
        ColumnKind.U16 => OdbcType.Int,
        ColumnKind.U8 => OdbcType.TinyInt,
        ColumnKind.Float => OdbcType.Real,
        ColumnKind.Blob => OdbcType.VarBinary,
        _ => throw new InvalidOperationException("unknown column kind"),
    };

    // ---- 取值原语（逐条照抄原版解析语义） ----

    /// <summary>atoi 路径：列缺失 → -1；否则 atoi（前导空白/符号/连续数字，其余截断）。</summary>
    internal static int IntCol(Func<string, string?> cell, string column) =>
        cell(column) is { } text ? Atoi(text) : -1;

    /// <summary>atoi → <c>__int16</c> → <c>unsigned __int16</c>（列缺失 = -1 → 0xFFFF）。</summary>
    internal static int U16Col(Func<string, string?> cell, string column) =>
        cell(column) is { } text ? (ushort)(short)Atoi(text) : MissingU16;

    /// <summary>atoi → <c>char</c>（signed）→ <c>unsigned __int8</c>（列缺失 = -1 → 0xFF）。</summary>
    internal static int U8Col(Func<string, string?> cell, string column) =>
        cell(column) is { } text ? (byte)(sbyte)Atoi(text) : MissingU8;

    /// <summary>atof → <c>(int)</c> → <c>float</c>（原版 <c>(float)v135</c>；列缺失 = atof 默认 -1.0f）。</summary>
    internal static float FloatCol(Func<string, string?> cell, string column) =>
        cell(column) is { } text ? (float)(int)Atof(text) : (float)(int)MissingFloat;

    /// <summary>hex 解码进定长缓冲（列缺失/NULL → 全 0；先清零再按 hex 对写，越界截断）。</summary>
    internal static byte[] BlobCol(Func<string, string?> cell, string column, int size)
    {
        var buffer = new byte[size];
        if (cell(column) is { } text)
        {
            DecodeHex(text, buffer);
        }
        return buffer;
    }

    /// <summary>
    /// 原版 <c>atoi</c>：跳过前导空白（isspace 子集）、可选 '+'/'-'、连续十进制数字，其余截断；
    /// 无数字 → 0。按 int 语义回绕（与原版 32 位 int 累加一致）。
    /// </summary>
    internal static int Atoi(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        int i = 0;
        while (i < text.Length && (text[i] == ' ' || text[i] == '\t' || text[i] == '\r' || text[i] == '\n'
                                   || text[i] == '\f' || text[i] == '\v'))
        {
            i++;
        }
        int sign = 1;
        if (i < text.Length && (text[i] == '+' || text[i] == '-'))
        {
            if (text[i] == '-') sign = -1;
            i++;
        }
        unchecked
        {
            int value = 0;
            while (i < text.Length && text[i] >= '0' && text[i] <= '9')
            {
                value = value * 10 + (text[i] - '0');
                i++;
            }
            return sign * value;
        }
    }

    /// <summary>原版 <c>atof</c>：同 atoi 的整形部分 + 小数部分 + 可选十进制指数；无数字 → 0。</summary>
    internal static double Atof(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0.0;
        int i = 0;
        while (i < text.Length && (text[i] == ' ' || text[i] == '\t' || text[i] == '\r' || text[i] == '\n'
                                   || text[i] == '\f' || text[i] == '\v'))
        {
            i++;
        }
        int sign = 1;
        if (i < text.Length && (text[i] == '+' || text[i] == '-'))
        {
            if (text[i] == '-') sign = -1;
            i++;
        }
        double value = 0.0;
        while (i < text.Length && text[i] >= '0' && text[i] <= '9')
        {
            value = value * 10 + (text[i] - '0');
            i++;
        }
        if (i < text.Length && text[i] == '.')
        {
            i++;
            double scale = 0.1;
            while (i < text.Length && text[i] >= '0' && text[i] <= '9')
            {
                value += (text[i] - '0') * scale;
                scale *= 0.1;
                i++;
            }
        }
        if (i < text.Length && (text[i] == 'e' || text[i] == 'E'))
        {
            int save = i;
            i++;
            int expSign = 1;
            if (i < text.Length && (text[i] == '+' || text[i] == '-'))
            {
                if (text[i] == '-') expSign = -1;
                i++;
            }
            int exp = 0;
            bool any = false;
            while (i < text.Length && text[i] >= '0' && text[i] <= '9')
            {
                exp = exp * 10 + (text[i] - '0');
                any = true;
                i++;
            }
            if (any)
            {
                value *= Math.Pow(10, expSign * exp);
            }
            else
            {
                i = save;
            }
        }
        return sign * value;
    }

    /// <summary>
    /// 原版 <c>sub_1400621D0</c>：输出先全 0，再对列文本按 hex 逐对解码——偶数下标=高 nibble、
    /// 奇数下标=低 nibble，直至 NUL/结尾/写满。nibble 公式照抄（c&lt;'A' 用 c-'0'，否则 c-'7'；
    /// 小写 a-f 因此产出 42..47 的"错值"，行为与原版一致，勿修正）。
    /// </summary>
    internal static void DecodeHex(string text, byte[] output)
    {
        Array.Clear(output, 0, output.Length);
        int pos = 0;
        for (int k = 0; k < text.Length; k++)
        {
            int c = (sbyte)(byte)text[k];
            if (c == 0) break;                       // C 串 NUL 终止
            int nib = c < 65 ? c - 48 : c - 55;
            if ((k & 1) == 0)
            {
                if (pos >= output.Length) break;
                output[pos] = (byte)(nib * 16);
            }
            else
            {
                if (pos >= output.Length) break;
                output[pos] |= (byte)nib;
                pos++;
            }
        }
    }

    /// <summary>原版 10 字节 + NUL 的名字拷贝（<c>strncpy_s(dst, 0xB, src, 0xA)</c>）。</summary>
    internal static string ReadName10(IDataRecord reader, int ordinal)
    {
        if (reader.IsDBNull(ordinal)) return string.Empty;
        string s = Convert.ToString(reader.GetValue(ordinal)) ?? string.Empty;
        return s.Length > NameMaxBytes ? s[..NameMaxBytes] : s;
    }
}

/// <summary>列值种类 —— 决定解析方式与 ODBC 绑定类型。</summary>
internal enum ColumnKind
{
    /// <summary>请求直取字符串（AccountID / Name）。</summary>
    Text,

    /// <summary>atoi → int（列缺失 -1）。</summary>
    Int,

    /// <summary>atoi → int16 → uint16（列缺失 0xFFFF）。</summary>
    U16,

    /// <summary>atoi → sbyte → byte（列缺失 0xFF）。</summary>
    U8,

    /// <summary>atof → (int) → float（列缺失 -1.0f）。</summary>
    Float,

    /// <summary>hex 解码进定长缓冲（列缺失/NULL 全 0）。</summary>
    Blob,
}

/// <summary>34 列装配结果：<see cref="Values"/> 与 <see cref="BattleCoreCharacterCopy.Columns"/> 同长同序。</summary>
internal sealed class BattleCoreCharacterRow
{
    internal BattleCoreCharacterRow(string accountId, string name, object[] values)
    {
        AccountId = accountId;
        Name = name;
        Values = values;
    }

    /// <summary>请求 @16。</summary>
    internal string AccountId { get; }

    /// <summary>请求 @27（INSERT 的 Name 列值，随后由 UPDATE 改成 BattleCoreInfo.Name）。</summary>
    internal string Name { get; }

    /// <summary>34 个列值，顺序 = 原版 INSERT 列序。</summary>
    internal object[] Values { get; }

    /// <summary>按列名取 0-based 位次（列名不在表内 → 抛，绝不静默返回 0）。</summary>
    internal static int IndexOf(string column)
    {
        int i = Array.IndexOf(BattleCoreCharacterCopy.Columns, column);
        if (i < 0) throw new ArgumentOutOfRangeException(nameof(column), column, "not a Character column");
        return i;
    }

    internal object Value(string column) => Values[IndexOf(column)];

    internal int Int(string column) => Convert.ToInt32(Value(column));

    internal float Float(string column) => Convert.ToSingle(Value(column));

    internal byte[] Blob(string column) => (byte[])Value(column);
}
