using System.Buffers.Binary;

namespace MuServer.GameServer;

internal static class SelfTestFruitUse
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool ok, string name)
        {
            checks++;
            if (!ok) throw new InvalidOperationException("Fruit use: " + name);
        }
        var defaults = DefaultClassInfoTable.Parse("0 18 18 15 30 0 60 60 1 2 2 2\n4 26 20 20 15 25 90 40 1.5 1 2 1.5\nend");
        var deployed = DefaultClassInfoTable.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,
            "Data", "Character", "DefaultClassInfo.txt")));
        Check(deployed.Count == 16 && deployed.BaseStat(1, 0) == 28 && deployed.BaseStat(15, 0) == 26,
            "shipped native class data covers all sixteen classes");
        Check(defaults.Count == 2 && defaults.BaseStat(0, 0) == 18 && defaults.BaseStat(4, 4) == 25,
            "native 48-byte class rows expose the five base attributes");
        Check(defaults.BaseStat(16, 0) == 0 && defaults.BaseStat(0, 5) == 0, "native class/stat bounds");
        // ★ 2026-11-05 G-49：行内第 10/11 列 = VitalityToLife / EnergyToMana，**F32**。
        //   夹具第 4 行 col10=2 / col11=1.5；邻列 col8/col9 是 1.5 / 1 ⇒ 取错列会当场翻红。
        Check(defaults.VitalityToLife(0) == 2f && defaults.EnergyToMana(0) == 2f
                && defaults.VitalityToLife(4) == 2f && defaults.EnergyToMana(4) == 1.5f,
            "class row columns 10/11 expose VitalityToLife/EnergyToMana as F32 (no integer truncation)");
        Check(deployed.VitalityToLife(1) == 3f && deployed.EnergyToMana(1) == 1f
                && deployed.VitalityToLife(15) == 3f && deployed.EnergyToMana(15) == 1f,
            "shipped native class table: DK / Crusader = 3.0 / 1.0（邻列 8/9 是 2.0 / 0.5）");
        Check(defaults.VitalityToLife(16) == -1f && defaults.EnergyToMana(-1) == -1f
                && new DefaultClassInfoTable().VitalityToLife(0) == -1f,
            "unloaded table / out-of-range class falls back to the constructor's -1f (NaN pattern), never 0");
        var duplicated = DefaultClassInfoTable.Parse("0 1 2 3 4 5 6 7 8 9 10 11\n0 18 18 15 30 0 60 60 1 2 2 2\nend");
        Check(duplicated.Count == 1 && duplicated.BaseStat(0, 0) == 18, "later class row overwrites");
        ItemSlot[] inventory = Enumerable.Range(0, InventoryLedger.SlotCount).Select(_ => ItemSlot.CreateCleared()).ToArray();
        var cfg = new GameServerConfig
        {
            MaxStatPoints = [65000, 65000, 65000, 65000],
            FruitAddPointMin = 3, FruitAddPointMax = 3, FruitSubPointMin = 9, FruitSubPointMax = 9,
            FruitAddSuccessRates = [100, 0, 100, 100], FruitSubSuccessRates = [100, 100, 100, 100],
        };
        var attrs = new CharacterAttributes { Class = 0, Level = 100, LevelUpPoints = 7 };
        attrs.Base[0] = 19;
        attrs.Base[3] = 40;
        FruitUseFlow.Result Add(int itemLevel = 0) => FruitUseFlow.Execute(attrs, inventory, itemLevel, false, 0, cfg, defaults);
        var add = Add();
        Check(add.Consume && add.Changed && attrs.Base[3] == 43 && attrs.FruitAddPoint == 3
            && attrs.LevelUpPoints == 7, "energy fruit adds 3 without spending level points");
        Check(add.Reply.Length == 36 && add.Reply.AsSpan(0, 7).SequenceEqual(new byte[] { 0xC1, 0x24, 0x2C, 0, 3, 0, 0 }),
            "native C1 24 2C response prefix and item-level stat byte");
        Check(BinaryPrimitives.ReadInt32LittleEndian(add.Reply.AsSpan(8)) == 3
            && BinaryPrimitives.ReadInt32LittleEndian(add.Reply.AsSpan(12)) == 7
            && BinaryPrimitives.ReadInt32LittleEndian(add.Reply.AsSpan(28)) == 43, "native dword fields");
        var sub = FruitUseFlow.Execute(attrs, inventory, 3, true, 0, cfg, defaults);
        Check(sub.Consume && sub.Changed && sub.Reply[3] == 3 && sub.Reply[6] == 3
            && attrs.Base[0] == 18 && attrs.FruitSubPoint == 1 && attrs.LevelUpPoints == 8,
            "strength subtraction clamps at the class minimum and refunds the actual delta");
        sub = FruitUseFlow.Execute(attrs, inventory, 3, true, 0, cfg, defaults);
        Check(!sub.Consume && sub.Reply[3] == 38, "base-stat floor refuses without consuming");
        var fail = FruitUseFlow.Execute(attrs, inventory, 0, false, 1, cfg, defaults);
        Check(fail.Consume && !fail.Changed && fail.Reply[3] == 1 && attrs.FruitAddPoint == 3,
            "AL1 probability failure consumes whole fruit but adds no points");
        attrs.FruitAddPoint = 21;
        add = Add();
        Check(add.Consume && attrs.FruitAddPoint == 22 && BinaryPrimitives.ReadInt32LittleEndian(add.Reply.AsSpan(8)) == 1,
            "last successful fruit clamps to the native level-100 budget of 22");
        add = Add();
        Check(!add.Consume && add.Reply[3] == 37, "exhausted fruit budget");
        attrs.FruitAddPoint = 0;
        attrs.Base[3] = 65000;
        Check(Add().Reply[3] == 33 && !Add().Consume, "account stat ceiling");
        attrs.Base[3] = 40;
        attrs.Level = 9;
        Check(Add().Reply[3] == 2 && !Add().Consume, "base level below 10");
        attrs.Level = 100;
        Check(Add(4).Reply[3] == 2 && !Add(4).Consume, "leadership fruit restricted to Dark Lord");
        Check(Add(5).Reply[3] == 33 && !Add(5).Consume, "unknown fruit level");
        inventory[0].ItemIndex = 4096;
        Check(Add().Reply[3] == 16 && !Add().Consume, "equipment must be removed");
        inventory[0].ClearInPlace();
        attrs.Level = 401;
        Check(Add().Reply[3] == 37 && !Add().Consume, "base level beyond native fruit table");
        Check(FruitUseFlow.SuccessRate(10, 100) == 100 && FruitUseFlow.SuccessRate(11, 100) == 70
            && FruitUseFlow.SuccessRate(20, 100) == 60 && FruitUseFlow.SuccessRate(40, 100) == 50
            && FruitUseFlow.SuccessRate(60, 100) == 40 && FruitUseFlow.SuccessRate(90, 100) == 30,
            "native probability bands use spent points minus ten");
        string path = Path.Combine(Path.GetTempPath(), "fruit-ini-" + Guid.NewGuid().ToString("N") + ".dat");
        try
        {
            File.WriteAllText(path, "[GameServerInfo]\nMaxStatPoint_AL2=123\nFruitAddPointMin=1\nFruitAddPointMax=3\nFruitAddPointSuccessRate_AL2=-1\nFruitSubPointMin=1\nFruitSubPointMax=9\nFruitSubPointSuccessRate_AL3=77\n");
            GameServerConfig loaded = GameServerConfig.Load(path);
            Check(loaded.MaxStatPoints[2] == 123 && loaded.MaxStatPoints[0] == 0
                && loaded.FruitAddPointMax == 3 && loaded.FruitSubPointMax == 9
                && loaded.FruitAddSuccessRates[2] == -1 && loaded.FruitSubSuccessRates[3] == 77,
                "native Common keys retain AL indexing and missing-key zero defaults");
        }
        finally { File.Delete(path); }
        return checks;
    }
}
