namespace MuServer.GameServer;

// <summary>
// ★ 第一百轮（2026-09-25）：CG 0x10 走路 + CG 0x0E 心跳 —— 帧层 + 守卫链 + 坐标写点 + 视口广播。
//
// <para><b>取证来源（一手伪码全文，本刀新取）</b>：</para>
// <list type="bullet">
// <item>0x10 CGPositionRecv = <c>sub_14041C0E0</c>（<c>.ida-mcp/_r100_0x10_CGPositionRecv.c</c> 全文，4,745 B）；</item>
// <item>0x0E CGLiveClientRecv = <c>sub_14041BF40</c>（<c>.ida-mcp/_r100_0x0E_CGLiveClientRecv.c</c> 全文，2,507 B）；</item>
// <item>分发器 <c>sub_1404162C0</c> case 16 调用形态（<c>0x140416446..459</c> 反汇编）：
//   <c>rcx=帧 / r9d=-1 / r8d=槽号 / edx=0</c> —— <b>a2 恒 0、a4 恒 -1</b>，
//   故伪码里所有 <c>a2 != 0</c> 分支在生产不可达；</item>
// <item>同族参照：S13 MuEmu <c>Protocol.cpp:1672 CGPositionRecv</c> +
//   <c>Protocol.h PMSG_POSITION_SEND</c>（92 轮同款跨树对照，只作字段命名/帧长旁证，语义以 S21 伪码为准）。</item>
// </list>
//
// <para><b>S21 走路帧布局（伪码一手：+3=X、+5=Y）</b>：
// <c>C1 [size] 10 [X] [skillH] [Y] [skillL] [tgt_lo] [tgt_hi]</c> ——
// 帧[4]&lt;&lt;8|帧[6] = 技能号、帧[8..9] = 目标槽号（<c>sub_1402BCD80 CheckJuper</c> 的入参）。
// ⚠ 比经典 MU（S13 <c>PMSG_POSITION_RECV</c> 仅 C1/size/10/X/Y）多出技能上下文 3 字节 —— 两代帧不兼容，
// 帧长以真机采集为准（本刀解析门 ≥6，瞬移支未消费的字段不设门）。</para>
//
// <para><b>已知偏差（全部登记，不得当作已验收）</b>：</para>
// <list type="bullet">
// <item><b>CheckJuper 普通走路支跳过</b>（<c>sub_1402BCD80</c> + <c>sub_1402BC930
//   CheckConditionForJumper</c>）—— 普通走路（TemporalSkillIndex==0）时帧[8..9] 的合法取值存在静态死结
//   （目标槽门要求合法对象，玩家==目标又拒），需真帧定案；跳过 = 比原版宽容（少一个反作弊门），
//   与 94 轮 CombatPipeline 的 TargetFilter 尾段处置同款。
//   ★ 2026-10-30：**跳跃支（TemporalSkillIndex != 0）已实装** —— 0x19 成功施放跳类技能写
//   <c>+5032/+5040</c>，0x10 解析帧[4]&lt;&lt;8|[6] 技能号与[8..9]目标槽，按 <c>sub_1402BCD80</c>
//   全门序校验（目标对象/白名单/技能号一致/Range）后写坐标并清态；普通走路支保持跳过。</item>
// <item><b>sub_1404A9360 = gObjCheckMapTile(obj, 2) 站位居门跳过</b>（宽容；本仓
//   <see cref="MapCollisionTables"/> 只有落点判据 bit2/4，无 stand 占位读写面）；</item>
// <item><b>走路距离门常量</b> —— ★ 2026-11-03 R206 订正：<c>dword_1444D43BC/43C0</c> **不是「静态 0 无写者」**，
//   它们就是 Common.dat 的 <c>AntihackOnTeleportDistanceX/Y</c>（`gs_key_gates.tsv` 的
//   `cfg_disp 0x0EECC/0x0EED0`，部署件 = 200；读者各 1 处，落在 0x10 handler `0x14041C218/0x14041C246`）。
//   本仓 0x10 门已按配置键走 <see cref="IsWithinTeleportDelta"/>；<see cref="MaxWalkDeltaDefault"/>=15
//   只是**台架专用**默认参数（生产无调用点），不得当成原版阈值引用；</item>
// <item><b>地图占位位图维护（清旧格/置新格 bit1）未实装</b> —— 52 轮碰撞位图只读；
//   影响面 = 怪物寻路（未实装），主链不受影响；</item>
// <item><b>心跳检测支未实装</b>（延迟 <c>dword_1444D4348/434C</c>、速度 <c>dword_1444D4340/4344</c>）——
//   四常量静态全 0 且全库无写者 ⇒ 原版默认配置下检测关闭，重写版跳过 = 与默认配置等价；
//   心跳帧长同理以真帧为准（本刀不读载荷）。</item>
// </list>
// </summary>
internal static class MovementProtocol
{
    /// <summary>CG 心跳（原版名映射器 <c>sub_140280270</c>：CGLiveClientRecv）。</summary>
    public const byte CgLiveClient = 0x0E;

