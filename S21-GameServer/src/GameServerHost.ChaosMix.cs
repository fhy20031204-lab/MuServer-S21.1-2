namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    /// <summary>
    /// S21 <b>混沌合成机</b>客户端入口 —— CG <c>0x86 / 0x91</c>（<c>CChaosBox::CGChaosMixRecv</c>，
    /// 原版 <c>sub_1402F4730</c>，分发器 <c>sub_1404162C0</c> @<c>0x140417E65</c>）。
    ///
    /// <para><b>★ 本函数只做到「门序 + 分派表」，不做合成</b>：35 个合成执行体一个都没接，
    /// 且门 8~12 依赖三个未建模指针域（原版对空指针一律静默 return）⇒ 门链停在门 8。
    /// 因此<b>对外可观测行为与接线前一致</b>，这一步是登记式落地，不是可用功能。</para>
    ///
    /// <para><b>门 1~7 用到的对象字段全部已建模</b>：<c>State</c>(<c>obj+6</c>) ·
    /// <c>Type</c>(<c>+128</c>) · <c>CloseCount</c>(<c>+30</c>) · <c>MapServerMoveQuit</c>(<c>+3432</c>) ·
    /// <c>ChaosLock</c>(<c>+1276</c>) · <c>PShopOpen</c>(<c>+1396</c>) ·
    /// <see cref="ClientSession.InterfaceWord"/>(<c>+1164</c>)。</para>
    /// </summary>
    private void HandleChaosMix(ClientSession session, GameObject entity, ReadOnlySpan<byte> frame)
    {
        if (!ChaosMixProtocol.TryParse(frame, out int mixIndex, out int subCode))
        {
            _log.Warn($"[ChaosMix] session {session.Id}: frame too short ({frame.Length}B)");
            return;
        }

        var state = new ChaosMixProtocol.GateState(
            ConnectedState: GetGoInt(entity, "State"),
            Type: GetGoInt(entity, "Type"),
            CloseCount: (sbyte)GetGoInt(entity, "CloseCount"),
            MapServerMoveQuit: GetGoInt(entity, "MapServerMoveQuit") != 0,
            BoxLocked: GetGoInt(entity, "ChaosLock") != 0,
            PersonalShopOpen: GetGoInt(entity, "PShopOpen") != 0,
            InterfaceWord: session.InterfaceWord,
            // ★ 门 8~11 的三个指针域本仓未建模 ⇒ 按「空」投影（原版空指针同样静默 return）。
            HasBoxOwner: false,
            BoxOwnerProbe: false,
            HasAccountGate: false,
            AccountGateFlag: 0,
            AntiDuplicateFlag: false);

        ChaosMixProtocol.GateVerdict verdict = ChaosMixProtocol.Evaluate(state);
        if (verdict != ChaosMixProtocol.GateVerdict.Pass)
        {
            _log.Info($"[ChaosMix] session {session.Id}: mix={mixIndex} sub={subCode} ⇒ {verdict}");
            return;
        }

        // 门链过了前 7 道（本仓当前不可能到达，保留形状以免将来门 8 建模时改结构）。
        bool known = ChaosMixProtocol.TryGetHandler(mixIndex, out ChaosMixProtocol.MixHandler handler);
        _log.Info(
            $"[ChaosMix] session {session.Id}: mix={mixIndex} sub={subCode} ⇒ " +
            (known
                ? $"已过门序，执行体 {handler.NativeHandler}"
                  + (handler.Mode != 0 ? $" (mode {handler.Mode})" : string.Empty) + " 未接（登记）"
                : "未登记的合成序号（原版 default ⇒ LABEL_84）"));
    }
}
