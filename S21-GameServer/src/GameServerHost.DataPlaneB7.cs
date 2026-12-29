namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    /// <summary>
    /// R167 · B7：数据面装载器收口 —— <c>ItemToolTipLevel</c> + <c>ArchangelUpgrade</c>。
    ///
    /// <para><b>为什么单独一刀</b>：这两件是 <c>_r140_loader_gap.tsv</c> 52 张表里最后两个
    /// 「装载器已定位、本仓未实现」的件（第 51/52 行）。补上后本仓 52/52 装载器全落。</para>
    ///
    /// <para><b>原生驱动者</b>：两件都不在 <c>sub_14043D8F0</c> 的编排链里，各有独立编排器 ——
    /// <c>ItemToolTipLevel</c> ← <c>sub_14043B850</c>（PathInfo 槽 <c>+14088</c>）、
    /// <c>ArchangelUpgrade</c> ← <c>sub_14043B0A0</c>（PathInfo 槽 <c>+44300</c>）。本仓按同一
    /// <see cref="GameServerConfig.ResolvePathInfo"/> 口径解析路径，两件在同一次装载里落表。</para>
    ///
    /// <para><b>消费现状（如实）</b>：<c>ItemToolTipLevel</c> = <b>GS 零读者</b>（只建表）；
    /// <c>ArchangelUpgrade</c> = 消费者 <c>sub_1402F2260</c> 已定界，但依赖尚未建模的
    /// 32 槽 × 312B 合成窗（<c>sess+1248</c>）⇒ 本刀只落表，合成链不在本刀假装已接。</para>
    /// </summary>
    internal void LoadDataPlaneB7(string pathInfoFile)
    {
        string Resolve(string key, string fallback, out string[] tried) =>
            GameServerConfig.ResolvePathInfo(key: key, fallback: fallback,
                pathInfoFile: pathInfoFile, baseDirectory: AppContext.BaseDirectory, tried: out tried);

        ItemToolTipLevelTable toolTip = ItemToolTipLevelTable.Load(
            Resolve("ItemToolTipLevel", _config.ItemToolTipLevelDataPath, out string[] toolTipTried), _log);
        ItemToolTipLevelTable.Install(toolTip);
        if (toolTip.KeyCount == 0)
        {
            _log.Warn("[ItemToolTipLevel] ★ 空表（原版 GS 零读者，无玩法影响）。" +
                $"试过的候选：{string.Join(" | ", toolTipTried)}");
        }

        ArchangelUpgradeMixTable archangel = ArchangelUpgradeMixTable.Load(
            Resolve("ArchangelUpgrade", _config.ArchangelUpgradeDataPath, out string[] archangelTried), _log);
        ArchangelUpgradeMixTable.Install(archangel);
        if (archangel.Count == 0)
        {
            _log.Warn("[ArchangelUpgrade] ★ 空表 ⇒ 0x86/0x87 AbsoluteArchangel 合成查表恒空。" +
                $"试过的候选：{string.Join(" | ", archangelTried)}");
        }

        // ★ R167 追加：QuestWindows（PathInfo 键 CustomQuestWindows）。装载器/表类落码，
        //   但部署件 Data\Custom\QuestWindows.xml 在两棵树下都不存在 ⇒ 生产恒空表（数据件缺口）。
        QuestWindowsTable questWindows = new QuestWindowsManager(_config, _log).Load(pathInfoFile);

        _log.Info($"[LoaderB7] itemToolTipLevel={toolTip.KeyCount}/{toolTip.RowCount} " +
            $"archangelUpgrade={archangel.Count}/type{archangel.OptionUpgradeType} " +
            $"questWindows={questWindows.TabCount}/{questWindows.QuestCount}");
    }
}
