namespace MuServer.JoinServer;

/// <summary>
/// JS29-AUD-01（缺口 2026-10-29 复审核验）回归：HWID 名额的原子预占。
/// <para>
/// 缺陷形态：restore 的容量门（<c>HasRoomFor</c>）与尾部登记（ADD）之间隔着多次
/// await，两个不同账号争同一 HWID 时都能过门、都能登记（限额 1、计数 2）。
/// 修复形态：<see cref="AllowConnectionManager.TryReserveSlot"/> 把「限额读数 +
/// 占位自增」放进同一临界区，<see cref="AllowConnectionManager.AddReserved"/> 在
/// 与 ADD 相同的临界区内把占位转正，拒绝/异常路径经
/// <see cref="AllowConnectionManager.ReleaseSlot"/> 释放；FreeServer 目标与
/// 例外名单 HWID 永不占位、永不改判（原生语义保留）。
/// </para>
/// <para>
/// 宿主级（真 TCP + 屏障仓库）的端到端回归见
/// <c>docs/evidence/join-audit-20261029</c> 的探针（已改为防回归断言模式）；
/// 本套件钉住管理器原语本身的并发不变量。
/// </para>
/// </summary>
internal static class AllowConnectionConcurrencySelfTest
{
    public static void Run()
    {
        string absent = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Assert(new AllowConnectionManager(1, absent, null).MaxHardwareConnections == 1,
            "a missing list keeps the constructor's default limit");

        VerifyAtomicReservation(absent);
        VerifySemanticsPreserved(absent);

        Console.WriteLine(
            "ALLOW-CONNECTION CONCURRENCY SELF-TEST PASSED: TryReserveSlot keeps the HWID quota atomic " +
            "under contention, a refused/unwound restore releases its pending slot, AddReserved converts " +
            "the pending slot into exactly one native registration, and FreeServer/exception-list " +
            "semantics are unchanged (JS29-AUD-01).");
        Console.WriteLine($"ALLOW-CONNECTION CONCURRENCY ASSERTIONS: {_passed} passed");
    }

    private static void VerifyAtomicReservation(string absent)
    {
        var reserved = new AllowConnectionManager(1, absent, null);
        Assert(reserved.TryReserveSlot("HW-RES", 20, out string? firstRefusal),
            "the first reservation takes the single slot");
        Assert(firstRefusal is null, "an accepted reservation reports no refusal");
        Assert(!reserved.TryReserveSlot("HW-RES", 20, out string? blocked),
            "a second restore for the same HWID is refused while the first is in flight");
        Assert(blocked!.Contains("is at its connection limit (1/1)", StringComparison.Ordinal),
            "the refusal names the HWID quota that closed the gate");
        Assert(reserved.PendingSlotCount("HW-RES") == 1 && reserved.CountForLimit("HW-RES") == 0,
            "a reservation is visible to the gates but is not a native row yet");
        Assert(reserved.RegisteredAccounts("HW-RES") == 0,
            "a pending reservation registers no account row");

        // Refused/unwound restore: the slot goes back before the tail ADD ran.
        reserved.ReleaseSlot("HW-RES");
        Assert(reserved.PendingSlotCount("HW-RES") == 0, "a released restore leaves no pending slot");
        Assert(reserved.TryReserveSlot("HW-RES", 20, out _),
            "a released slot is claimable by the next restore");

        // Accepted restore: the tail ADD consumes the pending slot in the same
        // critical section, so the quota never double-counts.
        Assert(reserved.AddReserved("HW-RES", "one", 20)!.Contains("[ADD][+]", StringComparison.Ordinal),
            "the accepted restore's tail ADD registers through the reservation hand-over");
        Assert(reserved.PendingSlotCount("HW-RES") == 0 && reserved.CountForLimit("HW-RES") == 1 &&
               reserved.RegisteredAccounts("HW-RES") == 1,
            "AddReserved converts the pending slot into exactly one live registration");
        Assert(!reserved.TryReserveSlot("HW-RES", 20, out string? exhausted),
            "after the ADD consumed the slot the quota is genuinely exhausted");
        Assert(exhausted!.Contains("(1/1)", StringComparison.Ordinal),
            "an exhausted quota reports the live registration, not a phantom pending slot");

        // The audited interleaving: 64 concurrent restores for one one-slot quota.
        var race = new AllowConnectionManager(1, absent, null);
        int winners = 0;
        Parallel.For(0, 64, index =>
        {
            if (race.TryReserveSlot("HW-RACE", 20, out _))
            {
                Interlocked.Increment(ref winners);
            }
        });

        Assert(winners == 1 && race.PendingSlotCount("HW-RACE") == 1 && race.CountForLimit("HW-RACE") == 0,
            "one critical section over gate+pending keeps exactly one winner of a one-slot quota");
    }

    private static void VerifySemanticsPreserved(string absent)
    {
        // FreeServer target (section 1 type 1): never gated, never reserves, and
        // the tail ADD stays silent exactly like native sub_140005070.
        string serverTypes = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        File.WriteAllText(serverTypes, "0\n1\nend\n1\n20 1\nend\n");
        var free = new AllowConnectionManager(0, serverTypes, null);
        Assert(free.ServerType(20) == 1, "the list marks server 20 as FreeServer");
        Assert(free.TryReserveSlot("HW-FREE", 20, out _),
            "a FreeServer target is never gated (limit 0)");
        Assert(free.PendingSlotCount("HW-FREE") == 0, "a FreeServer target takes no pending slot");
        Assert(free.AddReserved("HW-FREE", "one", 20) is null,
            "the FreeServer ADD stays silent, exactly like native");

        // Exception-list HWID: the native gate reads zero for it, so no reservation
        // is ever taken — while the tail ADD still registers the row.
        string exceptions = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        File.WriteAllText(exceptions, "0\n\"HW-EXEMPT\"\nend\n");
        var exempt = new AllowConnectionManager(0, absent, HardwareIdExceptionList.Load(exceptions));
        Assert(exempt.IsHardwareExempt("HW-EXEMPT"), "the exception list holds the HWID");
        Assert(exempt.TryReserveSlot("HW-EXEMPT", 20, out _) && exempt.PendingSlotCount("HW-EXEMPT") == 0,
            "an exception-list HWID never reserves (its gate reads zero)");
        Assert(exempt.AddReserved("HW-EXEMPT", "one", 20) is not null,
            "the tail ADD still registers an exempt HWID, exactly like native");

        // Short HWIDs: the native ADD silently no-ops on them, so there is no
        // quota a reservation could hold — none is taken, and the tail ADD stays
        // silent exactly like native.
        var shortHwid = new AllowConnectionManager(1, absent, null);
        Assert(shortHwid.TryReserveSlot("abc", 20, out _) && shortHwid.PendingSlotCount("abc") == 0 &&
               shortHwid.AddReserved("abc", "one", 20) is null,
            "a short HWID takes no reservation and the silent ADD still no-ops");
    }

    private static int _passed;

    private static void Assert(bool condition, string label)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"AllowConnection concurrency regression failed: {label}");
        }

        _passed++;
    }
}
