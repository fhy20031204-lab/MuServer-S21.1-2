using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    /// <summary>
    /// Exercises the production 0x7E 05 handler with a real session and TCP reply stream.
    /// The insufficient-points request must leave the complete existing slot and point pool unchanged.
    /// </summary>
    internal static async Task RunPassiveLevelUpHandlerTestAsync()
    {
        GameObjectMasterSkillTable.Clear();
        GameObjectEnhanceSkillPassiveTable.Clear();

        var segment0 = new GameObjectEnhanceSkillPassiveTable.FormulaSegment(0, 40, -1, new float[40]);
        var segment1 = new GameObjectEnhanceSkillPassiveTable.FormulaSegment(0, 40, -1, new float[40]);
        GameObjectEnhanceSkillPassiveTable.Load(new[]
        {
            new GameObjectEnhanceSkillPassiveTable.Definition(
                classIndex: 0,
                group: 1,
                index: 0,
                skillIndex: 1075,
                pointConditions: new[] { 0, 0, 0 },
                needPoints: new[] { 2, 2, 2 },
                maxPoints: new[] { 10, 10, 10 },
                segment0,
                segment1),
        });
        GameObjectMasterSkillTable.LoadSkillHeaders(new[] { (1075, 1075, 7) });

        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "MuServer-PassiveIntegration"));
        var config = new GameServerConfig { EnhancePassiveEnabled = true };
        var host = new GameServerHost(config, new GameOptions { UseTransportCipher = false }, log);
        var listener = new ClientListener(config, log, new HeadCensus(), useTransportCipher: false);
        host.AttachPassiveTestListener(listener);

        using var tcpListener = new TcpListener(IPAddress.Loopback, 0);
        tcpListener.Start();
        int port = ((IPEndPoint)tcpListener.LocalEndpoint).Port;
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port).ConfigureAwait(false);
        using TcpClient accepted = await tcpListener.AcceptTcpClientAsync().ConfigureAwait(false);
        var session = new ClientSession(23001, accepted)
        {
            State = SessionState.InGame,
            Type = SessionType.Player,
            SessionClass = 0,
            EnhancePassivePoints = 1,
            PassiveCooldownTick = unchecked((uint)Environment.TickCount - 1000u),
            UseTransportCipher = false,
        };
        if (!listener.InjectSessionForTest(session.Id, session))
        {
            throw new InvalidOperationException("passive integration: could not register session");
        }

        var priorSlot = new GameObjectEnhanceSkillSlot(
            SkillIndex: 1075,
            MatchIndex: 1075,
            Group: 1,
            Level: 2,
            DefinitionMarker: GameObjectEnhanceSkillSlot.DefinitionFree);
        session.PassiveSkillSlots[0] = priorSlot;
        byte[] request = { 0xC1, 0x07, 0x7E, 0x05, 1, 0, 4 };
        NetworkStream replyStream = client.GetStream();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        try
        {
            host.HandlePassiveLevelUp(session, request);
            byte[] rejected = await ReadExactAsync(replyStream, EnhanceSkillPassiveProtocol.ReplyLength, timeout.Token)
                .ConfigureAwait(false);
            if (rejected[4] != EnhanceSkillPassiveProtocol.ResultPointsInsufficient)
            {
                throw new InvalidOperationException($"passive integration: expected result 7, got {rejected[4]}");
            }

            if (session.PassiveSkillSlots[0] != priorSlot || session.EnhancePassivePoints != 1)
            {
                throw new InvalidOperationException("passive integration: insufficient request mutated slot or points");
            }

            session.EnhancePassivePoints = 2;
            session.PassiveCooldownTick = unchecked((uint)Environment.TickCount - 1000u);
            host.HandlePassiveLevelUp(session, request);
            byte[] succeeded = await ReadExactAsync(replyStream, EnhanceSkillPassiveProtocol.ReplyLength, timeout.Token)
                .ConfigureAwait(false);
            if (succeeded[4] != EnhanceSkillPassiveProtocol.ResultSuccess
                || session.PassiveSkillSlots[0].Level != 3
                || session.EnhancePassivePoints != 0)
            {
                throw new InvalidOperationException(
                    "passive integration: sufficient request must reply success, advance one level, and deduct two points");
            }
        }
        finally
        {
            await listener.DisposeAsync().ConfigureAwait(false);
            GameObjectMasterSkillTable.Clear();
            GameObjectEnhanceSkillPassiveTable.Clear();
        }
    }
}
