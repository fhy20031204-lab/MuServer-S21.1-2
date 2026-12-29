using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MuServer.GameServer;

/// <summary>
/// 金标帧回归台架 —— 把「原版证据」固化成**数据**（JSON），回放重写版并逐字节比对。
///
/// <para><b>为什么需要它（2026-09-17 的教训）</b></para>
/// <para>自检与集成测试都是**回环**的：GS → 假上游 → GS。它们能证明「自洽」，
/// <b>但不能证明「与原版一致」</b>。实例：40B 记录 <c>[14]</c> 应取 DS 记录的
/// <c>[15]</c>(CtlCode)，重写版却取了 <c>[14]</c>(Class)，
/// 而测试断言写的就是 <c>rec[14]</c> —— <b>断言跟着实现一起错</b>，永远抓不到。</para>
///
/// <para><b>本台架的两条规矩</b></para>
/// <list type="number">
/// <item><b>输入用语义字段描述</b>：<c>"ctlCode": 32</c> 而不是手敲偏移。向量由
/// <see cref="BuildCharacterListRecord"/> 按 **DS 侧 96B 布局**装配，
/// 期望值按 **GS 侧反汇编**给出。两侧若不一致，测试立刻红。</item>
/// <item><b>每条向量必须声明证据等级</b>（<see cref="GoldenTier"/>）：
/// <c>live-original</c>（活体抓原版，最强）&gt; <c>disasm</c>（从原版反汇编誊写）
/// &gt; <c>self</c>（从重写版自身录，**只是回归基线，不构成证据**）。
/// 禁止把 <c>self</c> 当证明用。</item>
/// </list>
///
/// <para><b>与既有设施的关系</b>：活体对拍的范本见
/// <c>S21-JoinServer/src/JoinCapture.cs</c>（wire 捕获 JSON + schema）与
/// <c>S21-ChatServer/docs/A-B活体对拍_2026-09-17/</c>（两份捕获 diff）。
/// ★ 2026-09-25 第九十八轮：<c>live-original</c> 向量已进场（2 条）——登录应答逐字节一致 PASS，
/// 角色列表登记 KNOWN-DIVERGENT（帧[11] 全局值 + 装备外观 60B 源区）；
/// 来源 = S2C 密码解密后的真机下行明文时间线（<c>.ida-mcp/_r97_s2c_cipher_recon.md</c>）。</para>
/// </summary>
internal static class FrameGolden
{
    /// <summary>证据等级。</summary>
    internal static class GoldenTier
    {
        /// <summary>活体抓原版 —— 最强证据。</summary>
        public const string LiveOriginal = "live-original";

        /// <summary>从原版反汇编誊写。</summary>
        public const string Disasm = "disasm";

        /// <summary>从重写版自身录 —— **只是回归基线，不是证据**。</summary>
        public const string Self = "self";
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
    };

    /// <summary>向量文档。</summary>
    internal sealed class Document
    {
        [JsonPropertyName("schema")]
        public string Schema { get; init; } = "mu-gameserver-golden/v1";

        [JsonPropertyName("note")]
        public string Note { get; init; } = string.Empty;

        [JsonPropertyName("vectors")]
        public List<Vector> Vectors { get; init; } = [];
    }

    /// <summary>一条向量。</summary>
    internal sealed class Vector
    {
        [JsonPropertyName("id")]
        public string Id { get; init; } = string.Empty;

        /// <summary><c>character-list</c> / <c>character-create</c> / <c>character-delete</c>。</summary>
        [JsonPropertyName("kind")]
        public string Kind { get; init; } = string.Empty;

        [JsonPropertyName("tier")]
        public string Tier { get; init; } = GoldenTier.Self;

        /// <summary>证据出处：反汇编地址 / 文档 / 抓包文件。</summary>
        [JsonPropertyName("source")]
        public string Source { get; init; } = string.Empty;

        [JsonPropertyName("note")]
        public string Note { get; init; } = string.Empty;

        /// <summary>直接给 DG 回包原始字节（未给 <see cref="Record"/> 时使用）。</summary>
        [JsonPropertyName("dgReplyHex")]
        public string? DgReplyHex { get; init; }

        /// <summary>25B 物品记录原始字节（<c>item-slot-decode</c> 向量用）。</summary>
        [JsonPropertyName("record25Hex")]
        public string? Record25Hex { get; init; }

        /// <summary>角色列表的语义化 96B 记录（给了它就不用 <see cref="DgReplyHex"/>）。</summary>
        [JsonPropertyName("record")]
        public RecordInput? Record { get; init; }

        /// <summary>选角 140B 向量的语义化 9152B DS 回包输入。</summary>
        [JsonPropertyName("select")]
        public SelectInput? Select { get; init; }

        /// <summary>52B 属性快照帧（加点/洗点）的语义化输入。</summary>
        [JsonPropertyName("attributes")]
        public AttributesInput? Attributes { get; init; }

        /// <summary>属性快照帧的 <c>帧[4]</c>（回帧 <c>[4] = 它 + 0x10</c>）。</summary>
        [JsonPropertyName("requestByte4")]
        public byte RequestByte4 { get; init; }

        /// <summary>登录应答的结果码。</summary>
        [JsonPropertyName("loginCode")]
        public byte LoginCode { get; init; }

