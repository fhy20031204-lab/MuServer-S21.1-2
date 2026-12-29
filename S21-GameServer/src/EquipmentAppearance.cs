namespace MuServer.GameServer;

/// <summary>
/// 装备外观（GS 侧）—— 复刻原版角色列表回帧 40B 记录的 <c>[15..33]</c>。
///
/// <para><b>取证（2026-09-17，IDA MCP :13338 反汇编级）</b></para>
///
/// <para><b>1. 数据源：DS 96B 记录</b>（布局经 DA 侧 <c>sub_14001F380</c> 与
/// GS 侧 <c>sub_1403469C0</c> 双向核对）：</para>
/// <code>
/// [0]槽位 [1..11]名 [12..13]cLevel+MasterLevel [14]Class [15]CtlCode
/// [16..75] 装备 12 槽 × 5B   ← 本文件的主要输入
/// [76]G_Status [90]PkLevel [94]coreItemLevel
/// </code>
/// <para>GS 侧的取址是 <c>*(_BYTE*)(v19 + 64 + 5j)</c>，而 <c>v19 = DG帧基址 + 96i</c>
/// ⇒ 记录基址 = <c>v19 + 48</c>（DEVS 48B 头）⇒ 该式等价于 <c>记录[16 + 5j]</c>。</para>
///
/// <para><b>2. 槽索引语义</b>（由 <c>[rsp+110h]</c> 处的 12×u16 数组的位置反推）：
/// 0=右手 1=左手 2=头盔 3=铠甲 4=腿甲 5=护手 6=靴 7=翅膀 8=宠物/护卫
/// 9=?(未使用) 10=戒指1 11=戒指2。</para>
///
/// <para><b>3. 槽位解码</b>（5B：b0..b4）：</para>
/// <code>
/// 哨兵（空槽）: b0==0xFF &amp;&amp; (sbyte)b2 &lt; 0 &amp;&amp; (b4 &amp; 0xF0) == 0xF0
///   → 槽 0/1 记 -1；槽 2..11 记 511
/// 非空: full = b0 + ((b2 &amp; 0x80) &lt;&lt; 1) + ((b4 &amp; 0xF0) &lt;&lt; 5) + ((b4 &amp; 1) &lt;&lt; 13)
///   → 槽 0/1 记 full；槽 2..11 记 full &amp; 0x1FF
/// </code>
/// <para>（原式 <c>b0 + 2*((b2&amp;0x80) + 16*((b4&amp;0xF0) + ((b4&amp;1)&lt;&lt;8)))</c> 的等价展开。）</para>
///
/// <para><b>4. 已实装范围与已知缺口</b>：<c>[15..33]</c> 全部字节已按原版逐条移植
/// （见 <see cref="WriteRecord"/>），<b>唯一例外是 <c>[38]</c></b> —— 原版取自
/// 物品属性红黑树（<c>dword_142C43B88</c>，136-dword 步长 + 树查找），
/// 属运行时配置数据，静态读全 0，**本部署无法离线还原 ⇒ 保留 0**。
/// 另：<see cref="ItemAppearance.Lookup"/> 的兜底表 <c>dword_140BBA128</c>
/// 同为运行时数据（静态全 0）⇒ 未命中时返回 0，与原版「表未命中即 0」同形。</para>
/// </summary>
internal static class EquipmentAppearance
{
    /// <summary>装备槽数（原版 12，记录内 [16..75]）。</summary>
    public const int SlotCount = 12;

    /// <summary>每槽字节数（原版 5）。</summary>
    public const int SlotStride = 5;

    /// <summary>12 槽在 DS 96B 记录内的起始偏移。</summary>
    public const int SlotsOffset = 16;

    /// <summary>哨兵值：空槽（槽 2..11）。</summary>
    public const int SentinelEmpty = 511;

    /// <summary>哨兵值：空槽（槽 0/1，右手/左手）。</summary>
    public const int SentinelEmptyCore = -1;

    /// <summary>翅膀槽下标。</summary>
    public const int SlotWings = 7;

    /// <summary>宠物/护卫槽下标。</summary>
    public const int SlotPet = 8;

    /// <summary>戒指槽下标。</summary>
    public const int SlotRing1 = 10;
    public const int SlotRing2 = 11;

    /// <summary>原版 <c>if (n10757 == 10757) n102 = 102</c> 的魔术常量。</summary>
    public const int WingsCodeOverride = 10757;

