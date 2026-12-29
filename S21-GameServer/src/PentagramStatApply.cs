using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// 五角宝石属性聚合 —— <c>CharacterCalcAttribute</c>（<c>sub_1404018B0</c>）的
/// <b>pass#8</b> / <b>pass#9</b>（2026-11-05 一手伪码落码；取证档
/// <c>.ida-mcp/_gs_calcattr_passes.md</c> §九 R199 复核 + 本轮全文重读）。
///
/// <para><b>两 pass 一手伪码</b>（<c>ida_pseudo/GameServer_pseudo/shard_016.json</c>）：</para>
/// <list type="bullet">
/// <item>#8 <c>sub_1404103E0</c>（日志 <c>[PentagramSystem][InsertOption]</c>，154 insns）：
///   背包槽 236 装备五芒星本体（<c>IsPentagramItem</c> ∧ <c>+228 != 0</c>）⇒
///   按 <see cref="PentagramOptionTable"/> 两 map 走 <c>Pentagram 行 → 7 个 OptionNum →
///   Errtel 行</c>，五个 <c>Type1..5</c> 选出槽 236 记录 <c>+255+Type</c> 的元素选项号 idx，
///   对 idx < 250 的 <b>DS 0x23/00 缓存行</b>（<see cref="PentagramJewelLinkProtocol"/>，
///   mode 0 那张）做门：<c>rec[1]==idx ∧ rec[6] ≥ Level ∧ (rec[2]&gt;&gt;4) ≥ Rank</c>；
///   五位全过 ⇒ 把 <c>Errtel.Value</c> 按选项号 switch 加到对象 dword
///   <c>2804/2808/2812/2816/2820/2832/2836/2840/2844</c>。</item>
/// <item>#9 <c>sub_140410F30</c>（202 insns）：同门 ⇒ 直接扫槽 236 记录
///   <c>+255..+259</c> 五个固定元素选项号，每个对缓存行取
///   <c>ItemIndex = ItemType(u16) + (ItemSection &lt;&lt; 9)</c>（与 6405 特殊规则同一复合键），
///   按 RankNumber 1..5 查 <see cref="PentagramJewelOptionTable"/>
///   （<c>ItemIndex ∧ RankNumber ∧ RankOption==rec[2r+5]</c>），选中值
///   <c>Values[rec[2r+6]]</c> 经 <c>sub_140411250</c> 的 switch 加到对象 dword
///   <c>2848..3044</c>（40 桶；230/231/240/254 空操作）。</item>
/// </list>
///
/// <para><b>位次与相位</b>：原版在相位 1（<c>a3=1</c>，L502/504）与相位 0（<c>a3=0</c>，
/// L1706/1707）各调一次，<b>两 pass 的写支全部在 <c>!a3</c> 内 ⇒ 相位 1 是无副作用空跑</b>
/// ⇒ 本仓只接相位 0，插在 socket 相位 0（#6）之后、大师物品 #10 相位 0 之前（原版位次）。</para>
///
/// <para><b>数据源</b>：<c>go.Session.PentagramJewelOptions0</c>（obj+2408 那张 250×18B，
/// mode 0）。原版 <c>obj+2408</c> 是 <c>malloc(0x1194)</c> 裸指针（G-43：两张缓存槽 30/31）；
/// 本仓会话缓存 0xFF 预填 ⇒ 空库时 <c>rec[1]=0xFF ≠ idx</c> 门必败 ⇒ 整 pass 无操作，
/// 与「原生未初始化堆几乎必败」同向（登记差异①，见 <see cref="PentagramJewelLinkProtocol"/>）。
/// DS 回帧后**不触发重算**（原生 <c>sub_140412DD0</c> 也只写缓存+推客户端）⇒
/// 聚合结果在下一次重算轮生效，与本仓一致。</para>
///
/// <para><b>落点与每轮清零</b>：原生 <c>sub_1404A79C0</c>（<c>CharacterCalcAttribute</c> 头部）
/// 每轮把 2804..2847（3×OWORD）与 2848..3051（<c>memset 0xCC</c>）清零，随后相位 0 两 pass
/// 在本轮内累加 ⇒「清 + 累加」语义。本仓桶全部经 <see cref="ObjectContributionLedger"/> 按
/// 「本轮贡献 − 上轮贡献」差值幂等写入对象影子缓冲（2804..3044 无会话镜像），<b>门失败也走空贡献
/// 对账</b>（否则卸下五芒星后旧值滞留）；<c>go == null</c> ⇒ 无会话即无缓存数据源 ⇒ default 统计、不写。
/// ⚠ 这些桶的<b>读者</b>是原版战斗公式的五角伤害/防御段 —— 本仓战斗管线未建模该消费面
/// （归 G-07/08/21），此处只保证聚合面与原版逐支一致。</para>
///
/// <para><b>登记偏差（两处，均按「不伪造」收口）</b>：</para>
/// <list type="number">
/// <item>#8 的 <c>Type_i</code> 越界读：原生 <c>pent + 73887 + Type_i</code> 无界（Type 来自表），
///   本仓 <c>255+Type ≥ 312</c> ⇒ 记门败（部署件 Type ∈ {0..4, -1}，不可达）。</item>
/// <item>#9 的选中值下标 <c>rec[2r+6]</c> ≥ 11：原生读 44B 栈拷贝越界（UB），
///   本仓跳过该 rank 的施加并计数（部署件 OptLvl ∈ 0..10，不可达）。</item>
/// </list>
/// </summary>
internal static class PentagramStatApply
{
    /// <summary>五芒星本体装备槽（绝对槽号；耳环 237/238 同族）。</summary>
    public const int PentagramSlot = 236;

