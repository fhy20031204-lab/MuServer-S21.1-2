using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// 背包账本 —— 原版 <c>sess+1176</c>（<c>*(QWORD*)(sess + 147*8)</c>）起的
/// <b>239 槽 × 312B</b> 数组。
///
/// <para><b>权威底稿</b>：<c>docs/背包槽312B权威布局_2026-09-18.md</c>
/// （由 <c>sub_1403933B0</c> 展开器 + <c>sub_140378DE0</c> 清空函数 + <c>sub_140405210</c> 装载器三源还原）。</para>
///
/// <para><b>数据源</b>：DS 选角回包（9152B）。装载器 <c>sub_140405210</c> 的循环：</para>
/// <code>
/// for ( n = 0; n < 239; ++n )
/// {
///     sub_140378DE0(*(QWORD*)(sess + 1176) + 312LL * n);          // 先清槽
///     if ( sub_1403933B0(v406, v457, DS回包 + 116 + 25LL * n) )    // 25B/件 → 展开
///         ...
/// }
/// </code>
///
/// <para><b>实装边界（诚实登记 · 第二十五轮回改）</b>：本类忠实实装展开器的<b>全部位解包</b>（约 15/20 个字段）；
/// 三处**表依赖分支**中 <b>两处</b>未实装（对应字段留清空值），第三处<b>已实装</b>：</para>
/// <list type="bullet">
/// <item><c>+36</c> 耐久的**上限 clamp**（<c>dword_142C43D88</c> 只读表 + <c>flt_14083F8C8</c> 特值）—— 本类取 <c>(float)a3[2]</c>；</item>
/// <item>★ <c>+226</c> 的**掩码子句** <c>dword_144561B18[2*n] &gt; 0x2BFF</c> —— **已实装**：本类经
///   <c>ItemOptionMaskExemptions.IsRegistered</c> 判该子句（见 <c>Flag226</c> 展开处的四子句），
///   原载「本类按「表缺失 ⇒ 子句 false」走，即**不掩码**」是**第六轮接上豁免表时没回头改的旧说法**
///   （代码地图 §十 第二十一轮列为「注释与实现相反」④，本轮回改；该条严重度高于同期另三条，
///   因为它不是某一轮的漏改，而是跨轮未追平）；</item>
/// <item><c>+248</c> / <c>+260</c>（技能/等级类，分支涉及 <c>sub_14048C020</c> / <c>sub_140379490</c> / <c>%5</c> 等）—— 本类留清空值。
///   ★ 第一百零五轮：**编码侧**该表依赖已一手重裁定（<c>sub_1403E5870</c> 全表填 -1 ⇒ 普通物品恒走
///   LABEL_7 ⇒ a2[9] 必写 bits、a2[10] 取 slot[248]；详见 <see cref="ItemRecordEncoder"/> 类注释），
///   金标构造器已随本轮统一；**解码侧**的 slot[248]=record[10] 分支仍未建模（本条维持登记）。</item>
/// </list>
/// <para>⇒ 两处未实装的差异**已登记、不猜**。表依赖清单见底稿 §五。</para>
/// </summary>
internal static class InventoryLedger
{
    /// <summary>背包槽数（原版循环上界 <c>239</c>）。</summary>
    public const int SlotCount = 239;

    /// <summary>背包槽内装备占用标志偏移（原版 <c>+228</c>）。</summary>
    public const int EquipmentOccupiedFlagOffset = 228;

    /// <summary>装备区槽数（槽 <c>0..11</c>）。</summary>
    public const int EquipmentSlotCount = 12;

    /// <summary>原版装备占用刷新额外检查的槽号。</summary>
    public const int ExtraEquipmentSlot = 236;

    /// <summary>单槽字节数。</summary>
    public const int SlotSize = ItemSlot.Size;

    /// <summary>DS 选角回包里物品记录的起始偏移。</summary>
    public const int ReplyItemsOffset = 116;

    /// <summary>DS 选角回包里每件物品的字节数。</summary>
    public const int ReplyItemStride = 25;

    /// <summary>从 DS 选角回包装载整个背包。</summary>
    public static ItemSlot[] FromDataServerSelectReply(ReadOnlySpan<byte> reply, ItemTable? table = null)
    {
        var slots = new ItemSlot[SlotCount];
        for (int i = 0; i < SlotCount; i++)
        {
            slots[i] = ItemSlot.CreateCleared();
        }

        int needed = ReplyItemsOffset + ReplyItemStride * SlotCount;
        if (reply.Length < needed)
        {
            // 回包不足以覆盖 239 件 —— 全部留空槽（不猜）。
            return slots;
        }

        for (int i = 0; i < SlotCount; i++)
        {
            ReadOnlySpan<byte> record = reply.Slice(ReplyItemsOffset + ReplyItemStride * i, ReplyItemStride);
            ItemRecordDecoder.DecodeInto(slots[i], record, table);
            // 原生选角装载器对每槽尾调 sub_14037A450（内含 sub_14037D100 计价）—— 表就绪时补 +136/+132。
            if (table is not null && ItemValueTable.Current.IsLoaded)
            {
                ItemValueTable.Current.ApplySlotPrice(slots[i], table);
            }
        }

        RebuildEquipmentOccupiedFlags(slots);
        return slots;
    }

    /// <summary>
    /// 原生 <c>sub_14038FE90</c>（伪码快照 <c>.ida-mcp/_gs_38fe90.txt</c>）的等价物 ——
    /// **按主码（可选等级）统计背包内该物品的数量**。
    ///
    /// <para><b>扫描范围 = 槽 <c>0 .. 上限-1</c></b>，上限随扩展等级（原码读 <c>*(u32*)(obj+2000)</c>）：
    /// <c>ext 0 → 76 · 1 → 108 · 2 → 140 · 3 → 172 · 其余 → 204</c>
    /// ★ 一手伪码 <c>_gs_38fe90.txt</c>：<c>n169</c>（73/105/137/169/201）只是**四槽步长的收尾点**，
    /// 主循环 <c>for (i = 0; i &lt; n169; i += 4)</c> 每轮处理 <c>i..i+3</c>，随后尾循环把 <c>i</c> 推到
    /// <c>n172</c>（76/108/140/172/204）⇒ 实际覆盖 <b>0..n172-1</b>（全背包直到当前扩展上限），
    /// 不是「只扫最后 4 槽」。（R164 首版按「4 槽窗口」实现，是误读，R168 订正。）</para>
    /// <para>命中 = 主码相等 ∧（<paramref name="level"/> 为 -1 ∨ 槽 <c>+8</c> 等级相等）；
    /// 计数法：表项**可堆叠**（<see cref="ItemEntry.ItemOverlap"/> ≠ 0）⇒ 取槽 <c>+36</c> 的 f32
    /// （堆叠件把数量放在耐久位，原码 <c>v5 += (int)*(float*)(槽+36)</c>），否则 <c>+1</c>。</para>
    /// <para>★ 与原生一致：<b>只扫这 4 个「任务/拾取」分段的槽</b>，不是整包计数 —— 别改成全背包。</para>
    /// </summary>
    /// <param name="slots">239 槽背包。</param>
    /// <param name="extLevel">扩展等级（<c>obj+2000</c>）。</param>
    /// <param name="itemIndex">物品主码。</param>
    /// <param name="level">-1 = 不限等级；否则要求槽 <c>+8</c> 相等。</param>
    /// <param name="table">物品表（判可堆叠；<c>null</c> 或缺行 ⇒ 按不可堆叠 <c>+1</c>）。</param>
    public static int CountByItem(
        ItemSlot[] slots, int extLevel, int itemIndex, int level, ItemTable? table = null)
    {
        ArgumentNullException.ThrowIfNull(slots);
        if (itemIndex < 0 || itemIndex > ItemRecordDecoder.ItemIndexMax)
        {
            return 0;
        }

        // 原码 n169/n172 两段的分界点只影响「四槽步长的收尾」，覆盖区间恒为 [0, n172)。
        int limit = extLevel switch
        {
            0 => 76,
            1 => 108,
            2 => 140,
            3 => 172,
            _ => 204,
        };

        bool stackable = table?.Find((ushort)itemIndex) is { ItemOverlap: not 0 };
        int total = 0;
        for (int slot = 0; slot < limit && slot < slots.Length; slot++)
        {
            ItemSlot record = slots[slot];
            if (record.ItemIndex != itemIndex)
            {
                continue;
            }

            if (level != -1 && record.Level != level)
            {
                continue;
            }

            total += stackable ? (int)record.GetSingle(36) : 1;
        }

        return total;
    }