    /// <summary>CG 走路（CGPositionRecv，分发器 case 16）。</summary>
    public const byte CgPosition = 0x10;

    /// <summary>
    /// ★ step7（2026-10-02）：CG 普通走路（<b>内码 0xD7 ← wire 0xA2</b>，分发器 case 215 →
    /// <c>sub_14041CED0</c>）。原版台账此行旧名「AntiHack::MapMoveDistance」是 v2 名映射器
    /// 把反外挂日志串错当函数名 —— 函数真身 = 普通走路 handler（含反外挂距离门）。
    /// 采集 ×22 的「wire 0xA2 quest」帧实为走路帧（<c>c1 07 a2 11 ae ff 4d</c> =
    /// X=0x11 Y=0xae 路径 0xff 0x4d），107 轮 quest 判读不受影响（quest 写侧 = 内码 0xA2 ← wire 0xB3）。
    /// </summary>
    public const byte CgWalk = 0xD7;

    /// <summary>GC 位置广播帧码（S13 <c>PROTOCOL_CODE3</c>；S21 伪码 <c>v32 = 76</c>）。</summary>
    public const byte GcPosition = 0x4C;

    /// <summary>本族码集（0x0E 心跳 + 0x10 位移/弹回 + 0xD7 普通走路；分发器 case 14/16/215）。</summary>
    public static bool IsMovementFamilyCode(byte code) => code is CgLiveClient or CgPosition or CgWalk;

    /// <summary>对象槽号门（伪码 <c>a3 &gt; 0x658F → return</c>；与五重门同值 25999）。</summary>
    public const int MaxSlot = 0x658F;

    /// <summary>CC 族地图走路限速窗（伪码 <c>GetTickCount() - +1372 &lt; 0x3E8 → return</c>）。</summary>
    public const int ChaosCastleWalkLimitMs = 0x3E8;

    /// <summary>走路距离门默认值（原版常量静态 0 无写者 ⇒ 待 live；对齐 S13 ±15，见类注释偏差③）。</summary>
    public const int MaxWalkDeltaDefault = 15;

    /// <summary>0x10 解析的最小帧长（读 +3/+5 需 6 字节；原版无门信任分帧缓冲，本刀显式裸丢 —— 对齐 88 轮先例）。</summary>
    public const int PositionFrameMinLength = 6;

    /// <summary>
    /// CC 族地图判定（伪码 <c>(u16)(map - 18) &lt;= 5 || map == 53 || map == 97</c>；
    /// S13 同族 <c>CC_MAP_RANGE</c> —— 混沌城堡 18..23 + 帝国守卫 53/97）。
    /// </summary>
    public static bool IsChaosCastleMap(int mapNumber) =>
        (mapNumber >= 18 && mapNumber <= 23) || mapNumber == 53 || mapNumber == 97;

    /// <summary>
    /// 心跳是否应答（伪码 <c>(v4[6] - 2) &lt;= 1</c> ⇒ 状态 ∈ {2,3} = 已登录/游戏中）。
    /// </summary>
    public static bool ShouldReplyLive(SessionState state) =>
        state is SessionState.LoggedIn or SessionState.InGame;

