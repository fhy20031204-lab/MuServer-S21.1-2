namespace MuServer.GameServer;

/// <summary>
/// ★ <b>CG 内码 <c>0x59</c> 子码族</b>的宿主侧（分发器 <c>sub_1404162C0</c> 第 465-481 行）。
///
/// <para>原生内层 <c>switch (帧[3])</c> 只有三支 + default：
/// <c>1u → sub_140483F40</c>（技能动作校验）、<c>3u → sub_1404160F0</c>（PlayGuide 确认）、
/// <c>4u → sub_1403041C0</c>（收藏传送点列表），其余打
/// <c>"[PackUnk] - Head[0x59] Sub[%X]"</c> 后吞掉。</para>
///
/// <para><b>本仓接到哪</b>：<c>3u</c> 整支已接（两个字段 4064/4066 本仓早有、此前零读写）；
/// <c>1u</c> 与 <c>4u</c> 只做帧层分发 + 计数 —— 前者的分支值 <c>v7</c> 在伪码里是未初始化的
/// <c>__int16 r8</c>（来源定不住），后者要发一条 DEVS 形态的 DS 保存帧（<c>sub_140304520</c>，
/// 56 字节栈布局未拆）。两支都**不猜**，也就不发帧。</para>
/// </summary>
internal sealed partial class GameServerHost
{
    /// <summary>
    /// 0x59 子码族入口。原生对每支的载荷读法各不相同，故这里按子码分派、不做统一的长度预判；
    /// 只有 <c>/03</c> 会摸 <c>[4..5]</c>，短帧按「解析失败」记账。
    /// </summary>
    private void HandleSkillActionReport(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 4)
        {
            PlayGuideProtocol.ParseFailures++;
            _log.Warn($"[SkillAction] session {session.Id}: 0x59 帧长 {packet.Length} < 4 ⇒ 连子码都摸不到，静默");
            return;
        }

