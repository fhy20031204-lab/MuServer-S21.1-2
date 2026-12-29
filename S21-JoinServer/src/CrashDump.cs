using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MuServer.JoinServer;

/// <summary>
/// F-1 (缺口总账 2026-10-26 §四): the native JoinServer writes a crash minidump —
/// the unpacked image carries <c>MiniDumpWriteDump</c>×2, <c>dbghelp.dll</c>×2 and
/// <c>SetUnhandledExceptionFilter</c>×1, and the rewrite had zero hits in <c>src/</c>,
/// so a crash scene was unrecoverable. Ported from the S21-ChatServer lane
/// (<c>S21-ChatServer/src/CrashDump.cs</c>, CHAT2-F-10 / K3-22): the dump type
/// mirrors S21 JoinServer <c>FUN_140016a70</c> (recovered.c:16734)'s
/// <c>MiniDumpScanMemory | MiniDumpWithIndirectlyReferencedMemory</c>
/// (0x10 | 0x40 = 0x50), and the filter returns EXCEPTION_EXECUTE_HANDLER only once a
/// dump exists, so a failed write keeps searching instead of eating the crash.
/// <para>
/// Headless note (F-6): the native pairs the dump with its GUI crash dialog; here
/// the dump file under <c>runtime\dumps\</c> IS the operator-facing artifact.
/// </para>
/// </summary>
internal static class CrashDump
{
    /// <summary>JoinServer FUN_140016a70's dump type: MiniDumpScanMemory (0x10) | MiniDumpWithIndirectlyReferencedMemory (0x40).</summary>
    internal const uint NativeDumpType = 0x10 | 0x40;

    // Win32: EXCEPTION_EXECUTE_HANDLER = 1 (stop searching - the dump exists),
    // EXCEPTION_CONTINUE_SEARCH = 0 (keep searching - the write failed). Swapping
    // them makes a SUCCESSFUL write keep searching (double-dump path) and a FAILED
    // write terminate the search — the exact bug ChatServer fixed (report #29).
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

        lock (Sync)
        {
            try
            {
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, $"JoinServer-{DateTime.UtcNow:yyyyMMdd-HHmmss-fffffff}-{Environment.ProcessId}.dmp");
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
                    return MiniDumpWriteDump(process.Handle, (uint)process.Id, output.SafeFileHandle,
                        NativeDumpType, exceptionInfo, IntPtr.Zero, IntPtr.Zero) ? path : null;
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
                return null;
            }
        }
    }

    private static readonly object Sync = new();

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
