using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using System.Text;
using DS = MuServer.DataServer;

namespace MuServer.CrossServer.Tests;

internal static partial class Program
{
    /// <summary>
    /// Live-DB 0xF2 death-exp recovery round-trip (DS27-04). Writes exactly one dedicated
    /// CharacterIndex and deletes it in finally; requires an explicit --config path.
    /// </summary>
    internal static async Task<int> RunDsLive0F2(string configPath)
    {
        string full = Path.GetFullPath(configPath);
        if (!File.Exists(full))
        {
            Console.Error.WriteLine($"config not found: {full}");
            return 2;
        }
        DS.DataServerOptions options = DS.DataServerOptions.Load(full) with { CaptureOnly = false };
        Console.WriteLine($"LIVE 0F2 TARGET database={options.Database} server={options.DbServer}");
        const long characterIndex = 270099;
        const string account = "DS27LIVE";
        const string name = "DS27LIVE";

        static byte[] BuildWrite(long index, int cnt, long lastTime, byte fill)
        {
            byte[] req = new byte[232];
            req[0] = 0x38; BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(1, 4), req.Length);
            req[5] = 0xF9; req[6] = 0x06; req[8] = 0xF2;
            Encoding.GetEncoding("GBK").GetBytes(account).CopyTo(req, 12);
            Encoding.GetEncoding("GBK").GetBytes(name).CopyTo(req, 32);
            BinaryPrimitives.WriteInt64LittleEndian(req.AsSpan(48, 8), index);
            BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(56, 4), cnt);
            BinaryPrimitives.WriteInt64LittleEndian(req.AsSpan(64, 8), lastTime);
            Array.Fill(req, fill, 72, 160);
            return req;
        }

        static byte[] BuildRead(long index)
        {
            byte[] req = new byte[56];
            req[0] = 0x38; BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(1, 4), req.Length);
            req[5] = 0xF9; req[6] = 0x05; req[8] = 0xF2;
            BinaryPrimitives.WriteInt64LittleEndian(req.AsSpan(48, 8), index);
            return req;
        }

        var factory = new DS.Repositories.SqlConnectionFactory(options);
        using var log = new DS.ServerLog(Path.Combine(Path.GetTempPath(), "DataServer.Live0F2", Guid.NewGuid().ToString("N")));
        var handler = new DS.Handlers.CMonsterSoulConverterHandler(log, factory, options);

        async Task CleanupAsync()
        {
            using var conn = (OdbcConnection)factory.Create();
            using var cmd = conn.CreateCommand();
            cmd.CommandTimeout = 15;
            cmd.CommandText = "DELETE FROM dbo.DeathExpRecovery WHERE CharacterIndex=?";
            cmd.Parameters.Add("@c", OdbcType.BigInt).Value = characterIndex;
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        async Task<byte[]> RoundTripAsync(byte[] request)
        {
            using var peer = await DS.CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
            await handler.HandleAsync(request, peer.Connection, CancellationToken.None).ConfigureAwait(false);
            return await peer.ReadAsync(208, CancellationToken.None).ConfigureAwait(false);
        }

        try
        {
            await CleanupAsync().ConfigureAwait(false);

            byte[] absent = await RoundTripAsync(BuildRead(characterIndex)).ConfigureAwait(false);
            if (absent[32] != 1)
                throw new InvalidOperationException("0xF2/0x05 absent-row flag is not 1; the live table may be missing.");

            using (var peer = await DS.CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false))
                await handler.HandleAsync(BuildWrite(characterIndex, 3, 1700000000, 0x41), peer.Connection, CancellationToken.None).ConfigureAwait(false);

            byte[] inserted = await RoundTripAsync(BuildRead(characterIndex)).ConfigureAwait(false);
            if (inserted[32] != 0
                || BinaryPrimitives.ReadInt32LittleEndian(inserted.AsSpan(36, 4)) != 3
                || BinaryPrimitives.ReadInt64LittleEndian(inserted.AsSpan(40, 8)) != 1700000000)
                throw new InvalidOperationException("0xF2 insert did not persist cnt/lastTime.");
            for (int i = 0; i < 160; i++)
                if (inserted[48 + i] != 0)
                    throw new InvalidOperationException("0xF2 INSERT must bind the original zero-filled RecoveryList.");

            using (var peer = await DS.CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false))
                await handler.HandleAsync(BuildWrite(characterIndex, 4, 1700000001, 0x41), peer.Connection, CancellationToken.None).ConfigureAwait(false);

            byte[] updated = await RoundTripAsync(BuildRead(characterIndex)).ConfigureAwait(false);
            if (updated[32] != 0
                || BinaryPrimitives.ReadInt32LittleEndian(updated.AsSpan(36, 4)) != 4
                || BinaryPrimitives.ReadInt64LittleEndian(updated.AsSpan(40, 8)) != 1700000001)
                throw new InvalidOperationException("0xF2 update did not persist cnt/lastTime.");
            for (int i = 0; i < 160; i++)
                if (updated[48 + i] != 0x41)
                    throw new InvalidOperationException("0xF2 update did not round-trip the 160-byte RecoveryList as raw binary.");

            await CleanupAsync().ConfigureAwait(false);
            using (var conn = (OdbcConnection)factory.Create())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandTimeout = 15;
                cmd.CommandText = "SELECT COUNT(*) FROM dbo.DeathExpRecovery WHERE CharacterIndex=?";
                cmd.Parameters.Add("@c", OdbcType.BigInt).Value = characterIndex;
                if (Convert.ToInt32(await cmd.ExecuteScalarAsync().ConfigureAwait(false)) != 0)
                    throw new InvalidOperationException("Live test row was not cleaned up.");
            }

            Console.WriteLine($"LIVE 0F2 TEST PASSED database={options.Database} CharacterIndex={characterIndex} (row cleaned up)");
            return 0;
        }
        finally
        {
            await CleanupAsync().ConfigureAwait(false);
        }
    }
}