    /// <summary>
    /// 解出 12 个装备槽的「外观码」。数组下标 = 槽号。
    /// </summary>
    /// <param name="record96">DS 回包里的一条 96B 记录（长度须 ≥ 96）。</param>
    public static int[] DecodeSlots(ReadOnlySpan<byte> record96)
    {
        if (record96.Length < SlotsOffset + SlotCount * SlotStride)
        {
            throw new ArgumentException(
                "record shorter than the 12 equipment slots ([16..75])", nameof(record96));
        }

        var codes = new int[SlotCount];
        for (int j = 0; j < SlotCount; j++)
        {
            int b = SlotsOffset + SlotStride * j;
            bool empty = record96[b] == 0xFF && (sbyte)record96[b + 2] < 0
                         && (record96[b + 4] & 0xF0) == 0xF0;
            if (empty)
            {
                codes[j] = j < 2 ? SentinelEmptyCore : SentinelEmpty;
                continue;
            }

            int full = RawCodeAt(record96, j);
            codes[j] = j < 2 ? full : full & 0x1FF;
        }

        return codes;
    }

    /// <summary>
    /// 槽码的**未掩码**原值 —— 原版伪码里的 <c>n10757_*</c>：
    /// <c>b0 + ((b2 &amp; 0x80) &lt;&lt; 1) + ((b4 &amp; 0xF0) &lt;&lt; 5) + ((b4 &amp; 1) &lt;&lt; 13)</c>。
    /// 掩码副本（<see cref="DecodeSlots"/>）只用于空槽门与位打包，
    /// 翅膀分支的查表与覆盖必须用本方法（见 <see cref="WriteRecord"/>）。
    /// </summary>
    private static int RawCodeAt(ReadOnlySpan<byte> record96, int j)
    {
        int b = SlotsOffset + SlotStride * j;
        byte b0 = record96[b];
        byte b2 = record96[b + 2];
        byte b4 = record96[b + 4];
        return b0 + ((b2 & 0x80) << 1) + ((b4 & 0xF0) << 5) + ((b4 & 0x01) << 13);
    }

    /// <summary>
    /// 槽是否为空。原版的门是 <c>((code + 1) &amp; 0xFDFF) == 0</c>，
    /// 而 <c>0xFDFF</c> 恰好**掩掉了 0x200 的位** ⇒ 该式对
    /// <c>code == -1</c>(0xFFFF) 与 <c>code == 511</c> **都为假**，
    /// 即语义就是「空槽」。此处按语义等价的判据实现。
    /// </summary>
    public static bool IsEmpty(int code) => code == SentinelEmptyCore || code == SentinelEmpty;

