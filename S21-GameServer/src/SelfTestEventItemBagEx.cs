namespace MuServer.GameServer;

/// <summary>
/// Ex（<c>BagConfigEx</c> 族）奖励引擎自检 —— 判据面全部对
/// <c>sub_140386AB0</c>（怪物袋 Ex 结算）/ <c>sub_140384DC0</c>（开箱 Ex 抽取）/
/// <c>sub_140387840</c>（职业门）/ <c>sub_1403A08B0</c>（卓越槽数）/
/// <c>sub_14039FAA0</c> 一族（七节选项权重）逐条落点。
///
/// <para>★ 断言写的是<b>原版一手语义</b>，不是本实现的输出回抄：每条都带伪码出处。
/// 随机数用 <see cref="ScriptedBagRandom"/> 钉死，故每条断言同时锁住<b>消耗次数</b>
/// （原版行号未命中时不掷骰 ⇒ 骰序错位会让后续断言失败）。</para>
/// </summary>
internal static class SelfTestEventItemBagEx
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        { checks++; if (!value) { throw new InvalidOperationException("eventbag-ex: " + message); } }

        // ---- 物品表夹具：展平码 = Section << 9 | Index ----
        ItemTable items = ItemTable.Parse("""
            <ItemList>
            <Section Index="0">
            <Item Index="0" ItemGroup="1" KindA="0" Slot="0" Width="1" Height="1" Durability="40" />
            <Item Index="1" ItemGroup="1" KindA="0" Slot="24" Width="1" Height="1" />
            <Item Index="2" ItemGroup="14" KindA="0" Slot="0" Width="1" Height="1" />
            <Item Index="3" ItemGroup="25" KindA="0" Slot="0" Width="1" Height="1" />
            <Item Index="4" ItemGroup="29" KindA="0" Slot="0" Width="1" Height="1" />
            <Item Index="5" ItemGroup="6" KindA="76" Slot="0" Width="1" Height="1" />
            <Item Index="6" ItemGroup="6" KindA="106" Slot="0" Width="1" Height="1" />
            <Item Index="7" ItemGroup="1" KindA="0" Slot="25" Width="1" Height="1" />
            <Item Index="8" ItemGroup="1" KindA="0" Slot="26" Width="1" Height="1" />
            <Item Index="9" ItemGroup="1" KindA="0" Slot="27" Width="1" Height="1" />
            <Item Index="10" ItemGroup="1" KindA="0" Slot="0" Width="1" Height="1" ItemOverlap="5" />
            <Item Index="26" ItemGroup="1" KindA="0" Slot="0" Width="1" Height="1" />
            </Section>
            <Section Index="2">
            <Item Index="16" ItemGroup="1" KindA="0" Slot="0" Width="1" Height="1" />
            </Section>
            <Section Index="12">
            <Item Index="157" ItemGroup="1" KindA="0" Slot="0" Width="1" Height="1" />
            <Item Index="262" ItemGroup="1" KindA="0" Slot="0" Width="1" Height="1" />
            <Item Index="266" ItemGroup="1" KindA="0" Slot="0" Width="1" Height="1" />
            <Item Index="422" ItemGroup="1" KindA="0" Slot="0" Width="1" Height="1" />
            <Item Index="434" ItemGroup="1" KindA="0" Slot="0" Width="1" Height="1" />
            <Item Index="496" ItemGroup="1" KindA="0" Slot="0" Width="1" Height="1" />
            </Section>
            <Section Index="13">
            <Item Index="30" ItemGroup="1" KindA="0" Slot="24" Width="1" Height="1" />
            <Item Index="37" ItemGroup="1" KindA="0" Slot="0" Width="1" Height="1" />
            </Section>
            </ItemList>
            """);
        Check(items.Find(0) is { ItemGroup: 1 } && items.Find(1040) is not null && items.Find(6686) is not null,
            "夹具：展平码 0 / 1040（= 2<<9|16）/ 6686（= 13<<9|30）都在册");

        // ---- ItemOptionRate 夹具：七节各给一行 7，权重集中在唯一一列 ⇒ 取值与骰无关 ----
        ItemOptionRateTable rates = ItemOptionRateTable.Parse("""
            0
            //Index Rate0 Rate1 Rate2 Rate3
            7 0 0 10000 0
            end
            1
            //Index Rate0 Rate1
            7 0 10000
            end
            2
            //Index Rate0 Rate1
            7 0 10000
            end
            3
            //Index Rate0 Rate1 Rate2 Rate3
            7 0 0 0 10000
            end
            4
            //Index Rate0 Rate1 Rate2
            7 0 0 10000
            end
            5
            //Index Rate0 Rate1 Rate2
            7 0 0 10000
            end
            6
            //Index Rate0 Rate1 Rate2
            7 0 10000 0
            end
            """);
        Check(rates.SectionRowCount(0) == 1 && rates.HasRow(0, 7) && !rates.HasRow(0, 8),
            "夹具：第 0 节只有行 7 可抽（行 8 未命中 ⇒ HasRow false）");

        var who = new EventBagExWho(0, 0, 0);

        static EventBagExItem ExItem(int index = 0, int level = 0, int grade = 0, int durability = 0,
            int o0 = -1, int o1 = -1, int o2 = -1, int o3 = -1, int o4 = -1, int o5 = -1, int o6 = -1,
            int attribute = 0, int errtel = 0, int duration = 0)
            => new(6, index, level, grade, durability, o0, o1, o2, o3, o4, o5, o6, attribute, errtel, duration);

        static EventBagExDropInfo Info(int section = 6, int rate = 10000, int money = 0, int optionValue = 0,
            int[]? classes = null, int[]? accounts = null, EventBagExRuud[]? ruud = null,
            EventBagExCashShop[]? cash = null, EventBagExItem[]? items = null)
            => new(0, section, rate, money, optionValue, 0, 0, 0,
                accounts ?? [1, 1, 1, 1],
                classes ?? [.. Enumerable.Repeat(1, 16)],
                ruud ?? [], cash ?? [], items ?? []);

        static EventBagExConfig Config(int dropRate = 10000, int equal = 0, params EventBagExDropInfo[] infos)
            => new(0, dropRate, equal, infos);

        EventBagExResult Eval(EventBagExConfig config, EventBagExWho player, params int[] dice)
            => EventItemBagExRoll.EvaluateConfig(config, player, new ScriptedBagRandom(dice), rates, items);

        // ---- ① Config 门：rand() % 10000 < DropRate（sub_140386AB0:199-204）----
        for (int roll = 0; roll < 100; roll++)
        {
            Check(!EventItemBagExRoll.ConfigRateHits(0, roll), "DropRate 0 恒不过门");
            Check(EventItemBagExRoll.ConfigRateHits(10000, roll), "DropRate 10000 恒过门（部署件 554/602 条）");
            Check(EventItemBagExRoll.ConfigRateHits(5000, roll) == (roll < 5000), "DropRate 5000 的严格边界");
        }
        Check(EventItemBagExRoll.ConfigRateHits(6000, 15999), "模 10000 后比较：15999 % 10000 = 5999 < 6000");
        Check(!EventItemBagExRoll.ConfigRateHits(6000, 16000), "模 10000 后比较：16000 % 10000 = 6000 不过门");
        Check(EventItemBagExRoll.ConfigRateHits(100000, 9999), "DropRate 100000（部署件 1 条）自然饱和");
        Check(Eval(Config(0), who, 0).Kind == EventBagExKind.Nothing, "门未过 ⇒ Nothing，且只消耗一枚骰");

        // ---- ② 职业门 sub_140387840 非组队支：旗标 != 0 且 <= ChangeUp + 1 ----
        int[] dwOff = [0, .. Enumerable.Repeat(1, 15)];
        Check(Eval(Config(10000, 0, Info(money: 7, classes: dwOff)), who, 0, 0).Kind == EventBagExKind.Nothing,
            "职业旗 0 ⇒ 该 DropInfo 不进池（部署件 117 条 DropInfo 对 DW 写 0）");
        Check(Eval(Config(10000, 0, Info(money: 7, classes: dwOff)), who with { ClassIndex = 1 }, 0, 0)
                .Kind == EventBagExKind.Zen,
            "同一份数据换 DK（旗标 1）⇒ 进池");
        int[] needChangeUp = [2, .. Enumerable.Repeat(1, 15)];
        Check(Eval(Config(10000, 0, Info(money: 7, classes: needChangeUp)), who, 0, 0).Kind == EventBagExKind.Nothing,
            "旗标 2 > ChangeUp(0) + 1 ⇒ 不过门");
        Check(Eval(Config(10000, 0, Info(money: 7, classes: needChangeUp)), who with { ChangeUp = 1 }, 0, 0)
                .Kind == EventBagExKind.Zen,
            "旗标 2 <= ChangeUp(1) + 1 ⇒ 过门（与装备面 sub_140390730 同判据）");
        Check(Eval(Config(10000, 0, Info(money: 7)), who with { ClassIndex = 16 }, 0, 0).Kind == EventBagExKind.Nothing,
            "职业下标越界 ⇒ fail-closed（原版此处会读越界，本仓不复刻）");

        // ---- ③ 账号段门：v17[player[503] + 8] != 0 ----
        Check(Eval(Config(10000, 0, Info(money: 7, accounts: [0, 1, 1, 1])), who, 0, 0).Kind == EventBagExKind.Nothing,
            "AccountLevel0 = 0 ⇒ 段 0 的账号不进池");
        Check(Eval(Config(10000, 0, Info(money: 7, accounts: [0, 1, 1, 1])), who with { AccountLevel = 1 }, 0, 0)
                .Kind == EventBagExKind.Zen,
            "同一份数据换段 1 ⇒ 进池");
        Check(Eval(Config(10000, 0, Info(money: 7)), who with { AccountLevel = 4 }, 0, 0).Kind == EventBagExKind.Nothing,
            "账号段下标越界 ⇒ fail-closed");

        // ---- ④ SectionRate 累计权重（sub_140386AB0:205-235）----
        EventBagExConfig two = Config(10000, 0, Info(section: 6, rate: 5000, money: 11),
            Info(section: 7, rate: 5000, money: 22));
        Check(Eval(two, who, 0, 0).Amount == 11, "权重 5000/5000：骰 0 落在第一条区间");
        Check(Eval(two, who, 0, 4999).Amount == 11, "权重 5000/5000：骰 4999 仍在第一条区间");
        Check(Eval(two, who, 0, 5000).Amount == 22, "权重 5000/5000：骰 5000 落到第二条区间");
        Check(Eval(two, who, 0, 9999).Amount == 22, "权重 5000/5000：骰 9999 是第二条区间上端");
        EventBagExConfig zeroRate = Config(10000, 0, Info(section: 6, rate: 0, money: 11),
            Info(section: 7, rate: 10000, money: 22));
        Check(Eval(zeroRate, who, 0, 0).Amount == 22,
            "SectionRate <= 0 的 DropInfo 不进池（部署件 47 条为 0 ⇒ 永不可达）");
        Check(Eval(Config(10000, 0, Info(rate: 0, money: 11)), who, 0).Kind == EventBagExKind.Nothing,
            "池空 ⇒ sub_140017550 返 0 ⇒ Nothing，且不再消耗抽取骰");

        // ---- ⑤ 三分支互斥且有序：Ruud > CashShop > Items > Zen ----
        var ruud = new EventBagExRuud(5, 10, 100);
        var cash = new EventBagExCashShop(5, 7221, 0, 1, 2, 3, 4);
        EventBagExItem[] oneItem = [ExItem()];
        Check(Eval(Config(10000, 0, Info(ruud: [ruud], cash: [cash], items: oneItem, money: 900)), who, 0, 0, 0, 0)
            is { Kind: EventBagExKind.Ruud }, "Ruud vector 非空 ⇒ 走 RUUD 支（其余三支全不看）");
        Check(Eval(Config(10000, 0, Info(cash: [cash], items: oneItem, money: 900)), who, 0, 0)
            is { Kind: EventBagExKind.CashShop }, "无 Ruud、有 CashShop ⇒ 走 CashShop 支");
        Check(Eval(Config(10000, 0, Info(items: oneItem, money: 900)), who, 0, 0, 0)
            is { Kind: EventBagExKind.Item }, "无 Ruud/CashShop、有 ItemEx ⇒ 走物品支（MoneyAmount 不看）");
        Check(Eval(Config(10000, 0, Info(money: 900)), who, 0, 0) is { Kind: EventBagExKind.Zen, Amount: 900 },
            "三 vector 全空 ⇒ MoneyAmount 发地面金币（sub_140386AB0:747-751）");
        Check(Eval(Config(10000, 0, Info(money: 0)), who, 0, 0).Kind == EventBagExKind.Nothing,
            "三 vector 全空且 MoneyAmount 0 ⇒ 什么都不发");

        // ---- ⑥ RUUD 金额：等概率取一条 RuudInfo，再闭区间抽 ----
        Check(Eval(Config(10000, 0, Info(ruud: [ruud])), who, 0, 0, 0, 0) is { Amount: 10 },
            "RUUD 闭区间下端：10 + 0 % 91 = 10");
        Check(Eval(Config(10000, 0, Info(ruud: [ruud])), who, 0, 0, 0, 90) is { Amount: 100 },
            "RUUD 闭区间上端：10 + 90 % 91 = 100");
        Check(Eval(Config(10000, 0, Info(ruud: [ruud, new EventBagExRuud(5, 1000, 1000)])), who, 0, 0, 1, 0)
            is { Amount: 1000 }, "多条 RuudInfo 等概率取第二条（骰 % 2 = 1）");
        Check(Eval(Config(10000, 0, Info(ruud: [new EventBagExRuud(5, 100, 10)])), who, 0, 0, 0, 7)
            is { Amount: 100 }, "RuudMax < RuudMin ⇒ 取 Min，不做负区间取模");

        // ---- ⑦ 烟花位与未接位（OptionValue）----
        Check(Eval(Config(10000, 0, Info(money: 5, optionValue: 1)), who, 0, 0).Fireworks,
            "OptionValue 位 0 ⇒ 发烟花（sub_140420A20）");
        Check(!Eval(Config(10000, 0, Info(money: 5, optionValue: 0)), who, 0, 0).Fireworks,
            "OptionValue 0 ⇒ 不发烟花（部署件 758 条 DropInfo 全 0）");
        Check(Eval(Config(10000, 0, Info(money: 5, optionValue: 2)), who, 0, 0)
            is { Kind: EventBagExKind.Rejected }, "OptionValue 位 1（组队职业门）未接 ⇒ 显式拒收，不当 0 处理");

        // ---- ⑧ 七节选项：行号命中才掷骰、才写出参 ----
        Check(Eval(Config(10000, 0, Info(items: [ExItem(level: 3)])), who, 0, 0, 0)
            is { Kind: EventBagExKind.Item, Item: { Level: 3 } },
            "Option0 = -1（行未命中）⇒ 保留预置 Level 3，且只消耗 3 枚骰");
        Check(Eval(Config(10000, 0, Info(items: [ExItem(level: 3, o0: 7)])), who, 0, 0, 0, 0)
            is { Kind: EventBagExKind.Item, Item: { Level: 2 } },
            "Option0 = 行 7 ⇒ 第 0 节抽到列 2（sub_14039FAA0 的 16 列权重）");
        Check(Eval(Config(10000, 0, Info(items: [ExItem(o1: 7, o2: 7, o3: 7)])), who, 0, 0, 0, 0, 0, 0)
            is { Kind: EventBagExKind.Item, Item: { Skill: 1, Luck: 1, Option: 3 } },
            "Option1/2/3 = 行 7 ⇒ skill 1（2 列）/ luck 1（2 列）/ 追加 3（8 列）");
        Check(Eval(Config(10000, 0, Info(items: [ExItem(o5: 7)])), who, 0, 0, 0, 0)
            is { Kind: EventBagExKind.Item },
            "套装行抽出 2 但物品**未登记** ⇒ sub_1403A0B30 写 0，可正常发货（部署件 3798 行属此态）");
        Check(Eval(Config(10000, 0, Info(items: [ExItem(o6: 7)])), who, 0, 0, 0, 0)
            is { Kind: EventBagExKind.Item },
            "socket 行抽出 1 但物品**未登记**且非组 25 ⇒ 原版复位成 0xFF，可正常发货（部署件 470 行属此态）");
        Check(Eval(Config(10000, 0, Info(items: [ExItem(index: 65536)])), who, 0, 0, 0)
            is { Kind: EventBagExKind.Item, Item: { ItemIndex: 0 } },
            "ItemEx@Index 按 *(unsigned __int16 *)(rec + 4) 读 ⇒ 65536 截断成 0");

        // ---- ⑨ 卓越位：个数 → 不重复位掩码 + 1000 次看门狗 ----
        Check(Eval(Config(10000, 0, Info(items: [ExItem(o4: 7)])), who, 0, 0, 0, 0, 0, 1)
            is { Kind: EventBagExKind.Item, Item: { Excellent: 3 } },
            "卓越个数 2 ⇒ 抽到不重复的位 0 与位 1（掩码 3）");
        Check(Eval(Config(10000, 0, Info(items: [ExItem(o4: 7)])), who, 0, 0, 0, 0)
            is { Kind: EventBagExKind.Item, Item: { Excellent: 1 } },
            "恒掷 0 ⇒ 重复位不计入，1000 次看门狗终止（原版 [ItemOptionRate][MakeNewOption] 同形）");
        Check(Eval(Config(10000, 0, Info(items: [ExItem(index: 1, o4: 7)])), who, 0, 0, 0, 0, 0, 0, 0, 1)
            is { Kind: EventBagExKind.Item, Item: { Excellent: 3 } },
            "Slot 24 的物品卓越槽数 = 3（sub_1403A08B0），仍按个数抽不重复位");

        // ---- ⑩ 不可表征面：逐条拒收并给出原因 ----
        Check(Eval(Config(10000, 0, Info(items: [ExItem(attribute: 3600)])), who, 0, 0, 0)
            is { Kind: EventBagExKind.Rejected, Reason: not null }, "Attribute（时限秒数）非 0 ⇒ 拒收");
        Check(Eval(Config(10000, 0, Info(items: [ExItem(grade: 1)])), who, 0, 0, 0)
            is { Kind: EventBagExKind.Rejected }, "Grade 非 0 ⇒ 拒收（errtel/五角星面）");
        Check(Eval(Config(10000, 0, Info(items: [ExItem(errtel: 6)])), who, 0, 0, 0)
            is { Kind: EventBagExKind.Rejected }, "ErrtelOptionLevel 非 0 ⇒ 拒收");
        Check(Eval(Config(10000, 0, Info(items: [ExItem(duration: 12)])), who, 0, 0, 0)
            is { Kind: EventBagExKind.Rejected }, "Duration（errtel 逐槽行号）非 0 ⇒ 拒收");
        Check(Eval(Config(10000, 0, Info(items: [ExItem(index: 4)])), who, 0, 0, 0)
            is { Kind: EventBagExKind.Rejected }, "物品组 29（时限字节面）⇒ 拒收");
        Check(Eval(Config(10000, 0, Info(items: [ExItem(index: 2, o4: 7)])), who, 0, 0, 0, 0)
            is { Kind: EventBagExKind.Rejected }, "掌握族 + 卓越个数非 0 ⇒ 拒收（sub_1402A8280 未接）");
        Check(Eval(Config(10000, 0, Info(items: [ExItem(index: 2)])), who, 0, 0, 0)
            is { Kind: EventBagExKind.Item }, "掌握族但卓越个数 0 ⇒ 原版也不走 sub_1402A8280，可发货");
        Check(Eval(Config(10000, 0, Info(items: [ExItem(index: 26, o5: 7)])), who, 0, 0, 0, 0)
            is { Kind: EventBagExKind.Rejected }, "套装行抽出非 0 且物品**已登记** ⇒ 拒收（sub_1403A0B30 未接）");
        Check(Eval(Config(10000, 0, Info(items: [ExItem(index: 26, o6: 7)])), who, 0, 0, 0, 0)
            is { Kind: EventBagExKind.Rejected }, "socket 行抽出非 0 且物品**已登记** ⇒ 拒收（孔位面未接）");
        Check(Eval(Config(10000, 0, Info(items: [ExItem(index: 3, o6: 7)])), who, 0, 0, 0, 0)
            is { Kind: EventBagExKind.Rejected }, "socket 行抽出非 0 且物品组 25 ⇒ 拒收（原版走 min(count,5) 填孔）");
        Check(Eval(Config(10000, 0, Info(items: [ExItem(index: 999)])), who, 0, 0, 0)
            is { Kind: EventBagExKind.Rejected }, "物品码不在 Item.xml ⇒ 拒收，不降级成别的物品");
        Check(Eval(Config(10000, 0, Info(items: [ExItem(index: 10, durability: 5)])), who, 0, 0, 0)
            is { Kind: EventBagExKind.Rejected },
            "耐久 == ItemOverlap ⇒ 拒收（原版 sub_1403A1640 会换成另一个物品码，不是发这件）");
        Check(Eval(Config(10000, 0, Info(items: [ExItem(index: 10, durability: 4)])), who, 0, 0, 0)
            is { Kind: EventBagExKind.Item, Item: { Durability: 4 } },
            "同一物品耐久 4 != ItemOverlap 5 ⇒ 不触发换码，正常发货");
        Check(Eval(Config(10000, 0, Info(items: [ExItem(level: 20)])), who, 0, 0, 0)
            is { Kind: EventBagExKind.Rejected }, "Level 20 超出序列号请求可表征范围（<= 15）⇒ 拒收");
        Check(Eval(Config(10000, 0, Info(items: [ExItem(durability: 300)])), who, 0, 0, 0)
            is { Kind: EventBagExKind.Rejected }, "Durability 300 超出单字节 ⇒ 拒收");

        // ---- ⑪ 卓越槽数 sub_1403A08B0 逐支 ----
        int Slots(int flat) => EventItemBagExRoll.ExcellentSlots(flat, items.Find((ushort)flat)!.Value);
        Check(Slots(0) == 6, "槽数：无特例命中 ⇒ 6");
        Check(Slots(1) == 3, "槽数：Slot 24 ⇒ 3");
        Check(Slots(8) == 3, "槽数：Slot 26 ⇒ 3");
        Check(Slots(9) == 3, "槽数：Slot 27 ⇒ 3");
        Check(Slots(7) == 4, "槽数：Slot 25 ⇒ 4");
        Check(Slots(6686) == 4, "槽数：Slot 24 且物品码 6686 ⇒ (6686 == 6686) + 3 = 4");
        Check(Slots(6566) == 3, "槽数：6566..6574 ⇒ 3");
        Check(Slots(6578) == 4, "槽数：6575 + 位图 0x4200000007F 的位 3 命中 ⇒ 4");
        Check(Slots(6640) == 4, "槽数：硬编码 6640 ⇒ 4");
        Check(Slots(6301) == 4, "槽数：硬编码 6301 ⇒ 4");
        Check(Slots(5) == 4, "槽数：ItemGroup 6 且 KindA 76 ⇒ 4（n4 支）");
        Check(Slots(6) == 2, "槽数：ItemGroup 6 且 KindA 106 ⇒ 2");
        Check(Slots(6406) == 2, "槽数：6406..6409 ⇒ 2");
        Check(Slots(6410) == 3, "槽数：6410 / 6411 / 6624 ⇒ 直接 return 3");
        Check(Slots(6693) == 3, "槽数：6693 ⇒ 直接 return 3");
        Check(Slots(1040) == 6, "槽数：登记码 1040 无特例命中 ⇒ 6");

        // ---- ⑫ 掉落类别与 RUUD 钳制常量 ----
        Check(EventItemBagExRoll.MonsterBagExDropType == 20,
            $"Ex 怪物袋 DropType = 20（sub_140386AB0:718 末参；classic 是 15），实得 {EventItemBagExRoll.MonsterBagExDropType}");
        Check(EventItemBagExRoll.RuudCap == 2_000_000_000, "RUUD 钳制上界 2e9");
        byte[] frame = GmCommandProtocol.BuildRuudFrame(2_000_000_000, 7);
        Check(frame.Length == 16 && frame[2] == 0xD0 && frame[3] == 0xF1
              && System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(8, 4)) == 7,
            "RUUD 帧：C1 10 D0 F1 + 总额 + 增量 + 01（Ex 支与 GM 支共用同一帧形）");

        // ---- ⑬ XML 一路通到模型：归组键、缺属性默认 1、重名属性取首见 ----
        EventItemBag parsed = EventItemBagXmlLoader.Parse(System.Xml.Linq.XDocument.Parse("""
            <ItemBag>
              <BagConfigEx>
                <Config Index="0" DropRate="10000" EqualAttributes="1"/>
                <Config Index="1" DropRate="6000" EqualAttributes="0"/>
              </BagConfigEx>
              <BagDropInfoEx>
                <DropInfo Index="0" Section="6" SectionRate="10000" MoneyAmount="0" OptionValue="1"
                          AccountLevel0="1" AccountLevel1="1" AccountLevel2="1" AccountLevel3="1"
                          DW="0" DK="1" FE="1" MG="1" DL="1" SU="1" RF="1" GL="1"
                          RW="1" SL="1" GC="1" LM="1" KM="1" IK="1" AL="1" CS="1"/>
                <DropInfo Index="1" Section="5" SectionRate="20000"/>
                <DropInfo Index="9" Section="5" SectionRate="1"/>
              </BagDropInfoEx>
              <BagRuudInfoEx>
                <RuudInfo Section="5" RuudMin="10" RuudMax="100"/>
                <RuudInfo Section="6" RuudMin="1" RuudMax="2"/>
              </BagRuudInfoEx>
              <BagCashShopEx>
                <Info Section="5" ItemIndex="7221" ItemLevel="0" WcointMin="1" WcointMax="2"
                      GoblinPointMin="3" GoblinPointMax="4"/>
              </BagCashShopEx>
              <BagItemsEx>
                <ItemEx Section="6" Index="7221" Level="0" Grade="0" Durability="2" Option0="1"
                        Option1="-1" Option2="0" Option3="0" Option4="0" Option5="0" Option6="0"
                        Attribute="0" ErrtelOptionLevel="0" Duration="0" Name="Talisman of Luck"/>
              </BagItemsEx>
            </ItemBag>
            """), null, out string? parseError)!;
        Check(parseError is null, "Ex XML 解析无错误");
        Check(parsed.HasExtendedConfiguration && parsed.ExConfigs.Count == 2, "两个节点面都识别：BagConfigEx 存在 + 2 条 Config");
        Check(parsed.ExConfigs[0] is { Index: 0, DropRate: 10000, EqualAttributes: 1 }, "Config0 的 Index/DropRate/EqualAttributes");
        Check(parsed.ExConfigs[1].DropRate == 6000, "Config1 的 DropRate 6000（部署件唯一一条非满权重）");
        Check(parsed.ExConfigs[0].DropInfos.Single().Section == 6, "DropInfo 按 **Index** 归到 Config（Index 0 → Section 6）");
        Check(parsed.ExConfigs[1].DropInfos.Single().Section == 5, "Config1 只收 Index 1 的那条（Index 9 的不串进来）");
        EventBagExDropInfo parsedInfo = parsed.ExConfigs[0].DropInfos[0];
        Check(parsedInfo.OptionValue == 1, "OptionValue 原值保留（位 0 = 烟花）");
        Check(parsedInfo.AccountLevel[0] == 1 && parsedInfo.AccountLevel[3] == 1,
            "AccountLevel0..3 按属性名逐列落位（下标 = 原版 v17[player[503] + 8] 的偏移序）");
        Check(parsedInfo.ClassFlags[0] == 0 && parsedInfo.ClassFlags[1] == 1, "职业旗 DW=0 / DK=1 按名字落位");
        Check(parsedInfo.ClassFlags[11] == 1 && parsedInfo.ClassFlags[12] == 1,
            "XML 书写序 LM 在 KM 前，但按名字查 ⇒ 下标 11 仍是 KM、12 仍是 LM");
        Check(parsed.ExConfigs[1].DropInfos[0].AccountLevel.SequenceEqual([1, 1, 1, 1])
              && parsed.ExConfigs[1].DropInfos[0].ClassFlags.All(flag => flag == 1),
            "属性整批缺失 ⇒ AccountLevel 与 16 个职业旗全默认 1（原版 LABEL_173 / LABEL_179）");
        Check(parsed.ExConfigs[1].DropInfos[0].Ruud.Single() is { RuudMin: 10, RuudMax: 100 },
            "RuudInfo 按 **Section** 归组（Section 5 → Config1）");
        Check(parsed.ExConfigs[1].DropInfos[0].CashShop.Single() is { ItemIndex: 7221, WcointMin: 1, GoblinPointMax: 4 },
            "BagCashShopEx/Info 的 7 个字段全解析");
        Check(parsedInfo.Ruud.Single() is { RuudMin: 1, RuudMax: 2 }, "Section 6 的 RuudInfo 归到 Config0");
        Check(parsedInfo.Items.Single() is { ItemIndex: 7221, Durability: 2, Option0: 1, Option1: -1 },
            "ItemEx 字段与 XML 原文一致（含 Option1 = -1 这个「行未命中」值）");
        Check(parsed.ExConfigs[0].DropInfos[0].Items.Single().Section == 6, "ItemEx 的 Section 原值保留");

        // 20 条容量门（原版此处是栈越界，本仓截断）
        var many = string.Join(string.Empty, Enumerable.Range(0, 22)
            .Select(i => $"<DropInfo Index=\"0\" Section=\"{i}\" SectionRate=\"1\"/>"));
        EventItemBag capped = EventItemBagXmlLoader.Parse(System.Xml.Linq.XDocument.Parse(
            $"<ItemBag><BagConfigEx><Config Index=\"0\" DropRate=\"10000\"/></BagConfigEx>" +
            $"<BagDropInfoEx>{many}</BagDropInfoEx></ItemBag>"), null, out _)!;
        Check(capped.ExConfigs[0].DropInfos.Count == EventItemBagTable.MaxExDropInfoPerConfig
              && capped.ExTruncatedDropInfos == 2,
            $"单 Config 22 条 DropInfo ⇒ 截断到 {EventItemBagTable.MaxExDropInfoPerConfig} 条并计 2 条截断");

        // 空 BagConfigEx（有节点无 Config）⇒ Ex vector 为空 ⇒ 原版仍走 classic 支
        EventItemBag emptyEx = EventItemBagXmlLoader.Parse(System.Xml.Linq.XDocument.Parse(
            "<ItemBag><BagConfigEx/><BagConfig Name=\"c\" ItemDropRate=\"100\" ItemDropCount=\"1\"/>" +
            "<BagItems><Item Section=\"0\" Type=\"0\"/></BagItems></ItemBag>"), null, out _)!;
        Check(emptyEx.HasExtendedConfiguration && emptyEx.ExConfigs.Count == 0,
            "有 BagConfigEx 节点但无 Config ⇒ Ex vector 空");
        Check(EventItemBagExRoll.MonsterBagExDropType != EventItemBagRoll.MonsterBagDropType,
            "Ex 与 classic 的 DropType 不同（20 vs 15），分派后不得互相冒充");

        // ---- ⑭ 重名属性走装载器修复支（部署件 443..451 的形态）：保留首见 = 原版属性查找语义 ----
        string repairDirectory = Path.Combine(Path.GetTempPath(), "gs-eventbag-ex-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(repairDirectory);
            string repairPath = Path.Combine(repairDirectory, "443 - Elixir Jar.xml");
            File.WriteAllText(repairPath, """
                <?xml version="1.0" encoding="utf-8"?>
                <ItemBag>
                  <BagConfigEx><Config Index="0" DropRate="10000" EqualAttributes="0"/></BagConfigEx>
                  <BagDropInfoEx>
                    <DropInfo Index="0" Section="6" SectionRate="10000" MoneyAmount="0" OptionValue="0"
                              AccountLevel0="1" AccountLevel1="1" AccountLevel2="1" AccountLevel3="1"
                              AccountLevel0="0" AccountLevel1="0" AccountLevel2="0" AccountLevel3="0"
                              DW="1" DK="1" FE="1" MG="1" DL="1" SU="1" RF="1" GL="1"
                              RW="1" SL="1" GC="1" LM="1" KM="1" IK="1" AL="1" CS="1"/>
                  </BagDropInfoEx>
                  <BagItemsEx>
                    <ItemEx Section="6" Index="7221" Level="0" Grade="0" Durability="1" Option0="-1"
                            Option1="-1" Option2="-1" Option3="-1" Option4="-1" Option5="-1" Option6="-1"
                            Attribute="0" ErrtelOptionLevel="0" Duration="0"/>
                  </BagItemsEx>
                </ItemBag>
                """);
            EventItemBag? repairedBag = EventItemBagXmlLoader.Load(repairPath, out string? repairError, out bool repaired);
            Check(repaired && repairError is null && repairedBag is not null,
                $"重名 AccountLevel0..3 的件走修复支装载成功（repaired={repaired}, error={repairError}）");
            Check(repairedBag!.ExConfigs[0].DropInfos[0].AccountLevel.SequenceEqual([1, 1, 1, 1]),
                "修复支保留**首见**的 AccountLevel=1（原版属性查找是 while 链首个 strcmp 命中即 break）");
            Check(repairedBag.ExConfigs[0].DropInfos[0].Items.Single().ItemIndex == 7221,
                "修复支之后 Ex 的 ItemEx 仍按 Section 正确归组");
        }
        finally
        {
            try { Directory.Delete(repairDirectory, recursive: true); } catch (IOException) { }
        }

        return checks;
    }
}
