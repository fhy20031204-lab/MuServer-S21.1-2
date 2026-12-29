namespace MuServer.GameServer;

/// <summary>
/// 技能族**发送类**帧构造器（第四十轮）。
///
/// <para>★ Lua 侧形参序**由厂商脚本一手核定**（不是从 C 签名猜的）：
/// <c>LuaCalc/Skill/SkillDamageCalc.lua</c> 共 17 处 <c>GCSkillAttackSend(lpObj, SkillIndex, lpTarget, 1)</c>；
/// <c>LuaScript/Routes.lua:91</c> 一处 <c>MoveObjectTo(player, route.cityMap, route.destX, route.destY, true)</c>。
/// 官方 <c>Server_LuaAPI_Documentation.md</c> 同款：<c>MoveObjectTo(obj, map, x, y, help)</c> /
/// <c>GCSkillAttackSend(obj, skill, target...)</c>。
/// ⇒ <b><c>target</c> 是 GameObject（不是索引）</b>；C 里那个 <c>*a3</c> 解引用是 sol2 传对象指针所致。</para>
/// </summary>
internal static class SkillSendProtocol
{
    /// <summary><c>GCSkillAttackSend</c> 帧长（原版 <c>sub_140484800</c> 的 <c>sub_14048E280(…, 9)</c>）。</summary>
    public const int SkillAttackLength = 9;

    /// <summary><c>MoveObjectTo</c> 帧长（原版 <c>sub_14003F870</c> 的 <c>sub_14048E280(…, 11)</c>）。</summary>
    public const int MoveObjectToLength = 11;

    /// <summary>原版视口槽数（<c>obj+1120</c> 起 6 B/项，<c>for (i = 0; i != 75; ++i)</c>）。</summary>
    public const int ViewportSlots = 75;

    /// <summary>
    /// <c>GCSkillAttackSend</c> 9 B 帧 —— 复刻 <c>sub_140484800</c>：
    /// <code>
    /// [0..1] C3 09      ← n2499 = 2499 = 0x09C3（小端）
    /// [2]    19         ← n25 = 25
    /// [3..4] objIdx     ← *(_DWORD *)a2（施法者槽号，小端）
    /// [5..6] skillIdx   ← n59（技能号，小端）
    /// [7]    (a5&lt;&lt;7) | targetHi
    /// [8]    targetLo   ← *a3（**目标对象槽号**，小端低字节）
    /// </code>
    /// 字段顺序按原版栈序：<c>n2499 / n25 / v17(v5 低) / v16(v5 高) / n59_1 / v18(n59 高) / v20 / n0x658F_2</c>。
    /// </summary>
    public static byte[] BuildGcSkillAttack(int objectIndex, int skillIndex, int targetIndex, int flag)
    {
        var frame = new byte[SkillAttackLength];
        frame[0] = 0xC3;
        frame[1] = 0x09;
        frame[2] = 0x19;
        frame[3] = (byte)objectIndex;
        frame[4] = (byte)(objectIndex >> 8);
        frame[5] = (byte)skillIndex;
        frame[6] = (byte)(skillIndex >> 8);
        frame[7] = (byte)(((flag << 7) & 0x80) | ((targetIndex >> 8) & 0x7F));
        frame[8] = (byte)targetIndex;
        return frame;
    }

    /// <summary>
    /// <c>C1 18 37 FF</c> HP/SD 同步 24B —— 复刻 <c>sub_1402C2B10:L34-48</c>（常量 <c>0xFF3718C1</c>）：
    /// <code>
    /// [0..3]  C1 18 37 FF
    /// [4..7]  HP（int）
    /// [8]     0
    /// [12..15] SD（int）
    /// [16..19] HP（int）
    /// [20..23] SD（int）
    /// </code>
    /// 收件人 = 受影响对象<b>自己</b>（原版 <c>sub_14048E280(v10, *p_obj, …)</c>）。
    /// </summary>
    public static byte[] BuildHealthSync(int life, int shield)
    {
        var frame = new byte[24];
        frame[0] = 0xC1; frame[1] = 0x18; frame[2] = 0x37; frame[3] = 0xFF;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4), life);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(12), shield);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(16), life);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(20), shield);
        return frame;
    }

    /// <summary>
    /// <c>C1 24 F3</c> 技能伤害帧 36B —— 复刻纯构帧器 <c>sub_1402C4140:L41-68</c>：
    /// <code>
    /// [0..1]  C1 24        [2] F3
    /// [3..4]  目标 objIdx（高, 低）
    /// [5]     原版未写 ⇒ 0
    /// [6..11] 0（[10..11] 原版未写）
    /// [12..13] flags（高, 低；v428：0x02 会心 / 0x03 卓越 / 0x10·0x20 分段 / 0x80 副段）
    /// [14..19] 0
    /// [20..23] HP（int32 LE，(int)float@+252）
    /// [24..27] SD（int32 LE，+368）
    /// [28..35] 0
    /// </code>
    /// 收件人 = 施法者 + 目标（各自是玩家才发）。⚠ 与 <c>C3 09 19</c>（动画）不是一帧。
    /// </summary>
    public static byte[] BuildSkillDamageFrame(int targetIndex, ushort flags, int life, int shield)
    {
        var frame = new byte[36];
        frame[0] = 0xC1;
        frame[1] = 0x24;
        frame[2] = 0xF3;
        frame[3] = (byte)(targetIndex >> 8);
        frame[4] = (byte)targetIndex;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(12), flags);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(20), life);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(24), shield);
        return frame;
    }

    /// <summary>
    /// <c>MoveObjectTo</c> 11 B 帧 —— 复刻 <c>sub_14003F870</c>：
    /// <code>
    /// [0..3] C1 0B BF 54  ← n1421806529 = 1421806529 = 0x54BF0BC1（小端）
    /// [4..5] x (i16)      ← a3
    /// [6..7] y (i16)      ← a4
    /// [8]    map          ← n0xF4
    /// [9]    help         ← a5
    /// [10]   0            ← v19（恒 0）
    /// </code>
    /// </summary>
    public static byte[] BuildMoveObjectTo(int x, int y, int map, bool help)
    {
        var frame = new byte[MoveObjectToLength];
        frame[0] = 0xC1;
        frame[1] = 0x0B;
        frame[2] = 0xBF;
        frame[3] = 0x54;
        frame[4] = (byte)x;
        frame[5] = (byte)(x >> 8);
        frame[6] = (byte)y;
        frame[7] = (byte)(y >> 8);
        frame[8] = (byte)map;
        frame[9] = help ? (byte)1 : (byte)0;
        frame[10] = 0x00;
        return frame;
    }
}
