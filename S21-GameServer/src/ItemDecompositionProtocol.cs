using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// CG <c>0x35</c> 物品分解帧层（原版分发器 <c>case 53</c> → <c>sub_1402448D0</c>）。
/// <para>请求：<c>[3]</c> = 背包槽（12..238）、<c>[4]</c> = 费用档（1 = 手动 / 2 = 自动；
/// 其余按 0 费，原版 <c>n2_1</c> 直接比较）。</para>
/// <para>回帧：<b>12B</b> <c>C1 0C 35 ⟨success⟩ ⟨resultIndex i32 LE⟩ ⟨count i32 LE⟩</c>。
/// 常量来自原版 <c>n3476673 = 3476673 = 0x00350CC1</c>；成功时 <c>HIBYTE = 1</c>，
/// 并把 <c>__PAIR64__(count, resultIndex)</c> 写在 <c>[4..11]</c>（LE 序）。失败支
/// <c>HIBYTE = 0</c> 且 8B 载荷为 0 —— 原版外层无论何因失败都发这一帧。</para>
/// <para>消耗成功另有 <b>5B</b> <c>C1 05 28 ⟨slot⟩ 01</c>（原版 <c>n1473/n40/v38</c>），
/// 由 <see cref="ItemFamilyProtocol.BuildUseSuccess"/> 构造。</para>
/// </summary>
internal static class ItemDecompositionProtocol
{
    /// <summary>内码（wire 恒等，0x35 在重映射表里是恒等项）。</summary>
    public const byte Head = 0x35;

    /// <summary>请求最短长度：C? len 0x35 slot option。</summary>
    public const int MinimumLength = 5;

    public static bool IsFrame(ReadOnlySpan<byte> frame) =>
        frame.Length > 2 && frame[2] == Head;

    public static bool TryParse(ReadOnlySpan<byte> frame, out byte slot, out byte costMode)
    {
        if (frame.Length < MinimumLength || frame[2] != Head)
        {
            slot = 0;
            costMode = 0;
            return false;
        }

        slot = frame[3];
        costMode = frame[4];
        return true;
    }

    /// <summary>12B 回帧。<paramref name="resultIndex"/> 与 <paramref name="count"/>
    /// 在失败时原版写 0（外层把 <c>v19</c> 预置 0）。</summary>
    public static byte[] BuildReply(bool success, int resultIndex, int count)
    {
        var frame = new byte[12];
        frame[0] = 0xC1;
        frame[1] = 0x0C;
        frame[2] = Head;
        frame[3] = success ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4, 4), success ? resultIndex : 0);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(8, 4), success ? count : 0);
        return frame;
    }
}