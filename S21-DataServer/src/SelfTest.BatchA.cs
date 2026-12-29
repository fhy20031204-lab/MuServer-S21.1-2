using System.Buffers.Binary;
using MuServer.DataServer.Handlers;

namespace MuServer.DataServer;

/// <summary>
/// 批A 台架（纯函数层）：0x07 宠物判据改读 ItemIndex@36 · 0x0C/30 QuestKillCount 写支偏移 ·
/// 0x0C 读 handler 收窄到 sub=0x00。DB 行为不在本台架覆盖范围。
/// </summary>
internal static class SelfTestBatchA
{
    public static void Run()
    {
        VerifyPetSerialCriterion();
        VerifyQuestKillCountSaveOffsets();
        VerifyQuestKillCountSubHeads();
    }

    /// <summary>
    /// P0-1：原版 <c>sub_140022D60</c> 的宠物判据入参是 <c>u16@36</c>（ItemIndex），
    /// 不是 DEVS 信封回显 <c>req+19</c>。
    /// </summary>
    private static void VerifyPetSerialCriterion()
    {
        Assert(CItemSerialHandler.IsPetSerialType(6660), "0x07 宠物判据：6660 为真");
        Assert(!CItemSerialHandler.IsPetSerialType(7122), "0x07 宠物判据：7122 为假");

        byte[] req = new byte[75];
        BinaryPrimitives.WriteUInt16LittleEndian(req.AsSpan(36, 2), 6660);
        req[19] = 0x00; req[20] = 0x00; req[21] = 0x00; req[22] = 0x00;   // dword@19 非宠物
        Assert(CItemSerialHandler.IsPetSerialType(CItemSerialHandler.ParseRequest(req).Index),
            "0x07 判据取 Index@36，req[19..22] 非宠物字节不影响");

        BinaryPrimitives.WriteUInt16LittleEndian(req.AsSpan(36, 2), 7122);
        req[19] = 0x04; req[20] = 0x1A; req[21] = 0x00; req[22] = 0x00;   // dword@19 = 6660
        Assert(!CItemSerialHandler.IsPetSerialType(CItemSerialHandler.ParseRequest(req).Index),
            "0x07 req[19..22]=6660 时判据仍取 Index@36=7122 ⇒ 非宠物");
    }

    /// <summary>P1-1：<c>sub_1400296E0</c> case 0xC 写支的 13 个偏移。</summary>
    private static void VerifyQuestKillCountSaveOffsets()
    {
        byte[] req = new byte[88];
        byte[] name = System.Text.Encoding.ASCII.GetBytes("QKillName");
        Array.Copy(name, 0, req, 23, name.Length);
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(36, 4), 71);
        for (int i = 0; i < 5; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(40 + i * 4, 4), 100 + i);   // MonsterClass1..5
            BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(60 + i * 4, 4), 200 + i);   // KillCount1..5
        }
        BinaryPrimitives.WriteInt64LittleEndian(req.AsSpan(80, 8), 1234567890123L);

        var p = CQuestKillCountSaveHandler.ParseRequest(req);
        Assert(p.Name == "QKillName", "0x0C/30: Name@23(11B)");
        Assert(p.QuestIndex == 71, "0x0C/30: QuestIndex@36");
        Assert(p.MonsterClass1 == 100 && p.MonsterClass2 == 101 && p.MonsterClass3 == 102
            && p.MonsterClass4 == 103 && p.MonsterClass5 == 104,
            "0x0C/30: MonsterClass1..5 @40/44/48/52/56");
        Assert(p.KillCount1 == 200 && p.KillCount2 == 201 && p.KillCount3 == 202
            && p.KillCount4 == 203 && p.KillCount5 == 204,
            "0x0C/30: KillCount1..5 @60/64/68/72/76");
        Assert(p.CharacterIndex == 1234567890123L, "0x0C/30: CharacterIndex@80");
    }

    /// <summary>P1-1：0x0C 读 handler 由 head 级通配收窄为 sub=0x00；写支精确键 0x30。</summary>
    private static void VerifyQuestKillCountSubHeads()
    {
        var options = new DataServerOptions();
        Assert(new CQuestHandler(null!, null!, options).SubHead == 0x00,
            "0x0C 读 handler 收窄为 (0x0C, 0x00)");
        Assert(new CQuestKillCountSaveHandler(null!, null!, options).SubHead == 0x30,
            "0x0C 写 handler 精确键 (0x0C, 0x30)");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("BatchA self test failed: " + message);
        }
    }
}