    /// <summary>
    /// 25B 展开后的槽派生（X / +220 / +32 / 消费缩放）—— 原版在
    /// <c>sub_1403933B0</c> 尾调用 <c>sub_14037A450</c>。
    /// </summary>
    public static void DeriveAllSlots(ItemSlot[] slots, ItemTable table)
    {
        ArgumentNullException.ThrowIfNull(slots);
        foreach (ItemSlot slot in slots)
        {
            ItemDurability.ApplySlotDerivation(slot, table);
        }
    }

    /// <summary>
    /// <c>+228</c> 有效旗重建 —— 原码 <c>sub_1404018B0</c>（重算）重写面：
    /// <list type="number">
    /// <item><b>固定环</b> <c>0..11</c>：<c>if (_valid(槽)) 槽+228 = 1</c>；</item>
    /// <item><b>固定尾槽</b> <c>236 / 237 / 238</c>（槽基址 <c>+73632 / +73944 / +74256</c>）同款置位；
    /// ★ 旧实现只做 <c>0..11</c> 与 <c>236</c>，<b>漏了 237/238</b>（见类注释的登记）；</item>
    /// <item><b>动态槽</b> <c>obj+1360 / +1361 / +1362 / +1365</c>：先过槽域门
    /// <c>(u8)(v - 12) &lt;= 0xE2</c>（槽 ∈ <c>[12,238]</c>），再同款置位。</item>
    /// </list>
    /// <para><c>_valid</c> = <c>sub_140378EF0</c>（主码 <c>0 &lt;= n &lt; 11264</c>）；本仓
    /// <see cref="ItemSlot.ItemIndex"/> 是 u16 ⇒ 等价于「非 <c>0xFFFF</c> 且 ≤ <see cref="ItemRecordDecoder.ItemIndexMax"/>」。</para>
    /// <para>⚠ 原码另有<b>清位</b>面（重算环里 <c>sub_140393900</c> 复验失败 ⇒ <c>+228 = 0</c>，同一批槽）；
    /// 本方法不复制该清位面（它依赖 <c>sub_140393900</c> 的未建模判据），如实登记。</para>
    /// </summary>
    public static void RebuildEquipmentOccupiedFlags(ItemSlot[] slots)
    {
        RebuildEquipmentOccupiedFlags(slots, null);
    }

    /// <inheritdoc cref="RebuildEquipmentOccupiedFlags(ItemSlot[])"/>
    /// <param name="go">对象（四条动态槽号的唯一来源）；<c>null</c> ⇒ 只做固定环与三个尾槽。</param>
    public static void RebuildEquipmentOccupiedFlags(ItemSlot[] slots, GameObject? go)
    {
        ArgumentNullException.ThrowIfNull(slots);
        if (slots.Length != SlotCount)
        {
            throw new ArgumentException($"Inventory must contain exactly {SlotCount} slots.", nameof(slots));
        }

        for (int i = 0; i < EquipmentSlotCount; i++)
        {
            SetEquipmentOccupiedFlag(slots[i]);
        }

        SetEquipmentOccupiedFlag(slots[ExtraEquipmentSlot]);
        SetEquipmentOccupiedFlag(slots[ExtraEquipmentSlot + 1]);
        SetEquipmentOccupiedFlag(slots[ExtraEquipmentSlot + 2]);

        if (go is null)
        {
            return;
        }

        // 动态槽：+1360/+1361/+1362（召唤三元组来源槽）与 +1365（DarkSpiritPos）。
        ActiveSummonSlots? summon = go.Session?.SummonRefs;
        if (summon is not null)
        {
            for (int group = 0; group < ActiveSummonSlots.GroupCount; group++)
            {
                SetDynamicSlotFlag(slots, summon.GetSourceSlot(group));
            }
        }

        if (GameObjectStorage.TryGetU8(go, GameObjectProperties.DarkSpiritPos, out byte darkSpiritSlot))
        {
            SetDynamicSlotFlag(slots, darkSpiritSlot);
        }
    }

    /// <summary>动态槽置位（槽域门 <c>(u8)(v - 12) &lt;= 0xE2</c> ⇒ 槽 ∈ <c>[12,238]</c>；<c>0xFF</c> 哨兵域外）。</summary>
    private static void SetDynamicSlotFlag(ItemSlot[] slots, byte slotIndex)
    {
        if (unchecked((byte)(slotIndex - EquipmentSlotCount)) > DynamicSlotRangeMax)
        {
            return;
        }

        if (slotIndex < slots.Length)
        {
            SetEquipmentOccupiedFlag(slots[slotIndex]);
        }
    }

    /// <summary>动态槽域宽 —— 原码字面量 <c>0xE2</c>（226）⇒ 上沿（含）= 12+226 = 238。</summary>
    internal const byte DynamicSlotRangeMax = 0xE2;

    private static void SetEquipmentOccupiedFlag(ItemSlot slot)
    {
        slot.EquipmentOccupiedFlag = slot.ItemIndex <= ItemRecordDecoder.ItemIndexMax ? (byte)1 : (byte)0;
    }

