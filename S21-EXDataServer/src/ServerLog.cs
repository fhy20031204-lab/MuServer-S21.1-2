using System.Text;

namespace MuServer.EXDataServer;

internal sealed class ServerLog : IDisposable
{
    private readonly object _sync = new();
    private readonly string _logDirectory;
    private readonly string _packetDirectory;
    private readonly UTF8Encoding _encoding = new(encoderShouldEmitUTF8Identifier: false);
    private StreamWriter _main;
    private StreamWriter _packets;

    // EX-M08: the native CLog family (sub_14000D210/D360/262A0) opens a per-day file and
    // every process that runs across midnight switches files; the old seasons' TLog/CLog do
    // the same. The rewrite used to freeze the date in the constructor, so a long-lived
    // process kept appending to one day's file forever - resolve the date on every write and
    // roll both streams when the day changes.
    private string _date;

    public ServerLog(string baseDirectory)
    {
        _logDirectory = Path.Combine(baseDirectory, "LOG");
        _packetDirectory = Path.Combine(baseDirectory, "PACKET_LOG");
        Directory.CreateDirectory(_logDirectory);
        Directory.CreateDirectory(_packetDirectory);
        _date = DateTime.Now.ToString("yyyy-MM-dd");
        _main = Open(Path.Combine(_logDirectory, _date + ".txt"));
        _packets = Open(Path.Combine(_packetDirectory, _date + ".txt"));
    }

    public void Info(string message) => Write("INFO", message, echo: true, toPackets: false);

    public void Warn(string message) => Write("WARN", message, echo: true, toPackets: false);

    public void Packet(string message) => Write("PACKET", message, echo: false, toPackets: true);

    private void Write(string level, string message, bool echo, bool toPackets)
    {
        string line = $"{DateTime.Now:HH:mm:ss.fff} [{level}] {message}";
        lock (_sync)
        {
            RollIfNewDay();
            (toPackets ? _packets : _main).WriteLine(line);
            if (echo)
            {
                Console.WriteLine(line);
            }
        }
    }

    private void RollIfNewDay()
    {
        string today = DateTime.Now.ToString("yyyy-MM-dd");
        if (string.Equals(today, _date, StringComparison.Ordinal))
        {
            return;
        }

        _main.Dispose();
        _packets.Dispose();
        _date = today;
        _main = Open(Path.Combine(_logDirectory, today + ".txt"));
        _packets = Open(Path.Combine(_packetDirectory, today + ".txt"));
    }

    private StreamWriter Open(string path) => new(
        new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite),
        _encoding)
    {
        AutoFlush = true,
    };

    public void Dispose()
    {
        lock (_sync)
        {
            _main.Dispose();
            _packets.Dispose();
        }
    }
}
