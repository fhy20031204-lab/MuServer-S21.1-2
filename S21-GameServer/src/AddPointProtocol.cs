using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// 加点链路（Character Stat Add）—— 帧[2]=0xF3 / 帧[3]=0x06 的原版
/// <c>CGCharacterAddPointRecv</c>（入口 <c>sub_14041E6C0</c>）。
///
/// <para><b>★ 2026-09-17 晚终审定名（第三次订正）</b>：<c>F3 06</c> 才是加点，
/// <c>0x0F 00</c> 是洗点。两者<b>共用同一个 52B <c>C1 34 A0 11</c> 回帧</b>，
/// 是本项目来回误判三次的根因（见铁律 17）。</para>
///
/// <para><b>判据（为何是加点）</b>：</para>
/// <list type="number">
/// <item>入口读 <c>帧[4]</c> 并<b>当作属性下标</b>直接传给核心
///   <c>sub_1403FCC60(帧, 会话, 帧[4], 1)</c> —— 第 4 参恒为 <b>1</b>（每次加 1 点）。</item>
/// <item>核心按 <c>帧[4]</c> 选择会话偏移 232/236/240/244/248
///   （= <c>+0xE8/EC/F0/F4/F8</c>，基础五维）。</item>
/// <item>扣点、判上限，与「加点」语义完全吻合；洗点两者皆无。</item>
/// <item>调用点 <c>0x1404199AE</c> 是 CG 一级分发器 <c>sub_1404162C0</c> 的
///   <c>case 6</c>，且为<b>唯一调用者</b>。</item>
/// </list>
///
/// <para><b>分发路径</b>：<c>帧[2]=0xF3</c>（CG 一级 case 0xF3）→ 二级 switch
/// <c>帧[3]=0x06</c> → <c>sub_14041E6C0(帧, 会话号)</c>。</para>
///
/// <para><b>注意</b>：入口签名是 <c>(a1=帧基址, a2=会话号)</c>，<b>会话号本身</b>
/// 由分发器传入（洗点链路是从 <c>帧[0x0A]</c> 里读）。</para>
/// </summary>
internal static class AddPointProtocol
{
    // ---- CG 帧码 ----
    /// <summary>CG 一级消息码：<c>0xF3</c>（角色族）。</summary>
    public const byte CgFamily = GameProtocol.CgCharacterFamily;

    /// <summary>二级码：加点提交。</summary>
    public const byte SubAddPoint = 0x06;

    // ---- 请求帧偏移 ----
    /// <summary>属性下标 —— 原版 <c>帧[4]</c>，同时进回帧 <c>[4]=帧[4]+0x10</c>。</summary>
    public const int ReqOffsetStatIndex = 0x04;

    /// <summary>最小帧长（必须能读到 <c>帧[4]</c>）。</summary>
    public const int MinFrameLength = 5;

    /// <summary>加点的属性下标上界 —— 原版核心只认 0..4（五维），其余返回 0。</summary>
    public const int StatIndexCount = 5;

    /// <summary>每次加点固定加 1 点 —— 原版核心第 4 参硬编码常量 <c>1</c>。</summary>
    public const int PointsPerRequest = 1;

    // ---- 回帧 ----
    /// <summary>加点回帧与洗点<b>同形</b>：固定 52 字节，头 <c>C1 34 A0 11</c>。</summary>
    /// <summary>加点回帧固定 52 字节，头 <c>C1 34 A0 11</c>。
    ///
    /// <para>⚠ 2026-09-18：本常量与下面的构造器**原放在 <c>CommandResetProtocol</c> 里**
    /// （洗点文件），并被洗点复用 —— 那是**误植**。52B 帧常量
    /// <c>0x11A034C1</c> 在全伪码库中**只出现于加点 <c>sub_14041E6C0</c>**（4 处），
    /// 洗点 <c>sub_140324AC0</c> 只发 6B/12B ⇒ 已把 52B 构造器整体搬回本文件。</para>
    /// </summary>
    public const int ReplyLength = 52;

