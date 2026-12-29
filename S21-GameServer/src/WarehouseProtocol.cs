using System.Buffers.Binary;
using System.Text;

namespace MuServer.GameServer;

/// <summary>
/// Main warehouse open/read and save wire formats + the 240-slot model.
///
/// <para>★ 2026-10-29 P0-6：仓库不再只是「6000B 原样转发」—— 原生 <c>sub_1404BA590</c>
/// 把 240 × 25B DS 记录展开成 240 × 312B 槽（<c>sub_1403933B0</c> 解码 + 派生），按
/// 8 列 × 30 行占用格（<c>+1224</c>，<c>sub_1403928B0/140392760</c>）逐槽插入，存档时再
/// 用 <c>sub_140379720</c> 逆编码回 25B。本类承载该模型：<see cref="DecodeSlots"/> /
/// <see cref="EncodeItems"/>，栅格判定 <see cref="IsRegionFree"/>。</para>
/// </summary>
internal static class WarehouseProtocol
{
    static WarehouseProtocol() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    public const byte DataHead = 0x05;
    public const byte ReadSub = 0x00;
    public const byte CreatedSub = 0x01;
    public const byte SaveSub = 0x30;
    public const byte ClientNpcTalk = 0x30;
    /// <summary>CGNpcTalkTabChangeRecv (native dispatcher case 0x29).</summary>
    public const byte ClientNpcTabChange = 0x29;
    /// <summary>CGNpcTalkCloseRecv (native dispatcher case 0x31).</summary>
    public const byte ClientNpcTalkClose = 0x31;
    public const int NpcShopTabChangeRequestLength = 7;

    internal readonly record struct NpcShopTabChangeRequest(int NpcIndex, int TabIndex);

    internal static bool TryParseNpcShopTabChange(ReadOnlySpan<byte> frame, out NpcShopTabChangeRequest request)
    {
        request = default;
        if (frame.Length < NpcShopTabChangeRequestLength || frame[2] != ClientNpcTabChange) { return false; }
        request = new NpcShopTabChangeRequest((frame[4] << 8) | frame[5], frame[6]);
        return true;
    }
    public const byte ClientClose = 0x82;
    /// <summary>★ G-38①：CG 0x81 仓库金币存取（一手 = <c>sub_1404B9E60</c>，分发器 <c>case 129</c>；
    /// 线上可达 = <b>wire 0xC4 → 内码 0x81</b>，与 0x82←0xC0 / 0x83←0x9D 同出自 <c>sub_1401A4420</c> 重映射表）。
    /// 原生只读包 <c>[3]</c>（方向）与 <c>[4..7] i32</c>（金额）⇒ 本仓按下界要求 ≥8 字节
    /// （⚠ 客户端真帧长未被原生门控 = EVIDENCE GAP，不伪造具体长度）；
    /// 方向 0 = 背包→仓库、1 = 仓库→背包，<c>≥2</c> 原生直接 return（零回帧）。
    /// 回帧固定 12B <c>C1 0C B7 ⟨01 成 / 00 败⟩ ⟨仓钱 i32⟩ ⟨背包钱 u32⟩</c>（败时两钱字段清零）。</summary>
    public const byte ClientMoneyMove = 0x81;
    /// <summary>金币存取的方向字节（包 <c>[3]</c>）：0 存、1 取。<c>≥2</c> 原生直接 return（无回帧）。</summary>
    public const byte MoneyMoveDeposit = 0x00;
    public const byte MoneyMoveWithdraw = 0x01;
    /// <summary>★ G-36：CG 0x83（wire 0x9D → 内码 0x83）仓库密码操作；
    /// 一手 = <c>sub_1404BA3E0</c>（对象 <c>+1234</c> PW / <c>+1236</c> 锁）。</summary>
    public const byte ClientPassword = 0x83;
    /// <summary>原生角色载入时 <c>WarehouseLock = -1</c>（未解锁态）；开仓回帧随后按 PW&gt;0 推 1（锁）或 12（已解）。</summary>
    public const byte LockUnknown = 0xFF;
    public const int ItemCount = 240;
    public const int ItemRecordLength = ItemRecordDecoder.RecordSize;
    public const int ItemsLength = ItemCount * ItemRecordLength;
    public const int ReadReplyLength = 6040;
    public const int SaveRequestLength = 6048;
    public const int ReadItemsOffset = 32;
    public const int ReadMoneyOffset = 6032;
    public const int ReadPasswordOffset = 6036;
    public const int SaveItemsOffset = 23;
    public const int SaveMoneyOffset = 6024;
    public const int SavePasswordOffset = 6028;
    public const int SaveNumberOffset = 6032;
    public const int SaveAccountIndexOffset = 6040;

