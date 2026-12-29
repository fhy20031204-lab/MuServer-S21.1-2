using System.Buffers.Binary;
using System.Collections.Concurrent;
using MuServer.Protocol;

namespace MuServer.GameServer;

/// <summary>
/// GS↔DS 大师技能树契约（head <c>0x0D</c>，424B）—— 与 DS 侧
/// <c>CMasterSkillTreeD0Handler</c> 的读/写布局一一对应（S21 原生 <c>sub_140056A80</c>/<c>sub_140056DD0</c>）。
///
/// <para><b>读</b>（GS→DS <c>0x0D/00</c>，424B）：身份块同其他 GS 请求（session@10 · account@12 ·
/// token@24 · corr@32）；DB 键 <c>CharacterIndex</c>@48。DS 回 424B：
/// <c>[44..47]</c> MasterLevel · <c>[48..51]</c> MasterPoint · <c>[56..63]</c> MasterExperience(i64) ·
/// <c>[64..423]</c> 360B 大师技能块（无行 ⇒ 三个值 0、blob 全 <c>0xFF</c>）。</para>
///
/// <para><b>写</b>（GS→DS <c>0x0D/30</c>，424B，无回包）：Name@23（13B CString）· MasterLevel@36 ·
/// MasterPoint@40 · MasterExperience@48(i64) · MasterSkill 360B@56 · CharacterIndex@416(i64)。</para>
///
/// <para><b>升级帧</b>：原生 <c>sub_1403FC1B0</c> 大师升级后发 <c>C1 06 7E 03 ⟨u16⟩</c>
/// （栈常量 <c>58590913 = 0x037E06C1</c>；载荷 = <c>+4372</c> 低字，本仓该字段未建模 ⇒ 发 0）。</para>
/// </summary>
internal static class MasterSkillTreeProtocol
{
    internal const byte Head = 0x0D;
    internal const byte ReadSubHead = 0x00;
    internal const byte SaveSubHead = 0x30;
    internal const int FrameLength = 424;
    internal const int BlobOffset = 64;
    internal const int BlobSize = 360;
    internal const int SaveBlobOffset = 56;
    internal const int SaveCharacterIndexOffset = 416;

    internal readonly record struct Reply(
        ushort SessionId,
        string AccountId,
        long SessionToken,
        int CorrelationId,
        int MasterLevel,
        int MasterPoint,
        long MasterExperience,
        byte[] SkillBlob);

    /// <summary>DS 0x0D/00 读请求（424B）。</summary>
    internal static byte[] BuildReadRequest(
        ushort sessionId, string accountId, long sessionToken, long characterIndex, int correlationId)
    {
        byte[] frame = GameProtocol.BuildDevsFrame(Head, ReadSubHead, new byte[FrameLength - 10]);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(10, 2), sessionId);
        GameProtocol.WriteFixedString(frame.AsSpan(12, 11), accountId);
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(24, 8), sessionToken);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(32, 4), correlationId);
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(48, 8), characterIndex);
        return frame;
    }

    /// <summary>解析 DS 0x0D/00 回包（424B）。</summary>
    internal static bool TryParseReply(ReadOnlySpan<byte> frame, out Reply reply)
    {
        reply = default;
        if (frame.Length != FrameLength || frame[0] != 0x38
            || BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(1, 4)) != FrameLength
            || frame[5] != 0xF9 || frame[6] != ReadSubHead || frame[8] != Head)
        {
            return false;
        }

        reply = new Reply(
            BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(10, 2)),
            GameProtocol.ReadFixedString(frame.Slice(12, 11)),
            BinaryPrimitives.ReadInt64LittleEndian(frame.Slice(24, 8)),
            BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(32, 4)),
            BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(44, 4)),
            BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(48, 4)),
            BinaryPrimitives.ReadInt64LittleEndian(frame.Slice(56, 8)),
            frame.Slice(BlobOffset, BlobSize).ToArray());
        return true;
    }

    /// <summary>
    /// DS 0x0D/30 写请求（424B）。<paramref name="skillBlob"/> 必须是**已加载**的 360B 原块
    /// （无行时为全 0xFF）—— 本仓尚未建模大师技能槽，原样回写以免覆盖 DS 侧已存技能。
    /// </summary>
    internal static byte[] BuildSaveRequest(
        ushort sessionId, string accountId, long sessionToken, string characterName, long characterIndex,
        int masterLevel, int masterPoint, long masterExperience, ReadOnlySpan<byte> skillBlob)
    {
        byte[] frame = GameProtocol.BuildDevsFrame(Head, SaveSubHead, new byte[FrameLength - 10]);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(10, 2), sessionId);
        GameProtocol.WriteFixedString(frame.AsSpan(12, 11), accountId);
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(24, 8), sessionToken);
        GameProtocol.WriteFixedString(frame.AsSpan(23, 13), characterName);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(36, 4), Math.Max(0, masterLevel));
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(40, 4), Math.Max(0, masterPoint));
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(48, 8), Math.Max(0, masterExperience));
        Span<byte> blob = frame.AsSpan(SaveBlobOffset, BlobSize);
        if (skillBlob.Length >= BlobSize) { skillBlob[..BlobSize].CopyTo(blob); }
        else { blob.Fill(0xFF); }
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(SaveCharacterIndexOffset, 8), characterIndex);
        return frame;
    }

    /// <summary>大师升级帧 <c>C1 06 7E 03 ⟨u16 LE⟩</c>（原生 <c>sub_1403FC1B0</c> 收尾）。</summary>
    internal static byte[] BuildLevelUpFrame(ushort enhancedPoints) =>
    [
        0xC1, 0x06, 0x7E, 0x03, (byte)enhancedPoints, (byte)(enhancedPoints >> 8),
    ];

    /// <summary>无行读回包的特征：360B blob 全 <c>0xFF</c>。</summary>
    internal static bool IsEmptyBlob(ReadOnlySpan<byte> blob)
    {
        foreach (byte value in blob)
        {
            if (value != 0xFF) { return false; }
        }

        return true;
    }
}