    /// <summary>
    /// 会话守卫失败 / 属性下标非法时的静默返回 —— 原版在
    /// <c>n &gt; 0x658F</c>、<c>sess[+0x18] != 3</c>、<c>sess[+0x80]</c> 非 1/6、
    /// <c>sess[+0x1E] &gt; 0</c>、<c>sess[+0xD68] != 0</c> 时<b>不回帧</b>。
    ///
    /// <para>注意与洗点的「回错误帧」不同：加点守卫失败是<b>彻底静默</b>
    /// （函数直接返回，连 <c>sub_14048E280</c> 都不调）。</para>
    /// </summary>
    public const bool SilentOnGuardFailure = true;

    /// <summary>
    /// 判定帧是否为本链路：<c>帧[2]==0xF3</c> 且 <c>帧[3]==0x06</c>。
    /// </summary>
    public static bool IsAddPoint(ReadOnlySpan<byte> frame)
    {
        return frame.Length >= MinFrameLength
            && frame[0] == 0xC1
            && frame[2] == CgFamily
            && frame[3] == SubAddPoint;
    }

    /// <summary>解析请求：取出属性下标（唯一字段）。</summary>
    public static bool TryParseRequest(ReadOnlySpan<byte> frame, out int statIndex)
    {
        statIndex = 0;
        if (!IsAddPoint(frame))
        {
            return false;
        }

        statIndex = frame[ReqOffsetStatIndex];
        return true;
    }

    /// <summary>
    /// 会话守卫 —— 原版 <c>sub_14041E6C0</c> 入口的四个条件（反汇编逐条核对
    /// <c>0x14041E6F4..0x14041E726</c>），全过才继续：
    /// <code>
    /// cmp dword ptr [rbx+18h], 3      ; 会话状态 == 3
    /// movzx eax, word ptr [rbx+80h]   ; 取 +0x80
    /// cmp ax, 1 / jz  ok              ;   == 1 放行
    /// cmp ax, 6 / jnz out             ;   == 6 也放行
    /// cmp byte ptr [rbx+1Eh], 0 / jg  ; 有符号 &lt;= 0
    /// cmp byte ptr [rbx+0D68h], 0 / jnz ; 忙标志 == 0
    /// </code>
    /// </summary>
    /// <param name="status">会话状态 <c>sess+0x18</c>。</param>
    /// <param name="usageWord">用途字 <c>(u16)sess+0x80</c>。**不是职业/形态码** ——
    /// 入口放行 <c>{1,6}</c>，但核心 <see cref="CoreStatGuard"/> 只放行 <c>1</c>。</param>
    /// <param name="flag30">有符号字节 <c>sess+0x1E</c>。</param>
    /// <param name="busy">互斥标志 <c>sess+0xD68</c>（非 0 表示忙）。</param>
    public static bool PassesGuard(int status, int usageWord, sbyte flag30, byte busy)
    {
        if (status != 3)
        {
            return false;
        }

        if (usageWord != 1 && usageWord != 6)
        {
            return false;
        }

        return flag30 <= 0 && busy == 0;
    }

