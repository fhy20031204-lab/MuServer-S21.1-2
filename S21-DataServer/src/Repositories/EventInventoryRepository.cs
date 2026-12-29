namespace MuServer.DataServer.Repositories;

/// <summary>
/// P0 活动仓库(EventInventory)持久化。原生证据：DataServer SQL 含 INSERT/SELECT/UPDATE。
/// Items 列用 '?' 参数绑定(blob)。注意 BattleCore 跨库镜像：INSERT INTO [BattleCore].[dbo].EventInventory SELECT * ...
/// 该跨库语句暂不纳入参数化模板(需 Linked Server)，仅实现本库读写。
/// </summary>
internal interface IEventInventoryRepository
{
    string GetInsertSql();
    string GetSelectItemsSql();
    string GetSelectNameItemsSql();
    string GetUpdateItemsSql();
}

internal sealed class EventInventoryRepository : IEventInventoryRepository
{
    private const string InsertSql = "INSERT INTO EventInventory (Name,Items,CharacterIndex) VALUES (@Name,@Items,@CharacterIndex)";
    private const string SelectItemsSql = "SELECT Items FROM EventInventory WHERE CharacterIndex=@CharacterIndex";
    private const string SelectNameItemsSql = "SELECT Name,Items FROM EventInventory WHERE CharacterIndex=@CharacterIndex";
    private const string UpdateItemsSql = "UPDATE EventInventory SET Items=@Items WHERE CharacterIndex=@CharacterIndex";

    public string GetInsertSql() => InsertSql;
    public string GetSelectItemsSql() => SelectItemsSql;
    public string GetSelectNameItemsSql() => SelectNameItemsSql;
    public string GetUpdateItemsSql() => UpdateItemsSql;
}
