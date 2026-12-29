using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Handlers;

namespace MuServer.DataServer;

/// <summary>
/// 批 S 自检：P1-2 —— 0xE7/02 写支的 <c>BattleCore.dbo.Character</c> 整行 34 列 INSERT / UPDATE Name
/// （<see cref="BattleCoreCharacterCopy"/>）。
///
/// <para>断言面（全部纯内存，<b>不碰真 DB</b>）：</para>
/// <list type="number">
///   <item>34 列清单：列数、列名逐字、列序、无重复、首末列；</item>
///   <item>列种类表 / blob 长度表与列清单同长同序（blob 位次与长度逐一对应）；</item>
///   <item>原版 4 个 <c>?</c> 的绑定序（1=Inventory 5975、2=MagicList 246、3=Quest 50、
///    4=EffectList 1008）与它们在 34 列中的 1-based 位次 12/13/30/31；</item>
///   <item>请求偏移取证：AccountID@16、Name@27、<b>ServerCode=u16@38</b>（并反证旧推断 @12 不成立）；</item>
///   <item>构造假请求包 + 假源行 → 逐列断言 34 个值（含 u16/u8 截断、浮点 (int) 截断怪癖、blob hex 解码）；</item>
///   <item>缺列哨兵（-1 / 0xFFFF / 0xFF / -1.0f / 全 0 blob）与 NULL 语义（atoi("")=0、atof("")=0）；</item>
///   <item>INSERT / UPDATE / 两条 SELECT 语句形态与参数个数；</item>
///   <item>列种类 → ODBC 绑定类型映射。</item>
/// </list>
/// 由 <c>SelfTest.Run()</c> 调用（插在 <c>SelfTestBatchC.Run()</c> 之后）。
///
/// <para>★ 2026-11-04（D-03）：本批的「读而不入」四列集（<c>ReadButUnused</c>）**只描述 0xE7/02
/// BattleCore 整行复制**那 34 列，不是 0x04 选角回帧 <c>[7456..9129)</c> 的"非列区"依据。
/// 该四列集曾被 <c>gen_residue_9152.py</c> 跨路径套用去豁免 9152B 尾段 —— 已由 2026-11-03
/// 动态实测否定（feature45 门开时该窗口是 1673B 币栏列数据），生成器现只在门关组收窗。</para>
/// </summary>
internal static class SelfTestBatchS
{
    public static void Run()
    {
        VerifyColumnList();
        VerifyKindAndBlobTables();
        VerifyBlobBindingOrder();
        VerifyRequestOffsets();
        VerifyAssemblyFromRequestAndRow();
        VerifyMissingColumnSentinels();
        VerifyNullCellSemantics();
        VerifyHexDecode();
        VerifyAtoiAtof();
        VerifySqlShape();
        VerifyOdbcTypeMapping();
        VerifyReaderPath();
    }

    // ───────────────────────── 1. 34 列清单 ─────────────────────────

    /// <summary>
    /// 原版 INSERT 列序（<c>ds_all_functions.c:884-887</c> 的列名表逐字）：
    /// AccountID,Name,cLevel,Class,LevelUpPoint,Experience,Strength,Dexterity,Vitality,Energy,Leadership,
    /// Inventory,MagicList,Money,Life,MaxLife,Mana,MaxMana,BP,MaxBP,Shield,MaxShield,MapNumber,MapPosX,
    /// MapPosY,MapDir,PkCount,PkLevel,PkTime,Quest,EffectList,FruitAddPoint,FruitSubPoint,ExtInventory
    /// </summary>
    private static readonly string[] ExpectedColumns =
    {
        "AccountID", "Name", "cLevel", "Class", "LevelUpPoint", "Experience", "Strength", "Dexterity",
        "Vitality", "Energy", "Leadership", "Inventory", "MagicList", "Money", "Life", "MaxLife", "Mana",
        "MaxMana", "BP", "MaxBP", "Shield", "MaxShield", "MapNumber", "MapPosX", "MapPosY", "MapDir",
        "PkCount", "PkLevel", "PkTime", "Quest", "EffectList", "FruitAddPoint", "FruitSubPoint", "ExtInventory",
    };