    /// <summary>
    /// 核心 <c>sub_1403FCC60</c> 自己的守卫（反汇编 <c>0x1403FCC66</c>）：
    /// <code>
    /// cmp word ptr [rdx+80h], 1 / jnz out   ; **严格 == 1**
    /// cmp [rdx+0BCh], r9d       / jl  out   ; 可用点数 &gt;= 本次点数
    /// </code>
    ///
    /// <para><b>⚠ 与入口守卫不一致</b>：入口放行 <c>+0x80 ∈ {1,6}</c>，
    /// 核心只放行 <c>==1</c>。故 <c>+0x80 == 6</c> 是<b>死路径</b>
    /// （过得了入口、过不了核心，最终静默无效果）。</para>
    ///
    /// <para>实证：全库字节级扫描 <c>cmp word [reg+80h], 6</c> <b>命中 0 处</b>；
    /// 唯一与 <c>+0x80</c> 相关的 6 比较就在本入口 <c>0x14041E70B</c>。
    /// 而 <c>sub_1403C3150</c>（83 调用者的通用对象初始化helper）把该字段写成
    /// <c>setnz al / add ax,2</c> ⇒ <b>2 或 3</b>。见流水 §8.4。</para>
    /// </summary>
    /// <param name="usageWord">核心看到的 <c>(u16)sess+0x80</c>。</param>
    /// <param name="availablePoints">可用加点数 <c>sess+0xBC</c>。</param>
    /// <param name="points">本次请求点数。</param>
    public static bool CoreStatGuard(int usageWord, int availablePoints, int points) =>
        usageWord == 1 && availablePoints >= points;

    /// <summary>
    /// 属性下标是否可加点 —— 原版核心 <c>sub_1403FCC60</c> 的 switch：
    /// 只有 0..4 映射到会话偏移 232/236/240/244/248，其余一律返回 0。
    /// </summary>
    public static bool IsValidStatIndex(int statIndex) =>
        statIndex >= 0 && statIndex < StatIndexCount;

    /// <summary>
    /// 会话偏移 —— 属性下标 → 基础五维地址（原版
    /// <c>n248 = 232/236/240/244/248</c>，即 <c>+0xE8/EC/F0/F4/F8</c>）。
    /// </summary>
    public static int SessionOffsetFor(int statIndex) => 232 + statIndex * 4;

    /// <summary>
    /// 构造 52B 洗点应答帧 <c>C1 34 A0 11</c>。
    ///
    /// <para>槽表（live 取证，见 <c>_gs_addpoints_tables_live.md</c> §六）：</para>
    /// <code>
    /// [0..3]   C1 34 A0 11
    /// [4]      帧[4] + 0x10                （请求帧第 4 字节回显 + 0x10）
    /// [6..7]   min(合计 Vit, 65000)        u16
    /// [8..9]   min(合计 Dex, 65000)        u16
    /// [0xA..B] min(合计 Str, 65000)        u16
    /// [0xC..F] sess+0x910                  i32（重置计数域；日志里的 "Reset: %d"）
    /// [0x10..13] (int)min(f32[sess+0x168]+f32[sess+0x100], 65000.0f)
    /// [0x14..17] (int)min(f32[sess+0x16C]+f32[sess+0x10C], 65000.0f)
    /// [0x18..1B] 槽0 + 槽1
    /// [0x1C..1F] 槽3 + 槽4
    /// [0x20..33] [+0x12C]+[+0xE8] 等五对（各 i32）
    /// </code>
    /// <para>发送原语 <c>sub_14048E280(会话号, 帧基址, 52)</c>。</para>
    /// </summary>
    public static byte[] BuildReply(byte requestByte4, CharacterAttributes attrs)
    {
        var frame = new byte[ReplyLength];
        frame[0] = 0xC1;
        frame[1] = (byte)ReplyLength;   // 0x34
        frame[2] = 0xA0;
        frame[3] = 0x11;
        frame[4] = (byte)(requestByte4 + 0x10);

        // ---- [6..7]：**随请求[4] 变化**（原版 0x14041E762 `sub ecx,2 / jz` / `cmp ecx,1 / jnz`）----
        //   ==2 → HIWORD(v18) = (int)(i32[sess+0x168] + f32[sess+0x100])
        //   ==3 → HIWORD(v18) = (int)(i32[sess+0x16C] + f32[sess+0x10C])
        //   其他 → **根本不写**（保持前面 32 位清零的结果 = 0）
        //   溢出：v11 > 65000.0f 时写 -536，即 0xFDE8 = 65000 的 u16 形态。
        float? selected = requestByte4 switch
        {
            2 => attrs.SessInt168 + attrs.SessFloat100,
            3 => attrs.SessInt16C + attrs.SessFloat10C,
            _ => null,
        };

        if (selected is float pairValue)
        {
            ushort slot = pairValue <= CharacterAttributes.ClampCeiling
                ? (ushort)(int)pairValue
                : CharacterAttributes.ClampCeiling;
            BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(0x06, 2), slot);
        }

