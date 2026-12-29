using System.Buffers.Binary;
using System.Text;

namespace MuServer.GameServer;

/// <summary>Validated parser for the DS→GS 0xE0 guild return frames.</summary>
internal static class GuildDataServerProtocol
{
    static GuildDataServerProtocol() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    internal static byte[] BuildCreateRequest(ushort playerIndex, string guildName, string masterName,
        byte guildType, ReadOnlySpan<byte> emblem)
    {
        var f = new byte[65];
        f[0] = 0x38; f[1] = 65; f[5] = 0xF9;
        f[6] = 0; f[7] = 0x30; f[8] = 0xE0; f[9] = 0;
        WriteFixed(f.AsSpan(10, 8), guildName);
        f[18] = 0;
        WriteFixed(f.AsSpan(19, 11), masterName);
        emblem[..Math.Min(32, emblem.Length)].CopyTo(f.AsSpan(30, 32));
        BinaryPrimitives.WriteUInt16BigEndian(f.AsSpan(62, 2), playerIndex);
        f[64] = guildType;
        return f;
    }

    internal static byte[] BuildMemberAddRequest(ushort playerIndex, string guildName, string memberName)
    {
        var f = new byte[32];
        f[0] = 0x38; f[1] = 32; f[5] = 0xF9; f[7] = 0x32; f[8] = 0xE0;
        WriteFixed(f.AsSpan(10, 8), guildName);
        WriteFixed(f.AsSpan(19, 11), memberName);
        BinaryPrimitives.WriteUInt16BigEndian(f.AsSpan(30, 2), playerIndex);
        return f;
    }

    /// <summary>
    /// ★ G-15 深支：公会**退会 / 踢人 / 解散**的 DEVS 请求（一手 <c>sub_140365390</c> 的三个分支）。
    /// <para>原生三支配同一个 32 字节信封，只差 <c>[7]</c>：退会与踢人 = <c>0x33</c>（删成员），
    /// 解散 = <c>0x31</c>（删公会）。逐字段取自伪码：</para>
    /// <list type="bullet">
    /// <item><c>strcpy(Str1,"8 ")</c> ⇒ <c>[0]=0x38</c>、<c>[1]=0x20</c>，再 <c>*(_WORD*)&amp;Str1[3]=0</c>
    /// ⇒ 小端长度 = 32（与 <see cref="BuildMemberAddRequest"/> 同长但字段布局不同，别混用）。</item>
    /// <item><c>Str1[5]=-7</c> ⇒ <c>0xF9</c>；<c>*(_DWORD*)&amp;Str1[6] = 14693120 / 14692608</c>
    /// ⇒ <c>[6]=0x00 [7]=0x33|0x31 [8]=0xE0 [9]=0x00</c>。</item>
    /// <item><c>Str1[10]=BYTE1(idx)</c> 且 <c>Str1[11]=BYTE0(idx)</c> ⇒ 发起者槽位**大端** @10..11。</item>
    /// <item><c>*(_QWORD*)v50 = *(guildObj+4)</c>（v50 = Str1+12）⇒ 公会名 8B @12..19；
    /// <c>v50[8] = *(guildObj+12)</c> ⇒ @20 那一字节（本仓未建模该字节，且 DS 两支都不读它 ⇒ 恒 0，见下）。</item>
    /// <item><c>*(_QWORD*)&amp;v50[9] = *(_QWORD*)Str2</c> + <c>*(_DWORD*)&amp;v50[16] = *(_DWORD*)&amp;Str2[7]</c>
    /// ⇒ 成员名 11B @21..31（含 NUL 尾）。</item>
    /// </list>
    /// <para>DS 侧读取点自证同形：<c>CGuildE0Handler.DeleteGuildMemberAsync</c> 取
    /// <c>ReadCStr(req, 21)</c> 并要求 ≥32B；<c>DeleteGuildAsync</c> 取 <c>ReadCStr(req, 12)</c> 并要求 ≥23B。</para>
    /// </summary>
    /// <summary>DEVS <c>0xE0</c> 族的 <c>[7]</c> 码：<c>0x31</c> = 删公会（会长解散），
    /// <c>0x33</c> = 删成员（普通退会与会长踢人共用）。一手 = <c>sub_140365390</c> 的两组
    /// 常量 <c>14692608 = 0x00E03100</c> / <c>14693120 = 0x00E03300</c>（小端展开 ⇒ <c>[7]</c>）。</summary>
    public const byte CodeGuildDelete = 0x31;
    public const byte CodeMemberDelete = 0x33;

