using System.Buffers.Binary;
using System.Collections.Concurrent;
using MuServer.Protocol;

namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    internal sealed record BattlePassMission(int Index, int Status, int RequiredCount, int RepeatCount);
    private sealed class BattlePassRead(ClientSession session, long index, int id)
    {
        internal readonly ClientSession Session = session;
        internal readonly string Account = session.AccountId!;
        internal readonly string Character = session.CharacterName!;
        internal readonly long CharacterIndex = index;
        internal readonly int Id = id;
        internal readonly long Nonce = Interlocked.Increment(ref _extensionReadToken);
        internal bool Sent, Loaded;
        internal int Attempts;
        internal long LastAttempt;
        internal BattlePassMission[] Missions = [];
    }
    private readonly ConcurrentDictionary<(int, long), BattlePassRead> _battlePassReads = new();
    private int _battlePassSeasonId = -1;

    private void RequestBattlePass(ClientSession session, ReadOnlySpan<byte> select)
    {
        lock (session.ActionSync)
        {
            if (session.IsClosing || session.State != SessionState.InGame || string.IsNullOrEmpty(session.AccountId)
                || string.IsNullOrEmpty(session.CharacterName) || select.Length < CharacterWireLayout.CharacterIndex + 8) return;
            long index = BinaryPrimitives.ReadInt64LittleEndian(select[CharacterWireLayout.CharacterIndex..]);
            if (index < 0) return;
            var state = new BattlePassRead(session, index, Volatile.Read(ref _battlePassSeasonId));
            _battlePassReads[(session.Id, session.SessionToken)] = state;
            SendBattlePassRead(state);
        }
    }

    private void SendBattlePassRead(BattlePassRead state)
    {
        var session = state.Session;
        lock (session.ActionSync)
        {
            if (state.Id < 0 || state.Loaded || state.Attempts >= 4 || session.IsClosing || session.State != SessionState.InGame
                || session.AccountId != state.Account || session.CharacterName != state.Character
                || !_battlePassReads.TryGetValue((session.Id, session.SessionToken), out var active) || active != state
                || state.Attempts != 0 && Environment.TickCount64 - state.LastAttempt < 15_000
                || !_upstreams.TryGetValue("DataServer", out var ds) || !ds.Connected) return;
            byte[] query = GameProtocol.BuildDevsFrame(0x90, 0, new byte[46]);
            BinaryPrimitives.WriteUInt16LittleEndian(query.AsSpan(10), checked((ushort)session.Id));
            GameProtocol.WriteFixedString(query.AsSpan(12, 11), state.Account);
            BinaryPrimitives.WriteInt64LittleEndian(query.AsSpan(24), state.Nonce);
            BinaryPrimitives.WriteInt32LittleEndian(query.AsSpan(44), state.Id);
            BinaryPrimitives.WriteInt64LittleEndian(query.AsSpan(48), state.CharacterIndex);
            state.Attempts++; state.LastAttempt = Environment.TickCount64; state.Sent = true;
            if (!ds.TrySendToUpstream(query)) state.Sent = false;
        }
    }

    private void RetryBattlePassReads()
    { foreach (var state in _battlePassReads.Values) SendBattlePassRead(state); }

    private bool TryHandleBattlePassReply(byte[] raw, UpstreamReplyProtocol.Header header)
    {
        if (header.Head != 0x90 || header.SubHead is not (0 or 2)) return false;
        if (header.Marker != 0x38) return true;
        if (header.SubHead == 2)
        {
            // DS RegistrationPushFrames.BuildBattlePassFrame has ID@10, event@30.
            // Native GS pseudo uses @12/@32; explicitly adapt the actual DS wire contract.
            if (raw.Length != 40) return true;
            uint kind = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(30));
            if (kind > 2) return true;
            int id = kind == 2 ? -1 : BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(10));
            if (Interlocked.Exchange(ref _battlePassSeasonId, id) == id) return true;
            foreach (var pair in _battlePassReads)
            {
                var session = pair.Value.Session;
                lock (session.ActionSync)
                {
                    if (session.IsClosing || session.State != SessionState.InGame) continue;
                    var next = new BattlePassRead(session, pair.Value.CharacterIndex, id);
                    if (_battlePassReads.TryUpdate(pair.Key, next, pair.Value)) SendBattlePassRead(next);
                }
            }
            return true;
        }
        if (raw.Length < 72 || raw[32] > 1) return true;
        int count = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(68));
        if (count < 0 || count > 255 || raw.Length != 72 + count * 20) return true;
        int slot = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(10));
        if (_clientListener?.TryGetSession(slot, out var sessionFound) != true || sessionFound is null
            || !_battlePassReads.TryGetValue((slot, sessionFound.SessionToken), out var state)) return true;
        var owner = state.Session;
        lock (owner.ActionSync)
        {
            if (!ReferenceEquals(owner, sessionFound) || owner.IsClosing || owner.State != SessionState.InGame
                || owner.AccountId != state.Account || owner.CharacterName != state.Character || state.Loaded || !state.Sent
                || GameProtocol.ReadFixedString(raw.AsSpan(12, 11)) != state.Account
                || BinaryPrimitives.ReadInt64LittleEndian(raw.AsSpan(24)) != state.Nonce
                || BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(36)) != state.Id) return true;
            state.Missions = raw[32] == 1 ? [] : Enumerable.Range(0, count).Select(i =>
            {
                int offset = 72 + i * 20;
                return new BattlePassMission(BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(offset)),
                    BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(offset + 4)),
                    BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(offset + 8)),
                    BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(offset + 12)));
            }).ToArray();
            state.Loaded = true;
        }
        return true;
    }

    private bool TryHandleBattlePassClient(ClientSession session, ReadOnlySpan<byte> frame)
    {
        // Native dispatcher 4D/38 -> sub_1401A95B0 -> sub_1401AD420 (daily list).
        if (frame.Length < 4 || frame[2] != 0x4D || frame[3] != 0x38) return false;
        if (frame.Length != 4 || frame[0] != 0xC1 || frame[1] != 4) return true;
        lock (session.ActionSync)
        {
            if (!session.CanActInGame() || session.IsClosing
                || !_battlePassReads.TryGetValue((session.Id, session.SessionToken), out var state)
                || !ReferenceEquals(state.Session, session) || state.Account != session.AccountId
                || state.Character != session.CharacterName || !state.Loaded || state.Id < 0) return true;
            var missions = state.Missions.Where(m => m.Index is >= 0 and <= 255 && (m.RepeatCount >= 1 || m.RequiredCount >= 1)).ToArray();
            byte[] answer = new byte[7 + missions.Length * 8];
            answer[0] = 0xC2; BinaryPrimitives.WriteUInt16BigEndian(answer.AsSpan(1), checked((ushort)answer.Length));
            answer[3] = 0x24; answer[4] = 0x30; answer[6] = (byte)missions.Length;
            for (int i = 0; i < missions.Length; i++)
            {
                int offset = 7 + i * 8; var row = missions[i];
                answer[offset] = unchecked((byte)row.Index); answer[offset + 1] = unchecked((byte)row.Status);
                answer[offset + 2] = unchecked((byte)row.RepeatCount);
                BinaryPrimitives.WriteInt32LittleEndian(answer.AsSpan(offset + 4), row.RequiredCount);
            }
            _ = SendToClientAsync(session, answer);
        }
        return true;
    }

    private void ForgetBattlePass(ClientSession session) => _battlePassReads.TryRemove((session.Id, session.SessionToken), out _);
}
