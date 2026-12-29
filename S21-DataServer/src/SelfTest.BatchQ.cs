using System.Buffers.Binary;
using MuServer.DataServer.Handlers;

namespace MuServer.DataServer;

/// <summary>Batch Q: fixed 0x04/0x30 character tail layout and complete-save length gate.</summary>
internal static class SelfTestBatchQ
{
    public static void Run()
    {
        byte[] reply = new byte[CharacterSaveLayout.SelectReplyLength];
        CharacterSaveLayout.WriteSelectTail(reply, 0x12345678, 0xA5, 0x01);
        Assert(BinaryPrimitives.ReadInt32LittleEndian(reply.AsSpan(9132, 4)) == 0x12345678,
            "Batch Q: LastGateIndex emitted at original reply offset 9132");
        Assert(reply[9136] == 0xA5 && reply[9137] == 0x01,
            "Batch Q: giant mount bytes emitted at original reply offsets 9136/9137");
        Assert(reply[9140] == 0 && reply[9141] == 0,
            "Batch Q: former incorrect mount offsets remain untouched");

        byte[] request = new byte[CharacterSaveLayout.SaveRequestLength];
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(9084, 4),
            BinaryPrimitives.ReadInt32LittleEndian(reply.AsSpan(9132, 4)));
        request[9088] = reply[9136];
        request[9089] = reply[9137];
        Assert(CharacterSaveLayout.TryReadSaveTail(request, out var tail),
            $"Batch Q: complete {CharacterSaveLayout.SaveRequestLength}-byte save request passes the pure pre-DB length gate");
        Assert(tail.LastGateIndex == 0x12345678 && tail.GiantMountType == 0xA5 && tail.GiantMountStatus == 1,
            "Batch Q: selected scalar tail round-trips into save fields");

        // ★ 2026-10-24（P1-14，G1 判定「9090 仅下界」）：原版 sub_1400239D0 无长度门 ——
        //   短帧照常入库（越界字节是 UB）。TryReadSaveTail 改为字段级零填充：短帧不再拒，
        //   尾段字段按 0 读（与原版「存」的方向一致；存垃圾 vs 存 0 登记为合规偏离）。
        Assert(CharacterSaveLayout.TryReadSaveTail(request.AsSpan(0, 7408), out var partial),
            "Batch Q: 7408-byte partial blob is accepted (no length gate, native same)");
        Assert(partial.LastGateIndex == 0 && partial.GiantMountType == 0 && partial.GiantMountStatus == 0,
            "Batch Q: partial blob tail fields read as zero");
        Assert(CharacterSaveLayout.TryReadSaveTail(request.AsSpan(0, 9089), out var shortTail)
               && shortTail.GiantMountStatus == 0 && shortTail.GiantMountType == 0xA5,
            "Batch Q: request missing final tail byte still parses (field-level zero-fill)");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