        /// <summary>洗点预算错误码（0x81/0x82/0x83）。</summary>
        [JsonPropertyName("errorCode")]
        public byte ErrorCode { get; init; }

        /// <summary>物品族向量的槽号（Drop 的源槽 / Use 的源槽）。</summary>
        [JsonPropertyName("slot")]
        public byte Slot { get; init; }

        /// <summary>12B 通知帧 <c>[4..5]</c>：槽记录 <c>+6</c> 的物品主码（原版 <c>movzx eax, word ptr [rsi+6]</c>）。</summary>
        [JsonPropertyName("itemIndex")]
        public ushort ItemIndex { get; init; }

        /// <summary>12B 通知帧 <c>[8..11]</c>：槽记录 <c>+232</c> 的低 dword（原版 <c>mov eax, [rsi+0E8h]</c>）。</summary>
        [JsonPropertyName("recordDword232")]
        public uint RecordDword232 { get; init; }

        /// <summary>Drop 向量：回帧 <c>[3]</c> 是受理(1)还是拒绝(0)。</summary>
        [JsonPropertyName("accepted")]
        public bool Accepted { get; init; }

        /// <summary>Use 受理帧 <c>[4..7]</c>/<c>[16..19]</c> 的源字段（原版 <c>sess+0xFC</c>，f32）。</summary>
        [JsonPropertyName("sessFloat0xFC")]
        public float SessFloat0xFC { get; init; }

        /// <summary>Use 受理帧 <c>[12..15]</c>/<c>[20..23]</c> 的源字段（原版 <c>sess+0x170</c>，i32）。</summary>
        [JsonPropertyName("sessInt0x170")]
        public int SessInt0x170 { get; init; }

        /// <summary>Use 兜底链扣减帧 <c>[4]</c>：消耗后剩余耐久/数量（原版 <c>(int)新耐久</c> 截断到字节）。</summary>
        [JsonPropertyName("remainingDurability")]
        public byte RemainingDurability { get; init; }

        /// <summary>0x24 Move 回帧 <c>[4]</c>：0xFF=拒 / 成功=目标存储类型字节（执行器返回 tFlag）。</summary>
        [JsonPropertyName("moveResult")]
        public byte MoveResult { get; init; }

        /// <summary>0x24 Move 回帧 <c>[6..7]</c> 的槽号（拒=源槽 / 成=目标槽，LE u16）。</summary>
        [JsonPropertyName("moveSlot")]
        public ushort MoveSlot { get; init; }

        /// <summary>0x24 Move 回帧 <c>[8..22]</c> 的 15B 外观（槽记录 EncodeAppearance15；缺省 = FF 填充形态）。</summary>
        [JsonPropertyName("appearance15Hex")]
        public string? Appearance15Hex { get; init; }

        /// <summary>0x24 视口广播 <c>[4]/[5]</c>：会话号高/低字节（原版两次单字节赋值形态）。</summary>
        [JsonPropertyName("sessionIndex")]
        public ushort SessionIndex { get; init; }

        /// <summary>0x24 视口广播 <c>[6..25]</c>：会话 <c>+1077..1096</c> 的 20B（语义未定名，原样搬运）。</summary>
        [JsonPropertyName("sessionBlob20Hex")]
        public string? SessionBlob20Hex { get; init; }

        /// <summary>0x33 Sell 成功帧 <c>[4..7]</c>：卖出后的会话金币低 dword（原版 <c>p[54]</c> = Money@216）。</summary>
        [JsonPropertyName("sellMoneyLowDword")]
        public uint SellMoneyLowDword { get; init; }

        /// <summary>金币袋回帧 <c>[4]</c>：请求帧[3] 的回显（地面索引高字节，一手 v102=客户端帧）。</summary>
        [JsonPropertyName("goldEchoFrame3")]
        public byte GoldEchoFrame3 { get; init; }

        /// <summary>金币袋回帧 <c>[6]</c>：请求帧[4] 的回显（地面索引低字节）。</summary>
        [JsonPropertyName("goldEchoFrame4")]
        public byte GoldEchoFrame4 { get; init; }

        /// <summary>金币袋回帧 <c>[7..10]</c>：金币低 dword（大端写入；封顶 2e9 后的值）。</summary>
        [JsonPropertyName("goldMoneyLowDword")]
        public uint GoldMoneyLowDword { get; init; }

        /// <summary>建角上限表语义输入（live 列表向量用）：部署件 CharacterCreationLimit.xml 的两个属性。</summary>
        [JsonPropertyName("creationLimitEnable")]
        public bool? CreationLimitEnable { get; init; }

        /// <summary>MaxCharacterCreateLimit（原版 dword_14089E0BC；列表帧 [11] 的来源）。</summary>
        [JsonPropertyName("creationLimitMax")]
        public byte? CreationLimitMax { get; init; }

        /// <summary>期望的输出帧（**整帧**）十六进制。</summary>
        [JsonPropertyName("expectHex")]
        public string ExpectHex { get; init; } = string.Empty;

