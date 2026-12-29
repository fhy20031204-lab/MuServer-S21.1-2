using System.Buffers.Binary;
using System.Globalization;

namespace MuServer.GameServer;

/// <summary>
/// ★ <b>OBJECTSTRUCT 属性的托管读写后端</b> —— <see cref="GameObject"/> 的类型层。
///
/// <para><b>为什么需要「类型层」而不是一个大 <c>int[]</c></b>：</para>
/// <para>原版脚本读写的是<b>一整块 5808 字节对象内存</b>（<c>sub_1404FFDD8(0x16B0)</c>），
/// 691 个属性散布在偏移 24..5733，且<b>宽度混杂</b>：
/// <c>i32</c> 310 / <c>u32</c> 96 / <c>u8</c> 76 / <c>bool</c> 71 / <c>f32</c> 51 /
/// <c>u16</c> 29 / <c>i16</c> 27 / <c>1 字节字符</c> 18 / <c>i64</c> 12。
/// 按单一宽度处理必然静默出错（<c>Life</c> 是 float、<c>Experience</c> 是 i64、
/// <c>Level</c> 是 u16 且紧邻 <c>DBClass</c>）。</para>
///
/// <para><b>两段式写入（不假装二者等价）</b>：</para>
/// <list type="number">
/// <item><b>有会话镜像的偏移</b>（<see cref="Mirrors"/>）→ 值直接落到
/// <see cref="ClientSession"/> / <see cref="CharacterAttributes"/>，
/// 脚本改 <c>Life</c> 就是真的改血量。</item>
/// <item><b>无镜像的偏移</b> → 落到该对象的<b>影子缓冲</b>（<see cref="GameObject.ShadowBuffer"/>）。
/// 宽度正确、互不越界、可复现，但<b>不参与业务逻辑</b> —— 这是诚实登记，不是静默丢弃。</item>
/// </list>
///
/// <para><b>★ 边界检查是硬约束</b>：原版靠 C++ 结构体布局保证不越界；
/// 托管侧必须显式检查（宽类型写在高偏移会溢出缓冲）。
/// 越界 ⇒ 拒绝并记入 <see cref="GameObject.Faults"/>，<b>不静默截断</b>。</para>
/// </summary>
internal static class GameObjectStorage
{
    /// <summary>
    /// ★ <b>偏移 → 会话字段</b>映射。只登记<b>真的能对上</b>的字段（依据
    /// <see cref="CharacterAttributes"/> 的取证注释与原版偏移一致）。
    /// <c>Get</c>/<c>Set</c> 为 null 表示该侧未建模。
    /// </summary>
    private static readonly Dictionary<int, (Func<ClientSession, object?>? Get, Action<ClientSession, object?>? Set)>
        Mirrors = BuildMirrors();

    /// <summary>该偏移是否有会话镜像。</summary>
    public static bool HasMirror(int offset) => Mirrors.ContainsKey(offset);

    /// <summary>已建模偏移数（供自检与报告）。</summary>
    public static int MirrorCount => Mirrors.Count;

    /// <summary>
    /// ★ 2026-11-03（高/危报告 <c>GameObjectStorage.cs:90</c>）：枚举域外的镜像写入被拒次数。
    /// <para>镜像写侧此前对 <c>+24 State</c> / <c>+128 Type</c> 无条件强转，脚本一次赋值即可把
    /// 在线状态写成 7/负数 ⇒ <c>GetUser</c> 的 <c>State==3</c> 判据与 <c>CanActInGame</c> 的
    /// <c>Type ∈ {1,6}</c> 门静默失效。现在越界值一律拒写并记在本计数上。</para>
    /// </summary>
    internal static int StateWritesRejected { get; private set; }

    /// <summary>已建模的偏移列表（升序）。</summary>
    public static IReadOnlyList<int> MirrorOffsets
    {
        get
        {
            int[] keys = new int[Mirrors.Count];
            Mirrors.Keys.CopyTo(keys, 0);
            Array.Sort(keys);
            return keys;
        }
    }

