namespace MuServer.GameServer;

// <summary>
// ★ step7（2026-10-02）：CG Main CheckSum（<b>内码 0x03 ← wire 0x02</b>，分发器 case 3 →
// <c>sub_14041BE60</c> 全文，<c>.ida-mcp/dyn/_step7_checksum_decomp.c</c>）。
//
// <para><b>函数行为（一手伪码）</b>：</para>
// <list type="bullet">
// <item>功能开关 <c>dword_1444D4360 != 0</c> 才进校验支：计数 <c>*(WORD*)(sess+120) &gt; 0x3FF</c>
//   或 <c>dword_14482C820[seq] != *(DWORD*)(帧+4)</c> ⇒ 打
//   <c>[..][..] Main CheckSum error / Invalid Main CheckSum</c> 日志 + 发 5B 回执
//   <c>v7 = 19006915 (0x012160C3 → LE C3 60 21 01) + v8 = 0</c>；</item>
// <item>恒行尾段：<c>idx ≤ 0x658F ∧ state==3 ∧ 帧[3]==1</c> ⇒ <c>sub_14018C1D0(idx, sess, 1)</c>
//   = 置 <c>sess+5452 = 1</c> + <c>+5456 = GetTickCount()</c>（校验请求旗；其内
//   <c>dword_1444D4334 == 1</c> 支本轮 live 未读，按静态默认不建模）；</item>
// <item><c>*(DWORD*)(sess+124) = 0</c> 无条件收尾。</item>
// </list>
//
// <para><b>本构建实况（x64dbg live 直读，2026-10-02）</b>：<c>dword_1444D4360 = 0</c>
// （校验支死码）、<c>dword_14482C820[0..3] = 0</c> ⇒ 生产行为 = <b>完全静默</b>（无回帧），
// 仅 +5452/+5456/+124 三个会话字段副作用。本刀实装 = 帧面准入 + 静默（同 88 轮吞包族口径）。</para>
//
// <para><b>登记（不建模，不臆造）</b>：+5452 旗的<b>清除者未取证</b>（walk handler
// <c>sub_14041CED0</c> 对 <c>+5452 != 0</c> 弹回 —— 若只建模置位不建模清除，一次请求将永久弹回走路，
// 比不建模更失真 ⇒ 两侧同挂）。+120 计数、+124 清零、5B 回执（开关打开时）同批登记。</para>
// </summary>
internal static class MainCheckProtocol
{
    /// <summary>CG Main CheckSum（内码 0x03；真客户端 wire 码 = 0x02，观测 ×6，形态 10B）。</summary>
    public const byte CgMainCheck = 0x03;

    /// <summary>对象槽号门（伪码 <c>(unsigned int)v3 &gt; 0x658F</c> ⇒ 跳过请求旗支）。</summary>
    public const int MaxSlot = 0x658F;

    /// <summary>回执帧的 5 字节载荷（dword 19006915 LE + 0）—— 仅开关打开的错误支使用（本构建不可达）。</summary>
    public static byte[] BuildErrorReceipt() => [0xC3, 0x60, 0x21, 0x01, 0x00];
}
