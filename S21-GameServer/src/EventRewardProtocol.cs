using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// 活动 / 奖励码族（<b>地址簇</b> <c>0x14030A3E0..0x14030B1A0</c>，2026-10-18 第四批）——
/// **4 个 CG 一级码的帧层**。
///
/// <para><b>判族（三条）</b>：地址邻接（<c>0x14030A3E0..0x14030B1A0</c>，跨度 <b>+0xDC0</b>）·
/// 共享被调（<c>sub_1404CA2E0</c> <b>3/4</b> · <c>sub_14048E280</c> 2/4 · <c>sub_140390F50</c> 2/4 ·
/// <c>sub_1404B48B0</c> 2/4）· 语义串（<c>[GoldenArcher] … Rena</c> ·
/// <c>[CGRequestLottoRegister] … Lotto Number (Serial: %s-%s-%s)</c> · <c>[GremoryCase] …</c> 一族）。</para>
///
/// <para><b>handler 表（伪码库 4/4 齐全）</b>：</para>
/// <code>
/// 内码  wire  handler       伪码B   回帧（一手）                          解析偏移
/// 0x95  0x55  sub_14030A3E0  3,579  C1 08 4D ⟨sub⟩ ⟨u32 LE⟩  8B          [3] [4]
/// 0x97  0x3E  sub_14030A640    760  —— 无发送调用、无 a2 读 ——           无
/// 0x9D  0x82  sub_14030A6D0  1,823  —— 只发 DEVS（sub_1404CA2E0）——      [3][7][8][12][13][17]
/// 0x4F  0x4F  sub_14030B1A0  9,184  C1 14 4F 02 … 20B（拒绝 code=5）     [4][6][8][12]
/// </code>
///
/// <para><b>★ 0x95 的帧（8B，一手）</b>：<c>LOWORD=2241(0x08C1)</c> · <c>BYTE2=77(0x4D)</c> ·
/// <c>BYTE3=sub</c> · <c>HIDWORD</c> = 值，**失败支写 −1** ⇒ <c>C1 08 4D ⟨sub⟩ FF FF FF FF</c>。
/// 语义串：<c>[GoldenArcher] Insufficient space to record the last Rena.</c>（记录 Rena 的空间不足）。</para>
///
/// <para><b>★ 0x4F 的拒绝帧（20B，一手）</b>：<c>n38737089 = 0x024F14C1</c> ⇒ <c>C1 14 4F 02</c>，
/// 随后 <c>n5 = 5</c>（result code 5）。触发条件（原版逐字）：
/// <c>(+1164 &amp; 3) != 0 且 (+1164 &amp; 0xFFC0) ∈ {384, 64, 192, 768}</c>，或
/// <c>obj+5360 首字节 == 1</c>。对应的两条日志串把语义钉死：
/// <c>[GremoryCase] MapServerMove User. Can't Open Gremory Case.</c> /
/// <c>[GremoryCase] tried to check out an item without completing the previous request!!</c></para>
///
/// <para><b>⚠ 实装边界（诚实登记）</b>：本类只到<b>帧层 + 解析 + 帧字节</b>。
/// 回帧的**触发条件依赖未建模状态** —— <c>+1164</c> 的位域本仓只建模了
/// 「交易/组队状态位」的部分语义（<c>&amp;3</c> 那两位），而 <c>obj+5360</c>（遗物箱会话态）
/// **完全没有模型** ⇒ 本轮**不在运行时发这两帧**，只提供构造器并由自检钉字节。
/// <c>0x97</c>（782 B）与 <c>0x9D</c>（只发 DEVS）同理：帧层就位，业务分支待接线。</para>
/// </summary>
internal static class EventRewardProtocol
{
    public const byte CgGoldenArcher = 0x95;
    public const byte CgEndEventChip = 0x97;
    public const byte CgLottoRegister = 0x9D;
    public const byte CgGremoryCaseGet = 0x4F;

    /// <summary>0x95 回帧长度（8B）。</summary>
    public const int GoldenArcherReplyLength = 8;

    /// <summary>0x4F 拒绝帧长度（20B）。</summary>
    public const int GremoryRejectLength = 20;