    /// <summary>
    /// 走路守卫：CC 族限速（伪码 LABEL_16 段）。
    /// <paramref name="lastChaosCastleBlowTickMs"/> = 对象 +1372（原版 GetTickCount 基准，
    /// uint 回绕安全比较）。
    /// </summary>
    public static bool IsChaosCastleWalkLimited(int mapNumber, uint nowTickMs, int lastChaosCastleBlowTickMs) =>
        IsChaosCastleMap(mapNumber)
        && nowTickMs - (uint)lastChaosCastleBlowTickMs < ChaosCastleWalkLimitMs;

    /// <summary>
    /// 走路守卫：距离门（伪码 <c>Type != 2</c> 分支；会话皆玩家/Bot 恒适用）。
    /// <c>dword_1444D43BC/43C0</c> 在原版是 X/Y 两个独立常量，本刀合一为
    /// <paramref name="maxDelta"/>（默认 <see cref="MaxWalkDeltaDefault"/>）。
    /// </summary>
    public static bool IsWithinWalkDelta(int currentX, int currentY, int newX, int newY, int maxDelta = MaxWalkDeltaDefault) =>
        newX >= currentX - maxDelta && newX <= currentX + maxDelta
        && newY >= currentY - maxDelta && newY <= currentY + maxDelta;

    /// <summary>
    /// 解析走路帧坐标（伪码 <c>+3 = X / +5 = Y</c>）。帧长不足 ⇒ false（调用方裸丢）。
    /// </summary>
    /// <summary>
    /// 解析走路帧坐标（伪码 <c>+3 = X / +5 = Y</c>）。帧长不足 ⇒ false（调用方裸丢）。
    /// </summary>
    public static bool TryParsePositionFrame(ReadOnlySpan<byte> packet, out byte x, out byte y)
    {
        x = 0;
        y = 0;
        if (packet.Length < PositionFrameMinLength)
        {
            return false;
        }

        x = packet[3];
        y = packet[5];
        return true;
    }

    /// <summary>跳跃支最小帧长 —— 读 [3]/[4]/[5]/[6]/[8..9] 需 10 字节（伪码一手）。</summary>
    public const int JumpPositionFrameMinLength = 10;

    /// <summary>
    /// 解析完整 0x10 帧：<c>[3]=X · [4]&lt;&lt;8|[6]=技能号 · [5]=Y · [8..9]=目标槽（u16 LE）</c>。
    /// 帧长不足 ⇒ false（调用方按拒绝移动处理；原版信任收包缓冲，不加长度门）。
    /// </summary>
    public static bool TryParseJumpPositionFrame(
        ReadOnlySpan<byte> packet, out byte x, out byte y, out int skillIndex, out int targetSlot)
    {
        x = 0;
        y = 0;
        skillIndex = 0;
        targetSlot = 0;
        if (packet.Length < JumpPositionFrameMinLength)
        {
            return false;
        }

        x = packet[3];
        y = packet[5];
        skillIndex = packet[6] | (packet[4] << 8);
        targetSlot = packet[8] | (packet[9] << 8);
        return true;
    }

    /// <summary>
    /// 0x10 距离门（伪码 <c>+3 ∈ [curX−dword_1444D43BC, curX+43BC]</c>、
    /// <c>+5 ∈ [curY−43C0, curY+43C0]</c>）—— 两常量 = <c>AntihackOnTeleportDistanceX/Y</c>。
    /// 与 0xD7 走路门的 <c>OnMoveDistance</c> 是不同键。
    /// </summary>
    public static bool IsWithinTeleportDelta(
        int currentX, int currentY, int newX, int newY, int limitX, int limitY) =>
        newX >= currentX - limitX && newX <= currentX + limitX
        && newY >= currentY - limitY && newY <= currentY + limitY;

    /// <summary>0x10 特殊点豁免（伪码 <c>(u16)(map-123) &lt;= 4</c> 且 (X,Y) ∈ {(0xBE,65),(0xA7,62)}）。</summary>
    public static bool IsJumpExemptPoint(int mapNumber, int x, int y) =>
        mapNumber is >= 123 and <= 127 && (x, y) is (0xBE, 65) or (0xA7, 62);

    /// <summary>
    /// 心跳回帧（伪码 <c>v26 = 961 = 0x03C1 → LE 内存 C1 03 / v27 = 14</c>）：
    /// <b>3 B <c>C1 03 0E</c></b>，发给心跳者本人。
    /// </summary>
    public static byte[] BuildLiveReply() => [0xC1, 0x03, CgLiveClient];