    /// <summary>
    /// ★ 2026-11-03（高/危报告 <c>InventoryLedger.cs:118</c>）：<b>+228 的「清位面」</b>。
    ///
    /// <para><b>原码</b>：<c>sub_1404018B0</c> 在所有 pass 之前先调 <c>sub_140378EF0</c> 复验并
    /// 重写 <c>+228</c>；重算环里 <c>sub_140393900</c> 再复验一次，<b>不达标 ⇒ <c>+228 = 0</c></b>
    /// （S12 <c>ObjCalCharacter.cpp:239-248</c> / S13 <c>ObjectManager.cpp:4279-4283</c> 同款）。
    /// 本仓此前只按「槽非空」置 1、<b>永不回清</b> ⇒ <c>ValueGateOpen</c> 的第二门恒真，
    /// <c>GetDamageMin</c>/<c>GetBookSuccessRate</c> 一族对「需求不达标却穿在身上」的件返回偏大值。</para>
    ///
    /// <para><b>判据复用</b>：清位用的就是同一张表的同一道门 —— <see cref="ItemMoveExecutor.PassesTargetSlotGate"/>
    /// （= 原生 <c>sub_140390730</c> 全门序：主码 → 槽 0xFF → 等级+大师等级 → 五维（含记录
    /// <c>+250/+252</c> 减免）→ 16 职业列 → 槽类型 → 双手/盾 → 地图黑名单）。不另造一套规则。</para>
    ///
    /// <para><b>调用时机</b>：<see cref="CharacterRecalc.Recalculate"/> 的「聚合前」那一点
    /// （原版同一位置）。<paramref name="session"/> 或 <paramref name="table"/> 缺失 ⇒
    /// 退化为只重建、不清位（= 改前行为，不假装校验过）。</para>
    /// </summary>
    /// <returns>被清掉的槽数。</returns>
    public static int VerifyEquipmentOccupiedFlags(
        ItemSlot[] slots,
        ClientSession? session,
        ItemTable? table,
        GameObject? go = null,
        Action<string>? info = null)
    {
        ArgumentNullException.ThrowIfNull(slots);
        RebuildEquipmentOccupiedFlags(slots, go);

        if (session?.Attributes is null || table is null || table.Count == 0)
        {
            return 0;
        }

        int cleared = 0;
        for (int slotIndex = 0; slotIndex < slots.Length; slotIndex++)
        {
            ItemSlot slot = slots[slotIndex];
            if (slot.IsEmpty || slot.EquipmentOccupiedFlag == 0)
            {
                continue;
            }

            // 只对「装备区 / 特殊三槽 / 动态占用槽」复验（背包带由网格与账本自行约束）。
            if (!ItemMoveExecutor.IsEquipZoneSlot((ushort)slotIndex))
            {
                continue;
            }

            if (ItemMoveExecutor.PassesTargetSlotGate(
                    slot, (ushort)slotIndex, table, session, slots, out string? reason))
            {
                continue;
            }

            slot.EquipmentOccupiedFlag = 0;
            cleared++;
            info?.Invoke(
                $"[Recalc] 槽 {slotIndex} 主码 0x{slot.ItemIndex:X4} 复验失败（{reason}）⇒ +228 = 0" +
                "（原版 sub_140393900 清位面）");
        }

        return cleared;
    }

    /// <summary>已占用的槽数（<c>+6 != 0xFFFF</c>）。</summary>
    public static int CountUsed(ItemSlot[] slots)
    {
        int used = 0;
        foreach (ItemSlot slot in slots)
        {
            if (!slot.IsEmpty)
            {
                used++;
            }
        }

        return used;
    }
}

/// <summary>
/// 25B 物品记录 → 312B 槽展开器（原版 <c>sub_1403933B0</c>，5,146 字符）。
///
/// <para><b>空槽哨兵</b>（原版在清槽**之前**就 return 0，即空记录**不动**目标槽）：</para>
/// <code>
/// a3[0] == 0xFF  &amp;&amp;  (a3[7] &amp; 0x80) != 0  &amp;&amp;  (a3[9] &amp; 0xF0) == 0xF0
/// </code>
/// <para>（原版第三子句写作 <c>(((a3[9] &amp; 0xF0) == 0xF0) &amp; a3[9])</c>，其中 <c>&amp; a3[9]</c> 是
/// <c>(bool)a3[9]</c> 且恒真 —— 因为 <c>a3[9] &amp; 0xF0 == 0xF0</c> 已蕴含 <c>a3[9] ≠ 0</c>。）</para>
///
/// <para>⚠ <b>空槽不能靠主码范围判断</b>：哨兵算出的 <c>n6726 = 0x1FFF</c>
/// （<c>a3[9]</c> bit0 置位时为 <c>0x3FFF</c>）—— <c>0x1FFF</c> <b>落在合法域内</b>。
/// ⇒ 那三个子句的显式判据是**不可省的**。（该结论由自检当场纠正，
/// 见 <c>SelfTest.VerifyInventoryLedger</c>。）</para>
///
/// <para><b>物品主码是位打包的</b>（不是直读 u16）：</para>
/// <code>
/// n6726 = a3[0] | ((a3[7] &amp; 0x80) * 2) | ((a3[9] &amp; 0xF0) * 32) | ((a3[9] &amp; 1) &lt;&lt; 13)
/// 即  bits 0-7  = a3[0]
///     bit  8    = a3[7] bit7
///     bits 9-12 = a3[9] bits 4-7
///     bit  13   = a3[9] bit0
/// </code>
/// <para>合法域 <c>≤ 0x2BFF</c>。</para>
/// <para>⚠ <b>空槽不能靠主码范围判断</b>：哨兵记录（<c>a3[0]=0xFF ∧ a3[7] bit7 ∧ a3[9] 高半字节=0xF</c>）
/// 算出的主码是 <c>0x1FFF</c>（或 <c>a3[9]</c> bit0 置位时 <c>0x3FFF</c>）——
/// <c>0x1FFF</c> <b>落在合法域内</b>。⇒ 那三个子句的显式判据是**不可省的**，
/// 主码范围校验不能替代它。（该结论由自检当场纠正，见 <c>SelfTest.VerifyInventoryLedger</c>。）</para>
///
/// <para><b>字节序提醒</b>：序列号 <c>a3[3..6]</c> 是**大端**装配（<c>a3[3]</c> 为最高字节），
/// 而主码 <c>+6</c>、等级 <c>+8</c> 是 16 位存储（**小端**）。
/// **按结构记字节序，不跨结构外推**（铁律 17）。</para>
/// </summary>
internal static class ItemRecordDecoder
{
    /// <summary>25B 记录长度。</summary>
    public const int RecordSize = 25;

    /// <summary>物品主码合法上限（<c>0x2BFF</c>）；<c>≥ 0x2C00</c> 视为无效。</summary>
    public const int ItemIndexMax = 0x2BFF;

    // ---- 25B 记录内偏移 ----
    private const int RItemLow = 0;      // a3[0]  主码低 8 位
    private const int RFlags1 = 1;       // a3[1]  等级 + 三个标志
    private const int RDurability = 2;   // a3[2]  耐久
    private const int RSerialHi = 3;     // a3[3]  序列号最高字节
    private const int RSerial3 = 4;      // a3[4]
    private const int RSerial2 = 5;      // a3[5]
    private const int RSerialLo = 6;     // a3[6]  序列号最低字节
    private const int RFlags7 = 7;       // a3[7]
    private const int RFlags8 = 8;       // a3[8]  → +226
    private const int RFlags9 = 9;       // a3[9]  主码高位 + 三个标志
    private const int RSkill10 = 10;     // a3[10] → +248/+260（表依赖）
    private const int ROpt11 = 11;       // a3[11..14] → +255
    private const int ROpt15 = 15;       // a3[15]     → +259
    private const int ROpt16 = 16;       // a3[16..17] → +272
    private const int ROpt18 = 18;       // a3[18]     → +274
    private const int ROpt19 = 19;       // a3[19..22] → +276
    private const int ROpt23 = 23;       // a3[23..24] → +280

