using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    /// <summary>
    /// G-34 税收链：DG <c>0x80/0x17</c> 36B 中继 → 四个 dword + 城主战盟名；
    /// 组号不符忽略；商店税率取 <c>dword_14089D450</c>，城主战盟成员免/零税（原版 sub_1401B5070）。
    /// </summary>
    internal static async Task VerifyNpcShopCastleTaxAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests",
            "npc-shop-tax-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var log = new ServerLog(directory);
        var config = new GameServerConfig { MapServerGroup = 3 };
        await using var host = new GameServerHost(config, new GameOptions(), log);

        static byte[] BuildTaxBody(ushort group, uint rate, string owner)
        {
            var body = new byte[36];
            BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(0, 2), group);
            BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(2, 4), 11);
            BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(6, 4), 22);
            BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(10, 4), rate);
            BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(14, 4), 44);
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            byte[] nameBytes = Encoding.GetEncoding("GBK").GetBytes(owner);
            nameBytes.AsSpan(0, Math.Min(nameBytes.Length, 8)).CopyTo(body.AsSpan(18, 8));
            return GameProtocol.BuildDevsFrame(0x80, 0x17, body);
        }

        host.OnDataServerFrame("DataServer", BuildTaxBody(3, 5, "OWNER"));
        Assert(host.CastleTaxForTest == (5, "OWNER", 11u, 22u, 44u),
            "0x80/17 group=3 stores rate/name and the three adjacent dwords");

        host.OnDataServerFrame("DataServer", BuildTaxBody(4, 9, "OTHER"));
        Assert(host.CastleTaxForTest == (5, "OWNER", 11u, 22u, 44u),
            "0x80/17 for another MapServerGroup is ignored");

        using var tcp = new TcpClient();
        using var session = new ClientSession(23001, tcp);
        Assert(host.NpcShopTaxRateForTest(session) == 5,
            "shop tax uses the castle rate for an unaffiliated player");
        host.Guilds.UpsertGuild(new GuildEntry { Number = 7, Name = "OWNER" });
        host.Guilds.BindPlayer(23001, 7);
        Assert(host.NpcShopTaxRateForTest(session) == 0,
            "castle owner guild members are exempt (native sub_1401B5070)");
        Console.WriteLine("[NpcShopCastleTaxSelfTest] PASS — 0x80/17 group gate, tax fields and owner-guild exemption");
    }

    /// <summary>Focused native-layout regression; call from the integration-test entry point.</summary>
    internal static void VerifyNpcShopNavigationFrames()
    {
        byte[] change = [0xC1, 7, WarehouseProtocol.ClientNpcTabChange, 0xEE, 0x12, 0x34, 2];
        Assert(WarehouseProtocol.TryParseNpcShopTabChange(change,
                out WarehouseProtocol.NpcShopTabChangeRequest parsed)
            && parsed.NpcIndex == 0x1234 && parsed.TabIndex == 2,
            "NPC shop tab change reads NPC from [4..5] big-endian and tab key from [6]");
        Assert(!WarehouseProtocol.TryParseNpcShopTabChange(change.AsSpan(0, 6), out _)
            && !WarehouseProtocol.TryParseNpcShopTabChange(
                [0xC1, 7, WarehouseProtocol.ClientNpcTalkClose, 0, 0, 0, 2], out _),
            "NPC shop tab change rejects truncated frames and does not alias close code 0x31");

        byte[] appearance = new byte[15];
        for (int i = 0; i < appearance.Length; i++) { appearance[i] = (byte)(0x40 + i); }
        byte[] notify = ItemFamilyProtocol.BuildSellSlotNotify25(0x1234, 236, appearance, 7, 0x5A, 0x1234);
        int packed = (16 * 236) | (((7 - 1) / 2) & 0xF);
        Assert(notify.Length == ItemFamilyProtocol.SellSlotNotifyLength && notify[0] == 0xC1
            && notify[1] == 0x19 && notify[2] == 0x25 && notify[3] == 0x12 && notify[4] == 0x34
            && notify[5] == 0x40 && notify[6] == (byte)packed && notify[7] == 0x42
            && notify[19] == 0x4E && notify[20] == 0x5A && notify[21] == 0 && notify[22] == 0
            && notify[23] == 0x34 && notify[24] == 0x12,
            "25B sell notify: C1 19 25 connHi/Lo + 15B appearance with [6]=(16*slot)|((level-1)/2&0xF), +944@20, tail 2B");
        byte[] levelZero = ItemFamilyProtocol.BuildSellSlotNotify25(1, 238, appearance, 0, 0, 0x00FF);
        Assert(levelZero[6] == (byte)((16 * 238) & 0xFF) && levelZero[23] == 0xFF && levelZero[24] == 0x00,
            "25B sell notify: level 0 truncates to 0 and default extra stays 0x00FF");
        Console.WriteLine("[NpcShopNavigationIntegrationSelfTest] PASS — 0x29 request layout, close-code separation, 25B sell notify");
    }
}
