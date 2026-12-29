namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    private MonsterWorld? _monsterWorld;
    // P0 怪物数据面：Manager/Elite/BackSpining/Skill×3/AI×5。除 MonsterSetBase 外尚无消费面，
    // 这里只保留装载结果并暴露 TryGet（见 MonsterDataPlane）。
    private MonsterDataPlane? _monsterData;
    internal MonsterDataPlane? MonsterData => _monsterData;
    internal int MonsterWorldCapacity => _monsterWorld?.Capacity ?? 0;
    internal int ActiveMonsterWorldObjects => _monsterWorld?.ActiveCount ?? 0;
    internal IReadOnlyList<MonsterView> CaptureMonsterViewsForTest() => _monsterWorld?.CaptureViews() ?? [];
    /// <summary>台架探针：按对象号取对象（含怪物/NPC 非玩家槽）。</summary>
    internal GameObject? ResolveObjectForTest(int index) => _objectTable?.GetUser(index);

    // ★ 2026-10-25 JS 联动轮：JoinServer 链路的接收侧状态（原 sub_1403A22E0 的 case 64/65/80 落点）。
    //   _joinServerCounts = 300 槽互联服人数表的最小像（原 qword_148AF5814；FreeChannelSwitch 消费面未建模）；
    //   _joinServerInfo = 服务数据回放 IP→74B 的最小像（原 sub_1402BA100 的 std::map；无消费面）。
    private readonly System.Collections.Concurrent.ConcurrentDictionary<ushort, JoinServerLinkProtocol.ServerCount> _joinServerCounts = new();
    private readonly MuServer.Protocol.ExpiringReportCache _joinServerInfo = new();

    // ★ 2026-10-25 JS 联动轮：0x20 人数上报的脏检查缓存（原 sub_14035F820:442 的四个
    //   dword_1448292xx；原版在连接断开时清零 ⇒ 重连后第一拍必发。本仓以「上游未连时视为脏」同义复刻）。
    private int _joinUserCountLastCur = -1;
    private int _joinUserCountLastMax = -1;
    private int _joinUserCountLastPercent = -1;

    private void LoadMonsterWorld(GameObjectTable objects)
    {
        string pathInfo = GameServerConfig.ResolveDataPath(_config.PathInfoDataPath,
            AppContext.BaseDirectory, out var pathTried) ?? pathTried[0];
        _monsterData = MonsterDataPlane.Load(_config, pathInfo, _log);
        string rewardMapPath = GameServerConfig.ResolvePathInfo(pathInfo, "MapManager",
            _config.MapManagerDataPath, AppContext.BaseDirectory, out _);
        try { _monsterRewardMapRates = MonsterRewardMapRates.Load(rewardMapPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or InvalidDataException)
        { _log.Warn($"[MonsterReward] MapManager unavailable: {e.Message}; reward map rates default to 100"); }
        // 同一份 MapManager 行也是 sub_1404AD190 地图开放门的数据源（+0 Index / +56 GensBattle）。
        MonsterRewardMapRates.Install(_monsterRewardMapRates);
        string definitions = GameServerConfig.ResolveDataPath(_config.MonsterDataPath,
            AppContext.BaseDirectory, out string[] definitionTried) ?? definitionTried[0];
        string spawnDirectory = MonsterSpawnDirectory.ResolveDirectory(_config.MonsterSetBaseDataDirectory,
            AppContext.BaseDirectory, out string[] spawnDirectoryTried) ?? spawnDirectoryTried[0];
        TryLoadMonsterWorld(() =>
        {
            var data = MonsterSpawnData.LoadDefinitions(definitions);
            MonsterDirectoryLoad load;
            if (string.IsNullOrEmpty(_config.MonsterSetBaseMaps))
            {
                string legacy = GameServerConfig.ResolveDataPath(_config.MonsterSetBaseDataPath,
                    AppContext.BaseDirectory, out var legacyTried) ?? legacyTried[0];
                var spawns = MonsterSpawnData.LoadSpawns(legacy, _config.MonsterSetBaseMap, out int events);
                load = new(spawns, [new(_config.MonsterSetBaseMap, "loaded", legacy, spawns.Count,
                    spawns.Sum(s => s.Quantity), events, null)]);
                _log.Info("[MonsterWorld] explicit legacy single-file configuration retained; set MonsterSetBaseMaps to opt into directory mode");
            }
            else { load = MonsterSpawnDirectory.Load(spawnDirectory, _config.MonsterSetBaseMaps); }
            foreach (MonsterMapSpawnLoad map in load.Maps)
            {
                if (map.Status == "loaded")
                {
                    _log.Info($"[MonsterWorld] map={map.Map} file={map.File} rows={map.Rows} " +
                        $"capacity={map.Capacity} eventRowsDeferred={map.DeferredEvents}");
                    if (map.Error is not null)
                    {
                        _log.Warn($"[MonsterWorld] map={map.Map} {map.Error}");
                    }
                }
                else
                {
                    _log.Warn($"[MonsterWorld] map={map.Map} config {map.Status}: {map.Error}; " +
                        $"file={map.File ?? spawnDirectory}");
                }
            }
            // Spawn() binds each resident's AI. Install the runners before the first Tick;
            // assigning them afterwards leaves every initially spawned resident without AI until respawn.
            var world = new MonsterWorld(objects, data, load.Spawns)
            {
                SkillCasting = _monsterSkillCasting ??= new MonsterSkillCasting(_monsterData),
                Ai = _monsterAi ??= new MonsterAiAutomata(_monsterData),
                AiMovePaths = _monsterData?.MovePath,
            };
            try { world.Tick(Environment.TickCount64); }
            catch { world.Dispose(); throw; }
            _monsterWorld = world;
            if (_luaInterp is not null)
            {
                int errorsBefore = _luaInterp.Errors.Count;
                _luaInterp.LoadScriptFile(_luaInterp.Paths.Character);
                _monsterCalcReady = _luaInterp.Errors.Count == errorsBefore
                    && _luaInterp.Underlying.Globals.Get("CharacterCalcBasicDamage").Type
                        == MoonSharp.Interpreter.DataType.Function;
                if (!_monsterCalcReady)
                    _log.Warn($"[Lua/CharacterCalc] configured module unavailable: {_luaInterp.Paths.Character}");
            }
            _log.Info($"[MonsterWorld] maps={string.Join(',', load.Maps.Where(map => map.Status == "loaded").Select(map => map.Map))} " +
                $"definitions={data.Count} active={world.ActiveCount}/{world.Capacity} " +
                $"eventRowsDeferred={load.DeferredEvents}; source={spawnDirectory}");
        }, exception =>
        {
            _log.Warn($"[MonsterWorld] load failed: {exception.Message}; definitions={definitions}; " +
                $"spawnDirectory={spawnDirectory}; maps={_config.MonsterSetBaseMaps}");
        });
    }

    internal static bool IsRecoverableMonsterWorldFailure(Exception exception)
        => exception is IOException or UnauthorizedAccessException or System.Xml.XmlException
            or InvalidOperationException or InvalidDataException;

    internal static bool TryLoadMonsterWorld(Action load, Action<Exception> warn)
    {
        try { load(); return true; }
        catch (Exception exception) when (IsRecoverableMonsterWorldFailure(exception))
        { warn(exception); return false; }
    }

    private async Task MonsterTickLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                BackgroundTickGuard.Run("MonsterWorld", _log, () =>
                {
                    long now = Environment.TickCount64;
                    _monsterWorld?.Tick(now);
                    if (_config.EnableMonsterSimulation && _monsterWorld is { } world)
                    {
                        world.TickAi(now, CaptureMonsterPlayers());
                        DispatchMonsterEvents();
                        // 2026-10-25 统一视口轮：怪物出现/移除不再在此拍维护 ——
                        // 与玩家/物品共用 GroundTick 里的 TickViewports 一拍（同一份 A/B 成员关系）。
                    }
                });
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }
}