    private static void VerifyColumnList()
    {
        string[] actual = BattleCoreCharacterCopy.Columns;

        Assert(BattleCoreCharacterCopy.ColumnCount == 34, "34 列: ColumnCount = 34");
        Assert(actual.Length == BattleCoreCharacterCopy.ColumnCount, "34 列: Columns 数组长度 = 34");
        Assert(ExpectedColumns.Length == 34, "34 列: 期望表自身长度 = 34（自测自洽）");

        for (int i = 0; i < ExpectedColumns.Length; i++)
        {
            Assert(actual[i] == ExpectedColumns[i], $"34 列: 第 {i + 1} 列 = {ExpectedColumns[i]}（实得 {actual[i]}）");
        }

        Assert(actual[0] == "AccountID" && actual[1] == "Name", "34 列: 首两列为 AccountID/Name（请求直取）");
        Assert(actual[11] == "Inventory" && actual[12] == "MagicList", "34 列: 12/13 = Inventory/MagicList");
        Assert(actual[29] == "Quest" && actual[30] == "EffectList", "34 列: 30/31 = Quest/EffectList");
        Assert(actual[33] == "ExtInventory", "34 列: 末列 = ExtInventory");

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string c in actual)
        {
            Assert(seen.Add(c), $"34 列: 列名不重复（{c}）");
        }