    /// <summary>
    /// 把 <c>[15..33]</c>（含 <c>[38]</c> 占位）写进 CG 应答的 40B 记录。
    /// </summary>
    /// <param name="dst">CG 40B 记录（下标 0..39）。</param>
    /// <param name="record96">同一条目对应的 DS 96B 记录。</param>
    public static void WriteRecord(Span<byte> dst, ReadOnlySpan<byte> record96)
    {
        if (dst.Length < 40)
        {
            throw new ArgumentException("CG record must be at least 40 bytes", nameof(dst));
        }

        int[] code = DecodeSlots(record96);

        // 槽码在原版里存进 12×u16 的数组 ⇒ 必须按 u16 参与后续位运算
        // （例如空的核心槽 -1 存进去是 0xFFFF，`-1 >> 4` 与 `0xFFFF >> 4` 结果不同）。
        var u = new ushort[SlotCount];
        for (int j = 0; j < SlotCount; j++)
        {
            u[j] = (ushort)code[j];
        }

        // ---- [15] 职业码编码（原版 0x140346d49..d90）----
        // v32 = 记录[14] = Class；v33 = v32 & 0xF0；(v32 & 7) 的 1..4 映射到 8/C/E/F，其余只留高半字节。
        byte cls = record96[14];
        byte hi = (byte)(cls & 0xF0);
        dst[15] = (cls & 7) switch
        {
            1 => (byte)(hi | 0x8),
            2 => (byte)(hi | 0xC),
            3 => (byte)(hi | 0xE),
            4 => (byte)(hi | 0xF),
            _ => hi,
        };

        // ---- [16..19] 槽 0..3 的码 / 低位打包 ----
        dst[16] = (byte)u[0];
        dst[17] = (byte)u[1];
        dst[18] = (byte)((16 * u[2]) | (u[3] & 0x0F));
        dst[19] = (byte)((16 * u[4]) | (u[5] & 0x0F));

        // ---- v56/v57/v58：槽 0..6 的「组内位次」+ 卓越标志（原版 0x1403471b6..0x14034736c）----
        int v56 = 0;
        int v57 = 0;
        int v58 = 0;
        for (int j = 0; j <= 6; j++)
        {
            if (IsEmpty(code[j]))
            {
                continue;
            }

            int b = SlotsOffset + SlotStride * j;
            byte b1 = record96[b + 1];
            byte b2 = record96[b + 2];
            byte b3 = record96[b + 3];

            // pos = (((b1 >> 3) & 0xF) - 1) / 2 —— C 的向零取整，C# 同
            int pos = (((b1 >> 3) & 0x0F) - 1) / 2;
            v56 |= pos << (3 * j);

            // 位掩码按原版顺序：j=0→4, 1→2, 2→0x80, 3→0x40, 4→0x20, 5→0x10, 6→8
            int mask = j switch
            {
                0 => 0x04,
                1 => 0x02,
                2 => 0x80,
                3 => 0x40,
                4 => 0x20,
                5 => 0x10,
                _ => 0x08,
            };
            if ((b2 & 0x3F) != 0)
            {
                v57 |= mask;
            }

            if ((b3 & 0x03) != 0)
            {
                v58 |= mask;
            }
        }

        dst[21] = (byte)(v56 >> 16);
        dst[22] = (byte)(v56 >> 8);
        dst[23] = (byte)v56;

        // ---- 槽 0/1 的码高半字节 + 相邻码的交叉打包（原版 0x1403470b5..0x140347195）----
        byte v54 = (byte)((u[0] >> 4) & 0xF0);
        byte v55 = (byte)(16 * u[6]);
        byte v99 = (byte)(
              (u[5] & 0x10)
            | (2 * ((u[4] & 0x10) | (2 * ((u[3] & 0x10) | (2 * (u[2] & 0xF0))))))
            | (((byte)u[6] >> 1) & 8));

        byte v112 = (byte)(((u[1] >> 4) & 0xF0) | ((u[2] >> 5) & 0x0F));
        byte v113 = (byte)(((u[3] >> 1) & 0xF0) | ((u[4] >> 5) & 0x0F));
        byte v114 = (byte)(((u[5] >> 1) & 0xF0) | ((u[6] >> 5) & 0x0F));

        // ---- 翅膀分支（原版 0x1403473a9）----
        // 门 = 槽 7（翅膀）是否为 511 哨兵 ⇒ 无翅膀走纯位运算，有翅膀查外观表。
        byte v59, v60, v61;
        byte v102;
        if (code[SlotWings] == SentinelEmpty)
        {
            v59 = v55;
            v61 = v99;
            v60 = 0;
            v102 = 0;
        }
        else
        {
            // ★ 查表入参与 10757 覆盖都用**未掩码**原码（原版 n10757 在掩码覆盖数组元素前
            // 专为 n3 == 7 留了一份）。用掩码副本的话表键 0x1800.. 与 10757 都不可达。
            int rawWings = RawCodeAt(record96, SlotWings);
            int n102 = ItemAppearance.Lookup(
                (ushort)rawWings, (byte)((record96[45] >> 3) & 0x0F));
            if (rawWings == WingsCodeOverride)
            {
                n102 = 102;
            }

            v59 = (byte)((4 * ((n102 >> 6) & 3)) | v55);
            v61 = (byte)(((n102 >> 3) & 7) | v99);
            v60 = (byte)(4 * (n102 & 7));
            v102 = (byte)((record96[52] >> 3) & 0x0F);
        }

        // ---- 宠物/护卫槽（槽 8）的外观分支（原版 0x140347520..0x1403475b5）----
        // n66 是 u16 ⇒ 先判 511，再判 >2；0/1/2 走「v59 |= n66」。
        byte v120 = 0;
        if (code[SlotPet] == SentinelEmpty)
        {
            v59 |= 3;
        }
        else if (u[SlotPet] > 2)
        {
            switch (u[SlotPet])
            {
                case 3:
                    v59 |= 3;
                    v57 |= 1;
                    break;

                case 4:
                    v59 |= 3;
                    v54 |= 1;
                    break;

                case 0x25:
                    v59 |= 3;
                    v57 &= ~1;
                    v54 = (byte)((v54 & 0xFA) | 4);
                    byte v72 = record96[58];
                    if ((v72 & 1) != 0)
                    {
                        v60 |= 1;
                    }
                    else if ((v72 & 2) != 0)
                    {
                        v60 |= 2;
                    }
                    else if ((v72 & 4) != 0)
                    {
                        v120 = 1;
                    }

                    break;

                default:
                    // 原版条件：((pet-64) & 0xFFFC) != 0 || pet == 66 —— 即 pet 不在 64..67 且非 66
                    if (((u[SlotPet] - 64) & 0xFFFC) != 0 || u[SlotPet] == 66)
                    {
                        switch (u[SlotPet])
                        {
                            case 'P':               // 0x50
                                v60 |= 0xE0;
                                break;
                            case 'j':               // 0x6A
                                v60 |= 0xA0;
                                break;
                            case '{':               // 0x7B
                                v60 |= 0x60;
                                break;
                        }
                    }
                    else
                    {
                        v60 |= (byte)((32 * u[SlotPet]) + 32);
                    }

                    break;
            }
        }
        else
        {
            v59 |= (byte)u[SlotPet];
        }

        // ---- 戒指外观：槽 10/11 码 == 20 且 b1 的 (0x78)==0x18 ⇒ v54 |= 2（原版 0x1403475f3）----
        // n20/n20_1 在原版是 __int16（有符号）⇒ 按 signed 比较。
        int ring1 = (short)u[SlotRing1];
        int ring2 = (short)u[SlotRing2];
        if ((ring1 == 20 || ring2 == 20)
            && (((record96[67] & 0x78) == 0x18) || ((record96[72] & 0x78) == 0x18)))
        {
            v54 |= 2;
        }

        dst[20] = v59;
        dst[24] = v61;
        dst[25] = (byte)v57;
        dst[26] = (byte)v58;
        dst[27] = v54;
        dst[28] = v112;
        dst[29] = v113;
        dst[30] = v114;
        dst[31] = v60;
        dst[32] = v120;
        dst[33] = v102;

        // [34] 常量 0、[35] G_Status、[36..37] PkLevel、[39] coreItemLevel 由调用方写。
        // [38] = 原版 v111（物品属性红黑树查找，运行时数据）—— 本部署保留 0，见类注释 §4。
        dst[38] = 0;
    }
}

