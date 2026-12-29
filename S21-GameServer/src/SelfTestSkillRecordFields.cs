namespace MuServer.GameServer;

/// <summary>Production-data checks for the evidence-backed Skill.xml record prefix.</summary>
internal static class SelfTestSkillRecordFields
{
    public static int Run()
    {
        int checks = 0;
        void Assert(bool condition, string message)
        {
            checks++;
            if (!condition) throw new InvalidOperationException("Skill record self-test failed: " + message);
        }

        string path = Path.Combine(AppContext.BaseDirectory, "Data", "Skill", "Skill.xml");
        IReadOnlyList<GameObjectSkillRecordTable.Definition> records =
            SkillTableXmlLoader.LoadSkillRecordFields(path, null, out SkillRecordFieldLoadReport report);
        Assert(report.Ok && records.Count == report.Records && records.Count > 900,
            $"S21 Skill.xml should load hundreds of base skill rows ({records.Count}; {report.Error})");

        GameObjectSkillRecordTable.Load(records);
        CombatPipeline.SkillRecordField = GameObjectSkillRecordTable.ReadField;
        int mana = CombatPipeline.GetSkillMana(1);
        Assert(mana >= 0 && GameObjectSkillRecordTable.ReadField(1, CombatPipeline.RecordSelfIndex) == 1,
            "Skill.xml Index and Mana are available to SkillRecordField");
        Assert(GameObjectSkillRecordTable.ReadField(1, CombatPipeline.RecordBpCost) >= 0
               && GameObjectSkillRecordTable.ReadField(1, CombatPipeline.RecordDelay) >= 0
               && GameObjectSkillRecordTable.ReadField(1, CombatPipeline.RecordRequireEnergy) >= 0,
            "documented BP, Delay, and RequireEnergy columns are available");
        Assert(GameObjectSkillRecordTable.ReadField(1, CombatPipeline.RecordClassRequireBase) is 0 or 1,
            "class requirement field comes from Skill.xml class flag");
        Assert(GameObjectSkillRecordTable.ReadField(1, 4) == -1
               && GameObjectSkillRecordTable.ReadField(1, GameObjectSkillRecordTable.HeaderSize) == -1,
            "name bytes and MasterSkillTree class blocks remain unavailable instead of being fabricated");
        Assert(GameObjectSkillRecordTable.ReadField(-1, CombatPipeline.RecordManaCost) == -1
               && GameObjectSkillRecordTable.ReadField(2999, CombatPipeline.RecordManaCost) == -1,
            "invalid and absent skill records return the native invalid sentinel");

        var caster = new GameObject(1, null);
        Assert(caster.TrySet("Mana", (float)mana), "test caster Mana field can be set");
        Assert(CombatPipeline.CheckSkillMana(caster, 1),
            "Mana door passes when the caster has the source table's exact mana cost");
        Assert(caster.TrySet("Mana", (float)Math.Max(0, mana - 1)), "test caster Mana can be lowered");
        Assert(!CombatPipeline.CheckSkillMana(caster, 1),
            "Mana door rejects one point below the source table's requirement");

        GameObjectSkillRecordTable.Clear();
        Assert(CombatPipeline.GetSkillMana(1) == -1 && !CombatPipeline.CheckSkillMana(caster, 1),
            "cleared table leaves the record/Mana door fail-closed");
        CombatPipeline.SkillRecordField = null;
        return checks;
    }
}
