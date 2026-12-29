using System.Buffers.Binary;
using System.Net.Sockets;

namespace MuServer.GameServer;

/// <summary>
/// 2026-11-05 五角宝石属性聚合 pass#8/#9 专项自检（<see cref="PentagramStatApply"/>，
/// 对照 <c>sub_1404103E0</c> / <c>sub_140410F30</c> / <c>sub_140411250</c> 一手伪码逐支）。
/// 合成表（<see cref="PentagramOptionTable"/> / <see cref="PentagramJewelOptionTable"/> /
/// <see cref="ItemTable"/>）+ 手写 DS 0x23/00 缓存行；真 socket 端到端见
/// <c>IntegrationSelfTest.Pentagram</c>（前置链）与后续聚合 socket 用例。
/// </summary>
internal static class SelfTestPentagramStatApply
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition) { throw new InvalidOperationException("pentagram-stat: " + message); }
        }

        ItemTable table = ItemTable.Parse(
            """
            <ItemList>
              <Section Index="12">
                <Item Index="200" ItemGroup="25" KindA="1" KindB="1" Level="1" Width="1" Height="1" Durability="100" Name="PentagramMain"/>
                <Item Index="221" ItemGroup="25" KindA="1" KindB="1" Level="1" Width="1" Height="1" Durability="100" Name="PentagramAlt"/>
              </Section>
              <Section Index="0">
                <Item Index="300" ItemGroup="15" KindA="1" KindB="1" Level="1" Width="1" Height="1" Durability="100" Name="NotPentagram"/>
              </Section>
            </ItemList>
            """);
        Check(table.Count == 3, "夹具物品表装载 3 条");

        PentagramOptionTable options = PentagramOptionTable.Parse(
            """
            <PentagramOption>
              <OptionList>
                <Pentagram Type="12" Index="200" OptionNum1="1" OptionNum2="2" OptionNum3="41"
                  OptionNum4="0" OptionNum5="0" OptionNum6="0" OptionNum7="0" Name="MainPent"/>
                <Pentagram Type="12" Index="221" OptionNum1="7" OptionNum2="0" OptionNum3="0"
                  OptionNum4="0" OptionNum5="0" OptionNum6="0" OptionNum7="0" Name="UnmappedOptionPent"/>
              </OptionList>
              <OptionSetting>
                <Errtel OptionNum="1" Value="30" Type1="0" Rank1="1" Level1="0"
                  Type2="1" Rank2="1" Level2="0" Type3="-1" Rank3="-1" Level3="-1"
                  Type4="-1" Rank4="-1" Level4="-1" Type5="-1" Rank5="-1" Level5="-1" Name="DmgAndDef"/>
                <Errtel OptionNum="2" Value="10" Type1="0" Rank1="5" Level1="3"
                  Type2="-1" Rank2="-1" Level2="-1" Type3="-1" Rank3="-1" Level3="-1"
                  Type4="-1" Rank4="-1" Level4="-1" Type5="-1" Rank5="-1" Level5="-1" Name="RankGate"/>
                <Errtel OptionNum="41" Value="7" Type1="1" Rank1="0" Level1="0"
                  Type2="-1" Rank2="-1" Level2="-1" Type3="-1" Rank3="-1" Level3="-1"
                  Type4="-1" Rank4="-1" Level4="-1" Type5="-1" Rank5="-1" Level5="-1" Name="SingleBucket"/>
                <Errtel OptionNum="7" Value="99" Type1="0" Rank1="1" Level1="0"
                  Type2="-1" Rank2="-1" Level2="-1" Type3="-1" Rank3="-1" Level3="-1"
                  Type4="-1" Rank4="-1" Level4="-1" Type5="-1" Rank5="-1" Level5="-1" Name="InvalidOption"/>
              </OptionSetting>
            </PentagramOption>
            """);
        Check(options.PentagramCount == 2 && options.ErrtelCount == 4, "夹具两 map 装载 2+4");

        PentagramJewelOptionTable jewels = PentagramJewelOptionTable.Parse(
            """
            <PentagramJewelOption>
              <JewelInfo Index="0" ItemIndex="6365" RankNumber="1" RankOption="1" RankOptionRate="10000"
                Value0="30" Value1="33" Value2="38" Value3="45" Value4="54" Value5="65" Value6="78" Value7="93" Value8="113" Value9="138" Value10="168" />
              <JewelInfo Index="10" ItemIndex="6365" RankNumber="2" RankOption="2" RankOptionRate="2000"
                Value0="226" Value1="242" Value2="258" Value3="274" Value4="290" Value5="306" Value6="337" Value7="368" Value8="399" Value9="430" Value10="461" />
            </PentagramJewelOption>
            """);
        Check(jewels.Count == 2, "夹具 JewelInfo 装载 2 行");

        ItemTable savedItems = ItemTable.Current;
        PentagramOptionTable savedOptions = PentagramOptionTable.Current;
        PentagramJewelOptionTable savedJewels = PentagramJewelOptionTable.Current;
        ItemTable.Install(table);
        PentagramOptionTable.Install(options);
        PentagramJewelOptionTable.Install(jewels);
        try
        {
            using var session = new ClientSession(23320, new TcpClient())
            {
                AccountId = "pentastat",
                CharacterName = "PentaStat",
                Type = SessionType.Player,
                State = SessionState.InGame,
            };
            var go = new GameObject(23320, session);

            // ---- 缓存（原生 obj+2408 那张，mode 0）----
            // 元素 0（idx 0）：Attribute 0x51（高半字节 5）· Section 12 · ItemType 221 ⇒ 复合键 6365 ·
            //   ItemLevel 3 · R1: OptIdx 1 / OptLvl 2 · R2: OptIdx 2 / OptLvl 0
            // 元素 1（idx 1）：Attribute 0x11（高半字节 1）· Level 0 · R1: OptIdx 1 / OptLvl 0 · R2 未命中
            byte[] cache = PentagramJewelLinkProtocol.NewJewelCache();
            WriteCacheRow(cache, 0, attribute: 0x51, section: 12, itemType: 221, itemLevel: 3,
                optIdx1: 1, optLvl1: 2, optIdx2: 2, optLvl2: 0);
            WriteCacheRow(cache, 1, attribute: 0x11, section: 12, itemType: 221, itemLevel: 0,
                optIdx1: 1, optLvl1: 0, optIdx2: 0xFF, optLvl2: 0xFF);
            session.PentagramJewelOptions0 = cache;
            session.PentagramJewelOptions1 = PentagramJewelLinkProtocol.NewJewelCache();

            var attrs = new CharacterAttributes();
            var inventory = new ItemSlot[InventoryLedger.SlotCount];
            for (int i = 0; i < inventory.Length; i++) { inventory[i] = ItemSlot.CreateCleared(); }
            inventory[236].ItemIndex = 6344;                    // 12<<9 | 200 ⇒ Pentagram 行
            inventory[236].EquipmentOccupiedFlag = 1;
            inventory[236].SetByte(255, 0);                     // 元素 0 的选项号
            inventory[236].SetByte(256, 1);                     // 元素 1 的选项号
            // +257..259 保持清空态 0xFF ⇒ #8 的 Type≥2 门与 #9 的固定位 2..4 全走哨兵

            PentagramStatApply.Stats stats = PentagramStatApply.ApplySecondPhase(attrs, inventory, table, go);

            // ---- #8：选项 1（Type 0/1 双门全过）/ 选项 2（Rank≥5 ∧ Level≥3）/ 选项 41 ----
            Check(stats.PentagramOptions == 3, $"#8 计数：选项 1 + 2 + 41 ⇒ 3（实得 {stats.PentagramOptions}）");
            int b2808 = 0;
            Check(GameObjectStorage.TryGetI32(go, 2804, out int b2804) && b2804 == 40
                && GameObjectStorage.TryGetI32(go, 2808, out b2808) && b2808 == 30,
                $"#8 选项1(1/34/61 族)双桶 2804=30+10 / 2808=30（实得 {b2804}/{b2808}）");
            Check(GameObjectStorage.TryGetI32(go, 2812, out int b2812) && b2812 == 0,
                "#8 选项2 的桶只有 2804（4/23/24 族不涉及）");
            Check(GameObjectStorage.TryGetI32(go, 2836, out int b2836) && b2836 == 7,
                $"#8 选项41 → 2836（实得 {b2836}）");

            // ---- #9：元素 0 复合键 6365 ⇒ R1 (OptIdx1,OptLvl2) → Index0 → 2848 += Values[2]=38；
            //      R2 (OptIdx2,OptLvl0) → Index10 → 2872 += Values[0]=226；
            //      元素 1 R1 (OptIdx1,OptLvl0) → Index0 → 2848 += Values[0]=30；R2 OptIdx=0xFF ⇒ 未命中 ----
            Check(GameObjectStorage.TryGetI32(go, 2848, out int b2848) && b2848 == 68,
                $"#9 2848 = 38(元素0 R1) + 30(元素1 R1)（实得 {b2848}）");
            Check(GameObjectStorage.TryGetI32(go, 2872, out int b2872) && b2872 == 226,
                $"#9 R2：Index10 → 2872 += Values[0]=226（实得 {b2872}）");
            Check(GameObjectStorage.TryGetI32(go, 2888, out int b2888) && b2888 == 0,
                "#9 未命中的桶保持 0（元素1 R2 的 OptIdx=0xFF 无 JewelInfo 行）");
            Check(stats.JewelOptions == 3, $"#9 计数 = 3（实得 {stats.JewelOptions}）");

            // ---- 幂等：同缓存重跑，桶不翻倍 ----
            PentagramStatApply.ApplySecondPhase(attrs, inventory, table, go);
            int b2848c = 0;
            Check(GameObjectStorage.TryGetI32(go, 2804, out int b2804c) && b2804c == 40
                && GameObjectStorage.TryGetI32(go, 2848, out b2848c) && b2848c == 68,
                $"贡献账本幂等：重跑后 2804={b2804c} / 2848={b2848c} 不翻倍");

            // ---- #8 门：Rank 半字节不足 ⇒ 该选项回退（贡献账本差值）----
            cache[0 * 18 + 2] = 0x41;                           // 元素 0 半字节 5 → 4
            PentagramStatApply.ApplySecondPhase(attrs, inventory, table, go);
            Check(GameObjectStorage.TryGetI32(go, 2804, out int b2804b) && b2804b == 30,
                $"#8 门：rank 半字节 4 < 5 ⇒ 选项2 回退（2804 实得 {b2804b}）");
            cache[0 * 18 + 2] = 0x51;

            // ---- 卸下五芒星 ⇒ 贡献回退到 0 ----
            inventory[236].EquipmentOccupiedFlag = 0;
            PentagramStatApply.ApplySecondPhase(attrs, inventory, table, go);
            int b2848d = 0;
            Check(GameObjectStorage.TryGetI32(go, 2804, out int b2804d) && b2804d == 0
                && GameObjectStorage.TryGetI32(go, 2848, out b2848d) && b2848d == 0,
                $"卸下后账本回退：2804={b2804d} / 2848={b2848d}");
            inventory[236].EquipmentOccupiedFlag = 1;

            // ---- 门：非五芒星物品 ⇒ 全无操作 ----
            inventory[236].ItemIndex = 300;                     // ItemGroup 15
            PentagramStatApply.Stats statsSkip = PentagramStatApply.ApplySecondPhase(attrs, inventory, table, go);
            Check(statsSkip.PentagramOptions == 0 && statsSkip.JewelOptions == 0,
                "门：ItemGroup != 25 ⇒ 整 pass 无操作");
            inventory[236].ItemIndex = 6344;

            // ---- 门：空缓存（全 0xFF）⇒ rec[1]=0xFF != idx ⇒ 无操作（登记差异①）----
            session.PentagramJewelOptions0 = PentagramJewelLinkProtocol.NewJewelCache();
            PentagramStatApply.Stats statsEmpty = PentagramStatApply.ApplySecondPhase(attrs, inventory, table, go);
            Check(statsEmpty.PentagramOptions == 0 && statsEmpty.JewelOptions == 0,
                "门：空缓存哨兵 ⇒ 无操作（原生未初始化堆几乎必败，本仓显式化）");
            session.PentagramJewelOptions0 = cache;

            // ---- go == null（无对象路径）：无会话 ⇒ 无缓存 ⇒ default 统计、不写对象、不抛 ----
            PentagramStatApply.Stats statsNoGo = PentagramStatApply.ApplySecondPhase(attrs, inventory, table, null);
            Check(statsNoGo.PentagramOptions == 0 && statsNoGo.JewelOptions == 0,
                "go==null：无会话缓存 ⇒ default 统计（缓存挂在会话上，无对象即无数据源）");

            // ---- 登记偏差②：选择器 ≥ 11（原生 UB 读）⇒ 跳过并计数 ----
            byte[] cacheOor = PentagramJewelLinkProtocol.NewJewelCache();
            WriteCacheRow(cacheOor, 0, attribute: 0x51, section: 12, itemType: 221, itemLevel: 3,
                optIdx1: 1, optLvl1: 250, optIdx2: 0xFF, optLvl2: 0xFF);
            session.PentagramJewelOptions0 = cacheOor;
            inventory[236].SetByte(256, 0xFF);                  // 只留元素 0
            PentagramStatApply.Stats statsOor = PentagramStatApply.ApplySecondPhase(attrs, inventory, table, go);
            Check(statsOor.OutOfRangeSelectors == 1 && statsOor.JewelOptions == 0,
                $"偏差②：OptLvl 250 ≥ 11 ⇒ 跳过并计数（实得 {statsOor.OutOfRangeSelectors}）");

            // ---- 未列 Index：JewelInfo Index=7 ⇒ sub_140411250 default（Unk Index 计数）----
            PentagramJewelOptionTable.Install(PentagramJewelOptionTable.Parse(
                """
                <PentagramJewelOption>
                  <JewelInfo Index="7" ItemIndex="6365" RankNumber="1" RankOption="1" RankOptionRate="1"
                    Value0="1" Value1="0" Value2="0" Value3="0" Value4="0" Value5="0" Value6="0" Value7="0" Value8="0" Value9="0" Value10="0" />
                </PentagramJewelOption>
                """));
            byte[] cacheUnk = PentagramJewelLinkProtocol.NewJewelCache();
            WriteCacheRow(cacheUnk, 0, attribute: 0x51, section: 12, itemType: 221, itemLevel: 3,
                optIdx1: 1, optLvl1: 0, optIdx2: 0xFF, optLvl2: 0xFF);
            session.PentagramJewelOptions0 = cacheUnk;
            PentagramStatApply.Stats statsUnk = PentagramStatApply.ApplySecondPhase(attrs, inventory, table, go);
            Check(statsUnk.UnknownIndexes == 1 && statsUnk.JewelOptions == 0,
                $"Unk Index：JewelInfo Index=7 不在 switch ⇒ 计数不落桶（实得 {statsUnk.UnknownIndexes}）");

            // ---- #8 未列选项号：OptionNum=7 不在 switch ⇒ 不落桶（Invalid Option，原生只打日志）----
            inventory[236].ItemIndex = (12 << 9) | 221;         // UnmappedOptionPent：OptionNum1=7
            PentagramStatApply.Stats statsInv = PentagramStatApply.ApplySecondPhase(attrs, inventory, table, go);
            Check(statsInv.PentagramOptions == 0,
                "#8 未列选项号：不落桶（Invalid Option 计数在 Stats 之外，按原生只打日志）");
        }
        finally
        {
            ItemTable.Install(savedItems);
            PentagramOptionTable.Install(savedOptions);
            PentagramJewelOptionTable.Install(savedJewels);
        }

        return checks;
    }

    /// <summary>往缓存 <paramref name="slot"/> 行写门/复合键/选项字节（测试夹具）。</summary>
    private static void WriteCacheRow(
        byte[] cache, int slot, byte attribute, byte section, ushort itemType, byte itemLevel,
        byte optIdx1, byte optLvl1, byte optIdx2, byte optLvl2)
    {
        int rec = slot * PentagramJewelLinkProtocol.CacheStride;
        cache[rec + 0] = 0;                                     // Type（mode 0）
        cache[rec + 1] = (byte)slot;                            // 槽号（占用哨兵位）
        cache[rec + 2] = attribute;
        cache[rec + 3] = section;
        BinaryPrimitives.WriteUInt16LittleEndian(cache.AsSpan(rec + 4, 2), itemType);
        cache[rec + 6] = itemLevel;
        cache[rec + 7] = optIdx1;
        cache[rec + 8] = optLvl1;
        cache[rec + 9] = optIdx2;
        cache[rec + 10] = optLvl2;
    }
}
