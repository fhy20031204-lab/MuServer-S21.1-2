namespace MuServer.ConnectServer;

internal static partial class SelfTest
{
    private static bool JoinSendQueueBoundsAndCancellation()
    {
        bool pass = JoinSendQueueBoundsAndCancellationAsync().GetAwaiter().GetResult();
        Report("AUDIT34 JS blocked writer leaves enqueue nonblocking; byte bound/order/cancel/close", pass);
        return pass;
    }

    private static async Task<bool> JoinSendQueueBoundsAndCancellationAsync()
    {
        var queue = new JoinLinkSendQueue(capacityBytes: 6);
        using var stream = new PausedWriteStream();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Task sender = queue.RunAsync(stream, cts.Token);
        bool pass = queue.TryEnqueue([1, 2, 3]);
        await stream.Entered.Task.WaitAsync(cts.Token).ConfigureAwait(false);
        // The first write is deliberately blocked; admission must finish anyway.
        pass &= queue.TryEnqueue([4, 5, 6]);
        pass &= queue.PendingBytes == 6 && !queue.TryEnqueue([7]);
        stream.Release.TrySetResult();
        await stream.TwoWrites.Task.WaitAsync(cts.Token).ConfigureAwait(false);
        queue.Close();
        await sender.WaitAsync(cts.Token).ConfigureAwait(false);
        pass &= stream.ToArray().AsSpan().SequenceEqual(new byte[] { 1, 2, 3, 4, 5, 6 });
        pass &= queue.PendingBytes == 0 && !queue.TryEnqueue([7]);

        var cancelledQueue = new JoinLinkSendQueue(3);
        using var blocked = new PausedWriteStream();
        using var cancelled = new CancellationTokenSource();
        Task cancelledSender = cancelledQueue.RunAsync(blocked, cancelled.Token);
        pass &= cancelledQueue.TryEnqueue([8, 9, 10]);
        await blocked.Entered.Task.WaitAsync(cts.Token).ConfigureAwait(false);
        cancelledQueue.Close();
        cancelled.Cancel();
        try { await cancelledSender.WaitAsync(cts.Token).ConfigureAwait(false); pass = false; }
        catch (OperationCanceledException) when (cancelled.IsCancellationRequested) { }
        pass &= cancelledQueue.PendingBytes == 0 && blocked.Length == 0;

        pass &= ConnectServerHost.JoinRetryDelayMilliseconds(1) == 1000;
        pass &= ConnectServerHost.JoinRetryDelayMilliseconds(2) == 2000;
        pass &= ConnectServerHost.JoinRetryDelayMilliseconds(20) == 30000;
        pass &= ConnectServerHost.NextJoinFailureCount(4, 10) == 5;
        pass &= ConnectServerHost.NextJoinFailureCount(4, 10_000) == 1;

        var failedQueue = new JoinLinkSendQueue(6);
        pass &= failedQueue.TryEnqueue([1, 2, 3]) && failedQueue.TryEnqueue([4, 5, 6]);
        using var failedStream = new FailedWriteStream();
        try { await failedQueue.RunAsync(failedStream, cts.Token).ConfigureAwait(false); pass = false; }
        catch (IOException) { }
        failedQueue.Close();
        pass &= failedQueue.PendingBytes == 0 && !failedQueue.TryEnqueue([1]);
        return pass;
    }

    /// <summary>Deterministically fills a transport window without 700 real clients.</summary>
    private sealed class PausedWriteStream : MemoryStream
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource TwoWrites { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _writes;
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Entered.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            await base.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (Interlocked.Increment(ref _writes) == 2) TwoWrites.TrySetResult();
        }
    }

    private sealed class FailedWriteStream : MemoryStream
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromException(new IOException("injected JS write failure"));
    }
}
