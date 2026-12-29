using System.Globalization;
using System.Text;

namespace MuServer.ChatServer;

internal sealed class MessageLog : IDisposable
{
    private readonly object _sync = new();
    private readonly string _directory;
    private readonly Func<DateTime> _clock;
    private StreamWriter? _writer;
    private DateTime _date;
    private bool _disposed;

    public MessageLog(string baseDirectory, Func<DateTime>? clock = null)
    {
        _directory = Path.Combine(baseDirectory, "MESSAGE_LOG");
        _clock = clock ?? (() => DateTime.Now);
        Directory.CreateDirectory(_directory);
        try
        {
            OpenUnsafe(_clock());
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public void WriteChat(ushort roomId, string senderName, IReadOnlyList<string?> slotNames, string message)
    {
        var slots = new string[10];
        for (int index = 0; index < slots.Length; index++)
        {
            slots[index] = slotNames is not null && index < slotNames.Count
                ? slotNames[index] ?? string.Empty
                : string.Empty;
        }

        string[] lines =
        [
            "=================== INIT =================== ",
            $"[USER_LIST][0:{slots[0]}][1:{slots[1]}][2:{slots[2]}][3:{slots[3]}][4:{slots[4]}]" +
            $"[5:{slots[5]}][6:{slots[6]}][7:{slots[7]}][8:{slots[8]}][9:{slots[9]}]",
            $"[Name:{senderName ?? string.Empty}][Room:{roomId}][MSG:{message}]",
            "=================== END =================== ",
        ];

        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            foreach (string line in lines)
            {
                DateTime now = _clock();
                try
                {
                    _writer = EnsureWriterUnsafe(now);
                    _writer?.Write(
                        now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + " " + line + "\r\n");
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
        }
    }

    private StreamWriter? EnsureWriterUnsafe(DateTime now)
    {
        if (_disposed)
        {
            return null;
        }

        if (_writer is not null && _date == now.Date)
        {
            return _writer;
        }

        CloseWriterUnsafe();
        OpenUnsafe(now);
        return _writer;
    }

    private void CloseWriterUnsafe()
    {
        StreamWriter? writer = _writer;
        _writer = null;
        if (writer is null)
        {
            return;
        }

        try
        {
            writer.Dispose();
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

    private void OpenUnsafe(DateTime now)
    {
        _date = now.Date;
        _writer = new StreamWriter(
            new FileStream(
                Path.Combine(
                    _directory,
                    now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".txt"),
                FileMode.Append,
                FileAccess.Write,
                FileShare.ReadWrite),
            Encoding.Latin1)
        {
            AutoFlush = true,
        };
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            CloseWriterUnsafe();
        }
    }
}