internal sealed partial class GameServerHost
{
    /// <summary>大师技能树读请求的会话态（身份 + 关联号 + 已加载块）。</summary>
    internal sealed class MasterSkillTreeState
    {
        public MasterSkillTreeState(ClientSession session, string accountId, string characterName, long characterIndex,
            int correlationId)
        {
            Session = session;
            AccountId = accountId;
            CharacterName = characterName;
            CharacterIndex = characterIndex;
            CorrelationId = correlationId;
        }

        public ClientSession Session { get; }
        public string AccountId { get; }
        public string CharacterName { get; }
        public long CharacterIndex { get; }
        public int CorrelationId { get; }
        public bool Loaded { get; set; }
        public byte[] SkillBlob { get; } = Enumerable.Repeat((byte)0xFF, MasterSkillTreeProtocol.BlobSize).ToArray();
    }

    private readonly ConcurrentDictionary<(int SessionId, long Token), MasterSkillTreeState> _masterSkillTree = new();
    private int _masterSkillCorrelation;

    /// <summary>选角成功后发起 DS 0x0D/00 读取（原生在角色信息装载后拉大师技能树）。</summary>
    private void RequestMasterSkillTree(ClientSession session, long characterIndex)
    {
        lock (session.ActionSync)
        {
            if (session.IsClosing || session.State != SessionState.InGame
                || string.IsNullOrEmpty(session.AccountId) || string.IsNullOrEmpty(session.CharacterName)
                || characterIndex < 0)
            {
                return;
            }

            int correlation = Interlocked.Increment(ref _masterSkillCorrelation);
            var state = new MasterSkillTreeState(session, session.AccountId, session.CharacterName,
                characterIndex, correlation);
            _masterSkillTree[(session.Id, session.SessionToken)] = state;
            SendMasterSkillTreeQuery(state);
        }
    }

    private void SendMasterSkillTreeQuery(MasterSkillTreeState state)
    {
        ClientSession session = state.Session;
        lock (session.ActionSync)
        {
            if (session.IsClosing || !_upstreams.TryGetValue("DataServer", out UpstreamConnection? ds)
                || ds is null || !ds.Connected)
            {
                return;
            }

            byte[] frame = MasterSkillTreeProtocol.BuildReadRequest((ushort)session.Id, state.AccountId,
                session.SessionToken, state.CharacterIndex, state.CorrelationId);
            if (!ds.TrySendToUpstream(frame))
            {
                _log.Warn($"[MasterSkillTree] session {session.Id}: 0x0D/00 send failed; master state stays unloaded");
                return;
            }

            _log.Info($"[MasterSkillTree] session {session.Id}: 0x0D/00 query sent CharacterIndex={state.CharacterIndex} corr={state.CorrelationId}");
        }
    }

    /// <summary>DS 0x0D/00 回包消费（424B；身份/关联号核对后才落到属性）。</summary>
    private bool TryHandleMasterSkillTreeReply(byte[] raw)
    {
        if (!MasterSkillTreeProtocol.TryParseReply(raw, out MasterSkillTreeProtocol.Reply reply))
        {
            return false;
        }

        if (!_masterSkillTree.TryGetValue((reply.SessionId, reply.SessionToken), out MasterSkillTreeState? state)
            || state.CorrelationId != reply.CorrelationId)
        {
            _log.Warn($"[MasterSkillTree] stale/unmatched DS reply session={reply.SessionId} corr={reply.CorrelationId}; ignored");
            return true;
        }

        ClientSession session = state.Session;
        lock (session.ActionSync)
        {
            if (session.IsClosing || state.Loaded || !ReferenceEquals(FindMasterSkillTree(session), state))
            {
                return true;
            }

            if (!string.Equals(state.AccountId, reply.AccountId, StringComparison.Ordinal)
                || session.Attributes is not { } attrs)
            {
                _log.Warn($"[MasterSkillTree] identity mismatch session={session.Id} account='{reply.AccountId}'; ignored");
                return true;
            }

            attrs.MasterLevel = Math.Clamp(reply.MasterLevel, 0, ushort.MaxValue);
            attrs.MasterPoint = Math.Max(0, reply.MasterPoint);
            attrs.MasterExperience = Math.Max(0, reply.MasterExperience);
            reply.SkillBlob.CopyTo(state.SkillBlob, 0);
            state.Loaded = true;
            if (ResolveUserObject(session) is { } entity)
            {
                entity.TrySet("MasterLevel", attrs.MasterLevel);
                entity.TrySet("MasterPoint", attrs.MasterPoint);
                entity.TrySet("MasterExperience", attrs.MasterExperience);
            }

            _log.Info(
                $"[MasterSkillTree] loaded session={session.Id} ML={attrs.MasterLevel} MP={attrs.MasterPoint} " +
                $"EXP={attrs.MasterExperience} blobEmpty={MasterSkillTreeProtocol.IsEmptyBlob(state.SkillBlob)}");
        }

        return true;
    }

