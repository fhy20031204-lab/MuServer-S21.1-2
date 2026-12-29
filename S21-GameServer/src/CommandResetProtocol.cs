using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// 洗点链路（Stat Reset）—— <b>DG（DEVS）帧</b> <c>head[8]=0x0F / sub[6]=0x00</c> 的原版
/// <c>CCommandManager::DGCommandResetRecv</c>（入口 <c>sub_140324AC0</c>，
/// 大小 <c>0x1474</c>，1038 条指令，106 基本块）。
///
/// <para><b>★★ 2026-09-18 方向订正（重要）</b>：本链路早先被当作 <b>CG（客户端）帧</b>接线 ——
/// <b>那是错的</b>。它是 <b>DG（DataServer → GameServer）帧</b>：</para>
/// <list type="number">
/// <item><b>分发器按帧 +8 分派</b>：<c>sub_1403423F0</c> 的 switch 表达式是
/// <c>switch ( *(_BYTE *)(n916916417 + 8) )</c> —— <c>+8</c> 正是 <b>DEVS 帧的 head 位</b>；
/// 而 CG 分发器 <c>sub_1404162C0</c> 的 switch 打在<b>调用方传入的码</b>（客户端帧 <c>[2]</c>）。</item>
/// <item><b>case 是 <c>0xF</c>，内层按 <c>帧[6]</c> 分派</b>（<c>+6</c> 正是 <b>DEVS 帧的 sub 位</b>）：
/// <code>
/// case 0xF:
///   switch ( *(_BYTE *)(n916916417 + 6) )
///   {
///     case 0:
///       sub_140324AC0((__int64)&amp;off_140B6EF78, n916916417);
/// </code></item>
/// <item><b>入口读的偏移全是 DEVS 布局</b>：<c>+0x0A</c> 会话(u16) · <c>+0x0C</c> 账号串 ·
/// <c>+0x18</c> 句柄 · <c>+0x2C/0x30/0x34</c> 三个预算 —— 与
/// <see cref="CharacterOpsProtocol"/> 记录的 DG 请求布局
/// （<c>DgOffsetSession=10 / Account=12 / Handle=24</c>）逐项一致。</item>
/// <item><b>CG 分发器没有该 case</b>：<c>sub_1404162C0</c> 的 136 个 case 里没有 <c>0x0F</c>，
/// 其 <c>default</c> 只打 <c>[PacketNormalUnk][Head:%X]</c> 日志、<b>不转发</b>。</item>
/// </list>
/// <para>⇒ 早先的写法（要求 <c>帧[0] ∈ {C1,C2,C3,C4}</c> ∧ <c>帧[2]==0x0F</c>）<b>永远匹配不上真帧</b>，
/// 该链路从真实客户端不可达。**偏移是对的、守卫与接线是错的** —— 故本次只改守卫与分派位置，
/// 请求字段解析与回帧构造保持不变。</para>
///
/// <para><b>★ 2026-09-17 晚身份订正</b>：本链路早先被记为「加点」，<b>是错的</b>。
/// 函数自己的日志串给出了权威名字：</para>
/// <code>
/// 140325dd2  lea r8,  "[CommandReset][%s][%s] - (Reset: %d)"
/// 140325e07  lea rdx, "[DGCommandResetRecv] Invalid Account [%..."
/// 140325e1c  lea r8,  "CCommandManager::DGCommandResetRecv"
/// </code>
/// <para>配套配置键 <c>CommandResetSwitch</c> / <c>CommandResetType</c> /
/// <c>CommandResetEnable_AL0/AL1/AL2…</c>（<c>sub_14044B120</c> 读取）说明这是
/// <b>按账号等级分档开关的洗点功能</b>。函数名里的 <c>DG</c> 前缀也与本次方向订正自洽。</para>
///
/// <para><b>为何能确定不是加点</b>：穷举全函数对帧基址 <c>rsi</c> 的所有偏移访问，
/// 只有 <c>[0x0A][0x0C][0x18][0x2C][0x30][0x34]</c> 六处，
/// <b>既没有属性索引也没有加点点数</b> —— 加点必须携带这两个参数，洗点不需要
/// （洗点把已分配点整体回收）。</para>
///
/// <para><b>分发键</b>：<c>帧[8]=0x0F</c>（DEVS head）进 <c>sub_1403423F0</c> 的
/// <c>case 0xF</c>，再按 <c>帧[6]</c>（DEVS sub）做二级分派（19 路）。反汇编实证：</para>
/// <code>
/// 1403429b8  movzx eax, byte ptr [rbx+6]     ; 帧[6] = 二级码（DEVS sub）
/// 1403429bc  cmp eax, 12h                    ; 19 路
/// 1403429d2  mov rdx, rbx                    ; a2 = 帧基址
/// 1403429d5  lea rcx, off_140B6EF78          ; a1 = CCommandManager 对象头
/// 1403429dc  call sub_140324AC0
/// </code>
/// <para>注意 <c>a1</c> <b>不是会话对象</b> —— 0x0F 家族拿到的是
/// <c>off_140B6EF78</c>（命令管理器对象头），会话由 <c>帧[0xA]</c> 经
/// <c>qword_14A0FAE38[会话号]</c> 查得。</para>
/// </summary>
internal static class CommandResetProtocol
{
    // ---- DG（DEVS）帧码 ----
    /// <summary>
    /// DEVS <b>head</b>：<c>0x0F</c>（帧 <c>[8]</c>；<c>sub_1403423F0</c> 的 <c>case 0xF</c>）。
    ///
    /// <para>⚠ 本常量原名 <c>CgFamily</c>，2026-09-18 订正为 <c>DgHead</c> ——
    /// 它是 <b>DataServer → GameServer</b> 方向的 head，不是客户端帧的一级码。</para>
    /// </summary>
    public const byte DgHead = 0x0F;