    /// <summary>
    /// 位置广播帧（伪码 <c>v31 = 1985 = 0x07C1 → LE 内存 C1 07 / v32 = 76 = 0x4C /
    /// v33 = BYTE1(slot) / v34 = (BYTE)slot / v35 = X / v36 = Y</c>）：
    /// <b>7 B <c>C1 07 4C &lt;idxHi&gt; &lt;idxLo&gt; &lt;X&gt; &lt;Y&gt;</c></b>。
    /// ★ index <b>大端</b>（高字节在前）—— 与 S13 <c>SET_NUMBERHB/SET_NUMBERLB</c> 及
    /// <see cref="ViewportTables.BuildDestroyFrame"/> 的既有口径一致。
    /// </summary>
    public static byte[] BuildPositionBroadcast(int slotIndex, int x, int y) =>
    [
        0xC1,
        0x07,
        GcPosition,
        (byte)((slotIndex >> 8) & 0xFF),
        (byte)(slotIndex & 0xFF),
        (byte)x,
        (byte)y,
    ];

    // ===== ★ step7（2026-10-02）：内码 0xD7 普通走路（sub_14041CED0 全文，.ida-mcp/dyn/_step7_d7handler_decomp.c）=====

    /// <summary>0xD7 解析的最小帧长（读 [3]=X / [4]=Y / [5]=dir&lt;&lt;4|count 需 6 字节；原版无门信任分帧缓冲）。</summary>
    public const int WalkFrameMinLength = 6;

    /// <summary>走路距离门①的缺省值（<c>dword_1444D43AC</c> 缺省 15，双轴同值）。生产值走
    /// <c>AntihackOnMoveDistanceX</c>；本常量只作缺省/回归向量。</summary>
    public const int WalkDeltaStartLimit = 15;

    /// <summary>走路距离门②的 X 缺省值（<c>dword_1444D43AC</c> 缺省 15）—— 生产值走
    /// <c>AntihackOnMoveDistanceX</c>。</summary>
    public const int WalkDeltaEndLimitX = 15;

    /// <summary>走路距离门②的 Y 缺省值（<c>dword_1444D43B0</c> 缺省 15）—— 生产值走
    /// <c>AntihackOnMoveDistanceY</c>。</summary>
    public const int WalkDeltaEndLimitY = 15;

    /// <summary>GC 走路广播帧码（伪码 <c>v47 = 61 = 0x3D</c>）。</summary>
    public const byte GcWalkBroadcast = 0x3D;

    /// <summary>走路广播帧长（伪码 <c>v46 = 2241 = 0x08C1 → C1 08</c>；发送长度字面量 8）。</summary>
    public const int WalkBroadcastLength = 8;

    /// <summary>
    /// 方向增量表（<c>word_140826940</c> 起 32 B，x64dbg live 直读，2026-10-02）：
    /// 8 向 (dx,dy)，dir0=(-1,-1) 顺时针到 dir7=(-1,0)，经典 MU 编码。
    /// 原版取法 <c>word_140826940[2*n]</c>（X）与 <c>word_140826942[2*n]</c>（Y）= 同一数组的交错双 word。
    /// </summary>
    public static readonly (sbyte Dx, sbyte Dy)[] WalkDirs =
    [
        (-1, -1), (0, -1), (1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0),
    ];

    /// <summary>
    /// 解析走路帧（伪码 <c>a1[3]=X / a1[4]=Y / +356 = a1[5]&gt;&gt;4 = 朝向 dir0 / v4[99] = a1[5]&amp;0xF = 步数</c>）。
    /// 帧长不足 ⇒ false（调用方裸丢）。
    /// </summary>
    public static bool TryParseWalkFrame(ReadOnlySpan<byte> packet, out byte x, out byte y, out int facingDir, out int stepCount)
    {
        x = 0;
        y = 0;
        facingDir = 0;
        stepCount = 0;
        if (packet.Length < WalkFrameMinLength)
        {
            return false;
        }

        x = packet[3];
        y = packet[4];
        facingDir = packet[5] >> 4;
        stepCount = packet[5] & 0xF;
        return true;
    }

