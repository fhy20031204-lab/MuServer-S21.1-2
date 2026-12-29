using System.Text;
using MuServer.DataServer.Handlers;

namespace MuServer.DataServer;

/// <summary>
/// 批K 台架：0x80 攻城写侧族共用行会名门（原版 0x8500000000 位图）。
/// 证据：ds_all_functions.c 的 FUN_140018700/1400189d0/140018ba0/140018d60/140018f90/1400191c0
/// 六段逐字相同的循环 —— <c>c &lt; 0x28 &amp;&amp; ((0x8500000000 &gt;&gt; (c &amp; 0x3f)) &amp; 1)</c> 命中即 return 1。
/// 掩码只置位 bit32/bit34/bit39 ⇒ 拒收 0x20 空格 / 0x22 双引号 / 0x27 单引号；名字按 C 串（首个 NUL 截止、上限 8B）。
/// </summary>
internal static class SelfTestBatchK
{
    public static void Run()
    {
        VerifyMaskCases();
        VerifyNulTruncationAndLengthCap();
        VerifyMaskBitSet();
    }

    /// <summary>审计 12 号文档 §二 B1–B5 的判定样例（空格/双引号/单引号拒，普通名放）。</summary>
    private static void VerifyMaskCases()
    {
        Assert(CSiegeWriteHandlerBase.IsValidSiegeGuildName(Ascii("GUILD")),
            "0x80 名字门: \"GUILD\" 合法（无黑名单字节）");
        Assert(!CSiegeWriteHandlerBase.IsValidSiegeGuildName(Ascii("AB CD")),
            "0x80 名字门: \"AB CD\" 非法（0x20 空格 @ index 2）");
        Assert(!CSiegeWriteHandlerBase.IsValidSiegeGuildName(Ascii("A\"B")),
            "0x80 名字门: \"A\\\"B\" 非法（0x22 双引号 @ index 1）");
        Assert(!CSiegeWriteHandlerBase.IsValidSiegeGuildName(Ascii("A'B")),
            "0x80 名字门: \"A'B\" 非法（0x27 单引号 @ index 1）");
        Assert(CSiegeWriteHandlerBase.IsValidSiegeGuildName(new byte[] { (byte)'A', 0x1F, (byte)'B' }),
            "0x80 名字门: 字节 0x1F 合法（位图未置位，原版不拒）");
        Assert(CSiegeWriteHandlerBase.IsValidSiegeGuildName(Ascii("ABCDEFGH")),
            "0x80 名字门: 8 字节无 NUL 且无黑名单字节 ⇒ 合法");
        Assert(CSiegeWriteHandlerBase.IsValidSiegeGuildName(Ascii("ABC\0 D")),
            "0x80 名字门: NUL 在 index 3 ⇒ 提前停止，后面的 0x20 不参与判定");
        Assert(CSiegeWriteHandlerBase.IsValidSiegeGuildName(ReadOnlySpan<byte>.Empty),
            "0x80 名字门: 空名字合法（原版 strlen=0 ⇒ 循环体不进，不拒）");
    }

    /// <summary>原版 9 字节缓冲 = 8B 实数据 + 第 9 字节写 0：第 8 字节之后（含 index 8）不再判定。</summary>
    private static void VerifyNulTruncationAndLengthCap()
    {
        Assert(CSiegeWriteHandlerBase.IsValidSiegeGuildName(new byte[] { (byte)'A', 0, 0x20, 0x27, 0x22 }),
            "0x80 名字门: NUL @ index 1 ⇒ 其后 0x20/0x27/0x22 全部不判");
        Assert(CSiegeWriteHandlerBase.IsValidSiegeGuildName(Ascii("ABCDEFGH ")),
            "0x80 名字门: 第 9 字节（index 8）超出 8B 缓冲 ⇒ 空格不参与判定");
    }

    /// <summary>掩码真值：0x8500000000 仅含 bit32(0x20)/bit34(0x22)/bit39(0x27)。</summary>
    private static void VerifyMaskBitSet()
    {
        Assert(!CSiegeWriteHandlerBase.IsValidSiegeGuildName(new byte[] { 0x20 }),
            "0x80 掩码: 0x20 命中 bit32");
        Assert(!CSiegeWriteHandlerBase.IsValidSiegeGuildName(new byte[] { 0x22 }),
            "0x80 掩码: 0x22 命中 bit34");
        Assert(!CSiegeWriteHandlerBase.IsValidSiegeGuildName(new byte[] { 0x27 }),
            "0x80 掩码: 0x27 命中 bit39");
        Assert(CSiegeWriteHandlerBase.IsValidSiegeGuildName(new byte[] { 0x28 }),
            "0x80 掩码: 0x28 不满足 c < 0x28 ⇒ 合法");
        Assert(CSiegeWriteHandlerBase.IsValidSiegeGuildName(new byte[] { 0x08 }) &&
               CSiegeWriteHandlerBase.IsValidSiegeGuildName(new byte[] { 0x0A }),
            "0x80 掩码: 0x08/0x0A 未置位（只拒 0x20/0x22/0x27，不额外加码）");
    }

    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("BatchK self test failed: " + message);
        }
    }
}
