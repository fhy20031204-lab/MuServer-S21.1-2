using System.Buffers.Binary;
using System.Data;
using MuServer.DataServer.Handlers;

namespace MuServer.DataServer;

/// <summary>真实 Quest handler 路径自检入口；不连接真实 SQL，调用方可单独运行 <see cref="RunAsync"/>。</summary>
internal static class SelfTestCrossServerQuest
{
    public static async Task RunAsync()
    {
        await VerifyReadRoundTripAsync().ConfigureAwait(false);
        await VerifyReadFallbacksAsync().ConfigureAwait(false);
        await VerifyInsertAndUpdateAsync().ConfigureAwait(false);
        await VerifySaveThenReadBackAsync().ConfigureAwait(false);
        await VerifySelectFailureStopsSaveAsync().ConfigureAwait(false);
        await VerifyRowCountSemanticsAsync().ConfigureAwait(false);
        await VerifyWriteFailureIsNotAcknowledgedAsync().ConfigureAwait(false);
        await VerifyCancellationPropagatesAsync().ConfigureAwait(false);
    }

    private static async Task VerifyReadFallbacksAsync()
    {
        foreach (string scenario in new[] { "no row", "SQL failure", "conversion failure" })
        {
            var db = new CrossServerTestDb(_ => scenario switch
            {
                "no row" => EmptyQuestRow(),
                "SQL failure" => throw new InvalidOperationException("scripted read failure"),
                "conversion failure" => BuildQuestRow(corrupt: true),
                _ => throw new InvalidOperationException("unknown scenario")
            });
            using var peer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
            using var log = NewLog();
            var handler = new CQuestHandler(log, db, new DataServerOptions { CaptureOnly = false });
            await handler.HandleAsync(BuildReadRequest(), peer.Connection, CancellationToken.None).ConfigureAwait(false);
            byte[] response = await peer.ReadAsync(88, CancellationToken.None).ConfigureAwait(false);
            Check(ReadI32(response, 44) == -1, $"{scenario}: fallback QuestIndex is fully initialized");
            for (int i = 0; i < 5; i++)
            {
                Check(ReadI32(response, 48 + i * 4) == -1, $"{scenario}: monster slot {i + 1} falls back to -1");
                Check(ReadI32(response, 68 + i * 4) == 0, $"{scenario}: kill slot {i + 1} falls back to zero");
            }
        }
    }

    private static async Task VerifyReadRoundTripAsync()
    {
        var row = new DataTable();
        row.Columns.Add("QuestIndex", typeof(int));
        for (int i = 1; i <= 5; i++)
        {
            row.Columns.Add($"MonsterClass{i}", typeof(int));
            row.Columns.Add($"KillCount{i}", typeof(int));
        }
        row.Rows.Add(71, 101, 11, 102, 12, 103, 13, 104, 14, 105, 15);
        var db = new CrossServerTestDb(_ => row);
        byte[] request = new byte[56];
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(10, 2), 7); // legacy echo, independent of stored QuestIndex
        for (int i = 12; i < 43; i++) request[i] = (byte)(i ^ 0x5A);
        BinaryPrimitives.WriteInt64LittleEndian(request.AsSpan(48, 8), 0x1122334455667788);

        using var peer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        using var log = NewLog();
        var handler = new CQuestHandler(log, db, new DataServerOptions { CaptureOnly = false });
        await handler.HandleAsync(request, peer.Connection, CancellationToken.None).ConfigureAwait(false);
        byte[] response = await peer.ReadAsync(88, CancellationToken.None).ConfigureAwait(false);

