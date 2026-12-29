namespace MuServer.GameServer;

/// <summary>
/// R175 台架：延迟门的**头部快路径**（原版 <c>sub_140463800</c> 开头的两个 <c>if</c>）。
///
/// <para>快路径命中 ⇒ 直接放行（连 <c>record+280</c> 的延迟都不看）。三处 <c>u16</c> 比较
/// （<c>obj+1016</c>/<c>+1020</c>/<c>+1028</c>）与槽的 <c>+10</c>/<c>+12</c> 逐字照抄，
/// 含 263 / 284 / 2001 三个例外值。</para>
/// </summary>
internal static class SelfTestSkillDelayFastPath
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        {
            checks++;
            if (!value) { throw new InvalidOperationException("delay-fastpath: " + message); }
        }

        using var session = new ClientSession(23501, new System.Net.Sockets.TcpClient());
        session.Attributes = new CharacterAttributes();
        var caster = new GameObject(23501, session);

        // 120 槽强化数组里放一槽：技能 286 / 映射号 0 / 等级 1。
        caster.EnhanceSlots[0] = new GameObjectEnhanceSkillSlot(
            SkillIndex: 286, MatchIndex: 0, Group: 0, Level: 1,
            DefinitionMarker: GameObjectEnhanceSkillSlot.DefinitionFree);
        Check(CombatPipeline.TryFindSkillSlot(caster, 286, out GameObjectEnhanceSkillSlot found)
            && found.SkillIndex == 286,
            "the caster's 120-slot array is searched by skill index");

        // 默认状态：快路径不成立（三个旗全 0）。
        Check(!CombatPipeline.IsDelayFastPath(caster, 286, multiSkill: false),
            "no flags set ⇒ no fast path");

        // ---- ① 第一支：obj+1020 == 槽技能号 ∧ 槽映射号 != 263 ∧ obj+1028 != 0 ----
        caster.TrySet("RageFighterSkillIndex", 286);
        caster.TrySet("RageFighterSkillCount", 1);
        Check(CombatPipeline.IsDelayFastPath(caster, 286, multiSkill: false),
            "支① RageFighterSkillIndex == slot skill ∧ count != 0 ⇒ fast path");
        Check(!CombatPipeline.IsDelayFastPath(caster, 287, multiSkill: false),
            "支① does not fire for a different skill (slot lookup misses)");

        caster.TrySet("RageFighterSkillCount", 0);
        Check(!CombatPipeline.IsDelayFastPath(caster, 286, multiSkill: false),
            "支① requires RageFighterSkillCount != 0");

        caster.TrySet("RageFighterSkillCount", 1);
        caster.EnhanceSlots[0] = caster.EnhanceSlots[0] with { MatchIndex = 263 };
        Check(!CombatPipeline.IsDelayFastPath(caster, 286, multiSkill: false),
            "支① excludes mapped index 263");
        caster.EnhanceSlots[0] = caster.EnhanceSlots[0] with { MatchIndex = 0 };

        // ---- ② 第二支：multiSkill ∧ ((obj+1016 == 槽技能号 ∧ 映射号 == 284) ∨ 映射号 == 2001) ----
        caster.TrySet("RageFighterSkillIndex", 0);
        caster.TrySet("MultiSkillIndex", 286);
        caster.EnhanceSlots[0] = caster.EnhanceSlots[0] with { MatchIndex = 284 };
        Check(!CombatPipeline.IsDelayFastPath(caster, 286, multiSkill: false),
            "支② is gated on a4 == 1 (multiSkill)");
        Check(CombatPipeline.IsDelayFastPath(caster, 286, multiSkill: true),
            "支② multiSkill + MultiSkillIndex match + mapped 284 ⇒ fast path");

        caster.TrySet("MultiSkillIndex", 0);
        Check(!CombatPipeline.IsDelayFastPath(caster, 286, multiSkill: true),
            "支② needs MultiSkillIndex to match the slot skill");
        caster.EnhanceSlots[0] = caster.EnhanceSlots[0] with { MatchIndex = 2001 };
        Check(CombatPipeline.IsDelayFastPath(caster, 286, multiSkill: true),
            "支② mapped 2001 fires even without the MultiSkillIndex match (native `||`)");

        // ---- ③ 端到端：快路径让本该被延迟门拒的第二次施法通过 ----
        caster.EnhanceSlots[0] = caster.EnhanceSlots[0] with { MatchIndex = 0 };
        Func<int, int, int>? saved = CombatPipeline.SkillRecordField;
        try
        {
            CombatPipeline.SkillRecordField = (skill, offset) => offset switch
            {
                CombatPipeline.RecordSelfIndex => skill,
                CombatPipeline.RecordDelay => 1000,
                _ => -1,
            };
            CombatPipeline.ResetCounters();
            Check(CombatPipeline.CheckSkillDelay(caster, 286, 0),
                "first cast passes (no previous tick)");
            Check(!CombatPipeline.CheckSkillDelay(caster, 286, 1),
                "second cast within 1000ms is rejected by the delay gate");
            Check(CombatPipeline.DelayGateRejects == 1, "reject counter incremented once");

            caster.TrySet("RageFighterSkillIndex", 286);
            caster.TrySet("RageFighterSkillCount", 1);
            Check(CombatPipeline.CheckSkillDelay(caster, 286, 2),
                "with the fast path armed the same cast passes");
            Check(CombatPipeline.DelayFastPathHits == 1,
                "fast-path hit counter records it (observability)");
        }
        finally
        {
            CombatPipeline.SkillRecordField = saved;
            CombatPipeline.ResetCounters();
        }

        return checks;
    }
}