        /// <summary>
        /// <b>已知偏差向量</b>：<see cref="ExpectHex"/> 是**原版的真实行为**，
        /// 但重写版当前还不一致。台架会把它记为 <c>KNOWN-DIVERGENT</c>（不算失败），
        /// 并把差异打印出来；**一旦重写版改对，它会变成 <c>XPASS</c> 并提示升级为普通向量**。
        ///
        /// <para>用途：把「原版长什么样」登记下来当成修复靶子，
        /// 而不是像 <c>self</c> 级那样把当前（可能错的）行为锁死。</para>
        /// </summary>
        [JsonPropertyName("knownDivergence")]
        public bool KnownDivergence { get; init; }

        /// <summary>已知偏差的逐槽说明。</summary>
        [JsonPropertyName("divergenceNote")]
        public string DivergenceNote { get; init; } = string.Empty;

        /// <summary>
        /// <b>未断言偏移</b>：这些字节**不参与比对**，因为它们的原版取值由
        /// **未建模的运行时表**决定，反汇编推不出确定值（推不出就不许假装钉住）。
        ///
        /// <para>台架会：① 比对时跳过这些偏移；② 在 PASS 行里打印未断言字节数；
        /// ③ 文件末尾汇总。**未断言字节不是"通过"，只是"不主张"** ——
        /// 目的是让缺口**机器可见**，而不是靠散文描述。</para>
        ///
        /// <para>与 <see cref="KnownDivergence"/> 的区别：<c>knownDivergence</c> 是
        /// 「我知道原版是 X，重写版还不是 X」；本字段是「**原版是 X 还是 Y 我不知道**」。</para>
        /// </summary>
        [JsonPropertyName("unassertedOffsets")]
        public List<int> UnassertedOffsets { get; init; } = [];
    }

    /// <summary>
    /// 选角 140B 向量的语义化 DS 9152B 回包输入。
    /// <b>只列 GS 侧实际读的字段</b>（其余位置一律 0）。
    /// </summary>
    internal sealed class SelectInput
    {
        /// <summary>DS 回包 <c>[6356]</c> → CG 帧 <c>[14]</c>（CtlCode）。</summary>
        [JsonPropertyName("ctlCode")]
        public byte CtlCode { get; init; }

        /// <summary>DS 回包 <c>[46..49]</c> 的 4 字节原值 → CG 帧 <c>[52..55]</c>（cLevel+MasterLevel）。</summary>
        [JsonPropertyName("levelWord")]
        public int LevelWord { get; init; }

        /// <summary>DS <c>[52]</c> 可用加点数。</summary>
        [JsonPropertyName("levelUpPoints")]
        public int LevelUpPoints { get; init; }

        /// <summary>DS <c>[64..83]</c> 五维基础（Str/Dex/Vit/Ene/Ldr）。</summary>
        [JsonPropertyName("stats")]
        public List<int> Stats { get; init; } = [];

        /// <summary>DS <c>[84..115]</c> 派生八项（Life/MaxLife/Mana/MaxMana/BP/MaxBP/Shield/MaxShield）。</summary>
        [JsonPropertyName("derived")]
        public List<int> Derived { get; init; } = [];
    }

    /// <summary>52B 属性快照帧的语义化输入（加点与洗点共用同一形状）。</summary>
    internal sealed class AttributesInput
    {
        [JsonPropertyName("base")]
        public List<int> Base { get; init; } = [];

        [JsonPropertyName("bonus")]
        public List<int> Bonus { get; init; } = [];

        [JsonPropertyName("derived")]
        public List<int> Derived { get; init; } = [];

        [JsonPropertyName("levelUpPoints")]
        public int LevelUpPoints { get; init; }

        [JsonPropertyName("levelProgression")]
        public int LevelProgression { get; init; }

        [JsonPropertyName("formIndex")]
        public int FormIndex { get; init; }

        // ---- 52B 快照帧需要的会话字段（原版 i32/f32 混排，见 GS 总账第十三节）----
        [JsonPropertyName("sessInt168")] public int SessInt168 { get; init; }
        [JsonPropertyName("sessInt16C")] public int SessInt16C { get; init; }
        [JsonPropertyName("sessFloat100")] public float SessFloat100 { get; init; }
        [JsonPropertyName("sessFloat10C")] public float SessFloat10C { get; init; }
        [JsonPropertyName("sessInt144")] public int SessInt144 { get; init; }
        [JsonPropertyName("sessInt148")] public int SessInt148 { get; init; }
        [JsonPropertyName("sessInt174")] public int SessInt174 { get; init; }
        [JsonPropertyName("sessInt178")] public int SessInt178 { get; init; }
    }

    /// <summary>
    /// 角色列表向量的语义化输入 —— <b>按 DS 侧 96B 布局的字段名书写</b>，
    /// 这是防「取错偏移」的核心。
    /// </summary>
    internal sealed class RecordInput
    {
        [JsonPropertyName("session")]
        public ushort Session { get; init; } = 7;

        [JsonPropertyName("account")]
        public string Account { get; init; } = "test";

        [JsonPropertyName("handle")]
        public long Handle { get; init; } = 0x1122334455667788L;

        [JsonPropertyName("moveCnt")]
        public byte MoveCnt { get; init; } = 5;

        [JsonPropertyName("extClass")]
        public short ExtClass { get; init; } = 3;

