using System.Buffers.Binary;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Collections;
using MuServer.DataServer.Handlers;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer;

/// <summary>Handler-level regression coverage for the 2026-10-26 newly recovered request leaves.</summary>
internal static class SelfTestGap26Requests
{
    private static int _checks;

    public static async Task RunAsync()
    {
        _checks = 0;
        await VerifyCashShopQueryAsync().ConfigureAwait(false);
        await VerifyMuRummyWritesAsync().ConfigureAwait(false);
        await VerifyDirectedRelayAsync().ConfigureAwait(false);
        await VerifyUnknownHeadCounterAsync().ConfigureAwait(false);
        Console.WriteLine($"GAP26-REQUESTS PASSED ({_checks} assertions)");
    }

    private static async Task VerifyCashShopQueryAsync()
    {
        var row = new DataTable();
        row.Columns.Add("AccountID", typeof(string));   // 原版 SELECT * ⇒ 结果集是多列，按列名找 WCoinP
        row.Columns.Add("WCoinP", typeof(int));
        row.Rows.Add("acct", 7654321);
        var db = new Gap26ScriptDb(call => call.Kind == "reader" ? row : throw new InvalidOperationException("query-only handler wrote"));
        using var peer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        using var log = NewLog();
        byte[] request = CashRequest();
        var handler = new CCashShopSingleCurrencyQueryHandler(log, db, new DataServerOptions { CaptureOnly = false });
        await handler.HandleAsync(request, peer.Connection, CancellationToken.None).ConfigureAwait(false);
        byte[] response = await peer.ReadAsync(280, CancellationToken.None).ConfigureAwait(false);
        Check(db.Calls.Count == 1 && db.Calls[0].Kind == "reader" && db.Calls[0].Sql == "SELECT * FROM CashShopData WHERE AccountID=?",
            "0x18/07 issues one SELECT * and no writes (native :1959 projects every column)");
        Check(db.Calls[0].Values.SequenceEqual(new object?[] { "acct" }), "0x18/07 binds the request account string");
        Check(db.Calls[0].Types.SequenceEqual(new[] { DbType.String }), "0x18/07 binds AccountID as a string parameter");
        Check(response[6] == 0x07 && response[8] == 0x18 && BinaryPrimitives.ReadInt32LittleEndian(response.AsSpan(1, 4)) == 280,
            "0x18/07 returns a valid 280B DEVS frame");
        Check(response.AsSpan(10, 13).SequenceEqual(request.AsSpan(10, 13)) &&
              response.AsSpan(24, 252).SequenceEqual(request.AsSpan(24, 252)),
            "0x18/07 echoes [10..22] plus the whole [24..275] window byte-for-byte");
        // GAP26-A 的「改回必 RED」锚：请求 [260..275] 全非零 ⇒ 旧 236 字节拷贝（只到 [259]）必失败。
        Check(request.AsSpan(260, 16).IndexOfAnyExcept((byte)0) >= 0 &&
              response.AsSpan(260, 16).SequenceEqual(request.AsSpan(260, 16)),
            "0x18/07 echoes the native [260..275] tail (regression: 236-byte copy leaves it zero)");
        Check(BinaryPrimitives.ReadInt32LittleEndian(response.AsSpan(276, 4)) == 7654321,
            "0x18/07 writes WCoinP at [276..279]");

        // GAP26-B：结果集缺 WCoinP 列 ⇒ 原版列名扫描失败 ⇒ LABEL_263 ⇒ **-1**（不是 0）
        var missingColumn = new DataTable();
        missingColumn.Columns.Add("AccountID", typeof(string));
        missingColumn.Rows.Add("acct");
        using var missingPeer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        await new CCashShopSingleCurrencyQueryHandler(log,
                new Gap26ScriptDb(call => call.Kind == "reader" ? missingColumn : throw new InvalidOperationException("query-only handler wrote")),
                new DataServerOptions { CaptureOnly = false })
            .HandleAsync(request, missingPeer.Connection, CancellationToken.None).ConfigureAwait(false);
        byte[] missingFrame = await missingPeer.ReadAsync(280, CancellationToken.None).ConfigureAwait(false);
        Check(BinaryPrimitives.ReadInt32LittleEndian(missingFrame.AsSpan(276, 4)) == -1,
            "0x18/07 returns the native -1 sentinel when the result set has no WCoinP column");

        // 列存在但 NULL ⇒ 原版把空串喂 atoi ⇒ 0（与「缺列 = -1」必须区分开）
        var nullRow = new DataTable();
        nullRow.Columns.Add("WCoinP", typeof(int));
        nullRow.Rows.Add(DBNull.Value);
        using var nullPeer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        await new CCashShopSingleCurrencyQueryHandler(log,
                new Gap26ScriptDb(call => call.Kind == "reader" ? nullRow : throw new InvalidOperationException("query-only handler wrote")),
                new DataServerOptions { CaptureOnly = false })
            .HandleAsync(request, nullPeer.Connection, CancellationToken.None).ConfigureAwait(false);
        byte[] nullFrame = await nullPeer.ReadAsync(280, CancellationToken.None).ConfigureAwait(false);
        Check(BinaryPrimitives.ReadInt32LittleEndian(nullFrame.AsSpan(276, 4)) == 0,
            "0x18/07 maps a NULL WCoinP to 0 (native atoi of an empty string)");

        // 无行 ⇒ SQLFetch != 100 ⇒ 0
        var emptyRows = new DataTable();
        emptyRows.Columns.Add("WCoinP", typeof(int));
        using var emptyPeer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        await new CCashShopSingleCurrencyQueryHandler(log,
                new Gap26ScriptDb(call => call.Kind == "reader" ? emptyRows : throw new InvalidOperationException("query-only handler wrote")),
                new DataServerOptions { CaptureOnly = false })
            .HandleAsync(request, emptyPeer.Connection, CancellationToken.None).ConfigureAwait(false);
        byte[] emptyFrame = await emptyPeer.ReadAsync(280, CancellationToken.None).ConfigureAwait(false);
        Check(BinaryPrimitives.ReadInt32LittleEndian(emptyFrame.AsSpan(276, 4)) == 0,
            "0x18/07 keeps the zero-balance fallback when no row matches");

        var failingDb = new Gap26ScriptDb(_ => throw new InvalidOperationException("scripted SELECT failure"));
        using var errorPeer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        var errorHandler = new CCashShopSingleCurrencyQueryHandler(log, failingDb, new DataServerOptions { CaptureOnly = false });
        await errorHandler.HandleAsync(request, errorPeer.Connection, CancellationToken.None).ConfigureAwait(false);
        byte[] errorFrame = await errorPeer.ReadAsync(280, CancellationToken.None).ConfigureAwait(false);
        Check(BinaryPrimitives.ReadInt32LittleEndian(errorFrame.AsSpan(276, 4)) == 0,
            "0x18/07 SQL failure returns the original zero-balance fallback frame");

        var shortDb = new Gap26ScriptDb(_ => throw new InvalidOperationException("short request touched DB"));
        using var shortPeer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        var shortHandler = new CCashShopSingleCurrencyQueryHandler(log, shortDb, new DataServerOptions { CaptureOnly = false });
        // GAP26-C：原版读到 [275] ⇒ 275B 帧必须被长度门**干净拒收**（旧 RequestMinLength=260 会放过它，
        // 届时 BuildEcho 的 252B 拷贝会越界抛 ArgumentException —— 那也算 RED，但这里要的是显式断言）。
        bool rejectedCleanly = true;
        try
        {
            await shortHandler.HandleAsync(request.AsMemory(0, 275), shortPeer.Connection, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception)
        {
            rejectedCleanly = false;
        }
        Check(rejectedCleanly, "0x18/07 rejects a 275B frame without throwing (native reads through [275])");
        await AssertNoFrameAsync(shortPeer, "0x18/07 rejects a 275B frame with no reply").ConfigureAwait(false);
        Check(shortDb.OpenCount == 0, "0x18/07 truncated frame does not open DB");

        using var capturePeer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        var capture = new CCashShopSingleCurrencyQueryHandler(log, shortDb, new DataServerOptions { CaptureOnly = true });
        await capture.HandleAsync(request, capturePeer.Connection, CancellationToken.None).ConfigureAwait(false);
        await AssertNoFrameAsync(capturePeer, "0x18/07 capture-only has no reply").ConfigureAwait(false);
        Check(shortDb.OpenCount == 0, "0x18/07 capture-only does not open DB");

        using var cancelPeer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        using var canceled = new CancellationTokenSource(); canceled.Cancel();
        bool canceledPropagated = false;
        try { await handler.HandleAsync(request, cancelPeer.Connection, canceled.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { canceledPropagated = true; }
        Check(canceledPropagated && db.OpenCount == 1, "0x18/07 cancellation propagates without touching DB");
        await AssertNoFrameAsync(cancelPeer, "0x18/07 cancellation sends no reply").ConfigureAwait(false);

        using var midCancelPeer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        using var midCancellation = new CancellationTokenSource();
        var cancelDuringQuery = new Gap26ScriptDb(_ =>
        {
            midCancellation.Cancel();
            throw new OperationCanceledException(midCancellation.Token);
        });
        canceledPropagated = false;
        try
        {
            await new CCashShopSingleCurrencyQueryHandler(log, cancelDuringQuery, new DataServerOptions { CaptureOnly = false })
                .HandleAsync(request, midCancelPeer.Connection, midCancellation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { canceledPropagated = true; }
        Check(canceledPropagated && cancelDuringQuery.Calls.Count == 1,
            "0x18/07 cancellation raised during SQL propagates rather than becoming a zero-balance reply");
        await AssertNoFrameAsync(midCancelPeer, "0x18/07 SQL cancellation sends no reply").ConfigureAwait(false);
    }

    private static async Task VerifyMuRummyWritesAsync()
    {
        using var log = NewLog();
        foreach (byte sub in new byte[] { 0x31, 0x34 })
        {
            var db = new Gap26ScriptDb(call => call.Kind == "nonquery" ? 1 : throw new InvalidOperationException("unexpected reader"));
            using var peer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
            var handler = new CMuRummyCardUpdateHandler(sub, log, db, new DataServerOptions { CaptureOnly = false });
            byte[] request = MuRummyRequest();
            await handler.HandleAsync(request, peer.Connection, CancellationToken.None).ConfigureAwait(false);
            await AssertNoFrameAsync(peer, $"0x12/{sub:X2} update is write-only").ConfigureAwait(false);
            Check(db.Calls.Count == 1 && db.Calls[0].Sql == "UPDATE MuRummyCard SET Slot=?,Status=? WHERE Name=? AND Sequence=?",
                $"0x12/{sub:X2} executes the original single-card update");
            byte expectedStatus = request[sub == 0x31 ? 33 : 34];
            byte expectedSequence = request[sub == 0x31 ? 34 : 33];
            Check(db.Calls[0].Values.SequenceEqual(new object?[] { request[32], expectedStatus, "Char", expectedSequence }),
                $"0x12/{sub:X2} binds Slot/Status/Name/Sequence in original order");
            Check(db.Calls[0].Types.SequenceEqual(new[] { DbType.Byte, DbType.Byte, DbType.String, DbType.Byte }),
                $"0x12/{sub:X2} binds byte fields and character name using matching parameter types");

            var shortDb = new Gap26ScriptDb(_ => throw new InvalidOperationException("short packet touched DB"));
            using var shortPeer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
            var shortHandler = new CMuRummyCardUpdateHandler(sub, log, shortDb, new DataServerOptions { CaptureOnly = false });
            await shortHandler.HandleAsync(request.AsMemory(0, 34), shortPeer.Connection, CancellationToken.None).ConfigureAwait(false);
            await AssertNoFrameAsync(shortPeer, $"0x12/{sub:X2} short packet has no reply").ConfigureAwait(false);
            Check(shortDb.OpenCount == 0, $"0x12/{sub:X2} short packet does not open DB");

            using var capturePeer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
            await new CMuRummyCardUpdateHandler(sub, log, shortDb, new DataServerOptions { CaptureOnly = true })
                .HandleAsync(request, capturePeer.Connection, CancellationToken.None).ConfigureAwait(false);
            await AssertNoFrameAsync(capturePeer, $"0x12/{sub:X2} capture-only has no reply").ConfigureAwait(false);
            Check(shortDb.OpenCount == 0, $"0x12/{sub:X2} capture-only does not open DB");

            var errorDb = new Gap26ScriptDb(_ => throw new InvalidOperationException("scripted UPDATE failure"));
            using var errorPeer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
            await new CMuRummyCardUpdateHandler(sub, log, errorDb, new DataServerOptions { CaptureOnly = false })
                .HandleAsync(request, errorPeer.Connection, CancellationToken.None).ConfigureAwait(false);
            await AssertNoFrameAsync(errorPeer, $"0x12/{sub:X2} SQL failure sends no acknowledgment").ConfigureAwait(false);

            using var cancelPeer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
            using var canceled = new CancellationTokenSource(); canceled.Cancel();
            bool canceledPropagated = false;
            try { await handler.HandleAsync(request, cancelPeer.Connection, canceled.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { canceledPropagated = true; }
            Check(canceledPropagated && db.OpenCount == 1, $"0x12/{sub:X2} cancellation propagates without touching DB");
            await AssertNoFrameAsync(cancelPeer, $"0x12/{sub:X2} cancellation sends no acknowledgment").ConfigureAwait(false);

            using var midCancelPeer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
            using var midCancellation = new CancellationTokenSource();
            var cancelDuringUpdate = new Gap26ScriptDb(_ =>
            {
                midCancellation.Cancel();
                throw new OperationCanceledException(midCancellation.Token);
            });
            canceledPropagated = false;
            try
            {
                await new CMuRummyCardUpdateHandler(sub, log, cancelDuringUpdate, new DataServerOptions { CaptureOnly = false })
                    .HandleAsync(request, midCancelPeer.Connection, midCancellation.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { canceledPropagated = true; }
            Check(canceledPropagated && cancelDuringUpdate.Calls.Count == 1,
                $"0x12/{sub:X2} cancellation raised during UPDATE propagates");
            await AssertNoFrameAsync(midCancelPeer, $"0x12/{sub:X2} SQL cancellation sends no acknowledgment").ConfigureAwait(false);
        }
    }

    private static async Task VerifyDirectedRelayAsync()
    {
        using var log = NewLog();
        using var source = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        using var target = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        byte[] request = RelayRequest();
        CMuHelperPlusDirectedRelayHandler.SendToServerCodeDelegate sendToTarget = async (frame, head, sub, code, ct) =>
        {
            Check(head == 0x17 && sub == 0x33 && code == 0x1234, "0x17/33 resolves the requested GS server code");
            await target.Connection.SendFrameAsDevsAsync(frame, head, sub, ct).ConfigureAwait(false);
            return true;
        };
        var handler = new CMuHelperPlusDirectedRelayHandler(log, new DataServerOptions { CaptureOnly = false }, code => code == 0x1234, sendToTarget, id => id == source.Connection.Id ? 7 : null);
        await handler.HandleAsync(request, source.Connection, CancellationToken.None).ConfigureAwait(false);
        byte[] targeted = await target.ReadAsync(40, CancellationToken.None).ConfigureAwait(false);
        Check(targeted[6] == 0x33 && targeted[8] == 0x17 && targeted[10] == 1,
            "0x17/33 target branch emits the original 40B notification with target-found flag");
        Check(BinaryPrimitives.ReadInt32LittleEndian(targeted.AsSpan(24, 4)) == 7,
            "0x17/33 target frame includes the source slot index");
        Check(targeted.AsSpan(11, 7).SequenceEqual(request.AsSpan(10, 7)) &&
              targeted.AsSpan(18, 4).SequenceEqual(request.AsSpan(17, 4)),
            "0x17/33 target frame preserves the two overlapping request copies");
        Check(targeted.AsSpan(28, 4).SequenceEqual(request.AsSpan(24, 4)) &&
              targeted.AsSpan(32, 6).SequenceEqual(request.AsSpan(32, 6)),
            "0x17/33 target frame preserves its remaining request fields");
        await AssertNoFrameAsync(source, "0x17/33 successful target relay does not also reply to source").ConfigureAwait(false);

        using var fallbackSource = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        int missingSendCalls = 0;
        var missing = new CMuHelperPlusDirectedRelayHandler(log, new DataServerOptions { CaptureOnly = false },
            _ => false, (_, _, _, _, _) => { missingSendCalls++; return Task.FromResult(false); }, id => id == fallbackSource.Connection.Id ? 9 : null);
        await missing.HandleAsync(request, fallbackSource.Connection, CancellationToken.None).ConfigureAwait(false);
        byte[] fallback = await fallbackSource.ReadAsync(40, CancellationToken.None).ConfigureAwait(false);
        Check(fallback[10] == 0 && BinaryPrimitives.ReadInt32LittleEndian(fallback.AsSpan(24, 4)) == 9,
            "0x17/33 missing-target branch falls back to source GS and clears flag");
        Check(missingSendCalls == 0, "0x17/33 missing-target branch does not attempt a target send");

        using var failedTargetSource = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        int attemptedTargetSends = 0;
        var failedTarget = new CMuHelperPlusDirectedRelayHandler(log, new DataServerOptions { CaptureOnly = false },
            _ => true, (_, _, _, _, _) => { attemptedTargetSends++; return Task.FromResult(false); },
            id => id == failedTargetSource.Connection.Id ? 10 : null);
        await failedTarget.HandleAsync(request, failedTargetSource.Connection, CancellationToken.None).ConfigureAwait(false);
        await AssertNoFrameAsync(failedTargetSource, "0x17/33 failed send to resolved target is not misrouted to source").ConfigureAwait(false);
        Check(attemptedTargetSends == 1, "0x17/33 resolved target is attempted once even when transport reports failure");

        using var shortPeer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        int routeCalls = 0;
        var shortHandler = new CMuHelperPlusDirectedRelayHandler(log, new DataServerOptions { CaptureOnly = false },
            _ => true, (_, _, _, _, _) => { routeCalls++; return Task.FromResult(true); }, _ => 0);
        await shortHandler.HandleAsync(request.AsMemory(0, 37), shortPeer.Connection, CancellationToken.None).ConfigureAwait(false);
        await AssertNoFrameAsync(shortPeer, "0x17/33 short packet has no relay or reply").ConfigureAwait(false);
        Check(routeCalls == 0, "0x17/33 short packet does not invoke route");

        using var capturePeer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        await new CMuHelperPlusDirectedRelayHandler(log, new DataServerOptions { CaptureOnly = true },
            _ => true, (_, _, _, _, _) => { routeCalls++; return Task.FromResult(true); }, _ => 0)
            .HandleAsync(request, capturePeer.Connection, CancellationToken.None).ConfigureAwait(false);
        await AssertNoFrameAsync(capturePeer, "0x17/33 capture-only has no relay").ConfigureAwait(false);
        Check(routeCalls == 0, "0x17/33 capture-only does not invoke route");
    }

    private static byte[] CashRequest()
    {
        // 280B 请求：原版回帧整段回显 [24..275]，其中 [260..275] 在真实 GS 帧里通常非零
        // ⇒ 台架必须造非零值，否则 GAP26-A「漏回显 16B」的断言形同虚设。
        var req = new byte[280];
        for (int i = 10; i < req.Length; i++) req[i] = (byte)(i & 0xFF);
        Array.Clear(req, 12, 8);
        Encoding.ASCII.GetBytes("acct").CopyTo(req, 12);
        return req;
    }

    private static async Task VerifyUnknownHeadCounterAsync()
    {
        using var log = NewLog();
        using var peer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        var handler = new CUnknownHeadCounterHandler();
        // 计数器是**进程级**（原版 qword_1401B6550 是模块全局）⇒ 断言用基线差值，不用绝对值。
        long baseline = CUnknownHeadCounterHandler.Count;

        await handler.HandleAsync(UnknownHeadFrame(0xFE), peer.Connection, CancellationToken.None).ConfigureAwait(false);
        await handler.HandleAsync(UnknownHeadFrame(0xFF), peer.Connection, CancellationToken.None).ConfigureAwait(false);
        Check(CUnknownHeadCounterHandler.Count - baseline == 2,
            "0xFF/FE and 0xFF/FF both increment the native counter (qword_1401B6550)");

        await handler.HandleAsync(UnknownHeadFrame(0x01), peer.Connection, CancellationToken.None).ConfigureAwait(false);
        Check(CUnknownHeadCounterHandler.Count - baseline == 2,
            "0xFF with any other sub stays uncounted (native returns 1 without counting)");

        await handler.HandleAsync(RelayRequest(), peer.Connection, CancellationToken.None).ConfigureAwait(false);
        Check(CUnknownHeadCounterHandler.Count - baseline == 2, "non-0xFF heads never touch the counter");

        await AssertNoFrameAsync(peer, "0xFF frames never produce a reply").ConfigureAwait(false);
    }

    private static byte[] UnknownHeadFrame(byte sub)
    {
        var frame = new byte[12];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), frame.Length);
        frame[5] = 0xF9;
        frame[6] = sub;      // DEVS 判别字节（非 0xE0 族读 [6]）
        frame[8] = 0xFF;     // head
        return frame;
    }

    private static byte[] MuRummyRequest()
    {
        var req = new byte[35];
        Encoding.ASCII.GetBytes("Char").CopyTo(req, 21);
        req[25] = 0;
        req[32] = 0xA2;
        req[33] = 0xB3;
        req[34] = 0xC4;
        return req;
    }

    private static byte[] RelayRequest()
    {
        var req = Enumerable.Range(0, 38).Select(i => (byte)(0x40 + i)).ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(req.AsSpan(28, 2), 0x1234);
        return req;
    }

    private static async Task AssertNoFrameAsync(CrossServerTestPeer peer, string message)
    {
        // Bounded even if a broken handler or test peer unexpectedly blocks elsewhere.
        await Task.Delay(TimeSpan.FromMilliseconds(100)).ConfigureAwait(false);
        Check(!peer.Client.GetStream().DataAvailable, message);
    }

    private static ServerLog NewLog() => new(Path.Combine(Path.GetTempPath(), "DataServer.Gap26", Guid.NewGuid().ToString("N")));

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("GAP26-REQUESTS: " + message);
        _checks++;
    }
}

/// <summary>Portable scripted IDbConnectionFactory for this test file; it does not instantiate an ODBC provider.</summary>
internal sealed class Gap26ScriptDb : IDbConnectionFactory
{
    internal sealed record Call(string Kind, string Sql, object?[] Values, DbType[] Types);
    private readonly Func<Call, object?> _script;
    public List<Call> Calls { get; } = new();
    public List<CancellationToken> NonQueryTokens { get; } = new();
    public int OpenCount { get; private set; }
    public int BeginTransactionCount { get; private set; }
    public int CommitCount { get; private set; }
    public int TransactionDisposeCount { get; private set; }
    public string ConnectionString => "gap26-script://memory";
    public bool IsAvailable => true;
    public Gap26ScriptDb(Func<Call, object?> script) => _script = script;
    public IDbConnection Create() { OpenCount++; return new Connection(this); }
    private object? Execute(string kind, Command command)
    {
        var call = new Call(kind, command.CommandText,
            command.Parameters.Cast<DbParameter>().Select(p => p.Value).ToArray(),
            command.Parameters.Cast<DbParameter>().Select(p => p.DbType).ToArray());
        Calls.Add(call);
        return _script(call);
    }

    private sealed class Connection(Gap26ScriptDb owner) : DbConnection
    {
        [AllowNull]
        public override string ConnectionString { get; set; } = "gap26-script://memory";
        public override string Database => "memory";
        public override string DataSource => "memory";
        public override string ServerVersion => "1";
        public override ConnectionState State => ConnectionState.Open;
        public override void ChangeDatabase(string databaseName) => throw new NotSupportedException();
        public override void Close() { }
        public override void Open() { }
        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
        {
            owner.BeginTransactionCount++;
            return new Tx(owner, this, isolationLevel);
        }
        protected override DbCommand CreateDbCommand() => new Command(owner) { Connection = this };
    }

    private sealed class Tx(Gap26ScriptDb owner, DbConnection connection, IsolationLevel level) : DbTransaction
    {
        public override IsolationLevel IsolationLevel => level;
        protected override DbConnection DbConnection => connection;
        public override void Commit() => owner.CommitCount++;
        public override void Rollback() { }
        protected override void Dispose(bool disposing)
        {
            if (disposing) owner.TransactionDisposeCount++;
            base.Dispose(disposing);
        }
    }

    private sealed class Command(Gap26ScriptDb owner) : DbCommand
    {
        private readonly Parameters _parameters = new();
        [AllowNull]
        public override string CommandText { get; set; } = string.Empty;
        public override int CommandTimeout { get; set; }
        public override CommandType CommandType { get; set; }
        public override bool DesignTimeVisible { get; set; }
        public override UpdateRowSource UpdatedRowSource { get; set; }
        protected override DbConnection? DbConnection { get; set; }
        protected override DbTransaction? DbTransaction { get; set; }
        protected override DbParameterCollection DbParameterCollection => _parameters;
        public override void Cancel() { }
        public override void Prepare() { }
        protected override DbParameter CreateDbParameter() => new Parameter();
        public override object? ExecuteScalar() => owner.Execute("scalar", this);
        public override int ExecuteNonQuery() => Convert.ToInt32(owner.Execute("nonquery", this));
        public override Task<int> ExecuteNonQueryAsync(CancellationToken cancellationToken)
        {
            owner.NonQueryTokens.Add(cancellationToken);
            return Task.FromResult(ExecuteNonQuery());
        }
        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => owner.Execute("reader", this) switch
        {
            DataTable table => table.CreateDataReader(),
            DbDataReader reader => reader,
            _ => throw new InvalidOperationException("Script must return DataTable or DbDataReader"),
        };
    }

    private sealed class Parameter : DbParameter
    {
        public override DbType DbType { get; set; }
        public override ParameterDirection Direction { get; set; } = ParameterDirection.Input;
        public override bool IsNullable { get; set; }
        [AllowNull]
        public override string ParameterName { get; set; } = string.Empty;
        [AllowNull]
        public override string SourceColumn { get; set; } = string.Empty;
        public override object? Value { get; set; }
        public override bool SourceColumnNullMapping { get; set; }
        public override int Size { get; set; }
        public override void ResetDbType() { }
    }

    private sealed class Parameters : DbParameterCollection
    {
        private readonly List<DbParameter> _items = new();
        public override int Count => _items.Count;
        public override object SyncRoot => ((ICollection)_items).SyncRoot;
        public override int Add(object value) { _items.Add((DbParameter)value); return _items.Count - 1; }
        public override void AddRange(Array values) { foreach (object value in values) Add(value); }
        public override void Clear() => _items.Clear();
        public override bool Contains(object value) => _items.Contains((DbParameter)value);
        public override bool Contains(string value) => IndexOf(value) >= 0;
        public override void CopyTo(Array array, int index) => ((ICollection)_items).CopyTo(array, index);
        public override IEnumerator GetEnumerator() => _items.GetEnumerator();
        public override int IndexOf(object value) => _items.IndexOf((DbParameter)value);
        public override int IndexOf(string value) => _items.FindIndex(p => p.ParameterName == value);
        public override void Insert(int index, object value) => _items.Insert(index, (DbParameter)value);
        public override void Remove(object value) => _items.Remove((DbParameter)value);
        public override void RemoveAt(int index) => _items.RemoveAt(index);
        public override void RemoveAt(string value) => RemoveAt(IndexOf(value));
        protected override DbParameter GetParameter(int index) => _items[index];
        protected override DbParameter GetParameter(string value) => _items[IndexOf(value)];
        protected override void SetParameter(int index, DbParameter value) => _items[index] = value;
        protected override void SetParameter(string value, DbParameter parameter) => _items[IndexOf(value)] = parameter;
    }
}