    /// <summary>
    /// 取第 <paramref name="step"/> 步（1 基）的方向：伪码
    /// <c>v14 = a1[(v5+1)/2 + 5]</c>，v5 奇数取高半字节、偶数取低半字节。
    /// ⚠ 原版信任步数不查帧长（staging 缓冲有余量）；本重写帧缓冲即 [1] 长，
    /// 越界步返回 <c>false</c> 由调用方截断（偏差登记：步数与帧长不一致时我方少走，原版读缓冲外残留）。
    /// </summary>
    public static bool TryGetWalkStepDir(ReadOnlySpan<byte> packet, int step, out int dir)
    {
        dir = 0;
        int byteIndex = (step + 1) / 2 + 5;
        if (byteIndex >= packet.Length)
        {
            return false;
        }

        dir = (step & 1) == 1 ? packet[byteIndex] >> 4 : packet[byteIndex] & 0xF;
        return true;
    }

    /// <summary>方向增量（dir 须 &lt; 8；原版 <c>word_140826940[2*n]</c> / <c>word_140826942[2*n]</c>）。</summary>
    public static (sbyte Dx, sbyte Dy) WalkDirDelta(int dir) => WalkDirs[dir & 7];

    /// <summary>
    /// 走路距离门①（伪码 <c>v9 == 1</c> 支：<c>|curX - a1[3]| &gt; 43AC ∨ |curY - a1[4]| &gt; 43AC</c>
    /// ⇒ 反外挂日志 + 弹回）。双轴同用同一限值；生产调用方传 <c>AntihackOnMoveDistanceX</c>。
    /// </summary>
    public static bool IsWithinWalkStartDelta(int currentX, int currentY, int frameX, int frameY,
        int limit = WalkDeltaStartLimit) =>
        Math.Abs(currentX - frameX) <= limit && Math.Abs(currentY - frameY) <= limit;

    /// <summary>
    /// 走路距离门②（伪码 LABEL_97 前的复核：<c>finalX vs +352</c> 用 43AC、<c>finalY vs +354</c> 用 43B0）。
    /// 生产调用方传 <c>AntihackOnMoveDistanceX</c> / <c>AntihackOnMoveDistanceY</c>。
    /// </summary>
    public static bool IsWithinWalkEndDelta(int currentX, int currentY, int finalX, int finalY,
        int limitX = WalkDeltaEndLimitX, int limitY = WalkDeltaEndLimitY) =>
        Math.Abs(finalX - currentX) <= limitX && Math.Abs(finalY - currentY) <= limitY;

    /// <summary>
    /// 走路广播帧（伪码 <c>v46 = 2241 = 0x08C1 → C1 08 / v47 = 61 = 0x3D / v48 = BYTE1(idx) /
    /// v49 = (BYTE)idx / v50 = *(BYTE*)(v4+386) / v51 = *(BYTE*)(v4+388) / v52 = 16*朝向</c>）：
    /// <b>8 B <c>C1 08 3D &lt;idxHi&gt; &lt;idxLo&gt; &lt;X&gt; &lt;Y&gt; &lt;dir&lt;&lt;4&gt;</c></b>，
    /// 发自己（mode==1）+ 75 槽视口（<c>(type &amp; 0xE7) != 0 ∨ type == 24</c>）。
    /// </summary>
    public static byte[] BuildWalkBroadcast(int slotIndex, int x, int y, int facingDir) =>
    [
        0xC1,
        (byte)WalkBroadcastLength,
        GcWalkBroadcast,
        (byte)((slotIndex >> 8) & 0xFF),
        (byte)(slotIndex & 0xFF),
        (byte)x,
        (byte)y,
        (byte)((facingDir & 0xF) << 4),
    ];

    // ===== ★ step8（2026-10-03）：步进 tick 引擎（sub_1403CF400 全文，.ida-mcp/dyn/_step8_tick3CF400_decomp.c）=====