    /// <summary>DEVS <b>sub</b>：洗点（<c>帧[6] == 0x00</c>）。</summary>
    public const byte SubReset = 0x00;

    /// <summary>请求帧最小长度（预算 3 结束于 <c>0x34+4 = 0x38</c>）。</summary>
    public const int RequestMinLength = 0x38;

    // ---- 请求帧偏移（已穷举全函数的 rsi 相对访问）----
    public const int ReqOffsetSession = 0x0A;   // u16  会话号（< 0x6590 才有效）
    public const int ReqOffsetAccount = 0x0C;   // char* 账号串（与 sess+0x83 做 strcmp）
    public const int ReqOffsetHandle = 0x18;    // i64   句柄（与 sess+8 比对；-2 通配）
    public const int ReqOffsetBudget1 = 0x2C;   // i32   预算 1
    public const int ReqOffsetBudget2 = 0x30;   // i32   预算 2
    public const int ReqOffsetBudget3 = 0x34;   // i32   预算 3

    /// <summary>会话号上界 —— 原版 <c>cmp … &lt; 0x6590u</c>。</summary>
    public const int SessionCeiling = 0x6590;

    // ---- 回帧 ----
    //
    // ★★ 2026-09-18 订正：本链路**不发 52B 属性快照帧**。
    //
    // 早先这里定义 `ReplyLength = 52` + 头 `C1 34 A0 11`，那是**从加点链路误植过来的**。
    // 一手证据（穷举 sub_140324AC0 全部发送点 + 全部 callee）：
    //   · sub_140324AC0 内**只有 2 处** sub_14048E280 调用：6B 与 12B；
    //   · 52B 帧常量 0x11A034C1(295711937) **只出现在加点 sub_14041E6C0**（4 处），
    //     洗点内 0 处；其 27 个 callee 里也**没有一个**发 52B；
    //   · 洗点也不调用加点入口。
    // ⇒ 52B 快照帧是**加点专有**，洗点用 6B/12B。原实现等于把加点的回帧搬到了洗点。
    //
    // ★★ 2026-09-27 第一百零九轮补一条**辨析**（上一条订正**维持不动**，此处只防误读）：
    // 协议里有**两个不同的 52B 帧**，上文与 §四-23 各指其一，**不是同一个**：
    //   · **52B-A** = 头 `C1 34 A0 11`（LODWORD 0x11A034C1）= **加点专有**，构造器 `AddPointProtocol`。
    //     ↑ 上文三条证据全部是关于 52B-A 的，结论正确、维持。
    //   · **52B-B** = 头 `C1 34 55 57`（LODWORD 0x575534C1）= **重算通知**，由原版
    //     `sub_1404018B0` 尾部发出，构造器 `CharacterRecalc.BuildRecalcNotifyFrame`
    //     （★ 生产零调用，代码地图 §四-23 的争点）。
    // 两者**同为 52 字节且同以 `C1 34` 开头** ⇒ 引用「52B 帧」时必须写全 A/B，否则必然串
    // （本轮实测踩过一次：据此差点把上文判成错的）。
    // ★ 另据本轮一手实测：本函数对应的 `sub_140324AC0` **确实调 `sub_1404018B0` 两次**
    //   （0x140325a89 / 0x140325db5）⇒ **洗点是 52B-B 的确认触发点**，
    //   与「不发 52B-A」毫不矛盾（两条帧各走各的）。⚠ 52B-B 的**生产接线仍开**，本文件未动。

