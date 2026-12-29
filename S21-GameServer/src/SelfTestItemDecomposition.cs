namespace MuServer.GameServer;

/// <summary>R199 台架：CG 0x35 分解帧层 / 分类 / 资格门 / 结果选择。</summary>
internal static class SelfTestItemDecomposition
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        {
            checks++;
            if (!value) { throw new InvalidOperationException("item-decomposition: " + message); }
        }

        byte[] success = ItemDecompositionProtocol.BuildReply(true, 7458, 1);
        Check(success.Length == 12
            && success[0] == 0xC1 && success[1] == 0x0C && success[2] == 0x35 && success[3] == 1
            && success[4] == 0x22 && success[5] == 0x1D && success[6] == 0 && success[7] == 0
            && success[8] == 1 && success[9] == 0 && success[10] == 0 && success[11] == 0,
            "12B success reply C1 0C 35 01 + result/count LE");
        byte[] fail = ItemDecompositionProtocol.BuildReply(false, 7458, 1);
        Check(fail[3] == 0 && fail.AsSpan(4).ToArray().All(b => b == 0),
            "12B failure reply zeroes [3..11]");

        Check(ItemDecompositionProtocol.IsFrame([0xC1, 0x06, 0x35, 12, 1])
            && !ItemDecompositionProtocol.IsFrame([0xC1, 0x06, 0x36, 12, 1])
            && ClientCodeRemap.Normalize(0x35) == 0x35
            && ItemDecompositionProtocol.TryParse([0xC1, 0x06, 0x35, 12, 1], out byte slot, out byte mode)
            && slot == 12 && mode == 1, "0x35 wire/frame identity parses [3]/[4]");
        Check(!ItemDecompositionProtocol.TryParse([0xC1, 0x03, 0x35, 12], out _, out _),
            "0x35 short request rejected");

        ItemTable table = ItemTable.Parse("""
            <ItemTable>
              <Section Index="0">
                <Item Index="100" ItemGroup="8" KindA="1" KindB="0" Slot="2" Name="SetItem" />
                <Item Index="101" ItemGroup="26" KindA="1" KindB="0" Slot="2" Name="Errtel" />
                <Item Index="102" ItemGroup="20" KindA="79" KindB="0" Slot="2" Name="Guardian" />
                <Item Index="103" ItemGroup="28" KindA="1" KindB="0" Slot="2" Name="Artifact" />
                <Item Index="104" ItemGroup="5" KindA="1" KindB="0" Slot="2" Name="Periodic" />
                <Item Index="105" ItemGroup="1" KindA="5" KindB="0" Slot="2" Name="Plain" />
              </Section>
            </ItemTable>
            """);

        ItemSlot Make(ushort index)
        {
            ItemSlot slot = ItemSlot.CreateCleared();
            slot.ItemIndex = index;
            return slot;
        }

        ItemSlot set = Make(100);
        set.SetByte(226, 0x01);
        Check(ItemDecompositionPolicy.Category(set, table) == 1
            && ItemDecompositionPolicy.RejectCode(set, table) == 0,
            "set item -> kind 1 and eligible");

        ItemSlot errtel = Make(101);
        Check(ItemDecompositionPolicy.Category(errtel, table) == 2,
            "group 26 -> kind 2 (Errtel)");

        ItemSlot guardian = Make(102);
        Check(ItemDecompositionPolicy.Category(guardian, table) == 3,
            "group 20 / KindA 79 -> kind 3 (Guardian)");

        ItemSlot artifact = Make(103);
        Check(ItemDecompositionPolicy.Category(artifact, table) == 5
            && ItemDecompositionPolicy.RejectCode(artifact, table) == 0,
            "group 28 -> kind 5 (Artifact) and eligible");

        ItemSlot expired = Make(104);
        expired.SetByte(230, 1);
        Check(ItemDecompositionPolicy.Category(expired, table) == 4
            && ItemDecompositionPolicy.RejectCode(expired, table) == 0,
            "expired periodic -> kind 4 and eligible");
        expired.SetByte(229, 0);
        expired.SetDword(232, 100);
        Check(ItemDecompositionPolicy.Category(expired, table) == 4
            && ItemDecompositionPolicy.RejectCode(expired, table) == 3,
            "periodic with running timer -> native reject 3");

        ItemSlot plain = Make(105);
        Check(ItemDecompositionPolicy.Category(plain, table) == 0
            && ItemDecompositionPolicy.RejectCode(plain, table) == 1,
            "unrelated item -> no category and reject 1");

        ItemSlot setWithOption = Make(100);
        setWithOption.SetByte(226, 0x01);
        setWithOption.SetUInt16(276, 1);
        Check(ItemDecompositionPolicy.RejectCode(setWithOption, table) == 2,
            "set item with +276 low nibble -> native reject 2");

        var row = new ItemDecompositionTable.Row(
            1, 0, 1, 6000, 7458, 2000, 7460, 2000, 7462, 300, 1000);
        Check(ItemDecompositionPolicy.SelectResult(row, 0) == 7458
            && ItemDecompositionPolicy.SelectResult(row, 5999) == 7458
            && ItemDecompositionPolicy.SelectResult(row, 6000) == 7460
            && ItemDecompositionPolicy.SelectResult(row, 7999) == 7460
            && ItemDecompositionPolicy.SelectResult(row, 8000) == 7462
            && ItemDecompositionPolicy.SelectResult(row, 9999) == 7462
            && ItemDecompositionPolicy.SelectResult(row, 10000) == -1,
            "Normal/Rare/Epic cumulative result selection");

        return checks;
    }
}