using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// Native sub_140438AF0 (Ruud save caller) builds a 28-byte DEVS head 0xEA request:
/// Name at packet offset 10 and RuudMoney int32 at offset 24, then submits it through
/// sub_1404CA2E0. DS routes 0xEA to SqlTemplateRegistry.RuudMoney.
/// </summary>
internal static class RuudSaveProtocol
{
    public const int RequestLength = 28;
    public const int RuudCap = 2_000_000_000;

    public static byte[] BuildRequest(string characterName, long ruudMoney)
    {
        ArgumentException.ThrowIfNullOrEmpty(characterName);
        if (ruudMoney < 0 || ruudMoney > RuudCap)
            throw new ArgumentOutOfRangeException(nameof(ruudMoney), $"Native Ruud wallet must be within 0..{RuudCap}.");

        byte[] frame = GameProtocol.BuildDevsFrame(0xEA, 0, new byte[RequestLength - GameProtocol.DevsHeaderLength]);
        GameProtocol.WriteFixedString(frame.AsSpan(10, 11), characterName);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(24, 4), (int)ruudMoney);
        return frame;
    }
}