/// <summary>
/// 物品外观码查表 —— 复刻原版 <c>sub_140390100(code, option)</c>（位于 <c>0x140390100</c>）。
///
/// <para>输入是装备槽的「外观码」（<see cref="EquipmentAppearance.DecodeSlots"/> 的输出）
/// 与一个 4 位 option（原版取自记录 <c>[45]</c> 的高 4 位）；输出是客户端侧的
/// 外观索引（0..102+），供构成 40B 记录的 <c>[20]/[24]/[31]/[33]</c> 槽。</para>
///
/// <para><b>覆盖范围</b>：<c>0x1800..0x18C6</c>（翅膀族，值 1..98）、
/// <c>0x1907..0x19EA</c>（坐骑/宠物族，值 4..64）、<c>0x2A00..0x2A04</c>（值 99..102）、
/// 以及单点 <c>0x1906</c>/<c>0x191C</c>/<c>0x19AA</c>/<c>0x1A1E</c>。</para>
///
/// <para><b>兜底表</b>：原版未命中时线性扫 <c>dword_140BBA128</c>（15 条、40B 步长），
/// 命中返回 <c>i + 103</c>。该表与 <c>dword_140BBA12C</c> 在本部署**静态全 0**
/// （运行时由配置加载器改写 —— 本项目已记的铁律），故重写版按「未命中返回 0」处理，
/// 与原版「表内未找到即 return 0」同形，**已知差异仅在运行时装了表的情形**。</para>
/// </summary>
internal static class ItemAppearance
{
    /// <summary>option 为 15 时会改变结果的码：<c>0x190E</c>/<c>0x19B5</c> → 32 或 34。</summary>
    private const byte OptionSpecial = 15;

    /// <summary>直接返回型（不落 n25 表）。</summary>
    private static readonly Dictionary<int, byte> DirectReturns = new()
    {
        [0x1906] = 24,
        [0x191C] = 24,
        [0x19AA] = 30,
        [0x1A1E] = 30,
        [0x2A00] = 99,
        [0x2A01] = 100,
        [0x2A02] = 100,
        [0x2A03] = 101,
        [0x2A04] = 102,
    };

