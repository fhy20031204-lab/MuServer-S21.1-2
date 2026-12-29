namespace MuServer.DataServer.Repositories;

/// <summary>
/// P0 账号封禁/锁区持久化。原生证据：DataServer 502 条 SQL 中含 AccountLockout 的 INSERT/SELECT/UPDATE。
/// 15 列：Account/LastAddress/HWID/State/Trade/Inventory/Warehouse/PersonalShop/Buy/Sell/ChaosMix/CashShop/Chat/Post/AccountIndex。
/// 原生用混合拼接('%s'/'%I64d')与 ODBC '?'，这里统一改成 @参数化模板(SqlClient 风格)。
/// </summary>
internal interface IAccountLockoutRepository
{
    string GetInsertSql();
    string GetSelectSql();
    string GetUpdateSql();
}

internal sealed class AccountLockoutRepository : IAccountLockoutRepository
{
    private const string InsertSql =
        "INSERT INTO AccountLockout (Account,LastAddress,HWID,State,Trade,Inventory,Warehouse,PersonalShop,Buy,Sell,ChaosMix,CashShop,Chat,Post,AccountIndex) " +
        "VALUES (@Account,@LastAddress,@HWID,@State,@Trade,@Inventory,@Warehouse,@PersonalShop,@Buy,@Sell,@ChaosMix,@CashShop,@Chat,@Post,@AccountIndex)";

    private const string SelectSql = "SELECT * FROM AccountLockout WHERE AccountIndex=@AccountIndex";

    private const string UpdateSql =
        "UPDATE AccountLockout SET LastAddress=@LastAddress,HWID=@HWID,State=@State,Trade=@Trade,Inventory=@Inventory," +
        "Warehouse=@Warehouse,PersonalShop=@PersonalShop,Buy=@Buy,Sell=@Sell,ChaosMix=@ChaosMix,CashShop=@CashShop,Chat=@Chat,Post=@Post " +
        "WHERE AccountIndex=@AccountIndex";

    public string GetInsertSql() => InsertSql;
    public string GetSelectSql() => SelectSql;
    public string GetUpdateSql() => UpdateSql;
}