        PlayGuideProtocol.FramesParsed++;
        byte sub = packet[3];
        switch (sub)
        {
            case PlayGuideProtocol.SubGuideConfirm:
                HandlePlayGuideConfirm(session, packet);
                return;

            case PlayGuideProtocol.SubSkillActionCheck:
                PlayGuideProtocol.StalledOnModel++;
                _log.Info(
                    $"[SkillAction] session {session.Id}: 0x59/01 技能动作校验（sub_140483F40，185 行）" +
                    "⇒ 帧层已到；但分支值 v7 在伪码里是未初始化的 __int16 r8（来源未定）⇒ 不裁决、不发帧");
                return;

            case FavoriteWarpProtocol.SubFavoriteWarpList:
                HandleFavoriteWarpList(session, packet);
                return;

            default:
                PlayGuideProtocol.UnknownSubCodes++;
                _log.Info($"[PackUnk] - Head[0x59] Sub[{sub:X}]");
                return;
        }
    }

    /// <summary>
    /// <c>0x59/04</c> 收藏传送点列表（<c>sub_1403041C0</c>，90 行）。请求侧全接：
    /// 计数 <c>[4..7]</c>（u32，&gt; 5 ⇒ 原生整包不落并打 <c>Exeded MAx Limit</c>）→ 逐条取
    /// <c>(门号 @+8, 传送点行号 @+10)</c> → 行号门 &lt; 0x64 → 5 槽去重 → 写进**第 i 槽**。
    /// 回程 <c>sub_140304520</c> 是 DEVS 形态的 <b>DS 保存帧</b>（56B 栈布局未拆）⇒ 停在这里，不发帧。
    /// </summary>
    private void HandleFavoriteWarpList(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (!FavoriteWarpProtocol.TryParseCount(packet, out int count))
        {
            FavoriteWarpProtocol.ParseFailures++;
            _log.Warn(
                $"[FavoriteWarp] session {session.Id}: 0x59/04 帧长 {packet.Length} < " +
                $"{FavoriteWarpProtocol.CountOffset + 4} ⇒ 取不到计数，静默");
            return;
        }

        FavoriteWarpProtocol.FramesParsed++;
        if ((uint)count > FavoriteWarpProtocol.MaxEntries)
        {
            FavoriteWarpProtocol.CountOverLimit++;
            _log.Warn(
                $"[FavoriteWarpList][CGFavoriteWarpListRecv][Error] Exeded MAx Limit Count:{count}" +
                $"[Account:{session.AccountId ?? "?"}] ⇒ 整包不落（原生同形）");
            return;
        }

        Span<int> gates = stackalloc int[FavoriteWarpProtocol.MaxEntries];
        Span<int> warps = stackalloc int[FavoriteWarpProtocol.MaxEntries];
        for (int i = 0; i < count; i++)
        {
            if (!FavoriteWarpProtocol.TryReadPair(packet, i, out int gate, out int warpRow))
            {
                FavoriteWarpProtocol.ParseFailures++;
                _log.Warn(
                    $"[FavoriteWarp] session {session.Id}: 0x59/04 第 {i} 组越出帧长 " +
                    $"（{packet.Length}B）⇒ 不做半包裁决，静默");
                return;
            }

            gates[i] = gate;
            warps[i] = warpRow;
        }

        int applied = FavoriteWarpProtocol.Apply(
            session.FavoriteWarpList, gates[..count], warps[..count], out int invalid);
        FavoriteWarpProtocol.InvalidGates += invalid;
        FavoriteWarpProtocol.EntriesApplied += applied;
        FavoriteWarpProtocol.StalledOnModel++;
        _log.Info(
            $"[FavoriteWarp] session {session.Id}: 0x59/04 收 {count} 条 ⇒ 落 {applied} 条、无效行 {invalid} 条" +
            $"（表 = [{string.Join(", ", Enumerable.Range(0, FavoriteWarpProtocol.MaxEntries).Select(
                v => $"{session.FavoriteWarpList.Gates[v]}/{session.FavoriteWarpList.Warps[v]}"))}]）" +
            "⇒ 原生下一步发 DS 保存帧 sub_140304520（56B 栈布局未拆）⇒ 不发、计数");
    }

    /// <summary>
    /// <c>0x59/03</c> 引导确认（<c>sub_1404160F0</c>，25 行，逐条照抄）：
    /// 玩家像 → 引导开关（<c>word_14A07BF40[0]</c>）→ 回显等级 <c>*(u16*)(pkt+4)</c> 必须等于
    /// <c>obj+4064</c>(<c>PlayGuideLevel</c>) → 写 <c>obj+4066</c>(<c>PlayGuideCheck</c>) = 1。
    /// 任何一条不成立都是<b>静默</b>（原生无回帧）。
    /// </summary>
    private void HandlePlayGuideConfirm(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (!PlayGuideProtocol.TryParseConfirm(packet, out int echoedLevel))
        {
            PlayGuideProtocol.ParseFailures++;
            _log.Warn(
                $"[PlayGuide] session {session.Id}: 0x59/03 帧长 {packet.Length} < " +
                $"{PlayGuideProtocol.ConfirmMinFrameLength} ⇒ 摸不到 [4..5] 的回显等级，静默");
            return;
        }

        PlayGuideProtocol.ConfirmParsed++;

        GameObject? user = ResolveUserObject(session);
        int objectLevel = user is null ? -1 : GetGoInt(user, "PlayGuideLevel");
        if (user is null || !PlayGuideProtocol.ShouldConfirm(PlayGuideProtocol.Enabled, objectLevel, echoedLevel))
        {
            PlayGuideProtocol.ConfirmIgnored++;
            _log.Info(
                $"[PlayGuide] session {session.Id}: 0x59/03 回显等级 {echoedLevel} 未确认" +
                $"（引导开关={(PlayGuideProtocol.Enabled ? "开" : "关")}，obj+4064={objectLevel}）" +
                "⇒ 静默（原生同形：开关关或等级不符都不写、不回帧）");
            return;
        }

        user.TrySet("PlayGuideCheck", true);
        PlayGuideProtocol.ConfirmApplied++;
        _log.Info(
            $"[PlayGuide] session {session.Id}: 引导等级 {echoedLevel} 确认 ⇒ PlayGuideCheck(+4066) = 1");
    }
}