        // ---- [8..9] / [0xA..0xB]：两对 i32 的 **32 位和** 再 clamp 65000（小端）----
        WriteClampedPairSum(frame, 0x08, attrs.SessInt174, attrs.SessInt178);
        WriteClampedPairSum(frame, 0x0A, attrs.SessInt144, attrs.SessInt148);

        // ---- [0xC..0xF]：**sess+0xBC = 可用加点数**（不是 0x910 —— 那是洗点路径口径）----
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(0x0C, 4), attrs.LevelUpPoints);

        // ---- [0x10..0x13] / [0x14..0x17]：(int)(i32 + f32)，**不 clamp**（原版只做截断）----
        BinaryPrimitives.WriteInt32LittleEndian(
            frame.AsSpan(0x10, 4), (int)(attrs.SessInt168 + attrs.SessFloat100));
        BinaryPrimitives.WriteInt32LittleEndian(
            frame.AsSpan(0x14, 4), (int)(attrs.SessInt16C + attrs.SessFloat10C));

        // ---- [0x18..0x1B] / [0x1C..0x1F]：上述两对和的**裸和**（不 clamp）----
        BinaryPrimitives.WriteInt32LittleEndian(
            frame.AsSpan(0x18, 4), attrs.SessInt144 + attrs.SessInt148);
        BinaryPrimitives.WriteInt32LittleEndian(
            frame.AsSpan(0x1C, 4), attrs.SessInt174 + attrs.SessInt178);

        // ---- [0x20..0x33]：五对「基础 + 装备加成」的 i32 原值（不 clamp）----
        for (int stat = 0; stat < CharacterAttributes.StatCount; stat++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(0x20 + stat * 4, 4), attrs.Total(stat));
        }

        return frame;
    }

    /// <summary>
    /// 两 i32 相加后 clamp 到 65000，按 <b>小端</b> 写进 u16 槽。
    /// 判据是 <b>32 位和</b>（原版 <c>lea r8d,[rax+rcx] / cmp r8d,0FDE8h / jle</c>），
    /// 不可先截 u16；溢出写 65000（不是 wrap）。负和按无符号位写入（<c>(ushort)</c> 保位）。
    /// </summary>
    private static void WriteClampedPairSum(Span<byte> frame, int offset, int a, int b)
    {
        int sum = a + b;
        ushort value = sum <= CharacterAttributes.ClampCeiling ? (ushort)sum : CharacterAttributes.ClampCeiling;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.Slice(offset, 2), value);
    }

    /// <summary>
    /// 加点核心返 0 时的 52B 帧：**仅头部 + <c>[4]=0</c>**，其余按 0 填。
    ///
    /// <para><b>★ 与其它帧不同，这个帧在原版里是「未初始化栈」</b>：`sub_14041E6C0` 在
    /// <c>LABEL_21</c> 发帧时，<c>v18</c> 只被写过 <c>LODWORD(v18)=0x11A034C1</c> 与
    /// <c>BYTE4(v18)=0</c>，<c>[5..51]</c> **从未赋值** ⇒ 原版这帧的载荷是**不确定的**。
    /// 重写版按 0 填（确定性），**这是有意为之的差异** —— 复刻未初始化内存既无意义也不可复现。</para>
    /// </summary>
    public static byte[] BuildFailureReply()
    {
        var frame = new byte[ReplyLength];
        frame[0] = 0xC1;
        frame[1] = (byte)ReplyLength;
        frame[2] = 0xA0;
        frame[3] = 0x11;
        frame[4] = 0;
        return frame;
    }

}
