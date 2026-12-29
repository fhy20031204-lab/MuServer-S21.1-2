using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// CG <c>0x4C</c> 采矿族帧层（一手：<c>sub_1404162C0</c> 的 <c>case 76LL</c> 按 <c>p_n5057[3]</c> 分派
/// <c>0 → sub_1403BD4D0</c> / <c>1 → sub_1403BDC10</c> / <c>3 → sub_1403BE2C0</c>）。
///
/// <para><b>请求形状（三支同形，12B）</b>：<c>[0]=C1 [1]=len [2]=0x4C [3]=sub</c>，
/// <c>[4..5]=自身号 u16LE</c>、<c>[6..7]=对端号 u16LE</c>、<c>[8..9]=Index u16LE</c>、
/// <c>[10]=地图 byte</c>、<c>[11]=Stage byte</c>。原生读到的最后一个字段就是 <c>[11]</c>，
/// 因此长度不足 12 的帧一律拒（原生越界读不复刻）。</para>
///
/// <para><b>回帧三条</b>（首 dword 小端展开，且 <c>byte[1] == 出帧长度实参</c> —— 这条不变量
/// 是本仓从 <c>sub_14048E280</c> 的 1,672 处调用里统计出来的，用它反推才不会把长度字节读成头码）：
/// <code>
/// 00 20B  C1 14 24 01 | self u16 | target u16 | Index u16 | map b8 | stage b8 | itemCount u32 | result u32
/// 01 14B  C1 0E 24 06 | self u16 | target u16 | Index u16 | map b8 | stage b8 | result b8 | pad b8
/// 进度 8B  C1 08 2A 00 | 剩余量 b8 | 0 | 0 | 0        （sub_1403BD4D0 扣完耐久后发）
/// </code>
/// 立即数原值：<c>19141825 = 0x012414C1</c> · <c>103026369 = 0x06240EC1</c> · <c>2754753 = 0x002A08C1</c>。
/// ⚠ 回帧头是 <c>0x24</c> / <c>0x2A</c>，<b>不是</b> <c>0x4C</c>：入包的 <c>0x4C</c> 是内部码，回帧走背包族头码。</para>
///
/// <para><b>Stage→产物号白名单</b>（<c>sub_1403A1A40</c> 全文，非"落格"）：
/// <c>0..9 ⇒ 7181/7182/7184/7190/7199/7209/7210/6159/7211/7212</c>，default <c>-1</c>。
/// 原生在给物前后各查一次：查不满 10 档 ⇒ 不给物。</para>
///
/// <para><b>结果码</b>（<c>sub_1403BD4D0</c> 的 <c>n3</c>，逐支从拒绝阶梯里抄）：
/// <c>3</c>=前置不合（表行 / 对端 Live / 图 三条之一）、<c>8</c>=对端正被别人挖、
/// <c>10</c>=<c>Change(+780) &gt;= 0</c>、<c>11</c>=空格 &lt; 40、<c>12</c>=界面字不合、
/// <c>13</c>=<c>PShopOpen(+1396)</c> 已开、<c>17</c>=Stage 与在途请求不合、
/// <b><c>18</c></b>=工具不合（槽 0 非编号 41 或耐久不够）或 <c>sub_1404AF330</c> 说「不能收物」，
/// <c>2</c>=掷点未中（挖了但没出物）、<c>0</c>=出物、<c>1</c>=出物且 Stage 到 5（这一轮完档）。
/// ⚠ 00 支的 <c>itemCount</c> 是**表行 ItemCount 的回显**，与物品是否真的落进背包无关 ——
/// 交付发生在 01 支（<c>CGMiningSuccessRecv</c> 里才调 <c>sub_1403BD2B0</c>）。</para>
/// </summary>
internal static class MiningProtocol
{
    /// <summary>入包内部码（原生 <c>case 76LL</c>；wire 经 <c>ClientCodeRemap</c> 归一后即此值）。</summary>
    internal const int Head = 0x4C;

    internal const byte SubStart = 0x00;
    internal const byte SubResult = 0x01;
    internal const byte SubFailure = 0x03;

    /// <summary>进度帧头（0x2A）—— 与磨损族 <c>BuildRepairApply</c> 同头，故这里显名，便于台架反查。</summary>
    internal const byte DurabilityNotifyHead = 0x2A;

    /// <summary>请求与三条回帧的字节长度（= 原生 <c>sub_14048E280</c> 的长度实参）。</summary>
    internal const int RequestLength = 12;
    internal const int StartReplyLength = 20;
    internal const int ResultReplyLength = 14;
    internal const int DurabilityNotifyLength = 8;

    internal const int OffSelf = 4;
    internal const int OffTarget = 6;
    internal const int OffIndex = 8;
    internal const int OffMap = 10;
    internal const int OffStage = 11;

    /// <summary>00 回帧里 <c>itemCount</c> / <c>result</c> 的位置（14B 支的 result 在 [12]）。</summary>
    internal const int StartItemCountOffset = 12;
    internal const int StartResultOffset = 16;
    internal const int ResultCodeOffset = 12;

    /// <summary>采矿工具 = 装备区槽 0（武器位）里编号 <c>41</c> 的那件；耐久取该槽 <c>float(+36)</c>。</summary>
    internal const int ToolSlot = 0;
    internal const ushort ToolItemIndex = 41;

    /// <summary>原生空格门：在 <c>64/96/128/160/192</c> 的格位域内数 <c>0xFF</c>，须 <c>&gt;= 40</c>。</summary>
    internal const int RequiredFreeCells = 40;