    private static Dictionary<int, (Func<ClientSession, object?>?, Action<ClientSession, object?>?)> BuildMirrors()
    {
        // ---- 局部助手：把「数组下标」的样板收敛掉 ----
        static int BaseStat(ClientSession s, int i) => s.Attributes?.Base[i] ?? 0;
        static void SetBaseStat(ClientSession s, int i, object? v)
        {
            if (s.Attributes is { } a) { a.Base[i] = ToInt(v); }
        }

        // ★ 2026-11-03 容器订正（高/危报告 GameObjectStorage.cs:75）：`Derived[]` 已改为 **float[]**
        //   （原版 +0xFC 等就是 f32）⇒ f32 镜面**原样存取、不再截断**：脚本写 1000.9 读回 1000.9。
        //   i32 镜面（BP/MaxBP/Shield/MaxShield）仍按整数语义进出：读 `(int)`、写整值
        //   —— 两个方向都是原版在这些槽的既有语义（`(int)` 截断 / 帧侧 `WriteClampedU16`），
        //   不是本轮新裁量。
        static float DerivedF(ClientSession s, int i) => s.Attributes?.Derived[i] ?? 0f;
        static void SetDerivedF(ClientSession s, int i, object? v)
        {
            if (s.Attributes is { } a) { a.Derived[i] = ToFloat(v); }
        }

        static int DerivedI(ClientSession s, int i) => s.Attributes is { } a ? (int)a.Derived[i] : 0;
        static void SetDerivedI(ClientSession s, int i, object? v)
        {
            if (s.Attributes is { } a) { a.Derived[i] = ToInt(v); }
        }

        return new Dictionary<int, (Func<ClientSession, object?>?, Action<ClientSession, object?>?)>
        {
            // +24 Connected：SessionState 枚举（0=Empty 1=Connected 2=LoggedIn 3=InGame）
            // ★ 这是 GetUser 存活判据（==3）看的那个字段 —— 别名误导性地叫 "Connected"。
            // ★ 2026-11-03（高/危报告 GameObjectStorage.cs:90）：**写入侧必须校验枚举域**。
            //   此前 `s.State = (SessionState)ToInt(v)` 无条件强转，脚本一次赋值就能把 State 写成 7 或负数
            //   ⇒ GetUser 的存活判据（State==3）随之静默失效：在线对象既不被回收、也不参与广播
            //   （状态劫持）。原生 +24 是 dword，但引擎只认 0..3 四态，越界值等价于「未知态」。
            //   这里按「越界 ⇒ 拒写 + 记账」收口，与原版引擎不会出现第五态的事实一致。
            [GameObjectProperties.Connected] = (
                s => (int)s.State,
                (s, v) =>
                {
                    int raw = ToInt(v);
                    if (!Enum.IsDefined(typeof(SessionState), raw))
                    {
                        StateWritesRejected++;
                        return;
                    }

                    s.State = (SessionState)raw;
                }),

            // +128 Type：原生 <c>+128</c> 的 u16 类别字（1=用户 / 2=怪物 / 3=NPC / 6=Bot）。
            // ★ 同上：越界值会让 `CanActInGame` 的 {1,6} 门与 TargetFilter 的 `Type==1` 门静默失效。
            //   ⚠ 域取**原生四种**（不是 <see cref="SessionType"/> 的三值）：会话模型的枚举只覆盖
            //   0/1/6，但镜像同时被台架与对象侧用来表达 2/3 两类非玩家。
            [GameObjectProperties.Type] = (
                s => (int)s.Type,
                (s, v) =>
                {
                    int raw = ToInt(v);
                    if (raw is not (0 or GameObject.ObjectTypeUser or GameObject.ObjectTypeMonster
                        or GameObject.ObjectTypeNpc or (int)SessionType.Bot))
                    {
                        StateWritesRejected++;
                        return;
                    }

                    s.Type = (SessionType)raw;
                }),

            // +184 Level（u16） / +188 LevelUpPoint（i32）
            [GameObjectProperties.Level] = (
                s => s.Attributes?.Level ?? 0,
                (s, v) => { if (s.Attributes is { } a) { a.Level = ToInt(v); } }),
            [GameObjectProperties.LevelUpPoint] = (
                s => s.Attributes?.LevelUpPoints ?? 0,
                (s, v) => { if (s.Attributes is { } a) { a.LevelUpPoints = ToInt(v); } }),

            // ★ R177：+4372 EnhanceSkillTreePoint —— 原版 DG `0x0D/0x31` 灌入的被动树点数池
            // （`sub_14028F1A0` 的 `p_n26000[1093] = *(i32*)(raw+44)`）。R170 的装载器写的是
            // `session.EnhancePassivePoints`，但**这个偏移一直没有镜像** ⇒ 属性面读 `+4372`
            // 落到影子（恒 0），0x7E/03 收尾帧也就只能发 0。此条把两条路并成单一真值。
            [4372] = (                                    // GameObjectProperties 名：EnhanceSkillTreePoint
                s => s.EnhancePassivePoints,
                (s, v) => s.EnhancePassivePoints = ToInt(v)),

            // ★ 第一百零七轮续四：+1924 MasterLevel —— 原版装载器 sub_140405210 一手
            // （`p[481] = *(u16*)(raw + 48)`）；此前**无镜像** ⇒ 属性读落到影子（恒 0），
            // 而 0xA2 的等级门读的正是 `MasterLevel + Level`（见 QuestProtocol.TryResolveQuestRecord）。
            [GameObjectProperties.MasterLevel] = (
                s => s.Attributes?.MasterLevel ?? 0,
                (s, v) => { if (s.Attributes is { } a) { a.MasterLevel = ToInt(v); } }),
            // +1928 MasterPoint / +1932 MasterExperience：DS 0x0D/00 回包灌入，Lua 侧可读可写。
            [GameObjectProperties.MasterPoint] = (
                s => s.Attributes?.MasterPoint ?? 0,
                (s, v) => { if (s.Attributes is { } a) { a.MasterPoint = ToInt(v); } }),
            [GameObjectProperties.MasterExperience] = (
                s => s.Attributes?.MasterExperience ?? 0L,
                (s, v) => { if (s.Attributes is { } a) { a.MasterExperience = ToLong(v); } }),

            // Character-save sources must share storage with Lua/movement writes.
            // Offsets and types: sub_140405210 and GameObjectProperties bindings.
            [GameObjectProperties.DBClass] = (s => s.Attributes?.DBClass ?? 0,
                (s, v) => { (s.Attributes ??= new()).DBClass = (byte)ToInt(v); }),
            [GameObjectProperties.FruitAddPoint] = (s => s.Attributes?.FruitAddPoint ?? 0,
                (s, v) => { (s.Attributes ??= new()).FruitAddPoint = (ushort)ToInt(v); }),
            [GameObjectProperties.FruitSubPoint] = (s => s.Attributes?.FruitSubPoint ?? 0,
                (s, v) => { (s.Attributes ??= new()).FruitSubPoint = (ushort)ToInt(v); }),
            [GameObjectProperties.Experience] = (s => s.Attributes?.Experience ?? 0L,
                (s, v) => { (s.Attributes ??= new()).Experience = ToLong(v); }),
            [GameObjectProperties.Money] = (s => s.Money,
                (s, v) => { s.Money = ToLong(v); (s.Attributes ??= new()).Money = s.Money; }),
            [692] = (s => s.PartyNumber, (s, v) => s.PartyNumber = ToInt(v)),
            [352] = (s => s.Attributes?.PositionX ?? 0,
                (s, v) => { (s.Attributes ??= new()).PositionX = ToInt(v); }),
            [354] = (s => s.Attributes?.PositionY ?? 0,
                (s, v) => { (s.Attributes ??= new()).PositionY = ToInt(v); }),
            [GameObjectProperties.Map] = (s => s.Attributes?.MapNumber ?? 0,
                (s, v) => { (s.Attributes ??= new()).MapNumber = ToInt(v); }),
            [GameObjectProperties.Dir] = (s => s.Attributes?.Dir ?? 0,
                (s, v) => { (s.Attributes ??= new()).Dir = (byte)ToInt(v); }),
            [2000] = (s => s.InventoryLevel,
                (s, v) => { s.InventoryLevel = ToInt(v); (s.Attributes ??= new()).ExtInventory = s.InventoryLevel; }),
            [2012] = (s => s.AccountLevel, (s, v) => s.AccountLevel = ToInt(v)),
            [2040] = (s => s.AccountExpireUnixTime, (s, v) => s.AccountExpireUnixTime = Convert.ToInt64(v)),
            [3432] = (s => s.ClosingGuard || s.MapMoveDeparting || s.MapMoveTargetServer.HasValue,
                (s, v) => s.ClosingGuard = Convert.ToBoolean(v)),
            [2004] = (s => s.Attributes?.ExtWarehouse ?? 0,
                (s, v) => { (s.Attributes ??= new()).ExtWarehouse = ToInt(v); }),

            // ★ 2026-10-27（A-N3）：死亡/交易状态统一来源 —— 原版这些偏移都在
            //   OBJECTSTRUCT 同一块内存上，本重写版此前只有 ClientSession 影子 ⇒
            //   Lua/属性表写 GameObject 与 0x22/0x24 读 session 会各读各的。
            //   加镜像后两侧落到同一存储（同一偏移只有一条写路径）。
            [GameObjectProperties.DieRegen] = (
                s => s.DieRegen,
                (s, v) => s.DieRegen = (byte)ToInt(v)),
            [792] = (
                s => s.TradePartnerIndex,
                (s, v) => s.TradePartnerIndex = ToInt(v)),
            [1164] = (
                s => s.InterfaceWord,
                (s, v) => s.InterfaceWord = (uint)ToLong(v)),
            [1208] = (
                s => (int)s.TradeMoneyAmount,
                (s, v) => s.TradeMoneyAmount = (uint)ToInt(v)),
            [1212] = (
                s => s.TradeOk,
                (s, v) => s.TradeOk = Convert.ToBoolean(v)),
            [2208] = (
                s => s.TradeTime,
                (s, v) => s.TradeTime = (uint)ToLong(v)),

            // +232..248 五维基础段
            [GameObjectProperties.Strength] = (s => BaseStat(s, 0), (s, v) => SetBaseStat(s, 0, v)),
            [GameObjectProperties.Dexterity] = (s => BaseStat(s, 1), (s, v) => SetBaseStat(s, 1, v)),
            [GameObjectProperties.Vitality] = (s => BaseStat(s, 2), (s, v) => SetBaseStat(s, 2, v)),
            [GameObjectProperties.Energy] = (s => BaseStat(s, 3), (s, v) => SetBaseStat(s, 3, v)),
            [GameObjectProperties.Leadership] = (s => BaseStat(s, 4), (s, v) => SetBaseStat(s, 4, v)),

            // +252/256 Life/MaxLife（★ Lua 侧 float）
            [GameObjectProperties.Life] = (s => DerivedF(s, CharacterAttributes.DerivedLife), (s, v) => SetDerivedF(s, CharacterAttributes.DerivedLife, v)),
            [GameObjectProperties.MaxLife] = (s => DerivedF(s, CharacterAttributes.DerivedMaxLife), (s, v) => SetDerivedF(s, CharacterAttributes.DerivedMaxLife, v)),
            // +264/268 Mana/MaxMana（★ float）
            [GameObjectProperties.Mana] = (s => DerivedF(s, CharacterAttributes.DerivedMana), (s, v) => SetDerivedF(s, CharacterAttributes.DerivedMana, v)),
            [GameObjectProperties.MaxMana] = (s => DerivedF(s, CharacterAttributes.DerivedMaxMana), (s, v) => SetDerivedF(s, CharacterAttributes.DerivedMaxMana, v)),
            // +320/324 BP/MaxBP（★ i32）
            [GameObjectProperties.BP] = (s => DerivedI(s, CharacterAttributes.DerivedBp), (s, v) => SetDerivedI(s, CharacterAttributes.DerivedBp, v)),
            [GameObjectProperties.MaxBP] = (s => DerivedI(s, CharacterAttributes.DerivedMaxBp), (s, v) => SetDerivedI(s, CharacterAttributes.DerivedMaxBp, v)),
            // +368/372 Shield/MaxShield（★ i32）
            [GameObjectProperties.Shield] = (s => DerivedI(s, CharacterAttributes.DerivedShield), (s, v) => SetDerivedI(s, CharacterAttributes.DerivedShield, v)),
            [GameObjectProperties.MaxShield] = (s => DerivedI(s, CharacterAttributes.DerivedMaxShield), (s, v) => SetDerivedI(s, CharacterAttributes.DerivedMaxShield, v)),
        };
    }