    internal static byte[] BuildMembershipDelRequest(byte code, ushort playerIndex, string guildName, string targetName)
    {
        var f = new byte[32];
        f[0] = 0x38; f[1] = 32; f[5] = 0xF9; f[7] = code; f[8] = 0xE0;
        BinaryPrimitives.WriteUInt16BigEndian(f.AsSpan(10, 2), playerIndex);
        WriteFixed(f.AsSpan(12, 8), guildName);
        // f[20]：原生拷自公会对象 +12。本仓未建模该字节，DS 两支都不读它 ⇒ 留 0 并如实登记，不拿 GuildType 顶替。
        WriteFixed(f.AsSpan(21, 11), targetName);
        return f;
    }

    internal static bool TryRead(ReadOnlySpan<byte> frame, out byte tag, out ReadOnlySpan<byte> body,
        byte expectedSub = 0)
    {
        tag = 0;
        body = default;
        if (frame.Length < 10 || frame[0] != 0x38 || frame[5] != 0xF9 || frame[6] != expectedSub || frame[8] != 0xE0
            || BinaryPrimitives.ReadInt32LittleEndian(frame[1..5]) != frame.Length)
            return false;
        tag = frame[7];
        body = frame;
        return true;
    }

    // ============================================ 0xE8 关系变更通知 / 0xE9 联盟名单中继（2026-11-04）
    //
    // 台账 §13.7「0xE0/0xE8 / 0xE9」行：DS 侧三支成功支已按原生帧序广播 E7 快照 → 416B E8 → 结果帧，
    // 而 GS 白名单不含 0xE8/0xE9 ⇒ 发出来被当"非公会回程"丢弃。这里按 S21 原版 GameServer 的
    // 两个消费者（sub_14035A630 / sub_14035A930，shard_014 一手伪码）补上消费半边。

