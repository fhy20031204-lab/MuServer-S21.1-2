using System.Text;

namespace MuServer.GameServer;

/// <summary>
/// Classifies legacy CG packets whose top-level code used to be treated as a
/// single swallowed value. R-05 records the subcode exceptions proven by the
/// original dispatcher; this type does not claim to implement those event
/// controllers.
/// </summary>
internal static class SwallowedPacketProtocol
{
    public enum D1Route { Unknown, KanturuStateQuery, KanturuBattleUserJoin }
    public enum EbRoute { Unknown, GuildAllianceRelationDissolution }

    public const byte CgUnkPacketLog3F = 0x3F;
    public const byte CgUnkPacketLogB2 = 0xB2;
    public const byte CgUnkPacketLogD1 = 0xD1;
    public const byte CgUnkPacketLogEB = 0xEB;
    public const byte CgUnkMutoNum = 0x96;
    public const byte CgUnkRenaChangeZen = 0x98;
    public const byte CgUnkSwallow89 = 0x89;
    public const byte CgUnkSwallowAB = 0xAB;
    public const byte CgUnkSwallowAC = 0xAC;
    public const byte CgUnkSwallowB3 = 0xB3;
    public const byte CgUnkSwallowB4 = 0xB4;
    public const byte CgUnkSwallowB5 = 0xB5;

    public static readonly byte[] AllSilentlyHandled =
    [
        CgUnkPacketLog3F, CgUnkPacketLogB2, CgUnkPacketLogD1, CgUnkPacketLogEB,
        CgUnkMutoNum, CgUnkRenaChangeZen,
        CgUnkSwallow89, CgUnkSwallowAB, CgUnkSwallowAC, CgUnkSwallowB3, CgUnkSwallowB4, CgUnkSwallowB5,
    ];

    public static D1Route RouteD1(byte subCode) => subCode switch
    {
        0x00 => D1Route.KanturuStateQuery,
        0x01 => D1Route.KanturuBattleUserJoin,
        _ => D1Route.Unknown,
    };

    public static EbRoute RouteEb(byte subCode) => subCode == 0x01
        ? EbRoute.GuildAllianceRelationDissolution
        : EbRoute.Unknown;

    public static bool IsPacketUnkLog(byte code) =>
        code is CgUnkPacketLog3F or CgUnkPacketLogB2 or CgUnkPacketLogD1 or CgUnkPacketLogEB;

    /// <summary>Original dispatcher: D1's zero/one are valid; EB logs every non-one subcode, including zero.</summary>
    public static bool IsPacketUnkLog(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 4) return false;
        byte code = frame[2];
        byte sub = frame[3];
        return code switch
        {
            CgUnkPacketLogD1 => RouteD1(sub) == D1Route.Unknown && frame.Length > 3 && sub != 0,
            CgUnkPacketLogEB => RouteEb(sub) == EbRoute.Unknown,
            CgUnkPacketLog3F or CgUnkPacketLogB2 => frame.Length > 3 && sub != 0,
            _ => false,
        };
    }

    public static bool IsDisabledFeature(byte code) => code is CgUnkMutoNum or CgUnkRenaChangeZen;
    public static bool IsSwallowed(byte code) => code is CgUnkSwallow89 or CgUnkSwallowAB or CgUnkSwallowAC
        or CgUnkSwallowB3 or CgUnkSwallowB4 or CgUnkSwallowB5;
    public static bool IsSilentlyHandled(byte code) => IsPacketUnkLog(code) || IsDisabledFeature(code) || IsSwallowed(code);

    /// <summary>Frame-aware replacement for the old top-level-only swallowed test.</summary>
    public static bool IsSilentlyHandled(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 3) return false;
        byte code = frame[2];
        if (code is CgUnkPacketLogD1 or CgUnkPacketLogEB)
            return frame.Length < 4 || RouteD1OrEbIsSwallowed(code, frame[3]);
        return IsDisabledFeature(code) || IsSwallowed(code)
            || (code is CgUnkPacketLog3F or CgUnkPacketLogB2);
    }

    private static bool RouteD1OrEbIsSwallowed(byte code, byte sub) => code == CgUnkPacketLogD1
        ? RouteD1(sub) == D1Route.Unknown
        : RouteEb(sub) == EbRoute.Unknown;

    public static bool ShouldLogPacketUnk(ReadOnlySpan<byte> frame) => IsPacketUnkLog(frame);
    public static string BuildPacketUnkLogLine(byte code, byte subHead) => $"[PacketUnk][Head:0x{code:X2}][SubHead:{subHead:X}]";

    public static string BuildPacketInfoLogLine(ReadOnlySpan<byte> frame)
    {
        int count = Math.Min(21, frame.Length);
        var sb = new StringBuilder("[PacketInfo]");
        for (int i = 0; i < count; i++) sb.Append('[').Append(i).Append(':').Append(frame[i].ToString("X")).Append(']');
        return sb.ToString();
    }

    public static string BuildDisabledLogLine(byte code) => code switch
    {
        CgUnkMutoNum => "[Protocol][GCGetMutoNumRecv] Disabled, Contact the provider.",
        CgUnkRenaChangeZen => "[Protocol][GCUseRenaChangeZenRecv] Disabled, Contact the provider.",
        _ => throw new ArgumentOutOfRangeException(nameof(code), code, "not a disabled-feature code"),
    };
}