    // ================================================================
    //  读原语 —— 宽度严格对应蹦床
    // ================================================================

    internal static bool TryGetI32(GameObject o, int off, out int value)
    {
        value = 0;
        if (!o.CheckBounds(off, 4)) { return false; }
        if (o.Session is { } session && Mirrors.TryGetValue(off, out var m) && m.Get is { } g)
        {
            value = ToInt(g(session));
            return true;
        }
        value = BinaryPrimitives.ReadInt32LittleEndian(o.Shadow(off));
        return true;
    }

    internal static bool TryGetU32(GameObject o, int off, out uint value)
    {
        value = 0;
        if (!o.CheckBounds(off, 4)) { return false; }
        if (o.Session is { } session && Mirrors.TryGetValue(off, out var m) && m.Get is { } g)
        {
            value = (uint)ToLong(g(session));
            return true;
        }
        value = BinaryPrimitives.ReadUInt32LittleEndian(o.Shadow(off));
        return true;
    }

    internal static bool TryGetI16(GameObject o, int off, out short value)
    {
        value = 0;
        if (!o.CheckBounds(off, 2)) { return false; }
        if (o.Session is { } session && Mirrors.TryGetValue(off, out var m) && m.Get is { } g)
        {
            value = (short)ToInt(g(session));
            return true;
        }
        value = BinaryPrimitives.ReadInt16LittleEndian(o.Shadow(off));
        return true;
    }

