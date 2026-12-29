namespace MuServer.GameServer;

/// <summary>
/// R177 台架：<c>+4372</c>（<c>EnhanceSkillTreePoint</c>）的会话镜像 —— 让「被动树点数池」
/// 只有**一个真相源**。
///
/// <para>背景：R170 的 DG <c>0x0D/0x31</c> 装载器写的是 <c>session.EnhancePassivePoints</c>；
/// 而属性面 <c>+4372</c> 此前**没有镜像** ⇒ 走影子缓冲（恒 0）。
/// 于是 <c>0x7E/03</c> 收尾帧只能发 0（<c>GameServerHost.RewardPlan.cs</c> 的原注释还写着
/// 「该字段未建模」，也是过期断言）。本轮补镜像后两边同步。</para>
/// </summary>
internal static class SelfTestEnhancePointMirror
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        {
            checks++;
            if (!value) { throw new InvalidOperationException("enhance-point-mirror: " + message); }
        }

        using var session = new ClientSession(23701, new System.Net.Sockets.TcpClient());
        session.Attributes = new CharacterAttributes();
        var go = new GameObject(23701, session);

        Check(GameObjectStorage.HasMirror(4372), "offset 4372 now has a session mirror");

        // ① 会话侧写 → 对象属性面读
        session.EnhancePassivePoints = 1234;
        Check(go.TryGet("EnhanceSkillTreePoint", out object? read) && Convert.ToInt32(read) == 1234,
            "session.EnhancePassivePoints 1234 is visible through the object property");

        // ② 对象属性面写 → 会话侧读
        Check(go.TrySet("EnhanceSkillTreePoint", 4321), "EnhanceSkillTreePoint is writable through the object");
        Check(session.EnhancePassivePoints == 4321,
            "writing the object property updates the single source of truth");

        // ③ 0x7E/03 收尾帧带真值（低字）
        session.EnhancePassivePoints = 0x1_2345;
        byte[] frame = MasterSkillTreeProtocol.BuildLevelUpFrame(
            (ushort)(session.EnhancePassivePoints & 0xFFFF));
        Check(frame.Length == 6 && frame[0] == 0xC1 && frame[2] == 0x7E && frame[3] == 0x03,
            $"0x7E/03 level-up frame shape (实得 {Convert.ToHexString(frame)})");
        int payload = frame[4] | (frame[5] << 8);
        Check(payload == 0x2345,
            $"payload is the low word of +4372 (实得 0x{payload:X4}, 期望 0x2345)");

        return checks;
    }
}
