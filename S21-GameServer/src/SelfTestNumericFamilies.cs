namespace MuServer.GameServer;

/// <summary>
/// 数值面第二族：<c>GameServerInfo - ChaosMix.dat</c> → <see cref="ChaosMixInfoTable"/>、
/// <c>GameServerInfo - Custom.dat</c> → <see cref="CustomInfoTable"/>、
/// <c>GameServerInfo - Event.dat</c> → <see cref="EventInfoTable"/> 的生产接线自检。
///
/// <para><b>覆盖四块</b>：</para>
/// <list type="number">
/// <item>部署件实测：三份 <c>ResolveDataPath</c> 解析 + 字节数（19,296 / 4,362 / 2,516）+
///   <c>LoadedKeyCount</c> / <c>MissingKeyCount</c> / <c>SourceKeys.Count</c> 真值。</item>
/// <item>真值抽查：三件各取若干真实键逐条断言（含负值 <c>-1</c>、非 0 第三参、以及
///   ChaosMix 的「文件 100 / 表内 50」拼写冲突）。</item>
/// <item>缺键语义：临时文件只给部分键 ⇒ 缺的站点读原版第三参（0 / 30 / 90 等），
///   <b>不是</b>「未装载」哨兵，且 <c>MissingKeyCount</c> 如实 &gt; 0。</item>
/// <item>错误件（空文件 / 非 ini / 缺件）⇒ 空表但 <c>Current</c> 不抛、<c>LoadedKeyCount == 0</c>。</item>
/// </list>
///
/// <para>★ 三件消费态一律 = <b>接而未消费</b>：本自检只证明「装载 + 访问口 + 对账数字」成立，
/// 不证明任何合成/活动/挂机行为生效。</para>
/// </summary>
internal static class SelfTestNumericFamilies
{
    public static int Run()
    {
        int checks = 0;
        void Assert(bool condition, string message)
        {
            checks++;
            if (!condition)
            {
                throw new InvalidOperationException("NumericFamilies self-test failed: " + message);
            }
        }

        var config = new GameServerConfig();

        // ── ① 部署件实测：ChaosMix ──────────────────────────────────
        string? chaosMixPath = GameServerConfig.ResolveDataPath(
            config.ChaosMixInfoDataPath, AppContext.BaseDirectory, out string[] chaosMixTried);
        Assert(chaosMixPath is not null,
            "ChaosMixInfoDataPath 必须解析到部署件；试过： " + string.Join(" | ", chaosMixTried));
        Assert(new FileInfo(chaosMixPath!).Length == 19_296,
            $"ChaosMix 部署件应为 19,296 B，实测 {new FileInfo(chaosMixPath!).Length}");

        ChaosMixInfoTable chaosMix = ChaosMixInfoTable.Load(chaosMixPath!, null, out string? chaosMixError);
        Assert(chaosMixError is null, "ChaosMix 装载不应报错，实测：" + chaosMixError);
        Assert(chaosMix.LoadedKeyCount == 363,
            $"ChaosMix 部署件应读到 363 站点，实测 {chaosMix.LoadedKeyCount}");
        Assert(chaosMix.MissingKeyCount == 11,
            $"ChaosMix 应落空 11 站点，实测 {chaosMix.MissingKeyCount}：{string.Join(", ", chaosMix.MissingKeys)}");
        Assert(ChaosMixInfoTable.SourceKeys.Count == ChaosMixInfoTable.SiteCount,
            "ChaosMix SourceKeys 应等于站点数");
        Assert(ChaosMixInfoTable.SiteCount == 374, $"ChaosMix 站点数应为 374，实测 {ChaosMixInfoTable.SiteCount}");
        Assert(ChaosMixInfoTable.FirstSlot == 15948 && ChaosMixInfoTable.LastSlot == 16322,
            "ChaosMix 槽界应为 15948..16322");
        Assert(ChaosMixInfoTable.UnreadFileKeys.Count == 8,
            $"ChaosMix 未读键应为 8，实测 {ChaosMixInfoTable.UnreadFileKeys.Count}");

        // ── ② ChaosMix 真值抽查 ─────────────────────────────────────
        for (int level = 0; level < ChaosMixInfoTable.AccountLevelCount; level++)
        {
            Assert(chaosMix.RateFor(ChaosMixRateFamily.ChaosItemMixRate, level) == -1,
                $"ChaosItemMixRate[AL{level}] 应为 -1（文件值），实测 {chaosMix.RateFor(ChaosMixRateFamily.ChaosItemMixRate, level)}");
        }

        Assert(chaosMix.RateFor(ChaosMixRateFamily.DevilSquareMixRate1, 0) == 80,
            $"DevilSquareMixRate1_AL0 应为 80，实测 {chaosMix.RateFor(ChaosMixRateFamily.DevilSquareMixRate1, 0)}");
        Assert(chaosMix.Wing1MaxRate == 100, $"Wing1MaxRate 应为 100，实测 {chaosMix.Wing1MaxRate}");
        Assert(chaosMix.Wing2MaxRate == 90, $"Wing2MaxRate 应为 90，实测 {chaosMix.Wing2MaxRate}");
        Assert(chaosMix.Wing3MaxRate == 40, $"Wing3MaxRate 应为 40，实测 {chaosMix.Wing3MaxRate}");
        Assert(chaosMix.Wing3RelicMaxRate == 24, $"Wing3RelicMaxRate 应为 24，实测 {chaosMix.Wing3RelicMaxRate}");
        Assert(chaosMix.Wing4MaxRate == 40, $"Wing4MaxRate 应为 40，实测 {chaosMix.Wing4MaxRate}");
        Assert(chaosMix.Wing5RelicMaxRate == 24, $"Wing5RelicMaxRate 应为 24，实测 {chaosMix.Wing5RelicMaxRate}");
        Assert(chaosMix.ElementConvertionEnabled == 1,
            $"ElementConvertionEnabled 应为 1，实测 {chaosMix.ElementConvertionEnabled}");
        Assert(chaosMix.ElementalTalismanOfLuckRate == 10,
            $"ElementalTalismanOfLuckRate 应为 10，实测 {chaosMix.ElementalTalismanOfLuckRate}");
        Assert(chaosMix.RateFor(ChaosMixRateFamily.LegendaryEnhancemetStage, 0) == 50,
            "LegendaryEnhancemetStage_AL0 应为 50（文件里有此键）");
        Assert(chaosMix.RateFor(ChaosMixRateFamily.LegendaryImperialEnhancemetStageElite, 3) == 60,
            "LegendaryImperialEnhancemetStageElite_AL3 应为 60");

        // ★ 拼写冲突：文件写 LegendaryImperailEnhancemetStag_AL0 = 100，装载器读 …EnhancemetStage_AL0
        //   ⇒ 原版缺键 ⇒ 第三参 50。这里把「表内 50」钉住，防止有人顺手把键名"修"成文件那版。
        Assert(chaosMix.RateFor(ChaosMixRateFamily.LegendaryImperailEnhancemetStage, 0) == 50,
            $"LegendaryImperailEnhancemetStage_AL0 应取第三参 50（文件里的 …Stag_ 键读不到），" +
            $"实测 {chaosMix.RateFor(ChaosMixRateFamily.LegendaryImperailEnhancemetStage, 0)}");
        Assert(ChaosMixInfoTable.UnreadFileKeys.Contains("LegendaryImperailEnhancemetStag_AL0"),
            "UnreadFileKeys 必须登记文件侧的 …EnhancemetStag_AL0");
        Assert(chaosMix.ChaosCardMixSwitch == 0,
            $"ChaosCardMixSwitch 缺键应读第三参 0，实测 {chaosMix.ChaosCardMixSwitch}");
        Assert(chaosMix.Get(ChaosMixInfoTable.HoleSlot) == 0,
            $"空洞槽 {ChaosMixInfoTable.HoleSlot} 应读 0");
        Assert(chaosMix.Get(0) == 0 && chaosMix.Get(99_999) == 0, "越界槽应读 0");
        Assert(chaosMix.RateFor(ChaosMixRateFamily.ChaosItemMixRate, -1) == -1, "level −1 应返回哨兵 −1");
        Assert(chaosMix.RateFor(ChaosMixRateFamily.ChaosItemMixRate, 4) == -1, "level 4 应返回哨兵 −1");
        Assert(chaosMix.RateFor((ChaosMixRateFamily)9_999, 0) == -1, "未登记族应返回哨兵 −1");

        // ── ③ 部署件实测：Event ─────────────────────────────────────
        string? eventPath = GameServerConfig.ResolveDataPath(
            config.EventInfoDataPath, AppContext.BaseDirectory, out string[] eventTried);
        Assert(eventPath is not null, "EventInfoDataPath 必须解析到部署件；试过： " + string.Join(" | ", eventTried));
        Assert(new FileInfo(eventPath!).Length == 2_516,
            $"Event 部署件应为 2,516 B，实测 {new FileInfo(eventPath!).Length}");

        EventInfoTable eventInfo = EventInfoTable.Load(eventPath!, null, out string? eventError);
        Assert(eventError is null, "Event 装载不应报错，实测：" + eventError);
        Assert(eventInfo.LoadedKeyCount == 32, $"Event 部署件应读到 32 站点，实测 {eventInfo.LoadedKeyCount}");
        Assert(eventInfo.MissingKeyCount == 70, $"Event 应落空 70 站点，实测 {eventInfo.MissingKeyCount}");
        Assert(EventInfoTable.SiteCount == 102, $"Event 站点数应为 102，实测 {EventInfoTable.SiteCount}");
        Assert(EventInfoTable.SourceKeys.Count == 102, "Event SourceKeys 应为 102 条");
        Assert(EventInfoTable.SlotSiteCount == 99 && EventInfoTable.GlobalSiteCount == 3,
            "Event 应为 99 槽站点 + 3 全局站点");

        // ── ④ Event 真值抽查 ────────────────────────────────────────
        Assert(eventInfo.MapleLeafSwitch == 1, $"MapleLeafSwitch 应为 1，实测 {eventInfo.MapleLeafSwitch}");
        Assert(eventInfo.MonsterEggSwitch == 0, $"MonsterEggSwitch 应为 0，实测 {eventInfo.MonsterEggSwitch}");
        Assert(eventInfo.PlayTimeEventMinLevel == 220,
            $"PlayTimeEventMinLevel 应为 220，实测 {eventInfo.PlayTimeEventMinLevel}");
        Assert(eventInfo.KanturuEvent == 1, $"KanturuEvent 应为 1，实测 {eventInfo.KanturuEvent}");
        Assert(eventInfo.ImperialGuardianReqLevel == 1000,
            $"ImperialGuardianReqLevel 应为 1000，实测 {eventInfo.ImperialGuardianReqLevel}");
        Assert(eventInfo.MossMerchantEventTime == 120,
            $"MossMerchantEventTime 应为 120，实测 {eventInfo.MossMerchantEventTime}");
        Assert(eventInfo.BossBattleMaxUser == 6, $"BossBattleMaxUser 应为 6，实测 {eventInfo.BossBattleMaxUser}");
        Assert(eventInfo.EvolutionMonsterEventOnOff == 1,
            $"EvolutionMonsterEventOnOff（全局站点）应为 1，实测 {eventInfo.EvolutionMonsterEventOnOff}");
        Assert(eventInfo.EvolutionMonsterEventType == 2,
            $"EvolutionMonsterEventType（全局站点）应为 2，实测 {eventInfo.EvolutionMonsterEventType}");
        Assert(eventInfo.EvoMonEventItemDropRate == 30,
            $"EvoMonEventItemDropRate（全局站点）应为 30，实测 {eventInfo.EvoMonEventItemDropRate}");
        Assert(eventInfo.Get(15_857) == 0,
            $"BloodCastleEvent 缺键（槽 15857）应读第三参 0，实测 {eventInfo.Get(15_857)}");
        Assert(eventInfo.Get(EventInfoTable.FirstHoleStart) == 0,
            $"洞槽 {EventInfoTable.FirstHoleStart} 应读 0");
        Assert(eventInfo.GetGlobal("NoSuchKey") == 0, "非全局键应读 0");

        // ── ⑤ 部署件实测：Custom ────────────────────────────────────
        string? customPath = GameServerConfig.ResolveDataPath(
            config.CustomInfoDataPath, AppContext.BaseDirectory, out string[] customTried);
        Assert(customPath is not null, "CustomInfoDataPath 必须解析到部署件；试过： " + string.Join(" | ", customTried));
        Assert(new FileInfo(customPath!).Length == 4_362,
            $"Custom 部署件应为 4,362 B，实测 {new FileInfo(customPath!).Length}");

        CustomInfoTable custom = CustomInfoTable.Load(customPath!, null, out string? customError);
        Assert(customError is null, "Custom 装载不应报错，实测：" + customError);
        Assert(custom.LoadedKeyCount == 68, $"Custom 部署件应读到 68 站点，实测 {custom.LoadedKeyCount}");
        Assert(custom.MissingKeyCount == 34, $"Custom 应落空 34 站点，实测 {custom.MissingKeyCount}");
        Assert(CustomInfoTable.SiteCount == 102, $"Custom 站点数应为 102，实测 {CustomInfoTable.SiteCount}");
        Assert(CustomInfoTable.SlotSiteCount == 31 && CustomInfoTable.GlobalSiteCount == 71,
            "Custom 应为 31 槽站点 + 71 全局站点");
        Assert(CustomInfoTable.SourceKeys.Count == 102, "Custom SourceKeys 应为 102 条");
        Assert(CustomInfoTable.UnreadFileKeys.Count == 26,
            $"Custom 未读键应为 26（整族 CustomAttackOffline*），实测 {CustomInfoTable.UnreadFileKeys.Count}");

        // ── ⑥ Custom 真值抽查 ──────────────────────────────────────
        Assert(custom.AnnounceChaosMix == 1, $"AnnounceChaosMix 应为 1，实测 {custom.AnnounceChaosMix}");
        Assert(custom.CustomSummonCanMovePk == 1,
            $"CustomSummonCanMovePk 应为 1，实测 {custom.CustomSummonCanMovePk}");
        Assert(custom.CustomArenaKillerScoreIncrease == 100,
            $"CustomArenaKillerScoreIncrease 应为 100，实测 {custom.CustomArenaKillerScoreIncrease}");
        int storeMapZone = custom.GetGlobal("CustomStoreMapZone");
        Assert(storeMapZone == -1, $"CustomStoreMapZone 应为 -1，实测 {storeMapZone}");
        Assert(custom.AttackEnable(0) == 1, $"CustomAttackEnable_AL0 应为 1，实测 {custom.AttackEnable(0)}");
        Assert(custom.AttackMaxUsingTime(0) == 60,
            $"CustomAttackMaxUsingTime_AL0 应为 60，实测 {custom.AttackMaxUsingTime(0)}");
        Assert(custom.AttackNoPickJewell(3) == 1,
            $"CustomAttackNoPickJewell_AL3 应为 1，实测 {custom.AttackNoPickJewell(3)}");
        Assert(custom.StoreEnable(3) == 1, $"CustomStoreEnable_AL3 应为 1，实测 {custom.StoreEnable(3)}");
        Assert(custom.AttackEnable(4) == -1, "level 4 应返回哨兵 −1");
        int offlineMinTimeSell = custom.GetGlobal("CustomStoreOfflineMinTimeSell");
        Assert(offlineMinTimeSell == 0,
            $"CustomStoreOfflineMinTimeSell（文件无此键）应读第三参 0，实测 {offlineMinTimeSell}");
        Assert(custom.Plus15BonusPercent == 30,
            $"Plus15BonusPercent（文件无此键）应读第三参 30，实测 {custom.Plus15BonusPercent}");
        Assert(custom.ControlPartyAllowMoveSafeZoneOffattack == 1,
            "ControlPartyAllowMoveSafeZoneOffattack（文件无此键）应读第三参 1");
        Assert(custom.Get(15_321) == 0, $"ConnectResetLimit（文件无此键）应读第三参 0，实测 {custom.Get(15_321)}");

        // 授权门元数据（只登记、不执行 —— 见缺口登记 §二-3）
        Assert(CustomInfoTable.LicenseGatedSiteCount == 20,
            $"挂门站点数应为 20，实测 {CustomInfoTable.LicenseGatedSiteCount}");
        Assert(custom.LicenseFeatureFor(15_321) == 54, "ConnectResetLimit 的门号应为 54");
        Assert(custom.LicenseFeatureFor(18_350) == 0, "AnnounceChaosMix 应无门");
        Assert(custom.LicenseFeatureFor(1) == -1, "非本件槽应返回 −1");
        Assert(custom.GlobalLicenseFeatureFor("CustomPlasmaStormEffectTime") == 177,
            "CustomPlasmaStormEffectTime 的门号应为 177");
        Assert(string.Join(",", CustomInfoTable.ComboBackSpringSwitchLicenseFeatures) == "98,114",
            "ComboBackSpringSwitch 应登记 98/114 两条门");

        // ── ⑦ 安装 + Current 回读 ──────────────────────────────────
        ChaosMixInfoTable.Install(chaosMix);
        EventInfoTable.Install(eventInfo);
        CustomInfoTable.Install(custom);
        Assert(ReferenceEquals(ChaosMixInfoTable.Current, chaosMix), "ChaosMix Install 应回写 Current");
        Assert(ReferenceEquals(EventInfoTable.Current, eventInfo), "Event Install 应回写 Current");
        Assert(ReferenceEquals(CustomInfoTable.Current, custom), "Custom Install 应回写 Current");
        Assert(CustomInfoTable.Current.AttackEnable(0) == 1, "Current 读族访问口应命中部署值");

        // ── ⑧ 缺键语义：只给部分键的临时文件 ───────────────────────
        string tempDirectory = Path.Combine(Path.GetTempPath(), "gs-numericfamilies-selftest-" + Environment.ProcessId);
        Directory.CreateDirectory(tempDirectory);
        try
        {
            const string partialBody =
                "[GameServerInfo]\n" +
                "DevilSquareMixRate1_AL0 = 7\n" +
                "ChaosItemMixRate_AL3 = 0x1f\n" +
                "KanturuEvent = 1\n" +
                "CustomAttackEnable_AL2 = 0\n";
            string partialPath = Path.Combine(tempDirectory, "partial.ini");
            File.WriteAllText(partialPath, partialBody);

            ChaosMixInfoTable partialChaos = ChaosMixInfoTable.Load(partialPath, null, out string? partialChaosError);
            Assert(partialChaosError is null, "部分件 ChaosMix 装载不应报错，实测：" + partialChaosError);
            Assert(partialChaos.LoadedKeyCount == 2,
                $"部分件 ChaosMix 应读 2 站点，实测 {partialChaos.LoadedKeyCount}");
            Assert(partialChaos.MissingKeyCount == ChaosMixInfoTable.SiteCount - 2,
                "部分件 ChaosMix 落空数应为站点数 − 2");
            Assert(partialChaos.RateFor(ChaosMixRateFamily.DevilSquareMixRate1, 0) == 7,
                "部分件 DevilSquareMixRate1_AL0 应为 7");
            Assert(partialChaos.RateFor(ChaosMixRateFamily.ChaosItemMixRate, 3) == 31,
                $"部分件 ChaosItemMixRate_AL3 走 \"0x1f\" ⇒ 31，实测 {partialChaos.RateFor(ChaosMixRateFamily.ChaosItemMixRate, 3)}");
            Assert(partialChaos.Wing2MaxRate == 90,
                $"缺键 Wing2MaxRate 应读第三参 90，实测 {partialChaos.Wing2MaxRate}");
            Assert(partialChaos.ChaosCardMixHeader == 0,
                $"缺键 ChaosCardMixHeader 应读第三参 0，实测 {partialChaos.ChaosCardMixHeader}");

            EventInfoTable partialEvent = EventInfoTable.Load(partialPath, null, out string? partialEventError);
            Assert(partialEventError is null, "部分件 Event 装载不应报错，实测：" + partialEventError);
            Assert(partialEvent.LoadedKeyCount == 1, $"部分件 Event 应读 1 站点，实测 {partialEvent.LoadedKeyCount}");
            Assert(partialEvent.KanturuEvent == 1, "部分件 KanturuEvent 应为 1");
            Assert(partialEvent.Get(15_858) == 0, "缺键 BloodCastleMaxUser 应读第三参 0");
            Assert(partialEvent.EvolutionMonsterEventType == 0, "缺键全局站点应读第三参 0");

            CustomInfoTable partialCustom = CustomInfoTable.Load(partialPath, null, out string? partialCustomError);
            Assert(partialCustomError is null, "部分件 Custom 装载不应报错，实测：" + partialCustomError);
            Assert(partialCustom.LoadedKeyCount == 1, $"部分件 Custom 应读 1 站点，实测 {partialCustom.LoadedKeyCount}");
            Assert(partialCustom.AttackEnable(2) == 0, "部分件 CustomAttackEnable_AL2 应为 0");
            Assert(partialCustom.Plus15BonusPercent == 30, "缺键 Plus15BonusPercent 应读第三参 30");

            // ── ⑨ 错误件 ────────────────────────────────────────────
            string emptyPath = Path.Combine(tempDirectory, "empty.ini");
            File.WriteAllText(emptyPath, string.Empty);
            ChaosMixInfoTable emptyChaos = ChaosMixInfoTable.Load(emptyPath, null, out string? emptyChaosError);
            Assert(emptyChaosError is not null, "空文件 ChaosMix 应报「未解析出任一键」");
            Assert(emptyChaos.LoadedKeyCount == 0, "空文件 ChaosMix 应读 0 站点");
            Assert(emptyChaos.MissingKeyCount == ChaosMixInfoTable.SiteCount, "空文件 ChaosMix 应全落空");

            EventInfoTable emptyEvent = EventInfoTable.Load(emptyPath, null, out string? emptyEventError);
            Assert(emptyEventError is not null, "空文件 Event 应报「未解析出任一键」");
            Assert(emptyEvent.LoadedKeyCount == 0, "空文件 Event 应读 0 站点");

            CustomInfoTable emptyCustom = CustomInfoTable.Load(emptyPath, null, out string? emptyCustomError);
            Assert(emptyCustomError is not null, "空文件 Custom 应报「未解析出任一键」");
            Assert(emptyCustom.LoadedKeyCount == 0, "空文件 Custom 应读 0 站点");

            string garbagePath = Path.Combine(tempDirectory, "garbage.bin");
            File.WriteAllText(garbagePath, "this is not an ini file at all\r\n\0binary-ish\r\n");
            ChaosMixInfoTable garbage = ChaosMixInfoTable.Load(garbagePath, null, out string? garbageError);
            Assert(garbageError is not null, "非 ini 文件 ChaosMix 应报「未解析出任一键」");
            Assert(garbage.LoadedKeyCount == 0, "非 ini 文件 ChaosMix 应读 0 站点");

            string missingPath = Path.Combine(tempDirectory, "does-not-exist.ini");
            Assert(ChaosMixInfoTable.Load(missingPath, null, out _).LoadedKeyCount == 0, "缺件 ChaosMix 应读 0 站点");
            Assert(EventInfoTable.Load(missingPath, null, out _).LoadedKeyCount == 0, "缺件 Event 应读 0 站点");
            Assert(CustomInfoTable.Load(missingPath, null, out _).LoadedKeyCount == 0, "缺件 Custom 应读 0 站点");

            // Current 不得因错误件而抛
            ChaosMixInfoTable.Install(null);
            EventInfoTable.Install(null);
            CustomInfoTable.Install(null);
            Assert(ChaosMixInfoTable.Current.RateFor(ChaosMixRateFamily.Wing1MixRate, 0) == 0,
                "空表 ChaosMix 逐族应读第三参 0");
            Assert(EventInfoTable.Current.BossBattleMaxUser == 0, "空表 Event 应读第三参 0");
            Assert(CustomInfoTable.Current.AttackEnable(0) == 0, "空表 Custom 应读第三参 0");
        }
        finally
        {
            try
            {
                Directory.Delete(tempDirectory, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        // 复位：把部署件装回去，免得后续用例读到夹具。
        ChaosMixInfoTable.Install(ChaosMixInfoTable.Load(chaosMixPath!, null, out _));
        EventInfoTable.Install(EventInfoTable.Load(eventPath!, null, out _));
        CustomInfoTable.Install(CustomInfoTable.Load(customPath!, null, out _));
        Assert(ChaosMixInfoTable.Current.LoadedKeyCount == 363, "复位后 ChaosMix 应回到 363 站点");
        Assert(EventInfoTable.Current.LoadedKeyCount == 32, "复位后 Event 应回到 32 站点");
        Assert(CustomInfoTable.Current.LoadedKeyCount == 68, "复位后 Custom 应回到 68 站点");
        return checks;
    }
}
