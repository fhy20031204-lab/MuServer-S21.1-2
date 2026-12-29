using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// S21 <b>强化技能树 / 被动树装载回帧</b> —— 原版 <c>CEnhanceSkillTree::DGEnhanceSkillTreeRecv</c>
/// （<c>sub_14028F1A0</c>，185 行伪码）。<b>这是 <c>EnhancePassivePoints</c> 的唯一生产者</b>：
/// 本仓此前只在台架里手工赋值 ⇒ 生产上被动树点数恒 0、0x7E/05 恒判「点数不足」（G-06/20/26 ③）。
///
/// <para><b>帧形（DG 方向，与洗点/角色族同款 DEVS 头）</b>：</para>
/// <list type="bullet">
/// <item><c>[0x0A]</c> u16 会话号（<c>&lt; 0x6590</c>）· <c>[0x0C]</c> 账号串 · <c>[0x18]</c> i64 句柄
/// （<c>-2</c> 通配）—— 四段校验与 <see cref="ItemCointFlow.IsReplySessionValid"/> 同形。</item>
/// <item><c>[0x2C]</c> i32 <b>被动树可用点数池</b>（原版 <c>obj+4372</c> ← <c>raw+44</c>）。</item>
/// <item><c>[0x30]</c> 起 <b>120 × 4B</b> 强化技能记录（原版 <c>obj+4376</c> 数组）。</item>
/// <item><c>[0x210]</c> 起 <b>40 × 4B</b> 被动技能记录（原版 <c>obj+4384</c> 数组）。</item>
/// </list>
///
/// <para><b>记录 4 字节（顺序由原版日志串坐实）</b>：<c>{ u8 indexLow, u8 level, u8 indexHigh, u8 group }</c>
/// —— 写者 <c>sub_140464BA0</c> / <c>sub_140464EB0</c> 的失败日志是
/// <c>… error index:%d,level:%d,group:%d</c>，实参序 = <c>(key, a4, a5)</c> =
/// <c>(indexLow | indexHigh&lt;&lt;8, rec[1], rec[3])</c>。
/// 键 <c>indexLow | indexHigh&lt;&lt;8 == 0xFFFF</c> ⇒ 空槽（原版写 <c>-1</c>）。
/// ★ 原版对「<c>indexLow == 0xFF</c> 且 <c>indexHigh == 0</c>」有特判：把 indexHigh 当 <c>0xFF</c>
/// （即 <c>0xFFFF</c> ⇒ 空槽），本类照抄。</para>
///
/// <para><b>★ 未取证边界（不伪造）</b>：① 32B 槽的其余字段（<c>+8/+10/+14/+16/+20</c>）由
/// <c>sub_140464BA0</c> / <c>sub_140464EB0</c> 写，本类只落 <c>{SkillIndex, Level, Group}</c>，
/// <c>MatchIndex</c>/<c>DefinitionMarker</c> 保持既有初值；② 装载后的三段收尾
/// <c>sub_1404018B0</c>（<c>+228</c> 旗重建，本仓已有等价物）· <c>sub_14028EBC0</c> · <c>sub_14028EE90</c>
/// 后两者未建模，只登记。</para>
/// </summary>
internal static class EnhanceSkillTreeProtocol
{
    /// <summary>DG 帧标识（与 <see cref="GameProtocol"/> 同源）。</summary>
    public const byte DgHead = 0x0D;
    public const byte SubEnhanceSkillTree = 0x31;

    public const int FrameMinLength = 0x2B0;      // 528 + 40*4 = 688
    public const int OffsetSession = 0x0A;
    public const int OffsetAccount = 0x0C;
    public const int OffsetHandle = 0x18;
    public const int OffsetPoints = 0x2C;
    public const int OffsetEnhanceRecords = 0x30;   // 120 × 4B
    public const int OffsetPassiveRecords = 0x210;  // 40 × 4B
    public const int EnhanceRecordCount = 120;
    public const int PassiveRecordCount = 40;
    public const int RecordSize = 4;
    public const int SessionCeiling = 0x6590;

    /// <summary>一条 4B 记录解出的三个已证字段。</summary>
    public readonly record struct Record(int SkillIndex, int Level, int Group)
    {
        /// <summary>空槽（键 0xFFFF）。</summary>
        public bool IsEmpty => SkillIndex < 0;
    }

    /// <summary>回帧视图：头字段 + 两段记录（长度恒为 120 / 40，空槽保留）。</summary>
    public sealed record Reply(
        ushort Session, string Account, long Handle, int Points,
        IReadOnlyList<Record> Enhance, IReadOnlyList<Record> Passive);

    /// <summary>是否为本链路：<c>[0]==0x38</c> ∧ <c>[6]==0x31</c> ∧ <c>[8]==0x0D</c>。</summary>
    public static bool IsEnhanceSkillTreeReply(ReadOnlySpan<byte> frame)
    {
        return frame.Length >= GameProtocol.DevsHeaderLength
            && frame[0] == GameProtocol.DevsMarker
            && frame[6] == SubEnhanceSkillTree
            && frame[8] == DgHead;
    }

    /// <summary>解析回帧；过短或标识不符返回 false。</summary>
    public static bool TryParseReply(ReadOnlySpan<byte> frame, out Reply reply)
    {
        reply = null!;
        if (frame.Length < FrameMinLength || !IsEnhanceSkillTreeReply(frame))
        {
            return false;
        }

        reply = new Reply(
            BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(OffsetSession, 2)),
            GameProtocol.ReadFixedString(frame.Slice(OffsetAccount, 11)),
            BinaryPrimitives.ReadInt64LittleEndian(frame.Slice(OffsetHandle, 8)),
            BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(OffsetPoints, 4)),
            ReadRecords(frame, OffsetEnhanceRecords, EnhanceRecordCount),
            ReadRecords(frame, OffsetPassiveRecords, PassiveRecordCount));
        return true;
    }

    /// <summary>
    /// 单条记录解码 —— 照抄 <c>sub_14028F1A0</c> 的 <c>v11/v13/v14</c> 三行：
    /// <c>indexLow==0xFF ∧ indexHigh==0 ⇒ indexHigh=0xFF</c>；键 <c>0xFFFF</c> ⇒ 空槽 <c>-1</c>。
    /// </summary>
    public static Record DecodeRecord(ReadOnlySpan<byte> record)
    {
        int indexLow = record[0];
        int level = record[1];
        int indexHigh = record[2];
        int group = record[3];
        if (indexLow == 0xFF && indexHigh == 0)
        {
            indexHigh = 0xFF;
        }

        int key = indexLow | (indexHigh << 8);
        return key == 0xFFFF ? new Record(-1, 0, 0) : new Record(key, level, group);
    }

    private static Record[] ReadRecords(ReadOnlySpan<byte> frame, int offset, int count)
    {
        var rows = new Record[count];
        for (int i = 0; i < count; ++i)
        {
            rows[i] = DecodeRecord(frame.Slice(offset + (i * RecordSize), RecordSize));
        }

        return rows;
    }
}
