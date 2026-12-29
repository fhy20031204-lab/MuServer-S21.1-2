using System.Buffers.Binary;
using System.Collections.Concurrent;

namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    private sealed record CashPointRequest(ClientSession Session, string Account, string Character, long Token, long Deadline);
    private readonly ConcurrentDictionary<int, CashPointRequest> _cashPointRequests = new();

    // Native sub_1404162C0: CG D2/01 -> sub_1402DE100 -> DS 18/00.
    private bool TryHandleCashShopClient(ClientSession session, ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 4 || frame[2] != 0xD2 || frame[3] != 1) return false;
        if (frame.Length != 4 || frame[0] != 0xC1 || frame[1] != frame.Length) return true;
        lock (session.ActionSync)
        {
            if (!_config.CashShopEnabled || _config.IsBattleCoreServer == 1 || !session.CanActInGame()
                || session.IsClosing || string.IsNullOrEmpty(session.AccountId) || string.IsNullOrEmpty(session.CharacterName)) return true;
            long now = Environment.TickCount64;
            if (_cashPointRequests.TryGetValue(session.Id, out var old) && old.Deadline > now) return true;
            var request = new CashPointRequest(session, session.AccountId, session.CharacterName,
                Interlocked.Increment(ref _extensionReadToken), now + 15_000);
            _cashPointRequests[session.Id] = request;
            byte[] query = GameProtocol.BuildDevsFrame(0x18, 0, new byte[22]);
            BinaryPrimitives.WriteUInt16LittleEndian(query.AsSpan(10), checked((ushort)session.Id));
            GameProtocol.WriteFixedString(query.AsSpan(12, 11), request.Account);
            BinaryPrimitives.WriteInt64LittleEndian(query.AsSpan(24), request.Token);
            if (!_upstreams.TryGetValue("DataServer", out var ds) || !ds.Connected || !ds.TrySendToUpstream(query))
                _cashPointRequests.TryRemove(session.Id, out _);
        }
        return true;
    }

    private bool TryHandleCashShopReply(byte[] raw, UpstreamReplyProtocol.Header header)
    {
        if (header.Head != 0x18 || header.SubHead != 0) return false;
        if (raw.Length != 64 || header.Marker != 0x38) return true;
        int slot = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(10));
        if (!_cashPointRequests.TryGetValue(slot, out var request)) return true;
        var session = request.Session;
        lock (session.ActionSync)
        {
            if (session.IsClosing || session.State != SessionState.InGame || request.Deadline < Environment.TickCount64
                || session.AccountId != request.Account || session.CharacterName != request.Character
                || GameProtocol.ReadFixedString(raw.AsSpan(12, 11)) != request.Account
                || BinaryPrimitives.ReadInt64LittleEndian(raw.AsSpan(24)) != request.Token
                || _clientListener?.TryGetSession(slot, out var current) != true || !ReferenceEquals(current, session)) return true;
            if (_cashPointRequests.TryRemove(slot, out _))
                _ = SendToClientAsync(session, BuildCashPointClientReply(raw));
        }
        return true;
    }

    // Native sub_1402DFAC0: C1 1D D2 01, byte zero, then three doubles.
    internal static byte[] BuildCashPointClientReply(ReadOnlySpan<byte> raw)
    {
        if (raw.Length != 64) throw new ArgumentException("Expected DS 18/00 64-byte reply", nameof(raw));
        byte[] frame = new byte[29]; frame[0] = 0xC1; frame[1] = 29; frame[2] = 0xD2; frame[3] = 1;
        for (int i = 0; i < 3; i++)
            BinaryPrimitives.WriteDoubleLittleEndian(frame.AsSpan(5 + i * 8), BinaryPrimitives.ReadInt32LittleEndian(raw.Slice(40 + i * 8, 4)));
        return frame;
    }

    private void ForgetCashShop(ClientSession session)
    {
        if (_cashPointRequests.TryGetValue(session.Id, out var request) && ReferenceEquals(request.Session, session))
            _cashPointRequests.TryRemove(session.Id, out _);
    }
}
