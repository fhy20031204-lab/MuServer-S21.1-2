// ★ 2026-10-01（联调流水线 step5/6）：客户端码归一化层 —— 复刻原版 sub_1401A4420 的
// 「客户端码→内码」重映射表（★ 2026-10-17 订正口径：表内 256 项 = **76 条非恒等映射 + 180 条恒等直通**；
//   提取底稿 `_step5_remap_pairs.json` 是 123 条对、其中 47 条恒等 ⇒「123」是**提取条数**不是映射条数，
//   原注释写成「123 对显式」会被读成映射数。default 仅记日志不改头，见
// .ida-mcp/dyn/step5_重映射层发现_底稿_2026-10-01.md §二.2 与 _step5_remap_pairs.json）。
// 三对活证：wire 0xF3→0x91、0x00→0x22、0x22→0x90（分发器入口 rcx 实测）。
// ★ 接线状态：**已接线**（2026-10-02 接线轮）——接线点 = GameServerHost.OnClientFrameReceived
//   顶部（**登录解析之后**：登录帧的 wire 码 0xF1 会被本表换成内码 0xC2，先归一化会打断登录解析）。
//   此后全链（ItemFamily / Movement / Quest / Guild / TradeParty / …）按**内码**判，
//   与原版分发器 sub_1404162C0 同构。
//   ⚠ 台架侧：集成台架的注入帧历来按内码域书写；接线轮在 FakeClient 加了一层
//   「内码域 → wire 域」发送换算（SendAsync），使台架保持与 src/台账 同口径的可读性，
//   同时走真实 wire 入站路径。登录帧按 wire 域直发（SendWireAsync）。
// ⚠ 表按本构建（GameServer.exe md5 c843dc1d…，Compiled Feb 25 2026）提取；换构建须重提。
// ⚠★ **10 个内码无 wire 源（客户端不可达）**：0x01 · 0x3F · 0x42 · 0x4B · 0x57 · 0x71 · 0x73 ·
//   0x95 · 0x96 · 0x9F —— 原版这些 case 在本构建里是死码（本表非满射）。
//   我方受影响的实装码：`0x42`（TradePartyProtocol.CgPartyList）· `0x3F`/`0x96`（Swallowed）·
//   `0x57`（GuildProtocol.CgGuildMasterCreateCancel）⇒ 见 IsReachable / TryToWire。
// ★★ **2026-10-02 step7 动态复判（三订正链的终点）**：上一轮曾据伪码判「0x01 经 wire 0x6E+子码1 可达
//   ⇒ 无源集 9」，本轮 **x64dbg 分发器入口 rcx 实测**：wire 0x6E 子码 1/2/3 三探针 head **全部 = 0x6E**
//   （case 0x6E 的条件读的是 [r8]，生产路径上不是客户端子码 ⇒ 条件支为死码）⇒ 0x6E 按恒等直通、
//   **无源集回归 10**。43 探针动态全表 = `.ida-mcp/dyn/_step7_remap_probe_result.json` +
//   `_step7_remap_probe2_result.json`（其余 42 对全部与 Map 吻合，含 0x66→0x3E —— step6 观测表
//   「0x66 恒等」的判读有误，Map 数组本身一直是对的）。底稿：`.ida-mcp/dyn/step7_对表动态验证_底稿_2026-10-02.md`。
internal static class ClientCodeRemap
{
    // wireCode → internalCode（下标 = 客户端码；未映射 = 恒等）
    private static readonly byte[] Map =
    {
        0x22, 0xF3, 0x03, 0x52, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x0B, 0x0C, 0x0D, 0x00, 0x0F,
        0x0E, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17, 0x18, 0xCB, 0x1A, 0x1B, 0x1C, 0x1D, 0x1E, 0x1F,
        0x20, 0x21, 0x90, 0x61, 0xD3, 0x25, 0x36, 0x27, 0x28, 0x29, 0x2A, 0x2B, 0x2C, 0x2D, 0x2E, 0x2F,
        0xC7, 0x26, 0x19, 0xBD, 0xB7, 0x35, 0x51, 0xF7, 0x38, 0x39, 0x40, 0x3B, 0xEC, 0xCA, 0x97, 0x24,
        0xC8, 0xA0, 0x18, 0xDF, 0x44, 0x45, 0x46, 0x47, 0x48, 0x49, 0xC4, 0x54, 0x4C, 0xF1, 0x4E, 0x4F,
        0xC0, 0xC1, 0xC3, 0x53, 0x31, 0x55, 0x56, 0x53, 0x58, 0x59, 0x5A, 0x5B, 0x5C, 0x5D, 0x5E, 0x5F,
        0x60, 0xB3, 0x62, 0x63, 0x64, 0x65, 0x3E, 0x67, 0x68, 0x69, 0x6A, 0x6B, 0x6C, 0x6D, 0x6E, 0x6F,
        0x70, 0x55, 0x72, 0x8B, 0x74, 0x75, 0x76, 0x77, 0x78, 0x79, 0x7A, 0x7B, 0x7C, 0x7D, 0x7E, 0x7F,
        0x80, 0x9A, 0x9D, 0xB2, 0x84, 0x85, 0x41, 0x3A, 0x88, 0x89, 0x8A, 0x8B, 0x8C, 0x8D, 0x8E, 0x8F,
        0xE5, 0x86, 0x92, 0x93, 0x94, 0x30, 0xB1, 0x10, 0x98, 0x99, 0x87, 0x9B, 0x9C, 0x83, 0x9E, 0xC9,
        0xA0, 0xA1, 0xD7, 0xA3, 0xA4, 0xA5, 0xA6, 0xC5, 0xA8, 0xA9, 0xAA, 0xAB, 0xAC, 0xAD, 0xAE, 0xAF,
        0xB0, 0x34, 0x02, 0xA2, 0xB4, 0xB5, 0xB6, 0xB7, 0xB8, 0xB9, 0xBA, 0xBB, 0xBC, 0x29, 0xBE, 0xBF,
        0x82, 0x3D, 0x4C, 0x43, 0x81, 0xC5, 0xC6, 0x37, 0xA7, 0x4D, 0x4A, 0x32, 0xCC, 0xCD, 0xCE, 0xCF,
        0xD0, 0xD1, 0xD2, 0xA9, 0xD4, 0xD5, 0xD6, 0x23, 0xD8, 0xD9, 0xDA, 0xDB, 0xDC, 0xDD, 0xDE, 0x50,
        0xE0, 0xE1, 0xE2, 0xE3, 0xE4, 0x66, 0xE6, 0xE7, 0xE8, 0xE9, 0xEA, 0xEB, 0x33, 0xED, 0xEE, 0xEF,
        0xF0, 0xC2, 0xF2, 0x91, 0xF4, 0xF5, 0xF6, 0x3C, 0xF8, 0xF9, 0xFA, 0xFB, 0xFC, 0xFD, 0xFE, 0xFF,
    };

