using System.Text;

namespace MuServer.ConnectServer;

/// <summary>
/// File log in the **native ConnectServer line format**: <c>HH:MM:SS &lt;text&gt;</c>
/// (<c>%.8s %s</c>, no milliseconds, no level tag - see
/// <c>_功能面对照/impl/CS-配置与日志面台账.md</c> §2.0). The native has no severity
/// column at all, and operations grep <c>^[0-9]{2}:[0-9]{2}:[0-9]{2} \[SocketManager\]</c>,
/// so inserting <c>[INFO]</c> between time and tag breaks every existing rule.
///
/// <para>Severity is therefore **not** written to the LOG file. Console output
/// keeps a <c>(warn)</c> suffix on warnings only, so a human watching the
/// console still sees them without polluting the file.</para>
///
/// <para>落盘编码 = GBK/CP936：原生的 LOG/PACKET_LOG 是 CRT <c>fopen+fprintf</c>，
/// 字节形态即系统 ANSI（简中环境 CP936）。中文服名（如"一个人的世界"）必须按
/// GBK 落盘才能被原生侧 grep/工具链检索。**只影响落盘文件**；控制台输出保持
/// 默认（本机代码页）。读取侧注意：IntegrationSelfTest.ValidateSubprocessLog
/// 由台架同步改为按 GBK 解码。</para>
/// </summary>
internal sealed class ServerLog : IDisposable
{
    static ServerLog()
    {
        // net8 下 GBK/CP936 需要显式注册 CodePages 提供程序。
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    private readonly object _sync = new();
    private StreamWriter _main;
    private StreamWriter _packets;
    private readonly Func<DateTime> _clock;
    private string _date;
    private bool _disposed;

    public ServerLog(string baseDirectory) : this(baseDirectory, () => DateTime.Now)
    {
    }

    internal ServerLog(string baseDirectory, Func<DateTime> clock)
    {
        BaseDirectory = Path.GetFullPath(baseDirectory);
        _clock = clock;
        _date = clock().ToString("yyyy-MM-dd");
        string logDirectory = Path.Combine(baseDirectory, "LOG");
        string packetDirectory = Path.Combine(baseDirectory, "PACKET_LOG");
        Directory.CreateDirectory(logDirectory);
        Directory.CreateDirectory(packetDirectory);
        _main = Open(Path.Combine(logDirectory, _date + ".txt"));
        try { _packets = Open(Path.Combine(packetDirectory, _date + ".txt")); }
        catch { _main.Dispose(); throw; }
    }

    public string BaseDirectory { get; }

    public void Info(string message) => Write(false, message, echo: true, warn: false);

    public void Warn(string message) => Write(false, message, echo: true, warn: true);

    public void Packet(string message) => Write(true, message, echo: false, warn: false);

    private void Write(bool packet, string message, bool echo, bool warn)
    {
        lock (_sync)
        {
            if (_disposed) { return; }
            DateTime now = _clock();
            string date = now.ToString("yyyy-MM-dd");
            if (date != _date)
            {
                StreamWriter main = Open(Path.Combine(BaseDirectory, "LOG", date + ".txt"));
                StreamWriter packets;
                try { packets = Open(Path.Combine(BaseDirectory, "PACKET_LOG", date + ".txt")); }
                catch { main.Dispose(); throw; }
                _main.Dispose();
                _packets.Dispose();
                _main = main;
                _packets = packets;
                _date = date;
            }

            string stamp = now.ToString("HH:mm:ss");
            StreamWriter writer = packet ? _packets : _main;
            writer.WriteLine($"{stamp} {message}");
            if (echo)
            {
                Console.WriteLine(warn ? $"{stamp} {message}   (warn)" : $"{stamp} {message}");
            }
        }
    }

    // 原生 = CRT fopen+fprintf ⇒ 落盘字节形态为系统 ANSI = CP936/GBK（对齐原生，
    // 见类注释）；控制台输出不走这里，保持默认编码。
    private static StreamWriter Open(string path) => new(
        new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite),
        Encoding.GetEncoding(936))
    {
        AutoFlush = true,
    };

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) { return; }
            _disposed = true;
            _main.Dispose();
            _packets.Dispose();
        }
    }
}