    private MasterSkillTreeState? FindMasterSkillTree(ClientSession session)
        => _masterSkillTree.TryGetValue((session.Id, session.SessionToken), out MasterSkillTreeState? state)
            ? state : null;

    /// <summary>台架探针：该会话的大师技能树 0x0D/00 是否已加载。</summary>
    internal bool IsMasterSkillTreeLoaded(ClientSession session) => FindMasterSkillTree(session) is { Loaded: true };

    /// <summary>
    /// 大师经验授予与升级 —— 复刻 <c>sub_1403FC1B0</c> 第一段（ChangeUp ≥ 2 且未到第二段门槛）：
    /// 经验不足 ⇒ 累加返回 0；够则逐级推进（<c>MasterLevel++</c>、<c>MasterPoint += MasterSkillTreePoint</c>、
    /// 经验清零并按 <c>sub_1404A7C90</c> 重算下一级需求），上限 <c>MasterSkillTreeMaxLevel</c>，看门狗 1000。
    /// 返回升了几级。
    /// </summary>
    internal int AwardMasterExperience(CharacterAttributes attrs, long gain)
    {
        if (gain <= 0 || !_config.RewardMasterLevelsEnabled || attrs.Level < 400 || attrs.ChangeUp < 2)
        {
            return 0;
        }

        int cap = Math.Max(0, _config.MasterSkillTreeMaxLevel);
        int pointsPerLevel = Math.Max(0, _config.MasterSkillTreePoint);
        long required = MonsterRewards.MasterThreshold(attrs.MasterLevel);
        if (attrs.MasterExperience + gain < required)
        {
            attrs.MasterExperience += gain;
            return 0;
        }

        long remaining = gain;
        int levels = 0;
        while (levels < 1000 && attrs.MasterLevel < cap)
        {
            long needed = Math.Max(0, required - attrs.MasterExperience);
            if (remaining < needed)
            {
                attrs.MasterExperience += remaining;
                break;
            }

            remaining -= needed;
            attrs.MasterLevel++;
            attrs.MasterPoint = checked(attrs.MasterPoint + pointsPerLevel);
            attrs.MasterExperience = 0;
            levels++;
            required = MonsterRewards.MasterThreshold(attrs.MasterLevel);
        }

        // 到顶后余量保留在当前等级经验里（原生到顶会发 267 号提示；本仓只写日志）。
        if (remaining > 0 && attrs.MasterLevel >= cap)
        {
            attrs.MasterExperience += remaining;
        }

        return levels;
    }

    /// <summary>字符存档时同步提交大师技能树写请求（仅当 0x0D/00 已加载，避免用 0 覆盖库）。</summary>
    private void SubmitMasterSkillTreeSave(ClientSession session)
    {
        if (FindMasterSkillTree(session) is not { Loaded: true } state || session.Attributes is not { } attrs)
        {
            return;
        }

        if (!_upstreams.TryGetValue("DataServer", out UpstreamConnection? ds) || ds is null || !ds.Connected)
        {
            return;
        }

        byte[] frame = MasterSkillTreeProtocol.BuildSaveRequest((ushort)session.Id, state.AccountId,
            session.SessionToken, state.CharacterName, state.CharacterIndex, attrs.MasterLevel,
            attrs.MasterPoint, attrs.MasterExperience, state.SkillBlob);
        if (!ds.TrySendToUpstream(frame))
        {
            _log.Warn($"[MasterSkillTree] session {session.Id}: 0x0D/30 send failed; master state not persisted this round");
            return;
        }

        _log.Info(
            $"[MasterSkillTree] saved session={session.Id} ML={attrs.MasterLevel} MP={attrs.MasterPoint} " +
            $"EXP={attrs.MasterExperience}");
    }

    private void ForgetMasterSkillTree(ClientSession session)
        => _masterSkillTree.TryRemove((session.Id, session.SessionToken), out _);
}
