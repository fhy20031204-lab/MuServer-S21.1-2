using System.Text;

namespace MuServer.DataServer;

internal sealed class ServerLog : IDisposable
{
    private readonly object _sync = new();
    private readonly RollingFile _main;
    private readonly RollingFile _packets;
    private bool _disposed;

    public ServerLog(string baseDirectory, long maxFileBytes = 16 * 1024 * 1024, int retainedFiles = 40)
    {
        if (maxFileBytes < 256) throw new ArgumentOutOfRangeException(nameof(maxFileBytes));
        if (retainedFiles < 2) throw new ArgumentOutOfRangeException(nameof(retainedFiles));
        string logDirectory = Path.Combine(baseDirectory, "LOG");
        string packetDirectory = Path.Combine(baseDirectory, "PACKET_LOG");
        Directory.CreateDirectory(logDirectory);
        Directory.CreateDirectory(packetDirectory);
        _main = new RollingFile(logDirectory, maxFileBytes, retainedFiles);
        _packets = new RollingFile(packetDirectory, maxFileBytes, retainedFiles);
    }

    public void Info(string message) => Write(_main, "INFO", message, echo: true);

    public void Warn(string message) => Write(_main, "WARN", message, echo: true);

    public void Packet(string message) => Write(_packets, "PACKET", message, echo: false);

    private void Write(RollingFile writer, string level, string message, bool echo)
    {
        // Bound even a single unexpectedly large packet/exception line.
        if (message.Length > 65536) message = message[..65536] + " [truncated]";
        string line = $"{DateTime.Now:HH:mm:ss.fff} [{level}] {message}";
        lock (_sync)
        {
            if (_disposed) return;
            writer.WriteLine(line);
            if (echo)
            {
                Console.WriteLine(line);
            }
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            _main.Dispose();
            _packets.Dispose();
        }
    }

    private sealed class RollingFile(string directory, long maxBytes, int retainedFiles) : IDisposable
    {
        private static readonly UTF8Encoding Utf8 = new(false);
        private StreamWriter? _writer;
        private string? _date;
        private string? _path;
        private long _bytes;

        public void WriteLine(string line)
        {
            string date = DateTime.Now.ToString("yyyy-MM-dd");
            int newlineBytes = Utf8.GetByteCount(Environment.NewLine);
            int size = Utf8.GetByteCount(line) + newlineBytes;
            if (size > maxBytes)
            {
                const string suffix = " [truncated]";
                int budget = checked((int)Math.Min(int.MaxValue, maxBytes - newlineBytes - Utf8.GetByteCount(suffix)));
                int length = Math.Min(line.Length, budget);
                // Each UTF-16 code unit is at most three UTF-8 bytes (a surrogate pair is four).
                while (length > 0 && Utf8.GetByteCount(line.AsSpan(0, length)) > budget) length--;
                if (length > 0 && char.IsHighSurrogate(line[length - 1])) length--;
                line = line[..length] + suffix;
                size = Utf8.GetByteCount(line) + newlineBytes;
            }
            if (_writer is null || date != _date || _bytes + size > maxBytes)
            {
                _writer?.Dispose();
                _date = date;
                string current = Path.Combine(directory, date + ".txt");
                if (File.Exists(current) && new FileInfo(current).Length + size > maxBytes)
                {
                    int index = 1;
                    string archive;
                    do { archive = Path.Combine(directory, $"{date}.{index++:D6}.txt"); } while (File.Exists(archive));
                    File.Move(current, archive);
                }
                _path = current;
                _bytes = File.Exists(current) ? new FileInfo(current).Length : 0;
                _writer = new StreamWriter(new FileStream(current, FileMode.Append, FileAccess.Write, FileShare.ReadWrite), Utf8)
                { AutoFlush = true };
                // Only our own date-named files are candidates. Unrelated files are preserved.
                var owned = Directory.EnumerateFiles(directory, "*.txt")
                    .Where(path => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(path),
                        @"^\d{4}-\d{2}-\d{2}(\.\d{6,})?\.txt$"))
                    .Where(path => !string.Equals(path, _path, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(File.GetLastWriteTimeUtc).ThenByDescending(path => path, StringComparer.Ordinal)
                    .Skip(retainedFiles - 1).ToArray();
                foreach (string path in owned) File.Delete(path);
            }
            _writer.WriteLine(line);
            _bytes += size;
        }

        public void Dispose() => _writer?.Dispose();
    }
}