        [JsonPropertyName("extWarehouse")]
        public byte ExtWarehouse { get; init; } = 2;

        [JsonPropertyName("createCount")]
        public int CreateCount { get; init; } = 1;

        [JsonPropertyName("slot")]
        public byte Slot { get; init; }

        [JsonPropertyName("name")]
        public string Name { get; init; } = "Hero";

        [JsonPropertyName("level")]
        public short Level { get; init; }

        /// <summary>DS 记录 <c>[14]</c>。</summary>
        [JsonPropertyName("class")]
        public byte Class { get; init; }

        /// <summary>DS 记录 <c>[15]</c>。**CG 帧的 <c>[14]</c> 取的是它**（2026-09-17 订正）。</summary>
        [JsonPropertyName("ctlCode")]
        public byte CtlCode { get; init; }

        [JsonPropertyName("gStatus")]
        public byte GStatus { get; init; }

        [JsonPropertyName("pkLevel")]
        public byte PkLevel { get; init; }

        [JsonPropertyName("coreItemLevel")]
        public byte CoreItemLevel { get; init; }

        /// <summary>装备 12 槽（60B，对应记录 <c>[16..75]</c>）；空串 = 全 0。</summary>
        [JsonPropertyName("equipmentHex")]
        public string EquipmentHex { get; init; } = string.Empty;
    }

    /// <summary>运行结果。</summary>
    internal sealed class Result
    {
        public int Total { get; init; }

        public int Passed { get; init; }

        public int Failed { get; init; }

        /// <summary>已知偏差向量中「仍与原版不一致」的条数（不算失败）。</summary>
        public int KnownDivergent { get; init; }

        /// <summary>已知偏差向量中「已经改对」的条数 —— 应把该向量升级为普通向量。</summary>
        public int Fixed { get; init; }

        /// <summary>未断言字节总数（原版取值由未建模的运行时表决定，推不出 ⇒ 不主张）。</summary>
        public int UnassertedBytes { get; init; }

        /// <summary>按证据等级统计。</summary>
        public Dictionary<string, int> ByTier { get; init; } = new(StringComparer.Ordinal);
    }

    /// <summary>加载向量文档。</summary>
    public static Document Load(string path)
    {
        string json = File.ReadAllText(path, Encoding.UTF8);
        Document document = JsonSerializer.Deserialize<Document>(json, JsonOptions)
            ?? throw new InvalidOperationException("golden document is empty: " + path);
        if (!string.Equals(document.Schema, "mu-gameserver-golden/v1", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "unexpected golden schema: " + document.Schema + "（期望 mu-gameserver-golden/v1）");
        }

        return document;
    }

    /// <summary>逐条回放并比对；返回统计。</summary>
    public static Result Run(Document document, TextWriter output)
    {
        int passed = 0;
        int failed = 0;
        int divergent = 0;
        int fixedGap = 0;
        var byTier = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (Vector vector in document.Vectors)
        {
            byte[] actual;
            try
            {
                actual = Replay(vector);
            }
            catch (Exception exception)
            {
                failed++;
                output.WriteLine($"  FAIL {vector.Id} [{vector.Tier}] —— 回放抛异常: {exception.Message}");
                continue;
            }

            byte[] expected = ParseHex(vector.ExpectHex);
            byTier[vector.Tier] = byTier.GetValueOrDefault(vector.Tier) + 1;
            bool equal = EqualExceptUnasserted(actual, expected, vector.UnassertedOffsets, out int lengthMismatch);

            // ---- 已知偏差向量：期望值是「原版真实行为」，当前不一致不算失败 ----
            if (vector.KnownDivergence)
            {
                if (equal)
                {
                    fixedGap++;
                    output.WriteLine($"  XPASS {vector.Id} [{vector.Tier}] —— **重写版已与原版一致**！"
                        + "请把 knownDivergence 去掉、升级为普通向量。");
                    continue;
                }

                divergent++;
                output.WriteLine($"  KNOWN-DIVERGENT {vector.Id} [{vector.Tier}] —— 与原版仍有差异（已登记，非失败）");
                if (!string.IsNullOrEmpty(vector.DivergenceNote))
                {
                    output.WriteLine($"       偏差: {vector.DivergenceNote}");
                }

                WriteHexDiff(output, expected, actual);
                continue;
            }

            if (equal)
            {
                passed++;
                string unasserted = vector.UnassertedOffsets.Count == 0
                    ? string.Empty
                    : $"（{vector.UnassertedOffsets.Count} 字节未断言: {string.Join(",", vector.UnassertedOffsets)}）";
                output.WriteLine($"  PASS {vector.Id} [{vector.Tier}] {expected.Length}B{unasserted}");
                continue;
            }

            failed++;
            string why = lengthMismatch != 0
                ? $"长度不符（期望 {expected.Length}B / 实际 {actual.Length}B）"
                : "逐字节不符";
            output.WriteLine($"  FAIL {vector.Id} [{vector.Tier}] —— {why}");
            output.WriteLine($"       证据: {vector.Source}");
            if (!string.IsNullOrEmpty(vector.Note))
            {
                output.WriteLine($"       说明: {vector.Note}");
            }

            WriteHexDiff(output, expected, actual);
        }

        return new Result
        {
            Total = document.Vectors.Count,
            Passed = passed,
            Failed = failed,
            KnownDivergent = divergent,
            Fixed = fixedGap,
            UnassertedBytes = document.Vectors.Sum(v => v.UnassertedOffsets.Count),
            ByTier = byTier,
        };
    }

