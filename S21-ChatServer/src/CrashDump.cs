using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MuServer.ChatServer;

internal static class CrashDump
{
    // 29 号崩溃兜底②③：AppDomain 钩子与原生 filter 各会调一次写盘，先成功的一方
    // 赢，后者直接返回 —— 双写就此消解；同时 UEF 回调里不再取托管锁（并发崩溃时
    // lock 可能阻塞而非返回，「崩溃→挂死」比「崩溃→退出」更难运维）。
    // 0 = 尚未成功落盘；1 = 已落盘（后续调用短路）。失败时归零允许重试。
    private static int _dumpWritten;

    /// <summary>
    /// sub_14000CCF0 calls MiniDumpWriteDump with MiniDumpScanMemory |
    /// MiniDumpWithIndirectlyReferencedMemory (0x10 | 0x40). The type is what makes the
    /// dump carry a memory-info list, so the recovered gap notes' 0x14/0x24 are wrong
    /// against the binary (CHAT2-F-10 / K3-22).
    /// </summary>
    internal const uint NativeDumpType = 0x10 | 0x40;

    // Win32: EXCEPTION_EXECUTE_HANDLER = 1 (stop searching - the dump exists),
    // EXCEPTION_CONTINUE_SEARCH = 0 (keep searching - the write failed). These were
    // swapped until 2026-10-25 (report #29), which made a SUCCESSFUL write keep
    // searching (falling through to the AppDomain hook - the double-dump path)
    // and a FAILED write terminate the search.
    private const int ExceptionContinueSearch = 0;
    private const int ExceptionExecuteHandler = 1;

    private static string _filterDirectory = string.Empty;
    private static UnhandledExceptionFilterCallback? _rootedFilter;

    /// <summary>
    /// Mirrors the native TopLevelExceptionFilter: it receives the real
    /// EXCEPTION_POINTERS, writes the dump and then stops further reporting.
    /// </summary>
    public static void InstallNativeFilter(string directory)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        _filterDirectory = directory;
        // The delegate must stay rooted: it is callable from the OS after this frame ends.
        _rootedFilter = OnNativeUnhandledException;
        SetUnhandledExceptionFilter(_rootedFilter);
    }

    private static int OnNativeUnhandledException(IntPtr exceptionPointers)
    {
        string? path = TryWrite(_filterDirectory, exceptionPointers);
        // Native returns EXCEPTION_EXECUTE_HANDLER only once a dump exists; a failed write
        // keeps searching so the platform reporter still gets a chance.
        return path is null ? ExceptionContinueSearch : ExceptionExecuteHandler;
    }

    /// <summary>Best effort; dump failures must not mask the original unhandled exception.</summary>
    public static string? TryWrite(string directory) => TryWrite(directory, IntPtr.Zero);

    internal static string? TryWrite(string directory, IntPtr exceptionPointers)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        if (Interlocked.CompareExchange(ref _dumpWritten, 1, 0) == 1)
        {
            return null;
        }

        try
        {
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, $"ChatServer-{DateTime.UtcNow:yyyyMMdd-HHmmss-fffffff}-{Environment.ProcessId}.dmp");
            using Process process = Process.GetCurrentProcess();
            using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            GCHandle pinned = default;
            IntPtr exceptionInfo = IntPtr.Zero;
            if (exceptionPointers != IntPtr.Zero)
            {
                var information = new MinidumpExceptionInformation
                {
                    ThreadId = GetCurrentThreadId(),
                    ExceptionPointers = exceptionPointers,
                    // Native passes 0 here: the pointers are already in this process.
                    ClientPointers = 0,
                };
                pinned = GCHandle.Alloc(information, GCHandleType.Pinned);
                exceptionInfo = pinned.AddrOfPinnedObject();
            }

            try
            {
                if (MiniDumpWriteDump(process.Handle, (uint)process.Id, output.SafeFileHandle,
                        NativeDumpType, exceptionInfo, IntPtr.Zero, IntPtr.Zero))
                {
                    return path;
                }
            }
            finally
            {
                if (pinned.IsAllocated)
                {
                    pinned.Free();
                }
            }
        }
        catch
        {
            // fall through to the retry release below.
        }

        // Failed write: release the latch so a later trigger (the other hook) can retry.
        Interlocked.Exchange(ref _dumpWritten, 0);
        return null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinidumpExceptionInformation
    {
        public uint ThreadId;
        public IntPtr ExceptionPointers;
        public int ClientPointers;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int UnhandledExceptionFilterCallback(IntPtr exceptionPointers);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr SetUnhandledExceptionFilter(UnhandledExceptionFilterCallback filter);

    [DllImport("Dbghelp.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MiniDumpWriteDump(IntPtr process, uint processId, SafeFileHandle file,
        uint type, IntPtr exception, IntPtr userStream, IntPtr callback);
}
