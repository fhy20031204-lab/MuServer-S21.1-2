namespace MuServer.GameServer;

/// <summary>
/// F-3 台架：<c>Data/Effect.txt</c> → <see cref="GameObjectEffectTable"/> 的生产接线
/// （原版装载器 <c>sub_140352BB0</c>，预填 <c>sub_140352B50</c>）。
///
/// <para>覆盖四层：① 空/装/整表替换状态；② 12 列 → <c>Definition</c> 的逐字段映射（合成表）；
/// ③ 部署件 Index 122 逐字段对账 + <c>*</c> ⇒ <c>-1</c>；
/// ④ 端到端：<see cref="GameObject.TryAddEffect"/> 的槽内
/// <c>+8/+10/+12/+13/+14/+19/+23..</c> 取值。</para>
/// </summary>
internal static class SelfTestEffectParameter
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition) { throw new InvalidOperationException("effect-parameter: " + message); }
        }

        try
        {
            // ---- ① 状态：Clear ⇒ 未装载；装载 ⇒ IsLoaded + Count 对账；再装 ⇒ 整表替换 ----
            GameObjectEffectTable.Clear();
            Check(!GameObjectEffectTable.IsLoaded && GameObjectEffectTable.Count == 0,
                "Clear ⇒ 未装载 / Count 0");

            // 合成两行：覆盖全部 8 个数值列与 '*' 列；Index 497/498 不连续且部署件未占用（未出现的行不落表）。
            EffectTable synthetic = EffectTable.Parse(
                "//Index Group ItemIndex Name Save Type Flag Count Value1 Value2 Value3 Value4\n" +
                "497 3 1234 \"Synthetic\" 1 1 0 99 11 12 13 *\n" +
                "498 4 * \"Second\" 0 2 0 * * 5 * *\n");
            int syntheticLoaded = GameObjectEffectTable.LoadFromEffectTable(synthetic);
            Check(syntheticLoaded == 2 && GameObjectEffectTable.IsLoaded && GameObjectEffectTable.Count == 2,
                $"合成表装载 2 条（got {syntheticLoaded} / Count {GameObjectEffectTable.Count}）");
            Check(GameObjectEffectTable.TryGet(497, out GameObjectEffectTable.Definition d7)
                  && d7.SelfIndex == 497 && d7.SubIndex == 3 && d7.Field84 == 1
                  && d7.Type == 1 && d7.Field92 == 0 && d7.Duration == 99
                  && d7.ValueDefaults.Length == 4
                  && d7.ValueDefaults[0] == 11 && d7.ValueDefaults[1] == 12
                  && d7.ValueDefaults[2] == 13 && d7.ValueDefaults[3] == -1,
                "合成行 497：12 列 → Definition 逐字段（Save/Type/Flag/Count/Value1..4）");
            Check(GameObjectEffectTable.TryGet(498, out GameObjectEffectTable.Definition d8)
                  && d8.SubIndex == 4 && d8.Type == 2 && d8.Duration == -1
                  && d8.ValueDefaults[0] == -1 && d8.ValueDefaults[1] == 5
                  && d8.ValueDefaults[2] == -1 && d8.ValueDefaults[3] == -1,
                "合成行 498：'*' 列 ⇒ -1（UseArgument），Type=2 原样落表");
            Check(!GameObjectEffectTable.TryGet(499, out _),
                "未出现的行 ⇒ TryGet false（等价原版预填 +8 = -1）");
            Check(GameObjectEffectTable.UseArgument == -1, "UseArgument 哨兵 = -1");

            // 部署件装载：整表替换（合成表的 497/498 必须消失），并与 395 行对账。
            string deployed = Path.Combine(AppContext.BaseDirectory, "Data", "Effect.txt");
            Check(File.Exists(deployed), $"部署件必须随二进制就位（got {deployed}）");
            EffectTable table = EffectTable.Load(deployed, null);
            int loaded = GameObjectEffectTable.LoadFromEffectTable(table);
            Check(GameObjectEffectTable.IsLoaded && loaded == table.Count
                  && GameObjectEffectTable.Count == table.Count,
                $"装载后 IsLoaded 且 Count == EffectTable.Count（got {loaded}/{GameObjectEffectTable.Count} vs {table.Count}）");
            Check(table.Count == 395,
                $"S21 部署件 395 行（与现有 395/108 断言同源；got {table.Count}）");
            Check(!GameObjectEffectTable.TryGet(497, out _) && !GameObjectEffectTable.TryGet(498, out _),
                "★ 整表替换：上一次装载的行不残留");

            // ---- ② 部署件 Index 122（Hawk Figurine）逐字段对账 ----
            EffectRow? found = table.FindByIndex(122);
            Check(found is not null, "部署件存在 Index 122");
            EffectRow row = found!.Value;
            Check(GameObjectEffectTable.TryGet(122, out GameObjectEffectTable.Definition definition),
                "TryGet(122) 命中");
            Check(definition.SelfIndex == row.Index
                  && definition.SubIndex == row.Group
                  && definition.Field84 == row.Save
                  && definition.Type == row.Type
                  && definition.Field92 == row.Flag
                  && definition.Duration == row.Count,
                "★ Definition 六字段 == EffectRow 对应列（Index/Group/Save/Type/Flag/Count）");
            Check(definition.ValueDefaults.Length == 4
                  && definition.ValueDefaults[0] == row.Value1
                  && definition.ValueDefaults[1] == row.Value2
                  && definition.ValueDefaults[2] == row.Value3
                  && definition.ValueDefaults[3] == row.Value4,
                "★ ValueDefaults[0..3] == EffectRow.Value1..4");
            Check(row.Group == 76 && row.Value1 == 10 && definition.ValueDefaults[0] == 10,
                $"现有自检已钉住的锚点：Index 122 / Group 76 / Value1 10（got G={row.Group} V1={row.Value1}）");
            Check(row.Count == GameObjectEffectTable.UseArgument
                  && definition.ValueDefaults[1] == GameObjectEffectTable.UseArgument
                  && definition.ValueDefaults[2] == GameObjectEffectTable.UseArgument
                  && definition.ValueDefaults[3] == GameObjectEffectTable.UseArgument,
                "★ '*' 列 ⇒ ValueDefaults 对应项 == -1（UseArgument）");

            // ---- ③ 端到端：TryAddEffect 的槽取值（122 的 Value1 走表 / Count 走调用方）----
            var obj = new GameObject(23042, null);
            Check(obj.TryAddEffect(0, 122, 3, 1, 2, 3, 4, 5, 6, rmv: -1),
                "TryAddEffect(122) 成功");
            int slot = obj.EffectSlotOf(122);
            Check(slot >= 0 && slot < GameObject.EffectSlotCount, $"122 落槽（got {slot}）");
            byte[] raw = obj.EffectSlotRaw(slot);
            Check(BitConverter.ToUInt16(raw, GameObject.EffectIndexOffset) == 122
                  && BitConverter.ToUInt16(raw, GameObject.EffectSubIndexOffset) == 76
                  && raw[GameObject.EffectField12Offset] == 0
                  && raw[GameObject.EffectTypeOffset] == 1
                  && raw[GameObject.EffectField14Offset] == 0,
                "槽 +8/+10/+12/+13/+14 = 122/76/0/1/0（表字段落槽）");
            Check(BitConverter.ToUInt16(raw, GameObject.EffectDurationValueOffset) == 3,
                "★ 表 Count = -1 ⇒ 槽 +19 用调用方 count 3");
            Check(BitConverter.ToUInt16(raw, GameObject.EffectValueOffset) == 10,
                "★★ 槽 +23 Value1 = 表默认 10，不是调用方 1");
            Check(BitConverter.ToUInt16(raw, GameObject.EffectValueOffset + 2) == 2
                  && BitConverter.ToUInt16(raw, GameObject.EffectValueOffset + 4) == 3
                  && BitConverter.ToUInt16(raw, GameObject.EffectValueOffset + 6) == 4
                  && BitConverter.ToUInt16(raw, GameObject.EffectValueOffset + 8) == 5
                  && BitConverter.ToUInt16(raw, GameObject.EffectValueOffset + 10) == 6,
                "★ 表 Value2..4 = -1 ⇒ 槽 +25/+27/+29 用调用方 2/3/4；v5/v6 透传");

            // ---- ④ Duration 走表 Count：取非 -1、非 Type 2 的部署件行（Index 35，Count 1800）----
            EffectRow? foundDuration = table.FindByIndex(35);
            Check(foundDuration is not null, "部署件存在 Index 35（Duration 用例）");
            EffectRow durationRow = foundDuration!.Value;
            Check(durationRow.Count != GameObjectEffectTable.UseArgument
                  && durationRow.Type != GameObjectEffectTable.TypeTimed,
                $"Index 35 是非限时且 Count != -1（got Count={durationRow.Count} Type={durationRow.Type}）");
            Check(obj.TryAddEffect(0, 35, 7, 1, 1, 1, 1, 0, 0),
                "TryAddEffect(35) 成功");
            byte[] rawDuration = obj.EffectSlotRaw(obj.EffectSlotOf(35));
            Check(BitConverter.ToUInt16(rawDuration, GameObject.EffectDurationValueOffset)
                  == (ushort)durationRow.Count,
                $"★★ 槽 +19 = 表 Count {durationRow.Count}，不是调用方 7");
            Check(rawDuration[GameObject.EffectTypeOffset] == (byte)durationRow.Type,
                "槽 +13 = 表 Type");
            Check(BitConverter.ToUInt16(rawDuration, GameObject.EffectValueOffset) == 10,
                "槽 +23 = 表 Value1 10（调用方给 1）");
        }
        finally
        {
            // ★ 必须清干净：后续 VerifyLuaCalcEngine 的 AddEffect 段断言 !IsLoaded。
            GameObjectEffectTable.Clear();
        }

        return checks;
    }
}
