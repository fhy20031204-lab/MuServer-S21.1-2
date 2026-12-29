namespace MuServer.GameServer;

/// <summary>
/// R176 台架：法魔爆炸（<c>sub_140479820</c>）的两个「以为未建模、其实早有定名」字段。
///
/// <para>① <c>obj+5512</c> = <c>AddSplashDamage</c> —— 伪码第 77 行
/// <c>n715827882 = *(_DWORD *)(p_n0x658F + 5512) + a4;</c>（伤害 = 本字段 + 脚本 bonus）；
/// ② <c>obj+5284</c> = <c>SkillExplosionCount</c> —— 伪码第 141 行
/// <c>*(_DWORD *)(p_n0x658F + 5284) = 0;</c>（收尾清零）。</para>
/// </summary>
internal static class SelfTestSplashDamageFields
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        {
            checks++;
            if (!value) { throw new InvalidOperationException("splash-fields: " + message); }
        }

        // 字段必须真的能读写（这是「未建模」断言过期的最直接反证）。
        using var session = new ClientSession(23601, new System.Net.Sockets.TcpClient());
        session.Attributes = new CharacterAttributes();
        var caster = new GameObject(23601, session);
        Check(caster.TrySet("AddSplashDamage", 777)
            && caster.TryGet("AddSplashDamage", out object? splash) && Convert.ToInt32(splash) == 777,
            "AddSplashDamage@5512 is a writable/readable object field");
        Check(caster.TrySet("SkillExplosionCount", 9)
            && caster.TryGet("SkillExplosionCount", out object? count) && Convert.ToInt32(count) == 9,
            "SkillExplosionCount@5284 is a writable/readable object field");

        // 端到端：爆炸打空视口时也必须把 5284 清零（原版末行无条件写）。
        Func<int, int, int>? savedRecord = CombatPipeline.SkillRecordField;
        try
        {
            CombatPipeline.SkillRecordField = (skill, offset) => offset switch
            {
                CombatPipeline.RecordSelfIndex => skill,
                _ => -1,
            };
            CombatPipeline.ResetCounters();
            caster.TrySet("SkillExplosionCount", 9);
            Check(CombatPipeline.MagicGladiatorExplosion(caster, 10, bonus: 0.0),
                "MagicGladiatorExplosion returns true with an empty viewport");
            Check(caster.TryGet("SkillExplosionCount", out object? after) && Convert.ToInt32(after) == 0,
                "obj+5284 SkillExplosionCount is cleared to 0 at the end (native line 141)");
        }
        finally
        {
            CombatPipeline.SkillRecordField = savedRecord;
            CombatPipeline.ResetCounters();
        }

        return checks;
    }
}
