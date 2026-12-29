using System.Text;

namespace MuServer.GameServer;

internal sealed class ServerLog : IDisposable
{
    private readonly object _sync = new();
    private readonly string _logDirectory;
    private readonly string _packetDirectory;
    private StreamWriter _main;
    private StreamWriter _packets;
    private string _date;

    public ServerLog(string baseDirectory)
    {
        _date = DateTime.Now.ToString("yyyy-MM-dd");
        _logDirectory = Path.Combine(baseDirectory, "LOG");
        _packetDirectory = Path.Combine(baseDirectory, "PACKET_LOG");
        Directory.CreateDirectory(_logDirectory);
        Directory.CreateDirectory(_packetDirectory);
        _main = Open(MainPath);
        _packets = Open(PacketPath);
    }

    private string MainPath => Path.Combine(_logDirectory, _date + ".txt");

    private string PacketPath => Path.Combine(_packetDirectory, _date + ".txt");

    public void Info(string message) => Write(_main, "INFO", message, echo: true);

    public void Warn(string message) => Write(_main, "WARN", message, echo: true);

    public void Packet(string message) => Write(_packets, "PACKET", message, echo: false);

    private void Write(StreamWriter writer, string level, string message, bool echo)
    {
        string line = $"{DateTime.Now:HH:mm:ss.fff} [{level}] {message}";
        lock (_sync)
        {
            // ★ 2026-10-31 接入健壮性轮：跨日滚动。原实现日期在构造器一次定格，
            //   服务跨日后所有行仍写构造日文件（A32 台账条目）。现按当日日期懒重建；
            //   同一 writer 只在跨日那一刻替换，正常路径零额外开销。
            string today = DateTime.Now.ToString("yyyy-MM-dd");
            if (!string.Equals(today, _date, StringComparison.Ordinal))
            {
                _date = today;
                writer.Dispose();
                if (ReferenceEquals(writer, _main))
                {
                    _main = writer = Open(MainPath);
                }
                else
                {
                    _packets = writer = Open(PacketPath);
                }
            }

            writer.WriteLine(line);
            if (echo)
            {
                Console.WriteLine(line);
            }
        }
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
            _main.Dispose();
            _packets.Dispose();
        }
    }
}