    /// <summary>槽 236 记录里五个元素选项号的首字节（<c>pent + 73887 = 312×236 + 255</c>）。</summary>
    public const int ElementOptionFirst = 255;

    /// <summary>元素选项号上界门（原生 <c>idx &lt; 0xFA</c>）。</summary>
    public const int MaxElementIndex = 250;

    /// <summary>本轮施加统计（自检/状态面）。</summary>
    public readonly record struct Stats(int PentagramOptions, int JewelOptions, int UnknownIndexes, int OutOfRangeSelectors);

    private sealed class PentagramOptionPass { }
    private sealed class JewelOptionPass { }
    private static readonly PentagramOptionPass Pass8 = new();
    private static readonly JewelOptionPass Pass9 = new();
    private static readonly Dictionary<int, float> NoFloats = new();

    /// <summary>
    /// pass#8 + pass#9 相位 0（原版 <c>sub_1404018B0</c> L1706/1707 连续两调，#8 在前）。
    /// ★ 桶的每轮清零 = 原生 <c>sub_1404A79C0</c>（<c>CharacterCalcAttribute</c> 头部调用）：
    /// 3×OWORD 清 2804..2847 + <c>memset(+2848, 0, 0xCC)</c> 清 2848..3051 —— 本仓由
    /// <see cref="ObjectContributionLedger"/> 的「本轮贡献 − 上轮贡献」差值等价实现，
    /// ⇒ <b>门失败（空缓存/卸下五芒星）也必须走一次空贡献 Apply</b>，否则旧贡献滞留对象。
    /// </summary>
    public static Stats ApplySecondPhase(
        CharacterAttributes attrs, ItemSlot[]? inventory, ItemTable table, GameObject? go)
    {
        ArgumentNullException.ThrowIfNull(attrs);
        ArgumentNullException.ThrowIfNull(table);

        var ints8 = new Dictionary<int, int>();
        var ints9 = new Dictionary<int, int>();
        int applied8 = 0, invalid = 0, applied9 = 0, unknown = 0, oorSelector = 0;

        if (inventory is not null
            && PentagramSlot < inventory.Length && inventory[PentagramSlot] is { } pentSlot
            && pentSlot.EquipmentOccupiedFlag != 0)
        {
            // 原生门：itemIndex ≤ 0x2BFF ∧ 表项存在 ∧ 表项 +0 ≤ 0x2BFF ∧ ItemGroup == 25
            // —— 与 <see cref="ItemTable.IsPentagramItem"/>（sub_140379430）逐字同形。
            ushort itemIndex = pentSlot.ItemIndex;
            if (itemIndex <= ItemTable.ItemIndexMax && table.IsPentagramItem(itemIndex))
            {
                // 原生缓存 = obj+2408（mode 0 那张）；会话缓存缺（DS 回帧未到）⇒ 全 0xFF ⇒ 门必败。
                if (go?.Session?.PentagramJewelOptions0 is { } cache)
                {
                    ApplyPentagramOptions(pentSlot, itemIndex, cache, ints8, ref applied8, ref invalid);
                    ApplyJewelOptions(pentSlot, cache, ints9, ref applied9, ref unknown, ref oorSelector);
                }
            }
        }

        // 原生 sub_1404A79C0 每轮无条件清桶 ⇒ 贡献账本必须每轮对账（空贡献 = 回退旧值）；
        // go == null（自检/无对象路径）只算账不写对象。
        if (go is not null)
        {
            ObjectContributionLedger.Apply(go, Pass8, ints8, NoFloats);
            ObjectContributionLedger.Apply(go, Pass9, ints9, NoFloats);
        }

        return new Stats(applied8, applied9, unknown, oorSelector);
    }