    /// <summary>
    /// 空槽哨兵判据（见类注释）。命中时原版**直接 return 0**，既不写目标槽也不清槽。
    /// </summary>
    public static bool IsEmptyRecord(ReadOnlySpan<byte> record)
    {
        return record.Length >= RecordSize
            && record[RItemLow] == 0xFF
            && (record[RFlags7] & 0x80) != 0
            && (record[RFlags9] & 0xF0) == 0xF0;
    }

    /// <summary>按位装配物品主码（不判有效性）。</summary>
    public static ushort DecodeItemIndex(ReadOnlySpan<byte> record)
    {
        int value = record[RItemLow]
                  | ((record[RFlags7] & 0x80) * 2)
                  | ((record[RFlags9] & 0xF0) * 32)
                  | ((record[RFlags9] & 1) << 13);
        return (ushort)value;
    }

    /// <summary>
    /// 把 25B 记录展开进 312B 槽。返回 <c>false</c> 表示空记录（**未改动目标槽**，与原版一致）。
    ///
    /// <para>调用方须自行保证目标槽已是「清空态」—— 原版装载器在调用本函数前
    /// 先对每槽跑了一次 <c>sub_140378DE0</c>。</para>
    /// </summary>
    public static bool DecodeInto(ItemSlot slot, ReadOnlySpan<byte> record, ItemTable? table = null)
    {
        if (record.Length < RecordSize)
        {
            return false;
        }

        if (IsEmptyRecord(record))
        {
            return false;
        }

        // ---- 主码（位打包）----
        ushort itemIndex = DecodeItemIndex(record);
        slot.ItemIndex = itemIndex;

        // ---- 直通字段 ----
        slot.Flag200 = (byte)(record[RFlags1] >> 7);
        slot.Flag201 = (record[RFlags1] & 4) != 0 ? (byte)1 : (byte)0;
        slot.Flag202 = (byte)((record[RFlags1] & 3) + ((record[RFlags7] >> 4) & 4));
        slot.Level = (ushort)((record[RFlags1] >> 3) & 0xF);

        // 序列号：a3[3] 最高字节 → 大端装配
        slot.Serial = (uint)(record[RSerialLo]
                           | (record[RSerial2] << 8)
                           | (record[RSerial3] << 16)
                           | (record[RSerialHi] << 24));

        // ★ 2026-10-31 修 C24：原生 sub_1403933B0 两支 ——
        //   ① 主码 == 6726 ⇒ 耐久 = flt_14083F8C8（二进制实测 2.0f）；
        //   ② 表项最大耐久 `dword_142C43D88[136*idx]` ≠ 0 ⇒ min(表值, 记录值)。
        float durability = itemIndex == 6726 ? 2.0f : record[RDurability];
        if (table?.Find(itemIndex) is { Durability: > 0 } item)
        {
            durability = Math.Min(item.Durability, durability);
        }

        slot.Durability = durability;

        slot.Flag203 = (byte)(record[RFlags7] & 0x3F);
        slot.Flag254 = (byte)(16 * (record[RFlags9] & 8));
        slot.Flag230 = (record[RFlags9] & 2) != 0 ? (byte)1 : (byte)0;
        slot.Flag229 = (record[RFlags9] & 4) != 0 ? (byte)1 : (byte)0;

        // ---- +226 阶段一：原版 25B 解码器 sub_1403933B0 自己的四子句（底稿 §4.4）。
        //   第三子句 `(n >= 0x2C00 || dword_144561B18[2n] > 0x2BFF)` 的表语义已按 live 实测结案：
        //   登记行 表[2n] == n（且 表[2n+1] == 3）、未登记行 = 0xFFFFFFFF ⇒ 该子句等价于
        //   「主码没登记」⇒ 绝大多数物品都会触发掩码，231 个已登记码豁免
        //   （判据见 ItemOptionMaskExemptions，判决全文见总账 §十九）。
        // ★ 这只是**第一阶段**：原版随后在 sub_14037A450（本仓 ItemDurability.ApplySlotDerivation）
        //   里拿这个值当 a7 再算一次并**覆写** +226，那一阶段多出「非法编码 ⇒ 0」一档，
        //   槽 +227 也在那里产出 ⇒ 见 SetItemOptionLevel.Normalize。----
        byte v12 = record[RFlags8];
        bool nibblePairSkips = (v12 & 0x30) is 0x10 or 0x20;   // 该两值下首子句为假 ⇒ 跳过掩码
        bool notRegistered = itemIndex >= 0x2C00
                             || !ItemOptionMaskExemptions.IsRegistered(itemIndex);
        bool notNear6644 = (ushort)(itemIndex - 6644) > 3;
        bool notNear6649 = (ushort)(itemIndex - 6649) > 3;
        slot.Flag226 = !nibblePairSkips && notRegistered && notNear6644 && notNear6649
            ? (byte)(v12 & 0xF)
            : v12;

        // ---- +255 / +259：a3[11..15] 任一非 0 才拷，否则 -1 ----
        if (record[ROpt11] != 0 || record[ROpt11 + 1] != 0 || record[ROpt11 + 2] != 0
            || record[ROpt11 + 3] != 0 || record[ROpt15] != 0)
        {
            slot.Word255 = BinaryPrimitives.ReadUInt32LittleEndian(record.Slice(ROpt11, 4));
            slot.Byte259 = record[ROpt15];
        }
        else
        {
            slot.Word255 = 0xFFFFFFFF;
            slot.Byte259 = 0xFF;
        }

        // ---- +248 / +260：镜像判据（sub_1403933B0 首段，★ 第一百零六轮实装）----
        // 默认（五触发全否）：slot[248] = record[10]、slot[260] = 0xFF；
        // 五触发（带选项/IG25/IG26/IG8∧KindA44/{6288,6289,6292}/6649..6652）：
        //   slot[248] = 0、slot[260] = record[10]（+ muun 类的位扩展/宠物书的 %5 归一值变体，
        //   后两者依赖 muun 表列值与 rand()（sub_1404B46A0）—— 值域登记未建模，结构分支已 faithful）。
        bool takes260Decode = MuunInfoTable.Current.TakesRec260(
            itemIndex,
            hasOptions: MuunInfoTable.HasLiveOption(itemIndex, slot.Raw));
        if (takes260Decode)
        {
            slot.SetByte(248, 0);
            slot.SetByte(260, record[RSkill10]);
        }
        else
        {
            slot.SetByte(248, record[RSkill10]);
            slot.SetByte(260, 0xFF);
        }

        // ---- +272 / +274：a3[16..18] 任一非 0 才拷，否则 -1 ----
        if (record[ROpt16] != 0 || record[ROpt16 + 1] != 0 || record[ROpt18] != 0)
        {
            slot.Word272 = BinaryPrimitives.ReadUInt16LittleEndian(record.Slice(ROpt16, 2));
            slot.Byte274 = record[ROpt18];
        }
        else
        {
            slot.Word272 = 0xFFFF;
            slot.Byte274 = 0xFF;
        }

        // ---- +276 / +280：a3[19..24] 任一非 0 才拷，否则 0 ----
        if (record[ROpt19] != 0 || record[ROpt19 + 1] != 0 || record[ROpt19 + 2] != 0
            || record[ROpt19 + 3] != 0 || record[ROpt23] != 0 || record[ROpt23 + 1] != 0)
        {
            slot.Dword276 = BinaryPrimitives.ReadUInt32LittleEndian(record.Slice(ROpt19, 4));
            slot.Word280 = BinaryPrimitives.ReadUInt16LittleEndian(record.Slice(ROpt23, 2));
        }
        else
        {
            slot.Dword276 = 0;
            slot.Word280 = 0;
        }

        return true;
    }
}

