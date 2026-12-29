using System.Net;
using System.Net.Sockets;

namespace MuServer.ConnectServer;

internal static partial class SelfTest
{
    /// <summary>Standalone deterministic check for the expired reject-window
    /// cleanup hook. The main self-test registration remains unchanged.</summary>
    internal static bool RejectLogExpiryRegression()
    {
        bool pass;
        using (HostHarness harness = HostHarness.Start("reject-log-expiry", autoBan: false, runLoops: true))
        {
            harness.Host.AntiDdos.NoteViolation(IPAddress.Loopback, AntiDdosGuard.HardBanType, "self-test", 1);
            using TcpClient rejected = ConnectWithRetry(harness.Options.ConnectServerPortTcp);
            pass = ExpectClose(rejected.Client, "hard-banned client rejected for log-window fixture");
            pass &= harness.WaitFor(() => harness.Host.RejectLogEntryCount == 1);

            harness.Host.PruneRejectedLogs(long.MaxValue);
            pass &= harness.Host.RejectLogEntryCount == 0;
        }

        Report("LOG-01 expired reject aggregation entries are pruned", pass);
        return pass;
    }
}
