using System.Buffers.Binary;
using System.Data;
using MuServer.DataServer.Handlers;

namespace MuServer.DataServer;

internal static class SelfTestCrossServerSerial
{
    public static async Task RunAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        CancellationToken token = timeout.Token;
        string directory = Path.Combine(Path.GetTempPath(), "DataServer.CrossServerSerial", Guid.NewGuid().ToString("N"));
        using var log = new ServerLog(directory);
        byte[] request = Request(6660);
        var safe = new DataServerOptions { CaptureOnly = false };
        var legacy = safe with { ItemSerialLegacyZeroReply = true };
        var noLimit = ItemDropLimitTable.Parse("<ItemDropLimit Enabled=\"0\"/>");

        // 执行真实 handler；失败不得落宠物行，不得再取一次号。
        foreach (object? value in new object?[] { null, DBNull.Value, 0, 0x100000001L, (long)int.MinValue - 1 })
        {
            var db = new CrossServerTestDb(call => call.Sql == "EXEC WZ_GetItemSerial"
                ? value : throw new InvalidOperationException("unexpected pet write"));
            using var peer = await CrossServerTestPeer.OpenAsync(token);
            await new CItemSerialHandler(log, db, safe, noLimit).HandleAsync(request, peer.Connection, token);
            byte[] reply = await peer.ReadAsync(80, token);
            Assert(reply[78] == 1 && BinaryPrimitives.ReadUInt32LittleEndian(reply.AsSpan(36, 4)) == 0,
                "invalid allocation is an 80B rejection");
            Assert(reply.AsSpan(40, 2).SequenceEqual(request.AsSpan(36, 2)), "rejection echoes item identity");
            Assert(db.Calls.Count == 1, "failed allocation never retries or inserts pet row");
        }

        foreach (long value in new long[] { 123456, int.MinValue, uint.MaxValue })
        {
            var db = new CrossServerTestDb(call => call.Kind == "scalar" ? value : 1);
            using var peer = await CrossServerTestPeer.OpenAsync(token);
            await new CItemSerialHandler(log, db, safe, noLimit).HandleAsync(request, peer.Connection, token);
            byte[] reply = await peer.ReadAsync(80, token);
            ServerConnection.VerifyFrame(reply, 0x07, 0x00);
            Assert(reply[78] == 0 && BinaryPrimitives.ReadUInt32LittleEndian(reply.AsSpan(36, 4)) == unchecked((uint)value),
                "successful serial preserves all 32 bits");
            Assert(reply.AsSpan(10, 13).SequenceEqual(request.AsSpan(10, 13)) &&
                   reply.AsSpan(24, 8).SequenceEqual(request.AsSpan(24, 8)) &&
                   reply.AsSpan(32, 4).SequenceEqual(request.AsSpan(32, 4)), "account, character and request identity echoes");
            foreach (var range in new (int Source, int Target, int Size)[]
            {
                (36,40,8), (44,48,4), (48,52,1), (49,53,4), (53,57,2),
                (56,60,4), (60,64,4), (64,68,2), (66,70,1), (68,72,4), (72,76,2)
            })
                Assert(reply.AsSpan(range.Target, range.Size).SequenceEqual(request.AsSpan(range.Source, range.Size)),
                    "payload shifts by four bytes");
            Assert(db.Calls.Count == 2 && db.Calls[1].Sql.StartsWith("INSERT INTO T_PetItem_Info") &&
                   Equals(db.Calls[1].Values.Single(), value), "pet row uses the exact allocated serial");
        }

        // 兼容模式无行仍不写宠物；实际零号行复现原版行为。
        foreach (object? value in new object?[] { null, DBNull.Value, 0 })
        {
            var db = new CrossServerTestDb(call => call.Kind == "scalar" ? value : 1);
            using var peer = await CrossServerTestPeer.OpenAsync(token);
            await new CItemSerialHandler(log, db, legacy, noLimit).HandleAsync(request, peer.Connection, token);
            byte[] reply = await peer.ReadAsync(80, token);
            Assert(reply[78] == 0 && BinaryPrimitives.ReadInt32LittleEndian(reply.AsSpan(36, 4)) == 0,
                "legacy mode preserves native zero reply");
            Assert(db.Calls.Count == (value is null or DBNull ? 1 : 2), "legacy no-row still skips pet insertion");
        }

        foreach (bool petFailure in new[] { false, true })
        {
            var db = new CrossServerTestDb(call => petFailure && call.Kind == "scalar" ? 42L :
                throw new InvalidOperationException("scripted DB failure"));
            using var peer = await CrossServerTestPeer.OpenAsync(token);
            await new CItemSerialHandler(log, db, legacy, noLimit).HandleAsync(request, peer.Connection, token);
            Assert((await peer.ReadAsync(80, token))[78] == 1, "SQL and pet-row exceptions reject in both policies");
            Assert(db.Calls.Count == (petFailure ? 2 : 1), "DB failures never trigger retry");
        }
        var missingPet = new CrossServerTestDb(call => call.Kind == "scalar" ? 42L : 0);
        using (var peer = await CrossServerTestPeer.OpenAsync(token))
        {
            await new CItemSerialHandler(log, missingPet, safe, noLimit).HandleAsync(request, peer.Connection, token);
            Assert((await peer.ReadAsync(80, token))[78] == 1, "zero affected pet initialization cannot confirm an item");
        }

