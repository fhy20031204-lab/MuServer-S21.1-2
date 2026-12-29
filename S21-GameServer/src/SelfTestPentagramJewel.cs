using System.Buffers.Binary;
using System.Text;

namespace MuServer.GameServer;

/// <summary>
/// 2026-11-05 五角宝石选项链专项自检 —— <see cref="PentagramJewelLinkProtocol"/> 纯函数面
/// 逐字节（对照本轮一手伪码：GS 生产者 <c>sub_140413100</c> / 消费者 <c>sub_140412DD0</c> /
/// 推送桥 <c>sub_140412530</c> × DS 回帧 <c>FUN_14005E4E0</c>）。
/// 端到端（真 socket 假 DS）见 <c>IntegrationSelfTest.Pentagram</c>。
/// </summary>
internal static class SelfTestPentagramJewel
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition) { throw new InvalidOperationException("pentagram-jewel: " + message); }
        }

        // ---- 请求 48B DEVS（sub_140413100 栈块逐字节）----
        byte[] query0 = PentagramJewelLinkProtocol.BuildQuery(23061, "jewelacc", 1, "Hero", 0);
        Check(query0.Length == 48 && query0[0] == 0x38 && BinaryPrimitives.ReadInt32LittleEndian(query0.AsSpan(1, 4)) == 48
            && query0[5] == 0xF9 && query0[6] == 0x00 && query0[8] == 0x23 && query0[9] == 0x00,
            "query: 48B DEVS · [0]=0x38 · [1..4]=48 · [5]=0xF9 · [6]=sub 0 · [8]=head 0x23");
        Check(BinaryPrimitives.ReadUInt16LittleEndian(query0.AsSpan(10, 2)) == 23061
            && Encoding.ASCII.GetString(query0, 12, 8) == "jewelacc" && query0[20] == 0 && query0[22] == 0
            && query0[23] == 0,
            "query: [10..11] 对象号 · [12..22] 账号（NUL 补齐）· [23] 空洞");
        Check(BinaryPrimitives.ReadInt64LittleEndian(query0.AsSpan(24, 8)) == 1
            && Encoding.ASCII.GetString(query0, 32, 4) == "Hero" && query0[36] == 0 && query0[43] == 0,
            "query: [24..31] 句柄镜像（DgHandle=1）· [32..42] 角色名 · [43]=mode 0");
        byte[] query1 = PentagramJewelLinkProtocol.BuildQuery(23061, "jewelacc", 1, "Hero", 1);
        Check(query1[43] == 1 && query1.AsSpan(10, 33).SequenceEqual(query0.AsSpan(10, 33)),
            "query mode1: 只有 [43] 不同（同一栈块的复制序）");

        // ---- 回帧门：长度必须恰为 48+18×count（登记差异③）----
        byte[] reply = new byte[PentagramJewelLinkProtocol.ReplyHeaderSize + 2 * PentagramJewelLinkProtocol.ReplyRecordSize];
        reply[0] = 0x38; BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(1, 4), reply.Length);
        reply[5] = 0xF9; reply[6] = 0x00; reply[8] = 0x23;
        BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(10, 2), 23061);
        Encoding.ASCII.GetBytes("jewelacc").CopyTo(reply, 12);
        BinaryPrimitives.WriteInt64LittleEndian(reply.AsSpan(24, 8), 1);
        Encoding.ASCII.GetBytes("Hero").CopyTo(reply, 32);
        reply[43] = 0; reply[44] = 2;
        Check(PentagramJewelLinkProtocol.TryReadReply(reply, out byte mode, out int count)
            && mode == 0 && count == 2, "reply gate: 66B/count=2 接受");
        Check(!PentagramJewelLinkProtocol.TryReadReply(reply.AsSpan(0, 65).ToArray(), out _, out _),
            "reply gate: 短 1B 拒收（原生不查长度、越界读 ⇒ 有意强于原版）");
        Check(!PentagramJewelLinkProtocol.TryReadReply(new byte[47], out _, out _),
            "reply gate: <48B 拒收");

        // ---- 记录回写（sub_140412DD0 逐条支）----
        // 行 0：Type==mode、槽 5、Attribute 0x22、Section 12、ItemType 261（261+(12<<9)=6405 特殊规则）、
        //       ItemLevel 7、Opt 1..10、Mastery 0x05 ⇒ 特殊规则强制 0xFF。
        // 行 1：Type==mode、槽 300（>=250）⇒ 丢弃。
        WriteRecord(reply, 0, type: 0, slot: 5, attribute: 0x22, section: 12, itemType: 261,
            itemLevel: 7, mastery: 0x05);
        WriteRecord(reply, 1, type: 0, slot: 250, attribute: 0x11, section: 0, itemType: 100,
            itemLevel: 0, mastery: 0x7F);

        byte[] cache = PentagramJewelLinkProtocol.NewJewelCache();
        Check(cache.Length == PentagramJewelLinkProtocol.CacheBytes && cache.All(b => b == 0xFF),
            "cache: 4500B 全 0xFF 预填（登记差异①：原生 malloc 裸分配判未初始化堆）");
        int applied = PentagramJewelLinkProtocol.ApplyReplyToCache(cache, reply);
        Check(applied == 1, "apply: 槽 300 越界丢弃 ⇒ 只写 1 条");
        int t = 5 * PentagramJewelLinkProtocol.CacheStride;
        Check(cache[t + 0] == 0 && cache[t + 1] == 5 && cache[t + 2] == 0x22 && cache[t + 3] == 12,
            "apply: 目标 +0=Type · +1=槽号 · +2=Attribute · +3=ItemSection");
        Check(BinaryPrimitives.ReadUInt16LittleEndian(cache.AsSpan(t + 4, 2)) == 261 && cache[t + 6] == 7,
            "apply: +4..5 ItemType u16 LE · +6 ItemLevel");
        Check(cache[t + 7] == 1 && cache[t + 8] == 2 && cache[t + 15] == 9 && cache[t + 16] == 10,
            "apply: +7..16 = 记录 +7..16（OptIdx/Lvl R1..R5）");
        Check(reply[PentagramJewelLinkProtocol.ReplyHeaderSize + 17] == 0xFF && cache[t + 17] == 0xFF,
            "apply: 6405 特殊规则就地把回帧 Mastery 改 0xFF 再入缓存（原生同形）");
        Check(cache[4 * 18 + 1] == 0xFF && cache[6 * 18 + 1] == 0xFF,
            "apply: 未命中的槽保持 0xFF 哨兵");

        // ---- Type 过滤：记录 Type != 帧[43] 的行整条跳过 ----
        byte[] reply2 = new byte[PentagramJewelLinkProtocol.ReplyHeaderSize + PentagramJewelLinkProtocol.ReplyRecordSize];
        reply2[0] = 0x38; BinaryPrimitives.WriteInt32LittleEndian(reply2.AsSpan(1, 4), reply2.Length);
        reply2[5] = 0xF9; reply2[8] = 0x23;
        reply2[43] = 1; reply2[44] = 1;
        WriteRecord(reply2, 0, type: 0, slot: 9, attribute: 1, section: 2, itemType: 3, itemLevel: 4, mastery: 5);
        byte[] cache2 = PentagramJewelLinkProtocol.NewJewelCache();
        Check(PentagramJewelLinkProtocol.ApplyReplyToCache(cache2, reply2) == 0
            && cache2[9 * 18 + 1] == 0xFF,
            "apply: 记录 Type(0) != 帧[43](1) ⇒ 整条跳过（原生 v10==v6 门）");

        // ---- 无 Mastery 特殊规则的普通行：原值入缓存 ----
        byte[] reply3 = new byte[PentagramJewelLinkProtocol.ReplyHeaderSize + PentagramJewelLinkProtocol.ReplyRecordSize];
        reply3[0] = 0x38; BinaryPrimitives.WriteInt32LittleEndian(reply3.AsSpan(1, 4), reply3.Length);
        reply3[5] = 0xF9; reply3[8] = 0x23;
        reply3[43] = 1; reply3[44] = 1;
        WriteRecord(reply3, 0, type: 1, slot: 0, attribute: 2, section: 3, itemType: 100, itemLevel: 6, mastery: 0x33);
        byte[] cache3 = PentagramJewelLinkProtocol.NewJewelCache();
        Check(PentagramJewelLinkProtocol.ApplyReplyToCache(cache3, reply3) == 1
            && cache3[17] == 0x33 && cache3[0 * 18 + 1] == 0,
            "apply: 普通行 Mastery 原值入缓存（100+(3<<9)=1636 != 6405）");

        // ---- 客户端推送 C2 EE/01（sub_140412530）----
        byte[] empty = PentagramJewelLinkProtocol.BuildClientFrame(PentagramJewelLinkProtocol.NewJewelCache(), 0);
        Check(empty.Length == 8 && empty[0] == 0xC2 && empty[1] == 0 && empty[2] == 8
            && empty[3] == 0xEE && empty[4] == 0x01 && empty[5] == 0 && empty[6] == 0 && empty[7] == 0,
            "push: 空缓存 = 8B 头 C2 00 08 EE 01 · [5]=0 · [6]=0（长度大端，原生 BYTE1 在前）");
        byte[] push = PentagramJewelLinkProtocol.BuildClientFrame(cache, 0);
        Check(push.Length == 8 + 18 && push[1] == 0 && push[2] == 26 && push[5] == 1 && push[6] == 1 && push[7] == 0,
            "push: 1 条占用 ⇒ 26B · [5]=1 · [6]=1 · [7]=mode");
        Check(push.AsSpan(8, 18).SequenceEqual(cache.AsSpan(5 * 18, 18)) && push[8] == 0 && push[9] == 5,
            "push: 记录区 = 缓存槽 5 的 18B 原样（+0=Type · +1=槽号）");
        // 两槽占用（reply 的槽 5 + reply3 的槽 0，两张回帧都写进这张缓存）⇒ 记录按槽号升序
        byte[] cacheMix = PentagramJewelLinkProtocol.NewJewelCache();
        PentagramJewelLinkProtocol.ApplyReplyToCache(cacheMix, reply);
        PentagramJewelLinkProtocol.ApplyReplyToCache(cacheMix, reply3);
        Check(cacheMix[0 * 18 + 1] == 0 && cacheMix[5 * 18 + 1] == 5 && cacheMix[9 * 18 + 1] == 0xFF,
            "mix: 槽 0 与槽 5 占用、其余保持哨兵（跨两支回帧累积）");
        byte[] pushMix = PentagramJewelLinkProtocol.BuildClientFrame(cacheMix, 0);
        Check(pushMix.Length == 8 + 2 * 18 && pushMix[6] == 2
            && pushMix[8] == 1 && pushMix[8 + 1] == 0
            && pushMix[8 + 18] == 0 && pushMix[8 + 18 + 1] == 5,
            "push: 2 条占用 = 44B · [6]=2 · 记录按槽号升序（槽 0 先、槽 5 后）");

        return checks;
    }

    /// <summary>往回帧第 <paramref name="index"/> 行写一条 18B 记录（测试夹具）。</summary>
    private static void WriteRecord(byte[] reply, int index, byte type, int slot, byte attribute,
        byte section, ushort itemType, byte itemLevel, byte mastery)
    {
        int record = PentagramJewelLinkProtocol.ReplyHeaderSize
            + PentagramJewelLinkProtocol.ReplyRecordSize * index;
        reply[record] = type;
        reply[record + 1] = (byte)slot;
        reply[record + 2] = attribute;
        reply[record + 3] = section;
        BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(record + 4, 2), itemType);
        reply[record + 6] = itemLevel;
        for (byte b = 0; b < 10; b++) reply[record + 7 + b] = (byte)(b + 1);
        reply[record + 17] = mastery;
    }
}