        Assert(BattleCoreCharacterCopy.ReadButUnused.Length == 4, "34 列: 读而不入 4 列");
        Assert(BattleCoreCharacterCopy.ReadButUnused[0] == "InventoryCoint"
               && BattleCoreCharacterCopy.ReadButUnused[1] == "CtlCode"
               && BattleCoreCharacterCopy.ReadButUnused[2] == "RuudMoney"
               && BattleCoreCharacterCopy.ReadButUnused[3] == "GiftNewbiesStatus",
            "34 列: 读而不入 = InventoryCoint/CtlCode/RuudMoney/GiftNewbiesStatus");
        foreach (string unused in BattleCoreCharacterCopy.ReadButUnused)
        {
            Assert(Array.IndexOf(actual, unused) < 0, $"34 列: {unused} 不得出现在 INSERT 列表里");
        }
    }

    // ───────────────────── 2. 种类表 / blob 长度表 ─────────────────────

    private static void VerifyKindAndBlobTables()
    {
        ColumnKind[] kinds = BattleCoreCharacterCopy.Kinds;
        int[] sizes = BattleCoreCharacterCopy.BlobSizes;

        Assert(kinds.Length == 34, "种类表: 长度 34");
        Assert(sizes.Length == 34, "blob 长度表: 长度 34");

        Assert(kinds[0] == ColumnKind.Text && kinds[1] == ColumnKind.Text, "种类表: 1/2 = Text（请求直取）");
        Assert(kinds[2] == ColumnKind.U16 && kinds[3] == ColumnKind.U8, "种类表: 3/4 = U16/U8（原版 int16/char 截断）");
        Assert(kinds[11] == ColumnKind.Blob && kinds[12] == ColumnKind.Blob, "种类表: 12/13 = Blob");
        Assert(kinds[14] == ColumnKind.Float && kinds[21] == ColumnKind.Float, "种类表: 15..22 全 Float");
        Assert(kinds[22] == ColumnKind.U16, "种类表: 23 MapNumber = U16");
        Assert(kinds[23] == ColumnKind.U8 && kinds[24] == ColumnKind.U8 && kinds[25] == ColumnKind.U8,
            "种类表: 24..26 MapPosX/MapPosY/MapDir = U8");
        Assert(kinds[29] == ColumnKind.Blob && kinds[30] == ColumnKind.Blob, "种类表: 30/31 = Blob");
        Assert(kinds[31] == ColumnKind.U16 && kinds[32] == ColumnKind.U16, "种类表: 32/33 Fruit* = U16");
        Assert(kinds[33] == ColumnKind.U8, "种类表: 34 ExtInventory = U8");

        int floatCount = 0, blobCount = 0, u16Count = 0, u8Count = 0;
        for (int i = 0; i < 34; i++)
        {
            if (kinds[i] == ColumnKind.Float) floatCount++;
            if (kinds[i] == ColumnKind.Blob) blobCount++;
            if (kinds[i] == ColumnKind.U16) u16Count++;
            if (kinds[i] == ColumnKind.U8) u8Count++;
            // blob 位长度必须非 0、非 blob 位长度必须为 0（防表错位）
            Assert(kinds[i] == ColumnKind.Blob ? sizes[i] > 0 : sizes[i] == 0,
                $"blob 长度表: 第 {i + 1} 列 {BattleCoreCharacterCopy.Columns[i]} 长度与种类一致");
        }

        Assert(floatCount == 8, "种类表: Float 列 8 个（Life/MaxLife/Mana/MaxMana/BP/MaxBP/Shield/MaxShield）");
        Assert(blobCount == 4, "种类表: Blob 列 4 个");
        Assert(u16Count == 4, "种类表: U16 列 4 个（cLevel/MapNumber/FruitAddPoint/FruitSubPoint）");
        Assert(u8Count == 5, "种类表: U8 列 5 个（Class/MapPosX/MapPosY/MapDir/ExtInventory）");
    }

    // ───────────────── 3. 原版 4 个 ? 的绑定序与位次 ─────────────────

    private static void VerifyBlobBindingOrder()
    {
        var binds = BattleCoreCharacterCopy.BlobBindings;
        Assert(binds.Length == 4, "绑定序: 4 个二进制参数");

        Assert(binds[0].BindOrder == 1 && binds[0].Column == "Inventory" && binds[0].Size == 5975 && binds[0].Column1Based == 12,
            "绑定序: 1 = Inventory 5975B @ 第 12 列（原版 0x1757）");
        Assert(binds[1].BindOrder == 2 && binds[1].Column == "MagicList" && binds[1].Size == 246 && binds[1].Column1Based == 13,
            "绑定序: 2 = MagicList 246B @ 第 13 列（原版 0xF6）");
        Assert(binds[2].BindOrder == 3 && binds[2].Column == "Quest" && binds[2].Size == 50 && binds[2].Column1Based == 30,
            "绑定序: 3 = Quest 50B @ 第 30 列（原版 0x32）");
        Assert(binds[3].BindOrder == 4 && binds[3].Column == "EffectList" && binds[3].Size == 1008 && binds[3].Column1Based == 31,
            "绑定序: 4 = EffectList 1008B @ 第 31 列（原版 0x3F0）");

        Assert(0x1757 == 5975 && 0xF6 == 246 && 0x32 == 50 && 0x3F0 == 1008, "绑定序: 原版 ColumnSize 十六进制换算自洽");

        // 位次必须与列表实际位置一致（防"注释对了、数组错了"）
        for (int i = 0; i < binds.Length; i++)
        {
            int idx = Array.IndexOf(BattleCoreCharacterCopy.Columns, binds[i].Column);
            Assert(idx + 1 == binds[i].Column1Based,
                $"绑定序: {binds[i].Column} 的 34 列位次 = {binds[i].Column1Based}（实得 {idx + 1}）");
            Assert(BattleCoreCharacterCopy.BlobSizes[idx] == binds[i].Size,
                $"绑定序: {binds[i].Column} 的长度表值 = {binds[i].Size}");
            Assert(BattleCoreCharacterCopy.Kinds[idx] == ColumnKind.Blob,
                $"绑定序: {binds[i].Column} 的种类 = Blob");
        }
    }

    // ────────────────────── 4. 请求偏移取证 ──────────────────────

    private static void VerifyRequestOffsets()
    {
        Assert(BattleCoreCharacterCopy.AccountOffset == 16, "请求偏移: AccountID @16（lea r13,[rdx+0x10]）");
        Assert(BattleCoreCharacterCopy.NameOffset == 27, "请求偏移: Name @27（lea rsi,[rdi+0x1b]）");
        Assert(BattleCoreCharacterCopy.ServerCodeOffset == 38, "请求偏移: ServerCode @38（movzx r9d,word [rdi+0x26]）");
        Assert(BattleCoreCharacterCopy.NameMaxBytes == 10, "请求偏移: BattleCoreInfo.Name ≤10 字节（strncpy_s 0xA）");

        var req = new byte[64];
        for (int i = 0; i < req.Length; i++)
        {
            req[i] = (byte)(0x80 + i);          // 填充：任何"读错偏移"都会读到这些诱饵
        }
        WriteAscii(req, BattleCoreCharacterCopy.AccountOffset, "AcctX");
        WriteAscii(req, BattleCoreCharacterCopy.NameOffset, "OldNameY");
        BinaryPrimitives.WriteUInt16LittleEndian(req.AsSpan(BattleCoreCharacterCopy.ServerCodeOffset, 2), 0x1234);

        BattleCoreCharacterCopy.RequestContext ctx = BattleCoreCharacterCopy.ReadRequestContext(req);
        Assert(ctx.AccountId == "AcctX", "请求偏移: AccountId 取自 @16");
        Assert(ctx.Name == "OldNameY", "请求偏移: Name 取自 @27");
        Assert(ctx.ServerCode == 0x1234, "请求偏移: ServerCode 取自 u16@38");

        ushort decoy = BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(12, 2));
        Assert(decoy != ctx.ServerCode,
            "请求偏移: ServerCode 不取自 @12（旧实现的推断位，反汇编已否定：该处是回显 dword）");
        Assert(decoy == 0x8D8C, "请求偏移: @12 诱饵值确为填充字节 0x8C8D");

        // 短帧：ServerCode 读越界 → 取 0（防溢申报，原版裸读固定偏移）
        BattleCoreCharacterCopy.RequestContext shortCtx = BattleCoreCharacterCopy.ReadRequestContext(new byte[20]);
        Assert(shortCtx.ServerCode == 0, "请求偏移: 短帧 ServerCode 回落 0（防溢）");
        Assert(shortCtx.AccountId.Length == 0 && shortCtx.Name.Length == 0, "请求偏移: 短帧两串为空");
    }

    // ───────────── 5. 假请求包 + 假源行 → 逐列断言 34 个值 ─────────────

    private static void VerifyAssemblyFromRequestAndRow()
    {
        // 假源行（列名 → 驱动给出的原始文本）
        var cells = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["cLevel"] = "300",
            ["Class"] = "7",
            ["LevelUpPoint"] = "11",
            ["Experience"] = "22",
            ["Strength"] = "33",
            ["Dexterity"] = "44",
            ["Vitality"] = "55",
            ["Energy"] = "66",
            ["Leadership"] = "77",
            ["Inventory"] = "0AFF",
            ["MagicList"] = "01",
            ["Money"] = "9999",
            ["Life"] = "1234.75",
            ["MaxLife"] = "2000",
            ["Mana"] = "10.9",
            ["MaxMana"] = "20",
            ["BP"] = "-3.5",
            ["MaxBP"] = "5",
            ["Shield"] = "7",
            ["MaxShield"] = "8",
            ["MapNumber"] = "3",
            ["MapPosX"] = "200",
            ["MapPosY"] = "201",
            ["MapDir"] = "7",
            ["PkCount"] = "1",
            ["PkLevel"] = "2",
            ["PkTime"] = "3",
            ["Quest"] = "FF",
            ["EffectList"] = "0BCD",
            ["FruitAddPoint"] = "4",
            ["FruitSubPoint"] = "5",
            ["ExtInventory"] = "6",
        };
        Func<string, string?> cell = c => cells.TryGetValue(c, out string? v) ? v : null;

        BattleCoreCharacterRow row = BattleCoreCharacterCopy.Assemble("AcctX", "OldNameY", cell);

        Assert(row.Values.Length == 34, "装配: 输出 34 个值");
        Assert((string)row.Value("AccountID") == "AcctX", "装配: 1 AccountID 来自请求 @16");
        Assert((string)row.Value("Name") == "OldNameY", "装配: 2 Name 来自请求 @27");

        Assert(row.Int("cLevel") == 300, "装配: 3 cLevel = 300");
        Assert(row.Int("Class") == 7, "装配: 4 Class = 7");
        Assert(row.Int("LevelUpPoint") == 11, "装配: 5 LevelUpPoint = 11");
        Assert(row.Int("Experience") == 22, "装配: 6 Experience = 22");
        Assert(row.Int("Strength") == 33, "装配: 7 Strength = 33");
        Assert(row.Int("Dexterity") == 44, "装配: 8 Dexterity = 44");
        Assert(row.Int("Vitality") == 55, "装配: 9 Vitality = 55");
        Assert(row.Int("Energy") == 66, "装配: 10 Energy = 66");
        Assert(row.Int("Leadership") == 77, "装配: 11 Leadership = 77");
        Assert(row.Int("Money") == 9999, "装配: 14 Money = 9999");

        byte[] inventory = row.Blob("Inventory");
        Assert(inventory.Length == 5975, "装配: 12 Inventory 定长 5975B");
        Assert(inventory[0] == 0x0A && inventory[1] == 0xFF, "装配: 12 Inventory hex \"0AFF\" → 0A FF");
        Assert(inventory[2] == 0 && inventory[5974] == 0, "装配: 12 Inventory 其余字节为 0（原版先 memset）");

        byte[] magic = row.Blob("MagicList");
        Assert(magic.Length == 246, "装配: 13 MagicList 定长 246B");
        Assert(magic[0] == 0x01 && magic[1] == 0, "装配: 13 MagicList hex \"01\" → 01 00");

        Assert(row.Float("Life") == 1234.0f, "装配: 15 Life 原版 (float)(int)atof → 1234.75 截成 1234");
        Assert(row.Float("MaxLife") == 2000.0f, "装配: 16 MaxLife = 2000");
        Assert(row.Float("Mana") == 10.0f, "装配: 17 Mana 10.9 → 10（截断非四舍五入）");
        Assert(row.Float("MaxMana") == 20.0f, "装配: 18 MaxMana = 20");
        Assert(row.Float("BP") == -3.0f, "装配: 19 BP -3.5 → -3（向零截断）");
        Assert(row.Float("MaxBP") == 5.0f, "装配: 20 MaxBP = 5");
        Assert(row.Float("Shield") == 7.0f, "装配: 21 Shield = 7");
        Assert(row.Float("MaxShield") == 8.0f, "装配: 22 MaxShield = 8");

        Assert(row.Int("MapNumber") == 3, "装配: 23 MapNumber = 3");
        Assert(row.Int("MapPosX") == 200, "装配: 24 MapPosX = 200");
        Assert(row.Int("MapPosY") == 201, "装配: 25 MapPosY = 201");
        Assert(row.Int("MapDir") == 7, "装配: 26 MapDir = 7");
        Assert(row.Int("PkCount") == 1, "装配: 27 PkCount = 1");
        Assert(row.Int("PkLevel") == 2, "装配: 28 PkLevel = 2");
        Assert(row.Int("PkTime") == 3, "装配: 29 PkTime = 3");

        byte[] quest = row.Blob("Quest");
        Assert(quest.Length == 50, "装配: 30 Quest 定长 50B");
        Assert(quest[0] == 0xFF && quest[1] == 0, "装配: 30 Quest hex \"FF\" → FF 00");

        byte[] effects = row.Blob("EffectList");
        Assert(effects.Length == 1008, "装配: 31 EffectList 定长 1008B");
        Assert(effects[0] == 0x0B && effects[1] == 0xCD, "装配: 31 EffectList hex \"0BCD\" → 0B CD");

        Assert(row.Int("FruitAddPoint") == 4, "装配: 32 FruitAddPoint = 4");
        Assert(row.Int("FruitSubPoint") == 5, "装配: 33 FruitSubPoint = 5");
        Assert(row.Int("ExtInventory") == 6, "装配: 34 ExtInventory = 6");

        // 每个值都按列序落位（Values[i] 与 Value(Columns[i]) 同一对象）
        for (int i = 0; i < 34; i++)
        {
            Assert(ReferenceEquals(row.Values[i], row.Value(BattleCoreCharacterCopy.Columns[i])),
                $"装配: 第 {i + 1} 列 {BattleCoreCharacterCopy.Columns[i]} 按名取值与按序取值同一元素");
        }

        // 列名不在表内 → 抛（绝不静默返回 0）
        bool threw = false;
        try
        {
            _ = row.Value("cLevel2");
        }
        catch (ArgumentOutOfRangeException)
        {
            threw = true;
        }
        Assert(threw, "装配: 未知列名取值抛 ArgumentOutOfRangeException");
    }

    // ───────────────────── 6. 缺列哨兵 ─────────────────────

    private static void VerifyMissingColumnSentinels()
    {
        // 全部列缺失（原版 stricmp 逐列找不到 → atoi 路 -1、atof 路 dword_1400A1C9C=-1.0f、blob 全 0）
        BattleCoreCharacterRow row = BattleCoreCharacterCopy.Assemble("A", "B", _ => null);

        Assert(row.Int("cLevel") == 65535, "缺列: cLevel -1 → u16 0xFFFF = 65535");
        Assert(row.Int("Class") == 255, "缺列: Class -1 → u8 0xFF = 255");
        Assert(row.Int("LevelUpPoint") == -1, "缺列: LevelUpPoint = -1");
        Assert(row.Int("Experience") == -1, "缺列: Experience = -1");
        Assert(row.Int("Strength") == -1 && row.Int("Dexterity") == -1 && row.Int("Vitality") == -1,
            "缺列: Strength/Dexterity/Vitality = -1");
        Assert(row.Int("Energy") == -1 && row.Int("Leadership") == -1, "缺列: Energy/Leadership = -1");
        Assert(row.Int("Money") == -1, "缺列: Money = -1");
        Assert(row.Float("Life") == -1.0f, "缺列: Life = -1.0f（dword_1400A1C9C = 0x000080BF）");
        Assert(row.Float("MaxLife") == -1.0f && row.Float("Mana") == -1.0f && row.Float("MaxMana") == -1.0f,
            "缺列: MaxLife/Mana/MaxMana = -1.0f");
        Assert(row.Float("BP") == -1.0f && row.Float("MaxBP") == -1.0f, "缺列: BP/MaxBP = -1.0f");
        Assert(row.Float("Shield") == -1.0f && row.Float("MaxShield") == -1.0f, "缺列: Shield/MaxShield = -1.0f");
        Assert(row.Int("MapNumber") == 65535, "缺列: MapNumber = 65535");
        Assert(row.Int("MapPosX") == 255 && row.Int("MapPosY") == 255 && row.Int("MapDir") == 255,
            "缺列: MapPosX/MapPosY/MapDir = 255");
        Assert(row.Int("PkCount") == -1 && row.Int("PkLevel") == -1 && row.Int("PkTime") == -1,
            "缺列: PkCount/PkLevel/PkTime = -1");
        Assert(row.Int("FruitAddPoint") == 65535 && row.Int("FruitSubPoint") == 65535, "缺列: Fruit* = 65535");
        Assert(row.Int("ExtInventory") == 255, "缺列: ExtInventory = 255");

        Assert(row.Blob("Inventory").Length == 5975 && row.Blob("Inventory").All(b => b == 0),
            "缺列: Inventory 5975B 全 0");
        Assert(row.Blob("MagicList").Length == 246 && row.Blob("MagicList").All(b => b == 0),
            "缺列: MagicList 246B 全 0");
        Assert(row.Blob("Quest").Length == 50 && row.Blob("Quest").All(b => b == 0), "缺列: Quest 50B 全 0");
        Assert(row.Blob("EffectList").Length == 1008 && row.Blob("EffectList").All(b => b == 0),
            "缺列: EffectList 1008B 全 0");

        // u16/u8 截断边界（原版 __int16/char 赋值截断）
        BattleCoreCharacterRow wrap = BattleCoreCharacterCopy.Assemble("A", "B",
            c => c switch
            {
                "cLevel" => "70000",     // (short)70000 = 4464
                "Class" => "300",        // (sbyte)300 = 44
                "MapPosX" => "-1",       // (sbyte)-1 = -1 → (byte)0xFF
                _ => "",
            });
        Assert(wrap.Int("cLevel") == 4464, "缺列/截断: cLevel 70000 → (int16)4464");
        Assert(wrap.Int("Class") == 44, "缺列/截断: Class 300 → (sbyte)44");
        Assert(wrap.Int("MapPosX") == 255, "缺列/截断: MapPosX -1 → (byte)255");
    }

    // ───────────────────── 7. NULL / 空串语义 ─────────────────────

    private static void VerifyNullCellSemantics()
    {
        // 列存在但 NULL（原版缓冲是空 C 串 → atoi("")=0、atof("")=0、blob 全 0）
        BattleCoreCharacterRow row = BattleCoreCharacterCopy.Assemble("A", "B", _ => string.Empty);

        Assert(row.Int("cLevel") == 0, "NULL: cLevel = atoi(\"\") = 0");
        Assert(row.Int("Class") == 0, "NULL: Class = 0");
        Assert(row.Int("LevelUpPoint") == 0 && row.Int("Money") == 0, "NULL: LevelUpPoint/Money = 0");
        Assert(row.Int("MapPosX") == 0 && row.Int("ExtInventory") == 0, "NULL: MapPosX/ExtInventory = 0");
        Assert(row.Float("Life") == 0.0f && row.Float("MaxShield") == 0.0f, "NULL: 浮点列 = 0.0f");
        Assert(row.Blob("Inventory").All(b => b == 0), "NULL: blob 全 0");

        Assert(BattleCoreCharacterCopy.Atoi(null) == 0, "NULL: Atoi(null) = 0");
        Assert(BattleCoreCharacterCopy.Atof(null) == 0.0, "NULL: Atof(null) = 0");
    }

    // ───────────────────── 8. hex 解码 ─────────────────────

    private static void VerifyHexDecode()
    {
        var buf = new byte[8];
        BattleCoreCharacterCopy.DecodeHex("0AFF10", buf);
        Assert(buf[0] == 0x0A && buf[1] == 0xFF && buf[2] == 0x10 && buf[3] == 0,
            "hex: \"0AFF10\" → 0A FF 10 00");

        // 原版 nibble 怪癖：小写 'a'（97，不小于 'A'）走 c-'7' → 42
        BattleCoreCharacterCopy.DecodeHex("0a", buf);
        Assert(buf[0] == 0x2A, "hex: 小写 \"0a\" → 0x2A（原版 c-'7' 怪癖，照抄未修正）");

        Array.Fill(buf, (byte)0xEE);
        BattleCoreCharacterCopy.DecodeHex(string.Empty, buf);
        Assert(buf.All(b => b == 0), "hex: 空串 → 全 0（先 memset）");

        Array.Fill(buf, (byte)0xEE);
        BattleCoreCharacterCopy.DecodeHex("ABCDEF0123456789", buf);
        Assert(buf.Length == 8 && buf[7] == 0x89, "hex: 超长输入按缓冲截断（不越界）");
    }

    // ───────────────────── 9. atoi / atof ─────────────────────

    private static void VerifyAtoiAtof()
    {
        Assert(BattleCoreCharacterCopy.Atoi("42") == 42, "atoi: \"42\" = 42");
        Assert(BattleCoreCharacterCopy.Atoi("  -42abc") == -42, "atoi: \"  -42abc\" = -42（前导空白+符号+截断）");
        Assert(BattleCoreCharacterCopy.Atoi("+7") == 7, "atoi: \"+7\" = 7");
        Assert(BattleCoreCharacterCopy.Atoi("abc") == 0, "atoi: \"abc\" = 0");
        Assert(BattleCoreCharacterCopy.Atoi(string.Empty) == 0, "atoi: \"\" = 0");

        Assert(BattleCoreCharacterCopy.Atof("1234.75") == 1234.75, "atof: \"1234.75\" = 1234.75");
        Assert(BattleCoreCharacterCopy.Atof("-3.5") == -3.5, "atof: \"-3.5\" = -3.5");
        Assert(BattleCoreCharacterCopy.Atof("1e3") == 1000.0, "atof: \"1e3\" = 1000");
        Assert(BattleCoreCharacterCopy.Atof("2.5e-1") == 0.25, "atof: \"2.5e-1\" = 0.25");
        Assert(BattleCoreCharacterCopy.Atof("12abc") == 12.0, "atof: \"12abc\" = 12");
        Assert(BattleCoreCharacterCopy.Atof("x") == 0.0, "atof: \"x\" = 0");
    }

    // ───────────────────── 10. SQL 形态 ─────────────────────

    private static void VerifySqlShape()
    {
        string insert = BattleCoreCharacterCopy.InsertSql;
        Assert(insert.StartsWith("INSERT INTO [BattleCore].[dbo].Character (", StringComparison.Ordinal),
            "SQL: INSERT 目标 = [BattleCore].[dbo].Character");
        Assert(insert.Contains("(" + string.Join(",", ExpectedColumns) + ")", StringComparison.Ordinal),
            "SQL: 列清单逐字 = 34 列原名原序");
        Assert(CountChar(insert, '?') == 34, "SQL: 34 个参数占位（全列参数化，无字符串拼接用户数据）");
        Assert(!insert.Contains("'", StringComparison.Ordinal), "SQL: 语句内无单引号字面量（全部参数化）");

        string update = BattleCoreCharacterCopy.UpdateNameSql;
        Assert(update == "UPDATE [BattleCore].[dbo].Character SET Name=? WHERE AccountID=? AND Name=?",
            "SQL: UPDATE Name 语句逐字（参数序：改名目标、AccountID、旧名）");
        Assert(CountChar(update, '?') == 3, "SQL: UPDATE 3 个参数");

        Assert(BattleCoreCharacterCopy.SelectTargetNameSql
               == "SELECT Name FROM [BattleCore].[dbo].BattleCoreInfo WHERE AccountID=? AND UBFName=? AND ServerCode=?",
            "SQL: 2a 步 BattleCoreInfo 查询语句（ServerCode 为第 3 参）");
        Assert(CountChar(BattleCoreCharacterCopy.SelectTargetNameSql, '?') == 3, "SQL: 2a 步 3 个参数");
        Assert(BattleCoreCharacterCopy.SelectSourceRowSql == "SELECT * FROM Character WHERE AccountID=? AND Name=?",
            "SQL: 2b 步源行查询 = SELECT *（原版列名遍历的前提）");
        Assert(CountChar(BattleCoreCharacterCopy.SelectSourceRowSql, '?') == 2, "SQL: 2b 步 2 个参数");
    }

    // ───────────────────── 11. ODBC 类型映射 ─────────────────────

    private static void VerifyOdbcTypeMapping()
    {
        Assert(BattleCoreCharacterCopy.OdbcTypeOf(ColumnKind.Text) == OdbcType.VarChar, "类型: Text → VarChar");
        Assert(BattleCoreCharacterCopy.OdbcTypeOf(ColumnKind.Int) == OdbcType.Int, "类型: Int → Int");
        Assert(BattleCoreCharacterCopy.OdbcTypeOf(ColumnKind.U16) == OdbcType.Int, "类型: U16 → Int（0..65535 不溢出）");
        Assert(BattleCoreCharacterCopy.OdbcTypeOf(ColumnKind.U8) == OdbcType.TinyInt, "类型: U8 → TinyInt");
        Assert(BattleCoreCharacterCopy.OdbcTypeOf(ColumnKind.Float) == OdbcType.Real, "类型: Float → Real（原版 %f）");
        Assert(BattleCoreCharacterCopy.OdbcTypeOf(ColumnKind.Blob) == OdbcType.VarBinary, "类型: Blob → VarBinary");

        // 每个列值都能被对应 OdbcParameter 接受（类型/取值域自洽，不触库）
        BattleCoreCharacterRow row = BattleCoreCharacterCopy.Assemble("A", "B", _ => "1");
        for (int i = 0; i < 34; i++)
        {
            OdbcType t = BattleCoreCharacterCopy.OdbcTypeOf(BattleCoreCharacterCopy.Kinds[i]);
            var p = BattleCoreCharacterCopy.Kinds[i] == ColumnKind.Blob
                ? new OdbcParameter("@" + BattleCoreCharacterCopy.Columns[i], t, BattleCoreCharacterCopy.BlobSizes[i])
                    { Value = row.Values[i] }
                : new OdbcParameter("@" + BattleCoreCharacterCopy.Columns[i], t) { Value = row.Values[i] };
            Assert(p.OdbcType == t && p.Value is not null,
                $"类型: 第 {i + 1} 列 {BattleCoreCharacterCopy.Columns[i]} 参数可绑定（{t}）");
        }
    }

    // ───────────────────── 12. 记录集读取路径 ─────────────────────

    /// <summary>用 DataTable 造一个"假结果集"，钉死 CellText / ReadName10 的列缺失与 NULL 语义。</summary>
    private static void VerifyReaderPath()
    {
        var table = new DataTable();
        table.Columns.Add("cLevel", typeof(string));
        table.Columns.Add("Class", typeof(string));
        table.Columns.Add("Money", typeof(string));
        table.Columns.Add("Inventory", typeof(string));
        table.Columns.Add("Name", typeof(string));
        table.Rows.Add("42", "5", DBNull.Value, "0A0B", "ABCDEFGHIJKLMNOP");

        using DataTableReader reader = table.CreateDataReader();
        Assert(reader.Read(), "读取: 假结果集有行");

        Assert(BattleCoreCharacterCopy.CellText(reader, "cLevel") == "42", "读取: 存在的列取值 = \"42\"");
        Assert(BattleCoreCharacterCopy.CellText(reader, "Money") == string.Empty, "读取: 列存在但 NULL → 空串（atoi=0）");
        Assert(BattleCoreCharacterCopy.CellText(reader, "Experience") is null, "读取: 列缺失 → null（走哨兵分支）");
        Assert(BattleCoreCharacterCopy.ReadName10(reader, 4) == "ABCDEFGHIJ", "读取: BattleCoreInfo.Name 截到 10 字节");
        Assert(BattleCoreCharacterCopy.ReadName10(reader, 2) == string.Empty, "读取: ReadName10 NULL → 空串");

        BattleCoreCharacterRow row = BattleCoreCharacterCopy.Assemble("A", "B",
            column => BattleCoreCharacterCopy.CellText(reader, column));
        Assert(row.Int("cLevel") == 42, "读取: 源行 cLevel = 42");
        Assert(row.Int("Class") == 5, "读取: 源行 Class = 5");
        Assert(row.Int("Money") == 0, "读取: 源行 Money（NULL） = 0");
        Assert(row.Int("Experience") == -1, "读取: 源行缺 Experience = -1");
        Assert(row.Blob("Inventory")[0] == 0x0A && row.Blob("Inventory")[1] == 0x0B,
            "读取: 源行 Inventory hex \"0A0B\" → 0A 0B");
    }

    // ───────────────────── 工具 ─────────────────────

    /// <summary>在包内绝对偏移写入 ASCII + NUL 结尾（GBK 的 ASCII 子集，等效原版 C 串）。</summary>
    private static void WriteAscii(byte[] buffer, int offset, string text)
    {
        byte[] bytes = System.Text.Encoding.ASCII.GetBytes(text);
        Array.Copy(bytes, 0, buffer, offset, Math.Min(bytes.Length, buffer.Length - offset));
        int nulAt = offset + bytes.Length;
        if (nulAt < buffer.Length)
        {
            buffer[nulAt] = 0;
        }
    }

    private static int CountChar(string text, char c)
    {
        int n = 0;
        foreach (char ch in text)
        {
            if (ch == c) n++;
        }
        return n;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("Self test failed: " + message);
        }
    }
}