    /// <summary>客户端码 → 内码（未映射恒等直通，对齐原版 default 行为）。</summary>
    /// <param name="wireCode">帧[2]（客户端码）。</param>
    /// <param name="subCode">帧[3]（子码）—— **本重载不参与映射**，保留仅为签名兼容；
    ///   要连子码一起归一化请用 <see cref="NormalizeFrame"/>（★ 2026-10-17 刀 1B）。</param>
    /// <remarks>⚠ 0xF3 特判恒等：原版实测 0xF3→0x91（活证），但 0x91 节点（F3 族另一入口，sub 已置换）
    /// 我方不建模——本构建客户端 0 次 F3 采集（角色族真入口 = wire 0x01→内码 0xF3 = 我方注册面），
    /// 故 0xF3 保持恒等以兼容注册面；若未来接 0x91 节点须连 sub 置换（00→0D/01→0C/02→0F/03→0E）一起做。
    /// <para>★ <b>wire 0x6E 条件支已删除（2026-10-02 step7 动态复判）</b>：伪码读出的
    /// <c>*a3==1 ⇒ *a2=1</c> 条件在生产路径不成立（分发器入口 rcx 实测子码 1/2/3 全部恒等 0x6E），
    /// 本方法保留 <paramref name="subCode"/> 形参只为不惊动调用方，映射与它无关。</para></remarks>
    public static byte Normalize(byte wireCode, byte subCode = 0)
    {
        if (wireCode == 0xF3)
        {
            return 0xF3;
        }

        return Map[wireCode];
    }

    /// <summary>
    /// ★ 2026-10-17 刀 1B：**连子码一起归一化** —— 复刻 `sub_1401A4420` 的两张 sub 置换表。
    /// <para>原版该函数对 <c>wire 0x01</c>（→内码 0xF3）有 17 项、<c>wire 0x4D</c>（→内码 0xF1）有 3 项
    /// <b>子码改写</b>；只换帧[2] 会把「真角色列表 <c>01/02</c>」误判成「删角 <c>F3/02</c>」。</para>
    /// <para>证据：`ida_pseudo/GameServer_pseudo/shard_009.json` 键 `0x1401a4420`（case 1u / case 0x4Du 全文 +
    /// LABEL_266/271/299/268/307/282/302/306/301/267/270/298 取值）。</para>
    /// </summary>
    public static (byte Code, byte Sub) NormalizeFrame(byte wireCode, byte subCode)
    {
        byte code = Normalize(wireCode, subCode);
        byte sub = wireCode switch
        {
            0x01 => SubMap01.TryGetValue(subCode, out byte s1) ? s1 : subCode,
            0x4D => SubMap4D.TryGetValue(subCode, out byte s4d) ? s4d : subCode,
            _ => subCode,
        };
        return (code, sub);
    }

