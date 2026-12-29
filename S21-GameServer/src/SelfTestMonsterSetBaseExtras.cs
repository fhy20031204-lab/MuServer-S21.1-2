namespace MuServer.GameServer;

/// <summary>
/// 怪物数据面<b>两个遗留解析器</b>的自检（2026-11-01）：
/// ① <c>KanturuMonsterSetBase.txt</c>（装载器 <c>sub_1403A9090</c>，10 B 记录 / 200 槽 / 段号 0）；
/// ② <c>MovePath_35.dat</c>（装载器 <c>sub_1403D3590</c>，16 B 记录 / 300 槽 / 段号 2）。
///
/// <para>两者都是缺口登记 §九「仍未做」明确点名的件。断言分三段：合成夹具钉词法语义、
/// 部署件钉实测真值、缺件钉降级形态（不抛）。</para>
/// </summary>
internal static class SelfTestMonsterSetBaseExtras
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition) { throw new InvalidOperationException("monstersetbase-extras: " + message); }
        }

        string fixtureDirectory = Path.Combine(Path.GetTempPath(), "gs-msextras-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(fixtureDirectory);
        try
        {
            // ================= ① KanturuMonsterSetBase.txt =================
            // 合成夹具：段号 0；逐列落到 10 B 记录的对应字节域。
            string kanturuFixture = Path.Combine(fixtureDirectory, "KanturuMonsterSetBase.txt");
            File.WriteAllLines(kanturuFixture,
            [
                "0",
                "//Stage   Monster   Map   Range   X      Y      Dir",
                "0         364       39    0       188    110    *",
                "2         357       39    30      79     122    *",
                "2         361       39    30      80     123    5",
                "end",
            ]);
            KanturuStageSpawnTable kanturu = KanturuStageSpawnTable.Parse(kanturuFixture);
            Check(kanturu.Report.Ok, "Kanturu 夹具装载无错");
            Check(kanturu.Rows.Count == 3, "Kanturu 夹具：段号 0 的 3 行全部装载");
            Check(kanturu.Report.EndSeen, "Kanturu 夹具：`end` 终止标记被识别");
            Check(kanturu.Report.Rejected == 0 && kanturu.Report.CapacityRejects == 0,
                "Kanturu 夹具：零拒收");
            Check(kanturu.TryGetStageRows(2, out IReadOnlyList<KanturuStageSpawnRow> stage2)
                  && stage2.Count == 2, "Kanturu 夹具：Stage 2 有 2 行");
            Check(kanturu.StageCount == 2, "Kanturu 夹具：两个不同 Stage（0 与 2）");

            // 逐列语义（原版 10 B 记录：+0 Stage / +2 Monster / +4 Map / +5 Range / +6 X / +7 Y / +8 Dir）
            KanturuStageSpawnRow first = stage2[0];
            Check(first.Stage == 2 && first.Monster == 357 && first.Map == 39 && first.Range == 30
                  && first.X == 79 && first.Y == 122 && first.Slot == 1,
                "Kanturu 列映射：Stage=2 Monster=357 Map=39 Range=30 X=79 Y=122（Slot=1）");
            // `*` ⇒ MemScript −1 ⇒ 原版 `(unsigned __int8)` 截成 0xFF ⇒ 正是运行期「随机 Dir」哨兵。
            Check(kanturu.TryGetStageRows(0, out IReadOnlyList<KanturuStageSpawnRow> stage0)
                  && stage0[0].Dir == KanturuStageSpawnTable.RandomDirSentinel,
                "Kanturu：Dir 列 `*` ⇒ 0xFF（= 原版 rand()%8 哨兵）");
            Check(stage2[1].Dir == 5, "Kanturu：显式 Dir 5 原样保留（不触发哨兵）");
            Check(stage2[0].Dir == KanturuStageSpawnTable.RandomDirSentinel && stage2[1].Dir == 5,
                "Kanturu：同 Stage 两行的 Dir 各自独立（哨兵行与显式行互不污染）");

            // 容量门：原版 `n0xC7 <= 0xC7` ⇒ 200 槽，第 201 行起静默丢弃（本仓计 CapacityRejects）。
            string kanturuOverflow = Path.Combine(fixtureDirectory, "KanturuOverflow.txt");
            var overflowLines = new List<string> { "0", "//Stage Monster Map Range X Y Dir" };
            for (int i = 0; i < KanturuStageSpawnTable.SlotCapacity + 5; i++)
            {
                overflowLines.Add($"1 {300 + i} 39 0 10 10 0");
            }
            overflowLines.Add("end");
            File.WriteAllLines(kanturuOverflow, overflowLines);
            KanturuStageSpawnTable overflow = KanturuStageSpawnTable.Parse(kanturuOverflow);
            Check(overflow.Rows.Count == KanturuStageSpawnTable.SlotCapacity,
                $"Kanturu 容量门：装载恰 {KanturuStageSpawnTable.SlotCapacity} 行（= 0xC7+1 上界）");
            Check(overflow.Report.CapacityRejects == 5, "Kanturu 容量门：超出的 5 行计入 CapacityRejects");

            // 段号门：原版只读段号 0 的数据行；段号 1 的行不得进表。
            string kanturuSection = Path.Combine(fixtureDirectory, "KanturuSection.txt");
            File.WriteAllLines(kanturuSection,
            [
                "0", "1 300 39 0 10 10 0", "end",
                "1", "2 301 39 0 10 10 0", "end",
            ]);
            KanturuStageSpawnTable sections = KanturuStageSpawnTable.Parse(kanturuSection);
            Check(sections.Rows.Count == 1 && sections.Rows[0].Monster == 300,
                "Kanturu 段号门：只装段号 0 的行（段号 1 的行不进表）");

            // ================= ② MovePath_35.dat =================
            string movePathFixture = Path.Combine(fixtureDirectory, "MovePath_35.dat");
            File.WriteAllLines(movePathFixture,
            [
                "2",
                "//State   Map   X      Y",
                "3\t 34\t43     61",
                "3\t 34\t47     55",
                "0\t 34\t0      0",
                "end",
            ]);
            MovePathTable movePath = MovePathTable.Parse(movePathFixture);
            Check(movePath.Report.Ok, "MovePath 夹具装载无错");
            Check(movePath.Count == 3, "MovePath 夹具：段号 2 的 3 行全部装载");
            Check(movePath.Report.EndSeen, "MovePath 夹具：`end` 被识别");
            Check(movePath.TryGetSlot(0, out MovePathRow slot0)
                  && slot0.State == 3 && slot0.Map == 34 && slot0.X == 43 && slot0.Y == 61,
                "MovePath 列映射：槽 0 = State 3 / Map 34 / X 43 / Y 61（4 列全取）");
            Check(movePath.TryGetSlot(2, out MovePathRow slot2) && slot2.X == 0 && slot2.Y == 0,
                "MovePath：X/Y 允许 0（不是哨兵）");
            Check(!movePath.TryGetSlot(3, out _), "MovePath：越界槽取不到");

            // 段号门 = 2（不是 0）：段号 0/3 的行不得进表。
            string movePathSection = Path.Combine(fixtureDirectory, "MovePathSection.dat");
            File.WriteAllLines(movePathSection,
            [
                "0", "1 10 1 1", "end",
                "2", "3 34 43 61", "end",
                "3", "5 10 2 2", "end",
            ]);
            MovePathTable mvSections = MovePathTable.Parse(movePathSection);
            Check(mvSections.Count == 1 && mvSections.Rows[0].State == 3 && mvSections.Rows[0].Map == 34,
                "MovePath 段号门：只装段号 2 的行");

            // 容量门：300 槽。
            string movePathOverflow = Path.Combine(fixtureDirectory, "MovePathOverflow.dat");
            var mvLines = new List<string> { "2" };
            for (int i = 0; i < MovePathTable.SlotCapacity + 3; i++) { mvLines.Add($"3 34 {i % 256} 10"); }
            mvLines.Add("end");
            File.WriteAllLines(movePathOverflow, mvLines);
            MovePathTable mvOverflow = MovePathTable.Parse(movePathOverflow);
            Check(mvOverflow.Count == MovePathTable.SlotCapacity,
                $"MovePath 容量门：装载恰 {MovePathTable.SlotCapacity} 行（= 0x12B+1 上界）");
            Check(mvOverflow.Report.CapacityRejects == 3, "MovePath 容量门：超出的 3 行计入 CapacityRejects");

            // ================= ③ 部署件实测 =================
            string baseDirectory = AppContext.BaseDirectory;
            string dataRoot = Path.Combine(baseDirectory, "Data");
            string pathInfo = Path.Combine(dataRoot, "GameServerInfo - Path.dat");

            // Kanturu：Path.dat 键 `KanturuMonsterSetBase`（S21 实测 Monster\MonsterSetBase\KanturuMonsterSetBase.txt）。
            string kanturuPath = GameServerConfig.ResolvePathInfo(
                pathInfo, "KanturuMonsterSetBase", @"..\Data\Monster\MonsterSetBase\KanturuMonsterSetBase.txt",
                baseDirectory, out string[] kanturuTried);
            Check(File.Exists(kanturuPath),
                $"部署件：Path.dat 键 KanturuMonsterSetBase 解析到（试过：{string.Join(" | ", kanturuTried)}）");
            Check(Path.GetFileName(kanturuPath) == "KanturuMonsterSetBase.txt",
                "部署件：KanturuMonsterSetBase 文件名符合原版键值");
            KanturuStageSpawnTable deployedKanturu = KanturuStageSpawnTable.Parse(kanturuPath);
            Check(deployedKanturu.Rows.Count == 87,
                $"部署件：Kanturu 装载 {deployedKanturu.Rows.Count} 行（S21 权威包实测 87 数据行）");
            Check(deployedKanturu.Report.Rejected == 0 && deployedKanturu.Report.CapacityRejects == 0,
                "部署件：Kanturu 零拒收");
            Check(deployedKanturu.Report.EndSeen, "部署件：Kanturu 命中 `end`");
            Check(deployedKanturu.StageCount == 7,
                $"部署件：Kanturu 阶段数 {deployedKanturu.StageCount}（文件实测 Stage 0..6）");
            Check(deployedKanturu.TryGetStageRows(0, out IReadOnlyList<KanturuStageSpawnRow> deployedStage0)
                  && deployedStage0.Count > 0 && deployedStage0[0].Monster == 364,
                "部署件：Kanturu Stage 0 首行 Monster = 364（文件原文）");
            Check(deployedKanturu.Rows.All(row => row.Map == 39),
                "部署件：Kanturu 全部行的 Map = 39（Kanturu 地图）");

            // MovePath：原版硬编码路径，不读 Path.dat 键 ⇒ 从 Data\Monster\AI\MovePath\ 直取。
            string movePathDeployed = Path.Combine(dataRoot,
                MovePathTable.RelativePath.Replace('\\', Path.DirectorySeparatorChar));
            Check(File.Exists(movePathDeployed), $"部署件：MovePath_35.dat 在 {movePathDeployed}");
            MovePathTable deployedMovePath = MovePathTable.Parse(movePathDeployed);
            Check(deployedMovePath.Count == 221,
                $"部署件：MovePath 装载 {deployedMovePath.Count} 行（S21 权威包实测 221 数据行）");
            Check(deployedMovePath.Report.Rejected == 0 && deployedMovePath.Report.CapacityRejects == 0,
                "部署件：MovePath 零拒收");
            Check(deployedMovePath.TryGetSlot(0, out MovePathRow deployedSlot0)
                  && deployedSlot0.State == 3 && deployedSlot0.Map == 34
                  && deployedSlot0.X == 43 && deployedSlot0.Y == 61,
                "部署件：MovePath 槽 0 = 3 / 34 / 43 / 61（文件首条数据行）");
            Check(deployedMovePath.Rows.All(row => row.Map == 34),
                "部署件：MovePath 全部行的 Map = 34（Kanturu 1）");

            // ================= ④ 缺件降级 =================
            Check(Throws<FileNotFoundException>(() =>
                    KanturuStageSpawnTable.Parse(Path.Combine(fixtureDirectory, "absent.txt"))),
                "缺件：Kanturu 解析抛 FileNotFoundException（由调用方决定降级，不静默空表）");
            Check(Throws<FileNotFoundException>(() =>
                    MovePathTable.Parse(Path.Combine(fixtureDirectory, "absent.dat"))),
                "缺件：MovePath 解析抛 FileNotFoundException（同形）");
        }
        finally
        {
            try { Directory.Delete(fixtureDirectory, recursive: true); } catch (IOException) { }
        }

        return checks;
    }

    private static bool Throws<T>(Action action) where T : Exception
    {
        try { action(); return false; }
        catch (T) { return true; }
        catch { return false; }
    }
}
