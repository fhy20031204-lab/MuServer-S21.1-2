using MuServer.DataServer.Repositories;

namespace MuServer.DataServer;

/// <summary>
/// 数据层仓库注册表：集中持有所有已实现 SQL 的仓库实例,作为 (head,sub)->feature 映射就绪后的统一接线点。
/// Character 仓储已于 2026-09-15 移除：接口+实现无任何消费点（选角/存盘链路直写 SQL），属死码。
/// 其余 5 个仓储仍保留，等待对应 head 家族接线（如 0x10 AccountLockout、0x75 ArtifactSystem）。
/// </summary>
internal sealed class FeatureRepositoryRegistry
{
    public IAccountLockoutRepository AccountLockout { get; }
    public IAbilityEnhancementCoreRepository AbilityEnhancementCore { get; }
    public IArtifactSystemRepository ArtifactSystem { get; }
    public IEventInventoryRepository EventInventory { get; }
    public IQuestWindowsRepository QuestWindows { get; }

    public FeatureRepositoryRegistry()
    {
        AccountLockout = new AccountLockoutRepository();
        AbilityEnhancementCore = new AbilityEnhancementCoreRepository();
        ArtifactSystem = new ArtifactSystemRepository();
        EventInventory = new EventInventoryRepository();
        QuestWindows = new QuestWindowsRepository();
    }
}
