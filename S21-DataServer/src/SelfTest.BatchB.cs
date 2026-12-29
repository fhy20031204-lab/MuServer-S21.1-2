using System.Buffers.Binary;
using System.Text;
using MuServer.DataServer.Handlers;

namespace MuServer.DataServer;

/// <summary>
/// 批 B（迷宫 0x77）台架：
/// ① P0-2 <see cref="LabyrinthSettlement.ShouldStopAfterReset"/> —— PlayType==1 整函数 no-op；
/// ② P1-5 <see cref="LabyrinthRewardClaim.BuildClaimFrame"/> —— 44B 领取帧逐字节布局。
/// </summary>
internal static class SelfTestBatchB
{
    public static void Run()
    {
        VerifyShouldStopAfterReset();
        VerifyClaimFrame();
    }

    /// <summary>
    /// 伪码 <c>ds_all_functions.c:54795-54797</c>：DELETE 之后、升降级之前
    /// <c>if (*(int *)(param_2 + 0x20) == 1) return;</c>（<c>param_2+0x20</c> = LeaguePlayType）。
    /// </summary>
    private static void VerifyShouldStopAfterReset()
    {
        Assert(LabyrinthSettlement.ShouldStopAfterReset(Request(1)),
            "0x77/09: PlayType=1 ⇒ 提前 return（整函数 no-op，不写状态行）");
        Assert(!LabyrinthSettlement.ShouldStopAfterReset(Request(0)),
            "0x77/09: PlayType=0 ⇒ 继续（赛季重置 + 升降级）");
        Assert(!LabyrinthSettlement.ShouldStopAfterReset(Request(2)),
            "0x77/09: PlayType=2 ⇒ 继续（发奖）");
        Assert(!LabyrinthSettlement.ShouldStopAfterReset(Request(3)),
            "0x77/09: PlayType=3 ⇒ 继续（原版只拦 1）");
    }

    /// <summary>伪码 <c>FUN_1400557e0</c>（<c>ds_all_functions.c:55364-55480</c>）的 44B 帧。</summary>
    private static void VerifyClaimFrame()
    {
        const int echo = 0x11223344;
        const string date = "2026-10-19 12:34:56";   // 恰好 19 字符

        byte[] ok = LabyrinthRewardClaim.BuildClaimFrame(echo, 0, 3, date);
        Assert(ok.Length == 44, "0x77/10: 定长 44B");
        Assert(ok[0] == 0x38 && ok[5] == 0xF9 && ok[6] == 0x10 && ok[7] == 0 && ok[8] == 0x77 && ok[9] == 0,
            "0x77/10: 头 38 / F9 / sub 10 / tag 0 / head 77 / 0");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(ok.AsSpan(1, 4)) == 44, "0x77/10: [1..4]=44");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(ok.AsSpan(12, 4)) == echo,
            "0x77/10: [12..15]=echo（req[32..35]）");
        Assert(ok[16] == 0, "0x77/10: [16]=status 0（成功）");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(ok.AsSpan(20, 4)) == 3, "0x77/10: [20..23]=LeagueType");
        Assert(ok.AsSpan(24, 19).SequenceEqual(Encoding.ASCII.GetBytes(date)),
            "0x77/10: [24..42]=RewardDate 前 19 字符");
        Assert(ok[43] == 0, "0x77/10: [43]=NUL（20B 定宽补齐）");
        Assert(ok.AsSpan(10, 2).IndexOfAnyExcept((byte)0) < 0, "0x77/10: [10..11] 清零（原版栈残留，有意漂移）");
        Assert(ok.AsSpan(17, 3).IndexOfAnyExcept((byte)0) < 0, "0x77/10: [17..19] 清零（原版栈残留，有意漂移）");

        // 超长日期只复制 19 字符，余下 20B 区全 0（strncpy_s(dst,0x14,src,0x13) 语义）。
        byte[] truncated = LabyrinthRewardClaim.BuildClaimFrame(echo, 0, -1, "2026-10-19 12:34:56.987");
        Assert(truncated.AsSpan(24, 19).SequenceEqual(Encoding.ASCII.GetBytes(date)) && truncated[43] == 0,
            "0x77/10: RewardDate 截断到 19 字符 + NUL");

        // status=1（SELECT 失败）/ status=2（格雷莫里箱满）：原版 LeagueType/日期为栈残留，
        // 本实现固定 -1 / 空 ⇒ [20..23]=FF、[24..43] 全 0。
        foreach (byte status in new byte[] { 1, 2 })
        {
            byte[] err = LabyrinthRewardClaim.BuildClaimFrame(echo, status, -1, string.Empty);
            Assert(err[16] == status, $"0x77/10: [16]=status {status}");
            Assert(BinaryPrimitives.ReadInt32LittleEndian(err.AsSpan(20, 4)) == -1,
                $"0x77/10: status {status} 的 [20..23]=-1（原版栈残留，有意归一化）");
            Assert(err.AsSpan(24, 20).IndexOfAnyExcept((byte)0) < 0,
                $"0x77/10: status {status} 的 [24..43] 全 0");
        }

        Assert(LabyrinthRewardClaim.GremoryCaseCapacity == 0x22,
            "0x77/10: 容量门阈值 = 0x22（count > 34 才拒绝）");
    }

    private static LabyrinthSettlement.Request Request(int playType)
        => new(2026, 10, 19, 5, 3, playType, 7);

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("Self test (batch B) failed: " + message);
        }
    }
}