    internal static bool TryGetU16(GameObject o, int off, out ushort value)
    {
        value = 0;
        if (!o.CheckBounds(off, 2)) { return false; }
        if (o.Session is { } session && Mirrors.TryGetValue(off, out var m) && m.Get is { } g)
        {
            value = (ushort)ToInt(g(session));
            return true;
        }
        value = BinaryPrimitives.ReadUInt16LittleEndian(o.Shadow(off));
        return true;
    }

    internal static bool TryGetI64(GameObject o, int off, out long value)
    {
        value = 0;
        if (!o.CheckBounds(off, 8)) { return false; }
        if (o.Session is { } session && Mirrors.TryGetValue(off, out var m) && m.Get is { } g)
        {
            value = ToLong(g(session));
            return true;
        }
        value = BinaryPrimitives.ReadInt64LittleEndian(o.Shadow(off));
        return true;
    }

    internal static bool TryGetF32(GameObject o, int off, out float value)
    {
        value = 0f;
        if (!o.CheckBounds(off, 4)) { return false; }
        if (o.Session is { } session && Mirrors.TryGetValue(off, out var m) && m.Get is { } g)
        {
            value = ToFloat(g(session));
            return true;
        }
        value = BinaryPrimitives.ReadSingleLittleEndian(o.Shadow(off));
        return true;
    }