/// <summary>
/// 312B 槽 → 25B **数据库记录**编码器 —— 原版 <c>FUN_140379720</c>
/// （S20.2 GS 反编译一手：<c>reference/MU-S20.2-3-server_re/decompiled/GameServer/GameServer_recovered.c</c>
/// <c>/* FUN_140379720 @ 140379720 */</c>）——
/// 即 <see cref="ItemRecordDecoder"/>（原版 <c>FUN_140379B20 @ 140379B20</c>）的**逆函数**。
///
/// <para><b>为什么需要它</b>：所有**成功路径**都要携带 25B 物品记录
/// （<c>0x22 Get</c> 回帧、<c>0x23 Drop</c> 落地、DS 0x30 存档 blob、EXDS 800B 商店块），
/// ⇒ 它是物品族与商店族成功路径的**共同前置**。</para>
///
/// <para><b>★ 2026-10-30 纠错（EX29-03 根因）</b>：本类旧实现直接委托
/// <see cref="ItemSlot.EncodeAppearance15"/>（原版 <c>sub_140392DA0</c>）。那是
/// **15B 客户端外观**编码器：主码高位落在 <c>a2[3]</c>/<c>a2[5]</c>、**不写序列号**、
/// <c>[7..10]</c> 写的是选项字节 <c>slot[255..258]</c>。DB25 的布局完全不同
/// （主码高位在 <c>a2[7]</c> bit7 与 <c>a2[9]</c>、序列号占 <c>a2[3..6]</c> 大端、选项在
/// <c>[11..24]</c>）⇒ 两者混用会让**主码 ≥ 0x100 的物品编出别的码**
/// （实测：主码 <c>0x0064</c> 编出后按 DB25 解回 <c>0x3F64 = 16228</c>），
/// 直接击穿商店 800B 块构造、EXDS 物品分类（<c>ItemDefinitionCatalog.ItemKey</c>）
/// 与 <c>CharacterSaveInventoryCodec</c> 的记录校验。旧自检把「客户端序」当成记录序钉住
/// （见 <c>SelfTest.VerifyInventoryLedger</c> 旧断言），所以一直绿。</para>
///
/// <para><b>逐字节对应（<c>0x140379720</c> 伪码逐条，<c>a2</c>=25B 记录 · <c>a3</c>=312B 槽）</b>：</para>
/// <code>
/// a2[0]      = slot[6]                                  主码低字节
/// a2[1]      = 8*slot[8] | slot[200]&lt;&lt;7 | slot[201]&lt;&lt;2 | (slot[202]&amp;3)
/// a2[2]      = (byte)(int)(float)slot[36]               耐久 f32 截断
/// a2[3..6]   = slot[3] slot[2] slot[1] slot[0]          序列号（大端；slot[0..3] = 本机 LE u32）
/// a2[7]      = ((slot[6]&gt;&gt;1)&amp;0x80) | (slot[202]&gt;3 ? 0x40:0) | slot[203]
/// a2[8]      = slot[226]，四子句全真时取低半字节（同解码器镜像判据）
/// a2[9]      = ((slot[6]&gt;&gt;5)&amp;0xF0) | ((slot[254]&gt;&gt;4)&amp;8)
///              | 2*(slot[230]&amp;1) | 4*(slot[229]&amp;1) | ((slot[6]&gt;&gt;13)&amp;1)
/// a2[10]     = slot[260] / slot[248]                    TakesRec260 仲裁
/// a2[11..14] = slot[255..258] · a2[15] = slot[259]
/// a2[16..17] = slot[272..273] · a2[18] = slot[274]
/// a2[19..22] = slot[276..279] · a2[23..24] = slot[280..281]
/// </code>
///
/// <para><b>与 <c>CharacterSaveInventoryCodec</c> 的关系</b>：存档侧「新建记录」支早已按同一
/// DB25 布局逐字段写并做解码往返校验（<c>CharacterSaveProtocol.cs</c>），本类此前是**第二份
/// 且错误**的实现；现两处布局一致，<c>SelfTest</c> 的 25B 往返断言即可同时守住两者。</para>
///
/// <para><b>仍登记的值域偏差</b>：<c>a2[10]</c> 的 <c>TakesRec260</c> 五触发里 IG25/IG26 的
/// 「<c>%5</c> 归一 / 位扩展」值变体依赖 muun 表列值与 <c>rand()</c>（原版 <c>sub_1404B46A0</c>），
/// 本仓只建模结构分支（实施见 <see cref="MuunInfoTable.TakesRec260"/>）。</para>
/// </summary>
internal static class ItemRecordEncoder
{
    /// <summary>把 312B 槽编成 25B DB 记录（原版 <c>0x140379720</c>）。</summary>
    public static byte[] Encode(ItemSlot slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        var record = new byte[ItemRecordDecoder.RecordSize];
        ReadOnlySpan<byte> raw = slot.Raw;
        int index = BinaryPrimitives.ReadUInt16LittleEndian(raw.Slice(6, 2));

        // 0x140379720 首段：主码不在建模域（<0 / >0x29FF / 0x1A13 / 0x1C40）时原版写
        // 两个 qword 常量镜像（_DAT_14080E010 / _UNK_14080E018）；常值本仓离线未取证，
        // 改用与存档侧 WriteEmptySentinel 同一套空槽哨兵（解码自洽、判据唯一）。
        if (index > 0x29FF || index == 0x1A13 || index == 0x1C40 || index < 0)
        {
            record[0] = 0xFF;
            record[7] = 0x80;
            record[9] = 0xF0;
            return record;
        }

        byte flags202 = raw[202];
        record[0] = raw[6];
        record[1] = (byte)((raw[8] << 3) | (raw[200] << 7) | (raw[201] << 2) | (flags202 & 3));
        record[2] = (byte)(int)BinaryPrimitives.ReadSingleLittleEndian(raw.Slice(36, 4));
        record[3] = raw[3];
        record[4] = raw[2];
        record[5] = raw[1];
        record[6] = raw[0];
        record[7] = (byte)(((index >> 1) & 0x80) | (flags202 > 3 ? 0x40 : 0) | raw[203]);

        byte flag226 = raw[226];
        if (((flag226 & 0x30) is not 0x10 and not 0x20)
            && (index >= 0x2C00 || !ItemOptionMaskExemptions.IsRegistered((ushort)index))
            && (ushort)(index + 0xE60C) > 3
            && (ushort)(index + 0xE607) > 3)
        {
            flag226 &= 0x0F;
        }
        record[8] = flag226;

        record[9] = (byte)(((index >> 5) & 0xF0)
            | ((raw[254] >> 4) & 8)
            | ((raw[230] & 1) << 1)
            | ((raw[229] & 1) << 2)
            | ((index >> 13) & 1));

        record[10] = MuunInfoTable.Current.TakesRec260((ushort)index, MuunInfoTable.HasLiveOption((ushort)index, raw))
            ? raw[260]
            : raw[248];

        raw.Slice(255, 4).CopyTo(record.AsSpan(11, 4));
        record[15] = raw[259];
        raw.Slice(272, 2).CopyTo(record.AsSpan(16, 2));
        record[18] = raw[274];
        raw.Slice(276, 4).CopyTo(record.AsSpan(19, 4));
        raw.Slice(280, 2).CopyTo(record.AsSpan(23, 2));
        return record;
    }
}

