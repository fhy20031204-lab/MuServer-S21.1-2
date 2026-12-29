using System.Net;

namespace MuServer.ConnectServer;

internal static partial class SelfTest
{
    /// <summary>
    /// Standalone regression entry for the per-IP, first-HWID forwarding gate.
    /// The main self-test registration is intentionally kept separate.
    /// </summary>
    internal static bool HwidGateRegression()
    {
        string root = Path.Combine(Path.GetTempPath(), "cs_hwid_gate_" + Guid.NewGuid().ToString("N"));
        try
        {
            using var log = new ServerLog(root);
            AntiDdosGuard guard = AntiDdosGuard.Load(Path.Combine(root, "missing-bans.txt"), log,
                verbose: false, autoBan: false);

            IPAddress untracked = IPAddress.Parse("198.51.100.40");
            bool missingRecordRejected = !guard.RegisterHardwareId(untracked, "untracked-hwid");

            IPAddress concurrentAddress = IPAddress.Parse("198.51.100.41");
            bool admitted = guard.Admit(concurrentAddress, out _);
            int winners = 0;
            Parallel.For(0, 64, i =>
            {
                if (guard.RegisterHardwareId(concurrentAddress, $"hwid-{i}"))
                {
                    Interlocked.Increment(ref winners);
                }
            });
            bool oneWinner = admitted && winners == 1;

            IPAddress typedAddress = IPAddress.Parse("198.51.100.42");
            guard.NoteViolation(typedAddress, AntiDdosGuard.SoftBanType, "self-test", 1);
            bool typedRecordRejected = !guard.RegisterHardwareId(typedAddress, "banned-hwid");

            bool pass = missingRecordRejected && oneWinner && typedRecordRejected;
            Report("HWID-GATE one registration per IP, existing type-zero record only", pass);
            return pass;
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
