namespace MuServer.DataServer.Repositories;

/// <summary>
/// P0 能力强化核心(AbilityEnhancementCore)持久化。原生证据：DataServer SQL 中含该表的 INSERT/SELECT/UPDATE。
/// 字段 account/name/CharacterIndex/Inventory；Inventory 用 '?' 参数绑定 -> 印证 InventoryCodec 的定长 blob 透传。
/// </summary>
internal interface IAbilityEnhancementCoreRepository
{
    string GetInsertSql();
    string GetSelectSql();
    string GetUpdateSql();
}

internal sealed class AbilityEnhancementCoreRepository : IAbilityEnhancementCoreRepository
{
    private const string InsertSql =
        "INSERT INTO AbilityEnhancementCore (account,name,CharacterIndex,Inventory) VALUES (@Account,@Name,@CharacterIndex,@Inventory)";

    private const string SelectSql = "SELECT * FROM AbilityEnhancementCore WHERE CharacterIndex=@CharacterIndex";

    private const string UpdateSql = "UPDATE AbilityEnhancementCore SET Inventory=@Inventory WHERE CharacterIndex=@CharacterIndex";

    public string GetInsertSql() => InsertSql;
    public string GetSelectSql() => SelectSql;
    public string GetUpdateSql() => UpdateSql;
}
