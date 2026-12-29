namespace MuServer.GameServer;

/// <summary>
/// sub_1402BD460 LABEL_414: user outgoing damage, before context-specific modifiers.
/// dword_1444D542C/5430/545C/549C/54DC are fields of the configuration object
/// at 0x1444C54F0 (slots 16335/16336/16347/16363/16379), not unrelated globals.
/// Reflection (a11 != 0), elemental damage and event modifiers are separate paths.
/// </summary>
internal static class CharacterDamageRates
{
    internal static int Apply(CharacterInfoTable table, int attackerType, int attackerClass,
        int targetType, int targetClass, int damage, bool reflection = false)
    {
        if (damage <= 0 || attackerType != GameObject.ObjectTypeUser || reflection) { return damage; }
        // Never use the -1 returned by the table's checked accessors as a percentage.
        if ((uint)attackerClass >= CharacterInfoTable.ClassCount) { return 0; }
        if (targetType == GameObject.ObjectTypeUser)
        {
            if ((uint)targetClass >= CharacterInfoTable.ClassCount) { return 0; }
            // Each division truncates separately. Native PvP products are signed dwords.
            damage = unchecked(table.GeneralDamageRatePvP * damage) / 100;
            damage = unchecked(table.RateFor(CharacterRateFamily.DamageRatePvP, attackerClass) * damage) / 100;
            return unchecked(table.DamageRateTo(attackerClass, targetClass) * damage) / 100;
        }

        damage = unchecked(table.GeneralDamageRatePvM * damage) / 100;
        // The second PvM product is widened in the native reciprocal-division expression.
        return unchecked((int)((long)table.RateFor(CharacterRateFamily.DamageRatePvM, attackerClass) * damage / 100));
    }

    internal static int Apply(CharacterInfoTable table, GameObject attacker, GameObject target, int damage)
    {
        damage = Apply(table, Read(attacker, "Type"), Read(attacker, "Class"),
            Read(target, "Type"), Read(target, "Class"), damage);
        // LABEL_414: mutually registered DuelUser takes priority over Gens/event maps.
        return damage > 0 && attacker.CheckDuelWith(target)
            ? unchecked((int)((long)table.DuelDamageRate * damage / 100)) : damage;
    }

    private static int Read(GameObject entity, string name)
        => entity.TryGet(name, out object? value) && value is not null ? Convert.ToInt32(value) : -1;
}
