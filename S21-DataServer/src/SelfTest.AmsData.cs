using System.Buffers.Binary;
using System.Data;
using MuServer.DataServer.Handlers;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer;

internal static class SelfTestAmsData
{
    internal static async Task RunAsync()
    {
        string root = Path.Combine(Path.GetTempPath(), "MuServer.AmsTests", Guid.NewGuid().ToString("N"));
        using var log = new ServerLog(root);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var options = new DataServerOptions { CaptureOnly = false };
        byte[] request = Frame(0, 28);
        DataProtocol.WriteFixedString(request.AsSpan(10, 11), "amsacct");
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(24, 4), 23456);
        byte[] data = Enumerable.Range(0, 255).Select(i => (byte)(i * 17 + 3)).ToArray();
        foreach (object? result in new object?[] { data, null, DBNull.Value })
        {
            var db = new CrossServerTestDb(_ => result);
            using var peer = await CrossServerTestPeer.OpenAsync(deadline.Token);
            await new CAMSDataHandler(0, log, db, options).HandleAsync(request, peer.Connection, deadline.Token);
            byte[] response = await peer.ReadAsync(272, deadline.Token);
            Check(response[0] == 0x38 && response[8] == 0xF8 && response[6] == 0
                && BinaryPrimitives.ReadInt32LittleEndian(response.AsSpan(1, 4)) == 272, "native header");
            Check(BinaryPrimitives.ReadInt32LittleEndian(response.AsSpan(12, 4)) == 23456, "request echo@12");
            Check(response[16] == (result is null ? 1 : 0), "not-found@16");
            byte[] expected = result is byte[] bytes ? bytes
                : Enumerable.Repeat(result is null ? (byte)0xFF : (byte)0, 255).ToArray();
            Check(response.AsSpan(17, 255).SequenceEqual(expected), "all 255 bytes including last 23");
            Check(db.Calls.Single().Values.Single() is "amsacct", "parameterized account");
        }
        foreach (IDbConnectionFactory failing in new IDbConnectionFactory[]
        {
            new NullDbConnectionFactory(), // fails before a command is created
            new CrossServerTestDb(_ => throw new InvalidOperationException("injected query failure"))
        })
        {
            using var peer = await CrossServerTestPeer.OpenAsync(deadline.Token);
            await new CAMSDataHandler(0, log, failing, options).HandleAsync(request, peer.Connection, deadline.Token);
            byte[] response = await peer.ReadAsync(272, deadline.Token);
            Check(response[16] == 1 && response.AsSpan(17, 255).IndexOfAnyExcept((byte)0xFF) == -1,
                "connection/query failure still replies with complete missing payload");
            Check(BinaryPrimitives.ReadInt32LittleEndian(response.AsSpan(12, 4)) == 23456, "failure echo");
        }
        var saveDb = new CrossServerTestDb(_ => 1);
        using (var peer = await CrossServerTestPeer.OpenAsync(deadline.Token))
        {
            byte[] save = Frame(1, 276);
            DataProtocol.WriteFixedString(save.AsSpan(10, 11), "amsacct");
            data.CopyTo(save, 21);
            var handler = new CAMSDataHandler(1, log, saveDb, options);
            await handler.HandleAsync(save, peer.Connection, deadline.Token);
            Check(saveDb.Calls.Count == 1 && ((byte[])saveDb.Calls[0].Values[0]!).SequenceEqual(data)
                && saveDb.Calls[0].Values[1] is "amsacct" && saveDb.Calls[0].Values[2] is "amsacct"
                && ((byte[])saveDb.Calls[0].Values[3]!).SequenceEqual(data), "write positional arguments and full blob");
            await handler.HandleAsync(save.AsMemory(0, 275), peer.Connection, deadline.Token);
            Check(saveDb.Calls.Count == 1 && peer.Client.Available == 0, "short write never alters DB; write has no reply");
            using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
            bool propagated = false;
            try { await handler.HandleAsync(save, peer.Connection, cancelled.Token); }
            catch (OperationCanceledException) { propagated = true; }
            Check(propagated, "cancellation propagates");
        }
        Console.WriteLine("AMS DATA PASSED: full native frame, row/missing/NULL, query/open failure, full writes, cancellation");
    }

    private static byte[] Frame(byte sub, int length)
    {
        byte[] result = new byte[length]; result[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(1, 4), length);
        result[5] = 0xF9; result[6] = sub; result[8] = 0xF8;
        return result;
    }
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("AMS: " + message);
    }
}
