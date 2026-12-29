using System.Buffers.Binary;
using System.Collections.Concurrent;
using MuServer.Protocol;

namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    private static long _extensionReadToken = DateTime.UtcNow.Ticks;
    internal sealed record WingExchangeState(bool Found, int HeaderId, int GainOptionCount,
        int ItemIndex, int SelectedItemId, int OptionId);
    private sealed class CharacterExtensionState(ClientSession session, long index)
    {
        internal readonly ClientSession Session = session;
        internal readonly string Account = session.AccountId!;
        internal readonly string Character = session.CharacterName!;
        internal readonly long CharacterIndex = index;
        internal readonly long ReadToken = Interlocked.Increment(ref _extensionReadToken);
        internal readonly HashSet<(byte Head, byte Sub)> Sent = [];
        internal readonly Dictionary<(byte Head, byte Sub), (int Count, long Last)> Attempts = [];
        internal int? WCoinP;
        internal byte[]? QuestWorld;
        internal bool GuideLoaded;
        internal WingExchangeState? Wing;
    }
    private readonly ConcurrentDictionary<(int, long), CharacterExtensionState> _characterExtensions = new();

    private void RequestCharacterExtensions(ClientSession session, ReadOnlySpan<byte> select)
    {
        lock (session.ActionSync)
        {
            if (session.IsClosing || session.State != SessionState.InGame || string.IsNullOrEmpty(session.AccountId)
                || string.IsNullOrEmpty(session.CharacterName) || select.Length < CharacterWireLayout.CharacterIndex + 8) return;
            long index = BinaryPrimitives.ReadInt64LittleEndian(select[CharacterWireLayout.CharacterIndex..]);
            if (index < 0) return;
            var state = new CharacterExtensionState(session, index);
            _characterExtensions[(session.Id, session.SessionToken)] = state;
            SendCharacterExtensionQueries(state);
        }
    }

    private void SendCharacterExtensionQueries(CharacterExtensionState state)
    {
        var session = state.Session;
        lock (session.ActionSync)
        {
            if (FindCharacterExtensions(session) != state || !_upstreams.TryGetValue("DataServer", out var ds) || !ds.Connected) return;
            foreach (var key in new (byte Head, byte Sub)[] { (0x18, 7), (0x10, 0), (0x10, 0x80), (0x90, 0x20) })
            {
                if (key.Head == 0x18 && state.WCoinP.HasValue || key == (0x10, 0) && state.QuestWorld is not null
                    || key == (0x10, 0x80) && state.GuideLoaded
                    || key.Head == 0x90 && state.Wing is not null) continue;
                state.Attempts.TryGetValue(key, out var attempt);
                if (attempt.Count >= 4 || attempt.Count != 0 && Environment.TickCount64 - attempt.Last < 15_000) continue;
                state.Attempts[key] = (attempt.Count + 1, Environment.TickCount64);
                state.Sent.Add(key);
                if (!ds.TrySendToUpstream(CharacterExtensionProtocol.BuildQuery(key.Head, key.Sub, session, state.CharacterIndex, state.ReadToken)))
                    state.Sent.Remove(key);
            }
        }
    }

    private void RetryCharacterExtensionReads()
    { foreach (var state in _characterExtensions.Values) SendCharacterExtensionQueries(state); }

    private void ForgetCharacterExtensions(ClientSession session) =>
        _characterExtensions.TryRemove((session.Id, session.SessionToken), out _);

    internal bool TryHandleCharacterExtensionReply(byte[] raw, UpstreamReplyProtocol.Header header)
    {
        if ((header.Head, header.SubHead) is not ((0x18, 7) or (0x10, 0 or 0x80) or (0x90, 0x20))) return false;
        byte sub = header.SubHead!.Value;
        if (!CharacterExtensionProtocol.TryReadIdentity(raw, header.Head, sub, out int slot, out string account, out long token)
            || _clientListener?.TryGetSession(slot, out var found) != true
            || found is null
            || !_characterExtensions.TryGetValue((slot, found.SessionToken), out var state)
            || state.ReadToken != token) return true;
        var session = state.Session;
        lock (session.ActionSync)
        {
            if (session.IsClosing || session.State != SessionState.InGame || account != state.Account
                || session.AccountId != state.Account || session.CharacterName != state.Character
                || _clientListener?.TryGetSession(slot, out var current) != true || !ReferenceEquals(current, session)
                || !state.Sent.Contains((header.Head, sub))) return true;
            if (header.Head == 0x18)
                state.WCoinP = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(276));
            else if (header.Head == 0x10 && sub == 0)
            {
                if (GameProtocol.ReadFixedString(raw.AsSpan(32, 11)) != state.Character) return true;
                state.QuestWorld = raw.AsSpan(43, 400).ToArray();
            }
            else if (header.Head == 0x10)
            {
                // Native DG 0x140424E70 and GC 0x140424C30: persisted quest/status/objective.
                byte[] answer = { 0xC1, 8, 0xF6, 0x50, 0xFF, 0xFF, 0, 0 };
                if (raw[34] == 0)
                {
                    BinaryPrimitives.WriteUInt16LittleEndian(answer.AsSpan(4), unchecked((ushort)BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(36))));
                    answer[6] = unchecked((byte)BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(44)));
                    answer[7] = unchecked((byte)BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(40)));
                }
                state.GuideLoaded = true;
                ResolveUserObject(session)?.TrySet("DBQuestGuideLoad", true);
                _ = SendToClientAsync(session, answer);
            }
            else
                state.Wing = new(raw[32] == 0,
                    raw[32] == 0 ? BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(36)) : 0,
                    raw[32] == 0 ? BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(40)) : 0,
                    raw[32] == 0 ? BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(44)) : 0,
                    raw[32] == 0 ? BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(48)) : 0,
                    raw[32] == 0 ? BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(52)) : 0);
            state.Sent.Remove((header.Head, sub));
        }
        return true;
    }

    private CharacterExtensionState? FindCharacterExtensions(ClientSession session) =>
        !session.IsClosing && session.State == SessionState.InGame
        && _characterExtensions.TryGetValue((session.Id, session.SessionToken), out var state)
        && ReferenceEquals(state.Session, session) && state.Account == session.AccountId
        && state.Character == session.CharacterName ? state : null;

    internal int? GetCashShopWCoinP(ClientSession session)
    { lock (session.ActionSync) return FindCharacterExtensions(session)?.WCoinP; }
    internal byte[]? GetQuestWorld(ClientSession session)
    { lock (session.ActionSync) return FindCharacterExtensions(session)?.QuestWorld is { } block ? (byte[])block.Clone() : null; }
    internal WingExchangeState? GetWingExchange(ClientSession session)
    { lock (session.ActionSync) return FindCharacterExtensions(session)?.Wing; }
}
