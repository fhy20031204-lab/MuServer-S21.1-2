using System.Net.Sockets;

namespace MuServer.GameServer;

internal static class SelfTestWorldObjects
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition) { throw new InvalidOperationException("world-objects: " + message); }
        }
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs-world-objects"));
        var listener = new ClientListener(new GameServerConfig(), log, new HeadCensus());
        try
        {
            long now = 100;
            var table = new GameObjectTable(listener, () => now);
            Check(table.TryCreateNonPlayer(GameObject.ObjectTypeUser) is null, "reject player type");
            GameObject monster = table.TryCreateNonPlayer(GameObject.ObjectTypeMonster)!;
            Check(monster is { Index: 0, Session: null }, "independent monster in slot zero");
            Check(table.GetUser(0) is null, "allocation state is not published");
            Check(monster.TrySet("Class", 22) && monster.TrySet("Map", 3)
                && monster.TrySet("X", 120) && monster.TrySet("Y", 121)
                && monster.TrySet("Life", 1000.5f), "initialize without a socket");
            Check(table.ActivateNonPlayer(monster) && ReferenceEquals(table.GetUser(0), monster)
                && ReferenceEquals(table.GetUser(0), table.GetUser(0)), "publish and stable identity");
            Check(monster.TryGet("Life", out object? life) && life is float hp && hp == 1000.5f,
                "non-player HP preserves float precision");
            Check(monster.TryGet("Type", out object? type) && Convert.ToInt32(type) == 2,
                "monster type is independent of player session");
            Check(monster.GetMountIndex() == -1, "non-player inventory remains absent");
            GameObject npc = table.TryCreateNonPlayer(GameObject.ObjectTypeNpc)!;
            Check(npc is { Index: 1, Session: null } && table.ActivateNonPlayer(npc), "NPC object supported");
            Check(listener.AllocateSessionSlotForTest() == 23000, "player allocator starts in native user range");
            Check(!listener.TryReserveNonPlayerSlot(23000), "pending player slot cannot be claimed twice");
            GameObject next = table.TryCreateNonPlayer(GameObject.ObjectTypeMonster)!;
            Check(next.Index == 2, "monster allocation stays in monster range");
            using var player = new ClientSession(23000, new TcpClient()) { State = SessionState.InGame };
            Check(listener.InjectSessionForTest(23000, player), "publish reserved player");
            GameObject playerObject = table.GetUser(23000)!;
            Check(playerObject.TrySet("Money", 123L) && player.Money == 123,
                "player fields still share session storage");
            Check(table.NonPlayerSnapshot().Count == 2, "snapshot excludes uninitialized objects");
            Check(table.ReleaseNonPlayer(monster) && !monster.IsAlive && table.GetUser(0) is null,
                "release invalidates both lookup and held reference");
            Check(!table.ReleaseNonPlayer(monster) && !table.ActivateNonPlayer(monster),
                "late cleanup and activation are rejected");

            // Fill ownership reservations rather than constructing 20,000 heavyweight objects.
            for (int index = 3; index < GameObjectTable.NonPlayerSlotCount; index++)
            {
                if (!listener.TryReserveNonPlayerSlot(index))
                {
                    throw new InvalidOperationException("world-objects: failed to reserve fixture slot");
                }
            }
            now += GameObjectTable.NonPlayerReuseDelayMs;
            Check(table.TryCreateNonPlayer(GameObject.ObjectTypeMonster) is null,
                "reuse at exactly 10,000ms is rejected (strict greater-than)");
            now++;
            GameObject replacement = table.TryCreateNonPlayer(GameObject.ObjectTypeMonster)!;
            Check(replacement is { Index: 0 } && !ReferenceEquals(replacement, monster),
                "reuse after 10,000ms creates fresh identity");
            Check(!table.ReleaseNonPlayer(monster) && table.ActivateNonPlayer(replacement)
                && ReferenceEquals(table.GetUser(0), replacement), "old reference cannot remove replacement");
            Check(table.GetUser(-1) is null && table.GetUser(GameObjectTable.MaxIndex + 1) is null,
                "unified table keeps bounds checks");
            return checks;
        }
        finally
        {
            listener.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }
}
