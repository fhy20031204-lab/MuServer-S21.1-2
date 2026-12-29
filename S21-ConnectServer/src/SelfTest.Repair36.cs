using System.Net;
using System.Net.Sockets;

namespace MuServer.ConnectServer;

internal static partial class SelfTest
{
    /// <summary>Diag helper: last <paramref name="chars"/> of a log blob with
    /// newlines flattened, so a captured-console stash stays one line.</summary>
    private static string Tail(string text, int chars) =>
        text.Length <= chars ? text.Replace("\n", " | ") : "…" + text[^chars..].Replace("\n", " | ");

    /// <summary>36 号（E-13）回归：LauncherWEBZEN_enabledFristConnection ->
    /// dword_14062B994 -> sub_140001B10 的 0x05 自动 Allow 路径。</summary>
    internal static bool Repair36Regression()
    {
        bool ok = E13GuardWriteSemantics();
        ok &= E13EndToEndGate();
        return ok;
    }

    /// <summary>Guard 层：native find-only 写账语义 —— 无记录 = 静默 no-op
    ///（0x05 路径从不建账），有记录则无条件写 2（0/1/4 都会被改写，与
    /// sub_140001B10 的 `*(undefined4 *)(node + 0x10) = 2` 一致）。</summary>
    private static bool E13GuardWriteSemantics()
    {
        string root = Path.Combine(Path.GetTempPath(), "cs_e13_guard_" + Guid.NewGuid().ToString("N"));
        try
        {
            using var log = new ServerLog(root);
            AntiDdosGuard guard = AntiDdosGuard.Load(Path.Combine(root, "missing-bans.txt"), log,
                verbose: false, autoBan: false);

            IPAddress unknown = IPAddress.Parse("198.51.100.60");
            guard.AllowHardwareId(unknown);
            bool absentStaysAbsent = guard.PeekEnabledType(unknown) == -1;

            IPAddress fresh = IPAddress.Parse("198.51.100.61");
            guard.Admit(fresh, out _);
            guard.AllowHardwareId(fresh);
            bool freshMarked = guard.PeekEnabledType(fresh) == AntiDdosGuard.AllowedType;

            IPAddress banned = IPAddress.Parse("198.51.100.62");
            guard.NoteViolation(banned, AntiDdosGuard.HardBanType, "self-test", 1);
            guard.AllowHardwareId(banned);
            bool hardOverwritten = guard.PeekEnabledType(banned) == AntiDdosGuard.AllowedType;

            IPAddress registered = IPAddress.Parse("198.51.100.63");
            guard.Admit(registered, out _);
            guard.RegisterHardwareId(registered, "hwid-e13");
            guard.AllowHardwareId(registered);
            bool registeredOverwritten = guard.PeekEnabledType(registered) == AntiDdosGuard.AllowedType;

            bool pass = absentStaysAbsent && freshMarked && hardOverwritten && registeredOverwritten;
            Report("E-13 AllowHardwareId (sub_140001B10): absent no-op, type 0/1/4 -> 2 unconditional", pass);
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

    /// <summary>会话层端到端：开关关（缺省，= 原版发行缺省）0x05 不动账；开关开
    /// 时 raw[1]==6 形状标记（Version 未配置也标记 —— 原生序：标记先于版本比较），
    /// raw[1]!=6 形状永不标记。每步带观测值报告，失败可直接定位。</summary>
    private static bool E13EndToEndGate()
    {
        bool pass = true;

        int offType;
        string offDiag;
        using (var off = HostHarness.Start("e13-off", autoBan: false, runLoops: true))
        using (TcpClient client = ConnectWithRetry(off.Options.ConnectServerPortTcp))
        {
            // The listener is dual-stack: the client endpoint arrives as
            // ::ffff:127.0.0.1 while the server keys records under the mapped
            // IPv4 form (the session log prints 127.0.0.1) - normalize here.
            IPAddress address = ((IPEndPoint)client.Client.LocalEndPoint!).Address;
            if (address.IsIPv4MappedToIPv6)
            {
                address = address.MapToIPv4();
            }

            int immediateType = off.Host.AntiDdos.PeekEnabledType(address);
            int ipCount = off.Host.GetIpCount(address);
            client.Client.Send([0xC1, 0x06, 0x05, 0x64, 0x02, 0x03]);
            Thread.Sleep(400);
            offType = off.Host.AntiDdos.PeekEnabledType(address);
            // The harness captures Console inside this block, so the log tails
            // must be stashed here and reported after Dispose restores stdout.
            offDiag = $"addr={address} immediate={immediateType} ipCount={ipCount} after={offType} " +
                      $"main=[{Tail(MainLog(off), 300)}] packet=[{Tail(PacketLog(off), 300)}]";
        }
        bool offOk = offType == 0;
        Report($"E-13 off diag: {offDiag}", offOk);
        Report($"E-13 gate off: type after 0x05 = {offType} (want 0 = native default)", offOk);
        pass &= offOk;

        int onShortType;
        int onValidType;
        using (var on = HostHarness.Start("e13-on", autoBan: false, runLoops: true, launcherWebzen: true))
        using (TcpClient client = ConnectWithRetry(on.Options.ConnectServerPortTcp))
        {
            IPAddress address = ((IPEndPoint)client.Client.LocalEndPoint!).Address;
            if (address.IsIPv4MappedToIPv6)
            {
                address = address.MapToIPv4();
            }

            // A C1 0x05 declaring size 4 is a raw[1] != 6 shape: the native
            // never reaches sub_140001B10 for it.
            client.Client.Send([0xC1, 0x04, 0x05, 0x64]);
            Thread.Sleep(400);
            onShortType = on.Host.AntiDdos.PeekEnabledType(address);

            // Well-formed shape (raw[1] == 6). The harness has no Version key,
            // so the version compare itself returns early - the marking must
            // still have happened (native order: mark, then compare).
            client.Client.Send([0xC1, 0x06, 0x05, 0x64, 0x02, 0x03]);
            on.WaitFor(() => on.Host.AntiDdos.PeekEnabledType(address) == AntiDdosGuard.AllowedType, 4000);
            onValidType = on.Host.AntiDdos.PeekEnabledType(address);
        }

        bool shortOk = onShortType == 0;
        Report($"E-13 gate on: type after raw[1]!=6 shape = {onShortType} (want 0)", shortOk);
        pass &= shortOk;
        bool validOk = onValidType == AntiDdosGuard.AllowedType;
        Report($"E-13 gate on: type after raw[1]==6 shape = {onValidType} " +
               $"(want {AntiDdosGuard.AllowedType}; -1 = record absent)", validOk);
        pass &= validOk;
        return pass;
    }
}