    /// <summary>0x4F 拒绝 code（原版 <c>n5 = 5</c>）。</summary>
    public const byte GremoryRejectCode = 5;

    /// <summary>0x95 失败支的值（原版 <c>HIDWORD(v24) = -1</c>）。</summary>
    public const uint GoldenArcherFailureValue = 0xFFFFFFFF;

    private static readonly byte[] FamilyCodes = { CgGoldenArcher, CgEndEventChip, CgLottoRegister, CgGremoryCaseGet };

    public static bool IsFamilyCode(byte code) => Array.IndexOf(FamilyCodes, code) >= 0;

    /// <summary>内码 → 客户端 wire 码（台账 <c>client_code</c> 列）。</summary>
    public static byte WireCode(byte code) => code switch
    {
        CgGoldenArcher => 0x55,
        CgEndEventChip => 0x3E,
        CgLottoRegister => 0x82,
        CgGremoryCaseGet => 0x4F,
        _ => 0,
    };

    /// <summary>
    /// 0x95 回帧：<c>C1 08 4D ⟨sub⟩ ⟨u32 LE⟩</c>。
    /// <para>一手：<c>LOWORD=2241(0x08C1)</c> / <c>BYTE2=77(0x4D)</c> / <c>BYTE3=sub</c> /
    /// <c>HIDWORD=值</c>；失败支 <c>HIDWORD = -1</c> ⇒ <see cref="GoldenArcherFailureValue"/>。</para>
    /// </summary>
    public static byte[] BuildGoldenArcherReply(byte subCode, uint value)
    {
        var frame = new byte[GoldenArcherReplyLength];
        frame[0] = 0xC1;
        frame[1] = GoldenArcherReplyLength;
        frame[2] = 0x4D;
        frame[3] = subCode;
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(4, 4), value);
        return frame;
    }

    /// <summary>0x95 失败支：值写 <c>0xFFFFFFFF</c>。</summary>
    public static byte[] BuildGoldenArcherFailure(byte subCode) =>
        BuildGoldenArcherReply(subCode, GoldenArcherFailureValue);

    /// <summary>
    /// 0x4F 遗物箱拒绝帧：<c>C1 14 4F 02</c> + code 5（20B）。
    /// <para>一手：<c>n38737089 = 0x024F14C1</c> ⇒ <c>C1 14 4F 02</c>；<c>n5 = 5</c>；
    /// 其余字节原版只写 0（<c>v40 = 0; v41 = 0;</c>）。</para>
    /// </summary>
    public static byte[] BuildGremoryReject()
    {
        var frame = new byte[GremoryRejectLength];
        frame[0] = 0xC1;
        frame[1] = GremoryRejectLength;
        frame[2] = 0x4F;
        frame[3] = 0x02;
        frame[4] = GremoryRejectCode;
        return frame;
    }

    /// <summary>
    /// 0x4F 的拒绝触发判据（原版逐字）：<c>(state &amp; 3) != 0</c> 且
    /// <c>(state &amp; 0xFFC0)</c> ∈ {384, 64, 192, 768}。
    /// <para>⚠ 只实现「状态位」这一条；另一条 <c>obj+5360 首字节 == 1</c> 未建模（返回 false）。</para>
    /// </summary>
    public static bool IsGremoryBlockedByState(int stateWord1164)
    {
        if ((stateWord1164 & 3) == 0)
        {
            return false;
        }

        int masked = stateWord1164 & 0xFFC0;
        return masked is 384 or 64 or 192 or 768;
    }

    /// <summary>
    /// 0x9D 抽签登记的三段序列号读取 —— 原版读 <c>[3]</c>、<c>[7..8]</c>、<c>[12..13]</c>、<c>[17]</c>
    /// （串 <c>Serial: %s-%s-%s</c>）。本方法只做**边界安全的取字节**，语义待接线。
    /// </summary>
    public static bool TryReadLottoSerial(ReadOnlySpan<byte> frame, out int a, out int b, out int c)
    {
        a = b = c = 0;
        if (frame.Length < 18)
        {
            return false;
        }

        a = frame[3];
        b = (frame[7] << 8) | frame[8];
        c = (frame[12] << 8) | frame[13];
        return true;
    }
}