    /// <summary>
    /// 步进基础间隔默认值（ms）—— 会话字段 +978（WORD 索引 489）。二进制唯一硬常量 =
    /// <c>0x1401f8f20</c> 的 <c>*(_WORD*)(v7+978) = 250</c>；玩家的实际值由入世 init
    /// <c>sub_1403C3150</c> 从对象模板 +336 拷贝（模板链未建模 ⇒ 我方取默认 250，登记）。
    /// </summary>
    public const int WalkStepIntervalDefaultMs = 250;

    /// <summary>
    /// 斜向（偶方向）步进间隔乘数 —— <c>qword_14083F8B8</c> 静态直读 = double <b>1.3</b>
    /// （经典 MU 斜走惩罚：方向字节 bit0==0 的步走 1.3 倍时长）。
    /// </summary>
    public const double WalkDiagonalFactor = 1.3;

    /// <summary>慢速惩罚（ms）—— 伪码 <c>v2 = *(BYTE*)(v1+604) != 0 ⇒ +0x12C</c>；+604 旗未建模（恒 false，登记）。</summary>
    public const int WalkSlowPenaltyMs = 300;

    /// <summary>步号硬门（伪码 <c>(int)v1[100] &lt; 15</c>）—— ⚠ 原版怪癖：15 步路径（count=15）推到步号 15 即
    /// 恒被此门挡住、路径不再完成；本刀逐位复刻（台架避开 15 步路径），不修「原版的病」。</summary>
    public const int WalkMaxStepIndex = 15;

    /// <summary>本重写版 tick 循环节拍（ms）—— <b>自订</b>（原版驱动 sub_14035EB30 的定时器周期未取证；
    /// 间隔判定 <c>now - 上步 &gt; interval</c> 对节拍粒度稳健，同第一百轮「节拍自订」先例）。</summary>
    public const int WalkTickLoopIntervalMs = 100;

    /// <summary>
    /// 某步的步进间隔（ms）。伪码（<c>sub_1403CF400</c> 头段）：
    /// <c>v3 = +978 基础 / v2 = +604 旗 → +300 / 方向字节 bit0==0（偶方向=斜向）→ ×1.3（取整）</c>。
    /// </summary>
    public static int WalkStepIntervalMs(int baseIntervalMs, int stepDir, bool slowPenaltyFlag)
    {
        int ms = baseIntervalMs + (slowPenaltyFlag ? WalkSlowPenaltyMs : 0);
        if ((stepDir & 1) == 0)
        {
            ms = (int)(ms * WalkDiagonalFactor);
        }

        return ms;
    }

    // ===== ★ G11 接线（本轮实装）：基础间隔/慢速旗从对象 MoveSpeed(+978) / DelayLevel(+604) 读 =====
    //
    // 原版真值（shard_015.json:1 sub_1403CF400 头段，逐拍**活读**对象两字段）：
    //   v3 = *(WORD*)(obj+978)                       ← 基础间隔（MoveSpeed）
    //   v2 = *(BYTE*)(obj+604); v2 != 0 ⇒ +0x12C     ← 慢速旗（DelayLevel）
    //   方向字节 bit0==0（偶方向=斜向）⇒ ×qword_14083F8B8(1.3)
    // 我方旧缺口（04a §G11 / 15e 补列 #7）：host TickWalkStep 恒传 250 + slowPenaltyFlag:false。
    // 本段把「读对象」这一半补上；消费点接线见 impl 档《CS-移动步进接线-本轮实装》。
    //
    // ⚠ 兜底登记：+978 的玩家真值由入世 init sub_1403C3150 从对象模板 +336 拷贝（模板链未建模），
    //   且本仓现无任何 MoveSpeed/DelayLevel 写者 ⇒ 接线后运行时仍恒走「≤0 回落 250」兜底路，
    //   与接线前行为逐拍一致（零 live 变化）；待模板链/recalc 写侧实装后本读取自动生效。

    /// <summary>MoveSpeed(+978) 读到 ≤0 ⇒ 回落 <see cref="WalkStepIntervalDefaultMs"/>(250) 的次数（兜底路压力表）。</summary>
    public static int MoveSpeedFallbackCount { get; private set; }

    /// <summary>MoveSpeed(+978) 读到 &gt;0 并实际采用的次数（模板链实装前恒 0）。</summary>
    public static int MoveSpeedUsedCount { get; private set; }

