namespace MuServer.GameServer;

/// <summary>
/// R174 台架：混沌合成机（<c>sub_1402F4730</c>）的帧形、门序与分派表。
///
/// <para>门 1~7 用本仓已建模的对象字段；门 8~11 是三个未建模指针域的布尔投影 ——
/// 台架把「投影全空 ⇒ 停在门 8」这条也钉住，防止将来有人把「门链过了」误读成「合成了」。</para>
/// </summary>
internal static class SelfTestChaosMix
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        {
            checks++;
            if (!value) { throw new InvalidOperationException("chaos-mix: " + message); }
        }

        // ---- ① 帧识别与解析 ----
        byte[] frame = [0xC1, 0x08, ChaosMixProtocol.CgChaosMix, ChaosMixProtocol.CgChaosMixSub, 0x00, 0x00, 0x00, 0x00];
        Check(ChaosMixProtocol.IsChaosMixFrame(frame), "CG 0x86 / 0x91 recognised");
        Check(!ChaosMixProtocol.IsChaosMixFrame([0xC1, 0x08, 0x86, 0x90, 0, 0, 0, 0]),
            "sub 0x90 is not the chaos-mix sub");
        Check(!ChaosMixProtocol.IsChaosMixFrame([0xC1, 0x08, 0x87, 0x91, 0, 0, 0, 0]),
            "code 0x87 is not the chaos-mix code");

        frame[3] = 0x87;                                    // 合成序号 0x0087（Archangel）
        frame[4] = 0x00;
        frame[6] = 0x00;
        Check(ChaosMixProtocol.TryParse(frame, out int mixIndex, out int subCode)
            && mixIndex == 0x0087 && subCode == 0,
            "mix index is u16 LE at [3..4] and sub-code is u8 at [6]");
        frame[3] = 0xF6;
        frame[4] = 0x01;                                    // 502 = 0x01F6
        Check(ChaosMixProtocol.TryParse(frame, out int mix502, out _) && mix502 == 0x1F6,
            "mix index 502 (0x1F6) parses as a 16-bit value, not a byte");
        Check(!ChaosMixProtocol.TryParse([0xC1, 0x08, 0x86, 0x91, 0, 0], out _, out _),
            "frame without [6] (6 bytes) is rejected — the sub-code offset is the length floor");

        // ---- ② 分派表 ----
        Check(ChaosMixProtocol.Handlers.Count == 37,
            $"dispatch table carries all 37 entries (实得 {ChaosMixProtocol.Handlers.Count})");
        Check(ChaosMixProtocol.TryGetHandler(0x87, out ChaosMixProtocol.MixHandler archangel)
            && archangel.NativeHandler == "sub_1402F2260",
            "0x87 (Archangel upgrade) → sub_1402F2260 — the consumer R167's table feeds");
        Check(ChaosMixProtocol.TryGetHandler(0x0F, out ChaosMixProtocol.MixHandler m0F)
            && m0F.NativeHandler == "sub_1402E6A60" && m0F.Mode == 0
            && ChaosMixProtocol.TryGetHandler(0x10, out ChaosMixProtocol.MixHandler m10)
            && m10.NativeHandler == "sub_1402E6A60" && m10.Mode == 1
            && ChaosMixProtocol.TryGetHandler(0x20, out ChaosMixProtocol.MixHandler m20)
            && m20.NativeHandler == "sub_1402EA070" && m20.Mode == 2,
            "0x0F/0x10 share sub_1402E6A60 by mode, 0x1E/0x1F/0x20 share sub_1402EA070 by mode");
        Check(ChaosMixProtocol.TryGetHandler(0x1F6, out ChaosMixProtocol.MixHandler m502)
            && m502.NativeHandler == "sub_1402A4A10" && m502.Mode == 1
            && ChaosMixProtocol.TryGetHandler(0xFA6, out _)
            && ChaosMixProtocol.TryGetHandler(0xFA7, out _),
            "the three out-of-switch branches (502 / 4006 / 4007) are in the table");
        Check(!ChaosMixProtocol.TryGetHandler(0x01, out _)
            && !ChaosMixProtocol.TryGetHandler(0x1D, out _),
            "unregistered mix indices fall through (native `default: goto LABEL_84`)");

        // ---- ③ 门序（顺序不可换）----
        ChaosMixProtocol.GateState open = new(
            ConnectedState: 3, Type: 1, CloseCount: 0, MapServerMoveQuit: false,
            BoxLocked: false, PersonalShopOpen: false,
            InterfaceWord: (1u | ChaosMixProtocol.ChaosInterfacePattern),
            HasBoxOwner: true, BoxOwnerProbe: true, HasAccountGate: true,
            AccountGateFlag: 0, AntiDuplicateFlag: false);
        Check(ChaosMixProtocol.Evaluate(open) == ChaosMixProtocol.GateVerdict.Pass,
            "all twelve gates open ⇒ Pass");

        Check(ChaosMixProtocol.Evaluate(open with { ConnectedState = 2 })
                == ChaosMixProtocol.GateVerdict.NotConnected,
            "gate ① connected state != 3");
        Check(ChaosMixProtocol.Evaluate(open with { Type = 2 })
                == ChaosMixProtocol.GateVerdict.WrongType
            && ChaosMixProtocol.Evaluate(open with { Type = 6 }) == ChaosMixProtocol.GateVerdict.Pass,
            "gate ② Type must be 1 or 6");
        Check(ChaosMixProtocol.Evaluate(open with { CloseCount = 1 })
                == ChaosMixProtocol.GateVerdict.Closing,
            "gate ③ CloseCount > 0");
        Check(ChaosMixProtocol.Evaluate(open with { MapServerMoveQuit = true })
                == ChaosMixProtocol.GateVerdict.MapServerMoveQuit,
            "gate ④ MapServerMoveQuit");
        Check(ChaosMixProtocol.Evaluate(open with { BoxLocked = true })
                == ChaosMixProtocol.GateVerdict.BoxLocked,
            "gate ⑤ ChaosLock");
        Check(ChaosMixProtocol.Evaluate(open with { PersonalShopOpen = true })
                == ChaosMixProtocol.GateVerdict.PersonalShopOpen,
            "gate ⑥ PShopOpen");
        Check(ChaosMixProtocol.Evaluate(open with { InterfaceWord = ChaosMixProtocol.ChaosInterfacePattern })
                == ChaosMixProtocol.GateVerdict.InterfaceClosed,
            "gate ⑦ needs low 2 bits set as well as the 0x1C0 pattern");
        Check(ChaosMixProtocol.Evaluate(open with { InterfaceWord = 0x201u })
                == ChaosMixProtocol.GateVerdict.InterfaceClosed,
            "gate ⑦ rejects a wrong high pattern (0x201 & 0xFFC0 = 0x200 ≠ 0x1C0) even with the low bits set");
        Check(ChaosMixProtocol.Evaluate(open with { InterfaceWord = 0x1C1u })
                == ChaosMixProtocol.GateVerdict.Pass,
            "gate ⑦ accepts 0x1C1 — extra low bits (0..5) do not disturb the 0xFFC0 pattern");

        // ---- ④ 门 8~11（未建模指针域的投影）----
        Check(ChaosMixProtocol.Evaluate(open with { HasBoxOwner = false })
                == ChaosMixProtocol.GateVerdict.NoBoxOwner,
            "gate ⑧ no box owner ⇒ silent return (native `if (!v7) return`)");
        Check(ChaosMixProtocol.Evaluate(open with { BoxOwnerProbe = false })
                == ChaosMixProtocol.GateVerdict.BoxOwnerProbeFailed,
            "gate ⑨ box-owner probe failed");
        Check(ChaosMixProtocol.Evaluate(open with { HasAccountGate = false })
                == ChaosMixProtocol.GateVerdict.AccountGateClosed
            && ChaosMixProtocol.Evaluate(open with { AccountGateFlag = 1 })
                == ChaosMixProtocol.GateVerdict.AccountGateClosed,
            "gate ⑩ account gate missing or `+1 == 1`");
        Check(ChaosMixProtocol.Evaluate(open with { AntiDuplicateFlag = true })
                == ChaosMixProtocol.GateVerdict.AntiDuplicate,
            "gate ⑪ anti-duplicate flag ⇒ native logs [AntiDup][rev:6699362814] and CloseClient");

        return checks;
    }
}
