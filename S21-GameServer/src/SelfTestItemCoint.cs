using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>R168 台架：S21 ItemCoint 链路（<c>sub_140313D10</c> 请求侧 + <c>sub_140313F60</c> 回帧侧）。</summary>
internal static class SelfTestItemCoint
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        {
            checks++;
            if (!value) { throw new InvalidOperationException("item-coint: " + message); }
        }

        // ---- ① 回帧识别：marker 0x38 / sub[6]=0x04 / head[8]=0x0F ----
        var frame = new byte[ItemCointFlow.ReplyMinLength];
        frame[0] = GameProtocol.DevsMarker;
        frame[6] = ItemCointFlow.SubMakeCointReply;
        frame[8] = ItemCointFlow.DgHead;
        Check(ItemCointFlow.IsCointReply(frame), "coint reply recognised (0x38 / sub 0x04 / head 0x0F)");
        Check(!ItemCointFlow.IsCointReply(frame.AsSpan(0, 8)), "short frame rejected");
        byte[] wrongSub = (byte[])frame.Clone();
        wrongSub[6] = 0x00;                        // 洗点 sub —— 不得被本链路吞掉
        Check(!ItemCointFlow.IsCointReply(wrongSub), "sub 0x00 (command-reset) is not the coint chain");
        byte[] wrongHead = (byte[])frame.Clone();
        wrongHead[8] = 0x10;
        Check(!ItemCointFlow.IsCointReply(wrongHead), "head 0x10 is not the coint chain");
        byte[] wrongMarker = (byte[])frame.Clone();
        wrongMarker[0] = 0xC1;
        Check(!ItemCointFlow.IsCointReply(wrongMarker), "CG marker C1 is not a DEVS frame");

        // ---- ② 回帧字段：+0x0A session / +0x0C account / +0x18 handle / +0x20 result / +0x24 amount ----
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(ItemCointFlow.ReplyOffsetSession, 2), 23001);
        GameProtocol.WriteFixedString(frame.AsSpan(ItemCointFlow.ReplyOffsetAccount, 11), "testacct");
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(ItemCointFlow.ReplyOffsetHandle, 8), 0x1122334455L);
        frame[ItemCointFlow.ReplyOffsetResult] = 0;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(ItemCointFlow.ReplyOffsetAmount, 4), 12345);
        Check(ItemCointFlow.TryParseReply(frame, out ItemCointFlow.Reply parsed)
            && parsed.Session == 23001 && parsed.Account == "testacct"
            && parsed.Handle == 0x1122334455L && parsed.ResultCode == 0 && parsed.Amount == 12345,
            "coint reply fields decode at the native offsets");

        // ---- ③ 结果码三分支 + 静默 ----
        Check(ItemCointFlow.ClassifyReply(0) == ItemCointFlow.ReplyOutcome.Created
            && ItemCointFlow.ClassifyReply(1) == ItemCointFlow.ReplyOutcome.InternalError
            && ItemCointFlow.ClassifyReply(2) == ItemCointFlow.ReplyOutcome.InsufficientCoins
            && ItemCointFlow.ClassifyReply(3) == ItemCointFlow.ReplyOutcome.Unknown
            && ItemCointFlow.ClassifyReply(255) == ItemCointFlow.ReplyOutcome.Unknown,
            "coint reply result 0/1/2 mapped, others silent");
        Check(ItemCointFlow.MessageFor(ItemCointFlow.ReplyOutcome.Created) == 734
            && ItemCointFlow.MessageFor(ItemCointFlow.ReplyOutcome.InternalError) == 735
            && ItemCointFlow.MessageFor(ItemCointFlow.ReplyOutcome.InsufficientCoins) == 736
            && ItemCointFlow.MessageFor(ItemCointFlow.ReplyOutcome.Unknown) is null,
            "coint reply outcome → language message 734/735/736/none");

        // ---- ④ 请求侧五道门（顺序不可换）----
        Check(ItemCointFlow.EvaluateMakeRequest(false, true, true, 5, 100, true)
                == ItemCointFlow.MakeRequestVerdict.SilentlyIgnored
            && ItemCointFlow.EvaluateMakeRequest(true, false, true, 5, 100, true)
                == ItemCointFlow.MakeRequestVerdict.SilentlyIgnored,
            "license gate 45 / ItemCointValueEnabledCreate off ⇒ silently ignored (no frame at all)");
        Check(ItemCointFlow.EvaluateMakeRequest(true, true, true, 5, 100, true)
                == ItemCointFlow.MakeRequestVerdict.RejectInTrade,
            "in-trade gate precedes the amount gates ⇒ message 730");
        Check(ItemCointFlow.EvaluateMakeRequest(true, true, false, 0, 100, true)
                == ItemCointFlow.MakeRequestVerdict.RejectBelowMin
            && ItemCointFlow.EvaluateMakeRequest(true, true, false, -3, 100, true)
                == ItemCointFlow.MakeRequestVerdict.RejectBelowMin,
            "amount < 1 ⇒ message 731");
        Check(ItemCointFlow.EvaluateMakeRequest(true, true, false, 101, 100, true)
                == ItemCointFlow.MakeRequestVerdict.RejectAboveMax
            && ItemCointFlow.EvaluateMakeRequest(true, true, false, 100, 100, true)
                == ItemCointFlow.MakeRequestVerdict.Accepted,
            "amount > MaxCoint ⇒ message 732; == MaxCoint passes (native is strict >)");
        Check(ItemCointFlow.EvaluateMakeRequest(true, true, false, 5, 100, false)
                == ItemCointFlow.MakeRequestVerdict.RejectNoInventorySlot,
            "no free inventory slot ⇒ message 733");
        Check(ItemCointFlow.EvaluateMakeRequest(true, true, false, 5, 100, true)
                == ItemCointFlow.MakeRequestVerdict.Accepted,
            "all five gates pass ⇒ accepted (48B DEVS uplink)");
        Check(ItemCointFlow.MessageFor(ItemCointFlow.MakeRequestVerdict.RejectInTrade) == 730
            && ItemCointFlow.MessageFor(ItemCointFlow.MakeRequestVerdict.RejectBelowMin) == 731
            && ItemCointFlow.MessageFor(ItemCointFlow.MakeRequestVerdict.RejectAboveMax) == 732
            && ItemCointFlow.MessageFor(ItemCointFlow.MakeRequestVerdict.RejectNoInventorySlot) == 733
            && ItemCointFlow.MessageFor(ItemCointFlow.MakeRequestVerdict.SilentlyIgnored) is null
            && ItemCointFlow.MessageFor(ItemCointFlow.MakeRequestVerdict.Accepted) is null,
            "request verdict → language message 730/731/732/733/none");

        // ---- ⑤ 交易态门（obj+1164 的位口径）----
        Check(ItemCointFlow.IsInTradeState(0x41u) && ItemCointFlow.IsInTradeState(0x43u)
            && !ItemCointFlow.IsInTradeState(0x40u)      // low 2 bits == 0 ⇒ 不算交易态
            && !ItemCointFlow.IsInTradeState(0x80u)      // 高位不是 0x40 ⇒ 不算
            && !ItemCointFlow.IsInTradeState(0u),
            "IsInTradeState = (v & 3) != 0 && (v & 0xFFC0) == 0x40");

        // ---- ⑥ 48B 上行帧逐字节 ----
        byte[] uplink = ItemCointFlow.BuildMakeRequestFrame(23001, "testacct", 0x1122334455L, "Hero", 777);
        Check(uplink.Length == ItemCointFlow.RequestLength,
            $"uplink frame is 48B (实得 {uplink.Length})");
        Check(uplink[0] == GameProtocol.DevsMarker
            && BinaryPrimitives.ReadInt32LittleEndian(uplink.AsSpan(1, 4)) == 48
            && uplink[6] == ItemCointFlow.SubMakeCointReply && uplink[8] == ItemCointFlow.DgHead,
            "uplink header = 0x38 / len 48 / sub 0x04 / head 0x0F");
        Check(BinaryPrimitives.ReadUInt16LittleEndian(uplink.AsSpan(ItemCointFlow.RequestBodyOffsetSession, 2)) == 23001
            && GameProtocol.ReadFixedString(
                uplink.AsSpan(ItemCointFlow.RequestBodyOffsetAccount, ItemCointFlow.RequestAccountBytes)) == "testacct"
            && BinaryPrimitives.ReadInt64LittleEndian(uplink.AsSpan(ItemCointFlow.RequestBodyOffsetHandle, 8))
                == 0x1122334455L
            && GameProtocol.ReadFixedString(
                uplink.AsSpan(ItemCointFlow.RequestBodyOffsetCharacter, ItemCointFlow.RequestCharacterBytes)) == "Hero"
            && BinaryPrimitives.ReadInt32LittleEndian(uplink.AsSpan(ItemCointFlow.RequestBodyOffsetAmount, 4)) == 777,
            "uplink body = objIdx / 12B account / 8B handle / 11B character / i32 amount");

        // ---- ⑦ 回帧四段会话校验 ----
        Check(ItemCointFlow.IsReplySessionValid(23001, "testacct", 0x55, "testacct", 0x55),
            "session valid: account + handle match");
        Check(ItemCointFlow.IsReplySessionValid(23001, "testacct", -2, "testacct", 0x55),
            "session valid: handle -2 is the native wildcard");
        Check(!ItemCointFlow.IsReplySessionValid(ItemCointFlow.SessionCeiling, "testacct", 0x55, "testacct", 0x55),
            "session 0x6590 rejected (Index Overflow)");
        Check(!ItemCointFlow.IsReplySessionValid(23001, string.Empty, 0x55, "testacct", 0x55)
            && !ItemCointFlow.IsReplySessionValid(23001, "other", 0x55, "testacct", 0x55),
            "empty/mismatched account rejected");
        Check(!ItemCointFlow.IsReplySessionValid(23001, "testacct", 0x56, "testacct", 0x55),
            "handle mismatch rejected");
        Check(!ItemCointFlow.IsReplySessionValid(23001, "testacct", 0x55, "testacct", -1),
            "sess+8 == -1 rejected before the wildcard branch");

        // ---- ⑧ 语言表实测：730..736 文本与 %d 位置 ----
        string serverRoot = FindOriginalServerRoot();
        string languagePath = Path.Combine(serverRoot, "Data", "Lang", "English.xml");
        if (File.Exists(languagePath))
        {
            ChatRuntime runtime = ChatRuntime.Load(languagePath,
                Path.Combine(serverRoot, "Data", "Util", "GameMaster.txt"),
                Path.Combine(serverRoot, "Data", "GameServerInfo - Command.dat"));
            Check(runtime.Messages.TryGetValue(730, out string? m730) && m730 == "[Coin] You can not use it during trade"
                && runtime.Messages.TryGetValue(731, out string? m731) && m731 == "[Coin] Min: 1"
                && runtime.Messages.TryGetValue(732, out string? m732) && m732 == "[Coin] Max: %d"
                && runtime.Messages.TryGetValue(733, out string? m733) && m733 == "[Coin] Need 1 inv slot"
                && runtime.Messages.TryGetValue(734, out string? m734) && m734 == "[Coin] Coint (%d) created"
                && runtime.Messages.TryGetValue(735, out string? m735) && m735 == "Internal Error"
                && runtime.Messages.TryGetValue(736, out string? m736) && m736 == "[Coin] Insufficient coins",
                "language table carries the seven [Coin] messages 730..736 verbatim");

            // ---- ⑨ 命令词取证：<Command> Msg ID=61 = "/coint"（原版 sub_140319C30 case 61）----
            Check(runtime.Commands.TryGetValue("/coint", out var cointSpec)
                && cointSpec.Tag == GmCommandProtocol.Tag.Coint
                && GmCommandProtocol.Tag.Coint == 61
                && cointSpec.Implemented
                && GmCommandProtocol.Commands.Any(c => c.Tag == 61 && c.Word == "/coint"),
                "language <Command> ID 61 resolves to /coint and the registry implements it");
        }

        // ---- ⑩ 实参 → 数量（原版 sub_140319870 = 按空格取第 0 词再 atoi）----
        Check(ItemCointFlow.ParseAmount("100") == 100
            && ItemCointFlow.ParseAmount("  250") == 250
            && ItemCointFlow.ParseAmount("77abc") == 77
            && ItemCointFlow.ParseAmount("12 34") == 12
            && ItemCointFlow.ParseAmount("abc") == 0
            && ItemCointFlow.ParseAmount("-5") == -5
            && ItemCointFlow.ParseAmount("") == 0
            && ItemCointFlow.ParseAmount(null) == 0,
            "ParseAmount = native atoi(word 0): leading spaces skipped, non-digit stops, empty ⇒ 0");

        // ---- ⑪ 背包空格门（原版 sub_140390F50 ⇒ InventoryGrid.CanFit(1,1,level)）----
        var grid = new InventoryGrid();
        grid.ResetForTest();
        Check(ItemCointFlow.HasFreeInventorySlot(grid, 0),
            "fresh 8-row grid has a free cell at level 0");
        for (int cell = 0; cell < InventoryGrid.Columns * InventoryGrid.RowsForLevel(0); ++cell)
        {
            grid.FillRegion(cell % InventoryGrid.Columns, cell / InventoryGrid.Columns, 1, 1);
        }

        Check(!ItemCointFlow.HasFreeInventorySlot(grid, 0),
            "level-0 grid filled to 8 rows has no free cell");
        Check(ItemCointFlow.HasFreeInventorySlot(grid, 1),
            "same grid at level 1 (12 rows) still has free cells");
        Check(!ItemCointFlow.HasFreeInventorySlot(null, 0), "null grid ⇒ no free slot (not a crash)");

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
            "item-coint: original S21 SERVER root not found; set S21_ORIGINAL_SERVER_ROOT");
    }
}
