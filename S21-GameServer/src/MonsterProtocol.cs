using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>S21 0x1404B86D0 ordinary monster/NPC appearance, with zeroed native stack padding.</summary>
internal static class MonsterProtocol
{
    public const byte AttackCode = 0xDF; // wire 0x43 after ClientCodeRemap

    public static byte[] BuildDamage(
        int target,
        int damage,
        int life,
        int shield = 0,
        byte a3 = 0,
        ushort kind = 0,
        int n65000 = 0,
        byte a7 = 0)
    {
        // 0x14041F7C0 in GameServer_pseudo/shard_016.json builds a 36-byte
        // stack frame. Native gaps are unwritten; this builder normalizes them to zero.
        var frame = new byte[36];
        frame[0] = 0xC1; frame[1] = 36; frame[2] = 0xF3;
        frame[3] = (byte)((a3 << 7) | ((target >> 8) & 0xFF));
        frame[4] = (byte)target;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(8), damage);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(12), kind);
        ushort value16 = n65000 > 65000 ? (ushort)65000 : (ushort)n65000;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(14), value16);
        frame[16] = a7;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(20), life);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(24), shield);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(28), damage);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(32), n65000);
        return frame;
    }

    /// <summary>
    /// 0xDF 当前无技能、无元素扩展的基础物理子集；对应 shard_012.json:0x1402BD460
    /// 的基础伤害尾部，经 shard_016.json:0x140409170 转发到 0x14041F7C0。
    /// </summary>
    public static byte[] BuildBasicDamage(
        int target,
        int damage,
        int life,
        int shield = 0,
        int elementalPattern = 0)
        => BuildDamage(
            target,
            damage,
            life,
            shield,
            a3: 0,
            kind: damage > 0 && elementalPattern != 2 ? (ushort)4 : (ushort)0,
            n65000: 0,
            a7: 0);

    public static byte[] BuildDeath(int victim, int attacker)
        => [0xC1, 9, 0x17, (byte)(victim >> 8), (byte)victim, 0, 0, (byte)(attacker >> 8), (byte)attacker];

    public static byte[] BuildAction(int actor, int target, byte direction, byte action)
        => [0xC1, 9, 0xC5, (byte)(actor >> 8), (byte)actor, direction, action, (byte)(target >> 8), (byte)target];

    public static byte[] BuildAppearance(GameObject entity)
    {
        var effects = new List<byte[]>();
        for (int slot = 0; slot < GameObject.EffectSlotCount; slot++)
        {
            byte[] raw = entity.EffectSlotRaw(slot);
            if (BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(8)) == ushort.MaxValue || raw[35] == 1) { continue; }
            var effect = new byte[8];
            raw.AsSpan(8, 2).CopyTo(effect);
            raw.AsSpan(19, 4).CopyTo(effect.AsSpan(4));
            effects.Add(effect);
        }
        var frame = new byte[33 + 8 * effects.Count];
        frame[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(1), (ushort)frame.Length);
        frame[3] = 0x13; frame[4] = 1;
        Span<byte> p = frame.AsSpan(5);
        p[0] = (byte)(entity.Index >> 8); p[1] = (byte)entity.Index;
        int state = Read(entity, "State"), cls = Read(entity, "Class");
        if (state == 1) { p[0] |= 0x80; }
        if ((state == 1 || (state == 2 && cls is >= 709 and <= 712)) && RawByte(entity, 560) != 0)
        { p[0] |= 0x40; }
        BinaryPrimitives.WriteUInt16BigEndian(p[2..], (ushort)cls);
        p[4] = (byte)Read(entity, "X"); p[5] = (byte)Read(entity, "Y");
        p[6] = (byte)Read(entity, "TX"); p[7] = (byte)Read(entity, "TY");
        p[8] = (byte)((RawByte(entity, 344) & 15) | (Read(entity, "Dir") << 4));
        p[9] = RawByte(entity, 944); p[10] = RawByte(entity, 3112); p[11] = RawByte(entity, 3116);
        GameObjectStorage.TryGetI32(entity, 3124, out int flag);
        BinaryPrimitives.WriteUInt16BigEndian(p[12..], (ushort)flag);
        p[14] = RawByte(entity, 3268); p[15] = RawByte(entity, 976);
        BinaryPrimitives.WriteUInt16BigEndian(p[16..], (ushort)Read(entity, "Level"));
        // Native byte order at Src[18..25] is 24,8,16,0, not conventional BE32.
        WriteLife(p[18..], Read(entity, "MaxLife") + Read(entity, "AddLife"));
        WriteLife(p[22..], Read(entity, "Life"));
        p[26] = (byte)effects.Count;
        for (int i = 0; i < effects.Count; i++) { effects[i].CopyTo(p[(28 + 8 * i)..]); }
        return frame; // p[27], effect[2..3]: native unwritten bytes normalized to zero.
    }

    internal static int Read(GameObject entity, string name)
        => entity.TryGet(name, out object? value) ? (int)Convert.ToDouble(value) : 0;

    /// <summary>浮点读法 —— 给 <c>Kind.F32</c> 的属性用（如 <c>obj+252{Life}</c> / <c>obj+256{MaxLife}</c>）。
    /// 与 <see cref="Read"/> 同一入口，只是不收成 int ⇒ 自动机型 4/5 的原式是浮点比较，
    /// 先截成整数会把「阈值 300 vs 血量 299.6」这类边界掷错。</summary>
    internal static float ReadFloat(GameObject entity, string name)
        => entity.TryGet(name, out object? value) ? Convert.ToSingle(value) : 0f;
    private static byte RawByte(GameObject entity, int offset)
        => GameObjectStorage.TryGetU8(entity, offset, out byte value) ? value : (byte)0;
    private static void WriteLife(Span<byte> p, int value)
    { p[0] = (byte)(value >> 24); p[1] = (byte)(value >> 8); p[2] = (byte)(value >> 16); p[3] = (byte)value; }
}