    /// <summary>界面字 <c>+1164</c> 的采矿态：低 2 位为占用位，<c>&amp; 0xFFC0 == 0x4C0</c> 为采矿族。</summary>
    internal const uint InterfaceFamilyMask = 0xFFC0u;
    internal const uint InterfaceFamilyPattern = 0x4C0u;

    /// <summary>成功给物支把低字整个置成 <c>0x4C1</c>；未出物支只清 bit1 再或上。</summary>
    internal const uint InterfaceMiningBusy = 0x4C1u;

    /// <summary>原生 <c>MiningIndex</c> 的空闲哨兵（<c>-1</c>），也是清场后两字段的取值口径。</summary>
    internal const int IdleMiningStage = 0;
    internal const int IdleMiningIndex = -1;

    /// <summary>Stage 到 5 时原生另发一条位置相关的收尾（<c>sub_140420A20(obj, +352, +354)</c>）。</summary>
    internal const int CompletionStage = 5;

    /// <summary><c>sub_1403A1A40</c> 的十档白名单，按下标即 Stage。</summary>
    internal static readonly int[] StageProductItemIndex =
        [7181, 7182, 7184, 7190, 7199, 7209, 7210, 6159, 7211, 7212];

    /// <summary>掷点口径：原生两次都用 <c>rand % 10000 &lt; rate</c>（主产 <c>ItemRate</c> / 加产 <c>BonusItemRate</c>）。</summary>
    internal const int RateModulus = 10000;

    /// <summary>
    /// 给物腿的末参（<c>sub_14034CF90</c> 的 a22 = 落格 <c>DG[74]</c> 的 DropType）= <b>8</b>。
    /// 一手：<c>sub_1403BD2B0</c> 三处 <c>sub_14034CF90</c> 调用的末参全是 8（同一函数里目的地固定 235）。
    /// 对照：怪物普通掉落 = 30（<c>sub_1403C1540</c>），ItemCoint 换码 = 0（<c>sub_140313F60</c>）
    /// ⇒ 这个字节是**按调用者**取的，不是全局常量，照抄错会造出一件「来源不明」的物。
    /// </summary>
    internal const byte ProductDropType = 8;

    /// <summary>解请求三支共用的公共字段；长度或自身号不合 ⇒ false（原生每支开头都是同一串门）。</summary>
    internal static bool TryReadRequest(ReadOnlySpan<byte> frame, out int self, out int target,
        out int index, out byte map, out byte stage)
    {
        self = target = index = 0;
        map = 0;
        stage = 0;
        if (frame.Length < RequestLength) return false;
        self = BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(OffSelf, 2));
        target = BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(OffTarget, 2));
        index = BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(OffIndex, 2));
        map = frame[OffMap];
        stage = frame[OffStage];
        return true;
    }

    /// <summary>00 的回帧。原生把请求里的 <c>Index/map/Stage</c> 原样回显，再带 itemCount 与结果码。</summary>
    internal static byte[] BuildStartReply(int self, int target, int index, byte map, byte stage,
        int itemCount, int result)
    {
        var frame = new byte[StartReplyLength];
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(0, 4), 19141825);
        WriteAckFields(frame, self, target, index, map, stage);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(StartItemCountOffset, 4), itemCount);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(StartResultOffset, 4), result);
        return frame;
    }

    /// <summary>01 的回帧（14B）。结果字节 3 = 成功、0 = 不合，其余字段一律回显请求。</summary>
    internal static byte[] BuildResultReply(int self, int target, int index, byte map, byte stage,
        int code)
    {
        var frame = new byte[ResultReplyLength];
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(0, 4), 103026369);
        WriteAckFields(frame, self, target, index, map, stage);
        frame[ResultCodeOffset] = (byte)code;
        return frame;
    }

    /// <summary>扣完耐久后的 8B 进度帧：<c>[4] = (int)剩余耐久</c>（原生就截成单字节，登记见 handler 注）。</summary>
    internal static byte[] BuildDurabilityNotify(float remaining)
    {
        var frame = new byte[DurabilityNotifyLength];
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(0, 4), 2754753);
        frame[4] = (byte)(int)remaining;
        return frame;
    }

    /// <summary>Stage→产物号白名单查表（<c>sub_1403A1A40</c> 的 default 是 -1 ⇒ 越界不算命中）。</summary>
    internal static bool IsLegalProduct(int itemIndex)
    {
        foreach (int legal in StageProductItemIndex)
        {
            if (legal == itemIndex) return true;
        }

        return false;
    }

    /// <summary>原生界面字门的采矿支：<c>(word &amp; 3) != 0</c> 且 <c>(word &amp; 0xFFC0) == 0x4C0</c>。</summary>
    internal static bool IsMiningInterfaceBusy(uint interfaceWord) =>
        (interfaceWord & 3u) != 0 && (interfaceWord & InterfaceFamilyMask) == InterfaceFamilyPattern;

    private static void WriteAckFields(Span<byte> frame, int self, int target, int index, byte map, byte stage)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(frame.Slice(OffSelf, 2), checked((ushort)self));
        BinaryPrimitives.WriteUInt16LittleEndian(frame.Slice(OffTarget, 2), checked((ushort)target));
        BinaryPrimitives.WriteUInt16LittleEndian(frame.Slice(OffIndex, 2), checked((ushort)index));
        frame[OffMap] = map;
        frame[OffStage] = stage;
    }

    /// <summary>可观测：把"拒了"和"没这码"分开，不把丢弃洗成静默。</summary>
    internal static int RejectedFrames;
    internal static int GrantedItems;
    internal static int RollMisses;
    internal static int UnmodelledLegs;

}
