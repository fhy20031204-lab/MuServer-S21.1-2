namespace MuServer.DataServer.Repositories;

/// <summary>
/// P0 每日任务窗口(QuestWindows)持久化。原生证据：DataServer SQL 含 SELECT/UPDATE。
/// 二进制真名是 QuestWindows(不是我们重写版的 QuestWindowsPath 配置键);每日重置语句含动态列 QuestStart_%d/QuestNum_%d/...
/// 动态列由 quest 索引拼出,故 UpdateDailyReset 为模板,实际列名在运行时按索引格式化。
/// 同时印证重写版 QuestWindowsStore.cs 的"每账号每日完成限制"机制确实存在。
/// </summary>
internal interface IQuestWindowsRepository
{
    string GetSelectSql();
    string GetDailyResetTemplate();
}

internal sealed class QuestWindowsRepository : IQuestWindowsRepository
{
    private const string SelectSql = "SELECT * FROM QuestWindows WHERE CharacterIndex=@CharacterIndex";

    // 原生: UPDATE QuestWindows SET QuestStart_%d=0,QuestNum_%d=0,QuestDaily_%d=0,QuestCnt_%d_0=0,...,QuestCnt_%d_4=0 WHERE QuestDaily_%d=1
    // %d 为 quest 索引,运行时按索引格式化列名。
    private const string DailyResetTemplate =
        "UPDATE QuestWindows SET QuestStart_{0}=0,QuestNum_{0}=0,QuestDaily_{0}=0," +
        "QuestCnt_{0}_0=0,QuestCnt_{0}_1=0,QuestCnt_{0}_2=0,QuestCnt_{0}_3=0,QuestCnt_{0}_4=0 WHERE QuestDaily_{0}=1";

    public string GetSelectSql() => SelectSql;
    public string GetDailyResetTemplate() => DailyResetTemplate;
}