    /// <summary>按 <see cref="Vector.Kind"/> 回放到对应的协议函数。</summary>
    private static byte[] Replay(Vector vector) => vector.Kind switch
    {
        "character-list" => ReplayCharacterList(vector),
        "character-create" => CharacterOpsProtocol.BuildCreateReply(DgReplyFor(vector)),
        "character-delete" => CharacterOpsProtocol.BuildDeleteReply(DgReplyFor(vector)),
        "select-reply" => CharacterOpsProtocol.BuildSelectReply(
            BuildSelectReply(vector.Select ?? throw Missing(vector, "select"))),
        "addpoint-reply" => AddPointProtocol.BuildReply(
            vector.RequestByte4, ToAttributes(vector.Attributes ?? throw Missing(vector, "attributes"))),
        // ★ 2026-09-18：原 `commandreset-error` kind 已移除 —— 它断言的 52B 帧
        // **在洗点链路里不存在**（洗点发 6B/12B；52B 是加点专有）。保留它会锁死一个错行为。
        "join-auth-reply" => JoinAuthProtocol.BuildClientLoginReply(vector.LoginCode),
        "item-get-reply" => ItemFamilyProtocol.BuildGetReply(),
        "item-extra-notify" => ItemFamilyProtocol.BuildExtraNotify(
            vector.ItemIndex, vector.Slot, vector.RecordDword232),
        "summon-ref-notify" => ItemFamilyProtocol.BuildSummonRefNotify(
            vector.Slot, ActiveSummonSlots.NotifyRemove),
        "item-drop-reply" => ItemFamilyProtocol.BuildDropReply(vector.Accepted, vector.Slot),
        "item-use-accept" => ItemFamilyProtocol.BuildUseAccept(vector.SessFloat0xFC, vector.SessInt0x170),
        "item-use-success" => ItemFamilyProtocol.BuildUseSuccess(vector.Slot),
        "item-use-consume-partial" => ItemFamilyProtocol.BuildUseConsumePartial(
            vector.Slot, vector.RemainingDurability),
        "item-move-reply" => ItemFamilyProtocol.BuildMoveReply(
            vector.MoveResult,
            vector.MoveSlot,
            DecodeFixed(vector.Appearance15Hex, 15, vector)),
        "item-move-broadcast" => ItemFamilyProtocol.BuildMoveAppearanceBroadcast(
            vector.SessionIndex,
            DecodeFixed(vector.SessionBlob20Hex, 20, vector)),
        "item-buy-reject" => ItemFamilyProtocol.BuildBuyReject(),
        "item-buy-receipt" => ItemFamilyProtocol.BuildBuyReceipt(
            vector.Slot,
            DecodeFixed(vector.Appearance15Hex, 15, vector)),
        "item-sell-result" => ItemFamilyProtocol.BuildSellResult(vector.Accepted, vector.SellMoneyLowDword),
        "item-repair-result" => ItemFamilyProtocol.BuildRepairResult(0),
        "item-get-gold-bag" => ItemFamilyProtocol.BuildGetReplyGoldBag(
            vector.GoldEchoFrame3, vector.GoldEchoFrame4, vector.GoldMoneyLowDword),
        "item-slot-decode" => DecodeItemSlot(vector.Record25Hex ?? throw Missing(vector, "record25Hex")),
        "item-record-encode" => EncodeItemSlot(vector.Record25Hex ?? throw Missing(vector, "record25Hex")),
        "item-appearance-encode" => EncodeItemAppearance(vector.Record25Hex ?? throw Missing(vector, "record25Hex")),
        _ => throw new InvalidOperationException($"unknown vector kind: {vector.Kind}"),
    };

    /// <summary>
    /// 回放「25B 记录 → 解码进 312B 槽 → 再编码回 25B 记录」的**往返**
    /// （原版 <c>sub_1403933B0</c> → <c>FUN_140379720</c>）。
    /// 用来把「编解码对称性」钉成可执行事实。
    /// ★ 2026-10-30：闸门里的编码器是 25B **DB 记录**写者 <c>0x140379720</c>，
    /// 不是 15B 客户端外观 <c>sub_140392DA0</c>（旧注释混为一谈，见 InventoryLedger）。
    /// </summary>
    private static byte[] EncodeItemSlot(string recordHex)
    {
        byte[] record = ParseHex(recordHex);
        ItemSlot slot = ItemSlot.CreateCleared();
        ItemRecordDecoder.DecodeInto(slot, record);
        return ItemRecordEncoder.Encode(slot);
    }

    // The golden source sub_140392DA0 writes exactly 15 client appearance bytes.
    // Keep this separate from the DB25 serializer, which also preserves serial and DB metadata.
    private static byte[] EncodeItemAppearance(string recordHex)
    {
        ItemSlot slot = ItemSlot.CreateCleared();
        ItemRecordDecoder.DecodeInto(slot, ParseHex(recordHex));
        return slot.EncodeAppearance15();
    }

