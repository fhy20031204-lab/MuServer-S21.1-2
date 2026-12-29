namespace MuServer.GameServer;

/// <summary>
/// S21 QuestWindows 设施（S21 新增；原版 21 处串，装载器 <c>sub_14042C7F0</c>、
/// 门函数 <c>sub_14042FFA0</c>、DS 回帧 <c>sub_140430A60</c>、Lua 访问器 4 个）。
///
/// <para><b>2026-11-01 R167 现状（本类此前是 19 行死桩：零 <c>new</c>、零引用）</b>：</para>
/// <list type="bullet">
/// <item>✅ 装载器/表类已落：<see cref="QuestWindowsTable"/> 按 <c>sub_14042C7F0</c> 的
/// 36 个属性名 + 6 个元素名逐条建模（含 <c>Enable</c> 的 <c>'1'/T/y</c> 真值口径）。</item>
/// <item>⛔ <b>部署件缺失</b>：PathInfo 键 <c>CustomQuestWindows</c> → <c>Custom\QuestWindows.xml</c>，
/// 本仓 <c>Data\Custom\</c> 只有 <c>CustomJewel.txt</c>，一键端 <c>Data\Custom\</c> 24 件里也没有该件
/// ⇒ 生产上恒为空表。这一条是<b>数据件缺口</b>，不是本仓代码缺口。</item>
/// <item>⛔ 仍缺（代码侧，如实登记）：<c>C1 12 xx</c> 账号连接上报的 DS 握手
/// （<c>sub_140430A60</c> 的 <c>DGMuQuestReqQuestListRecv</c>：账号名比对 + 三 tab 的
/// 起始下标/日限字节/5 个 u16 计数落地）、<c>GDReqQuesWindowsInfoSend</c> 上行、
/// <c>F4/28</c> 客户端帧的 6B 回帧 <c>C1 06 F4 28 ⟨tab⟩ 01</c> 接线、
/// 以及 4 个 Lua 访问器（<c>QuestWindowsStart/Num/Count/Daily</c>，伪码
/// <c>sub_14007DA10/DB10/DC10/DD10</c>）。</item>
/// </list>
///
/// <para>⇒ 本类当前职责只有一条：**把表装载并安装**，供后续 DS/帧层接线时直接取用；
/// 不伪造「日限已生效」。</para>
/// </summary>
internal sealed class QuestWindowsManager
{
    private readonly GameServerConfig _config;
    private readonly ServerLog _log;

    public QuestWindowsManager(GameServerConfig config, ServerLog log) { _config = config; _log = log; }

    /// <summary>已安装的表（<see cref="QuestWindowsTable.Empty"/> = 缺件）。</summary>
    internal QuestWindowsTable Table { get; private set; } = QuestWindowsTable.Empty;

    /// <summary>按 <c>[PathInfo] CustomQuestWindows</c> 装载并安装；缺件 ⇒ 空表（不刷 WARN）。</summary>
    internal QuestWindowsTable Load(string pathInfoFile)
    {
        string path = GameServerConfig.ResolvePathInfo(
            pathInfoFile: pathInfoFile, key: "CustomQuestWindows", fallback: _config.QuestWindowsPath,
            baseDirectory: AppContext.BaseDirectory, tried: out string[] tried);
        Table = QuestWindowsTable.Load(path, _log);
        QuestWindowsTable.Install(Table);
        if (Table.TabCount == 0)
        {
            _log.Info("[QuestWindows] 空表 ⇒ 0x22 的 `QuestWindows.PickUpItem rejected` 门与 " +
                "`C1 12 xx` 日限链均无状态源；部署件候选：" + string.Join(" | ", tried));
        }

        return Table;
    }
}
