using System.Buffers.Binary;
using System.Net.Sockets;

namespace MuServer.GameServer;

internal static class SelfTestItemSerial
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        { checks++; if (!value) { throw new InvalidOperationException("item-serial: " + message); } }
        ItemTable items = ItemTable.Load(Path.Combine(AppContext.BaseDirectory, "Data", "Item", "Item.xml"), null);
        ItemOptionRateTable rates = ItemOptionRateTable.Load(
            Path.Combine(AppContext.BaseDirectory, "Data", "Item", "ItemOptionRate.txt"), null);
        ItemSetTypeTable setItemTypes = ItemSetTypeTable.Load(
            Path.Combine(AppContext.BaseDirectory, "Data", "Item", "SetItem - Settings", "SetItemType.xml"), null);
        using var session = new ClientSession(23000, new TcpClient())
        { AccountId = "serialacc", CharacterName = "Hero", Type = SessionType.Player, State = SessionState.InGame };
        var drop = new ItemSerialProtocol.Drop(7191, 1, 0, 0, 0, 0, 0, 135, 126, session.Id, 22);

        ItemEntry registeredEntry = items.Find(26)!.Value;
        Check(registeredEntry.TwoHand == 0 && ItemSerialOptionGenerator.SocketRateRow(registeredEntry) == 3
            && ItemSerialOptionGenerator.RollSocketCount(rates, registeredEntry, 0) == 1,
            "Item.xml TwoHand (+316) selects section 6 row 3 and weighted output is socket count");
        Check(ItemSerialOptionGenerator.RollSetValue(rates, 2, 0) == 1,
            "section 5 Set weighted output is the requested set value");
        Check(ItemSerialOptionGenerator.RollMapSetSocketCount(rates, new ScriptedBagRandom([1])) == 0,
            "sub_1404599C0 socket roll uses section 6 row 2, not TwoHand rows 3/4");
        Check(ItemSerialOptionGenerator.GenerateSetOption(2, 1, setItemTypes,
                new ScriptedBagRandom([])) == 5,
            "SetItemType loader record Index=2 / OptionIndex0=21 generates native a13 bit encoding");
        ItemSerialOptionGenerator.GeneratedOptions generatedOptions = ItemSerialOptionGenerator.Generate(
            rates, 2, 2, items.Find(2)!.Value, setItemTypes, new ScriptedBagRandom([]), 0, 0);
        Check(generatedOptions.SetOption == 5
            && generatedOptions.SocketOptions.AsSpan().SequenceEqual(ItemSerialOptionGenerator.EmptySocketOptions),
            "production option generator joins section 5 with SetItemType metadata and no eligible sockets");
        int firstSetItem = -1;
        int nextSetItem = -1;
        for (int i = 0; i < ItemSetTypeTable.Capacity; i++)
        {
            if (setItemTypes.IsLinked(i) && items.Find((ushort)i) is { } setEntry
                && setEntry.Index <= ItemTable.ItemIndexMax)
            {
                if (firstSetItem < 0) { firstSetItem = i; }
                else { nextSetItem = i; break; }
            }
        }
        Check(firstSetItem >= 0 && ItemSerialOptionGenerator.PickMapSetItem(items, setItemTypes, 0) == firstSetItem
            && ItemSerialOptionGenerator.PickMapSetItem(items, setItemTypes, 0,
                new HashSet<int> { firstSetItem }) == nextSetItem,
            "map Set pool uses linked live items with equal weight 100 and honors native exclusion input");
        Check(ItemSerialOptionGenerator.TryGenerateMapSetDrop(items, setItemTypes, rates,
                new ScriptedBagRandom(Enumerable.Repeat(1, 64), fallback: 1), 0, 11, 12, session.Id,
                out ItemSerialProtocol.Drop? mapSetDrop)
            && mapSetDrop is { DropType: ItemSerialOptionGenerator.DropTypeMapSetItem,
                SetOption: 5, ItemIndex: var generatedSetItem,
                SocketOptions: var generatedSetSockets }
            && generatedSetSockets is { Length: 5 }
            && generatedSetSockets.AsSpan().SequenceEqual(ItemSerialOptionGenerator.EmptySocketOptions)
            && generatedSetItem == firstSetItem,
            "sub_1404599C0 production generator emits selected Set pool item and DropType 21");
        ItemSerialProtocol.Drop generatedMapSetDrop = mapSetDrop
            ?? throw new InvalidOperationException("item-serial: map Set generator returned no drop");
        byte[] mapSetRequest = ItemSerialProtocol.BuildRequest(session, generatedMapSetDrop, items);
        byte[] mapSetReply = BuildDsReply(mapSetRequest, 0x05060708);
        ItemSlot mapSetRecord = ItemSerialProtocol.BuildItem(generatedMapSetDrop, 0x05060708,
            mapSetRequest[39], items);
        Check(mapSetRequest[74] == 21 && mapSetRequest[46] == 5 && mapSetReply[50] == 5
            && mapSetRecord.Flag226 == 5
            && mapSetRequest[39] == ItemDurability.ComputeCap(items, generatedMapSetDrop.ItemIndex,
                generatedMapSetDrop.Level, generatedMapSetDrop.Excellent, generatedMapSetDrop.SetOption, [], null)
            && mapSetRequest[39] != ItemDurability.ComputeCap(items, generatedMapSetDrop.ItemIndex,
                generatedMapSetDrop.Level, generatedMapSetDrop.Excellent, 0, [], null),
            "map Set branch preserves packed Set through 07/+226 and supplies it to durability a5");
        var setMetadata = new ItemSerialOptionGenerator.SetItemOptionMetadata(26, 1, 1, 1);
        Check(ItemSerialOptionGenerator.PackSetOption(26, 1, setMetadata,
                new ScriptedBagRandom([0, 1])) == 6
            && ItemSerialOptionGenerator.PackSetOption(26, 1, setMetadata,
                new ScriptedBagRandom([0, 0])) == 20,
            "native three-option random gate packs selected option bits into a13");
        ItemEntry? twoHandEntry = null;
        for (ushort i = 0; i < ItemTable.Capacity; i++)
        {
            if (items.Find(i) is { TwoHand: not 0 } candidate)
            { twoHandEntry = candidate; break; }
        }
        Check(twoHandEntry is ItemEntry twoHand
            && ItemSerialOptionGenerator.SocketRateRow(twoHand) == 4,
            "Item.xml TwoHand selects section 6 row 4");
        byte[] registeredSockets = ItemSerialOptionGenerator.BuildSocketOptions(26, registeredEntry, 5);
        Check(registeredSockets.AsSpan().SequenceEqual(new byte[] { 0xFE, 0xFE, 0xFE, 0xFF, 0xFF }),
            "registered socket pair capacity 3 clamps count and encodes FE before FF");
        ItemEntry? pentagramEntry = null;
        for (ushort i = 0; i < ItemTable.Capacity; i++)
        {
            if (items.Find(i) is { ItemGroup: ItemTable.PentagramItemGroup } candidate)
            { pentagramEntry = candidate; break; }
        }
        Check(pentagramEntry is ItemEntry pentagram
            && ItemSerialOptionGenerator.BuildSocketOptions(pentagram.Index, pentagram, 9)
                .AsSpan().SequenceEqual(new byte[] { 0xFE, 0xFE, 0xFE, 0xFE, 0xFE }),
            "ItemGroup 25 socket helper caps at five slots");
        Check(ItemSerialOptionGenerator.BuildSocketOptions(7191, items.Find(7191)!.Value, 2)
            .AsSpan().SequenceEqual(ItemSerialOptionGenerator.EmptySocketOptions),
            "unregistered non-pentagram item keeps native all-FF socket bytes");

        byte[] exactSockets = [0xFE, 0xFE, 0xFF, 0xFF, 0xFF];
        var optionDrop = drop with { SetOption = 0x18, SocketOptions = exactSockets };
        byte[] optionRequest = ItemSerialProtocol.BuildRequest(session, optionDrop, items);
        Check(optionRequest[46] == 0x18 && optionRequest.AsSpan(49, 5).SequenceEqual(exactSockets),
            "DS 07 request writes native a13 at 46 and a16 at 49..53");
        byte[] optionReply = BuildDsReply(optionRequest, 0x01020304);
        Check(optionReply[50] == 0x18 && optionReply.AsSpan(53, 5).SequenceEqual(exactSockets),
            "DS 07 reply shifts set and five socket bytes by four");
        ItemSlot optionItem = ItemSerialProtocol.BuildItem(optionDrop, 0x01020304, optionRequest[39], items);
        Check(optionItem.Flag226 == 0x18 && optionItem.GetByte(255) == 0xFE
            && optionItem.GetByte(256) == 0xFE && optionItem.GetByte(257) == 0xFF
            && optionItem.GetByte(258) == 0xFF && optionItem.GetByte(259) == 0xFF,
            "ground record preserves set at +226 and socket option bytes +255..259");

        // Native 34CF90 -> DS echo -> 34B160/37A450 scalar contract.
        var metadataDrop = optionDrop with { Duration = 0x65432109, JewelOfHarmonyOption = 0xA5, ItemOptionEx = 0x80,
            Amount = 0x1020304, Map = ItemSerialProtocol.InventoryDestination };
        byte[] metadataRequest = ItemSerialProtocol.BuildRequest(session, metadataDrop, items);
        byte[] metadataReply = BuildDsReply(metadataRequest, 0x11223344);
        ItemSlot metadataItem = ItemSerialProtocol.BuildItem(metadataDrop, 0x11223344, metadataRequest[39], items);
        Check(metadataRequest[47] == 0xA5 && metadataRequest[48] == 0x80
            && BinaryPrimitives.ReadInt32LittleEndian(metadataRequest.AsSpan(56, 4)) == 0x65432109,
            "native request carries Harmony@47, Ex@48 and absolute Duration@56");
        Check(metadataReply[51] == 0xA5 && metadataReply[52] == 0x80
            && BinaryPrimitives.ReadInt32LittleEndian(metadataReply.AsSpan(60, 4)) == 0x65432109,
            "DS echo shifts both scalar option bytes and expiry by four");
        Check(BinaryPrimitives.ReadInt32LittleEndian(metadataRequest.AsSpan(60, 4)) == 0x1020304
            && BinaryPrimitives.ReadInt32LittleEndian(metadataReply.AsSpan(64, 4)) == 0x1020304
            && metadataItem.GetDword(184) == 0x1020304,
            "ItemCoint amount is distinct from expiry and reaches slot+184");
        Check(ItemSerialProtocol.BuildItem(metadataDrop with { Map = 0 }, 5, metadataRequest[39], items)
            .GetDword(184) == 0, "ground creation does not copy the case-235-only amount field");
        Check(metadataItem.GetByte(248) == 0xA5 && metadataItem.Flag254 == 0x80
            && metadataItem.Flag230 == 1 && metadataItem.GetByte(231) == 1
            && metadataItem.GetDword(232) == 0x65432109,
            "slot construction retains native Harmony and period flags/expiry");
        byte[] forgedExpiry = metadataReply.ToArray(); forgedExpiry[60] ^= 1;
        byte[] forgedHarmony = metadataReply.ToArray(); forgedHarmony[51] ^= 1;
        Check(!ItemSerialProtocol.Matches(metadataRequest, forgedExpiry)
            && !ItemSerialProtocol.Matches(metadataRequest, forgedHarmony),
            "metadata changes in a reply cannot match a pending creation");
        ItemSlot ordinaryMetadata = ItemSerialProtocol.BuildItem(metadataDrop with
            { Duration = 0, JewelOfHarmonyOption = 0, ItemOptionEx = 0 }, 9, metadataRequest[39], items);
        Check(ordinaryMetadata.Flag230 == 0 && ordinaryMetadata.GetByte(231) == 0
            && ordinaryMetadata.GetDword(232) == 0 && ordinaryMetadata.GetByte(248) == 0,
            "zero metadata preserves ordinary item semantics");

        var requests = new ItemSerialRequests();
        Check(requests.TryBegin(session, drop, items, 100, out var pending), "first create accepted");
        byte[] request = pending!.Request;
        Check(request.Length == 80 && request[0] == 0x38 && request[5] == 0xF9 && request[8] == 7
            && BinaryPrimitives.ReadInt32LittleEndian(request.AsSpan(1)) == 80, "native 80B DEVS request");
        Check(BinaryPrimitives.ReadUInt16LittleEndian(request.AsSpan(36)) == 7191 && request[38] == 1
            && request[32] == 135 && request[33] == 126 && request[74] == 22, "native item/map/drop type offsets");
        Check(BinaryPrimitives.ReadInt64LittleEndian(request.AsSpan(24)) == session.SessionToken
            && GameProtocol.ReadFixedString(request.AsSpan(12, 11)) == "serialacc", "identity echoed independently of character name");
        Check(!requests.TryBegin(session, drop, items, 101, out _), "ambiguous concurrent create rejected");
        byte[] reply = BuildDsReply(request, 0xDEADBEEF);
        byte[] corrupt = reply.ToArray(); corrupt[32]++;
        Check(!requests.TryComplete(session, corrupt, 102, out _, out _), "wrong coordinates cannot consume request");
        corrupt = reply.ToArray(); corrupt[24]++;
        Check(!requests.TryComplete(session, corrupt, 102, out _, out _), "stale connection token rejected");
        corrupt = reply[..79];
        Check(!requests.TryComplete(session, corrupt, 102, out _, out _), "short reply rejected");
        Check(requests.TryComplete(session, reply, 102, out var completed, out uint serial)
            && serial == 0xDEADBEEF && ReferenceEquals(completed, pending), "matching reply completes once");
        Check(!requests.TryComplete(session, reply, 103, out _, out _), "unsolicited replay rejected");
        Check(requests.TryBegin(session, drop, items, 200, out _)
            && !requests.TryComplete(session, reply, 201, out _, out _), "same serial cannot fulfill a later identical create");
        Check(requests.TryComplete(session, BuildDsReply(request, 2), 202, out _, out serial) && serial == 2,
            "fresh serial still fulfills request after replay rejection");
        Check(requests.TryBegin(session, drop, items, 300, out _)
            && requests.TryComplete(session, BuildDsReply(request, 0, blocked: true), 301, out _, out serial)
            && serial == 0, "drop-limit rejection consumes request without creating an item");
        Check(requests.TryBegin(session, drop, items, 400, out _)
            && requests.TryComplete(session, BuildDsReply(request, 0), 401, out _, out serial) && serial == 0,
            "DS zero serial is represented as a failed create");
        Check(requests.TryBegin(session, drop, items, uint.MaxValue - 10, out _), "wraparound pending seed");
        requests.Expire(30_000);
        Check(!requests.TryBegin(session, drop, items, 30_001, out _),
            "timeout across tick wrap fences the connection until relog (07 has no request nonce)");
        Check(!requests.TryComplete(session, BuildDsReply(request, 88), 30_002, out _, out _),
            "an unseen late serial cannot be credited after timeout");
        Check(!requests.TryComplete(session, BuildDsReply(request, 0, blocked: true), 30_002, out _, out _),
            "an old blocked reply cannot consume a later create after timeout");
        session.CharacterName = "Other";
        Check(!requests.TryComplete(session, BuildDsReply(request, 3), 30_002, out _, out _), "character switch rejects old create");
        requests.Cancel(session);
        session.CharacterName = "Hero";
        Check(!requests.TryComplete(session, BuildDsReply(request, 3), 30_003, out _, out _), "disconnect cancellation rejects late reply");
        ItemSlot item = ItemSerialProtocol.BuildItem(drop, 5, request[39], items);
        Check(item.ItemIndex == 7191 && item.Level == 1 && item.Serial == 5
            && item.Word255 == uint.MaxValue && item.Byte259 == 255, "ordinary quest item record preserves native empty option sentinels");
        var ground = new MapGroundItems();
        Check(item.GetByte(225) == 1
            && ItemSerialProtocol.BuildItem(drop with { ItemIndex = 7233 }, 6, 0, items).GetByte(225) == 1,
            "native quest item families carry the public-loot exemption");
        item.SetByte(225, 0); // ordinary-item control for the private-loot wraparound test
        object identity = new();
        var cleared = new List<(int, ushort, object?)>();
        ground.OwnerRefClearer = (owner, kind, who) => cleared.Add((owner, kind, who));
        int slot = ground.TryInsert(item, 10, 10, 23000, uint.MaxValue - 100, 1, ownerIdentity: identity);
        ground.Tick(uint.MaxValue - 90);
        Check(!ground.CheckItemGive(slot, 10, 10, 23001, false, uint.MaxValue - 50), "loot remains private across clock wrap");
        Check(ground.CheckItemGive(slot, 10, 10, 23001, false, 450), "loot protection unlocks across clock wrap");
        ground.Tick(900);
        Check(cleared.Count == 1 && cleared[0].Item1 == 23000 && cleared[0].Item2 == 7191
            && ReferenceEquals(cleared[0].Item3, identity), "expiration carries original owner identity to the host");
        ground.Tick(901);
        Check(cleared.Count == 1, "expiration does not clear a reference twice");
        return checks;
    }

    /// <summary>Fixture from DS CItemSerialHandler.BuildFrame's published native offset map.</summary>
    internal static byte[] BuildDsReply(byte[] request, uint serial, bool blocked = false)
    {
        var reply = GameProtocol.BuildDevsFrame(7, 0, new byte[70]);
        request.AsSpan(10, 13).CopyTo(reply.AsSpan(10));
        request.AsSpan(24, 8).CopyTo(reply.AsSpan(24));
        if (blocked) { request.AsSpan(36, 2).CopyTo(reply.AsSpan(40)); reply[78] = 1; return reply; }
        request.AsSpan(32, 4).CopyTo(reply.AsSpan(32));
        BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(36), serial);
        request.AsSpan(36, 19).CopyTo(reply.AsSpan(40));
        request.AsSpan(56, 11).CopyTo(reply.AsSpan(60));
        request.AsSpan(68, 6).CopyTo(reply.AsSpan(72));
        return reply;
    }
}
