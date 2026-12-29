using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

internal static partial class Program
{
    private static async Task VerifyCaseIsolation()
    {
        static void Check(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
        string originalDatabase = Database, rewriteDatabase = RewriteDatabase;
        try
        {
            Database = "MuDsAB_aaaaaaaaaaaaaaaa"; RewriteDatabase = "MuDsAB_bbbbbbbbbbbbbbbb";
            Check(CaseDatabase("original") == Database && CaseDatabase("rewrite") == RewriteDatabase && Database != RewriteDatabase,
                "Original/rewrite fixture database binding must be separate.");
            bool rejected = false;
            try { CaseDatabase("unknown"); } catch (ArgumentException) { rejected = true; }
            Check(rejected, "Unknown fixture side must not fall back to either database.");
        }
        finally { Database = originalDatabase; RewriteDatabase = rewriteDatabase; }
        var catalog = CaseCatalog();
        Check(SelectCases(["--case", "18-07,77-08-negative"]).Select(c => c.Id).SequenceEqual(new[] { "18-07", "77-08-negative" }), "Case selection failed.");
        foreach (string[] args in new[] { new[] { "--case" }, new[] { "--case", "unknown" }, new[] { "--case", "18-07," }, new[] { "--case", "18-07,18-07" }, new[] { "--invalid" } })
        {
            bool rejected = false;
            try { SelectCases(args); } catch (ArgumentException) { rejected = true; }
            Check(rejected, "Invalid CLI options must fail before SQL/process setup.");
        }
        foreach (var item in catalog)
        {
            byte[] req = item.Request(201);
            Check(req[8] == (item.RequestHead ?? item.Head) && req[6] == (item.RequestSub ?? item.Sub)
                    && BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(1)) == req.Length,
                "Invalid request layout for " + item.Id);
            Check(item.Windows.All(w => w.Offset >= 0 && w.Count > 0 && w.Offset + w.Count <= item.Length), "Invalid comparison window " + item.Id);
        }
        Check(BuildFixtureSql(catalog.Single(c => c.Id == "e9-00-20")).Split("INSERT INTO dbo.BlockChat").Length - 1 == 20, "20-row fixture missing.");
        Check(BuildFixtureSql(catalog.Single(c => c.Id == "03-hole1")).Contains("N'ABDelAA',N'',N'ABKeepCC'", StringComparison.Ordinal), "Delete hole fixture missing.");
        var state = new DeleteState(Enumerable.Repeat<string?>("", 9).Append(null).ToArray(), Enumerable.Repeat(-1L, 10).ToArray(), 0);
        Check(ValidateDeleteState(catalog.Single(c => c.Id == "03-hole1"), JsonSerializer.Serialize(state)), "Valid delete state must pass.");
        state.names[0] = "ABDelAA";
        Check(!ValidateDeleteState(catalog.Single(c => c.Id == "03-hole1"), JsonSerializer.Serialize(state)), "Ghost slot must fail even with success ACK.");

        // 例形不变量（新增零回帧例形时必须先有这条，否则「两侧都不动手」也能判 MATCH）。
        Check(ReferenceEquals(ValidateCatalog(catalog), catalog), "Shipped catalog must satisfy the case-shape invariants.");
        bool rejectedNoPost = false;
        try { ValidateCatalog([catalog.Single(c => c.Id == "4c-00") with { Post = null }]); }
        catch (InvalidOperationException) { rejectedNoPost = true; }
        Check(rejectedNoPost, "A zero-reply case without a post-state assertion must be rejected.");
        bool rejectedRelabel = false;
        try { ValidateCatalog([catalog.Single(c => c.Id == "18-07") with { ExpectReply = false }]); }
        catch (InvalidOperationException) { rejectedRelabel = true; }
        Check(rejectedRelabel, "A frame-window case cannot be relabelled as zero-reply.");
        NativeCase dup = catalog.Single(c => c.Id == "07-00");
        bool rejectedDuplicate = false;
        try { ValidateCatalog([dup, dup]); } catch (InvalidOperationException) { rejectedDuplicate = true; }
        Check(rejectedDuplicate, "Duplicate case IDs must be rejected before any SQL or process setup.");

        // 0x4C 夹具与判据同源：满档十槽 + 真交换 + 「没动手」不得通过终态断言。
        Check(BuildFixtureSql(catalog.Single(c => c.Id == "4c-00")).Contains("N'AA1',N'AA2'", StringComparison.Ordinal),
            "Reorder fixture must prefill all ten slots.");
        Check(ReorderSource[0] == 1 && ReorderSource[1] == 0 && ReorderNames[0] == "AA2" && ReorderNames[1] == "AA1",
            "Reorder case must contain a genuine swap (only snapshot-then-write yields AA2/AA1).");
        Check(ReorderSource[9] >= 10 && ReorderNames[9] is null && ReorderIndices[9] == -1,
            "Reorder case must exercise the out-of-range clear-to-NULL branch.");
        Check(SlotsMatch(JsonSerializer.Serialize(new AccountSlots(ReorderNames, ReorderIndices)), ReorderNames, ReorderIndices),
            "Correct reorder post-state must satisfy its own assertion.");
        Check(!SlotsMatch(JsonSerializer.Serialize(new AccountSlots(FixtureNames, FixtureIndices)), ReorderNames, ReorderIndices),
            "An untouched reorder fixture must not satisfy the post-state assertion.");

        // 0xF0/01 请求偏移必须与主分发器内联伪码逐一对应：Name@10、count@24、CharacterIndex@32、条目基址 40。
        byte[] warp = catalog.Single(c => c.Id == "f0-01").Request(201);
        Check(warp.Length == 40 + 4 * WarpEntries.Length && warp[10] == (byte)'A'
            && BinaryPrimitives.ReadInt32LittleEndian(warp.AsSpan(24)) == WarpEntries.Length
            && BinaryPrimitives.ReadInt64LittleEndian(warp.AsSpan(32)) == FixtureWarpIndex,
            "Favorite-warp request layout drifts from the original offsets.");
        Check(BuildFixtureSql(catalog.Single(c => c.Id == "f0-01")).Contains("'ABWarpZ'", StringComparison.Ordinal),
            "Favorite-warp fixture must seed rows the DELETE has to remove.");
        Check(WarpRowsMatch(new List<WarpRow>(WarpEntries), WarpEntries)
            && !WarpRowsMatch(new List<WarpRow>(WarpStale), WarpEntries),
            "Warp assertion must separate the written set from the stale seed.");

        // 0xF2/02 请求偏移与分发器内联伪码逐一对应，且任务位探针确实含 0x00/0x80/0xFF。
        byte[] soul = catalog.Single(c => c.Id == "f2-02").Request(201);
        Check(soul.Length == 48 + 64 * SoulWrite.Length
            && BinaryPrimitives.ReadInt32LittleEndian(soul.AsSpan(32)) == SoulPurchasesAfter
            && BinaryPrimitives.ReadUInt16LittleEndian(soul.AsSpan(36, 2)) == SoulWrite.Length
            && BinaryPrimitives.ReadInt64LittleEndian(soul.AsSpan(40)) == FixtureSoulIndex
            && soul[64] == 0x41 && soul[65] == 0x00 && soul[68] == 0xFF,
            "Monster-soul request layout or binary probe drifted from the original offsets.");
        Check(soul[48 + 64 + 16] == 0x61 && soul[48 + 64 + 17] == 0x00,
            "Second soul entry must sit exactly on the 64-byte stride.");
        Check(SoulStateMatches(JsonSerializer.Serialize(
                    new SoulState(SoulPurchasesAfter, SoulExpectedRows(SoulWrite))), SoulWrite, SoulPurchasesAfter)
            && !SoulStateMatches(JsonSerializer.Serialize(
                    new SoulState(SoulPurchasesAfter, SoulStaleRow)), SoulWrite, SoulPurchasesAfter),
            "Soul assertion must reject stale rows even when the counter already matches.");

        // 0x7C 三支的请求偏移必须与分发器 case 0x7C 的三个函数体对应，且槽区夹具真的含「文本绑会出事」的字节。
        byte[] shopRead = catalog.Single(c => c.Id == "7c-00").Request(201);
        Check(shopRead.Length == 56 && shopRead[10] == (byte)'D' && shopRead[21] == (byte)'A'
            && BinaryPrimitives.ReadInt32LittleEndian(shopRead.AsSpan(44)) == 0x11223344
            && BinaryPrimitives.ReadInt64LittleEndian(shopRead.AsSpan(48)) == FixtureShopIndex,
            "0x7C/00 read request layout drifts from the original offsets (Account@10 Name@21 echo@44 index@48).");
        byte[] shopSave = catalog.Single(c => c.Id == "7c-01").Request(201);
        Check(shopSave.Length == 184 && shopSave[36] == 1
            && BinaryPrimitives.ReadInt32LittleEndian(shopSave.AsSpan(40)) == ShopWrittenSlot,
            "0x7C/01 save request must carry IsModify=1 and the slot block starting at [40].");
        byte[] shopDelete = catalog.Single(c => c.Id == "7c-02").Request(201);
        Check(shopDelete.Length == 40 && shopDelete[36] == ShopClearedSlot,
            "0x7C/02 delete request must put the slot byte at [36].");
        Check(BuildFixtureSql(catalog.Single(c => c.Id == "7c-00")).Contains("PersonalShopRenewalList", StringComparison.Ordinal),
            "0x7C fixture must seed the personal-shop table.");
        byte[] shopFixtureBlob = Convert.FromHexString(ShopBlobHex());
        Check(shopFixtureBlob.Length == ShopBlobSize && shopFixtureBlob.AsSpan().IndexOf((byte)0x00) >= 0
            && shopFixtureBlob.AsSpan().IndexOf((byte)0x80) >= 0 && shopFixtureBlob.AsSpan().IndexOf((byte)0xFF) >= 0
            && shopFixtureBlob.AsSpan().IndexOf((byte)0x27) >= 0,
            "Personal-shop slot fixture must contain 0x00/0x80/0xFF/0x27 so a text-bound column cannot pass silently.");
        Check(ShopBlobHex() != ShopBlobHex(clearedSlot: ShopClearedSlot)
            && ShopBlobHex() != ShopBlobHex(writtenSlot: ShopWrittenSlot),
            "The three 0x7C post-states must be pairwise distinguishable from the untouched fixture.");
        Check(ShopRowsMatch(new List<ShopRow> { new(ShopAccount, ShopCharacter, ShopLabel, ShopStatusValue, ShopBlobHex()) }, ShopBlobHex())
            && !ShopRowsMatch(new List<ShopRow> { new(ShopAccount, ShopCharacter, ShopLabel, ShopStatusValue, ShopBlobHex()) },
                ShopBlobHex(writtenSlot: ShopWrittenSlot)),
            "Shop assertion must separate the written slot from the untouched fixture.");

        // 0x0F/04 三支的请求必须带**可解析的账号**：2026-11-01 首跑把图案整段铺在 [10..24) 上，
        // 账号被盖掉 ⇒ 两侧都按「无行」回 result=1、库里一分不动 ⇒ 三条例形全在空转（还差点被当成「两侧同形」）。
        foreach (string suffix in new[] { "enough", "short", "norow" })
        {
            byte[] coinReq = catalog.Single(c => c.Id == "0f-04-" + suffix).Request(201);
            Check(System.Text.Encoding.ASCII.GetString(coinReq, 12, FixtureAccount.Length) == FixtureAccount
                    && coinReq[12 + FixtureAccount.Length] == 0
                    && BinaryPrimitives.ReadInt32LittleEndian(coinReq.AsSpan(44)) > 0,
                "0f-04-" + suffix + ": request must carry a NUL-terminated account at [12] and a positive amount at [44].");
        }
        foreach (string gensSuffix in new[] { "row", "insert" })
        {
            byte[] gens = catalog.Single(c => c.Id == "11-00-" + gensSuffix).Request(201);
            Check(gens.Length == 56
                    && System.Text.Encoding.ASCII.GetString(gens, 32, GensCharacter.Length) == GensCharacter
                    && gens[32 + GensCharacter.Length] == 0
                    && gens[43] == GensFamily
                    && BinaryPrimitives.ReadInt64LittleEndian(gens.AsSpan(48)) == FixtureGensIndex,
                "11-00-" + gensSuffix + ": request must carry a NUL-terminated Name@32, Family@43 and CharacterIndex i64@48.");
        }
        Check(BuildFixtureSql(catalog.Single(c => c.Id == "11-00-row")).Contains("INSERT INTO dbo.Gens_Rank", StringComparison.Ordinal)
                && !BuildFixtureSql(catalog.Single(c => c.Id == "11-00-insert")).Contains("INSERT INTO dbo.Gens_Rank", StringComparison.Ordinal),
            "Gens fixture must seed the row branch and leave the insert branch with no Gens_Rank row.");

        // ── 0x04 选角名字槽门（四支只靠 NUL 之后的那一个字节区分）──────────────────
        //   判别性靠「库里那个角色是真的」：正常支命中 ⇒ [43]=1 且写 GameIDC；
        //   三支禁字节 ⇒ 原版在主 SELECT 之前就收敛，[43]=0 且一列不写。
        //   ⚠ 这条自检存在的意义和 `0f-04-*` 那次空转教训一样：一旦夹具把角色删掉，
        //     四支会同时变成「无行 ⇒ [43]=0」而全部假绿，所以在这里当场把差异钉住。
        (string id, byte forbidden, int at)[] selectGateSpec =
            [("04-space", 0x20, 40), ("04-dquote", 0x22, 41), ("04-squote", 0x27, 42)];
        byte[] selectClean = catalog.Single(c => c.Id == "04-normal").Request(201);
        Check(selectClean.Length == 44 && selectClean[8] == 0x04 && selectClean[6] == 0
                && System.Text.Encoding.ASCII.GetString(selectClean, 32, SelectCharacter.Length) == SelectCharacter
                && selectClean[32 + SelectCharacter.Length] == 0
                && selectClean.Skip(32 + SelectCharacter.Length + 1).All(b => b == 0),
            "04-normal: 44B request must carry a NUL-terminated Name@32 with the rest of the slot zero-filled.");
        foreach ((string id, byte forbidden, int at) in selectGateSpec)
        {
            byte[] gated = catalog.Single(c => c.Id == id).Request(201);
            Check(gated[at] == forbidden
                    && Enumerable.Range(0, gated.Length).Count(i => i != at && gated[i] != selectClean[i]) == 0,
                id + $": request must equal the clean one except for 0x{forbidden:X2} at [{at}] (single-byte discriminator).");
            Check(at > 32 + SelectCharacter.Length,
                id + ": the forbidden byte must sit AFTER the name terminator, so a missing gate still matches the DB row.");
        }
        Check(selectGateSpec.Select(s => s.at).Distinct().Count() == 3 && selectGateSpec.Select(s => s.forbidden).Distinct().Count() == 3,
            "04 gate cases must cover three distinct slot positions and three distinct bytes.");
        string selectFixture = BuildFixtureSql(catalog.Single(c => c.Id == "04-normal"));
        Check(selectFixture.Contains("INSERT INTO dbo.Character", StringComparison.Ordinal)
                && selectFixture.Contains(Sql(SelectCharacter), StringComparison.Ordinal)
                && selectFixture.Contains(",0,0,'',", StringComparison.Ordinal),
            "04 fixture must seed a real Character row and an AccountCharacter whose GameIDC starts empty.");
        Check(GameIdcEmpty((object)"") && !GameIdcEmpty((object)"ABSelAA")
                && GameIdcEmpty("\"\"") && !GameIdcEmpty("\"ABSelAA\"")
                && GameIdcNamed("\"ABSelAA\"", SelectCharacter) && !GameIdcNamed("\"\"", SelectCharacter),
            "GameIDC post-state assertion must tell untouched from written (otherwise the reject branch is vacuous).");

        // ── 0x02 建角名字槽门（三支只差一个字节，且没有门禁时会真的建出角色）───────────
        byte[][] createRequests = selectGateSpec
            .Select(g => catalog.Single(c => c.Id == "02-" + g.id[3..]).Request(201)).ToArray();
        for (int i = 0; i < createRequests.Length; i++)
        {
            (string id, byte forbidden, int at) = selectGateSpec[i];
            byte[] req = createRequests[i];
            Check(req.Length == 48 && req[8] == 0x02 && req[6] == 0 && req[at] == forbidden && req[43] == 0
                    && System.Text.Encoding.ASCII.GetString(req, 32, CreateCharacter.Length) == CreateCharacter
                    && req[32 + CreateCharacter.Length] == 0,
                "02-" + id[3..] + ": 48B 请求必须带 Name@32（NUL 收尾）、type@43=0，禁字节落在 [" + at + "]。");
            // 三支都是拒案 ⇒ 用第 0 支挖掉自己那个禁字节当「干净基线」，再逐支比对：
            //   除各自那一个槽字节外，三支请求必须逐字节相同（单字节判别式）。
            byte[] baseline = (byte[])createRequests[0].Clone();
            baseline[selectGateSpec[0].at] = 0;
            Check(Enumerable.Range(0, req.Length).Count(k => k != at && req[k] != baseline[k]) == 0,
                "02-" + id[3..] + ": 与干净基线相比只能差 [" + at + "] 那一个字节（单字节判别式）");
        }
        string createFixture = BuildFixtureSql(catalog.Single(c => c.Id == "02-space"));
        Check(createFixture.Contains("INSERT INTO dbo.AccountCharacter", StringComparison.Ordinal)
                && !createFixture.Contains("INSERT INTO dbo.Character", StringComparison.Ordinal)
                && createFixture.Contains(Sql(CreateCharacter), StringComparison.Ordinal),
            "02 夹具要给一个十槽全空的账号档，且**不得**预建目标角色行（否则「没建角」这条终态判据恒真）。");
        Check(CreatedNone((object)0) && !CreatedNone((object)1) && CreatedNone("0") && !CreatedNone("1"),
            "行数终态断言要能区分 0 行与 1 行（否则被拒支什么也没证）。");

        // 0x11 余下几支的布局钉（2026-11-01）：0x11/03 是**两种长度**——64B 请求的 CharacterIndex 在
        // [56..63]，而 0x11/00·01·04 的在 [48..55]。写反了两侧都读不到角色 ⇒ 先钉偏移。
        byte[] gensUpdate = catalog.Single(c => c.Id == "11-03-same").Request(201);
        Check(gensUpdate.Length == 64
                && BinaryPrimitives.ReadInt64LittleEndian(gensUpdate.AsSpan(56)) == FixtureGensIndex
                && BinaryPrimitives.ReadInt32LittleEndian(gensUpdate.AsSpan(48)) == GensContributionAfter
                && BinaryPrimitives.ReadUInt32LittleEndian(gensUpdate.AsSpan(44)) == GensRankSeeded,
            "11-03-same: 64B request must carry OldRank u32@44, Contribution i32@48, CharacterIndex i64@56.");
        Check(BinaryPrimitives.ReadUInt32LittleEndian(catalog.Single(c => c.Id == "11-03-changed").Request(201).AsSpan(44)) != GensRankSeeded,
            "11-03-changed: its OldRank must differ from the seeded rank, otherwise both legs collapse into the same branch.");
        Check(System.Text.Encoding.ASCII.GetString(catalog.Single(c => c.Id == "11-01-row").Request(201), 32, GensCharacter.Length) == GensCharacter
                && catalog.Single(c => c.Id == "11-01-row").Request(201)[6] == 0x01,
            "11-01-row: the delete request must be sub 0x01 and still carry Name@32 (原版 reads the whole echo).");
        byte[] rewardSave = catalog.Single(c => c.Id == "11-30-insert").Request(201);
        Check(System.Text.Encoding.ASCII.GetString(rewardSave, 23, GensCharacter.Length) == GensCharacter
                && rewardSave[23 + GensCharacter.Length] == 0
                && BinaryPrimitives.ReadInt32LittleEndian(rewardSave.AsSpan(36)) == GensRewardRankSent
                && BinaryPrimitives.ReadInt32LittleEndian(rewardSave.AsSpan(40)) == GensRewardStatus
                && BinaryPrimitives.ReadInt64LittleEndian(rewardSave.AsSpan(48)) == FixtureGensIndex,
            "11-30: request must carry Name@23, Rank i32@36, Status i32@40 and CharacterIndex i64@48.");
        Check(GensRewardRankSeeded != GensRewardRankSent && GensRewardStatusBefore != GensRewardStatus,
            "The two 0x11/30 legs are told apart by the surviving Rank/Status, so fixture and request must not share those values.");
        Check(!RewardSavedMatches(JsonSerializer.Serialize(new List<RewardRow>
                { new(GensCharacter, GensRewardRankSeeded, GensRewardStatus) }), hadRow: false),
            "Reward terminal must reject the INSERT leg when the row keeps the fixture Rank (that is the UPDATE leg).");
        Check(BuildFixtureSql(catalog.Single(c => c.Id == "11-04-row")).Contains("INSERT INTO dbo.Gens_Reward", StringComparison.Ordinal)
                && !BuildFixtureSql(catalog.Single(c => c.Id == "11-04-norow")).Contains("INSERT INTO dbo.Gens_Reward", StringComparison.Ordinal),
            "Gens_Reward fixture must seed the hit branch and leave the no-row branch empty.");
        // 名次通知的例把**键位挂在 0x70**、请求却是 0x11/01·03 ⇒ 这是「广播腿不是回帧腿」的唯一书面证据。
        Check(catalog.Single(c => c.Id == "11-01-notify").Sub == 0x70
                && catalog.Single(c => c.Id == "11-01-notify").RequestSub == 0x01
                && catalog.Single(c => c.Id == "11-03-changed").Sub == 0x70
                && catalog.Single(c => c.Id == "11-03-changed").RequestSub == 0x03,
            "Notify cases: case key is 0x11/70 while the request keeps its own sub — the broadcast leg is not the reply leg.");

        // 0x0B 的四支请求必须能**按原偏移读回三个字段**：图案是先铺的、名字是后写的 ⇒
        // 一旦哪天反过来（或名字段写长吃掉下一段），两侧就都在改一个不存在的角色 ⇒ 全是空转。
        foreach (var (suffix, oldName, newName) in new (string, string, string)[]
                 { ("ok", RenameOld, RenameFresh), ("taken", RenameOld, RenameTaken),
                   ("nosuch", RenameGhost, RenameFresh), ("space", RenameOld, RenameSpaced) })
        {
            byte[] ren = catalog.Single(c => c.Id == "0b-" + suffix).Request(201);
            Check(ren.Length == 56
                    && System.Text.Encoding.ASCII.GetString(ren, 12, 11).Split('\0')[0] == oldName
                    && System.Text.Encoding.ASCII.GetString(ren, 32, 11).Split('\0')[0] == FixtureAccount
                    && System.Text.Encoding.ASCII.GetString(ren, 43, 11).Split('\0')[0] == newName,
                "0b-" + suffix + ": request must read back OldName@12 / Account@32 / NewName@43 (NUL-terminated).");
        }
        Check(RenameSpaced.Contains(' ') && !RenameFresh.Contains(' '),
            "The 0b-space leg is defined by a space in the NEW name; if that constant drifts the pre-SQL reject is not being tested.");
        // 夹具的 DELETE 段本来就列着全部四个名字（清掉残留），所以判据只能看 **INSERT 之后**的那一段。
        string renameFixture = BuildFixtureSql(catalog.Single(c => c.Id == "0b-ok"));
        int insertAt = renameFixture.IndexOf("INSERT INTO dbo.Character", StringComparison.Ordinal);
        string inserted = insertAt < 0 ? string.Empty : renameFixture.Substring(insertAt);
        Check(inserted.Contains(RenameOld, StringComparison.Ordinal) && inserted.Contains(RenameTaken, StringComparison.Ordinal)
                && !inserted.Contains(RenameFresh, StringComparison.Ordinal) && !inserted.Contains(RenameGhost, StringComparison.Ordinal),
            "0b fixture must insert exactly the rename target + the collision victim; pre-creating the new name would turn 0b-ok into 0b-taken.");

        // 0xEE 各支的账号偏移**互不相同**（0x01 在 16、0x02 在 17、0x20 在 10）⇒ 抄错一个偏移，
        // 两侧就都在查一个不存在的账号，帧看着「同形」其实什么都没测。逐支按各自偏移读回账号。
        foreach (var (chipsId, sub, nameOffset) in new (string, byte, int)[]
                 { ("ee-01-chips", 0x01, 16), ("ee-01-check", 0x01, 16), ("ee-01-norow", 0x01, 16),
                   ("ee-02-inc", 0x02, 17), ("ee-20-clear", 0x20, 10),
                   ("ee-06-missing", 0x06, 17), ("ee-06-norow", 0x06, 17), ("ee-06-row", 0x06, 17) })
        {
            byte[] chips = catalog.Single(c => c.Id == chipsId).Request(201);
            Check(chips[6] == sub
                    && System.Text.Encoding.ASCII.GetString(chips, nameOffset, ChipsAccount.Length) == ChipsAccount
                    && chips[nameOffset + ChipsAccount.Length] == 0,
                chipsId + ": request must be sub 0x" + sub.ToString("X2") + " with the account NUL-terminated at [" + nameOffset + "].");
        }
        // 攻城读族六支的请求布局与夹具前置：组号 u16@10 · 周期 i32@12；带名字的例打 97、自建/无行的例打 98，
        // 且夹具必须**只对** 97 那三支 INSERT（否则 `*-first` 的前提「库里没有这组的行」会静默塌掉 = 假绿）。
        foreach (var siegeId in new[] { "80-00-row", "80-00-first", "82-00-rows", "82-00-norow", "81-00-row", "81-00-first" })
        {
            NativeCase siege = catalog.Single(c => c.Id == siegeId);
            byte[] req = siege.Request(201);
            int group = BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(10));
            int cycle = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(12));
            bool seededLeg = siegeId is "80-00-row" or "82-00-rows" or "81-00-row";
            Check(group == (seededLeg ? SiegeGroup : SiegeGroupFresh)
                    && cycle == (siege.Head == 0x82 ? 0 : 14),
                siegeId + ": request must carry MapSvrGroup u16@10 (= " + (seededLeg ? "预置组" : "空组") + ") and CastleEventCycle i32@12.");
            string siegeSql = BuildFixtureSql(siege);
            Check(siegeSql.Contains("DELETE FROM dbo.MuCastle_DATA", StringComparison.Ordinal)
                    && siegeSql.Contains("DELETE FROM dbo.MuCastle_NPC", StringComparison.Ordinal)
                    && siegeSql.Contains("INSERT INTO dbo.MuCastle_DATA", StringComparison.Ordinal)
                        == (siegeId is "80-00-row" or "81-00-row")
                    && siegeSql.Contains("INSERT INTO dbo.MuCastle_NPC", StringComparison.Ordinal)
                        == (siegeId is "82-00-rows" or "81-00-row"),
                siegeId + ": fixture must pre-seed exactly the legs that claim a row (castle data vs NPC list are separate), and always clear both groups first.");
        }
        Check(ChipsAccount.IndexOfAny(new[] { (char)32, (char)34, (char)39 }) < 0,
            "Chips fixture account must stay free of the name-bitmap characters, or the reject path is hit for the wrong reason.");
        Check(BuildFixtureSql(catalog.Single(c => c.Id == "ee-01-chips")).Contains("INSERT INTO dbo.T_MU2003_EVENT", StringComparison.Ordinal)
                && !BuildFixtureSql(catalog.Single(c => c.Id == "ee-01-norow")).Contains("INSERT INTO dbo.T_MU2003_EVENT", StringComparison.Ordinal),
            "ee fixture must seed the row leg and leave the no-row leg empty.");
        Check(ChipsRowMatches(new List<ChipsRow> { new(ChipsSeeded, "0") }, ChipsSeeded, "0")
                && !ChipsRowMatches(new List<ChipsRow> { new(ChipsSeeded, "1") }, ChipsSeeded, "0"),
            "Chips terminal must separate Check_Code 0 from 1, or ee-01-chips and ee-01-check are the same case.");

        // 0xEC 五支共用一张布局（Name@16 · EventType@27 · Count@28 · CharacterIndex i64@32）：
        // 图案先铺、字段后写，顺序反了就把 Name 盖成图案 ⇒ 五支一起空转。逐支钉回四个字段。
        foreach (var (ecId, sub, type, val) in new (string, byte, byte, byte)[]
                 { ("ec-00-row", 0x00, 0, 0), ("ec-00-norow", 0x00, 0, 0), ("ec-01-insert", 0x01, 2, 6),
                   ("ec-01-update", 0x01, 0, 9), ("ec-01-unk", 0x01, 9, 5) })
        {
            byte[] ec = catalog.Single(c => c.Id == ecId).Request(201);
            Check(ec[6] == sub && System.Text.Encoding.ASCII.GetString(ec, 16, EntryName.Length) == EntryName
                    && ec[16 + EntryName.Length] == 0 && ec[27] == type && ec[28] == val
                    && BinaryPrimitives.ReadInt64LittleEndian(ec.AsSpan(32)) == FixtureGensIndex,
                ecId + ": request must read back Name@16 / EventType@27 / Count@28 / CharacterIndex i64@32.");
        }
        Check(EntrySeeded.Length == EntryColumnNames.Length && EntrySeeded.Distinct().Count() == EntrySeeded.Length,
            "The seven seeded Entry values must be pairwise distinct, otherwise a column-order bug stays invisible.");

        // 0x75/01 是「29B 行跨 + 25B 二进制列」的形状：偏移一错、或把 blob 当文本绑，终态就会静默失真。
        byte[] art = catalog.Single(c => c.Id == "75-01-two").Request(201);
        Check(art.Length == 106
                && System.Text.Encoding.ASCII.GetString(art, 12, FixtureAccount.Length) == FixtureAccount
                && System.Text.Encoding.ASCII.GetString(art, 23, ArtifactName.Length) == ArtifactName
                && BinaryPrimitives.ReadInt32LittleEndian(art.AsSpan(36)) == 2
                && BinaryPrimitives.ReadInt64LittleEndian(art.AsSpan(40)) == FixtureGensIndex
                && art[48] == 1 && art[49] == 5 && art[50] == 3 && art[51] == 2
                && art[77] == 2 && art[78] == 6 && art[79] == 4 && art[80] == 1
                && art.AsSpan(52, 25).SequenceEqual(ArtifactBlob(0))
                && art.AsSpan(81, 25).SequenceEqual(ArtifactBlob(1)),
            "75-01-two: the 29-byte row stride (Group/Slot/Level/Color then 25B ItemInfo) must survive the layout.");
        Check(new byte[] { 0x00, 0xFF, 0x80, 0x27 }.All(b => ArtifactBlob(0).Contains(b))
                && ArtifactBlob(0).AsSpan().SequenceEqual(ArtifactBlob(0)) && !ArtifactBlob(0).SequenceEqual(ArtifactBlob(1)),
            "The artifact blob must carry 00/FF/80/27 (text-binding probes) and differ per row, or the 25B column is not being compared.");
        Check(ArtifactSeededRows().Select(r => r.slot).Distinct().Count() == ArtifactSeededRows().Length,
            "ArtifactSystem's PK is (CharacterIndex, Slot) - seeded rows must use distinct slots or the fixture itself breaks.");

        // 0x18/34 与 0x27/02：count 在 [23]、条目是 8B 步长（serial i32 → time i32）。
        // 步长或字序写错，两支就会把 time 当 serial 建到库里 ⇒ 逐条钉回。
        foreach (var (periodId, head, sub, entryCount) in new (string, byte, byte, int)[]
                 { ("18-34-mixed", 0x18, 0x34, 3), ("27-02-mixed", 0x27, 0x02, 3),
                   ("18-34-none", 0x18, 0x34, 0), ("27-02-none", 0x27, 0x02, 0) })
        {
            byte[] per = catalog.Single(c => c.Id == periodId).Request(201);
            // 帧必须容得下 count 条，且 `*-none` 是「**有余位但 count=0**」——那才是能区分
            // 「循环条件写成 <=」与写对的形状；所以这里不要求帧长精确等于 24+8*count。
            Check(per[8] == head && per[6] == sub && per[23] == entryCount && per.Length >= 24 + 8 * entryCount
                    && (entryCount > 0 || per.Length >= 32),
                periodId + ": count must sit at [23] and the frame must be able to hold that many 8-byte entries.");
            for (int i = 0; i < entryCount; i++)
                Check(BinaryPrimitives.ReadInt32LittleEndian(per.AsSpan(24 + 8 * i)) == new[] { PeriodSerial1, PeriodSerial2, PeriodSerial3 }[i]
                        && BinaryPrimitives.ReadInt32LittleEndian(per.AsSpan(28 + 8 * i)) == 4000 + 1000 * i,
                    periodId + $": entry {i} must be serial i32 @ {24 + 8 * i} then time i32 @ {28 + 8 * i}.");
        }
        Check(PeriodicMatches(PeriodicRows([(PeriodSerial1, PeriodicTimeSeeded)]), [(PeriodSerial1, PeriodicTimeSeeded)])
                && !PeriodicMatches(PeriodicRows([(PeriodSerial1, PeriodicTimeSeeded)]), [(PeriodSerial1, 4000)]),
            "The periodic terminal must tell the seeded time from the written one, or *-none proves nothing.");

        string previous = Output;
        Output = Path.Combine(Path.GetTempPath(), "MuNativeABTests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(Output);
        string evidence = Output;
        Results.Clear();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var original = new FixturePeerServer(5);
        await using var rewrite = new FixturePeerServer();
        var preparations = new List<string>();
        var bindings = new List<string>();
        string[] ids = ["17-33", "e0-50", "05-00", "18-07", "77-08-negative", "03-hole1", "03-hole2", "e9-00-failure"];
        var selected = ids.Select(id => catalog.Single(c => c.Id == id)).ToList();
        try
        {
            await RunCases(selected, original.Port, rewrite.Port,
                (item, dir, _) =>
                {
                    preparations.Add(item.Id + "/" + Path.GetFileName(dir));
                    // A fixture exception belongs only to this side, and must not stop later cases.
                    if (item.Id == "03-hole2" && Path.GetFileName(dir) == "original") throw new InvalidOperationException("fixture injection");
                    return Task.CompletedTask;
                },
                (item, _, _) => Task.FromResult<string?>(item.State is not null ? JsonSerializer.Serialize(state) : null),
                deadline.Token, TimeSpan.FromMilliseconds(200), verifyBinding: (item, side, _) =>
                {
                    int index = selected.FindIndex(c => c.Id == item.Id);
                    Check(File.Exists(Path.Combine(Output, item.Id, side, $"register-{200 + 2 * index}-0.bin")), "SQL binding check must follow GS registration.");
                    bindings.Add(item.Id + "/" + side);
                    return Task.CompletedTask;
                });
            var outcomes = Results.Select(value => JsonSerializer.SerializeToElement(value)).ToArray();
            Check(bindings.Count == selected.Count * 2 - 1, "Binding checks were skipped or called before a failed preparation.");
            Check(outcomes.Length == selected.Count && preparations.Count == selected.Count * 2, "A failed case suppressed later preparations.");
            foreach (string id in new[] { "17-33", "e0-50", "18-07", "77-08-negative", "e9-00-failure" })
                Check(outcomes.Single(r => r.GetProperty("name").GetString() == id).GetProperty("passed").GetBoolean(), "Later case should run and pass: " + id);
            var warehouse = outcomes.Single(r => r.GetProperty("name").GetString() == "05-00");
            Check(!warehouse.GetProperty("passed").GetBoolean()
                && warehouse.GetProperty("original").GetProperty("frames")[0].GetProperty("length").GetInt32() == -1
                && warehouse.GetProperty("rewrite").GetProperty("frames")[0].GetProperty("length").GetInt32() == 6040,
                "Original timeout must preserve healthy rewrite reply.");
            Check(File.Exists(Path.Combine(Output, "05-00", "rewrite", "main.bin")), "No-reply case lost the received opposite-side frame.");
            Check(!outcomes.Single(r => r.GetProperty("name").GetString() == "03-hole1").GetProperty("passed").GetBoolean(), "Matching success ACK with ghost slots must fail.");
            Check(outcomes.Single(r => r.GetProperty("name").GetString() == "03-hole2").GetProperty("original").GetProperty("errorType").GetString() == nameof(InvalidOperationException), "Setup failure phase was lost.");
            Check(original.Connections == 9 && rewrite.Connections == 10, "Every case/side needs fresh connections, plus second GS only where required.");
            Check(File.Exists(Path.Combine(Output, "18-07", "original", "register-206-0.bin")), "Fresh registration evidence was not saved.");
            Check(!JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(Output, "results.json"))).RootElement.GetProperty("passed").GetBoolean(), "Partial matches must not pass the run.");
            Console.WriteLine("CASE ISOLATION PASSED: timeout -> later currency match; two-GS relay/broadcast; per-side setup; ghost rejection; received-frame evidence. " + evidence);
        }
        finally { Output = previous; Results.Clear(); }
    }

    /// <summary>
    /// 「零回帧 + DB 终态」例形的三个方向都要有反证 —— 这类例形天生容易假绿：
    /// ① 两侧都不回本键帧、且终态等于预期 ⇒ MATCH；
    /// ② 只有一侧多回了本键帧 ⇒ 该侧判负（不得因为「没有字节窗口可比」而被吞成通过）；
    /// ③ 两侧都不回帧、但也都没改库（终态 = 夹具原样）⇒ 两侧同错仍判负。
    /// 只走回环 TCP，不碰 SQL。
    /// </summary>
    private static async Task VerifyZeroReplyShape()
    {
        static void Check(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
        var catalog = CaseCatalog();
        // 每条零回帧例都要过这三个方向；新增这类例必须先在这里登记它的「正确终态」与「没动手时的终态」，
        // 否则等于给一个没有反证的判据开口子（本仓在「判据没被用例钉住」上踩过两次）。
        var shapes = new (string Id, string Good, string Idle)[]
        {
            ("4c-00", JsonSerializer.Serialize(new AccountSlots(ReorderNames, ReorderIndices)),
                     JsonSerializer.Serialize(new AccountSlots(FixtureNames, FixtureIndices))),
            ("f0-01", JsonSerializer.Serialize(WarpEntries), JsonSerializer.Serialize(WarpStale)),
            ("f2-02", JsonSerializer.Serialize(new SoulState(SoulPurchasesAfter, SoulExpectedRows(SoulWrite))),
                     JsonSerializer.Serialize(new SoulState(SoulPurchasesBefore, SoulStaleRow))),
            ("7c-01", ShopRowJson(ShopBlobHex(writtenSlot: ShopWrittenSlot)), ShopRowJson(ShopBlobHex())),
            ("11-30-insert", JsonSerializer.Serialize(new List<RewardRow>
                { new(GensCharacter, GensRewardRankSent, GensRewardStatus) }), JsonSerializer.Serialize(new List<RewardRow>())),
            ("11-30-update", JsonSerializer.Serialize(new List<RewardRow>
                { new(GensCharacter, GensRewardRankSeeded, GensRewardStatus) }), JsonSerializer.Serialize(new List<RewardRow>
                { new(GensCharacter, GensRewardRankSeeded, GensRewardStatusBefore) })),
            ("ee-20-clear", JsonSerializer.Serialize(new List<ChipsRow> { new(0, "0") }),
                               JsonSerializer.Serialize(new List<ChipsRow> { new(ChipsSeeded, "0") })),
            // 0xEC 三支写腿：Good = 本例预期的终态；Idle = 「什么都没做/做错了列」的反证态。
            // ec-01-unk 的预期终态就是「一动不动」，所以它的反证态取「把 Count 写进了错误的列」——
            // 这正是未知 EventType 被错误取模（9 % 8 = 1）时会发生的形状。
            // ec-01-insert 的实测预期终态就是「行没建成」（原版 INSERT 点名不存在的列）⇒
            // 它的反证态取「行建成了、值也落对了」，用来证明这条判据不是恒真。
            ("ec-01-insert", JsonSerializer.Serialize(Array.Empty<int>()),
                             JsonSerializer.Serialize(new[] { 0, 0, 6, 0, 0, 0, 0 })),
            ("ec-01-update", JsonSerializer.Serialize(new[] { 9, 2, 3, 4, 5, 6, 7 }),
                             JsonSerializer.Serialize(EntrySeeded)),
            ("ec-01-unk", JsonSerializer.Serialize(EntrySeeded),
                          JsonSerializer.Serialize(new[] { 1, 5, 3, 4, 5, 6, 7 })),
            ("75-01-two", JsonSerializer.Serialize(new[]
                { ArtifactRowAt(5, 1, 3, 2, 0), ArtifactRowAt(6, 2, 4, 1, 1) }),
                          JsonSerializer.Serialize(ArtifactSeededRows())),
            ("75-01-empty", JsonSerializer.Serialize(Array.Empty<ArtifactRow>()),
                             JsonSerializer.Serialize(ArtifactSeededRows())),
            ("18-34-mixed", PeriodicJson([(PeriodSerial1, 4000), (PeriodSerial2, 5000), (PeriodSerial3, 6000)]),
                             PeriodicJson([(PeriodSerial1, PeriodicTimeSeeded)])),
            ("18-34-none", PeriodicJson([(PeriodSerial1, PeriodicTimeSeeded)]),
                            PeriodicJson([(PeriodSerial1, 4000)])),
            ("27-02-mixed", PeriodicJson([(PeriodSerial1, 4000), (PeriodSerial2, 5000), (PeriodSerial3, 6000)]),
                             PeriodicJson([(PeriodSerial1, PeriodicTimeSeeded)])),
            ("27-02-none", PeriodicJson([(PeriodSerial1, PeriodicTimeSeeded)]),
                            PeriodicJson([(PeriodSerial1, 4000)])),
            // ★ 2026-11-02（DS 总账 §三「台架门禁失败」）：`30-save` 是第 17 条零回帧例，
            //   以前漏登 ⇒ 当前 118 例目录的 `--self-test` 在 VerifyZeroReplyShape 红。
            //   Good = 请求带来的新值（`SaveSent`），Idle = 夹具前置值（`SaveSeeded`）：
            //   两支 16 列**逐列不同**，「发了但没写库」当场落在 Idle 上、判负。
            //   `InvBytes` 两侧同为 5975（长度不是判别量）⇒ 判别量是 blob 头四字节 `SaveSent.InvFirst`。
            ("30-save", JsonSerializer.Serialize(SaveSent), JsonSerializer.Serialize(SaveSeeded)),
            //   31-save（2026-11-04 晚轮）：0x31 只写 Inventory 一列 ⇒ Good 只让 InvFirst 变，
            //   Idle 保持夹具全零。反证方向 =「没写库」落 Idle、「其余 16 列被顺带改写」也落不到 Good。
            ("31-save", JsonSerializer.Serialize(SaveSeeded with { InvFirst = 0x01020304 }),
                        JsonSerializer.Serialize(SaveSeeded)),
            //   34-pet-save / 33-option-save（2026-11-04 晚轮第二批）：写腿终态 vs 夹具前置态。
            //   Idle 侧都是「夹具原样」，Good 侧是「请求值全部落库」——没写、少写一列、写错列都落不到 Good。
            ("34-pet-save", JsonSerializer.Serialize(PetSent), JsonSerializer.Serialize(PetSeeded)),
            ("33-option-save", JsonSerializer.Serialize(OptionSent), JsonSerializer.Serialize(OptionSeeded)),
        };
        Check(shapes.Select(s => s.Id).OrderBy(id => id, StringComparer.Ordinal).SequenceEqual(
                  catalog.Where(c => !c.ExpectReply).Select(c => c.Id).OrderBy(id => id, StringComparer.Ordinal)),
            "Every zero-reply case in the catalog needs the three-direction shape test.");
        string previous = Output;
        Output = Path.Combine(Path.GetTempPath(), "MuNativeABTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Output);
        async Task<JsonElement> Run(NativeCase item, FixturePeerServer original, FixturePeerServer rewrite, string state)
        {
            Results.Clear();
            await RunCases([item], original.Port, rewrite.Port, (_, _, _) => Task.CompletedTask,
                (_, _, _) => Task.FromResult<string?>(state), CancellationToken.None, TimeSpan.FromMilliseconds(200));
            Check(Results.Count == 1, "Zero-reply runner must produce exactly one result.");
            return JsonSerializer.SerializeToElement(Results.Single());
        }
        try
        {
            foreach ((string id, string good, string idle) in shapes)
            {
                NativeCase item = catalog.Single(c => c.Id == id);
                await using var silent = new FixturePeerServer(item.Head);
                await using var loud = new FixturePeerServer();
                var match = await Run(item, silent, silent, good);
                Check(!match.GetProperty("expectReply").GetBoolean() && match.GetProperty("databaseState").GetBoolean(),
                    id + ": result must record the zero-reply shape explicitly.");
                Check(match.GetProperty("passed").GetBoolean() && match.GetProperty("stateEqual").GetBoolean()
                    && match.GetProperty("differences").GetProperty("main").GetArrayLength() == 0,
                    id + ": both-silent sides with the correct final state must MATCH.");
                Check(match.GetProperty("original").GetProperty("frames")[0].GetProperty("length").GetInt32() == -1
                    && match.GetProperty("original").GetProperty("frames")[0].GetProperty("contract").GetBoolean(),
                    id + ": a zero-reply case must treat the absent frame as the passing contract, not as an error.");

                var asymmetric = await Run(item, silent, loud, good);
                Check(!asymmetric.GetProperty("passed").GetBoolean(), id + ": a side that answers a no-reply branch must fail.");
                Check(asymmetric.GetProperty("original").GetProperty("passed").GetBoolean()
                    && !asymmetric.GetProperty("rewrite").GetProperty("passed").GetBoolean(),
                    id + ": the unexpected reply must be attributed to the replying side only.");
                Check(asymmetric.GetProperty("rewrite").GetProperty("frames")[0].GetProperty("length").GetInt32()
                        == FixturePeerServer.ReplyLengthFor(item.Head),
                    id + ": the replying side must have recorded exactly the frame the fixture sent.");

                var bothIdle = await Run(item, silent, silent, idle);
                Check(!bothIdle.GetProperty("passed").GetBoolean(), id + ": two sides that both left the table untouched must not MATCH.");
                Check(bothIdle.GetProperty("stateEqual").GetBoolean(), id + ": must fail on the assertion, not on cross-side equality.");
                Check(!bothIdle.GetProperty("original").GetProperty("passed").GetBoolean()
                    && !bothIdle.GetProperty("rewrite").GetProperty("passed").GetBoolean(),
                    id + ": both sides must independently fail the post-state assertion.");
            }
            Console.WriteLine("ZERO-REPLY SHAPE PASSED (" + string.Join('+', shapes.Select(s => s.Id))
                + "): both-silent match; one-side reply attributed; both-idle rejected. " + Output);
        }
        finally { Output = previous; Results.Clear(); }
    }

    // Protocol fixture only: validates the real runner, not original business/SQL equivalence.
    private sealed class FixturePeerServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly ConcurrentDictionary<ushort, TcpClient> _peers = new();
        private readonly List<Task> _workers = new();
        private readonly Task _accept;
        private readonly IReadOnlySet<byte> _silentHeads;
        private int _connections;
        public int Connections => _connections;
        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
        public FixturePeerServer(params byte[] silentHeads)
        { _silentHeads = silentHeads.ToHashSet(); _listener.Start(); _accept = Accept(); }
        /// <summary>回环夹具对每个 head 的回包长度。②方向的断言必须用这里算，不能写死 16 —— 否则同 head 的新支（如 0x18/34）会撞上别的支的专用长度。</summary>
        public static int ReplyLengthFor(byte head) =>
            head switch { 5 => 6040, 0x18 => 280, 0x77 => 192, 3 => 40, 0xE9 => 28, 0x17 => 40, 0xE0 => 88, _ => 16 };
        private async Task Accept()
        {
            try
            {
                while (!_stop.IsCancellationRequested)
                {
                    var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                    Interlocked.Increment(ref _connections); _workers.Add(Serve(client));
                }
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        }
        private async Task Serve(TcpClient client)
        {
            ushort code = 0;
            using (client)
            {
                try
                {
                    using var peer = new Peer(client);
                    byte[] registration = await peer.Read(_stop.Token);
                    code = BinaryPrimitives.ReadUInt16LittleEndian(registration.AsSpan(64));
                    _peers[code] = client;
                    foreach (var (head, length) in new[] { (0, 16), (0xF2, 112), (0xF3, 32), (0x90, 40) })
                        await peer.Send(Frame((byte)head, 0, length), _stop.Token);
                    while (!_stop.IsCancellationRequested)
                    {
                        byte[] req = await peer.Read(_stop.Token);
                        byte head = req[8];
                        if (_silentHeads.Contains(head)) continue;
                        byte[] reply = Frame(head, req[6], ReplyLengthFor(head));
                        if (head == 0x18) BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(276), 7654321);
                        if (head == 0x77) { reply[184] = 0xFE; reply[50] = 2; BinaryPrimitives.WriteInt64LittleEndian(reply.AsSpan(40), 900); }
                        if (head == 3) reply[32] = 1;
                        if (head == 0x17)
                        {
                            ushort target = BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(28));
                            await _peers[target].GetStream().WriteAsync(reply, _stop.Token);
                        }
                        else if (head == 0xE0)
                        {
                            reply[7] = req[7];
                            foreach (var target in _peers.Where(p => p.Key == code || p.Key == code + 1).Select(p => p.Value)) await target.GetStream().WriteAsync(reply, _stop.Token);
                        }
                        else await peer.Send(reply, _stop.Token);
                    }
                }
                catch (Exception error) when (error is OperationCanceledException or System.IO.IOException or ObjectDisposedException) { }
                finally { if (code != 0) _peers.TryRemove(code, out _); }
            }
        }
        public async ValueTask DisposeAsync()
        {
            _stop.Cancel(); _listener.Stop();
            await _accept; await Task.WhenAll(_workers); _stop.Dispose();
        }
    }
}
