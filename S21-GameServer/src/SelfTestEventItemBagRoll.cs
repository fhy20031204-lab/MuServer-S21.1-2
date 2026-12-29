using System.Net.Sockets;
using System.Xml.Linq;

namespace MuServer.GameServer;

internal static class SelfTestEventItemBagRoll
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        { checks++; if (!value) { throw new InvalidOperationException("eventbag-roll: " + message); } }
        ItemTable items = ItemTable.Parse("""
            <ItemList><Section Index="0">
            <Item Index="0" ItemGroup="1" Width="1" Height="1" Durability="40" />
            <Item Index="1" ItemGroup="1" Width="1" Height="1" Durability="40" />
            <Item Index="2" ItemGroup="14" Width="1" Height="1" />
            <Item Index="3" ItemGroup="25" Width="1" Height="1" />
            <Item Index="4" ItemGroup="29" Width="1" Height="1" />
            <Item Index="5" ItemGroup="1" ItemOverlap="20" Width="1" Height="1" />
            </Section></ItemList>
            """);
        static EventItemBagItem Item(int index = 0, int skill = 0, int luck = 0, int option = 0,
            int excellent = 0, int min = 0, int max = 0, int durability = 0, int set = 0, int socket = 0)
            => new(0, index, min, max, durability, skill, luck, option, excellent, set,
                0, socket, 0, 0, 0, 0, 0, index);
        static EventItemBag Bag(params EventItemBagItem[] entries) => new()
        { ItemDropRate = 100, ItemDropCount = 1, Items = entries };
        EventBagRollOutcome Roll(EventItemBagItem item, params int[] dice)
            => EventItemBagRoll.RollOne(Bag(item), new ScriptedBagRandom(dice), items);

        for (int r = 0; r < 100; r++)
        {
            Check(!EventItemBagRoll.RateGateHits(0, r), "zero drop rate");
            Check(EventItemBagRoll.RateGateHits(100, r), "100 percent always hits including zero");
            Check(EventItemBagRoll.RateGateHits(50, r) == (r < 50), "strict percent boundary");
        }
        Check(!EventItemBagRoll.RateGateHits(50, 250) && EventItemBagRoll.RateGateHits(50, 249), "modulo boundary");
        Check(EventItemBagRoll.RateGateHits(10000, 12345), "deployed rates above 100 saturate naturally");
        Check(Roll(Item(skill: 11), 0, 10).Item!.Skill == 1, "skill below threshold");
        Check(Roll(Item(skill: 11), 0, 11).Item!.Skill == 0, "skill at threshold");
        Check(Roll(Item(luck: 50), 0, 49).Item!.Luck == 1, "luck below threshold");
        Check(Roll(Item(luck: 50), 0, 50).Item!.Luck == 0, "luck at threshold");
        Check(Roll(Item(option: 50), 0, 50).Item!.Option == 0, "option gate miss");
        Check(Roll(Item(option: 100), 0, 99, 0).Item!.Option == 1, "option lower endpoint");
        Check(Roll(Item(option: 100), 0, 99, 3).Item!.Option == 4, "option upper endpoint uses live cap four");
        Check(Roll(Item(excellent: 2), 0, 0, 0, 1).Item!.Excellent == 3,
            "excellent COUNT selects distinct bits and retries duplicates");
        Check(Roll(Item(excellent: 10), 0, 0, 1, 2, 3, 4, 5).Item!.Excellent == 63, "excellent capped to six bits");
        Check(Roll(Item(excellent: 6), 0).Item!.Excellent == 1, "native 1001-attempt watchdog terminates repeated dice");
        for (int r = 0; r <= 4; r++)
        { Check(Roll(Item(min: 3, max: 7), 0, r).Item!.Level == 3 + r, "inclusive level interval"); }
        Check(Roll(Item(min: 7, max: 3), 0).Item!.Level == 7, "reversed interval keeps native minimum");
        Check(EventItemBagRoll.RollOne(Bag(Item(), Item(1)), new ScriptedBagRandom([3]), items).Item!.ItemIndex == 1,
            "uniform selection uses modulo and preserves source item");
        Check(Roll(Item(durability: 17), 0).Item!.Durability == 17, "explicit durability preserved");
        Check(Roll(Item(min: 16), 0).Status == EventBagRollStatus.Unrepresentable, "reject unencodable level");
        Check(Roll(Item(index: 999), 0).Status == EventBagRollStatus.Unrepresentable, "reject unknown item before send");
        Check(Roll(Item(index: 2, excellent: 1), 0).Status == EventBagRollStatus.Unrepresentable, "mastery generator rejected");
        Check(Roll(Item(index: 3), 0).Status == EventBagRollStatus.Unrepresentable, "pentagram socket generator rejected");
        Check(Roll(Item(index: 4), 0).Status == EventBagRollStatus.Unrepresentable, "duration encoding rejected");
        Check(Roll(Item(index: 5, durability: 20), 0).Status == EventBagRollStatus.Unrepresentable, "stack bundle mapping rejected");
        Check(Roll(Item(set: 1), 0).Status == EventBagRollStatus.Unrepresentable, "set generator rejected");
        Check(Roll(Item(socket: 3), 0).Status == EventBagRollStatus.Unrepresentable, "socket generator rejected");
        Check(!EventItemBagRoll.SupportsClassic(new() { SetItemDropRate = 1 }, out _), "set rate branch rejected");
        Check(!EventItemBagRoll.SupportsClassic(new() { ItemDropCount = 65 }, out _), "batch rounds bounded");
        EventItemBag ex = EventItemBagXmlLoader.Parse(XDocument.Parse("<ItemBag><BagConfigEx><Config Index='0'/></BagConfigEx></ItemBag>"), null, out _)!;
        Check(ex.HasExtendedConfiguration && !EventItemBagRoll.SupportsClassic(ex, out _), "Ex schema recognized even without classic config");
        Check(EventItemBagRoll.RollOne(ex, new ScriptedBagRandom([]), items).Status == EventBagRollStatus.Unrepresentable, "Ex cannot become an empty successful classic bag");

        using var session = new ClientSession(23000, new TcpClient())
        { AccountId = "bagacc", CharacterName = "Hero", Attributes = new CharacterAttributes() };
        var drop = new ItemSerialProtocol.Drop(0, 1, 1, 1, 4, 3, 0, 10, 10, session.Id, 15, 17);
        var serials = new ItemSerialRequests();
        Check(serials.TryBeginBatch(session, [drop, drop, drop], items, 100, out var first) && first is not null, "batch starts first request");
        Check(first!.Request[39] == 17 && first.Request[42] == 4 && first.Request[43] == 3 && first.Request[74] == 15,
            "bag-specific durability/options/drop type reach the wire");
        Check(!serials.TryBeginNext(session, 101, out _), "single-flight maintained");
        Check(!serials.TryBegin(session, drop, items, 101, out _), "ordinary create cannot interleave");
        byte[] reply = SelfTestItemSerial.BuildDsReply(first.Request, 50);
        byte[] corrupt = reply.ToArray(); corrupt[24]++;
        Check(!serials.TryComplete(session, corrupt, 102, out _, out _), "wrong token cannot release batch");
        Check(serials.TryComplete(session, reply, 103, out _, out uint id) && id == 50, "first reply accepted");
        Check(serials.TryBeginNext(session, 104, out var second) && second!.Started == 104, "second timeout begins on send");
        Check(!serials.TryComplete(session, reply, 105, out _, out _), "replayed first serial cannot satisfy identical second item");
        Check(serials.TryComplete(session, SelfTestItemSerial.BuildDsReply(second!.Request, 51), 106, out _, out _), "second serial accepted");
        Check(serials.TryBeginNext(session, 107, out var third), "third item preserved");
        Check(serials.TryComplete(session, SelfTestItemSerial.BuildDsReply(third!.Request, 52), 108, out _, out _), "third reply accepted");
        Check(!serials.TryBeginNext(session, 109, out _), "queue drains exactly once");
        Check(serials.TryBeginBatch(session, [drop, drop], items, 110, out var timed), "new batch accepted");
        serials.Expire(110 + ItemSerialRequests.TimeoutMs);
        Check(!serials.TryBeginNext(session, 40_000, out _) && !serials.TryComplete(session,
            SelfTestItemSerial.BuildDsReply(timed!.Request, 53), 40_000, out _, out _), "timeout discards queued rewards and late reply");
        Check(!serials.TryBeginBatch(session, [drop], items, 40_001, out _), "timeout fences connection without retry");
        var switched = new ItemSerialRequests();
        var blocked = new ItemSerialRequests();
        Check(blocked.TryBeginBatch(session, [drop, drop], items, 1, out var rejected), "blocked batch fixture");
        Check(blocked.TryComplete(session, SelfTestItemSerial.BuildDsReply(rejected!.Request, 0, blocked: true),
            2, out _, out uint blockedSerial) && blockedSerial == 0, "DS failure completes without item");
        Check(!blocked.TryBeginNext(session, 3, out _) && !blocked.TryBeginBatch(session, [drop], items, 4, out _),
            "non-unique failure reply cancels and fences batch rather than advancing");
        Check(switched.TryBeginBatch(session, [drop, drop], items, 1, out var old), "character identity fixture");
        session.Attributes = new CharacterAttributes();
        Check(!switched.TryComplete(session, SelfTestItemSerial.BuildDsReply(old!.Request, 55), 2, out _, out _),
            "same-name character replacement cannot receive queued rewards");
        switched.Cancel(session);
        Check(!switched.TryBeginNext(session, 3, out _), "disconnect clears batch");
        var bounded = new ItemSerialRequests();
        Check(!bounded.TryBeginBatch(session, Enumerable.Repeat(drop, 65).ToArray(), items, 1, out _), "oversized batch rejected atomically");
        Check(bounded.TryBeginBatch(session, Enumerable.Repeat(drop, 64).ToArray(), items, 1, out var full), "exact capacity accepted");
        Check(!bounded.TryBeginBatch(session, [drop], items, 1, out _), "appending beyond capacity rejected");
        Check(bounded.TryComplete(session, SelfTestItemSerial.BuildDsReply(full!.Request, 60), 2, out _, out _)
            && bounded.TryBeginNext(session, 3, out _), "capacity rejection preserves admitted batch");

        // ★ G-47: exclusive admission (decomposition) must be all-or-none and never queue behind a
        // pre-existing request — the caller has already validated the item before committing state.
        var exclusive = new ItemSerialRequests();
        Check(exclusive.TryBeginExclusiveBatch(session, [drop, drop], items, 200, out var exFirst)
              && exFirst is not null && exclusive.HasOutstanding(session),
            "exclusive batch admits all and starts the first request");
        Check(!exclusive.TryBeginExclusiveBatch(session, [drop], items, 201, out _),
            "exclusive batch rejects while pending/queued instead of appending");
        Check(exclusive.TryComplete(session, SelfTestItemSerial.BuildDsReply(exFirst!.Request, 70),
                  202, out _, out _), "exclusive batch first reply accepted");
        Check(exclusive.TryBeginNext(session, 203, out var exSecond) && exSecond is not null,
            "exclusive batch advances through its queue");
        Check(exclusive.TryComplete(session, SelfTestItemSerial.BuildDsReply(exSecond!.Request, 71),
                  204, out _, out _) && !exclusive.HasOutstanding(session),
            "exclusive batch drains back to idle");
        var exclusiveFenced = new ItemSerialRequests();
        Check(exclusiveFenced.TryBeginExclusiveBatch(session, [drop], items, 1, out _),
            "fresh exclusive admission accepted");
        exclusiveFenced.Expire(1 + ItemSerialRequests.TimeoutMs);
        Check(!exclusiveFenced.TryBeginExclusiveBatch(session, [drop], items, 2 + ItemSerialRequests.TimeoutMs, out _)
              && exclusiveFenced.HasOutstanding(session),
            "timeout fences exclusive admission until relog");
        return checks;
    }
}
