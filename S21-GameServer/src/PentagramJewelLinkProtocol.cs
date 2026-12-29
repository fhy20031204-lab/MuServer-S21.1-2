using System.Buffers.Binary;
using MuServer.Protocol;

namespace MuServer.GameServer;

/// <summary>
/// DS↔GS 五角宝石选项读链（G-43 #8/#9 的数据源前置，2026-11-05 一手伪码取证落码）。
///
/// <para><b>跨服链（三段，全部 S21 原版 GS/DS 伪码逐行对照）</b>：</para>
/// <list type="number">
/// <item><b>GS→DS 请求</b>（原生 <c>sub_140413100</c>，选角回包 <c>sub_140347EB0</c> 尾部
/// 连发 mode0 + mode1 两支）：48B DEVS —— <c>[10..11]</c> 对象号 u16 · <c>[12..22]</c> 账号串
/// （原生 obj+131，DS SQL 的 <c>Account='%s'</c>）· <c>[23]</c> 空洞 · <c>[24..31]</c> 账号句柄
/// qword（原生 obj+8）· <c>[32..42]</c> 角色名串（原生 obj+142，DS SQL 的 <c>Name='%s'</c>）·
/// <c>[43]</c> mode（0=Type 0 按账号+名字 / 1=Type 1 按账号全域）。</item>
/// <item><b>DS→GS 回帧</b>（原生 DS <c>FUN_14005E4E0</c>；本仓 DS 侧
/// <c>CPentagramSystemHandler(0x00)</c> 已在位且形状同原生，2026-10-23 注册）：48B 头
/// （请求 <c>[10..42]</c> 逐字节回显 + <c>[43]</c> mode 回显；<c>[23]</c>/<c>[45..47]</c> 原版不写）
/// + <c>[44]</c>=行数 + 行区 <c>18B/条</c>（Type · Index · Attribute · ItemSection ·
/// ItemType u16 · ItemLevel · OptIdx/Lvl R1..R5 · Mastery）。</item>
/// <item><b>GS 消费 + 客户端推送</b>（原生 <c>sub_140412DD0</c> + <c>sub_140412530</c>）：
/// 门序 = 对象号 <c>&lt; 0x6590</c> → 会话活跃 → <c>strcmp(obj+131, 帧+12)==0</c> →
/// <c>obj+8 != -1</c> → <c>qword(帧+24) == -2 或 == obj+8</c>；按 <c>帧[43]</c> 选
/// <c>obj+2408</c>（mode 0）/ <c>obj+2416</c>（mode≠0）两张 <b>250×18B</b> 缓存，逐条回写
/// （记录 Type 必须 == <c>帧[43]</c>、槽号 = 记录 <c>[1]</c> 且 <b>&lt; 250</b>；写入时目标
/// <c>+0</c>=Type、<c>+1</c>=槽号、<c>+2..+17</c>=记录 <c>[2..17]</c>）；收尾把「槽位字节
/// ≠ 0xFF」的槽打包成 <b>C2 head 0xEE / sub 0x01</b> 客户端帧（<c>[5]</c>=有无 · <c>[6]</c>=条数 ·
/// <c>[7]</c>=mode · <c>[8..]</c>=18B 记录，长度字段大端）。门失败 ⇒
/// <c>[DGPentagramJewelInfoRecv] Invalid Account</c> 日志 + <b>CloseClient</b>
/// （CPentagramSystem::DGPentagramJewelInfoRecv:3414）。</item>
/// </list>
///
/// <para><b>与原版的登记差异（有意强于原版）</b>：① 原生两张缓存是 <c>malloc(0x1194)</c> 裸分配
/// （<c>sub_1403B8790</c> 槽 30/31），「空槽」判据 <c>槽位字节 != 0xFF</c> 依赖未初始化堆；本仓
/// 显式 0xFF 预填 ⇒ 空库回帧（count=0）后客户端收到空五角窗，可观察行为确定。② 账号句柄镜像：
/// 原生读 obj+8，本仓无镜像 ⇒ 用 <see cref="CharacterListProtocol.DgHandle"/>（=1，与角色列表族
/// 同偏移约定一致），消费门按「回显 == -2 或 == DgHandle」判。③ 回帧长度与
/// <c>48+18×count</c> 不符时整帧拒收（原生不查长度、越界读）。</para>
///
/// <para><b>台账订正</b>：联动台账 11-04 两处（§2.7 G-43 行 / §2.1 表）写「本仓 DS 侧从不发
/// head 0x23」—— 与代码不符：<c>S21-DataServer/src/Handlers/CPentagramSystemHandler.cs</c>
/// 四支自 2026-10-23 注册（<c>DataServerHost.cs:462</c>），0x00 读支的 SQL 与请求偏移
/// （Account@12 / Name@32 / mode@43）与一手伪码逐项吻合 ⇒ 本仓真缺口只在 GS 侧（本文件 +
/// <see cref="GameServerHost"/> 的 Pentagram 分部）。另订正 G-43 把 <c>obj+131</c> 标作
/// 「角色名」—— 生产者把它填进 DS SQL 的 <c>Account='%s'</c> 槽，它是<b>账号串</b>
/// （obj+142 才是角色名）。</para>
/// </summary>
internal static class PentagramJewelLinkProtocol
{
    // ── 请求（GS→DS，48B DEVS，原生 sub_140413100） ─────────────────────────────
    internal const int QueryLength = 48;
    internal const int QueryOffsetSession = 10;      // u16 LE
    internal const int QueryOffsetAccount = 12;      // 11B（DS SQL Account 槽）
    internal const int QueryOffsetHandle = 24;       // i64 LE（原生 obj+8；本仓镜像 = DgHandle）
    internal const int QueryOffsetCharacter = 32;    // 11B（DS SQL Name 槽）
    internal const int QueryOffsetMode = 43;         // 0 / 1