        var hardLimit = ItemDropLimitTable.Parse("""
            <ItemDropLimit Enabled="1"><ItemList DropType="10"><Item Index="6660" Level="-1"
            IsLuck="-1" IsSkill="-1" IsSetItem="-1" IsExeItem="-1" IsSocket="-1" MaxDrop="0"/></ItemList></ItemDropLimit>
            """);
        var untouched = new CrossServerTestDb(_ => throw new InvalidOperationException("must not allocate"));
        using (var peer = await CrossServerTestPeer.OpenAsync(token))
        {
            await new CItemSerialHandler(log, untouched, safe, hardLimit).HandleAsync(request, peer.Connection, token);
            Assert((await peer.ReadAsync(80, token))[78] == 1 && untouched.Calls.Count == 0,
                "hard DropLimit rejection never calls serial SP");
        }

        // 有上限的 SQL 三支（首次建行 / 未达上限自增 / 已达上限）以及每步故障。
        foreach (var scenario in new (int? Count, string? Failure, bool Reject)[]
        {
            (null, null, false), (0, null, false), (1, null, true),
            (null, "reader", true), (null, "nonquery", true), (0, "nonquery", true),
            (null, "zero", true), (0, "zero", true)
        })
        {
            var countRows = new DataTable();
            countRows.Columns.Add("DropCount", typeof(int));
            if (scenario.Count is int count) countRows.Rows.Add(count);
            var db = new CrossServerTestDb(call =>
            {
                if (call.Kind == scenario.Failure) throw new InvalidOperationException("limit SQL failed");
                if (call.Kind == "reader") return countRows;
                if (scenario.Failure == "zero" && call.Kind == "nonquery") return 0;
                return call.Kind == "scalar" ? 777L : 1;
            });
            var limit = ItemDropLimitTable.Parse("""
                <ItemDropLimit Enabled="1"><ItemList DropType="10"><Item Index="400" Level="-1"
                IsLuck="-1" IsSkill="-1" IsSetItem="-1" IsExeItem="-1" IsSocket="-1" MaxDrop="1"/></ItemList></ItemDropLimit>
                """);
            using var peer = await CrossServerTestPeer.OpenAsync(token);
            await new CItemSerialHandler(log, db, safe, limit).HandleAsync(Request(400), peer.Connection, token);
            byte[] reply = await peer.ReadAsync(80, token);
            Assert(reply[78] == (scenario.Reject ? 1 : 0), "quota and SQL failure outcome");
            Assert(db.Calls.Count(c => c.Sql == "EXEC WZ_GetItemSerial") == (scenario.Reject ? 0 : 1),
                "quota rejection or count failure never allocates a serial");
            if (scenario.Failure == "reader")
                Assert(db.Calls.Count == 1, "failed SELECT is not treated as a new quota row");
        }
        using (var peer = await CrossServerTestPeer.OpenAsync(token))
        {
            await new CItemSerialHandler(log, untouched, safe, noLimit).HandleAsync(request.AsMemory(0, 74), peer.Connection, token);
            await new CItemSerialHandler(log, untouched, safe with { CaptureOnly = true }, noLimit).HandleAsync(request, peer.Connection, token);
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            try
            {
                await new CItemSerialHandler(log, untouched, safe, noLimit).HandleAsync(request, peer.Connection, cancelled.Token);
                throw new InvalidOperationException("cancellation was swallowed");
            }
            catch (OperationCanceledException) { }
            Assert(untouched.Calls.Count == 0 && !peer.Client.GetStream().DataAvailable,
                "capture-only, short request and cancellation never reply or allocate");
        }

        // 写socket失败必须冒泡；不能当成数据库失败吞掉并补发第二帧。
        var sendDb = new CrossServerTestDb(_ => 99L);
        using (var peer = await CrossServerTestPeer.OpenAsync(token))
        {
            peer.Connection.Client.Dispose();
            try
            {
                await new CItemSerialHandler(log, sendDb, safe, noLimit).HandleAsync(Request(400), peer.Connection, token);
                throw new InvalidOperationException("send failure was swallowed");
            }
            catch (ObjectDisposedException) { }
            Assert(sendDb.Calls.Count == 1, "send failure does not allocate again");
        }

        string iniPath = Path.Combine(directory, "policy.ini");
        File.WriteAllText(iniPath, "[DataServerInfo]\nItemSerialLegacyZeroReply=1\n");
        Assert(!new DataServerOptions().ItemSerialLegacyZeroReply && DataServerOptions.Load(iniPath).ItemSerialLegacyZeroReply,
            "zero reply is explicitly opt-in through ini");
        Console.WriteLine("CROSS-SERVER SERIAL PASSED: real handler SQL branches + 80B TCP replies, zero policy, overflow, pet failure, DropLimit SQL/failures, cancellation, send failure");
    }

    private static byte[] Request(ushort item)
    {
        byte[] request = Enumerable.Range(0, 80).Select(i => (byte)(i + 1)).ToArray();
        request[0] = 0x38; request[5] = 0xF9; request[6] = 0; request[7] = 0; request[8] = 0x07; request[9] = 0;
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(1, 4), 80);
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(36, 2), item);
        request[74] = 10;
        return request;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Cross-server serial: " + message);
    }
}
