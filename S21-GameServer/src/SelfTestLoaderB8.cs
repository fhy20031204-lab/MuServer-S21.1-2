namespace MuServer.GameServer;

/// <summary>
/// R231 · B8 台架：<c>Mining.txt</c>（原版装载器 <c>sub_1403BD0D0</c>）。
/// 钉四件事：9 列 / 36B 行 · <c>*</c> ⇒ <b>-1</b>（MemScript 常量 <c>dword_14083FA28 = -1.0f</c>）·
/// <c>(Index, Stage)</c> 首命中查表 · <c>end</c> 终止 + 缺件降级 Empty。
/// </summary>
internal static class SelfTestLoaderB8
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        {
            checks++;
            if (!value) { throw new InvalidOperationException("loader-b8: " + message); }
        }

        string serverRoot = FindOriginalServerRoot();
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs-loader-b8"));

        MiningTable table = MiningTable.Load(Path.Combine(serverRoot, "Data", "Mining.txt"), log);
        Check(table.Count == 15, $"real Mining.txt loads 15 rows (实得 {table.Count})");
        Check(MiningTable.RowBytes == 36, "row stride = 9 fields * 4 = 36 bytes");

        Check(table.TryGet(605, 1, out MiningTable.Row stage1), "605/1 exists");
        Check(stage1 == new MiningTable.Row(605, 1, 2, 4750, 7181, 1, -1, -1, -1),
            "605/1 keeps 2/4750/7181/1 and '*' ⇒ -1 bonus fields");
        Check(table.TryGet(605, 5, out MiningTable.Row stage5), "605/5 exists");
        Check(stage5.BonusItemRate == 250 && stage5.BonusItemIndex == 7181 && stage5.BonusItemCount == 100,
            "605/5 bonus = 250/7181/100");
        Check(table.TryGet(606, 3, out MiningTable.Row r6063) && r6063.Value == 4 && r6063.ItemCount == 15,
            "606/3 keeps Value=4 / ItemCount=15");
        Check(!table.TryGet(605, 0, out _), "605/0 is absent (Stage is 1-based)");
        Check(!table.TryGet(0, 1, out _), "index 0 is absent");

        MiningTable fixture = MiningTable.Parse(
            "//Index Stage Value ItemRate ItemIndex ItemCount BonusItemRate BonusItemIndex BonusItemCount\n" +
            "7 1 2 100 7181 1 * * *\n" +
            "7 1 9 999 7181 9 1 2 3\n" +
            "end\n" +
            "8 1 2 100 7181 1 * * *\n");
        Check(fixture.Count == 2, $"end stops tokenization (实得 {fixture.Count})");
        Check(fixture.TryGet(7, 1, out MiningTable.Row first) && first.Value == 2 && first.ItemCount == 1,
            "duplicate (7,1) keeps the first row (native linear first-hit)");
        Check(!fixture.TryGet(8, 1, out _), "rows after end are ignored");
        Check(MiningTable.Load(Path.Combine(Path.GetTempPath(), "absent-mining.txt"), log) == MiningTable.Empty,
            "missing Mining.txt degrades to Empty");

        return checks;
    }

    private static string FindOriginalServerRoot()
    {
        string? env = Environment.GetEnvironmentVariable("S21_ORIGINAL_SERVER_ROOT");
        string[] candidates =
        [
            env ?? string.Empty,
            @"E:\MU单机\S21\奇迹 S21-1-2\MUPAK MUDEVS 21.1.2 英文原版一键端 20260813 非正式版\MUPAK\MUS2026\SERVER",
            @"E:\MU单机\S21\奇迹s21\MUDevs Emulator FULL_BASE_S21.1-2_13.03.2026",
        ];
        foreach (string candidate in candidates)
        {
            if (candidate.Length == 0) { continue; }
            if (File.Exists(Path.Combine(candidate, "GameServer", "DATA", "GameServerInfo - Path.dat"))
                && Directory.Exists(Path.Combine(candidate, "Data")))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException(
            "loader-b8: original S21 SERVER root not found; set S21_ORIGINAL_SERVER_ROOT to the folder " +
            "containing GameServer\\DATA\\GameServerInfo - Path.dat and Data\\");
    }
}