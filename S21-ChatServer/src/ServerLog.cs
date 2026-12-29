using System.Globalization;
using System.Text;

namespace MuServer.ChatServer;

internal sealed class ServerLog : IDisposable
{
    private enum LogFile
    {
        Main,
        Packets,
    }

    private readonly object _sync = new();
    private readonly string _logDirectory;
    private readonly string _packetDirectory;
    private readonly MessageLog _messages;
    private StreamWriter? _main;
    private DateTime _mainDate;
    private StreamWriter? _packets;
    private DateTime _packetDate;
    private bool _disposed;
    private readonly bool _legacyFormat;
    private readonly bool _packetEnabled;
    private readonly Encoding _mainEncoding;

    public ServerLog(string baseDirectory, bool legacyFormat = false, bool enablePacketLog = false)
    {
        _legacyFormat = legacyFormat;
        _packetEnabled = enablePacketLog;
        // Protocol strings are Latin1-decoded from the wire; Latin1 writes the
        // original bytes back unchanged (native LOG writes raw char bytes).
        _mainEncoding = legacyFormat ? Encoding.Latin1 : new UTF8Encoding(false);
        _logDirectory = Path.Combine(baseDirectory, "LOG");
        _packetDirectory = Path.Combine(baseDirectory, "PACKET_LOG");
        // Native creates LOG\ and MESSAGE_LOG\ only; an empty PACKET_LOG\ directory
        // would advertise a surface the server never writes to (CHAT2-F-06).
        Directory.CreateDirectory(_logDirectory);
        if (_packetEnabled)
        {
            Directory.CreateDirectory(_packetDirectory);
        }

        Directory.CreateDirectory(Path.Combine(baseDirectory, "MESSAGE_LOG"));
        DateTime now = DateTime.Now;
        EnsureWriterUnsafe(ref _main, ref _mainDate, _logDirectory, now);
        if (_packetEnabled) EnsureWriterUnsafe(ref _packets, ref _packetDate, _packetDirectory, now);
        _messages = new MessageLog(baseDirectory);
    }

    public void Info(string message) => Write(LogFile.Main, "INFO", message, echo: true);

    public void Warn(string message) => Write(LogFile.Main, "WARN", message, echo: true);

    /// <summary>
    /// N-04: the legacy main LOG is written as Latin1 bytes, so any character above
    /// U+00FF lands on disk as '?' (the admission-degrade line used to carry U+21D2 and
    /// CJK and became unreadable). Every main-LOG line is scanned here - the counter is
    /// what the regression bench asserts against zero, and status.json plus the console
    /// echo still show the original text.
    /// </summary>
    public long LegacyNonAsciiLines => Interlocked.Read(ref _legacyNonAsciiLines);

    private long _legacyNonAsciiLines;

    /// <summary>
    /// True when the packet surface exists. Callers must test this BEFORE building
    /// the message: an interpolated hex dump is computed in the argument list, so a
    /// no-op <see cref="Packet"/> still paid for the encoding (report #31 hot path).
    /// </summary>
    public bool PacketEnabled => _packetEnabled;

    public void Packet(string message)
    {
        if (_packetEnabled) Write(LogFile.Packets, "PACKET", message, echo: false);
    }

    public void Chat(ushort roomId, string senderName, IReadOnlyList<string?> slotNames, string message) =>
        _messages.WriteChat(roomId, senderName, slotNames, message);

    private void Write(LogFile file, string level, string message, bool echo)
    {
        DateTime now = DateTime.Now;
        if (file == LogFile.Main && _legacyFormat && HasCharAboveLatin1(message))
        {
            Interlocked.Increment(ref _legacyNonAsciiLines);
        }

        string line = _legacyFormat && file == LogFile.Main
            ? $"{now:HH:mm:ss} {message}"
            : $"{now:HH:mm:ss.fff} [{level}] {message}";
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                // The date rollover, the file open and the write all happen under
                // the writer lock; a logging failure must never take down a session.
                if (file == LogFile.Main)
                {
                    EnsureWriterUnsafe(ref _main, ref _mainDate, _logDirectory, now);
                    _main?.WriteLine(line);
                }
                else
                {
                    EnsureWriterUnsafe(ref _packets, ref _packetDate, _packetDirectory, now);
                    _packets?.WriteLine(line);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                               ObjectDisposedException)
            {
            }
        }

        if (!echo)
        {
            return;
        }

        try
        {
            // Console echo stays outside the writer lock: a blocked console must not
            // serialize every session through the log mutex.
            Console.WriteLine(line);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ObjectDisposedException)
        {
        }
    }

    /// <summary>True when Latin1 cannot represent a character of <paramref name="text"/>
    /// (i.e. anything above U+00FF would be written as '?').</summary>
    private static bool HasCharAboveLatin1(string text)
    {
        foreach (char value in text)
        {
            if (value > '\u00FF')
            {
                return true;
            }
        }

        return false;
    }

    private void EnsureWriterUnsafe(
        ref StreamWriter? writer,
        ref DateTime date,
        string directory,
        DateTime now)
    {
        if (writer is not null && date == now.Date)
        {
            return;
        }

        CloseWriterUnsafe(ref writer);
        date = now.Date;
        try
        {
            writer = Open(Path.Combine(
                directory, now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".txt"),
                directory == _logDirectory ? _mainEncoding : new UTF8Encoding(false));
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private static void CloseWriterUnsafe(ref StreamWriter? writer)
    {
        StreamWriter? current = writer;
        writer = null;
        if (current is null)
        {
            return;
        }

        try
        {
            current.Dispose();
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private static StreamWriter Open(string path, Encoding encoding) => new(
        new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite),
        encoding)
    {
        AutoFlush = true,
        NewLine = "\r\n",
    };

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            CloseWriterUnsafe(ref _main);
            CloseWriterUnsafe(ref _packets);
            _messages.Dispose();
        }
    }
}