    internal static bool TryGetU8(GameObject o, int off, out byte value)
    {
        value = 0;
        if (!o.CheckBounds(off, 1)) { return false; }
        if (o.Session is { } session && Mirrors.TryGetValue(off, out var m) && m.Get is { } g)
        {
            value = (byte)ToInt(g(session));
            return true;
        }
        value = o.Shadow(off)[0];
        return true;
    }

    // ================================================================
    //  写原语
    // ================================================================

    internal static bool TrySetI32(GameObject o, int off, int v)
        => Write(o, off, 4, b => BinaryPrimitives.WriteInt32LittleEndian(b, v), off, v);

    internal static bool TrySetU32(GameObject o, int off, uint v)
        => Write(o, off, 4, b => BinaryPrimitives.WriteUInt32LittleEndian(b, v), off, v);

    internal static bool TrySetI16(GameObject o, int off, short v)
        => Write(o, off, 2, b => BinaryPrimitives.WriteInt16LittleEndian(b, v), off, v);

    internal static bool TrySetU16(GameObject o, int off, ushort v)
        => Write(o, off, 2, b => BinaryPrimitives.WriteUInt16LittleEndian(b, v), off, v);

    internal static bool TrySetI64(GameObject o, int off, long v)
        => Write(o, off, 8, b => BinaryPrimitives.WriteInt64LittleEndian(b, v), off, v);

