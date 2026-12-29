using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    private ChatRuntime _chatRuntime = new();
    private readonly object _gmCommandGate = new();

    private void LoadChatRuntime()
    {
        try
        {
            string? language = GameServerConfig.ResolveDataPath(_config.LanguageDataPath, AppContext.BaseDirectory, out _);
            string? masters = GameServerConfig.ResolveDataPath(_config.GameMasterDataPath, AppContext.BaseDirectory, out _);
            string? commands = GameServerConfig.ResolveDataPath(_config.CommandConfigPath, AppContext.BaseDirectory, out _);
            _chatRuntime = language is null || masters is null || commands is null ? new()
                : ChatRuntime.Load(language, masters, commands,
                    _config.MasterSkillTreeMaxLevel, _config.MasterSkillTreePoint);
            _log.Info($"[Chat] command words={_chatRuntime.Commands.Count}, GM accounts={_chatRuntime.GameMasters.Count}; empty GM table denies GM commands");
        }
        catch (Exception ex) when (ex is IOException or System.Xml.XmlException or InvalidDataException or NullReferenceException)
        { _chatRuntime = new(); _log.Warn($"[Chat] GM data unavailable: {ex.Message}"); }
    }

    /// <summary>
    /// 原生 <c>sub_1403BBE00(...,890)</c> + <c>sub_1403EB490</c> 的「好友系统不可用」提示。
    /// 文案取 <see cref="GameServerConfig.LanguageDataPath"/> 第 890 条；语言表缺失 ⇒ <c>null</c>。
    /// </summary>
    internal byte[]? BuildFriendUnavailableNotice()
        => _chatRuntime.Messages.TryGetValue(890, out string? text) && text is { Length: > 0 }
            ? GmCommandProtocol.BuildNoticeFrame(text)
            : null;

    /// <summary>
    /// 防复制门命中的客户端提示 —— 原版 <c>sub_1404AED80</c> L88-90：
    /// <c>sub_1403BBE00(...,482)</c> 取文案后经 <c>sub_1403EB490</c> 发 0x0D 帧。
    /// 语言表缺 482 ⇒ <c>null</c>（不编造文案）。
    /// </summary>
    internal byte[]? BuildDuplicateItemNotice()
        => _chatRuntime.Messages.TryGetValue(DuplicateItemGuard.RejectMessageCode, out string? text)
            && text is { Length: > 0 }
                ? GmCommandProtocol.BuildNoticeFrame(text)
                : null;

    /// <summary>
    /// 拾取锁提示 —— 原版 <c>sub_1403AF3C0</c> 的 <c>Loot timer active</c> 支：
    /// <c>sub_1403BBE00(&amp;off_14421A090, *(u8*)(obj+3776), 260)</c> 取文案后经 <c>sub_1403EB490</c> 发 0x0D。
    /// 语言表缺 260 ⇒ <c>null</c>（不编造文案）。
    /// </summary>
    internal byte[]? BuildLootBlockedNotice()
        => _chatRuntime.Messages.TryGetValue(260, out string? text) && text is { Length: > 0 }
            ? GmCommandProtocol.BuildNoticeFrame(text)
            : null;

    /// <summary>拾取锁命中的 0x0D 提示（原版 <c>sub_1403AF3C0</c> 门内发送，文案 260）。</summary>
    private void NotifyLootBlocked(ClientSession session)
    {
        if (BuildLootBlockedNotice() is { } notice)
        {
            _ = SendToClientAsync(session, notice);
        }
    }

    /// <summary>防复制门命中的 0x0D 提示（原版 <c>sub_1404AED80</c> 门内发送）。</summary>
    private void NotifyDuplicateItem(ClientSession session)
    {
        if (BuildDuplicateItemNotice() is { } notice)
        {
            _ = SendToClientAsync(session, notice);
        }
    }

    private void HandleChat(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (!ChatProtocol.TryRead(packet, out var message) || message is null) { return; }
        GameObject? issuer;
        lock (session.ActionSync)
        {
            if (session.IsClosing || !session.CanActInGame() || session.CharacterName != message.Sender
                || (issuer = _objectTable?.GetUser(session.Id)) is null) { return; }
            RefreshChatBanTimers(issuer);
            // sub_14041AED0 tests the unsigned tick delta before command dispatch.
            uint now = unchecked((uint)Environment.TickCount64);
            issuer.TryGet("ChatTicketCount", out object? lastValue);
            uint last = lastValue is uint tick ? tick : 0;
            if (!ChatProtocol.CanSendAt(now, last, _config.ChatWaitTime)) { return; }
            // Native command dispatch precedes mute/penalty tests; '/' is checked before any whitespace trim.
            if (message.Prefix != '/')
            {
                if (GetGoInt(issuer, "ChatLimitTime") != 0 || GetGoInt(issuer, "BanChatTime") != 0
                    || (GetGoInt(issuer, "Penalty") & 2) != 0) { return; }
                issuer.TrySet("ChatTicketCount", now);
            }
        }
        if (message.Prefix == '/')
        { DispatchChatCommand(session, issuer, message.CommandText); return; }

        byte[] frame = ChatProtocol.Build(session.CharacterName!, message.Text);
        IReadOnlyList<int> recipients;
        if (message.Prefix == '~')
        {
            int party = GetGoInt(issuer, "PartyNumber");
            recipients = GameObjectPartyTable.GetMembers(party);
        }
        else if (message.Prefix is (byte)'@' or (byte)'$')
        {
            HandleGuildChat(session, issuer, message);
            return;
        }
        else
        { recipients = ViewportTables.PlayerObservers(session.Id).Append(session.Id).Distinct().ToArray(); }
        foreach (int id in recipients)
        {
            if (_clientListener?.TryGetSession(id, out var recipient) != true || recipient is null) { continue; }
            lock (recipient.ActionSync)
            {
                if (recipient.IsClosing || !recipient.CanActInGame()
                    || _objectTable?.GetUser(id) is not { } target || ChatProtocol.HasBlocked(target, message.Sender)) { continue; }
                _ = SendToClientAsync(recipient, frame);
            }
        }
    }

    private ClientSession? FindChatCharacter(string name)
    {
        for (int id = ClientListener.MinSessionSlot; id <= ClientListener.MaxSessionSlot; id++)
        {
            if (_clientListener?.TryGetSession(id, out var session) == true && session is not null
                && session.CharacterName == name && session.CanActInGame() && !session.IsClosing) { return session; }
        }
        return null;
    }

    /// <summary>
    /// 会话远端 IPv4（IPv4-mapped IPv6 归一为 IPv4；其余 / 取不到 ⇒ null）。
    /// 0x66/0x74 建房/邀请链把它随 inner 帧带给 EXDS，EXDS 再对 ChatServer 发
    /// 0x50 准入授权 —— ChatServer 的 ControlIPActive=1（出厂值）在全栈原本没有
    /// 0x50 生产者，玩家会「连上即断」（29 号报告 P0-1 的生产链 GS 端）。
    /// </summary>
    private static IPAddress? SessionRemoteIp(ClientSession? session)
    {
        try
        {
            if (session is null || session.Client.Client.RemoteEndPoint is not IPEndPoint endpoint)
            {
                return null;
            }

            IPAddress address = endpoint.Address;
            if (address.IsIPv4MappedToIPv6)
            {
                address = address.MapToIPv4();
            }

            return address.AddressFamily == AddressFamily.InterNetwork ? address : null;
        }
        catch (SocketException)
        {
            return null;
        }
        catch (ObjectDisposedException)
        {
            return null;
        }
    }

    private void DispatchChatCommand(ClientSession issuer, GameObject entity, string line)
    {
        if (!GmCommandProtocol.TryParseCommandLine(line, out string word, out string args)) { return; }

        // ★ R169：**玩家命令**在 GM 门之前 —— 原版 <c>sub_140319C30</c> 的 <c>case 61</c> 直接调
        //   <c>sub_140313D10</c>，不看 GM 等级/命令开关（那套门只对 GM 命令族）。
        //   命令词取证：<c>Data\Lang\English.xml</c> 的 <c>&lt;Command&gt;&lt;Msg ID="61" Text="/coint"/&gt;</c>。
        if (_chatRuntime.Commands.TryGetValue(word, out var playerSpec)
            && playerSpec.Tag == GmCommandProtocol.Tag.Coint)
        {
            HandleCointCommand(issuer, entity, args);
            return;
        }

        if (!_chatRuntime.Commands.TryGetValue(word, out var spec) || !spec.Implemented
            || !_chatRuntime.Settings.TryGetValue(spec.Word, out var settings) || !settings.Switch) { return; }
        // Reject before acquiring the global command gate or looking up/locking a target.
        lock (issuer.ActionSync)
        {
            if (issuer.IsClosing || !issuer.CanActInGame()) { return; }
            if (!GmCommandProtocol.CheckGameMaster(_chatRuntime.GameMasters, issuer.AccountId,
                    issuer.CharacterName, settings.GameMasterLevel))
            {
                var denied = new GmCommandContext(issuer)
                {
                    GameMasters = _chatRuntime.GameMasters, Settings = _chatRuntime.Settings,
                    DefaultSettings = new() { Switch = false },
                    SendFrame = (s, f) => _ = SendToClientAsync(s, f),
                };
                _ = GmCommandProtocol.Dispatch(denied, line, w => _chatRuntime.Commands.GetValueOrDefault(w));
                return;
            }
        }

        // ★ F-4：OnCommandManager(index, code, arg) —— 原版 sub_140319C30 在被受理的命令处理器
        //   内部调 BridgeFunction_OnCommandManager，v67 != 0 ⇒ `return 1` 拦截该命令。
        //   这里刻意放在 ActionSync / _gmCommandGate **之外**：持 ActionSync 进 Lua 违反锁序
        //   （Lua 执行门 → ActionSync 单向），而 GM 权限/开关门禁已在上面通过。
        //   返回 non-zero ⇒ Lua 接管，原命令不执行。
        if (TryDispatchLuaCommandHook(issuer, spec, args))
        {
            return;
        }

        // Serialize command handlers and acquire their issuer/target action locks in slot order.
        // Disconnect itself is deferred until these locks have been released.
        lock (_gmCommandGate)
        {
            string name = GmCommandProtocol.ExtractToken(args, 0, GmCommandProtocol.MaxTargetNameLength);
            ClientSession? target = FindChatCharacter(name);
            ClientSession first = target is not null && target.Id < issuer.Id ? target : issuer;
            ClientSession second = ReferenceEquals(first, issuer) ? target ?? issuer : issuer;
            List<ClientSession> closes = [];
            lock (first.ActionSync)
            lock (second.ActionSync)
            {
                if (issuer.IsClosing || !issuer.CanActInGame()) { return; }
                long issuerMoney = issuer.Money;
                long? targetMoney = target?.Money;
                var context = new GmCommandContext(issuer)
                {
                    IssuerObject = entity, GameMasters = _chatRuntime.GameMasters, Settings = _chatRuntime.Settings,
                    DefaultSettings = new() { Switch = false }, ResolveObject = ResolveUserObject,
                    ResolveTarget = n => target is not null && target.CharacterName == n && target.CanActInGame() && !target.IsClosing
                        ? new() { Session = target, Object = ResolveUserObject(target) } : null,
                    SendFrame = (s, f) => _ = SendToClientAsync(s, f), Log = _log.Info,
                    CloseSession = closes.Add,
                    SendAnnouncement = SendGmAnnouncement,
                    // ★ G-58②：/kick 的 72B DEVS 帧走既有 DataServer 上游通道；
                    //   未连接时静默不发（原版投递后不等应答，本仓亦不接消费门）。
                    SendToDataServer = frame =>
                    {
                        if (_upstreams.TryGetValue("DataServer", out var kickDs) && kickDs.Connected)
                            kickDs.TrySendToUpstream(frame);
                    },
                };
                var result = GmCommandProtocol.Dispatch(context, line,
                    word => _chatRuntime.Commands.GetValueOrDefault(word));
                // Native money commands call sub_14041FAD0; the existing pure GM handlers
                // mutate/recalculate only, so their production host supplies this refresh.
                if (issuer.Money != issuerMoney)
                { _ = SendToClientAsync(issuer, QuestProtocol.BuildMoneyUpdateFrame((uint)issuer.Money)); }
                if (target is not null && !ReferenceEquals(target, issuer) && target.Money != targetMoney)
                { _ = SendToClientAsync(target, QuestProtocol.BuildMoneyUpdateFrame((uint)target.Money)); }
                _log.Info($"[ChatCommand] session={issuer.Id} tag={result.Tag} outcome={result.Outcome}");
            }
            foreach (var closing in closes)
            { _clientListener?.DropSession(closing); }
        }
    }
}
