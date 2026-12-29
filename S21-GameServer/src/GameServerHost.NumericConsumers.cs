namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    private CharacterInfoTable? _characterDamageInfo;

    internal void BindCharacterDamageInfo(CharacterInfoTable table)
    {
        _characterDamageInfo = table;
        CombatPipeline.Configuration = table;
        CombatPipeline.AdjustCharacterDamage = (attacker, target, damage) =>
            CharacterDamageRates.Apply(table, attacker, target, damage);
    }

    // This is the normal-attack production seam, after the base physical roll and before
    // MonsterWorld.TryHit. Monster -> player attacks must not receive user outgoing rates.
    internal int ScaleNormalMonsterDamage(MonsterPlayer player, PveStats target, int damage)
        => _characterDamageInfo is { } table
            ? CharacterDamageRates.Apply(table, player.Stats.Type, player.Class, target.Type, 0, damage)
            : damage;
}