    // ── 回帧（DS→GS，48B 头 + 18B×N，原生 FUN_14005E4E0） ───────────────────────
    internal const int ReplyHeaderSize = 48;
    internal const int ReplyRecordSize = 18;
    internal const int ReplyOffsetMode = 43;
    internal const int ReplyOffsetCount = 44;

    // ── 消费缓存（原生 obj+2408 / obj+2416，两张 250×18B） ──────────────────────
    internal const int CacheSlots = 250;
    internal const int CacheStride = 18;
    internal const int CacheBytes = CacheSlots * CacheStride;
    /// <summary>空槽哨兵：槽位字节（缓存 +1）== 0xFF ⇒ 未占用（原生 sub_140412530 的判据；
    /// 本仓显式预填，登记差异①）。</summary>
    internal const byte CacheEmptySlot = 0xFF;
    /// <summary>对象号上界（原生消费门 <c>u16(帧+10) &lt; 0x6590</c>）。</summary>
    internal const int MaxObjectIndex = 0x6590;
    /// <summary>账号句柄的第二合法值（原生门 <c>qword(帧+24) == -2</c>）。</summary>
    internal const long HandleSentinel = -2;

    // ── 客户端推送（原生 sub_140412530 → sub_14048E280：C2 EE/01） ───────────────
    internal const byte ClientMarker = 0xC2;
    internal const byte ClientHead = 0xEE;
    internal const byte ClientSub = 0x01;
    internal const int ClientHeaderSize = 8;
    /// <summary>特殊规则键（sub_140412DD0 内联）：<c>ItemType(u16) + (ItemSection &lt;&lt; 9) == 6405</c>
    /// ⇒ 该记录的 MasteryOptionIndex 强制 0xFF（原生直接改写回帧缓冲再入缓存）。</summary>
    internal const int MasteryClearItemKey = 6405;

    /// <summary>新缓存：250×18B 全 0xFF（登记差异①：空槽显式化，不复制原生的未初始化堆）。</summary>
    internal static byte[] NewJewelCache()
    {
        var cache = new byte[CacheBytes];
        Array.Fill(cache, CacheEmptySlot);
        return cache;
    }