    /// <summary>
    /// 洗点**短回执**（6B）：<c>C1 06 7E 03 ⟨u16⟩</c>，其中 u16 取自 <c>sess+4372</c>。
    /// 长度字段 <c>[1] = 0x06 = 6</c> = 实发长度（自洽）。
    /// </summary>
    public const uint ReplyShortA = 0x037E06C1;   // 58590913

    /// <summary>短回执长度。</summary>
    public const int ReplyShortALength = 6;

    /// <summary>
    /// 洗点**结果帧**（12B）：<c>C1 0C FD 13 …</c>。
    /// 长度字段 <c>[1] = 0x0C = 12</c> = 实发长度（自洽）。
    /// </summary>
    public const uint ReplyResult = 0x13FD0CC1;   // 335350977

    /// <summary>结果帧长度。</summary>
    public const int ReplyResultLength = 12;

    /// <summary>
    /// ⬜ **回帧载荷尚未取证**（2026-09-18）：两个帧的**帧头与长度已坐实**，
    /// 但各自的**触发分支与载荷槽位**未还原 ⇒ 本类**不提供回帧构造**，
    /// 避免再出现「照抄加点」这类误植。
    /// </summary>
    public const bool ReplyLayoutPending = true;

    /// <summary>错误码：预算 1 超限（<c>帧[0x2C] &gt;= dword_1444D69FC[shape]</c>）。</summary>
    public const byte ErrorBudget1 = 0x81;

    /// <summary>错误码：预算 2 超限（<c>帧[0x30] &gt;= dword_1444D6A0C[shape]</c>）。</summary>
    public const byte ErrorBudget2 = 0x82;

    /// <summary>错误码：预算 3 超限（<c>帧[0x34] &gt;= dword_1444D6A1C[shape]</c>）。</summary>
    public const byte ErrorBudget3 = 0x83;

    // ---- 预算上限三表（live 实测真值；见 _gs_addpoints_tables_live.md §三）----

    /// <summary><c>dword_1444D69FC</c>（预算上限 A）。按 <c>sess+0x7DC</c> 行索引。</summary>
    private static readonly int[] BudgetTableA =
    [
        10000, 10000, 10000, 10000, 10000, 10000, 10000, 10000, 10000, 10000, 10000, 10000, // [0..11]
        1, 1, 1, 1,                                                                          // [12..15]
        0, 0, 0, 0,                                                                          // [16..19]
        100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100,      // [20..35]
        1, 0, 1, 1, 1, 1,                                                                    // [36..41]
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,                                      // [42..57]
        400, 400, 400, 400,                                                                  // [58..61]
        1000, 1000,                                                                          // [62..63]
    ];

