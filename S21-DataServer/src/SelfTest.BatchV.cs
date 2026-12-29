using System.Buffers.Binary;
using MuServer.DataServer.Handlers;

namespace MuServer.DataServer;

/// <summary>
/// Batch V（2026-10-25，P1-3）：<c>0x71</c> 离线数据 map 删除判据从「低字比较」升级为
/// **原版全 dword 比较** <c>value[32..35] == (发送方 ServerCode &lt;&lt; 16 | req[10..11])</c>。
///
/// <para><b>修复前</b>：<c>(ReadUInt32LE(value[32..35]) &amp; 0xFFFFu) == userIndex</c> —— 只看
/// <c>value[32..33]</c>，把写侧已经注入的 <c>[34..35]=ServerCode</c> 整个丢掉 ⇒ 两台 GS
/// 用同一个 userIndex 时，A 的请求会把 B 的记录删掉（<b>误删</b>），或该删的删不掉（<b>漏删</b>）。</para>
/// <para><b>本批断言只打纯函数</b>：<see cref="COfflineDataMapHandler.BuildExpectedKey"/> +
/// <see cref="COfflineDataMapHandler.ReadRecordKey"/>，不连 DB、不连网。</para>
/// </summary>
internal static class SelfTestBatchV
{
    public static void Run()
    {
        // ① 期望 dword 的位型：高字 ServerCode、低字 userIndex（原版 __PAIR32__(WORD2(conn[7]), req[10..11])）。
        Assert(COfflineDataMapHandler.BuildExpectedKey(0x1234, 20) == 0x00141234u,
            "0x71: BuildExpectedKey = ServerCode<<16 | userIndex");
        Assert(COfflineDataMapHandler.BuildExpectedKey(0xFFFF, 0xFFFF) == 0xFFFFFFFFu,
            "0x71: 全 1 边界不溢出");
        Assert(COfflineDataMapHandler.BuildExpectedKey(0, 0) == 0u,
            "0x71: 全 0 边界（未接线 ServerCode + userIndex 0）");

        // ② 写侧记录布局（0x70 OfflineMapInsert）：userIndex@[32..33]、ServerCode@[34..35]。
        byte[] record = new byte[40];
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(32, 2), 0x1234);   // userIndex
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(34, 2), 20);       // 发送方 ServerCode
        Assert(COfflineDataMapHandler.ReadRecordKey(record) == 0x00141234u,
            "0x71: 记录 [32..35] 取出 dword = ServerCode<<16 | userIndex");
        Assert(COfflineDataMapHandler.ReadRecordKey(record) == COfflineDataMapHandler.BuildExpectedKey(0x1234, 20),
            "0x71: 同连接写入 → 同连接删除，判据命中");

        // ③ ★ 本批的核心：同 userIndex、不同 GS ⇒ 判据必须**不命中**（修复前会命中 ⇒ 跨 GS 误删）。
        uint expectedFromGs20 = COfflineDataMapHandler.BuildExpectedKey(0x1234, 20);
        uint expectedFromGs21 = COfflineDataMapHandler.BuildExpectedKey(0x1234, 21);
        Assert(expectedFromGs20 != expectedFromGs21,
            "0x71: 同 userIndex 跨 GS 期望 dword 必须不同（这是修复前被打穿的那一格）");
        Assert(COfflineDataMapHandler.ReadRecordKey(record) != expectedFromGs21,
            "0x71: GS21 的 0x71 不会删掉 GS20 写的记录（误删已封）");
        Assert((COfflineDataMapHandler.ReadRecordKey(record) & 0xFFFFu) == 0x1234u,
            "0x71: 旧判据（&0xFFFF）在本例中原样命中 — 反证旧实现确实会误删");

        // ④ 反向：不同 userIndex、同 GS ⇒ 也不命中（漏删方向的对照）。
        Assert(COfflineDataMapHandler.ReadRecordKey(record) != COfflineDataMapHandler.BuildExpectedKey(0x1235, 20),
            "0x71: 同 GS 不同 userIndex 不命中");

        // ⑤ 记录里 ServerCode 为 0（未接线连接写的）时，按 0 参与比较 —— 与 BuildExpectedKey(_, 0) 一致。
        byte[] zeroSc = new byte[40];
        BinaryPrimitives.WriteUInt16LittleEndian(zeroSc.AsSpan(32, 2), 0x0BAD);
        Assert(COfflineDataMapHandler.ReadRecordKey(zeroSc) == COfflineDataMapHandler.BuildExpectedKey(0x0BAD, 0),
            "0x71: 记录 ServerCode=0 时等价于只比 userIndex（旧行为仅在写侧未注入时重合）");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