    // ==================== pass#8：sub_1404103E0 ====================

    /// <summary>
    /// #8 主体：Pentagram 行 → 7 个 OptionNum → Errtel 行 → 五位门 → switch 桶。
    /// <c>Type_i == -1</c> ⇒ 该位无门（部署件常态，如 <c>Type5="-1"</c>）。
    /// </summary>
    private static void ApplyPentagramOptions(
        ItemSlot pentSlot, ushort itemIndex, byte[] cache,
        Dictionary<int, int> ints, ref int applied, ref int invalidOptions)
    {
        if (!PentagramOptionTable.Current.TryGetPentagram(itemIndex, out PentagramOptionTable.PentagramRow? pentagram)
            || pentagram is null)
        {
            return;
        }

        for (int n = 0; n < pentagram.OptionNums.Length; n++)
        {
            int optionNum = pentagram.OptionNums[n];
            if (!PentagramOptionTable.Current.TryGetErrtel(optionNum, out PentagramOptionTable.ErrtelRow? errtel)
                || errtel is null)
            {
                continue;
            }

            bool allPass = true;
            for (int t = 0; t < 5; t++)
            {
                int type = errtel.Types[t];
                if (type == -1)
                {
                    continue;                                   // 原生：dword == -1 ⇒ 跳过该位门
                }

                if (type < 0 || ElementOptionFirst + type >= ItemSlot.Size)
                {
                    allPass = false;                            // 登记偏差①：原生无界读，本仓拒
                    break;
                }

                int idx = pentSlot.GetByte(ElementOptionFirst + type);
                if (idx >= MaxElementIndex
                    || cache[(idx * PentagramJewelLinkProtocol.CacheStride) + 1] != (byte)idx
                    || cache[(idx * PentagramJewelLinkProtocol.CacheStride) + 6] < errtel.Levels[t]
                    || (cache[(idx * PentagramJewelLinkProtocol.CacheStride) + 2] >> 4) < errtel.Ranks[t])
                {
                    allPass = false;
                    break;
                }
            }

            if (!allPass)
            {
                continue;
            }

            AddPentagramOption(ints, optionNum, errtel.Value, ref applied, ref invalidOptions);
        }
    }

    /// <summary>
    /// #8 的选项号 → 桶（原生 switch 逐支照抄，<c>v15[0]</c>=选项号、<c>v15[1]</c>=Value）：
    /// <c>1/34/61 → 2804+2808</c>（两桶同加，一手伪码 <c>goto LABEL_35</c> 链）·
    /// <c>2/21/62 → 2804</c> · <c>3/22/63 → 2808</c> · <c>4/23/24/25/64/65/66 → 2812</c> ·
    /// <c>5/30 → 2840</c> · <c>26/42/68 → 2816</c> · <c>27/43/69 → 2820</c> ·
    /// <c>28 → 2832</c> · <c>29 → 2844</c> · <c>41/67 → 2836</c>；
    /// <c>0</c> 空操作；其余按原生打 <c>[PentagramSystem][InsertOption] Invalid Option</c>（计 <paramref name="invalidOptions"/>）。
    /// </summary>
    private static void AddPentagramOption(
        Dictionary<int, int> ints, int optionNum, int value, ref int applied, ref int invalidOptions)
    {
        void Add(int offset)
        {
            if (value != 0)
            {
                ints[offset] = ints.TryGetValue(offset, out int old) ? old + value : value;
            }
        }

        switch (optionNum)
        {
            case 0:
                return;                                         // 原生 case 0 → LABEL_44（无写入）
            case 1:
            case 34:
            case 61:
                Add(2804);
                Add(2808);
                break;
            case 2:
            case 21:
            case 62:
                Add(2804);
                break;
            case 3:
            case 22:
            case 63:
                Add(2808);
                break;
            case 4:
            case 23:
            case 24:
            case 25:
            case 64:
            case 65:
            case 66:
                Add(2812);
                break;
            case 5:
            case 30:
                Add(2840);
                break;
            case 26:
            case 42:
            case 68:
                Add(2816);
                break;
            case 27:
            case 43:
            case 69:
                Add(2820);
                break;
            case 28:
                Add(2832);
                break;
            case 29:
                Add(2844);
                break;
            case 41:
            case 67:
                Add(2836);
                break;
            default:
                invalidOptions++;                               // [PentagramSystem][InsertOption] Invalid Option
                return;
        }

        applied++;
    }

    // ==================== pass#9：sub_140410F30 ====================

