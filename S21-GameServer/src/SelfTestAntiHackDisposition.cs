namespace MuServer.GameServer;

/// <summary>
/// ★ 2026-11-03（原生处置形态）：32B DEVS 封号帧 <c>0x38 / head 0x0F / sub 0x02</c> 的布局自检。
/// 一手来源 = <c>0x14031C950</c> 的组帧序列（逐字节见
/// <see cref="AntiHackDispositionProtocol"/> 的类注释）；这里只钉"字节位置"，防止后续重构漂移。
/// </summary>
internal static class SelfTestAntiHackDisposition
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition)
            {
                throw new InvalidOperationException("AntiHack disposition frame self-test failed: " + message);
            }
        }

        byte[] frame = AntiHackDispositionProtocol.BuildBanFrame("Hero", 23001);

        Check(frame.Length == 32, $"整帧必须是 32B（原生 [1..4]=0x20），实得 {frame.Length}");
        Check(frame[0] == 0x38, "DEVS 头 [0]=0x38");
        Check(BitConverter.ToInt32(frame, 1) == 32, $"[1..4] 长度字段 = 32（实得 {BitConverter.ToInt32(frame, 1)}）");
        Check(frame[5] == 0xF9, "常量 [5]=0xF9");
        Check(frame[6] == AntiHackDispositionProtocol.BanSub && frame[6] == 0x02, "sub [6]=0x02");
        Check(frame[7] == 0, "[7] 必须为 0（原生 mov dword 高字节）");
        Check(frame[8] == AntiHackDispositionProtocol.BanHead && frame[8] == 0x0F, "head [8]=0x0F");
        Check(frame[9] == 0, "[9] 必须为 0");

        // 名字 11B（10 字符 + NUL）落在 [10..20]
        Check(frame[10] == (byte)'H' && frame[13] == (byte)'o' && frame[14] == 0,
            $"名字必须从 [10] 起、NUL 结尾（实得 {frame[10]},{frame[13]},{frame[14]}）");
        byte[] longName = AntiHackDispositionProtocol.BuildBanFrame("ABCDEFGHIJKLMN", 1);
        Check(longName[10 + 10] == 0 && longName[10 + 11] == 0,
            "超长名字截断到 10B（末字节必须留 NUL，不得溢出到索引区）");
        Check(longName[10 + 10 - 1] == (byte)'J', "截断后保留前 10 字节");

        // 索引 u32 LE 落在 [0x18..0x1B]
        Check(BitConverter.ToInt32(frame, 0x18) == 23001,
            $"对象索引必须写在 [0x18..0x1B]（LE，实得 {BitConverter.ToInt32(frame, 0x18)}）");

        // [0x15..0x17] 与 [0x1C..0x1F] 必须为 0
        Check(frame[0x15] == 0 && frame[0x16] == 0 && frame[0x17] == 0, "[0x15..0x17] 必须为 0");
        Check(frame[0x1C] == 0 && frame[0x1D] == 0 && frame[0x1E] == 0 && frame[0x1F] == 0,
            "[0x1C..0x1F] 必须为 0（原生 sil=0）");

        // 中文名走 GBK（本服角色名为 GBK 字节，见 CharacterListProtocol 的解码口径）
        byte[] gbk = AntiHackDispositionProtocol.BuildBanFrame("神罚", 1);
        Check(gbk[10] == 0xC9 && gbk[11] == 0xF1,
            $"中文名必须按 GBK 写（'神' = C9 F1，实得 {gbk[10]:X2} {gbk[11]:X2}）");

        // ---- ★ 2026-11-03：`AntiSpeedEnable == 0` ⇒ 技能 CD 门整支跳过（原生 0x1402BBC81 首句）----
        using var clientA = new System.Net.Sockets.TcpClient();
        var disabledConfig = new GameServerConfig { AntiSpeedEnable = 0 };
        var disabledManager = new AntiHackManager(disabledConfig, log: null!);
        var speedSession = new ClientSession(23201, clientA)
        {
            AccountId = "a",
            CharacterName = "n",
            SessionClass = 0,
        };
        Check(disabledManager.CheckAllowSendSkillAt(speedSession, 10, 1, 0, 10_000)
              && disabledManager.CheckAllowSendSkillAt(speedSession, 10, 1, 0, 10_000),
            "AntiSpeedEnable=0 ⇒ 同毫秒连发两次都必须放行（CD 门被整支跳过）");
        Check(disabledManager.SpeedGateDisabledByConfig == 2,
            $"跳过的 CD 门次数应记 2（实得 {disabledManager.SpeedGateDisabledByConfig}）");

        // 对照：缺省 1 ⇒ 门仍然生效（原有行为不得被这枚开关带歪）
        using var clientB = new System.Net.Sockets.TcpClient();
        var enabledManager = new AntiHackManager(new GameServerConfig(), log: null!);
        var strictSession = new ClientSession(23202, clientB)
        {
            AccountId = "a",
            CharacterName = "n",
            SessionClass = 0,
        };
        Check(enabledManager.CheckAllowSendSkillAt(strictSession, 10, 1, 0, 10_000)
              && !enabledManager.CheckAllowSendSkillAt(strictSession, 10, 1, 0, 10_000),
            "缺省 AntiSpeedEnable=1 ⇒ 同毫秒第二次仍被 CD 门拒（原行为保持）");

        // ---- ★ 2026-11-03：`SendGlobalPostInCheatDetection` 是**第二处**播报触发点 ----
        using var clientC = new System.Net.Sockets.TcpClient();
        var violationSession = new ClientSession(23203, clientC)
        {
            AccountId = "cheater",
            CharacterName = "Cheater",
            SessionClass = 0,
        };
        AntiHackViolation? captured = null;

        var postOnly = new AntiHackManager(
            new GameServerConfig { SendGlobalPostInCheatDetection = 1 }, log: null!)
        {
            Disposition = v => captured = v,
        };
        postOnly.AnnounceCheater(violationSession, "test");
        Check(captured is { Announce: true },
            "SendGlobalPostInCheatDetection=1 ∧ GlobalAnnounceCheater=0 ⇒ 仍应进播报处置");

        captured = null;
        var noneOn = new AntiHackManager(new GameServerConfig(), log: null!)
        {
            Disposition = v => captured = v,
        };
        noneOn.AnnounceCheater(violationSession, "test");
        Check(captured is null, "四键与两处播报全 0 ⇒ 不得调用处置出口（只留日志）");

        return checks;
    }
}