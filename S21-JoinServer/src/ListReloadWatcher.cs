namespace MuServer.JoinServer;

/// <summary>Watches the configured files and reloads after the last event in a save burst.</summary>
internal sealed class ListReloadWatcher : IDisposable
{
    private readonly object _gate = new();
    private readonly HashSet<string> _paths;
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly Timer _timer;
    private readonly Action _reload;
    private readonly Action<Exception> _onError;
    private readonly TimeSpan _delay;
    private long _dueAt;
    private bool _disposed;

    public ListReloadWatcher(IEnumerable<string> paths, Action reload, Action<Exception> onError,
        TimeSpan? delay = null)
    {
        _paths = new HashSet<string>(paths.Select(Path.GetFullPath),
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        _reload = reload;
        _onError = onError;
        _delay = delay ?? TimeSpan.FromMilliseconds(500);
        _timer = new Timer(Reload, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        try
        {
            foreach (string directory in _paths.Select(path => Path.GetDirectoryName(path)!).Distinct(_paths.Comparer))
            {
                var watcher = new FileSystemWatcher(directory)
                {
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                };
                _watchers.Add(watcher);
                watcher.Changed += OnChanged;
                watcher.Created += OnChanged;
                watcher.Deleted += OnChanged;
                watcher.Renamed += OnRenamed;
                watcher.Error += (_, error) =>
                {
                    _onError(error.GetException());
                    Schedule(); // Rescan after a lost-event notification.
                };
                watcher.EnableRaisingEvents = true;
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void OnChanged(object sender, FileSystemEventArgs args)
    {
        if (_paths.Contains(Path.GetFullPath(args.FullPath))) Schedule();
    }

    private void OnRenamed(object sender, RenamedEventArgs args)
    {
        if (_paths.Contains(Path.GetFullPath(args.FullPath)) ||
            _paths.Contains(Path.GetFullPath(args.OldFullPath))) Schedule();
    }

    private void Schedule()
    {
        lock (_gate)
        {
            if (!_disposed)
            {
                _dueAt = Environment.TickCount64 + (long)_delay.TotalMilliseconds;
                _timer.Change(_delay, Timeout.InfiniteTimeSpan);
            }
        }
    }

    private void Reload(object? state)
    {
        lock (_gate)
        {
            if (_disposed) return;
            long remaining = _dueAt - Environment.TickCount64;
            if (remaining > 0)
            {
                _timer.Change(TimeSpan.FromMilliseconds(remaining), Timeout.InfiniteTimeSpan);
                return;
            }
            try { _reload(); }
            catch (Exception exception) { _onError(exception); }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _timer.Dispose();
            foreach (FileSystemWatcher watcher in _watchers) watcher.Dispose();
        }
    }
}