    /// <summary>
    /// #9 主体：五个固定元素选项号（+255..+259）逐个对缓存行取复合键
    /// <c>ItemType(u16) + (ItemSection &lt;&lt; 9)</c>，按 rank 1..5 查
    /// <see cref="PentagramJewelOptionTable"/>（线性首中，与原版 64B 步进线性扫同形）。
    /// 每个命中 rank 立即施加（原版逐 rank goto 链，不要求五位全过）。
    /// </summary>
    private static void ApplyJewelOptions(
        ItemSlot pentSlot, byte[] cache, Dictionary<int, int> ints,
        ref int applied, ref int unknownIndexes, ref int outOfRangeSelectors)
    {
        PentagramJewelOptionTable table = PentagramJewelOptionTable.Current;
        for (int i = 0; i < 5; i++)
        {
            int idx = pentSlot.GetByte(ElementOptionFirst + i);
            if (idx >= MaxElementIndex)
            {
                continue;
            }

            int rec = idx * PentagramJewelLinkProtocol.CacheStride;
            if (cache[rec + 1] != (byte)idx)
            {
                continue;
            }

            int itemIndex = BinaryPrimitives.ReadUInt16LittleEndian(cache.AsSpan(rec + 4, 2))
                + (cache[rec + 3] << 9);
            for (int rank = 1; rank <= 5; rank++)
            {
                int rankOption = cache[rec + (2 * rank) + 5];
                int selector = cache[rec + (2 * rank) + 6];
                if (!table.TryFind(itemIndex, rank, rankOption, out PentagramJewelOptionTable.Row? row)
                    || row is null)
                {
                    continue;
                }

                if (selector >= row.Values.Length)
                {
                    // 登记偏差②：原生读 44B 栈拷贝越界（UB）；本仓跳过并计数。
                    outOfRangeSelectors++;
                    continue;
                }

                AddJewelIndex(ints, row.Index, row.Values[selector], ref applied, ref unknownIndexes);
            }
        }
    }

    /// <summary>
    /// <c>sub_140411250</c> 的完整 switch（<c>[PentagramSystem][InsertJewelOption]</c>）：
    /// JewelInfo 行的 <c>Index</c> 列 → 桶（对象 dword 偏移）。
    /// <c>230/231/240/254</c> 空操作（原版显式 return）；其余未列值打
    /// <c>Unk Index</c> 日志（计 <paramref name="unknownIndexes"/>，不抛）。
    /// </summary>
    private static void AddJewelIndex(
        Dictionary<int, int> ints, int index, int value, ref int applied, ref int unknownIndexes)
    {
        void Add(int offset)
        {
            if (value != 0)
            {
                ints[offset] = ints.TryGetValue(offset, out int old) ? old + value : value;
            }
        }

        switch (index)
        {
            case 0: case 200: case 204: case 250: Add(2848); break;
            case 20: case 120: Add(2852); break;
            case 21: case 121: Add(2856); break;
            case 40: Add(2860); break;
            case 30: Add(2864); break;
            case 31: Add(2868); break;
            case 10: case 110: Add(2872); break;
            case 11: case 111: Add(2876); break;
            case 12: case 112: Add(2880); break;
            case 13: case 113: Add(2884); break;
            case 14: case 114: Add(2888); break;
            case 50: case 201: case 205: case 251: Add(2892); break;
            case 70: case 170: Add(2896); break;
            case 71: case 171: Add(2900); break;
            case 60: case 160: Add(2912); break;
            case 61: case 161: Add(2916); break;
            case 62: case 162: Add(2920); break;
            case 63: case 163: Add(2924); break;
            case 64: case 164: Add(2928); break;
            case 252: Add(2932); break;
            case 130: Add(2936); break;
            case 131: Add(2940); break;
            case 100: case 140: case 202: Add(2944); break;
            case 253: Add(2948); break;
            case 150: case 190: case 203: Add(2952); break;
            case 180: Add(2956); break;
            case 181: Add(2960); break;
            case 80: Add(2964); break;
            case 81: Add(2968); break;
            case 90: Add(2972); break;
            case 210: Add(3000); break;
            case 211: Add(3004); break;
            case 212: Add(3008); break;
            case 220: Add(3016); break;
            case 221: Add(3024); break;
            case 222: Add(3032); break;
            case 223: Add(3040); break;
            case 224: Add(3044); break;
            case 230: case 231: case 240: case 254:
                return;                                         // 原生空操作支
            default:
                unknownIndexes++;                               // [PentagramSystem][InsertJewelOption] Unk Index
                return;
        }

        applied++;
    }
}