    /// <summary>回放「25B 物品记录 → 312B 背包槽」展开器（原版 <c>sub_1403933B0</c>）。</summary>
    private static byte[] DecodeItemSlot(string recordHex)
    {
        byte[] record = ParseHex(recordHex);
        ItemSlot slot = ItemSlot.CreateCleared();
        ItemRecordDecoder.DecodeInto(slot, record);
        return slot.Raw.ToArray();
    }

    /// <summary>
    /// 逐字节比对，跳过 <paramref name="unasserted"/> 里的偏移。
    /// <paramref name="lengthMismatch"/> 非 0 表示长度不同（长度永远要断言）。
    /// </summary>
    private static bool EqualExceptUnasserted(
        ReadOnlySpan<byte> actual, ReadOnlySpan<byte> expected, List<int> unasserted, out int lengthMismatch)
    {
        lengthMismatch = actual.Length - expected.Length;
        if (lengthMismatch != 0)
        {
            return false;
        }

        for (int i = 0; i < expected.Length; i++)
        {
            if (unasserted.Contains(i))
            {
                continue;
            }

            if (actual[i] != expected[i])
            {
                return false;
            }
        }

        return true;
    }

    private static InvalidOperationException Missing(Vector vector, string field) =>
        new($"vector {vector.Id} 缺少 {field} 输入");

    /// <summary>把可选十六进制输入解成<b>定长</b>字节；null/空 = 返回空 span（由构造器走缺省形态）。</summary>
    private static ReadOnlySpan<byte> DecodeFixed(string? hex, int expectedLength, Vector vector)
    {
        if (string.IsNullOrEmpty(hex))
        {
            return ReadOnlySpan<byte>.Empty;
        }

        byte[] bytes = ParseHex(hex);
        if (bytes.Length != expectedLength)
        {
            throw new InvalidOperationException(
                $"vector {vector.Id} 的十六进制输入应为 {expectedLength}B，实得 {bytes.Length}B");
        }

        return bytes;
    }

    /// <summary>
    /// 角色列表回放：live 向量把部署配置当<b>语义输入</b>（CharacterCreationLimit.xml 的
    /// <c>Enable</c>/<c>MaxCharacterCreateLimit</c>）—— 注入临时表实例再回放，跑完还原。
    /// </summary>
    private static byte[] ReplayCharacterList(Vector vector)
    {
        bool? enable = vector.CreationLimitEnable;
        byte? max = vector.CreationLimitMax;
        if (enable is not null || max is not null)
        {
            var previous = CharacterCreationLimitTable.Shared;
            CharacterCreationLimitTable.Install(
                new CharacterCreationLimitTable(enable ?? false, max ?? 0));
            try
            {
                return CharacterListProtocol.BuildListReply(DgReplyFor(vector));
            }
            finally
            {
                CharacterCreationLimitTable.Install(previous);
            }
        }

        return CharacterListProtocol.BuildListReply(DgReplyFor(vector));
    }

    private static byte[] DgReplyFor(Vector vector)
    {
        if (vector.Record is not null)
        {
            return BuildCharacterListReply(vector.Record);
        }

        return ParseHex(vector.DgReplyHex ?? throw Missing(vector, "record/dgReplyHex"));
    }