    /// <summary>仓库槽上界（含）：<c>0xEF</c>。原生 <c>sub_140395740/140394B80</c> 的 <c>n0xF0 &gt;= 0xF0 ⇒ 拒</c>。</summary>
    public const int SlotMax = 0xEF;

    /// <summary>扩展仓首槽（<c>0x78</c>）：该槽起要求 <c>sess+2004 ExtWarehouse ≥ 1</c>。</summary>
    public const int ExtSlotFirst = 0x78;

    /// <summary>仓库栅格列数（原生 <c>slot &amp; 7</c>）。</summary>
    public const int Columns = 8;

    /// <summary>基础区行上限（槽 0..119，原生 <c>row + height ≤ 15</c>）。</summary>
    public const int BaseRowLimit = 15;

    /// <summary>扩展区行上限（槽 120..239，原生 <c>row + height ≤ 30</c>）。</summary>
    public const int ExtRowLimit = 30;

    /// <summary>
    /// 取件手续费系数 <c>dword_14083F878 × dword_14083F888</c> = 0.1 × 0.4 = 0.04
    /// （脱壳镜像 <c>dump/GameServerU.exe</c> 直读双精度值）。
    /// </summary>
    public const double FeeScale = 0.1 * 0.4;

    /// <summary>有密码时手续费追加 <c>2 × Level</c>（<c>sub_1404B9DF0</c> 的 <c>if (a3)</c> 支）。</summary>
    public const int FeePasswordLevelBonus = 2;

    internal readonly record struct ReadReply(byte[] Items, int Money, short Password);

