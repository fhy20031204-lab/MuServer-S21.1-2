namespace MuServer.GameServer;

/// <summary>
/// R172 台架：技能需求门 —— <c>CheckSkillRequireLevel</c> / <c>CheckSkillRequireLeadership</c>
/// 由诚实桩改为真实实现后的边界钉值。
///
/// <para>一手证据 = <c>CSkillManager::AddEnhanceSkill</c>（<c>sub_140464BA0</c>）里**内联**的两段：</para>
/// <code>
/// #1  *((__int16 *)p_n26000 + 92) &lt; v9[73]            // Level(+184,I16) &lt; 记录+292
/// #3  (signed int)(p_n26000[62] + p_n26000[74]) &lt; v9[75]  // Leadership(+248)+AddLeadership(+296) &lt; 记录+300
/// </code>
/// <para>两条都是「小于即拒」，所以<b>等于需求值必须放行</b> —— 台架把等号那一格单独钉住。</para>
/// </summary>
internal static class SelfTestSkillRequirements
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        {
            checks++;
            if (!value) { throw new InvalidOperationException("skill-req: " + message); }
        }

        using var session = new ClientSession(23401, new System.Net.Sockets.TcpClient());
        // ★ Level@184 是**镜像字段**（真相源 = session.Attributes.Level，见 GameObjectStorage），
        //   没有 Attributes 时 TrySet 会静默 no-op —— 台架必须先挂上。
        session.Attributes = new CharacterAttributes();
        var caster = new GameObject(23401, session);

        // 记录：+0 自索引（有效性门）/ +292 等级需求 / +300 领导力需求；其余一律 -1。
        Func<int, int, int>? saved = CombatPipeline.SkillRecordField;
        try
        {
            CombatPipeline.SkillRecordField = (skill, offset) => offset switch
            {
                CombatPipeline.RecordSelfIndex => skill,
                CombatPipeline.RecordRequireLevel => 400,
                CombatPipeline.RecordRequireLeadership => 250,
                _ => -1,
            };

            // ---- ① 等级门（Level@184 I16）----
            Check(caster.TrySet("Level", 400), "caster Level@184 is writable");
            Check(caster.TryGet("Level", out object? lv) && Convert.ToInt32(lv) == 400,
                $"Level round-trips (实得 {lv})");
            Check(CombatPipeline.CheckSkillRequireLevel(caster, 10),
                "Level == requirement ⇒ pass (native rejects only on strict <)");
            Check(caster.TrySet("Level", 401) && CombatPipeline.CheckSkillRequireLevel(caster, 10),
                "Level > requirement ⇒ pass");
            Check(caster.TrySet("Level", 399) && !CombatPipeline.CheckSkillRequireLevel(caster, 10),
                "Level < requirement ⇒ reject (#1 CheckSkillRequireLevel)");

            // ---- ② 领导力门（Leadership@248 + AddLeadership@296）----
            Check(caster.TrySet("Leadership", 250) && caster.TrySet("AddLeadership", 0)
                && CombatPipeline.CheckSkillRequireLeadership(caster, 10),
                "Leadership == requirement ⇒ pass");
            Check(caster.TrySet("Leadership", 200) && caster.TrySet("AddLeadership", 50)
                && CombatPipeline.CheckSkillRequireLeadership(caster, 10),
                "Leadership 200 + AddLeadership 50 == 250 ⇒ pass (the sum is compared, not the base)");
            Check(caster.TrySet("Leadership", 200) && caster.TrySet("AddLeadership", 49)
                && !CombatPipeline.CheckSkillRequireLeadership(caster, 10),
                "Leadership 200 + AddLeadership 49 < 250 ⇒ reject (#3 CheckSkillRequireLeadership)");

            // ---- ③ 记录有效性门（两条都先过 SkillRecordValid）----
            Check(!CombatPipeline.CheckSkillRequireLevel(caster, -1)
                && !CombatPipeline.CheckSkillRequireLeadership(caster, -1),
                "out-of-range skill index ⇒ both gates reject before any numeric compare");

            CombatPipeline.SkillRecordField = (skill, offset) =>
                offset == CombatPipeline.RecordSelfIndex ? 0x0BB8 : 0;      // 自索引越界
            Check(!CombatPipeline.CheckSkillRequireLevel(caster, 10)
                && !CombatPipeline.CheckSkillRequireLeadership(caster, 10),
                "record self-index > 0xBB7 ⇒ both gates reject (native `*v9 > 0xBB7u`)");

            // ---- ④ 击杀数门（KillCount@3456 U8，R173 新落）----
            Check(caster.TrySet("KillCount", 250), "caster KillCount@3456 is writable");
            CombatPipeline.SkillRecordField = (skill, offset) => offset switch
            {
                CombatPipeline.RecordSelfIndex => skill,
                CombatPipeline.RecordRequireKillPoint => 250,
                _ => -1,
            };
            Check(CombatPipeline.CheckSkillRequireKillPoint(caster, 10),
                "KillCount == requirement ⇒ pass (setge)");
            Check(caster.TrySet("KillCount", 249) && !CombatPipeline.CheckSkillRequireKillPoint(caster, 10),
                "KillCount < requirement ⇒ reject (sub_14003E110)");
            Check(caster.TrySet("KillCount", 255) && CombatPipeline.CheckSkillRequireKillPoint(caster, 10),
                "KillCount is an unsigned byte: 255 is readable and passes");
            Check(!CombatPipeline.CheckSkillRequireKillPoint(caster, -1),
                "out-of-range skill index ⇒ reject before any numeric compare");

            // ---- ⑤ 四个需求字段偏移的出处钉值（三份反汇编的立即数）----
            Check(CombatPipeline.RecordRequireLevel == 292,
                "RecordRequireLevel = +0x124 (sub_14003E050 `cmp eax,[r8+0x124]`)");
            Check(CombatPipeline.RecordRequireEnergy == 296,
                "RecordRequireEnergy = +0x128 (sub_14003E090)");
            Check(CombatPipeline.RecordRequireLeadership == 300,
                "RecordRequireLeadership = +0x12c (sub_14003E0D0 `cmp eax,[r8+0x12c]`)");
            Check(CombatPipeline.RecordRequireKillPoint == 304,
                "RecordRequireKillPoint = +0x130 (sub_14003E110 `cmp eax,[r8+0x130]`)");
            Check(CombatPipeline.SkillIndexMax == 0xBB7,
                "skill index ceiling = 0xBB7 (all four bodies open with `cmp edx,0xbb7`)");

            // ---- ⑥ 记录读取器未注入 ⇒ 三道门都拒（不静默放行）----
            CombatPipeline.SkillRecordField = null;
            Check(!CombatPipeline.CheckSkillRequireLevel(caster, 10)
                && !CombatPipeline.CheckSkillRequireLeadership(caster, 10)
                && !CombatPipeline.CheckSkillRequireKillPoint(caster, 10),
                "no record reader wired ⇒ reject (never silently pass)");
        }
        finally
        {
            CombatPipeline.SkillRecordField = saved;
        }

        return checks;
    }
}