    /// <summary>常规码 → 外观索引（原版 n25 表，含多码同值）。</summary>
    private static readonly Dictionary<int, byte> Map = BuildMap();

    private static Dictionary<int, byte> BuildMap()
    {
        var m = new Dictionary<int, byte>
        {
            // ---- 0x18xx：翅膀 / 披风族 ----
            [0x1800] = 1, [0x1801] = 2, [0x1802] = 3, [0x1803] = 4, [0x1804] = 5,
            [0x1805] = 6, [0x1806] = 7,
            [0x181B] = 72, [0x181C] = 72,
            [0x1824] = 8, [0x1825] = 9, [0x1826] = 10, [0x1827] = 11, [0x1828] = 12,
            [0x1829] = 13, [0x182A] = 14, [0x182B] = 15,
            [0x1831] = 16, [0x1832] = 17,
            [0x1882] = 18, [0x1883] = 19, [0x1884] = 20, [0x1885] = 21, [0x1886] = 22,
            [0x1887] = 23,
            [0x1898] = 73,
            [0x189A] = 67, [0x189B] = 67,
            [0x189C] = 68, [0x189D] = 68,
            [0x189E] = 69, [0x189F] = 69,
            [0x18A0] = 70,
            [0x18AC] = 75, [0x18AD] = 76,
            [0x18AE] = 77, [0x18AF] = 77,
            [0x18B0] = 78, [0x18B1] = 78, [0x18B2] = 79,
            [0x18B4] = 81, [0x18B5] = 82, [0x18B6] = 83, [0x18B7] = 84, [0x18B8] = 85,
            [0x18B9] = 86, [0x18BA] = 87, [0x18BB] = 88, [0x18BC] = 89, [0x18BD] = 90,
            [0x18BE] = 91, [0x18BF] = 92, [0x18C0] = 93, [0x18C1] = 94,
            [0x18C2] = 95, [0x18C3] = 95, [0x18C4] = 96, [0x18C5] = 97, [0x18C6] = 98,

            // ---- 0x19xx：坐骑 / 宠物 / 特殊族 ----
            [0x1907] = 25, [0x191D] = 25,
            [0x1908] = 26, [0x191E] = 26,
            [0x1909] = 27, [0x191F] = 27,
            [0x190A] = 28,
            [0x190B] = 29, [0x191B] = 29,
            [0x190C] = 35,
            [0x190D] = 31, [0x19AD] = 31,
            [0x1916] = 33,
            [0x1917] = 36, [0x1918] = 37, [0x1919] = 38, [0x191A] = 39,
            [0x199E] = 40, [0x199F] = 41, [0x19A0] = 42, [0x19A1] = 43, [0x19A2] = 44,
            [0x19A3] = 45, [0x19A4] = 46, [0x19A5] = 47,
            [0x19A6] = 5, [0x19A7] = 6, [0x19A8] = 4, [0x19A9] = 7,
            [0x19AB] = 14, [0x19AC] = 16,
            [0x19AE] = 9, [0x19AF] = 8,
            [0x19B0] = 10, [0x19B1] = 11, [0x19B2] = 12, [0x19B3] = 15, [0x19B4] = 17,
            [0x19D3] = 56, [0x19D4] = 56,
            [0x19D8] = 60, [0x19D9] = 60,
            [0x19DA] = 61, [0x19DB] = 62,
            [0x19E0] = 59,
            [0x19E9] = 63, [0x19F0] = 63,
            [0x19EA] = 64,
        };
        return m;
    }

    /// <summary>
    /// 外观码 → 外观索引。<paramref name="option"/> 仅对
    /// <c>0x190E</c>/<c>0x19B5</c>（32/34）与 <c>0x19D5</c>（57/58）有影响。
    /// 未命中返回 0（见类注释「兜底表」）。
    /// </summary>
    public static byte Lookup(ushort code, byte option)
    {
        // option 敏感的三条（原版 0x1403902d3 / 0x14039035c）
        switch (code)
        {
            case 0x190E:
            case 0x19B5:
                return option == OptionSpecial ? (byte)34 : (byte)32;

            case 0x19D5:
                return (byte)((option == OptionSpecial ? 1 : 0) + 57);
        }

        if (DirectReturns.TryGetValue(code, out byte direct))
        {
            return direct;
        }

        if (Map.TryGetValue(code, out byte mapped))
        {
            return mapped;
        }

        // 原版兜底：线性扫 dword_140BBA128（运行时表）→ 未命中 return 0。
        return 0;
    }
}