    internal static bool TrySetF32(GameObject o, int off, float v)
        => Write(o, off, 4, b => BinaryPrimitives.WriteSingleLittleEndian(b, v), off, v);

    internal static bool TrySetU8(GameObject o, int off, byte v)
        => Write(o, off, 1, b => b[0] = v, off, v);

    /// <summary>影子写入委托 —— <see cref="Span{T}"/> 是 ref struct，不能做泛型参数，故自定义。</summary>
    internal delegate void ShadowWriter(Span<byte> target);

    private static bool Write(GameObject o, int off, int width, ShadowWriter shadowWrite, int mirrorOff, object? value)
    {
        if (!o.CheckBounds(off, width))
        {
            return false;
        }

        // ★ 有镜像 ⇒ 会话字段是唯一真相源，写入只落会话；影子缓冲**不写**。
        //   理由：影子是「无镜像字段」的字节存储，不是镜像字段的位模式副本。
        //   若这里也 shadowWrite(1000.5f)，影子会存下 0x447A1000 这个位模式；
        //   而读路径优先走镜像 Get（int 1000）⇒ 位模式永不可见，纯属垃圾。
        //   更重要的是：一旦将来读路径回退到影子，就会读出位模式（int 视角 1148907520）。
        //   所以「谁持有真相，谁被写」——只有一个写入目标，杜绝双写不一致。
        if (o.Session is { } session && Mirrors.TryGetValue(mirrorOff, out var m))
        {
            if (m.Set is not { } setter)
            {
                // 镜像登记了但没有 setter ⇒ 该字段只读，拒绝写入（不静默丢弃）。
                return false;
            }
            setter(session, value);
            return true;
        }

        shadowWrite(o.Shadow(off));
        return true;
    }

    // ================================================================
    //  数值归一 —— 复刻原版 "integer 优先，否则 float 取整"
    // ================================================================

    internal static int ToInt(object? v) => v switch
    {
        null => 0,
        int i => i,
        long l => unchecked((int)l),
        uint u => unchecked((int)u),
        short s => s,
        ushort us => us,
        byte b => b,
        bool bl => bl ? 1 : 0,
        float f => (int)Math.Round(f),
        double d => (int)Math.Round(d),
        string s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int r) ? r : 0,
        _ => 0,
    };

    internal static long ToLong(object? v) => v switch
    {
        null => 0,
        long l => l,
        int i => i,
        uint u => u,
        double d => (long)Math.Round(d),
        float f => (long)Math.Round(f),
        string s => long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long r) ? r : 0,
        _ => 0,
    };

    internal static float ToFloat(object? v) => v switch
    {
        null => 0f,
        float f => f,
        double d => (float)d,
        int i => i,
        long l => l,
        uint u => u,
        string s => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float r) ? r : 0f,
        _ => 0f,
    };

    internal static bool ToBool(object? v) => v switch
    {
        null => false,
        bool b => b,
        int i => i != 0,
        long l => l != 0,
        float f => f != 0f,
        string s => s.Length > 0 && s != "0",
        _ => false,
    };

    /// <summary>复刻 <c>lua_tolstring</c> 后取 <c>*v6</c>：空串 ⇒ 0，否则首字节。</summary>
    internal static byte ToCharByte(object? v)
        => v is string s ? (s.Length == 0 ? (byte)0 : (byte)s[0]) : (byte)ToInt(v);
}

