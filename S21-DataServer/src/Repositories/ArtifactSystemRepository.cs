namespace MuServer.DataServer.Repositories;

/// <summary>
/// P0 神器系统(ArtifactSystem)持久化。原生证据：DataServer SQL 含 DELETE/INSERT/SELECT/UPDATE 四类。
/// ItemInfo 列用 '?' 参数绑定(blob)；主键 (Slot,GroupIndex,CharacterIndex)。
/// </summary>
internal interface IArtifactSystemRepository
{
    string GetDeleteByCharSql();
    string GetDeleteBySlotSql();
    string GetInsertSql();
    string GetSelectSql();
    string GetUpdateSlotSql();
}

internal sealed class ArtifactSystemRepository : IArtifactSystemRepository
{
    private const string DeleteByCharSql = "DELETE FROM ArtifactSystem WHERE CharacterIndex=@CharacterIndex";
    private const string DeleteBySlotSql = "DELETE FROM ArtifactSystem WHERE Slot=@Slot AND GroupIndex=@GroupIndex AND CharacterIndex=@CharacterIndex";
    private const string InsertSql =
        "INSERT INTO ArtifactSystem (Account,Name,GroupIndex,Slot,ArtifactLevel,ArtifactColor,ItemInfo,CharacterIndex) " +
        "VALUES (@Account,@Name,@GroupIndex,@Slot,@ArtifactLevel,@ArtifactColor,@ItemInfo,@CharacterIndex)";
    private const string SelectSql = "SELECT * FROM ArtifactSystem WHERE CharacterIndex=@CharacterIndex";
    private const string UpdateSlotSql = "UPDATE ArtifactSystem SET Slot=@Slot WHERE Slot=@OldSlot AND GroupIndex=@GroupIndex AND CharacterIndex=@CharacterIndex";

    public string GetDeleteByCharSql() => DeleteByCharSql;
    public string GetDeleteBySlotSql() => DeleteBySlotSql;
    public string GetInsertSql() => InsertSql;
    public string GetSelectSql() => SelectSql;
    public string GetUpdateSlotSql() => UpdateSlotSql;
}
