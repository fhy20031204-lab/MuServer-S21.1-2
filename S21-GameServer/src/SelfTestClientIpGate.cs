namespace MuServer.GameServer;

/// <summary>Native IP connection-control boundaries, not the DS/JS allow-list parser.</summary>
internal static class SelfTestClientIpGate
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition) throw new InvalidOperationException("IP control: " + message);
        }
        uint now = 0;
        var gate = new ClientIpControl(() => now);
        Check(gate.TryAccept("a") && gate.TryAccept("a") && gate.TryAccept("a")
            && !gate.TryAccept("a"), "unknown IP admits exactly three attempts");
        Check(gate.TryAccept("b"), "IP counters are independent");

        var deadline = new ClientIpControl(() => now);
        Check(deadline.TryAccept("a"), "deadline fixture");
        now = 14999;
        Check(deadline.TryAccept("a"), "14999ms still admits a second attempt");
        now = 15000;
        Check(!deadline.TryAccept("a"), "15000ms rejects, with no sliding reset from the second attempt");
        now = 60000;
        Check(!deadline.TryAccept("a"), "sweep comparison is strictly >60000ms");
        now = 60001;
        Check(deadline.TryAccept("a"), "next sweep expires old unknown state");

        now = 0;
        var verified = new ClientIpControl(() => now);
        verified.Verify("a");
        now = 15000;
        for (int i = 0; i < 8; i++) Check(verified.TryAccept("a"), "verified IP bypasses unknown limit/deadline");
        verified.Revoke("a");
        Check(!verified.TryAccept("a"), "revocation preserves count and removes verified bypass");
        verified.Verify("a");
        Check(verified.TryAccept("a"), "JS verification restores bypass");

        now = 30001;
        var boundary = new ClientIpControl(() => now);
        boundary.TryAccept("a");
        now = 60001;
        Check(!boundary.TryAccept("a"), "age exactly30000 survives sweep and stays blocked");
        now = 30000;
        var older = new ClientIpControl(() => now);
        older.TryAccept("a");
        now = 60001;
        Check(older.TryAccept("a"), "age30001 expires on sweep");

        now = 0;
        var lifetime = new ClientIpControl(() => now);
        lifetime.Verify("known");
        now = 0x6DDD00;
        lifetime.TryAccept("probe");
        Check(lifetime.Count == 2, "verified age exactly2h survives");
        now += 60001;
        lifetime.TryAccept("known");
        Check(lifetime.Count == 1 && lifetime.TryAccept("known") && lifetime.TryAccept("known")
            && !lifetime.TryAccept("known"), "verified state older than2h is swept and recreated as unknown");

        now = uint.MaxValue - 5000;
        uint start = now;
        var wrap = new ClientIpControl(() => now);
        wrap.TryAccept("a");
        now = unchecked(start + 14999);
        Check(wrap.TryAccept("a"), "DWORD wrap preserves14999ms admission");
        now = unchecked(start + 15000);
        Check(!wrap.TryAccept("a"), "DWORD wrap preserves15000ms rejection");

        var parallel = new ClientIpControl(() => 0);
        int admitted = 0;
        Parallel.For(0, 64, _ => { if (parallel.TryAccept("same")) Interlocked.Increment(ref admitted); });
        Check(admitted == 3, "parallel accepts cannot exceed the native count");

        string config = Path.GetTempFileName();
        try
        {
            File.WriteAllText(config, "[GameServerInfo]\nUseControlIP=2\n");
            Check(!GameServerConfig.Load(config).UseControlIp, "only literal integer1 enables native fnCondition");
            File.WriteAllText(config, "[GameServerInfo]\nUseControlIP=1\n");
            Check(GameServerConfig.Load(config).UseControlIp, "integer1 enables connection control without any list file");
        }
        finally { File.Delete(config); }
        return checks;
    }
}
