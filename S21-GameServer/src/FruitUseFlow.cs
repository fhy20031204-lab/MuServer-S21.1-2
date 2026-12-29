using System.Buffers.Binary;
using System.Globalization;

namespace MuServer.GameServer;

// sub_14033B130: 16 rows, 48 bytes each, duplicate classes overwrite.
internal sealed class DefaultClassInfoTable
{
    private readonly float[][] _rows = Enumerable.Range(0, 16).Select(_ => new float[12]).ToArray();
    internal int Count { get; private set; }
    internal int BaseStat(int classCode, int stat) => (uint)classCode < 16 && (uint)stat < 5
        ? (int)_rows[classCode][stat + 1] : 0;

    /// <summary>
    /// 行内第 10 个 dword（<c>dword_140BBA3B0[12*Class]</c>）—— <c>obj+332 VitalityToLife</c>。
    /// <para>一手：建表写者 <c>sub_14033B130</c> 对 k=0..5 做 <c>(int)(float)</c> 截断，对 k=6..11
    /// <b>原样拷位模式</b> ⇒ 本列是 <b>F32</b>，不能按整型读；装载器 <c>sub_140405210</c> 行
    /// 2810/2811 也是直接把位模式搬进 obj（<c>p[83]/p[84]</c>）。</para>
    /// <para>越界职业回落 <b>-1f</b>：构造器 <c>sub_14001AC80</c> 行 93 用一条 QWORD <c>-1</c>
    /// 预置 332..339，未装载位模式是 NaN 而不是 0。</para>
    /// </summary>
    internal float VitalityToLife(int classCode) => (uint)classCode < 16 && Count > 0
        ? _rows[classCode][10] : -1f;

    /// <summary>行内第 11 个 dword（<c>dword_140BBA3B4[2*6*Class]</c>）—— <c>obj+336 EnergyToMana</c>；口径同左。</summary>
    internal float EnergyToMana(int classCode) => (uint)classCode < 16 && Count > 0
        ? _rows[classCode][11] : -1f;

    internal static DefaultClassInfoTable Parse(string text)
    {
        var table = new DefaultClassInfoTable();
        var tokens = text.Split('\n').SelectMany(line =>
            MemScriptTableReader.Tokenize(MemScriptTableReader.StripComment(line))).ToArray();
        var seen = new HashSet<int>();
        for (int pos = 0; pos < tokens.Length; pos += 12)
        {
            if (tokens[pos].Text == "end") break;
            if (tokens.Length - pos < 12) throw new InvalidDataException("DefaultClassInfo: incomplete row");
            var row = new float[12];
            for (int i = 0; i < 12; i++)
                row[i] = tokens[pos + i].Text == "*" ? -1
                    : float.Parse(tokens[pos + i].Text, CultureInfo.InvariantCulture);
            int classCode = (int)row[0];
            if ((uint)classCode >= 16) continue;
            table._rows[classCode] = row;
            seen.Add(classCode);
        }
        table.Count = seen.Count;
        return table;
    }

    internal static DefaultClassInfoTable Load(string path, ServerLog log)
    {
        try
        {
            var table = Parse(File.ReadAllText(path));
            log.Info($"[DefaultClassInfo] loaded {table.Count} classes from {path}");
            return table;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or OverflowException)
        {
            log.Warn($"[DefaultClassInfo] unavailable: {e.Message}");
            return new();
        }
    }
}

// sub_14035D4E0 / sub_14035D8C0. Caller owns ActionSync and the entry gates.
internal static class FruitUseFlow
{
    internal const int ItemIndex = 6671;
    internal readonly record struct Result(byte[] Reply, bool Consume, bool Changed);

    internal static Result Execute(CharacterAttributes attrs, ItemSlot[] inventory, int itemLevel,
        bool subtract, int accountLevel, GameServerConfig config, DefaultClassInfoTable defaults,
        Random? random = null)
    {
        int stat = itemLevel < 4 ? 3 - itemLevel : itemLevel;
        Result Reject(byte reason) => new(BuildReply(attrs, reason), false, false);
        if (attrs.Level < 10 || stat == 4 && attrs.Class != 4)
            return Reject(subtract ? (byte)5 : (byte)2);
        for (int i = 0; i < 12; i++)
            if (!inventory[i].IsEmpty) return Reject(16);
        int maximum = FruitMaxPoints.Lookup(attrs.Class, attrs.Level);
        int used = subtract ? attrs.FruitSubPoint : attrs.FruitAddPoint;
        if (used >= maximum) return Reject(37);
        if ((uint)stat >= 5) return Reject(subtract ? (byte)38 : (byte)33);
        int al = Math.Clamp(accountLevel, 0, 3);
        int bound = subtract ? defaults.BaseStat(attrs.Class, stat) : config.MaxStatPoints[al];
        if (subtract ? attrs.Base[stat] <= bound : attrs.Base[stat] >= bound)
            return Reject(subtract ? (byte)38 : (byte)33);

        int rate = SuccessRate(used, maximum);
        int configuredRate = (subtract ? config.FruitSubSuccessRates : config.FruitAddSuccessRates)[al];
        if (configuredRate != -1) rate = configuredRate;
        random ??= Random.Shared;
        if (random.Next(100) >= rate)
            return new(BuildReply(attrs, subtract ? (byte)4 : (byte)1), true, false);
        int min = subtract ? config.FruitSubPointMin : config.FruitAddPointMin;
        int max = subtract ? config.FruitSubPointMax : config.FruitAddPointMax;
        // Invalid deployment ranges cannot be used as a random modulus.
        if (min < 0 || max < min || max == int.MaxValue)
            return Reject(subtract ? (byte)38 : (byte)33);
        int amount = Math.Min(random.Next(min, max + 1), maximum - used);
        amount = Math.Min(amount, subtract ? attrs.Base[stat] - bound : bound - attrs.Base[stat]);
        if (subtract)
        {
            attrs.Base[stat] -= amount;
            attrs.LevelUpPoints = unchecked(attrs.LevelUpPoints + amount);
            attrs.FruitSubPoint = unchecked((ushort)(used + amount));
        }
        else
        {
            attrs.Base[stat] += amount;
            attrs.FruitAddPoint = unchecked((ushort)(used + amount));
        }
        return new(BuildReply(attrs, subtract ? (byte)3 : (byte)0, itemLevel, amount), true, true);
    }

    internal static int SuccessRate(int used, int maximum)
    {
        if (used <= 10) return 100;
        int excess = used - 10;
        if (excess < 10 * maximum / 100) return 70;
        if (excess < 30 * maximum / 100) return 60;
        if (excess < 50 * maximum / 100) return 50;
        return excess < 80 * maximum / 100 ? 40 : 30;
    }

    // Native failure frames leave the unused stack payload unspecified; use zeroes.
    private static byte[] BuildReply(CharacterAttributes attrs, byte reason, int itemLevel = 0, int amount = 0)
    {
        var frame = new byte[36];
        frame[0] = 0xC1; frame[1] = 36; frame[2] = 0x2C; frame[3] = reason;
        if (reason is not (0 or 3)) return frame;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4), unchecked((ushort)amount));
        frame[6] = (byte)itemLevel;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(8), amount);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(12), attrs.LevelUpPoints);
        for (int i = 0; i < 5; i++)
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(16 + 4 * i), attrs.Total(i));
        return frame;
    }
}
