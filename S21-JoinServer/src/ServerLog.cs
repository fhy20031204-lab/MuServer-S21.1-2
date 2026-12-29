using System.Text;

namespace MuServer.JoinServer;

/// <summary>
/// Four-channel daily-rolling text logger (F-2, 缺口总账 2026-10-26 §四).
/// <para>
/// The native keeps THREE log channels — <c>LOG\</c>, <c>LOG_ACCOUNT\</c> and
/// <c>LOG_CONNECT\</c> (the two extra channel names are plaintext in the unpacked
/// image ×1 each, and the S20.2/3 runtime tree ships a populated
/// <c>LOG_ACCOUNT\2026-07-18.txt</c> with connected/disconnected lines) — while the
/// rewrite only ever opened <c>LOG\</c> and <c>PACKET_LOG\</c>. The mapping used
/// here:
/// </para>
/// <list type="bullet">
/// <item><see cref="Info"/>/<see cref="Warn"/> → <c>LOG\yyyy-MM-dd.txt</c> (server events).</item>
/// <item><see cref="Packet"/> → <c>PACKET_LOG\yyyy-MM-dd.txt</c> (wire dump, unchanged).</item>
/// <item><see cref="Account"/> → <c>LOG_ACCOUNT\yyyy-MM-dd.txt</c>: login results, account
/// connected/disconnected lines, sweep and deferred-disconnect outcomes — the class of
/// lines the S20.2/3 runtime LOG_ACCOUNT carries.</item>
/// <item><see cref="Connect"/> → <c>LOG_CONNECT\yyyy-MM-dd.txt</c>: accept/refuse,
/// AddServerConnection / DelServer, slot reclamation — connection-level events.</item>
/// </list>
/// <para>
/// Two hardenings carried over from the S21 gap report:
/// </para>
/// <list type="number">
/// <item><b>Daily rolling</b> (A 域 defect "日志不跨天滚动"): every write compares
/// <see cref="DateTime.Now"/>'s date with the open date and reopens the files when the
/// day flips.</item>
/// <item><b>Construction never throws</b> (A-26 ⚠): a read-only or full log directory
/// degrades to console-only logging and the reason is surfaced through
/// <see cref="OpenError"/> (the native disables a failed log slot and keeps running,
/// FUN_140016130 @ C:16303-16315 — minus its "stay silent forever" defect).</item>
/// </list>
/// </summary>
internal sealed class ServerLog : IDisposable
{
    private readonly object _sync = new();
    private readonly string _baseDirectory;
    private StreamWriter? _main;
    private StreamWriter? _packets;
    private StreamWriter? _accounts;
    private StreamWriter? _connect;
    private DateOnly _date;

    public ServerLog(string baseDirectory)
    {
        _baseDirectory = baseDirectory;
        _date = DateOnly.FromDateTime(DateTime.Now);
        try
        {
            OpenFiles(_date);
            OpenError = null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // Console-only fallback: startup must not die because LOG\ is read-only.
            DisposeSinks();
            OpenError = $"日志目录不可用: {baseDirectory} -- {exception.GetType().Name}: {exception.Message}";
        }
    }

    /// <summary>
    /// Why the log files could not be opened (<c>null</c> when they could).
    /// Console output still happens on every <see cref="Info"/>/<see cref="Warn"/>.
    /// </summary>
    public string? OpenError { get; private set; }

    /// <summary>False when the file sink is disabled and only the console works.</summary>
    public bool FileSinkEnabled => _main is not null;

    public void Info(string message) => Write(main: true, packets: false, accounts: false, connect: false, "INFO", message, echo: true);

    public void Warn(string message) => Write(main: true, packets: false, accounts: false, connect: false, "WARN", message, echo: true);

    public void Packet(string message) => Write(main: false, packets: true, accounts: false, connect: false, "PACKET", message, echo: false);

    /// <summary>F-2: account-lifecycle line → <c>LOG_ACCOUNT\</c> (also visible on the console).</summary>
    public void Account(string message) => Write(main: true, packets: false, accounts: true, connect: false, "ACCOUNT", message, echo: true);

    /// <summary>F-2: connection-lifecycle line → <c>LOG_CONNECT\</c> (also visible on the console).</summary>
    public void Connect(string message) => Write(main: true, packets: false, accounts: false, connect: true, "CONNECT", message, echo: true);

    private void Write(bool main, bool packets, bool accounts, bool connect, string level, string message, bool echo)
    {
        string line = $"{DateTime.Now:HH:mm:ss.fff} [{level}] {message}";
        lock (_sync)
        {
            DateOnly today = DateOnly.FromDateTime(DateTime.Now);
            if (today != _date)
            {
                // Day flipped: close all handles and reopen under the new date.
                DisposeSinks();
                _date = today;
                try
                {
                    OpenFiles(today);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    DisposeSinks();
                }
            }

            if (main)
            {
                WriteLine(_main, line);
            }

            if (packets)
            {
                WriteLine(_packets, line);
            }

            if (accounts)
            {
                WriteLine(_accounts, line);
            }

            if (connect)
            {
                WriteLine(_connect, line);
            }

            if (echo)
            {
                Console.WriteLine(line);
            }
        }
    }

    private static void WriteLine(StreamWriter? writer, string line)
    {
        if (writer is null)
        {
            return;
        }

        try
        {
            writer.WriteLine(line);
        }
        catch (IOException)
        {
            // Disk full / handle pulled away: keep the process alive, keep logging
            // to the console, do not disable the other sinks.
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void OpenFiles(DateOnly date)
    {
        string suffix = date.ToString("yyyy-MM-dd");
        string logDirectory = Path.Combine(_baseDirectory, "LOG");
        string packetDirectory = Path.Combine(_baseDirectory, "PACKET_LOG");
        string accountDirectory = Path.Combine(_baseDirectory, "LOG_ACCOUNT");
        string connectDirectory = Path.Combine(_baseDirectory, "LOG_CONNECT");
        Directory.CreateDirectory(logDirectory);
        Directory.CreateDirectory(packetDirectory);
        Directory.CreateDirectory(accountDirectory);
        Directory.CreateDirectory(connectDirectory);
        _main = Open(Path.Combine(logDirectory, suffix + ".txt"));
        _packets = Open(Path.Combine(packetDirectory, suffix + ".txt"));
        _accounts = Open(Path.Combine(accountDirectory, suffix + ".txt"));
        _connect = Open(Path.Combine(connectDirectory, suffix + ".txt"));
        OpenError = null;
    }

    private void DisposeSinks()
    {
        _main?.Dispose();
        _packets?.Dispose();
        _accounts?.Dispose();
        _connect?.Dispose();
        _main = null;
        _packets = null;
        _accounts = null;
        _connect = null;
    }

    private static StreamWriter Open(string path) => new(
        new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite),
        new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
    {
        AutoFlush = true,
    };

    public void Dispose()
    {
        lock (_sync)
        {
            DisposeSinks();
        }
    }
}