    /// <summary>DelayLevel(+604) ≠ 0（慢速旗成立 ⇒ +300ms）的次数（写侧未建模前恒 0）。</summary>
    public static int SlowPenaltyAppliedCount { get; private set; }

    /// <summary>重置本段三计数（自检用；与 <c>MapMoveEngine.ResetCounters</c> 同约定）。</summary>
    public static void ResetStepIntervalCounters()
    {
        MoveSpeedFallbackCount = 0;
        MoveSpeedUsedCount = 0;
        SlowPenaltyAppliedCount = 0;
    }

    /// <summary>
    /// 步进基础间隔（ms）—— 活读对象 <c>MoveSpeed(+978)</c>（伪码 <c>v3 = *(WORD*)(obj+978)</c>）。
    /// ≤0 ⇒ 回落 250（对象创建默认写 <c>*(_WORD*)(v7+978) = 250</c>@<c>0x1401f8f20</c> 的同值兜底；
    /// 本仓模板链未建模 ⇒ 未写字段读出 0，靠此兜底保持现行为）。
    /// </summary>
    public static int ResolveWalkBaseIntervalMs(GameObject go)
    {
        ArgumentNullException.ThrowIfNull(go);
        int moveSpeed = ReadGoNum(go, "MoveSpeed");
        if (moveSpeed <= 0)
        {
            MoveSpeedFallbackCount++;
            return WalkStepIntervalDefaultMs;
        }

        MoveSpeedUsedCount++;
        return moveSpeed;
    }

    /// <summary>
    /// 慢速旗 —— 活读对象 <c>DelayLevel(+604)</c>（伪码 <c>v2 = *(BYTE*)(obj+604); v2 != 0 ⇒ +0x12C</c>）。
    /// </summary>
    public static bool ResolveWalkSlowPenaltyFlag(GameObject go)
    {
        ArgumentNullException.ThrowIfNull(go);
        bool flag = ReadGoNum(go, "DelayLevel") != 0;
        if (flag)
        {
            SlowPenaltyAppliedCount++;
        }

        return flag;
    }

    /// <summary>
    /// 某对象某步的完整步进间隔（ms）= <see cref="WalkStepIntervalMs"/>(活读 +978 兜底 250, 步向, 活读 +604≠0)。
    /// 这是原版 <c>sub_1403CF400</c> 头段的**逐拍活读**口径 —— 速度/减速在路径中途变化会影响下一步。
    /// host <c>TickWalkStep</c> 的接线入口（替换恒 250 + 恒 false 的旧调用）。
    /// </summary>
    public static int WalkStepIntervalForObject(GameObject go, int stepDir) =>
        WalkStepIntervalMs(ResolveWalkBaseIntervalMs(go), stepDir, ResolveWalkSlowPenaltyFlag(go));

    /// <summary>
    /// 按绑定名读对象数值 —— 与 <c>MapMoveEngine.GetNum</c> 同源同坑：
    /// <c>Kind.Char</c>（DelayLevel +604）的 Get 回值是 1 字符字符串，须过 <c>ToCharByte</c>；
    /// <c>Kind.I16</c>（MoveSpeed +978）等走 <c>ToInt</c>。字段缺失/未写 ⇒ 0。
    /// </summary>
    private static int ReadGoNum(GameObject go, string name)
    {
        if (!go.TryGet(name, out object? value) || value is null)
        {
            return 0;
        }

        return value is string text ? GameObjectStorage.ToCharByte(text) : GameObjectStorage.ToInt(value);
    }

    /// <summary>
    /// 一步的到达态：坐标（原版 +436+2i / +466+2i 每步到达数组）+ 该步方向（+496+i，兼作间隔判定输入）。
    /// </summary>
    public readonly record struct WalkStep(byte X, byte Y, byte Dir);