        Check(db.Calls.Count == 1 && db.Calls[0].Kind == "reader", "quest read executes one SELECT");
        Check(db.Calls[0].Sql.Contains("WHERE CharacterIndex=?", StringComparison.Ordinal) &&
            !db.Calls[0].Sql.Contains("QuestIndex=?", StringComparison.Ordinal), "read selects by character identity only");
        Check(Convert.ToInt64(db.Calls[0].Values.Single()) == 0x1122334455667788, "read identity is i64 at request offset 48");
        Check(response.Length == 88 && response[8] == 0x0C && response[6] == 0, "read response is 88B 0x0C/00");
        Check(response.AsSpan(10, 13).SequenceEqual(request.AsSpan(10, 13)) &&
            response.AsSpan(24, 19).SequenceEqual(request.AsSpan(24, 19)), "read response echoes request identity fields");
        Check(ReadI32(response, 44) == 71, "stored quest index returned");
        for (int i = 0; i < 5; i++)
        {
            Check(ReadI32(response, 48 + i * 4) == 101 + i, $"monster slot {i + 1} returned");
            Check(ReadI32(response, 68 + i * 4) == 11 + i, $"kill count slot {i + 1} returned");
        }
    }

    private static async Task VerifyInsertAndUpdateAsync()
    {
        byte[] request = BuildSaveRequest();
        var db = new CrossServerTestDb(call => call.Kind switch
        {
            "reader" => EmptyTable(),
            "nonquery" => 1,
            _ => throw new InvalidOperationException($"unexpected command {call.Kind}")
        });
        using var log = NewLog();
        var handler = new CQuestKillCountSaveHandler(log, db, new DataServerOptions { CaptureOnly = false });
        using (var peer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false))
        {
            await handler.HandleAsync(request, peer.Connection, CancellationToken.None).ConfigureAwait(false);
            Check(!peer.Client.GetStream().DataAvailable, "save emits no response frame");
        }
        Check(db.Calls.Count == 2 && db.Calls[1].Sql.StartsWith("INSERT INTO QuestKillCount", StringComparison.Ordinal), "missing character inserts");
        Check(db.TransactionsBegun == 1 && db.TransactionsCommitted == 1 && db.Calls.All(call => call.InTransaction),
            "insert existence probe and write share a committed transaction");
        Check(Convert.ToInt64(db.Calls[0].Values.Single()) == 0x0102030405060708, "save lookup uses character i64 at offset 80");
        Check(db.Calls[1].Values.Length == 13 && Convert.ToInt32(db.Calls[1].Values[1]) == 71 &&
            Convert.ToInt32(db.Calls[1].Values[11]) == 25, "insert persists quest and all five class/count pairs");

        db = new CrossServerTestDb(call => call.Kind switch
        {
            "reader" => OneNameRow(),
            "nonquery" => 1,
            _ => throw new InvalidOperationException($"unexpected command {call.Kind}")
        });
        handler = new CQuestKillCountSaveHandler(log, db, new DataServerOptions { CaptureOnly = false });
        using (var peer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false))
        {
            await handler.HandleAsync(request, peer.Connection, CancellationToken.None).ConfigureAwait(false);
            Check(!peer.Client.GetStream().DataAvailable, "update emits no response frame");
        }
        Check(db.Calls.Count == 2 && db.Calls[1].Sql.StartsWith("UPDATE QuestKillCount", StringComparison.Ordinal), "existing character updates");
        Check(db.TransactionsBegun == 1 && db.TransactionsCommitted == 1 && db.Calls.All(call => call.InTransaction),
            "update existence probe and write share a committed transaction");
        Check(db.Calls[1].Values.Length == 12 && Convert.ToInt64(db.Calls[1].Values[11]) == 0x0102030405060708,
            "update is scoped to the same character identity");
    }

    private static async Task VerifySelectFailureStopsSaveAsync()
    {
        var db = new CrossServerTestDb(call => throw new InvalidOperationException("scripted select failure"));
        using var log = NewLog();
        var handler = new CQuestKillCountSaveHandler(log, db, new DataServerOptions { CaptureOnly = false });
        using var peer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        await handler.HandleAsync(BuildSaveRequest(), peer.Connection, CancellationToken.None).ConfigureAwait(false);
        Check(db.Calls.Count == 1 && db.Calls[0].Kind == "reader" && db.TransactionsRolledBack == 1,
            "failed existence query does not issue an optimistic insert/update and rolls back");
    }

    private static async Task VerifySaveThenReadBackAsync()
    {
        var storage = new QuestKillCountState();
        var db = new CrossServerTestDb(storage.Execute);
        byte[] save = BuildSaveRequest();
        using var log = NewLog();
        var saveHandler = new CQuestKillCountSaveHandler(log, db, new DataServerOptions { CaptureOnly = false });
        using (var peer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false))
            await saveHandler.HandleAsync(save, peer.Connection, CancellationToken.None).ConfigureAwait(false);

        var readHandler = new CQuestHandler(log, db, new DataServerOptions { CaptureOnly = false });
        using (var peer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false))
        {
            await readHandler.HandleAsync(BuildReadRequest(), peer.Connection, CancellationToken.None).ConfigureAwait(false);
            byte[] response = await peer.ReadAsync(88, CancellationToken.None).ConfigureAwait(false);
            Check(ReadI32(response, 44) == 71, "same character reads back saved quest index");
            for (int i = 0; i < 5; i++)
            {
                Check(ReadI32(response, 48 + i * 4) == 101 + i, $"same character reads back saved monster slot {i + 1}");
                Check(ReadI32(response, 68 + i * 4) == 21 + i, $"same character reads back saved kill count {i + 1}");
            }
        }
        Check(db.Calls.Count == 3 && db.TransactionsCommitted == 1 &&
            Convert.ToInt64(db.Calls[0].Values.Single()) == Convert.ToInt64(db.Calls[1].Values[12]) &&
            Convert.ToInt64(db.Calls[2].Values.Single()) == Convert.ToInt64(db.Calls[1].Values[12]),
            "save probe, insert, and later read use the same CharacterIndex");
    }

    private static async Task VerifyCancellationPropagatesAsync()
    {
        var db = new CrossServerTestDb(_ => throw new OperationCanceledException("scripted cancellation"));
        using var log = NewLog();
        var handler = new CQuestKillCountSaveHandler(log, db, new DataServerOptions { CaptureOnly = false });
        using var peer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        bool canceled = false;
        try { await handler.HandleAsync(BuildSaveRequest(), peer.Connection, new CancellationToken(canceled: true)).ConfigureAwait(false); }
        catch (OperationCanceledException) { canceled = true; }
        Check(canceled && db.Calls.Count == 0 && db.OpenCount == 0,
            "pre-canceled save exits before opening SQL");
        canceled = false;
        try { await handler.HandleAsync(BuildSaveRequest(), peer.Connection, CancellationToken.None).ConfigureAwait(false); }
        catch (OperationCanceledException) { canceled = true; }
        Check(canceled && db.Calls.Count == 1 && db.TransactionsBegun == 1 && db.TransactionsRolledBack == 1,
            "cancellation during SQL rolls its transaction back");
    }

    private static async Task VerifyWriteFailureIsNotAcknowledgedAsync()
    {
        var db = new CrossServerTestDb(call => call.Kind switch
        {
            "reader" => EmptyTable(),
            "nonquery" => throw new InvalidOperationException("scripted write failure"),
            _ => throw new InvalidOperationException($"unexpected command {call.Kind}")
        });
        using var peer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        using var log = NewLog();
        var handler = new CQuestKillCountSaveHandler(log, db, new DataServerOptions { CaptureOnly = false });
        await handler.HandleAsync(BuildSaveRequest(), peer.Connection, CancellationToken.None).ConfigureAwait(false);
        Check(db.Calls.Count == 2 && !peer.Client.GetStream().DataAvailable,
            "failed INSERT emits no success acknowledgement");
    }

    private static async Task VerifyRowCountSemanticsAsync()
    {
        var noCountDb = new CrossServerTestDb(call => call.Kind switch
        {
            "reader" => EmptyTable(),
            "nonquery" => -1,
            _ => throw new InvalidOperationException($"unexpected command {call.Kind}")
        });
        using var log = NewLog();
        using (var peer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false))
        {
            var handler = new CQuestKillCountSaveHandler(log, noCountDb, new DataServerOptions { CaptureOnly = false });
            await handler.HandleAsync(BuildSaveRequest(), peer.Connection, CancellationToken.None).ConfigureAwait(false);
            Check(!peer.Client.GetStream().DataAvailable, "NOCOUNT save remains write-only");
        }
        Check(noCountDb.TransactionsCommitted == 1, "unknown row count -1 commits the completed SQL write");

        var zeroDb = new CrossServerTestDb(call => call.Kind switch
        {
            "reader" => EmptyTable(),
            "nonquery" => 0,
            _ => throw new InvalidOperationException($"unexpected command {call.Kind}")
        });
        using (var peer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false))
        {
            var handler = new CQuestKillCountSaveHandler(log, zeroDb, new DataServerOptions { CaptureOnly = false });
            await handler.HandleAsync(BuildSaveRequest(), peer.Connection, CancellationToken.None).ConfigureAwait(false);
            Check(!peer.Client.GetStream().DataAvailable, "zero-row save emits no acknowledgement");
        }
        Check(zeroDb.TransactionsRolledBack == 1 && zeroDb.TransactionsCommitted == 0,
            "known zero affected rows are rolled back as an unconfirmed save");
    }

    private static byte[] BuildSaveRequest()
    {
        var b = new byte[88];
        b[6] = 0x30;
        System.Text.Encoding.ASCII.GetBytes("QuestHero").CopyTo(b, 23);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(36, 4), 71);
        for (int i = 0; i < 5; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(40 + i * 4, 4), 101 + i);
            BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(60 + i * 4, 4), 21 + i);
        }
        BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(80, 8), 0x0102030405060708);
        return b;
    }

    private static byte[] BuildReadRequest()
    {
        var b = new byte[56];
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(10, 2), 71);
        BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(48, 8), 0x0102030405060708);
        return b;
    }

    private static DataTable EmptyTable() => new();
    private static DataTable EmptyQuestRow() => BuildQuestTable();
    private static DataTable BuildQuestRow(bool corrupt = false, int questIndex = 71, int[]? monsters = null, int[]? kills = null)
    {
        monsters ??= new[] { 101, 102, 103, 104, 105 };
        kills ??= new[] { 21, 22, 23, 24, 25 };
        DataTable table = BuildQuestTable();
        object[] values = new object[11];
        values[0] = questIndex;
        for (int i = 0; i < 5; i++)
        {
            values[1 + i * 2] = monsters[i];
            values[2 + i * 2] = corrupt && i == 2 ? "not-an-integer" : kills[i];
        }
        table.Rows.Add(values);
        return table;
    }

    private static DataTable BuildQuestTable()
    {
        var table = new DataTable();
        table.Columns.Add("QuestIndex", typeof(object));
        for (int i = 1; i <= 5; i++)
        {
            table.Columns.Add($"MonsterClass{i}", typeof(object));
            table.Columns.Add($"KillCount{i}", typeof(object));
        }
        return table;
    }
    private static DataTable OneNameRow()
    {
        var table = new DataTable();
        table.Columns.Add("Name", typeof(string));
        table.Rows.Add("QuestHero");
        return table;
    }

    private static int ReadI32(byte[] b, int offset) => BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(offset, 4));
    private static ServerLog NewLog() => new(Path.Combine(Path.GetTempPath(), "MuServer-QuestSelfTest"));
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException("Cross-server quest self-test failed: " + message);
    }

    private sealed class QuestKillCountState
    {
        private string? _name;
        private long _characterIndex;
        private int _questIndex;
        private readonly int[] _monsters = new int[5];
        private readonly int[] _kills = new int[5];

        public object? Execute(CrossServerTestDb.Call call)
        {
            if (call.Sql.StartsWith("SELECT Name FROM QuestKillCount", StringComparison.Ordinal))
            {
                var table = new DataTable();
                table.Columns.Add("Name", typeof(string));
                if (_name is not null && _characterIndex == Convert.ToInt64(call.Values[0])) table.Rows.Add(_name);
                return table;
            }
            if (call.Sql.StartsWith("SELECT * FROM QuestKillCount", StringComparison.Ordinal))
            {
                long requested = Convert.ToInt64(call.Values[0]);
                return _name is not null && _characterIndex == requested
                    ? BuildQuestRow(questIndex: _questIndex, monsters: _monsters, kills: _kills)
                    : EmptyQuestRow();
            }
            if (call.Sql.StartsWith("INSERT INTO QuestKillCount", StringComparison.Ordinal))
            {
                _name = Convert.ToString(call.Values[0]);
                _questIndex = Convert.ToInt32(call.Values[1]);
                _characterIndex = Convert.ToInt64(call.Values[12]);
                for (int i = 0; i < 5; i++)
                {
                    _monsters[i] = Convert.ToInt32(call.Values[2 + i * 2]);
                    _kills[i] = Convert.ToInt32(call.Values[3 + i * 2]);
                }
                return 1;
            }
            if (call.Sql.StartsWith("UPDATE QuestKillCount", StringComparison.Ordinal))
            {
                _questIndex = Convert.ToInt32(call.Values[0]);
                _characterIndex = Convert.ToInt64(call.Values[11]);
                for (int i = 0; i < 5; i++)
                {
                    _monsters[i] = Convert.ToInt32(call.Values[1 + i * 2]);
                    _kills[i] = Convert.ToInt32(call.Values[2 + i * 2]);
                }
                return 1;
            }
            throw new InvalidOperationException("Unexpected scripted SQL: " + call.Sql);
        }
    }

}
