using System.Buffers.Binary;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// Fixed offsets shared by the 0x04 select reply and 0x30 save request.
/// Reply-side evidence is the CONSUMER, GS <c>sub_140405210</c> (the 9152B select-reply
/// loader), which reads <c>a2+9132</c> as DWORD, <c>a2+9136</c>/<c>a2+9137</c> as BYTE
/// and <c>a2+9144</c> as QWORD. Those literals do NOT appear in DS <c>sub_1400210D0</c>
/// (its only 9000-range literal is the 9152 length; the buffer is filled by a generic
/// column-list writer), so citing the DS side here would be unverifiable.
/// Save-request side: <c>sub_1400239D0</c> reads the tail unconditionally at
/// 9084/9088/9089; only InventoryCoint@7408 sits behind feature 45.
/// </summary>
internal static class CharacterSaveLayout
{
    public const int SaveRequestLength = MuServer.Protocol.CharacterWireLayout.SaveLength;

    /// <summary>
    /// 本实现对 0x30 保存帧的**消费下界** = 最后被读字节 <c>GiantMountStatus@9089</c> + 1 = 9090。
    /// 它不等于原版声明帧长（<see cref="SaveRequestLength"/> = 9092，GS <c>sub_14034D990</c>
    /// <c>Size = 9092</c>）：原版多出的 <c>[9090..9091]</c> 在 DS 侧无任何读取点
    /// （全 DS 码段 9000..9400 只有 <c>sub_1400210D0</c> 的 9152 一个立即数 ⇒ 保存路径没有长度门）。
    /// 拒收门按本下界判，才能同时收下原版 9092 帧与只到 9090 的等价帧，而拒掉真正截断的坏帧。
    /// </summary>
    public const int SaveConsumeLowerBound = GiantMountStatusRequestOffset + 1;

    public const int SelectReplyLength = MuServer.Protocol.CharacterWireLayout.SelectLength;
    public const int LastGateRequestOffset = 9084;
    public const int GiantMountTypeRequestOffset = 9088;
    public const int GiantMountStatusRequestOffset = 9089;
    public const int LastGateReplyOffset = MuServer.Protocol.CharacterWireLayout.LastGate;
    public const int GiantMountTypeReplyOffset = 9136;
    public const int GiantMountStatusReplyOffset = 9137;

    /// <summary>选角回帧 [7440]：角色所属公会在 0x28 map A 里有寻队登记（原版 v189）。</summary>
    public const int PartyMatchingGuildReplyOffset = 7440;

    /// <summary>选角回帧 [7444]：无公会角色自身在 0x28 map B 里有寻队登记（原版 v190）。</summary>
    public const int PartyMatchingCharReplyOffset = 7444;

    /// <summary>
    /// 原版 <c>sub_1400210D0</c> :960-970 的两支互斥旗标（栈槽 v189/v190 即回帧 7440/7444，
    /// 换算 reply = 栈地址 − 0x80，与 <c>ExtWarehouse@7421</c>、<c>EnhanceReset@7436</c> 同源）：
    /// 命中公会（<c>sub_140048A20</c> 扫公会表成员区）⇒ 只查 map A（<c>sub_14004A7C0</c>）写 [7440]、
    /// [7444] 归 0；否则 ⇒ 只查 map B（<c>sub_14004B090</c>）写 [7444]、[7440] 归 0。
    /// 两槽都是 4B 存的 <c>(unsigned __int8)</c> 结果，故只会是 0/1。
    /// </summary>
    public static void WritePartyMatchingFlags(Span<byte> reply, bool hasGuild, bool guildRegistered, bool characterRegistered)
    {
        if (reply.Length < PartyMatchingCharReplyOffset + 4)
            throw new ArgumentException("Select reply too short for the party-matching slots.", nameof(reply));

        if (hasGuild)
        {
            BinaryPrimitives.WriteInt32LittleEndian(reply.Slice(PartyMatchingGuildReplyOffset, 4), guildRegistered ? 1 : 0);
            BinaryPrimitives.WriteInt32LittleEndian(reply.Slice(PartyMatchingCharReplyOffset, 4), 0);
        }
        else
        {
            BinaryPrimitives.WriteInt32LittleEndian(reply.Slice(PartyMatchingGuildReplyOffset, 4), 0);
            BinaryPrimitives.WriteInt32LittleEndian(reply.Slice(PartyMatchingCharReplyOffset, 4), characterRegistered ? 1 : 0);
        }
    }

    internal readonly record struct SaveTail(int LastGateIndex, byte GiantMountType, byte GiantMountStatus);

    /// <summary>
    /// ★ 2026-10-25（P1-7）：调用方 <c>CCharacterSaveHandler</c> 已有**完整帧长度门**
    /// （<see cref="CCharacterSaveHandler.IsCompleteSaveFrame"/>，不足 9090B 拒收不写库），
    /// 故本方法的越界分支在生产路径上不可达 —— 保留只为台架/防御（短帧 ⇒ 尾段字段 0）。
    /// <para>历史：2026-10-24（P1-14，G1）曾以「原版无长度门」为由把短帧从「整包丢弃」改成
    /// 「字段级零填充照常入库」；27 册 P1-7 复核判定该取向会把截断/坏帧的 Inventory/MagicList/
    /// Life… 整行写空（比丢档更坏）⇒ 回改长度门 + 拒收/WARN，本注释即订正记录。</para>
    /// </summary>
    public static bool TryReadSaveTail(ReadOnlySpan<byte> request, out SaveTail tail)
    {
        tail = new SaveTail(
            request.Length >= LastGateRequestOffset + 4
                ? BinaryPrimitives.ReadInt32LittleEndian(request.Slice(LastGateRequestOffset, 4))
                : 0,
            request.Length > GiantMountTypeRequestOffset ? request[GiantMountTypeRequestOffset] : (byte)0,
            request.Length > GiantMountStatusRequestOffset ? request[GiantMountStatusRequestOffset] : (byte)0);
        return true;
    }

    /// <summary>Write the scalar tail at the offsets consumed by the original GS loader.</summary>
    public static void WriteSelectTail(Span<byte> reply, int lastGateIndex, byte giantMountType, byte giantMountStatus)
    {
        if (reply.Length < SelectReplyLength)
            throw new ArgumentException($"Select reply must be at least {SelectReplyLength} bytes.", nameof(reply));

        BinaryPrimitives.WriteInt32LittleEndian(reply.Slice(LastGateReplyOffset, 4), lastGateIndex);
        reply[GiantMountTypeReplyOffset] = giantMountType;
        reply[GiantMountStatusReplyOffset] = giantMountStatus;
    }
}