    /// <summary>
    /// 原生 <c>sub_1402BD260</c>（0xD7 handler 的**唯一**调用点 <c>0x14041D2BC</c>，返回 0 ⇒ 裸 return、
    /// 连弹回帧都不发）—— 走路路径门：
    /// <list type="number">
    /// <item><b>逐段距离</b>：<c>PathCount-1</c> 段，每段 <c>(int)sqrt(dx²+dy²) &gt; AntihackMoveDistanceOnWalk</c>
    /// （部署 3）记一「超距步」；超距步数 <b>&gt;</b> <c>AntihackMoveDistanceOnWalkTolerance</c>（部署 2）⇒ 拒。</item>
    /// <item><b>逐到达点格属性</b>：任一点 <c>&amp;4</c> / <c>&amp;8</c>（或 <c>map==30 ∧ &amp;0x10</c>）⇒ 拒。
    /// 本仓用 <see cref="MapCollisionTables.IsWalkable"/> 覆盖 &amp;4/&amp;8 与越界；<c>map==30 &amp;0x10</c>
    /// 这一支缺原始属性读口 ⇒ <b>未接</b>（登记，且 map 30 不是部署里的活动图）。</item>
    /// </list>
    /// </summary>
    /// <param name="steps">已解析的到达点序列（index 0 = 第 1 步，与原版 1 基数组同序）。</param>
    /// <param name="maxDelta">单段允许距离（<c>AntihackMoveDistanceOnWalk</c>）。</param>
    /// <param name="tolerance">允许的超距步数（<c>AntihackMoveDistanceOnWalkTolerance</c>）。</param>
    /// <param name="cellBlocked">到达点是否被静态地形挡（null ⇒ 跳过第二道）。</param>
    public static bool IsWalkPathAllowed(
        IReadOnlyList<WalkStep> steps, int maxDelta, int tolerance, Func<int, int, bool>? cellBlocked)
    {
        if (steps is null || steps.Count == 0)
        {
            return true;
        }

        int over = 0;
        for (int i = 0; i + 1 < steps.Count; i++)
        {
            int dx = steps[i].X - steps[i + 1].X;
            int dy = steps[i].Y - steps[i + 1].Y;
            double dist = Math.Sqrt((double)((dx * dx) + (dy * dy)));
            if ((int)dist > maxDelta)
            {
                over++;
            }
        }

        if (over > tolerance)
        {
            return false;
        }

        if (cellBlocked is not null)
        {
            foreach (WalkStep step in steps)
            {
                if (cellBlocked(step.X, step.Y))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>路径门拒绝次数（原生裸 return，无帧）。</summary>
    public static int WalkPathGateRejected { get; internal set; }

    /// <summary>
    /// 在途走路状态（原版 = 会话对象 +396 剩余 / +400 步号 / +512 上步 tick / +436..+466 到达数组 / +496.. 方向数组）。
    /// <para>步号 = <b>1 基</b>（原版 handler 置 +400 = 1，tick 读数组下标 = 步号；完成 = 步号 &gt; 步数）。
    /// <see cref="LastStepTickMs"/> 初值 0 = 原版同款（handler 不设 +512 ⇒ 首步在下一拍立即到期）。</para>
    /// </summary>
    public sealed class WalkPathState
    {
        /// <summary>每步到达态（下标 0 = 第 1 步；与原版数组 +436/+466/+496 的 1 基下标一一对应）。</summary>
        public required IReadOnlyList<WalkStep> Steps { get; init; }

        /// <summary>基础间隔（原版 +978；我方默认 <see cref="WalkStepIntervalDefaultMs"/>，模板链登记未建模）。
        /// ★ G11 接线后 tick 侧改走 <see cref="WalkStepIntervalForObject"/>（逐拍活读对象 +978/+604），
        /// 本字段降级为「创建时快照/兜底」，不再是消费点。</summary>
        public int BaseIntervalMs { get; init; } = WalkStepIntervalDefaultMs;

        /// <summary>下一待推进步号（1 基；原版 +400）。</summary>
        public int NextStepIndex { get; set; } = 1;

        /// <summary>上步推进 tick（原版 +512；初值 0 ⇒ 首步立即到期）。</summary>
        public uint LastStepTickMs { get; set; }

        /// <summary>
        /// 属主标记（宿主存会话引用）—— 槽号会被复用，tick 推进前校验
        /// <c>ReferenceEquals(state.Owner, 当前会话)</c>，不符即丢弃（防串话）。
        /// </summary>
        public required object? Owner { get; init; }

        /// <summary>Map where this path was accepted; map transitions invalidate the remaining steps.</summary>
        public int MapNumber { get; init; }
    }
}