    public static byte[] BuildReadRequest(ClientSession session, int number)
    {
        byte[] body = new byte[30];
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(0, 2), checked((ushort)session.Id));
        WriteFixedAccount(body.AsSpan(2, 11), session.AccountId ?? string.Empty);
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(14, 4), number);
        BinaryPrimitives.WriteInt64LittleEndian(body.AsSpan(22, 8), session.JoinAccountIndex);
        return GameProtocol.BuildDevsFrame(DataHead, ReadSub, body);
    }

    public static bool TryParseReadReply(ReadOnlySpan<byte> frame, out ReadReply reply)
    {
        reply = default;
        if (!UpstreamReplyProtocol.TryReadHeader(frame, out UpstreamReplyProtocol.Header header)
            || header.Marker != GameProtocol.DevsMarker || header.Head != DataHead
            || header.SubHead != ReadSub || frame.Length != ReadReplyLength)
        {
            return false;
        }

        byte[] items = frame.Slice(ReadItemsOffset, ItemsLength).ToArray();
        int money = BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(ReadMoneyOffset, 4));
        short password = BinaryPrimitives.ReadInt16LittleEndian(frame.Slice(ReadPasswordOffset, 2));
        reply = new ReadReply(items, money, password);
        return true;
    }

    public static bool IsCreatedAck(ReadOnlySpan<byte> frame) =>
        UpstreamReplyProtocol.TryReadHeader(frame, out UpstreamReplyProtocol.Header header)
        && header.Marker == GameProtocol.DevsMarker && header.Head == DataHead
        && header.SubHead == CreatedSub && frame.Length == 32;

    public static bool TryReadIdentity(ReadOnlySpan<byte> frame, out ushort sessionId,
        out string accountId, out long accountIndex)
    {
        sessionId = 0;
        accountId = string.Empty;
        accountIndex = -1;
        if (frame.Length < 32) return false;
        sessionId = BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(10, 2));
        ReadOnlySpan<byte> account = frame.Slice(12, 11);
        int terminator = account.IndexOf((byte)0);
        if (terminator >= 0) account = account[..terminator];
        accountId = Encoding.GetEncoding("GBK").GetString(account);
        accountIndex = BinaryPrimitives.ReadInt64LittleEndian(frame.Slice(24, 8));
        return true;
    }

    public static byte[] BuildSaveRequest(ClientSession session, int number, int money, int password,
        ReadOnlySpan<byte> items)
    {
        if (items.Length != ItemsLength) throw new ArgumentException("Warehouse item blob must be 6000 bytes.", nameof(items));
        byte[] frame = new byte[SaveRequestLength];
        frame[0] = GameProtocol.DevsMarker;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), frame.Length);
        frame[5] = GameProtocol.DevsConstant;
        frame[6] = SaveSub;
        frame[8] = DataHead;
        items.CopyTo(frame.AsSpan(SaveItemsOffset, ItemsLength));
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(SaveMoneyOffset, 4), money);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(SavePasswordOffset, 4), password);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(SaveNumberOffset, 4), number);
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(SaveAccountIndexOffset, 8), session.JoinAccountIndex);
        return frame;
    }

    public static byte[] BuildOpenAck()
    {
        byte[] frame = new byte[12];
        frame[0] = 0xC3; frame[1] = 12; frame[2] = 0xB2; frame[3] = 0x02;
        return frame;
    }

    public static byte[] BuildMoneyUpdate(int warehouseMoney, uint characterMoney)
    {
        byte[] frame = new byte[12];
        frame[0] = 0xC1; frame[1] = 12; frame[2] = 0xB7; frame[3] = 0x01;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4, 4), warehouseMoney);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(8, 4), characterMoney);
        return frame;
    }

    /// <summary>
    /// ★ G-38①：CG 0x81 金币存取的 12B 回帧 —— 一手 = <c>sub_1404B9E60</c> 的
    /// <c>n28773569 = 0x01B70CC1</c>（成）与 <c>n28773569 = 0x00B70CC1</c>（败），
    /// 两者随后都经 <c>sub_14048E280(..., 12)</c> 发出；**败时载荷 v33 被置 0**（不是回显旧值），
    /// 故客户端按「钱数不变」自绘。成功载荷 = ⟨仓库钱 i32⟩⟨背包钱 u32⟩。
    /// </summary>
    public static byte[] BuildMoneyMoveResult(bool success, int warehouseMoney, long characterMoney)
    {
        byte[] frame = new byte[12];
        frame[0] = 0xC1; frame[1] = 12; frame[2] = 0xB7; frame[3] = (byte)(success ? 0x01 : 0x00);
        if (!success) return frame;   // 原生 reject 分支 v33 = 0 ⇒ 两个钱字段都是 0
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4, 4), warehouseMoney);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(8, 4), unchecked((uint)characterMoney));
        return frame;
    }

    /// <summary>开仓时的密码状态：原生 <c>C1 04 71 &lt;state&gt;</c>（<c>sub_14048E280</c> 四字节常量）。</summary>
    public static byte[] BuildPasswordState(short password, byte warehouseLock)
        => BuildPasswordResult(password <= 0 ? (byte)0 : warehouseLock == 0 ? (byte)12 : (byte)1);

    /// <summary>密码操作结果帧（解锁 12/10 · 设置 1/11/13 · 解除 0/13，常量见 <c>sub_1404BA3E0</c>）。</summary>
    public static byte[] BuildPasswordResult(byte state) => [0xC1, 0x04, 0x71, state];

    public static byte[] BuildItemList(ItemSlot[] slots, ItemTable itemTable)
    {
        if (slots.Length != ItemCount) throw new ArgumentException("Warehouse must contain exactly 240 slots.", nameof(slots));
        List<(byte Slot, byte[] Appearance)> used = new(ItemCount);
        for (int i = 0; i < ItemCount; i++)
        {
            ItemSlot slot = slots[i];
            if (slot.IsEmpty || slot.ItemIndex > ItemRecordDecoder.ItemIndexMax) continue;
            ItemDurability.ApplySlotDerivation(slot, itemTable);
            used.Add(((byte)i, slot.EncodeAppearance15()));
        }

        int length = 7 + (used.Count * 16);
        byte[] frame = new byte[length];
        frame[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(1, 2), checked((ushort)length));
        frame[3] = 0x31;
        frame[4] = 0;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(5, 2), checked((ushort)used.Count));
        for (int i = 0; i < used.Count; i++)
        {
            int at = 7 + i * 16;
            frame[at] = used[i].Slot;
            used[i].Appearance.CopyTo(frame, at + 1);
        }
        return frame;
    }

    public static byte[] BuildCloseReply() => [0xC1, 0x03, 0xCA];

    // ================================================================
    //  240 槽模型（原生 sub_1404BA590 装载 / sub_140379720 存回）
    // ================================================================

    /// <summary>240 个清空态槽（<c>sub_140378DE0</c> 语义）。</summary>
    public static ItemSlot[] CreateEmptySlots()
    {
        var slots = new ItemSlot[ItemCount];
        for (int i = 0; i < ItemCount; i++) slots[i] = ItemSlot.CreateCleared();
        return slots;
    }

    /// <summary>
    /// 6000B DS 记录 → 240 × 312B（原生 <c>sub_1404BA590</c>：逐槽清空 → <c>sub_1403933B0</c>
    /// 解码/派生 → <c>sub_140392970</c> 栅格插入；放不进栅格的记录<b>丢弃</b>，与原版一致）。
    /// </summary>
    public static ItemSlot[] DecodeSlots(ReadOnlySpan<byte> items, ItemTable table)
    {
        if (items.Length != ItemsLength)
            throw new ArgumentException("Warehouse item blob must be 6000 bytes.", nameof(items));
        ItemSlot[] slots = CreateEmptySlots();
        Span<bool> cells = stackalloc bool[ItemCount];
        for (int i = 0; i < ItemCount; i++)
        {
            ItemSlot slot = slots[i];
            if (!ItemRecordDecoder.DecodeInto(slot, items.Slice(i * ItemRecordLength, ItemRecordLength))) continue;
            ItemDurability.ApplySlotDerivation(slot, table);
            int width = 0, height = 0;
            table.TryGetSize(slot.ItemIndex, out width, out height);
            if (!FitsCellMap(cells, i, width, height))
            {
                slot.ClearInPlace();
                continue;
            }
            MarkCellMap(cells, i, width, height);
        }
        return slots;
    }

    /// <summary>240 × 312B → 6000B DS 记录（原生 <c>sub_140379720</c> 逆编码；空槽写空哨兵）。</summary>
    public static byte[] EncodeItems(ItemSlot[] slots)
    {
        if (slots.Length != ItemCount) throw new ArgumentException("Warehouse must contain exactly 240 slots.", nameof(slots));
        var items = new byte[ItemsLength];
        for (int i = 0; i < ItemCount; i++)
            ItemRecordEncoder.Encode(slots[i]).CopyTo(items, i * ItemRecordLength);
        return items;
    }

    /// <summary>
    /// 取件手续费（原生 <c>sub_1404B9DF0</c> 逐句）：
    /// <c>n = (int)(Level² × 0.1 × 0.4)</c>，有仓库密码时 <c>+ 2 × Level</c>；
    /// <c>n ≤ 0 ⇒ 1</c>；<c>n ≥ 1000 ⇒ 向下取整到百</c>；<c>n &lt; 100 ⇒ 原值</c>；否则向下取整到十。
    /// </summary>
    public static int ComputeFee(int level, short password)
    {
        int n = unchecked((int)((double)unchecked(level * level) * FeeScale));
        if (password != 0) n = unchecked(n + FeePasswordLevelBonus * level);
        if (n <= 0) return 1;
        if (n >= 1000) return 100 * (n / 100);
        if (n < 100) return n;
        return 10 * (n / 10);
    }

    /// <summary>槽栅格坐标（列/行；列 = <c>slot &amp; 7</c>，行 = <c>slot &gt;&gt; 3</c>）。</summary>
    public static (int Col, int Row) CellOf(int slot) => (slot & 7, slot >> 3);

    /// <summary>行上限：槽 0..119 为 15，120..239 为 30（<c>sub_1403928B0</c> 的 <c>n0x77 ≤ 0x77</c> 分段）。</summary>
    public static int RowLimitOf(int slot) => slot >= ExtSlotFirst ? ExtRowLimit : BaseRowLimit;

    /// <summary>
    /// 目标槽 <paramref name="anchor"/> 放 <paramref name="width"/>×<paramref name="height"/>
    /// 是否通过栅格门（边界 + 未与其它槽占区重叠）。原生 <c>sub_1403928B0</c>：
    /// <c>col+width &gt; 8 ⇒ 拒</c>、<c>row+height &gt; 15/30 ⇒ 拒</c>、任一格已被占 ⇒ 拒；
    /// 表未装载（宽高 0）视为不占格 ⇒ 放行（与原生零值同态）。
    /// </summary>
    public static bool IsRegionFree(ItemSlot[] slots, ItemTable table, int anchor, int width, int height,
        int ignoreSlot = -1)
    {
        if ((uint)anchor >= ItemCount || width < 0 || height < 0) return false;
        (int col, int row) = CellOf(anchor);
        if (col + width > Columns || row + height > RowLimitOf(anchor)) return false;
        for (int r = row; r < row + height; r++)
        {
            for (int c = col; c < col + width; c++)
            {
                int cell = r * Columns + c;
                if (IsCoveredByOther(slots, table, cell, anchor, ignoreSlot)) return false;
            }
        }
        return true;
    }

    private static bool IsCoveredByOther(ItemSlot[] slots, ItemTable table, int cell, int anchor, int ignoreSlot)
    {
        for (int s = 0; s < ItemCount; s++)
        {
            if (s == anchor || s == ignoreSlot) continue;
            ItemSlot other = slots[s];
            if (other.IsEmpty) continue;
            (int c, int r) = CellOf(s);
            int width = 0, height = 0;
            table.TryGetSize(other.ItemIndex, out width, out height);
            if (width <= 0 || height <= 0) continue;
            if (c + width > Columns || r + height > RowLimitOf(s)) continue;   // 原生越界记录不占格
            (int cellCol, int cellRow) = CellOf(cell);
            if (cellCol >= c && cellCol < c + width && cellRow >= r && cellRow < r + height) return true;
        }
        return false;
    }

    private static bool FitsCellMap(Span<bool> cells, int anchor, int width, int height)
    {
        if (width < 0 || height < 0) return false;
        (int col, int row) = CellOf(anchor);
        if (col + width > Columns || row + height > RowLimitOf(anchor)) return false;
        for (int r = row; r < row + height; r++)
            for (int c = col; c < col + width; c++)
                if (cells[r * Columns + c]) return false;
        return true;
    }

    private static void MarkCellMap(Span<bool> cells, int anchor, int width, int height)
    {
        (int col, int row) = CellOf(anchor);
        for (int r = row; r < row + height; r++)
            for (int c = col; c < col + width; c++)
                cells[r * Columns + c] = true;
    }

    private static void WriteFixedAccount(Span<byte> destination, string accountId)
    {
        destination.Clear();
        Encoding gbk = Encoding.GetEncoding("GBK", EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        int byteCount = gbk.GetByteCount(accountId);
        if (byteCount > destination.Length)
            throw new ArgumentException("Account ID exceeds the 11-byte DataServer field.", nameof(accountId));
        gbk.GetBytes(accountId.AsSpan(), destination);
    }

}
