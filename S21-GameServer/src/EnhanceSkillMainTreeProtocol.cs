using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// 强化主树 CG <c>0x7E 01</c>（原版 <c>sub_14028DD50</c>）的帧层与记录取值。
/// 0x7E 05/07 的被动树协议在 <see cref="EnhanceSkillPassiveProtocol"/>；本类是同一码族的主树腿。
/// </summary>
internal static class EnhanceSkillMainTreeProtocol
{
    public const byte CgEnhanceSkillTree = EnhanceSkillPassiveProtocol.CgEnhanceSkillTree;
    public const byte SubMainTree = EnhanceSkillPassiveProtocol.SubMainTree;

    /// <summary><c>C1 len 7E 01 [4]=Group [5..6]=Skill</c> 的最小长度。</summary>
    public const int RecvMinimumLength = 7;

    public const int ReqOffsetGroup = 4;
    public const int ReqOffsetSkill = 5;

    public const int ReplyLength = 19;
    public const byte ResultSuccess = 1;
    public const byte ResultInvalid = 4;
    public const byte ResultPointsInsufficient = 7;

    /// <summary>0x7E 01 请求解析（<paramref name="packet"/> = 含 C1 头的完整帧）。</summary>
    public static bool TryParse(
        ReadOnlySpan<byte> packet, out byte group, out ushort skill)
    {
        group = 0;
        skill = 0;
        if (packet.Length < RecvMinimumLength
            || packet[2] != CgEnhanceSkillTree
            || packet[3] != SubMainTree)
        {
            return false;
        }

        group = packet[ReqOffsetGroup];
        skill = BinaryPrimitives.ReadUInt16LittleEndian(packet[ReqOffsetSkill..]);
        return true;
    }

    /// <summary>
    /// 19B 主树回帧 <c>C1 13 7E 01</c>：<c>[4]=结果 · [5..6]=剩余点数 · [7]=Group ·
    /// [8]=新等级 · [9..10]=Index · [11..14]/[15..18]=值块 [lv]/[lv+1] 的 float 位型</c>。
    /// ★ 原版失败支的其他字段是未初始化栈字节 ⇒ 本实现清零（登记为改进）。
    /// </summary>
    public static byte[] BuildReply(
        byte result, ushort remainingPoints, byte group, byte newLevel, ushort index,
        uint valueBits, uint nextValueBits)
    {
        var frame = new byte[ReplyLength];
        frame[0] = 0xC1;
        frame[1] = ReplyLength;
        frame[2] = CgEnhanceSkillTree;
        frame[3] = SubMainTree;
        frame[4] = result;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(5, 2), remainingPoints);
        frame[7] = group;
        frame[8] = newLevel;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(9, 2), index);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(11, 4), valueBits);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(15, 4), nextValueBits);
        return frame;
    }

    /// <summary>
    /// 11B 关联通知：<c>C2 00 0B A0 20 FE 00 ⟨基础技能槽⟩ ⟨技能 LE16⟩ ⟨(-技能低字节)&amp;7⟩</c>
    /// （原版 <c>sub_14028DD50</c> LABEL_39 的 <c>v51/v52/v53/n0x52_2/v55/v56</c> 逐格照抄）。
    /// </summary>
    public static byte[] BuildRelatedNotify(int baseSkillSlot, ushort skill)
    {
        var frame = new byte[11];
        frame[0] = 0xC2;
        frame[1] = 0x00;
        frame[2] = 0x0B;
        frame[3] = 0xA0;
        frame[4] = 0x20;
        frame[5] = 0xFE;
        frame[6] = 0x00;
        frame[7] = (byte)baseSkillSlot;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(8, 2), skill);
        frame[10] = (byte)((-(sbyte)(skill & 0xFF)) & 7);
        return frame;
    }

    /// <summary>
    /// 值块第 <paramref name="oneBasedLevel"/> 级（1..40）的原始 float 位型；
    /// 对应 224B 记录的 <c>+32 + 4×(lv-1)</c>。越界/缺值 ⇒ 0（原版越界读，本仓补 0）。
    /// </summary>
    public static uint ValueBits(GameObjectEnhanceSkillTable.Definition record, int oneBasedLevel) =>
        record.TryGetValue(oneBasedLevel - 1, out float value)
            ? BitConverter.SingleToUInt32Bits(value)
            : 0u;
}