    /// <summary>wire 0x01（→内码 0xF3）的子码置换 —— 17 项，逐条取自 `sub_1401A4420` case 1u。</summary>
    private static readonly Dictionary<byte, byte> SubMap01 = new()
    {
        [0xFF] = 0xFF, // 恒等（HWID 上报走 switch 之外的 if）
        [0x00] = 0x06, // 加点提交
        [0x01] = 0x26,
        [0x02] = 0x00, // ★ 角色列表（真身）
        [0x03] = 0x16,
        [0x06] = 0x15,
        [0x15] = 0x32,
        [0x16] = 0x52,
        [0x21] = 0x60,
        [0x26] = 0x03,
        [0x30] = 0x30,
        [0x31] = 0x01,
        [0x32] = 0x12, // 地图装载回执
        [0x52] = 0x21,
        [0x60] = 0x02,
        [0xE3] = 0xE3,
        [0xE6] = 0xE6,
    };

    /// <summary>wire 0x4D（→内码 0xF1）的子码置换 —— 3 项，取自 case 0x4Du。</summary>
    private static readonly Dictionary<byte, byte> SubMap4D = new()
    {
        [0x01] = 0x02,
        [0x02] = 0x03,
        [0x03] = 0x01, // ★ 登录（链解码后的 sub 0x03 → 内码 sub 0x01）
    };

    /// <summary>
    /// 内码 → 客户端码（本表的**逆**；等价于原版重映射器的反向）。台架把「内码域」书写的帧
    /// 换算成真客户端会发的 wire 帧时用它。
    /// <para>取法：① 若该内码自身恒等（<c>Map[x] == x</c>）⇒ 客户端码 = 自身（多源情形下优先，
    /// 例：内码 0xA0 既可由 wire 0xA0 也可由 wire 0x41 到达，取 0xA0）；② 否则扫描全表取
    /// 唯一/首个 <c>w</c> 使 <c>Map[w] == x</c>；③ 无源 ⇒ 抛 <see cref="InvalidOperationException"/>。</para>
    /// </summary>
    /// <exception cref="InvalidOperationException">该内码无 wire 源（客户端不可达，见类注释）。</exception>
    public static byte ToWire(byte internalCode)
    {
        if (!TryToWire(internalCode, out byte wire))
        {
            throw new InvalidOperationException(
                $"内码 0x{internalCode:X2} 无 wire 源（客户端不可达）—— 不能作为客户端帧发送");
        }

        return wire;
    }

    /// <summary>内码 → 客户端码；无源返回 <c>false</c>（客户端不可达，见类注释的 10 码清单）。</summary>
    public static bool TryToWire(byte internalCode, out byte wireCode)
    {
        if (Map[internalCode] == internalCode)
        {
            wireCode = internalCode;
            return true;
        }

        for (int w = 0; w < 256; w++)
        {
            if (Map[w] == internalCode)
            {
                wireCode = (byte)w;
                return true;
            }
        }

        wireCode = 0;
        return false;
    }

    /// <summary>该内码是否存在 wire 源（= 真客户端能否把帧送到它）。</summary>
    public static bool IsReachable(byte internalCode) => TryToWire(internalCode, out _);

    /// <summary>把「内码域」书写的帧换算成真客户端 wire 帧（改写 [2] **与 [3]**；无源则抛）。</summary>
    public static byte[] ToWireFrame(byte[] internalFrame) => ToWireFrame(internalFrame.AsSpan());

    /// <summary>把「内码域」书写的帧换算成真客户端 wire 帧（改写 [2] **与 [3]**；无源则抛）。</summary>
    public static byte[] ToWireFrame(ReadOnlySpan<byte> internalFrame)
    {
        if (internalFrame.Length < 3)
        {
            throw new ArgumentException("帧短于 3 字节，无 [2] 可换算", nameof(internalFrame));
        }

        var frame = internalFrame.ToArray();
        frame[2] = ToWire(internalFrame[2]);
        if (frame.Length > 3)
        {
            frame[3] = ToWireSub(frame[2], internalFrame[3]);
        }

        return frame;
    }

    /// <summary>★ 刀 1B：内码 sub → wire sub（子码置换表的**逆**）。无对应项时恒等。</summary>
    private static byte ToWireSub(byte wireCode, byte internalSub)
    {
        Dictionary<byte, byte>? map = wireCode switch
        {
            0x01 => SubMap01,
            0x4D => SubMap4D,
            _ => null,
        };
        if (map is null)
        {
            return internalSub;
        }

        foreach (KeyValuePair<byte, byte> pair in map)
        {
            if (pair.Value == internalSub)
            {
                return pair.Key;
            }
        }

        return internalSub;
    }

    /// <summary>帧级归一化：改写帧[2] 为内码。未映射码返回原帧（无分配）。</summary>
    public static bool TryRewrite(ReadOnlySpan<byte> frame, Span<byte> dest, out int written)
    {
        var ic = Normalize(frame[2]);
        if (frame.Length < 3 || ic == frame[2] || dest.Length < frame.Length)
        {
            written = 0;
            return false;
        }
        frame.CopyTo(dest);
        dest[2] = ic;
        written = frame.Length;
        return true;
    }
}