    /// <summary>op233 联盟/敌对信息查询请求（一手 <c>sub_140367880</c> CG 0xE9 深支）：
    /// 16B DEVS 信封，<c>[7]=0xE9</c>、<c>[10..11]</c>=玩家槽位（**小端** —— 原生走
    /// <c>__int16</c> 存储，与 0x33/0x31 那两张大端信封不同族）、<c>[12..15]</c>=联盟号。</summary>
    internal static byte[] BuildUnionInfoRequest(ushort playerIndex, int unionNumber)
    {
        var f = new byte[16];
        f[0] = 0x38; BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(1, 4), 16);
        f[5] = 0xF9; f[6] = 0; f[7] = 0xE9; f[8] = 0xE0; f[9] = 0;
        BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(10, 2), playerIndex);
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(12, 4), unionNumber);
        return f;
    }

    /// <summary>
    /// E8（416B 广播）解析。原版 <c>sub_14035A630</c> 只读 <c>[11]</c>（支别）、<c>[12]</c>（个数）、
    /// <c>[16+4i]</c>（编号表）三个字段；<c>[10]</c> origin 一字节不读、<c>[24..415]</c> 不读。
    /// </summary>
    /// <param name="legFlag">[11]：0x10 = 联盟族，其余（含敌对族 0x00）只走无条件支。</param>
    /// <param name="numbers">[16+4i] 编号表（按帧长截断 —— 原生对 416B 帧最多读 100 个 dword，
    /// DS 实际最多发 5 个；截断超出属"有意强于原版"，避免读进帧外字节）。</param>
    internal static bool TryReadRelationNotification(ReadOnlySpan<byte> frame, out byte legFlag, out int[] numbers)
    {
        legFlag = 0;
        numbers = [];
        if (!TryRead(frame, out byte tag, out _) || tag != 0xE8 || frame.Length < 17) return false;
        legFlag = frame[11];
        int count = Math.Min(frame[12], (frame.Length - 16) / 4);
        numbers = new int[count];
        for (int i = 0; i < count; i++)
            numbers[i] = BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(16 + i * 4, 4));
        return true;
    }

    /// <summary>DS op233 回帧的行尺寸（24B 头 + 42B/行：row[0]=成员数、[1..32]=会徽、[33..41]=9B 公会名）。</summary>
    internal const int UnionInfoDsRowSize = 42;

    /// <summary>客户端 C2 0xE9 的行尺寸 —— 原生中继逐行只搬 41B（名字第 9 字节被丢，<c>sub_14035A930</c> 的
    /// 41 步长拷贝：1B 计数 + 16B + 16B + 8B，源行 42B 的最后一字节不进 wire）。</summary>
    internal const int UnionInfoClientRowSize = 41;

    /// <summary>
    /// E9 → 客户端 <c>C2 0xE9</c> 联盟名单中继（一手 <c>sub_14035A930</c>）。
    /// <para>wire 形状（原生发送长度 = 41·N + 24，组装缓冲只有 8 + 41·N 字节，
    /// 差的 16 字节由 <c>sub_14048E280</c> 的零化暂存区补足 ⇒ **帧尾 16 个 0 是帧的一部分**）：</para>
    /// <code>
    /// [0]      0xC2
    /// [1..2]   BE16 总长 = 41·N + 24
    /// [3]      0xE9
    /// [4]      N（DS 帧[10]，行数）
    /// [5..7]   DS 帧[11]/[20]/[21] 原样透传（found / 敌对回指 / collected）
    /// [8+]     N × 41B 行（计数 | 会徽 32B | 公会名前 8B）
    /// 尾       16 × 0x00
    /// </code>
    /// 原生门：<c>len−24 ≤ 0x1FF8</c> 且 <c>N ≤ 100</c>，任一越界整帧不发；本仓另把
    /// 「N 超出帧内实际行数」判成 malformed（原生会读进接收缓冲的下一帧字节 ⇒ 有意强于原版）。
    /// </summary>
    /// <param name="targetIndex">DS 帧[12..13]（小端）= 请求时 GS 放进 req[10..11] 的玩家槽位。</param>
    internal static bool TryBuildUnionListRelay(ReadOnlySpan<byte> frame, out byte[] clientFrame, out ushort targetIndex)
    {
        clientFrame = [];
        targetIndex = 0;
        if (!TryRead(frame, out byte tag, out _) || tag != 0xE9) return false;
        uint rowsSpan = (uint)(BinaryPrimitives.ReadInt32LittleEndian(frame[1..5]) - 24);
        if (rowsSpan > 0x1FF8) return false;                       // 原生 len−24 ≤ 0x1FF8
        byte count = frame[10];
        if (count > 100) return false;                             // 原生 n0x64 ≤ 0x64
        if (rowsSpan < (uint)(count * UnionInfoDsRowSize)) return false; // 有意强于原版：行数与帧长须自洽
        if (frame.Length < 24 + count * UnionInfoDsRowSize) return false;

        int length = 24 + count * UnionInfoClientRowSize;
        var packet = new byte[length];                             // 零化 ⇒ 尾 16B 自动为 0
        packet[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(1, 2), (ushort)length);
        packet[3] = 0xE9;
        packet[4] = count;
        packet[5] = frame[11];
        packet[6] = frame[20];
        packet[7] = frame[21];
        targetIndex = BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(12, 2));
        for (int i = 0; i < count; i++)
        {
            int src = 24 + i * UnionInfoDsRowSize;
            int dst = 8 + i * UnionInfoClientRowSize;
            packet[dst] = frame[src];                              // row[0] 成员槽计数
            frame.Slice(src + 1, 32).CopyTo(packet.AsSpan(dst + 1, 32));   // 会徽 32B
            frame.Slice(src + 33, 8).CopyTo(packet.AsSpan(dst + 33, 8));   // 公会名前 8B（第 9 字节原生不搬）
        }
        clientFrame = packet;
        return true;
    }

    internal static bool TrySnapshot(ReadOnlySpan<byte> f, out GuildEntry? guild)
    {
        guild = null;
        if (!TryRead(f, out byte tag, out _) || tag != 0x36 || f.Length < 96) return false;
        int count = f[93];
        if (count > 80 || f.Length != 96 + count * 14) return false;
        var members = new List<string>(count);
        var memberStatuses = new Dictionary<string, byte>(StringComparer.Ordinal);
        var memberServerCodes = new Dictionary<string, ushort>(StringComparer.Ordinal);
        for (int i = 0; i < count; i++)
        {
            string name = ReadName(f.Slice(96 + i * 14, 11));
            if (name.Length == 0) return false;
            members.Add(name);
            memberStatuses[name] = f[96 + i * 14 + 11];
            memberServerCodes[name] = BinaryPrimitives.ReadUInt16LittleEndian(f.Slice(96 + i * 14 + 12, 2));
        }
        var mark = f.Slice(36, 32).ToArray();
        guild = new GuildEntry
        {
            Number = BinaryPrimitives.ReadInt32LittleEndian(f[12..16]),
            Name = ReadName(f.Slice(16, 9)),
            MasterName = ReadName(f.Slice(25, 11)),
            Mark = mark,
            Score = BinaryPrimitives.ReadInt32LittleEndian(f[68..72]),
            GuildType = f[72],
            Union = BinaryPrimitives.ReadInt32LittleEndian(f[76..80]),
            Rival = BinaryPrimitives.ReadInt32LittleEndian(f[80..84]),
            RivalName = ReadName(f.Slice(84, 9)),
            MemberCount = checked((byte)count),
            Members = members,
            MemberStatuses = memberStatuses,
            MemberServerCodes = memberServerCodes,
        };
        return guild.Number > 0 && guild.Name.Length > 0 && guild.MasterName.Length > 0;
    }

    internal static bool TryRelation(ReadOnlySpan<byte> f, out byte type, out int guildNumber, out int[] related)
    {
        type = 0; guildNumber = 0; related = [];
        if (!TryRead(f, out byte tag, out _) || tag != 0xE7 || f.Length != 428) return false;
        type = f[11];
        int count = f[12];
        if (type is not (1 or 2) || count > (type == 1 ? 5 : 1)) return false;
        guildNumber = BinaryPrimitives.ReadInt32LittleEndian(f[24..28]);
        if (guildNumber <= 0 || ReadName(f.Slice(13, 9)).Length == 0) return false;
        related = new int[count];
        for (int i = 0; i < count; i++)
        {
            related[i] = BinaryPrimitives.ReadInt32LittleEndian(f.Slice(28 + 4 * i, 4));
            if (related[i] <= 0) return false;
        }
        return true;
    }

    internal static bool TryMemberGuild(ReadOnlySpan<byte> f, out string guildName, out string memberName,
        out byte status, out byte guildType)
    {
        guildName = memberName = string.Empty; status = guildType = 0;
        if (!TryRead(f, out byte tag, out _) || tag != 0x35 || f.Length != 34) return false;
        guildName = ReadName(f.Slice(10, 9));
        memberName = ReadName(f.Slice(19, 11));
        status = f[30]; guildType = f[31];
        return guildName.Length > 0 && memberName.Length > 0;
    }

    internal static bool TryRelationWrite(ReadOnlySpan<byte> f, out bool origin, out byte result,
        out byte type, out int numberA, out int numberB, out string nameA, out string nameB)
    {
        origin = false; result = type = 0; numberA = numberB = 0; nameA = nameB = string.Empty;
        if (!TryRead(f, out byte tag, out _) || tag != 0xE5 || f.Length != 48 || f[10] > 1) return false;
        origin = f[10] == 1; result = f[16]; type = f[17];
        numberA = BinaryPrimitives.ReadInt32LittleEndian(f[20..24]);
        numberB = BinaryPrimitives.ReadInt32LittleEndian(f[24..28]);
        nameA = ReadName(f.Slice(28, 9)); nameB = ReadName(f.Slice(37, 9));
        return type is 1 or 2 && numberA > 0 && numberB > 0 && result is 0 or 1 or 0x10
            && (result != 1 || (nameA.Length > 0 && nameB.Length > 0));
    }

    internal static bool TryRelationClear(ReadOnlySpan<byte> f, out bool origin, out byte result,
        out byte type, out int selfNumber, out int partnerNumber)
    {
        origin = false; result = type = 0; selfNumber = partnerNumber = 0;
        if (!TryRead(f, out byte tag, out _) || tag != 0xE6 || f.Length != 28 || f[10] > 1) return false;
        origin = f[10] == 1; result = f[16]; type = f[17];
        selfNumber = BinaryPrimitives.ReadInt32LittleEndian(f[20..24]);
        partnerNumber = BinaryPrimitives.ReadInt32LittleEndian(f[24..28]);
        return type is 1 or 2 && selfNumber > 0 && partnerNumber >= 0 && result is 0 or 1 or 0x10;
    }

    internal static bool TryUnionLeave(ReadOnlySpan<byte> f, out bool origin, out byte result,
        out string leaderName, out string memberName)
    {
        origin = false; result = 0; leaderName = memberName = string.Empty;
        if (!TryRead(f, out byte tag, out _, expectedSub: 1) || tag != 0xEB || f.Length != 34 || f[10] > 1) return false;
        origin = f[10] == 1; result = f[15];
        leaderName = ReadName(f.Slice(16, 9)); memberName = ReadName(f.Slice(25, 9));
        return result is 0 or 1 or 0x10 && leaderName.Length > 0 && memberName.Length > 0;
    }

    private static string ReadName(ReadOnlySpan<byte> bytes)
    {
        int end = bytes.IndexOf((byte)0);
        if (end < 0) end = bytes.Length;
        return Encoding.GetEncoding("GBK").GetString(bytes[..end]);
    }

    private static void WriteFixed(Span<byte> destination, string value)
    {
        byte[] bytes = Encoding.GetEncoding("GBK").GetBytes(value);
        bytes.AsSpan(0, Math.Min(bytes.Length, destination.Length)).CopyTo(destination);
    }

    internal static string DecodeName(ReadOnlySpan<byte> bytes) => ReadName(bytes);
}
