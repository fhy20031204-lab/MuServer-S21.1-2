using System.Buffers.Binary;
using System.Net.Sockets;
using System.Net;
using System.Data.Odbc;
using DS = MuServer.DataServer;
using GS = MuServer.GameServer;

namespace MuServer.CrossServer.Tests;

internal static partial class Program
{
    private static async Task CheckChatPersistence(string root)
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        CancellationToken ct = cancellation.Token;
        // The installed SQLite ODBC driver uses ANSI filenames. Keep its isolated
        // database under the ASCII temp root; logs remain in the requested workspace.
        string file = Path.Combine(Path.GetTempPath(), $"gs-chat-{Guid.NewGuid():N}.sqlite");
        File.WriteAllText(Path.Combine(root, "chat-sqlite-path.txt"), file);
        var factory = new SqliteFactory(file);
        using (var database = (OdbcConnection)factory.Create())
        {
            Exec(database, "CREATE TABLE BlockChat (Name TEXT, BlockIndex INTEGER, BlockName TEXT, CharacterIndex BIGINT)");
            Exec(database, "CREATE TABLE MultiPostList (name TEXT, status INTEGER, List1 BLOB, List2 TEXT, List3 BLOB, List4 BLOB, List5 BLOB)");
            Exec(database, "INSERT INTO MultiPostList VALUES ('Hero',1,X'01020304','AABBCCDD',NULL,NULL,NULL)");
        }
        using var log = new DS.ServerLog(Path.Combine(root, "chat-persistence-ds"));
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port, ct);
        using var peer = await listener.AcceptTcpClientAsync(ct); listener.Stop();
        var connection = new DS.ServerConnection(1, peer);
        var options = new DS.DataServerOptions { CaptureOnly = false };
        byte[] name = new byte[11]; "Blocked"u8.CopyTo(name);
        byte[] insert = GS.ChatDataServerProtocol.BuildBlockChatInsertRequest("Hero", 3, name, 1234567);
        await new DS.Handlers.CBlockChatHandler(1, log, factory, options).HandleAsync(insert, connection, ct);
        byte[] query = GS.ChatDataServerProtocol.BuildBlockChatReadRequest(23000, "Hero", 1234567);
        var read = new DS.Handlers.CBlockChatHandler(0, log, factory, options);
        await read.HandleAsync(query, connection, ct);
        byte[] list = await ReadChatDevsFrame(client.GetStream(), ct);
        Check(GS.ChatDataServerProtocol.TryParseBlockChatReply(list, out var parsed)
            && parsed.Session == 23000 && parsed.Rows.Count == 1 && parsed.Rows[0][0] == 3
            && parsed.Rows[0][1] == 'B', "GS block insert -> production ODBC DS -> GS read parser preserves identity/index/name");
        byte[] delete = GS.ChatDataServerProtocol.BuildBlockChatDeleteRequest("Hero", 3, 1234567);
        await new DS.Handlers.CBlockChatHandler(2, log, factory, options).HandleAsync(delete, connection, ct);
        await read.HandleAsync(query, connection, ct);
        list = await ReadChatDevsFrame(client.GetStream(), ct);
        Check(GS.ChatDataServerProtocol.TryParseBlockChatReply(list, out parsed) && parsed.Rows.Count == 0,
            "block deletion persists and the next read is empty");
        byte[] multiQuery = GS.ChatDataServerProtocol.BuildMultiPostReadRequest(23000, "Hero");
        await new DS.Handlers.CMultiPostListHandler(0x22, log, factory, options).HandleAsync(multiQuery, connection, ct);
        byte[] multi = await ReadChatDevsFrame(client.GetStream(), ct);
        Check(GS.ChatDataServerProtocol.TryParseMultiPostReply(multi, out var multiParsed)
            && multiParsed.Session == 23000 && multiParsed.Status == 1
            && multiParsed.Lists[0].AsSpan(0, 4).SequenceEqual(new byte[] { 1, 2, 3, 4 })
            && multiParsed.Lists[1].AsSpan(0, 4).SequenceEqual(new byte[] { 0xAA, 0xBB, 0xCC, 0xDD }),
            $"MultiPost SQL -> DS echo and typed/hex lists -> GS consumer parser: slot={multiParsed.Session}, status={multiParsed.Status}, data={Convert.ToHexString(multi.AsSpan(17, 4))}/{Convert.ToHexString(multi.AsSpan(77, 4))}");
        Console.WriteLine("PASS GS/DS chat persistence: production SQLite ODBC handlers, block insert/read/delete and MultiPost identity/list bytes");
    }

    private static async Task<byte[]> ReadChatDevsFrame(NetworkStream stream, CancellationToken ct)
    {
        byte[] header = new byte[10]; await stream.ReadExactlyAsync(header, ct);
        int length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(1));
        if (length is < 10 or > 65535) throw new InvalidDataException("Invalid DS frame size");
        byte[] frame = new byte[length]; header.CopyTo(frame, 0);
        await stream.ReadExactlyAsync(frame.AsMemory(10), ct);
        return frame;
    }

    private static async Task CheckNoticeRelay(string root)
    {
        using var log = new DS.ServerLog(Path.Combine(root, "notice-ds"));
        using var socket = new TcpClient();
        var connection = new DS.ServerConnection(1, socket);
        var sent = new List<byte[]>();
        var notice = new DS.Handlers.CGlobalNoticeHandler(log, new DS.DataServerOptions { CaptureOnly = false },
            (raw, head, sub, ct) =>
            {
                byte[] frame = raw.ToArray();
                frame[0] = 0x38; frame[5] = 0xF9; frame[6] = sub; frame[8] = head;
                BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1), frame.Length);
                sent.Add(frame); return Task.CompletedTask;
            });
        byte[] request = GS.NoticeProtocol.BuildGlobalNotice(21, "Relay");
        byte[] original = request.ToArray();
        await notice.HandleAsync(request, connection, CancellationToken.None);
        Check(sent.Count == 1 && sent[0].AsSpan().SequenceEqual(original)
            && request.AsSpan().SequenceEqual(original), "DS notice preserves server/type/text and does not mutate request");
        byte[] attachment = new byte[168];
        request.CopyTo(attachment, 0);
        BinaryPrimitives.WriteInt32LittleEndian(attachment.AsSpan(1), attachment.Length);
        BinaryPrimitives.WriteInt32LittleEndian(attachment.AsSpan(160), 4);
        "args"u8.CopyTo(attachment.AsSpan(164));
        await notice.HandleAsync(attachment, connection, CancellationToken.None);
        Check(sent.Count == 2 && sent[1].AsSpan().SequenceEqual(attachment), "DS notice preserves indexed argument bytes");
        BinaryPrimitives.WriteInt32LittleEndian(attachment.AsSpan(160), 5);
        await notice.HandleAsync(attachment, connection, CancellationToken.None);
        BinaryPrimitives.WriteInt32LittleEndian(attachment.AsSpan(160), -1);
        await notice.HandleAsync(attachment, connection, CancellationToken.None);
        BinaryPrimitives.WriteInt32LittleEndian(attachment.AsSpan(160), 2049);
        await notice.HandleAsync(attachment, connection, CancellationToken.None);
        Check(sent.Count == 2, "DS notice rejects truncated/negative/oversized attachment lengths");
        Console.WriteLine("PASS GS/DS notice relay: production builder -> production DS handler, routing key and attachment boundaries");
    }
}
