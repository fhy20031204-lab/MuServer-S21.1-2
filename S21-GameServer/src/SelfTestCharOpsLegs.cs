using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// ★ 2026-11-05 <c>F3 16</c>（改名）/ <c>F3 30</c>（选项存档）两条新接腿的字节账。
///
/// <para>判据一律「把实现改回旧口径就一定变红」，不写「非空/不抛」这类弱断言：</para>
/// <list type="number">
/// <item><b>名字槽宽是 10B 而不是 11B</b> —— 旧文档（含手册 §11.6 的「56B 双名」）把它当 11B；
/// 一手 <c>sub_14041EA60</c> 是 <c>*(QWORD*)(pkt+4)</c>（8B）+ <c>*(WORD*)(pkt+12)</c>（2B），
/// 第 11 格由 <c>HIBYTE(v8)=0</c> 显式置 NUL。把宽度写成 11 时，下面 ② 的第 11 格会变成 <c>'K'</c>。</item>
/// <item><b>QWERLevel 在线上是大端</b> —— 原生 <c>htonl(pkt[30])</c>；DS 侧
/// （<c>sub_140023F30</c>）又把 <c>*(DWORD*)(req+60)</c> 原样绑进 SQL。④ 钉住的是「线上字节 == 反序」，
/// 谁把它改成小端，这一条就红。</item>
/// <item><b>改名回帧只有 25B、名字位是 10B</b> —— 原生 <c>case 0xB</c> 的立即数 <c>0x37A019C1</c>
/// 展开即 <c>C1 19 A0 37</c>；长度字节 0x19=25 自己就是证据。</item>
/// </list>
/// </summary>
internal static class SelfTestCharOpsLegs
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool ok, string message)
        {
            checks++;
            if (!ok) throw new InvalidOperationException("charops-legs: " + message);
        }

        RenameRequestIsByteExact(Check);
        RenameNameSlotsAreTenBytes(Check);
        RenameReplyIsTwentyFiveBytes(Check);
        OptionSaveRequestIsByteExact(Check);
        OptionSaveSurvivesTruncatedClientFrame(Check);
        BattleCoreNoticeAndEffectStateFrames(Check);
        MainSkillSelectionFrameAndKnowledge(Check);
        return checks;
    }

    // ── ⑤ F3 E3（2026-11-05 G-52 续刀二）──────────────────────────
    /// <summary>
    /// 主技能选择的字节账 + 已学门的两条反证：
    /// <list type="number">
    /// <item>回帧 12B，两个 i32 必须小端；physi/magic 是「EnhancedSkillSpeed + 各基速」的和
    /// （原生 <c>[rbx+39Ch]/[rbx+3A0h] + edx</c>）。</item>
    /// <item>已学门的规范化：技能 58→40、395→392；<b>58 不得误命中 41</b>（证明查询用规范化号），
    /// 且 40 在表时 58 必须命中。</item>
    /// <item>3000（0xBB8）越上界 ⇒ 未学。</item>
    /// </list>
    /// </summary>
    private static void MainSkillSelectionFrameAndKnowledge(Action<bool, string> Check)
    {
        Check(CharacterOpsProtocol.CgSubMainSkillSelect == 0xE3
                && CharacterOpsProtocol.MainSkillEnhanceSelector == 1008,
            "F3 E3 子码 0xE3、强化选择子 1008（反汇编 mov r8d,3F0h）必须钉死");

        byte[] frame = CharacterOpsProtocol.BuildMainSkillSelectedReply(0x01020304, -2);
        Check(frame.Length == 12
                && frame[0] == 0xC1 && frame[1] == 0x0C && frame[2] == 0x55 && frame[3] == 0x94,
            $"F3 E3 回帧必须 12B C1 0C 55 94（实得 {Convert.ToHexString(frame)}）");
        Check(frame.AsSpan(4, 4).SequenceEqual(new byte[] { 0x04, 0x03, 0x02, 0x01 })
                && frame.AsSpan(8, 4).SequenceEqual(new byte[] { 0xFE, 0xFF, 0xFF, 0xFF }),
            $"F3 E3 两格必须小端 i32（实得 {Convert.ToHexString(frame.AsSpan(4, 8))}）");

        var attrs = new CharacterAttributes { Class = 1, Level = 380, ChangeUp = 0 };
        static int RecordField(int skill, int offset) => offset == 348 ? 1 : 0; // Class=1 的职业列
        var skills = new ObjectSkillList();
        Check(skills.TryAdd(41, 1, attrs, RecordField)
                && skills.FindSlotIndex(GameObjectMasterSkillTable.NormalizeSkillIndex(41)) >= 0,
            "技能 41（DK 的 Twisting Slash）必须能进 82 槽并查得到");
        Check(skills.FindSlotIndex(GameObjectMasterSkillTable.NormalizeSkillIndex(58)) < 0,
            "58→40 的规范化不得误命中 41");
        var skills40 = new ObjectSkillList();
        Check(skills40.TryAdd(40, 1, attrs, RecordField)
                && skills40.FindSlotIndex(GameObjectMasterSkillTable.NormalizeSkillIndex(58)) >= 0,
            "表里有 40 时，请求 58 必须按 58→40 命中");
        Check(skills.FindSlotIndex(GameObjectMasterSkillTable.NormalizeSkillIndex(3000)) < 0,
            "3000（0xBB8）越界 ⇒ 未学");
    }

    // ── ④ F3 26 / F3 60（2026-11-05 G-52 续刀）────────────────────
    /// <summary>
    /// 两条自足回帧的字节账 + 两条承重反证：
    /// <list type="number">
    /// <item>F3 26 的载荷必须 <b>小端</b> 且来自 <c>BattleCoreNotice</c> 配置键 —— 写 0x01020304 时
    /// 线上必须是 <c>04 03 02 01</c>；把写端点序改成大端或写死 0 就红。</item>
    /// <item>F3 60 的 bool 必须是「未挂载 ⇒ 1」，而不是「未挂载 ⇒ 0」—— 原生读反查表哨兵
    /// （pos=0xFF ≥ 0x38）走的是 <c>v5 = 1</c> 那一支；把哨兵当 0 是这类查询最常见的抄错方向。</item>
    /// </list>
    /// </summary>
    private static void BattleCoreNoticeAndEffectStateFrames(Action<bool, string> Check)
    {
        Check(CharacterOpsProtocol.CgSubBattleCoreNotice == 0x26
                && CharacterOpsProtocol.CgSubEffectRemovalState == 0x60
                && CharacterOpsProtocol.EffectRemovalProbeIndex == 292,
            "子码/探针常量必须钉死 0x26 / 0x60 / 292（292 = 876/3，反查表 3B/项）");

        byte[] notice = CharacterOpsProtocol.BuildBattleCoreNoticeReply(0x01020304);
        Check(notice.Length == 8
                && notice[0] == 0xC1 && notice[1] == 0x08 && notice[2] == 0xA0 && notice[3] == 0x40,
            $"F3 26 回帧必须 8B C1 08 A0 40（实得 {Convert.ToHexString(notice)}）");
        Check(notice.AsSpan(4, 4).SequenceEqual(new byte[] { 0x04, 0x03, 0x02, 0x01 }),
            $"F3 26 载荷必须小端（原生 i32 直写；实得 {Convert.ToHexString(notice.AsSpan(4, 4))}）");

        byte[] pending = CharacterOpsProtocol.BuildEffectRemovalStateReply(true);
        byte[] active = CharacterOpsProtocol.BuildEffectRemovalStateReply(false);
        Check(pending.Length == 5 && active.Length == 5
                && pending[0] == 0xC1 && pending[1] == 0x05 && pending[2] == 0xA0 && pending[3] == 0x51
                && active.AsSpan(0, 4).SequenceEqual(pending.AsSpan(0, 4)),
            $"F3 60 回帧必须 5B C1 05 A0 51（实得 {Convert.ToHexString(pending)}）");
        Check(pending[4] == 1 && active[4] == 0, "F3 60 bool 位必须是 1/0，不能写 0xFF");

        var effects = new EffectInstances();
        Check(effects.IsEffectRemovalPending(292),
            "未挂载 effect 292 ⇒ 反查表哨兵 ⇒ F3 60 必须回 1（不是 0）");
        Check(effects.TryAllocate(291, 283, 1, 1, 0, 0, ReadOnlySpan<ushort>.Empty),
            "effect 291 夹具分配必须成功");
        Check(effects.IsEffectRemovalPending(292),
            "挂的是 291 ⇒ 292 仍是哨兵 ⇒ 必须回 1（证明读的是 292 而不是相邻项）");
        Check(effects.TryAllocate(292, 284, 1, 1, 0, 0, ReadOnlySpan<ushort>.Empty)
                && !effects.IsEffectRemovalPending(292),
            "挂载 effect 292 ⇒ +35 未置 ⇒ F3 60 必须回 0");
        Check(effects.Remove(292) && effects.IsEffectRemovalPending(292),
            "摘除 effect 292 ⇒ 反查表清空 ⇒ F3 60 回到 1");

        string ini = Path.GetTempFileName();
        try
        {
            File.WriteAllText(ini,
                "[GameServerInfo]\nBattleCoreNotice = 16909060\n");
            Check(GameServerConfig.Load(ini).BattleCoreNotice == 0x01020304,
                "Common.dat 键 BattleCoreNotice 必须真被装载（16909060 = 0x01020304）");
        }
        finally
        {
            File.Delete(ini);
        }
    }

    // ── ① F3 16 → DG 0B/00 56B ─────────────────────────────────────
    private static void RenameRequestIsByteExact(Action<bool, string> Check)
    {
        byte[] frame = CharacterOpsProtocol.BuildRenameRequest(7, "acct", 1, "Hero", "HeroX");
        Check(frame.Length == 56 && CharacterOpsProtocol.DgRenameRequestLength == 56,
            $"改名请求必须是 56B（实得 {frame.Length}）");
        Check(frame[0] == GameProtocol.DevsMarker
                && BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(1, 4)) == 56
                && frame[5] == GameProtocol.DevsConstant
                && frame[6] == 0x00 && frame[8] == 0x0B,
            $"DEVS 头必须 38/56/F9/sub0/head0B（实得 {Convert.ToHexString(frame[..10])}）");
        Check(BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(10, 2)) == 7,
            "会话号在 [10..11]");
        Check(GameProtocol.ReadFixedString(frame.AsSpan(12, 11)) == "acct",
            "账号在 [12..22]（原生 obj+131，G-43 订正后的身份）");
        Check(frame[23] == 0,
            "账号槽后的 [23] 原生未写（栈残留）⇒ 本仓固定 0；改动它等于伪造未初始化字节");
        Check(BinaryPrimitives.ReadInt64LittleEndian(frame.AsSpan(24, 8)) == 1,
            "句柄在 [24..31]（原生 obj+8）");
        Check(GameProtocol.ReadFixedString(frame.AsSpan(32, 10)) == "Hero" && frame[42] == 0,
            "旧名 10B 在 [32..41] 且 [42] 必须是 NUL");
        Check(GameProtocol.ReadFixedString(frame.AsSpan(43, 10)) == "HeroX" && frame[53] == 0,
            "新名 10B 在 [43..52] 且 [53] 必须是 NUL");
        Check(frame[54] == 0 && frame[55] == 0, "尾部两字节留给 DS 结果码/对齐，请求侧必须为 0");
    }

    // ── ② 10B 闸门（反证旧 11B 读法）──────────────────────────────
    private static void RenameNameSlotsAreTenBytes(Action<bool, string> Check)
    {
        byte[] frame = CharacterOpsProtocol.BuildRenameRequest(1, "a", 1, "ABCDEFGHIJK", "ZYXWVUTSRQP");
        Check(GameProtocol.ReadFixedString(frame.AsSpan(32, 10)) == "ABCDEFGHIJ" && frame[42] == 0,
            $"11 字符旧名必须被截到 10 且第 11 格为 NUL（实得 {Convert.ToHexString(frame.AsSpan(32, 11))}）");
        Check(GameProtocol.ReadFixedString(frame.AsSpan(43, 10)) == "ZYXWVUTSRQ" && frame[53] == 0,
            $"11 字符新名同理（实得 {Convert.ToHexString(frame.AsSpan(43, 11))}）");
    }

    // ── ③ DG 0B 回包 → 25B CG 帧 ──────────────────────────────────
    private static void RenameReplyIsTwentyFiveBytes(Action<bool, string> Check)
    {
        var dg = new byte[56];
        dg[0] = GameProtocol.DevsMarker;
        BinaryPrimitives.WriteInt32LittleEndian(dg.AsSpan(1, 4), 56);
        dg[5] = GameProtocol.DevsConstant;
        dg[8] = CharacterOpsProtocol.DgHeadRename;
        BinaryPrimitives.WriteUInt16LittleEndian(dg.AsSpan(10, 2), 7);
        GameProtocol.WriteFixedString(dg.AsSpan(12, 11), "acct");
        BinaryPrimitives.WriteInt64LittleEndian(dg.AsSpan(24, 8), 1);
        GameProtocol.WriteFixedString(dg.AsSpan(32, 10), "Hero");
        GameProtocol.WriteFixedString(dg.AsSpan(43, 10), "HeroX");
        dg[54] = 1;

        byte[] cg = CharacterOpsProtocol.BuildRenameReply(dg);
        Check(cg.Length == 25, $"改名回帧必须 25B（实得 {cg.Length}）");
        Check(cg[0] == 0xC1 && cg[1] == 0x19 && cg[2] == 0xA0 && cg[3] == 0x37,
            $"帧头必须 C1 19 A0 37（原生立即数 0x37A019C1 ⇒ 实得 {Convert.ToHexString(cg[..4])}）");
        Check(GameProtocol.ReadFixedString(cg.AsSpan(4, 10)) == "Hero",
            "旧名 10B 在 [4..13]（原生 *(QWORD*)(rsp+4) + *(WORD*)(rsp+12)）");
        Check(GameProtocol.ReadFixedString(cg.AsSpan(14, 10)) == "HeroX",
            "新名 10B 在 [14..23]");
        Check(cg[24] == 1, "结果码在 [24]（DG 回包 [54] 透传）");

        // 截断回包：原生会读越界；本仓必须按「能读到的段落才拷」而不是抛/越界。
        // 45B 恰好覆盖旧名（需 [32..41]）但不覆盖新名（需 [43..52]）与结果码（需 [54]）。
        byte[] shortCg = CharacterOpsProtocol.BuildRenameReply(dg.AsSpan(0, 45));
        Check(shortCg.Length == 25 && shortCg[24] == 0
                && GameProtocol.ReadFixedString(shortCg.AsSpan(4, 10)) == "Hero"
                && GameProtocol.ReadFixedString(shortCg.AsSpan(14, 10)).Length == 0,
            "45B 截断回包：旧名可读、新名与结果码按 0 落，且不越界");
    }

    // ── ④ F3 30 → DG 33/00 80B ────────────────────────────────────
    private static void OptionSaveRequestIsByteExact(Action<bool, string> Check)
    {
        var client = new byte[34];
        client[0] = 0xC1; client[1] = 34; client[2] = 0xF3; client[3] = 0x30;
        for (int i = 0; i < 20; i++) client[4 + i] = (byte)(0xA0 + i);     // SkillKey
        client[24] = 1; client[25] = 2; client[26] = 3; client[27] = 4;   // GameOption/Q/W/E
        client[28] = 5; client[29] = 6;                                   // ChatWindow/R
        BinaryPrimitives.WriteUInt32LittleEndian(client.AsSpan(30, 4), 0x11223344);

        byte[] frame = CharacterOpsProtocol.BuildOptionSaveRequest(9, "acct", "Hero", client, changeSkin: 5, characterIndex: 4242);
        Check(frame.Length == 80 && CharacterOpsProtocol.DgOptionSaveRequestLength == 80,
            $"选项存档请求必须 80B（实得 {frame.Length}）");
        Check(frame[0] == GameProtocol.DevsMarker
                && BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(1, 4)) == 80
                && frame[5] == GameProtocol.DevsConstant && frame[6] == 0x00 && frame[8] == 0x33,
            $"DEVS 头必须 38/80/F9/sub0/head33（实得 {Convert.ToHexString(frame[..10])}）");
        Check(BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(10, 2)) == 9, "会话号在 [10..11]");
        Check(GameProtocol.ReadFixedString(frame.AsSpan(12, 11)) == "acct", "账号仍在 [12..22]");
        Check(GameProtocol.ReadFixedString(frame.AsSpan(23, 11)) == "Hero",
            "角色名在 [23..33]（原生 obj+142；DS 侧 COptionDataSaveHandler 读同一格）");
        Check(frame.AsSpan(34, 20).SequenceEqual(client.AsSpan(4, 20)), "SkillKey 20B = 客户端 [4..23]");
        Check(frame[54] == 1 && frame[55] == 2 && frame[56] == 3 && frame[57] == 4 && frame[58] == 5 && frame[59] == 6,
            $"六字节选项必须落在 [54..59]（实得 {Convert.ToHexString(frame.AsSpan(54, 6))}）");
        Check(frame[60] == 0x11 && frame[61] == 0x22 && frame[62] == 0x33 && frame[63] == 0x44,
            $"QWERLevel 必须大端落 [60..63]（原生 htonl ⇒ 期望 11223344，实得 {Convert.ToHexString(frame.AsSpan(60, 4))}）");
        Check(frame[64] == 5, "ChangeSkin 在 [64]（原生 obj+2332 低字节）");
        Check(frame[65] == 0 && frame[66] == 0 && frame[67] == 0 && frame[68] == 0 && frame[69] == 0 && frame[70] == 0 && frame[71] == 0,
            "原生 [65..71] 取自栈 ⇒ 本仓固定 0");
        Check(BinaryPrimitives.ReadInt64LittleEndian(frame.AsSpan(72, 8)) == 4242,
            "CharacterIndex 在 [72..79]（原生 obj+16 = 选角回包 [9144..9151]）");
    }

    // ── ⑤ 截断客户端帧 ────────────────────────────────────────────
    private static void OptionSaveSurvivesTruncatedClientFrame(Action<bool, string> Check)
    {
        byte[] frame = CharacterOpsProtocol.BuildOptionSaveRequest(9, "a", "H", new byte[8], 0, 1);
        Check(frame.Length == 80 && frame[34] == 0 && frame[59] == 0
                && BinaryPrimitives.ReadUInt32BigEndian(frame.AsSpan(60, 4)) == 0,
            "8B 客户端帧：三段载荷全按 0 补，不抛不越界（原生直读栈缓冲）");
    }
}