/// <summary>
/// 单个背包槽（312B）—— 原版 <c>sub_140378DE0</c> 的清空语义 + <c>sub_1403933B0</c> 的写入语义。
///
/// <para>内部保存**整块 312B**，这样金标向量可以逐字节钉住布局，
/// 而不仅钉住「已定名的那几个字段」。</para>
/// </summary>
internal sealed class ItemSlot
{
    /// <summary>槽字节数。</summary>
    public const int Size = 312;

    /// <summary>物品主码的空槽值。</summary>
    public const ushort ItemIndexEmpty = 0xFFFF;

    private readonly byte[] _raw;

    private ItemSlot(byte[] raw)
    {
        _raw = raw;
    }

    /// <summary>原始 312B（只读视图）。</summary>
    public ReadOnlySpan<byte> Raw => _raw;

    /// <summary>
    /// 按原版 <c>sub_140378DE0</c> 建一个清空态槽。
    /// <b>写入顺序照抄原版</b>（有重叠写入，顺序有意义）。
    /// </summary>
    public static ItemSlot CreateCleared()
    {
        var slot = new ItemSlot(new byte[Size]);
        slot.ClearInPlace();
        return slot;
    }

    /// <summary>
    /// ★ 原位清空（<c>sub_140378DE0</c> 的 39 条写入，作用于自身）——
    /// 地面物品状态机 case 7 的析构就是它（对象复用而非替换，外部持有的引用不失效）。
    /// </summary>
    internal void ClearInPlace()
    {
        Span<byte> s = _raw;

        // ---- 逐条照抄 sub_140378DE0（39 条写入，顺序即原版顺序）----
        s[4] = 0xFF;
        BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(0, 4), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(16, 4), 0);
        s[20] = 0;
        BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(22, 4), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(36, 4), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(44, 2), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(122, 2), 0);
        BinaryPrimitives.WriteUInt64LittleEndian(s.Slice(6, 8), 0xFFFF);      // +6 = 0xFFFF（空），+8..+13 = 0
        s.Slice(46, 16).Clear();
        s.Slice(62, 16).Clear();
        s.Slice(78, 16).Clear();
        s.Slice(94, 16).Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(124, 4), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(128, 2), 0);
        s[130] = 0;
        BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(140, 4), 0);
        BinaryPrimitives.WriteUInt64LittleEndian(s.Slice(144, 8), ulong.MaxValue);
        BinaryPrimitives.WriteUInt64LittleEndian(s.Slice(180, 8), 0);
        BinaryPrimitives.WriteUInt64LittleEndian(s.Slice(152, 8), ulong.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(188, 4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(200, 4), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(220, 4), 1065353216);  // 1.0f
        BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(225, 2), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(229, 2), 0);
        s[231] = 0;
        BinaryPrimitives.WriteUInt64LittleEndian(s.Slice(232, 8), 0);
        BinaryPrimitives.WriteUInt64LittleEndian(s.Slice(240, 8), 1);
        s[248] = 0;
        BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(250, 4), 0);
        s[254] = 0;
        BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(259, 2), 0xFFFF);     // +259..+260
        BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(255, 4), 0xFFFFFFFF); // +255..+258
        s[261] = 0;
        BinaryPrimitives.WriteUInt64LittleEndian(s.Slice(264, 8), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(272, 2), 0xFFFF);
        s[274] = 0xFF;
        BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(276, 4), 0xFFFFFFFF);
        BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(280, 2), 0xFFFF);
        BinaryPrimitives.WriteUInt64LittleEndian(s.Slice(284, 8), 0);
        BinaryPrimitives.WriteUInt64LittleEndian(s.Slice(304, 8), 0);
    }

    /// <summary>
    /// ★ 整槽 312B 拷贝 —— 原版落地/入包共用的 12×OWORD 拷贝链
    /// （<c>sub_1403AF020</c> / <c>sub_140391710</c>，逐字节等价）。
    /// </summary>
    internal void CopyFrom(ReadOnlySpan<byte> source)
    {
        source.Slice(0, Size).CopyTo(_raw);
    }

    /// <summary>槽是否为空（主码 == <c>0xFFFF</c>）。</summary>
    public bool IsEmpty => ItemIndex == ItemIndexEmpty;

    /// <summary>
    /// 原始字节读写 —— CustomJewel 兜底链对 <c>+255..259</c> socket 槽的逐字节操作需要
    /// （原版 <c>sub_1403FF4A0</c> 的 <c>0xFF→0xFE</c> 填充循环）。
    /// </summary>
    internal byte GetByte(int offset) => _raw[offset];

    internal void SetByte(int offset, byte value) => _raw[offset] = value;

    /// <summary>
    /// 读偏移处的 dword（LE）—— 12B 通知帧 <c>[8..11]</c> 需要读槽记录 <c>+232</c>
    /// （原版 <c>mov eax, [rsi+0E8h]</c>，一手反汇编 <c>0x14039697f</c>）。
    /// 312B 布局档把 <c>+232</c> 登记为 qword/待定，这里读的是它的**低 dword**。
    /// </summary>
    internal uint GetDword(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(_raw.AsSpan(offset, 4));

    /// <summary>
    /// 写偏移处的 dword（LE）—— 生产取号和周期回填写 <c>+232</c> 等字段；<c>+240</c>（视口档位分档用的
    /// <c>n40</c>）<b>无写入者</b>（离线零命中），要断言 <c>0x1A05</c> 那一支的四档就必须能置它。
    /// 与 <see cref="SetByte"/> 同为 internal 原始字段访问器；+240 目前仅自检写入。
    /// </summary>
    internal void SetDword(int offset, uint value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(_raw.AsSpan(offset, 4), value);

    /// <summary>按 f32 读槽内字段（如金币袋 7183 的金额 <c>+136</c>，一手 <c>((float*)v15)[34]</c>）。</summary>
    internal float GetSingle(int offset) => BinaryPrimitives.ReadSingleLittleEndian(_raw.AsSpan(offset, 4));

    internal void SetSingle(int offset, float value) =>
        BinaryPrimitives.WriteSingleLittleEndian(_raw.AsSpan(offset, 4), value);

    internal ushort GetUInt16(int offset) =>
        BinaryPrimitives.ReadUInt16LittleEndian(_raw.AsSpan(offset, 2));

    internal void SetUInt16(int offset, ushort value) =>
        BinaryPrimitives.WriteUInt16LittleEndian(_raw.AsSpan(offset, 2), value);

    // ---- 已解码字段（偏移见 docs/背包槽312B权威布局_2026-09-18.md §二）----
    //
    // ★ 2026-10-12：下列各字段的**一手 Lua 名**取自 sol2 总注册器 sub_14002E120 的
    //   v100(GameItem) 段（77 属性 / 偏移 0..308 全量），台账 = docs/gs_sol2_registrar.tsv，
    //   取证档 = docs/sol2总注册器_0x14002E120取证_2026-10-12.md §三/§五。
    //   按「只加注释不改名」的处置：C# 成员名保持原样（改名会波及全部引用点与 G7 文档断言），
    //   一手名以注释承载。二者偏移逐条吻合、零冲突。

    /// <summary><c>+0</c> 序列号（25B 记录 <c>a3[3..6]</c> **大端**装配）。★ 一手名 <c>m_Serial</c>。</summary>
    public uint Serial
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(_raw.AsSpan(0, 4));
        set => BinaryPrimitives.WriteUInt32LittleEndian(_raw.AsSpan(0, 4), value);
    }

    /// <summary><c>+6</c> 物品主码（<c>0xFFFF</c> = 空槽）。★ 一手名 <c>m_Index</c>。</summary>
    public ushort ItemIndex
    {
        get => BinaryPrimitives.ReadUInt16LittleEndian(_raw.AsSpan(6, 2));
        set => BinaryPrimitives.WriteUInt16LittleEndian(_raw.AsSpan(6, 2), value);
    }

    /// <summary>
    /// <c>+228</c> ★ 一手名 <b><c>m_IsValidItem</c></b>（2026-10-12 定名，此前记作「装备占用标志」/
    /// 312B 档记作「属性计算候选/参与标志（**暂名**）」）。
    /// <para>消费方：<c>GetBookSuccessRate</c>（<c>sub_14037E5F0</c>）的第二道门
    /// <c>!*(BYTE*)(a1+228) ⇒ return 0</c> —— 定名后语义读通为「<b>物品无效 ⇒ 成功率归零</b>」。</para>
    /// <para>⚠ <b>已登记偏差（勿当等价）</b>：本值现由装载期按主码推导
    /// （<see cref="SetEquipmentOccupiedFlag"/>：<c>ItemIndex &lt;= 0x2BFF ? 1 : 0</c>），
    /// 而原版由 <c>sub_1404018B0</c> 写/清、且 <c>sub_140393900</c> 失败分支还会<b>主动清零</b>
    /// （312B 档 §二）。⇒ 合法物品两者同为 1，但「原版主动清零」那条路径本仓不复现。</para>
    /// </summary>
    public byte EquipmentOccupiedFlag
    {
        get => _raw[InventoryLedger.EquipmentOccupiedFlagOffset];
        internal set => _raw[InventoryLedger.EquipmentOccupiedFlagOffset] = value;
    }

    /// <summary><c>+8</c> 等级（源 <c>a3[1] &gt;&gt; 3 &amp; 0xF</c>）。★ 一手名 <c>m_Level</c>。</summary>
    public ushort Level
    {
        get => BinaryPrimitives.ReadUInt16LittleEndian(_raw.AsSpan(8, 2));
        set => BinaryPrimitives.WriteUInt16LittleEndian(_raw.AsSpan(8, 2), value);
    }

    /// <summary>
    /// <c>+32</c> ★ 一手名 <b><c>m_MagicDamageRate</c></b>（u16）—— 544B 物品表 <c>+312</c> 的副本，
    /// 由 <c>sub_14037A450</c> 写入（<c>*(_WORD*)(a1+32) = *((_WORD*)v14+156)</c>，
    /// <c>v14</c> 基址实测 = <c>dword_142C43B88</c> = 表数组基）。
    /// <para>此前 <c>ItemTable.cs</c> 文件头由 <c>sub_14037A450</c> 推出「+32 = 物品表 +312 的副本」
    /// 但只有偏移没有名义 ⇒ 本轮由 sol2 注册表把<b>推定名升为一手名</b>。</para>
    /// <para>消费方：<c>GetBookSuccessRate</c>（<c>sub_14037E5F0</c>）返回 <c>本值 / 6</c>；
    /// 312B 档另记它是「两个 <c>GetFormula*</c> 的乘数」。</para>
    /// </summary>
    public ushort MagicDamageRate
    {
        get => BinaryPrimitives.ReadUInt16LittleEndian(_raw.AsSpan(32, 2));
        set => BinaryPrimitives.WriteUInt16LittleEndian(_raw.AsSpan(32, 2), value);
    }

    /// <summary>
    /// ★ 0x22 回帧物品外观编码 —— 原版 <c>sub_140392DA0</c>（312B 记录 → 15B，
    /// 填进 22B 回帧 <c>[7..21]</c>）。一手伪码逐条照抄。
    ///
    /// <para><b>muun 表分支（★ 第一百零五轮一手重裁定、第一百零六轮 rec[260] 支建模完结）</b>：
    /// 装载器 <c>sub_1403E5870</c> 对全部 11264 项先填 <b>-1</b> 再解析 <c>MuunInfo.xml</c>
    /// （只列 muun 区段；文件缺失 = <c>__debugbreak()</c>，原版运行期没有「表缺失」态）。
    /// a2[5] 的 bit1/bit2 只在 LABEL_7（muun **未列**，<c>(int)v &lt; 0</c>）写 ⇒ 普通物品恒写、
    /// muun 命中不写；a2[6] 由五触发（带选项 / IG25 / IG26 / IG8∧KindA44 / {6288,6289,6292} /
    /// 6649..6652 / muun 命中）仲裁：触发 ⇒ rec[260]，否则 rec[248]（与解码器镜像对称）。
    /// 判据本体在 <see cref="MuunInfoTable.TakesRec260"/>，数据源 = 部署件 MuunInfo.xml。
    /// ⚠ <b>仍登记的值域偏差</b>：IG25/IG26 支的 rec[260] 值变体（<c>%5</c> 归一 / 位扩展）
    /// 与 muun 类位扩展依赖表列值与 rand()（<c>sub_1404B46A0</c>），未建模。</para>
    /// </summary>
    public byte[] EncodeAppearance15()
    {
        var o = new byte[15];
        ushort idx = ItemIndex;
        o[0] = GetByte(6);
        o[1] = (byte)((8 * GetByte(8)) | (GetByte(200) << 7) | (4 * GetByte(201)) | (GetByte(202) & 3));
        o[2] = (byte)(int)BinaryPrimitives.ReadSingleLittleEndian(_raw.AsSpan(36, 4));   // 耐久 f32 截断
        o[3] = (byte)(((idx >> 1) & 0x80) | (GetByte(202) > 3 ? 64 : 0) | GetByte(203));
        o[4] = GetByte(226);
        // a2[5] = base（主码/254/13 位）| bits（2*rec[230]&1 | 4*rec[229]&1）。
        // LABEL_7 语义（§四-45 一手仲裁 + 第一百零六轮补全）：bits 只在 LABEL_7 分支写 = muun 表
        // `(int)值 < 0`（**未列**）⇒ 普通物品恒写；muun 表命中（0 ≤ 值 < 11264）⇒ 不进 LABEL_7 ⇒ bits 不写。
        int base5 = ((idx >> 5) & 0xF0) | ((GetByte(254) >> 4) & 8) | ((idx >> 13) & 1);
        int bits = (2 * (GetByte(230) & 1)) | (4 * (GetByte(229) & 1));
        if (MuunInfoTable.Current.IsListed(idx))
        {
            bits = 0;   // muun 表命中 ⇒ 原版不进 LABEL_7 ⇒ bit1/bit2 不写
        }

        o[5] = (byte)(base5 | bits);

        o[6] = MuunInfoTable.Current.TakesRec260(
                   idx, hasOptions: MuunInfoTable.HasLiveOption(idx, _raw))
            ? GetByte(260)
            : GetByte(248);   // LABEL_20 / LABEL_19
        BinaryPrimitives.WriteUInt32LittleEndian(o.AsSpan(7), BinaryPrimitives.ReadUInt32LittleEndian(_raw.AsSpan(255)));
        o[11] = GetByte(259);
        BinaryPrimitives.WriteUInt16LittleEndian(o.AsSpan(12), BinaryPrimitives.ReadUInt16LittleEndian(_raw.AsSpan(272)));
        o[14] = GetByte(274);
        return o;
    }

    /// <summary>
    /// <c>+36</c> 耐久（f32；源 <c>a3[2]</c>，上限 clamp 未实装）。★ 一手名 <c>m_Durability</c>
    /// —— GameItem 段 77 个属性里**唯一的 f32**（蹦床 <c>sub_140063640</c> 独用），
    /// 与本属性的 <see cref="float"/> 类型互为印证。消费方：<c>GetBookSuccessRate</c> 的第三道门
    /// <c>f32(a1+36) == 0.0 ⇒ return 0</c>。
    /// </summary>
    public float Durability
    {
        get => BinaryPrimitives.ReadSingleLittleEndian(_raw.AsSpan(36, 4));
        set => BinaryPrimitives.WriteSingleLittleEndian(_raw.AsSpan(36, 4), value);
    }

    /// <summary><c>+200</c> 标志（源 <c>a3[1] &gt;&gt; 7</c>）。</summary>
    public byte Flag200
    {
        get => _raw[200];
        set => _raw[200] = value;
    }

    /// <summary><c>+201</c> 标志（源 <c>a3[1] &amp; 4</c>）。</summary>
    public byte Flag201
    {
        get => _raw[201];
        set => _raw[201] = value;
    }

    /// <summary><c>+202</c> 标志（源 <c>(a3[1] &amp; 3) + ((a3[7] &gt;&gt; 4) &amp; 4)</c>）。</summary>
    public byte Flag202
    {
        get => _raw[202];
        set => _raw[202] = value;
    }

    /// <summary><c>+203</c> 标志（源 <c>a3[7] &amp; 0x3F</c>）；<c>0x23 Drop</c> 守卫用到。</summary>
    public byte Flag203
    {
        get => _raw[203];
        set => _raw[203] = value;
    }

    /// <summary>
    /// <c>+226</c>（源 <c>a3[8]</c>，条件掩码**已实装** —— 四子句见本类展开处）。
    /// ★ 一手名 <c>m_SetOption</c>（此前 312B 档记作「条件掩低半字节，**待定**」）。
    /// </summary>
    public byte Flag226
    {
        get => _raw[226];
        set => _raw[226] = value;
    }

    /// <summary>
    /// <c>+227</c> 套装属性档位 —— 唯一生产者 <see cref="SetItemOptionLevel"/>
    /// （原版 <c>sub_140457980</c>）；读取方 = 重算 pass#1 <see cref="SetItemStatApply"/>
    /// （原版 <c>sub_140457B80</c>），★ R178/R179 两腿均已落码（总账 G-43 只剩追加腿 #3）。
    /// </summary>
    public byte SetOptionStatLevel
    {
        get => _raw[227];
        set => _raw[227] = value;
    }

    /// <summary><c>+229</c> 标志（源 <c>a3[9] &amp; 4</c>）。★ 一手名 <c>m_IsExpiredItem</c>。</summary>
    public byte Flag229
    {
        get => _raw[229];
        set => _raw[229] = value;
    }

    /// <summary>
    /// <c>+230</c> 标志（源 <c>a3[9] &amp; 2</c>）。★ 一手名 <b><c>m_IsPeriodicItem</c></b>（限时道具）。
    /// <para><b>交叉验证（2026-11-02 商店装载证据）</b>：<c>sub_14045BE30</c> 对 XML
    /// <c>Duration &gt; 0</c> 直写记录 <c>+230/+231 = 1</c>、<c>+232 = Duration</c> 秒
    /// （伪码块 +266/+267/+268，记录 = 块 + 36）⇒ <c>0x22 Get</c>「槽 +230 ≠ 0 ⇒ 附加 12B 通知」
    /// 与 <c>0x23 Drop</c>「槽 +230 非 0 ⇒ 拒」的守卫与「限时道具」名义一致；
    /// 12B 通知帧读的 <c>+232</c> 就是 Duration。原先登记的「语义张力」已闭。</para>
    /// </summary>
    public byte Flag230
    {
        get => _raw[230];
        set => _raw[230] = value;
    }

    /// <summary><c>+254</c> 标志（源 <c>16 * (a3[9] &amp; 8)</c>）。★ 一手名 <c>m_ItemOptionEx</c>。</summary>
    public byte Flag254
    {
        get => _raw[254];
        set => _raw[254] = value;
    }

    /// <summary><c>+255</c>（源 <c>a3[11..14]</c>；全 0 时 <c>-1</c>）。</summary>
    public uint Word255
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(_raw.AsSpan(255, 4));
        set => BinaryPrimitives.WriteUInt32LittleEndian(_raw.AsSpan(255, 4), value);
    }

    /// <summary><c>+259</c>（源 <c>a3[15]</c>；全 0 时 <c>-1</c>）。</summary>
    public byte Byte259
    {
        get => _raw[259];
        set => _raw[259] = value;
    }

    /// <summary><c>+272</c>（源 <c>a3[16..17]</c>；全 0 时 <c>-1</c>）。</summary>
    public ushort Word272
    {
        get => BinaryPrimitives.ReadUInt16LittleEndian(_raw.AsSpan(272, 2));
        set => BinaryPrimitives.WriteUInt16LittleEndian(_raw.AsSpan(272, 2), value);
    }

    /// <summary><c>+274</c>（源 <c>a3[18]</c>；全 0 时 <c>-1</c>）。</summary>
    public byte Byte274
    {
        get => _raw[274];
        set => _raw[274] = value;
    }

    /// <summary><c>+276</c>（源 <c>a3[19..22]</c>；全 0 时 <c>0</c>）。</summary>
    public uint Dword276
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(_raw.AsSpan(276, 4));
        set => BinaryPrimitives.WriteUInt32LittleEndian(_raw.AsSpan(276, 4), value);
    }

    /// <summary><c>+280</c>（源 <c>a3[23..24]</c>；全 0 时 <c>0</c>）。</summary>
    public ushort Word280
    {
        get => BinaryPrimitives.ReadUInt16LittleEndian(_raw.AsSpan(280, 2));
        set => BinaryPrimitives.WriteUInt16LittleEndian(_raw.AsSpan(280, 2), value);
    }
}