    /// <summary><c>dword_1444D6A0C</c>（预算上限 B）—— A 的错位窗口（+8 项）。</summary>
    private static readonly int[] BudgetTableB =
    [
        10000, 10000, 10000, 10000, 10000, 10000, 10000, 10000, // [0..7]
        1, 1, 1, 1,                                             // [8..11]
        0, 0, 0, 0,                                             // [12..15]
        100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, // [16..31]
        1, 0, 1, 1, 1, 1,                                       // [32..37]
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,         // [38..53]
        400, 400, 400, 400,                                     // [54..57]
        1000, 1000, 1000, 1000,                                 // [58..61]
    ];

    /// <summary><c>dword_1444D6A1C</c>（预算上限 C）—— A 的错位窗口（+4 项）。</summary>
    private static readonly int[] BudgetTableC =
    [
        10000, 10000, 10000, 10000,                             // [0..3]
        1, 1, 1, 1,                                             // [4..7]
        0, 0, 0, 0,                                             // [8..11]
        100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, // [12..27]
        1, 0, 1, 1, 1, 1,                                       // [28..33]
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,         // [34..49]
        400, 400, 400, 400,                                     // [50..53]
        1000, 1000, 1000, 1000,                                 // [54..57]
    ];

    /// <summary>
    /// 判定 DEVS 帧是否为本链路：<c>[0]==0x38</c> ∧ <c>[6]==0x00</c>(sub) ∧ <c>[8]==0x0F</c>(head)。
    ///
    /// <para><b>★ 2026-09-18 订正</b>：原实现要求 <c>帧[0] ∈ {C1,C2,C3,C4}</c> 且 <c>帧[2]==0x0F</c>
    /// —— 那是 <b>CG 帧</b>的形态，永远匹配不上真帧（本链路是 DG 方向，见类注释）。
    /// 实测证据：CG 分发器 <c>sub_1404162C0</c> 的 136 个 case 里没有 <c>0x0F</c>，
    /// 且其 <c>default</c> 只记日志不转发。</para>
    /// </summary>
    public static bool IsCommandReset(ReadOnlySpan<byte> frame)
    {
        return frame.Length >= GameProtocol.DevsHeaderLength
            && frame[0] == GameProtocol.DevsMarker      // 0x38
            && frame[6] == SubReset                      // DEVS sub
            && frame[8] == DgHead;                       // DEVS head
    }

    /// <summary>请求帧解析结果的只读视图。</summary>
    public readonly record struct ResetRequest(
        ushort Session,
        long Handle,
        int Budget1,
        int Budget2,
        int Budget3);