    /// <summary>
    /// GS→DS 0x23/00 查询（<b>纯函数</b>，原生 <c>sub_140413100</c> 的 48B 栈块逐字节对照）。
    /// </summary>
    internal static byte[] BuildQuery(int sessionId, string account, long accountHandle, string character, byte mode)
    {
        byte[] frame = GameProtocol.BuildDevsFrame(0x23, 0x00, new byte[QueryLength - GameProtocol.DevsHeaderLength]);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(QueryOffsetSession, 2), checked((ushort)sessionId));
        GameProtocol.WriteFixedString(frame.AsSpan(QueryOffsetAccount, 11), account);
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(QueryOffsetHandle, 8), accountHandle);
        GameProtocol.WriteFixedString(frame.AsSpan(QueryOffsetCharacter, 11), character);
        frame[QueryOffsetMode] = mode;
        return frame;
    }

    /// <summary>
    /// DS→GS 0x23/00 回帧的门与形状校验（<b>纯函数</b>）：DEVS 头（由
    /// <see cref="UpstreamReplyProtocol.TryReadHeader"/> 先行）+ 长度必须恰为
    /// <c>48 + 18×count</c>（登记差异③）。
    /// </summary>
    internal static bool TryReadReply(ReadOnlySpan<byte> raw, out byte mode, out int count)
    {
        mode = 0;
        count = 0;
        if (raw.Length < ReplyHeaderSize) return false;
        mode = raw[ReplyOffsetMode];
        count = raw[ReplyOffsetCount];
        return raw.Length == ReplyHeaderSize + ReplyRecordSize * count;
    }

    /// <summary>
    /// 把回帧记录回写进缓存（<b>纯函数</b>，原生 <c>sub_140412DD0</c> 的逐条支）。
    /// 返回实际写入的条数。⚠ 原生会<b>就地改写回帧缓冲</b>（特殊规则的 Mastery 位），
    /// 本函数同样改写 <paramref name="raw"/> —— 调用方传入的应是自有副本。
    /// </summary>
    internal static int ApplyReplyToCache(byte[] cache, Span<byte> raw)
    {
        if (!TryReadReply(raw, out byte mode, out int count)) return 0;
        int applied = 0;
        for (int i = 0; i < count; i++)
        {
            int record = ReplyHeaderSize + ReplyRecordSize * i;
            byte type = raw[record];
            if (type != mode) continue;                                   // 原生：记录 Type 必须 == 帧[43]
            int slot = raw[record + 1];
            if (slot >= CacheSlots) continue;                             // 原生：槽号必须 < 250

            int target = slot * CacheStride;
            cache[target + 0] = type;                                     // 原生：+0 写元素（Type）
            cache[target + 1] = (byte)slot;                               // 原生：+1 再写一遍槽号
            cache[target + 2] = raw[record + 2];                          // Attribute
            cache[target + 3] = raw[record + 3];                          // ItemSection
            BinaryPrimitives.WriteUInt16LittleEndian(
                cache.AsSpan(target + 4, 2),
                BinaryPrimitives.ReadUInt16LittleEndian(raw.Slice(record + 4, 2)));   // ItemType u16
            cache[target + 6] = raw[record + 6];                          // ItemLevel
            for (int b = 7; b <= 16; b++) cache[target + b] = raw[record + b];        // OptIdx/Lvl R1..R5
            if (BinaryPrimitives.ReadUInt16LittleEndian(raw.Slice(record + 4, 2))
                + (raw[record + 3] << 9) == MasteryClearItemKey
                && raw[record + 17] != CacheEmptySlot)
            {
                raw[record + 17] = CacheEmptySlot;                        // 原生就地改写回帧缓冲
            }
            cache[target + 17] = raw[record + 17];                        // MasteryOptionIndex
            applied++;
        }

        return applied;
    }

    /// <summary>
    /// 缓存 → 客户端 C2 EE/01 帧（<b>纯函数</b>，原生 <c>sub_140412530</c>：只收
    /// 「槽位字节 ≠ 0xFF」的槽，按槽号升序打包；空缓存照样回 8B 头
    /// <c>[5]=0 [6]=0</c>）。长度字段大端（C2 帧规范，原生 <c>BYTE1(n8)</c> 在前）。
    /// </summary>
    internal static byte[] BuildClientFrame(byte[] cache, byte mode)
    {
        int occupied = 0;
        for (int slot = 0; slot < CacheSlots; slot++)
        {
            if (cache[slot * CacheStride + 1] != CacheEmptySlot) occupied++;
        }

        int total = ClientHeaderSize + ReplyRecordSize * occupied;
        byte[] frame = new byte[total];
        frame[0] = ClientMarker;
        frame[1] = (byte)(total >> 8);
        frame[2] = (byte)(total & 0xFF);
        frame[3] = ClientHead;
        frame[4] = ClientSub;
        frame[5] = (byte)(occupied != 0 ? 1 : 0);
        frame[6] = (byte)occupied;
        frame[7] = mode;

        int offset = ClientHeaderSize;
        for (int slot = 0; slot < CacheSlots; slot++)
        {
            if (cache[slot * CacheStride + 1] == CacheEmptySlot) continue;
            cache.AsSpan(slot * CacheStride, CacheStride).CopyTo(frame.AsSpan(offset, CacheStride));
            offset += CacheStride;
        }

        return frame;
    }
}
