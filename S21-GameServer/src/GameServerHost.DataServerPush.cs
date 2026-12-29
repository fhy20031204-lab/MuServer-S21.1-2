using System.Buffers.Binary;
using System.Collections.Concurrent;
using MuServer.Protocol;

namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    private sealed record HuntingOpenRequest(ClientSession Session, string Account, string Character, int Echo, long Deadline);
    private readonly ConcurrentDictionary<int, HuntingOpenRequest> _huntingOpenRequests = new();
    private int _huntingEcho;
    private int _imperialGuardianMainAttribute = 1;
    private byte[] _monsterSoulWeeklyMissions = new byte[80];
    private uint _monsterSoulWeeklyResetDate;
    private long _monsterSoulQueriesSent;
    private long _monsterSoulRepliesApplied;
    internal int ImperialGuardianMainAttribute => Volatile.Read(ref _imperialGuardianMainAttribute);
    internal long MonsterSoulQueriesSent => Interlocked.Read(ref _monsterSoulQueriesSent);
    internal long MonsterSoulRepliesApplied => Interlocked.Read(ref _monsterSoulRepliesApplied);

    /// <summary>
    /// 角色入场查询 F2/01 48B（原生 <c>sub_140347EB0</c> 在 entry 支构造）：
    /// <c>[10..11]</c> 会话号 · <c>[12..22]</c> 账号 11B · <c>[23..33]</c> 角色名 11B ·
    /// <c>[40..47]</c> CharacterIndex i64。DS 侧 <c>CMonsterSoulConverterHandler.Query</c>
    /// 按 <c>req[12]</c>/<c>req[23]</c>/<c>req[40]</c> 读取（回包无 echo 账号）。
    /// </summary>
    internal static byte[] BuildMonsterSoulConverterQuery(int sessionId, string account, string character,
        long characterIndex)
    {
        var body = new byte[38];
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(0, 2), checked((ushort)sessionId));
        GameProtocol.WriteFixedString(body.AsSpan(2, 11), account);
        GameProtocol.WriteFixedString(body.AsSpan(13, 11), character);
        BinaryPrimitives.WriteInt64LittleEndian(body.AsSpan(30, 8), characterIndex);
        return GameProtocol.BuildDevsFrame(0xF2, 0x01, body);
    }

    private void RequestMonsterSoulConverter(ClientSession session, ReadOnlySpan<byte> select)
    {
        lock (session.ActionSync)
        {
            if (session.IsClosing || session.State != SessionState.InGame || string.IsNullOrEmpty(session.AccountId)
                || string.IsNullOrEmpty(session.CharacterName)
                || select.Length < MuServer.Protocol.CharacterWireLayout.CharacterIndex + 8) return;
            long index = BinaryPrimitives.ReadInt64LittleEndian(
                select[MuServer.Protocol.CharacterWireLayout.CharacterIndex..]);
            if (index < 0) return;
            if (!_upstreams.TryGetValue("DataServer", out var ds) || !ds.Connected) return;
            byte[] query = BuildMonsterSoulConverterQuery(session.Id, session.AccountId, session.CharacterName, index);
            if (ds.TrySendToUpstream(query)) { Interlocked.Increment(ref _monsterSoulQueriesSent); }
        }
    }

    /// <summary>
    /// F2/01 回包：<c>[10..11]</c> 会话号 · <c>[12..15]</c> purchases ·
    /// <c>[16..17]</c> count · <c>[20..]</c> count×64B 条目。长度必须精确 <c>20 + 64×count</c>。
    /// </summary>
    internal bool TryHandleMonsterSoulConverterReply(byte[] raw, UpstreamReplyProtocol.Header header)
    {
        if (header.Head != 0xF2 || header.SubHead != 0x01) { return false; }
        if (header.Marker != 0x38 || raw.Length < 20) { return true; }
        int id = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(10, 2));
        int count = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(16, 2));
        if (raw.Length != 20 + count * 64)
        {
            _log.Warn($"[MonsterSoul] F2/01 malformed: count={count} length={raw.Length} (expected {20 + count * 64})");
            return true;
        }
        if (_clientListener?.TryGetSession(id, out ClientSession? session) != true || session is null) { return true; }
        lock (session.ActionSync)
        {
            if (session.IsClosing || session.State != SessionState.InGame) { return true; }
            session.MonsterSoulConverterPurchases = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(12, 4));
            session.MonsterSoulConverterEntries = raw.AsSpan(20, count * 64).ToArray();
            session.MonsterSoulConverterLoaded = true;
        }

        Interlocked.Increment(ref _monsterSoulRepliesApplied);
        _log.Info($"[MonsterSoul] session {id}: F2/01 purchases={session.MonsterSoulConverterPurchases} " +
                  $"entries={count}");
        return true;
    }

    // Native DG dispatcher 0x1403423F0 / F3/00 assigns the global main attribute.
    // Native 0x1402AA890 copies five 16B MonsterSoul missions; these are server-wide data.
    private bool TryHandleDataServerWeeklyPush(byte[] raw, UpstreamReplyProtocol.Header header)
    {
        if (header.Marker != 0x38 || header.SubHead != 0) return false;
        if (header.Head == 0xF3)
        {
            if (raw.Length == 32)
            {
                Volatile.Write(ref _imperialGuardianMainAttribute, BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(24)));
                _log.Info($"[ImperialGuardian] weekly update type={raw[28]} attribute={ImperialGuardianMainAttribute}");
            }
            return true;
        }
        if (header.Head != 0xF2) return false;
        if (raw.Length == 112)
        {
            Interlocked.Exchange(ref _monsterSoulWeeklyMissions, raw.AsSpan(24, 80).ToArray());
            _monsterSoulWeeklyResetDate = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(16));
            _log.Info($"[MonsterSoul] weekly mission update date={_monsterSoulWeeklyResetDate} restore={raw[104]}");
        }
        return true;
    }

    private void RequestHuntingOpen(ClientSession session, ReadOnlySpan<byte> select)
    {
        lock (session.ActionSync)
        {
            if (session.IsClosing || session.State != SessionState.InGame || string.IsNullOrEmpty(session.AccountId)
                || string.IsNullOrEmpty(session.CharacterName) || select.Length < CharacterWireLayout.CharacterIndex + 8) return;
            long index = BinaryPrimitives.ReadInt64LittleEndian(select[CharacterWireLayout.CharacterIndex..]);
            if (index < 0) return;
            ForgetHuntingOpen(session);
            int echo = Interlocked.Increment(ref _huntingEcho);
            var pending = new HuntingOpenRequest(session, session.AccountId, session.CharacterName, echo, Environment.TickCount64 + 15_000);
            _huntingOpenRequests[echo] = pending;
            byte[] query = GameProtocol.BuildDevsFrame(0xBC, 0x12, new byte[38]);
            GameProtocol.WriteFixedString(query.AsSpan(10, 11), session.AccountId);
            GameProtocol.WriteFixedString(query.AsSpan(21, 11), session.CharacterName);
            BinaryPrimitives.WriteInt32LittleEndian(query.AsSpan(32), echo);
            BinaryPrimitives.WriteInt64LittleEndian(query.AsSpan(40), index);
            if (!_upstreams.TryGetValue("DataServer", out var ds) || !ds.Connected || !ds.TrySendToUpstream(query))
                _huntingOpenRequests.TryRemove(echo, out _);
        }
    }

    private bool TryHandleHuntingOpenReply(byte[] raw, UpstreamReplyProtocol.Header header)
    {
        if (header.Head != 0xBC || header.SubHead != 0x12) return false;
        if (header.Marker != 0x38 || raw.Length != 20 || raw[10] != 1) return true;
        int echo = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(12));
        if (!_huntingOpenRequests.TryGetValue(echo, out var request)) return true;
        var session = request.Session;
        lock (session.ActionSync)
        {
            if (request.Deadline < Environment.TickCount64 || session.IsClosing || session.State != SessionState.InGame
                || request.Account != session.AccountId || request.Character != session.CharacterName
                || _clientListener?.TryGetSession(session.Id, out var current) != true || !ReferenceEquals(current, session)) return true;
            // Native dispatcher BC/12 maps byte@[16] to object+4320; never infer an entire hunt record from it.
            if (ResolveUserObject(session) is { } entity)
            {
                entity.TrySet("m_btHuntingRecordInfoUserOpen", raw[16]);
                _huntingOpenRequests.TryRemove(echo, out _);
            }
        }
        return true;
    }

    private void ForgetHuntingOpen(ClientSession session)
    {
        foreach (var item in _huntingOpenRequests)
            if (ReferenceEquals(item.Value.Session, session)) _huntingOpenRequests.TryRemove(item.Key, out _);
    }

    private void ExpireHuntingOpenRequests()
    {
        foreach (var item in _huntingOpenRequests)
            if (item.Value.Deadline < Environment.TickCount64) _huntingOpenRequests.TryRemove(item.Key, out _);
    }
}