    /// <summary>
    /// 按 **DS 侧 9152B 选角回包**布局装配（只放 GS 侧实际读的字段，其余 0）。
    ///
    /// <code>
    /// [46..49]  cLevel+MasterLevel  → CG 帧 [52..55]（原样 4B 搬运）
    /// [52]      可用加点数 (i32)
    /// [64..83]  五维 (i32 ×5)
    /// [84..115] 派生八项 (i32 ×8)
    /// [6356]    CtlCode            → CG 帧 [14]
    /// </code>
    /// </summary>
    public static byte[] BuildSelectReply(SelectInput input)
    {
        const int replyLength = 9152;
        var reply = new byte[replyLength];

        if (input.Stats.Count != CharacterAttributes.StatCount)
        {
            throw new InvalidOperationException(
                $"select.stats 需要 {CharacterAttributes.StatCount} 项，实得 {input.Stats.Count}");
        }

        if (input.Derived.Count != 8)
        {
            throw new InvalidOperationException($"select.derived 需要 8 项，实得 {input.Derived.Count}");
        }

        BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(46, 4), input.LevelWord);
        BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(52, 4), input.LevelUpPoints);
        for (int i = 0; i < CharacterAttributes.StatCount; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(64 + i * 4, 4), input.Stats[i]);
        }

        for (int i = 0; i < 8; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(84 + i * 4, 4), input.Derived[i]);
        }

        reply[6356] = input.CtlCode;
        return reply;
    }

    /// <summary>把向量里的属性输入装成 <see cref="CharacterAttributes"/>。</summary>
    public static CharacterAttributes ToAttributes(AttributesInput input)
    {
        var attrs = new CharacterAttributes
        {
            LevelUpPoints = input.LevelUpPoints,
            LevelProgression = input.LevelProgression,
            FormIndex = input.FormIndex,
            SessInt168 = input.SessInt168,
            SessInt16C = input.SessInt16C,
            SessFloat100 = input.SessFloat100,
            SessFloat10C = input.SessFloat10C,
            SessInt144 = input.SessInt144,
            SessInt148 = input.SessInt148,
            SessInt174 = input.SessInt174,
            SessInt178 = input.SessInt178,
        };

        Fill(input.Base, attrs.Base, "attributes.base");
        Fill(input.Bonus, attrs.Bonus, "attributes.bonus");
        // ★ 2026-11-03：`Derived` 已改为 f32 容器（原版 +0xFC 等就是 f32），金标列仍是整数列
        //   （来源 = DS 侧 i32 截断值）⇒ 装配时逐项转 float，语义与改前一致。
        FillFloat(input.Derived, attrs.Derived, "attributes.derived");
        return attrs;

        static void Fill(List<int> source, int[] target, string name)
        {
            if (source.Count == 0)
            {
                return;
            }

            if (source.Count != target.Length)
            {
                throw new InvalidOperationException($"{name} 需要 {target.Length} 项，实得 {source.Count}");
            }

            source.CopyTo(target);
        }

        static void FillFloat(List<int> source, float[] target, string name)
        {
            if (source.Count == 0)
            {
                return;
            }

            if (source.Count != target.Length)
            {
                throw new InvalidOperationException($"{name} 需要 {target.Length} 项，实得 {source.Count}");
            }

            for (int i = 0; i < target.Length; i++)
            {
                target[i] = source[i];
            }
        }
    }

    /// <summary>
    /// 按 **DS 侧 96B 布局**（<c>sub_14001F380</c> 还原）装配角色列表回包。
    ///
    /// <code>
    /// 48B 头: [32]=MoveCnt [34..35]=ExtClass(i16) [36]=ExtWarehouse
    ///          [40..43]=CreateCount(i32) [44]=记录数
    ///          [10..11]=会话 [12..22]=账号 [24..31]=句柄（回显）
    /// 96B 记录: [0]槽位 [1..11]名 [12..13]cLevel+MasterLevel [14]Class [15]CtlCode
    ///           [16..75]装备12槽×5B [76]G_Status [77..87]名副本
    ///           [90]PkLevel [92..93]coreItemIndex(i16,-1) [94]coreItemLevel
    /// </code>
    /// </summary>
    public static byte[] BuildCharacterListReply(RecordInput input)
    {
        const int header = CharacterListProtocol.DgReplyHeaderLength;
        const int record = CharacterListProtocol.DgRecordLength;
        var reply = new byte[header + record];

        reply[0] = GameProtocol.DevsMarker;
        BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(1, 4), reply.Length);
        reply[5] = 0xF9;
        reply[6] = CharacterListProtocol.DgSubList;
        reply[8] = CharacterListProtocol.DgHeadList;
        BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(CharacterListProtocol.DgOffsetSession, 2), input.Session);
        GameProtocol.WriteFixedString(reply.AsSpan(CharacterListProtocol.DgOffsetAccount, 11), input.Account);
        BinaryPrimitives.WriteInt64LittleEndian(reply.AsSpan(CharacterListProtocol.DgOffsetHandle, 8), input.Handle);

        reply[CharacterListProtocol.DgOffsetMoveCount] = input.MoveCnt;
        BinaryPrimitives.WriteInt16LittleEndian(
            reply.AsSpan(CharacterListProtocol.DgOffsetExtClass, 2), input.ExtClass);
        reply[CharacterListProtocol.DgOffsetExtWarehouse] = input.ExtWarehouse;
        BinaryPrimitives.WriteInt32LittleEndian(
            reply.AsSpan(CharacterListProtocol.DgOffsetCreateCount, 4), input.CreateCount);
        reply[CharacterListProtocol.DgOffsetCharacterCount] = 1;

        reply[header] = input.Slot;
        GameProtocol.WriteFixedString(reply.AsSpan(header + 1, 11), input.Name);
        BinaryPrimitives.WriteInt16LittleEndian(reply.AsSpan(header + 12, 2), input.Level);
        reply[header + 14] = input.Class;
        reply[header + 15] = input.CtlCode;

        // 装备 12 槽（60B @ [16..75]）—— 给了 Hex 就用，否则全 0
        if (!string.IsNullOrWhiteSpace(input.EquipmentHex))
        {
            byte[] equipment = ParseHex(input.EquipmentHex);
            const int slots = EquipmentAppearance.SlotCount * EquipmentAppearance.SlotStride;
            if (equipment.Length != slots)
            {
                throw new InvalidOperationException(
                    $"equipmentHex must be {slots} bytes ([16..75]), got {equipment.Length}");
            }

            equipment.CopyTo(reply.AsSpan(header + EquipmentAppearance.SlotsOffset, slots));
        }

        reply[header + 76] = input.GStatus;
        GameProtocol.WriteFixedString(reply.AsSpan(header + 77, 11), input.Name);
        BinaryPrimitives.WriteInt16LittleEndian(reply.AsSpan(header + 92, 2), -1);  // coreItemIndex
        reply[header + 94] = input.CoreItemLevel;
        reply[header + 90] = input.PkLevel;
        return reply;
    }

    /// <summary>解析十六进制（容忍空格/换行/连字符）。</summary>
    public static byte[] ParseHex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return [];
        }

        var cleaned = new StringBuilder(hex.Length);
        foreach (char c in hex)
        {
            if (Uri.IsHexDigit(c))
            {
                cleaned.Append(c);
            }
            else if (!char.IsWhiteSpace(c) && c is not ('-' or ':' or ','))
            {
                throw new FormatException($"hex 里出现非法字符 '{c}'");
            }
        }

        if (cleaned.Length % 2 != 0)
        {
            throw new FormatException("hex 长度必须是偶数");
        }

        var bytes = new byte[cleaned.Length / 2];
        for (int i = 0; i < bytes.Length; i++)
        {
            bytes[i] = Convert.ToByte(cleaned.ToString(i * 2, 2), 16);
        }

        return bytes;
    }

    /// <summary>逐字节打印差异（按 16B 一行，标出首个不符位置）。</summary>
    private static void WriteHexDiff(TextWriter output, ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual)
    {
        int firstDiff = -1;
        int max = Math.Max(expected.Length, actual.Length);
        for (int i = 0; i < max; i++)
        {
            byte e = i < expected.Length ? expected[i] : (byte)0x00;
            byte a = i < actual.Length ? actual[i] : (byte)0x00;
            bool existsE = i < expected.Length;
            bool existsA = i < actual.Length;
            if (existsE != existsA || e != a)
            {
                firstDiff = i;
                break;
            }
        }

        output.WriteLine($"       首个差异 @ 记录外偏移 {firstDiff}（40B 记录内偏移 {firstDiff - CharacterListProtocol.CgReplyHeaderLength}）");
        output.WriteLine($"       期望: {ToHex(expected)}");
        output.WriteLine($"       实际: {ToHex(actual)}");
    }

    /// <summary>格式化十六进制（大写、无分隔）。</summary>
    public static string ToHex(ReadOnlySpan<byte> bytes) => Convert.ToHexString(bytes);

    /// <summary><c>--golden-test [file]</c> 的入口；返回进程退出码。</summary>
    public static int RunCommand(string? explicitPath, TextWriter output)
    {
        string? path = ResolvePath(explicitPath);
        if (path is null)
        {
            output.WriteLine("GOLDEN-TEST FAILED: 找不到向量文件（用 --golden-file <path> 指定，"
                + "或在 S21-GameServer/tests/golden/frames.json 放置）");
            return 1;
        }

        Document document;
        try
        {
            document = Load(path);
        }
        catch (Exception exception)
        {
            output.WriteLine($"GOLDEN-TEST FAILED: 向量文件解析失败 —— {exception.Message}");
            return 1;
        }

        output.WriteLine($"金标向量：{path}");
        output.WriteLine($"  共 {document.Vectors.Count} 条");
        Result result = Run(document, output);

        string tiers = string.Join(" · ", result.ByTier.OrderBy(p => p.Key).Select(p => $"{p.Key}={p.Value}"));
        output.WriteLine();

        if (result.KnownDivergent > 0)
        {
            output.WriteLine($"  ℹ 其中 {result.KnownDivergent} 条是**已知偏差**（期望值=原版真实行为，"
                + "重写版尚未对齐；已登记为修复靶子，不计失败）。");
        }

        if (result.Fixed > 0)
        {
            output.WriteLine($"  ★ 有 {result.Fixed} 条已知偏差**已被修好** —— 请把它们的 "
                + "knownDivergence 去掉、升级为普通向量。");
        }

        if (result.UnassertedBytes > 0)
        {
            output.WriteLine($"  ℹ 另有 {result.UnassertedBytes} 字节**未断言**（unassertedOffsets）—— "
                + "这些字节的原版取值由未建模的运行时表决定，反汇编推不出确定值。"
                + "**未断言 ≠ 通过**，只是不主张；缺口清单见对应底稿。");
        }

        if (result.Failed > 0)
        {
            output.WriteLine($"GOLDEN-TEST FAILED ({result.Passed}/{result.Total} 通过, "
                + $"{result.KnownDivergent} 已知偏差)  证据等级：{tiers}");
            return 1;
        }

        output.WriteLine($"GOLDEN-TEST PASSED ({result.Passed}/{result.Total} 通过, "
            + $"{result.KnownDivergent} 已知偏差)  证据等级：{tiers}");
        if (!result.ByTier.ContainsKey(GoldenTier.LiveOriginal))
        {
            output.WriteLine("  ⚠ 本批**没有 live-original 向量** —— 这些用例只能证明「与反汇编誊写一致」，");
            output.WriteLine("    不能替代真客户端的字节级 A/B。详见 FrameGolden 类注释。");
        }

        return 0;
    }

    /// <summary>定位向量文件：显式路径 &gt; 输出目录 &gt; 从工作目录逐级向上找。</summary>
    private static string? ResolvePath(string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            return File.Exists(explicitPath) ? explicitPath : null;
        }

        string bundled = Path.Combine(AppContext.BaseDirectory, "tests", "golden", "frames.json");
        if (File.Exists(bundled))
        {
            return bundled;
        }

        var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
        for (int depth = 0; depth < 6 && directory is not null; depth++, directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "tests", "golden", "frames.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            candidate = Path.Combine(directory.FullName, "S21-GameServer", "tests", "golden", "frames.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