    /// <summary>尝试从帧解析请求字段。帧过短（&lt; <see cref="RequestMinLength"/>）时返回 false。</summary>
    public static bool TryParseRequest(ReadOnlySpan<byte> frame, out ResetRequest request)
    {
        request = default;
        if (frame.Length < RequestMinLength)
        {
            return false;
        }

        request = new ResetRequest(
            BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(ReqOffsetSession, 2)),
            BinaryPrimitives.ReadInt64LittleEndian(frame.Slice(ReqOffsetHandle, 8)),
            BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(ReqOffsetBudget1, 4)),
            BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(ReqOffsetBudget2, 4)),
            BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(ReqOffsetBudget3, 4)));
        return true;
    }

    /// <summary>
    /// 预算三校验 —— 原版在 <c>0x140324B7A..0x140324BA7</c> 连续比较三次。
    ///
    /// <para><b>方向是「必须小于」（2026-09-17 live 反汇编实证）</b></para>
    /// <code>
    /// 140324b59  movsxd r9, dword ptr [rbx+7DCh]     ; r9 = shape
    /// 140324b6b  mov [rbx+888h], r13d                ; sess[+0x888] = 0
    /// 140324b72  mov edi, dword_1444D69FC[r15+r9*4]  ; 表 A[shape]
    /// 140324b7a  cmp [rsi+2Ch], edi
    /// 140324b7d  jb  short loc_140324B87             ; 帧 &lt; 表 → **通过**
    /// 140324b7f  mov r8d, 81h                        ; 帧 &gt;= 表 → 错误码 0x81
    /// </code>
    /// <para>即三个预算字段是本次请求携带的额度；<b>额度达到或超过该形态上限即被拒</b>。
    /// 原版是嵌套 <c>if</c>（通过 A 才查 B，通过 B 才查 C），顺序不可换。</para>
    /// </summary>
    /// <param name="form">会话形态索引（<c>sess+0x7DC</c>）。</param>
    /// <returns>通过返回 <c>0</c>；否则返回 <see cref="ErrorBudget1"/>/<see cref="ErrorBudget2"/>/<see cref="ErrorBudget3"/>。</returns>
    public static byte ValidateBudgets(int form, int budget1, int budget2, int budget3)
    {
        if (budget1 >= BudgetAt(BudgetTableA, form))
        {
            return ErrorBudget1;
        }

        if (budget2 >= BudgetAt(BudgetTableB, form))
        {
            return ErrorBudget2;
        }

        if (budget3 >= BudgetAt(BudgetTableC, form))
        {
            return ErrorBudget3;
        }

        return 0;
    }

    /// <summary>
    /// 额度扣减 —— 原版 <c>0x140324C6C..0x140324C8B</c>：
    /// <c>sess[+0xD8] = max(sess[+0xD8] - 额度, 0)</c>，其中额度取
    /// 容器区间值或回落 <c>dword_1444D69CC[shape]</c>（本部署容器恒空 → 回落）。
    /// </summary>
    /// <param name="available">当前额度（原版 <c>sess+0xD8</c>）。</param>
    /// <param name="form">会话形态索引。</param>
    /// <param name="remaining">扣减后的额度。</param>
    /// <returns>额度充足返回 true；不足返回 false 且 <paramref name="remaining"/> 为原值
    /// （原版 <c>jl</c> 跳过重置）。</returns>
    /// <summary>
    /// 金币判定 + 扣减 —— 原码 <c>sub_140324AC0:255..277</c>：
    /// <c>v16 = 价目[shape]（== -1 时兜底 dword_1444D69CC[shape]）；if (money &gt;= v16)
    /// { money = max(money - v16, 0); 发金币帧; 进写入块 }</c>。
    /// <para>价目向量 <c>v12[shape+6]</c> 的容器装载器未定位 ⇒ 本仓按原码兜底列取值
    /// （<see cref="TierTables.DefaultQuota"/>；实测脱壳镜像该表整段未初始化，
    /// 值来自早前 live 取证）。不足 ⇒ 返回 false，原码**整块跳过**（不是只跳过扣钱）。</para>
    /// </summary>
    public static bool TryDeductMoney(long availableMoney, int form, out long remainingMoney)
    {
        int cost = TierTables.DefaultQuota(form);
        if (availableMoney < cost)
        {
            remainingMoney = availableMoney;
            return false;
        }

        remainingMoney = Math.Max(availableMoney - cost, 0);
        return true;
    }

    private static int BudgetAt(int[] table, int form)
    {
        if (form < 0 || form >= table.Length)
        {
            // 原版越界读相邻表内存，行为未定义；重写版取 0 = 「零容忍」：
            // 任何 budget >= 0 都被拒（budget1 >= 0 恒真），与「越界不应放行」一致。
            return 0;
        }

        return table[form];
    }

}
