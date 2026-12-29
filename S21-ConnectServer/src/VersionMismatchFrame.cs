using System.Text;

namespace MuServer.ConnectServer;

/// <summary>
/// The <c>C1 A8</c> client-version-mismatch announcement (168 bytes).
///
/// <para>Envelope recovered from <c>sub_140004B90</c> (the 0x05 handler) and
/// documented in <c>_功能面对照/impl/CS-回帧布局取证.md</c>:</para>
/// <code>
/// off  0  1   C1 A8          (0xA8 = 168 = total frame length)
/// off  2     05              (head: 0x05 version mismatch)
/// off  3..5  v1 v2 v3       (configured version bytes, plaintext)
/// off  6..105  100 bytes     XOR {FC,CF,AB}, key index restarts at 0
/// off 106..107   2 bytes     plaintext (word_14062BA74 in the native)
/// off 108..127  20 bytes     XOR {FC,CF,AB}, key index restarts at 0
/// off 128..147  20 bytes     XOR {FC,CF,AB}, key index restarts at 0
/// off 148..167  20 bytes     XOR {FC,CF,AB}, key index restarts at 0
/// </code>
///
/// <para>The body itself is copied by the native from runtime-initialised
/// globals (<c>0x14062B9C8..0x14062BA74</c>) - a .data BSS-tail stretch with
/// no file backing that loads as zero (the earlier "reads as 0xFF in the
/// static dump" claim was an offset=RVA misread into the .themida ciphertext,
/// 16 号报告 §七.⑬) - so it cannot be reconstructed offline. This builder
/// therefore emits nothing unless the operator supplies the 162 body bytes
/// captured from a live server (<c>VersionMismatchBodyHex</c>) - the envelope
/// is then produced 1:1 instead of inventing a message the client would
/// render as garbage.</para>
/// </summary>
internal static class VersionMismatchFrame
{
    /// <summary>Total frame length (0xA8).</summary>
    public const int FrameLength = 0xA8;

    /// <summary>Body length after the 6-byte header (168 - 6).</summary>
    public const int BodyLength = FrameLength - 6;

    /// <summary>Native XOR key <c>{FC,CF,AB}</c>.</summary>
    private static readonly byte[] s_key = [0xFC, 0xCF, 0xAB];

    /// <summary>XOR segment map: (offset within body, length).</summary>
    private static readonly (int Offset, int Length)[] s_segments =
    [
        (0, 100),
        (102, 20),
        (122, 20),
        (142, 20),
    ];

    /// <summary>
    /// Builds the body from the five ini fields the native fills it with
    /// (runtime capture, `_功能面对照/impl/CS-运行期抓帧.md` §3.4):
    /// <code>
    /// body[  0.. 99] HostURL      (NUL padded to 100)
    /// body[100..101] FTPPort      (u16 LE, plaintext - not XORed)
    /// body[102..121] FTPLogin     (NUL padded to 20)
    /// body[122..141] FTPPasswd    (NUL padded to 20)
    /// body[142..161] VersionFile  (NUL padded to 20)
    /// </code>
    /// </summary>
    public static byte[] BuildBody(string hostUrl, int ftpPort, string ftpLogin, string ftpPasswd, string versionFile)
    {
        byte[] body = new byte[BodyLength];
        WriteFixed(body, 0, 100, hostUrl);
        body[100] = (byte)(ftpPort & 0xFF);
        body[101] = (byte)((ftpPort >> 8) & 0xFF);
        WriteFixed(body, 102, 20, ftpLogin);
        WriteFixed(body, 122, 20, ftpPasswd);
        WriteFixed(body, 142, 20, versionFile);
        return body;
    }

    private static void WriteFixed(byte[] target, int offset, int length, string value)
    {
        // N-03: the native fills these fields with GetPrivateProfileStringA
        // bytes (ANSI = CP936 on the deployment locale); ASCII turned every
        // non-ASCII byte into '?' (the .probe_cs A8 Chinese-replacement
        // capture). The copy stays byte-level "truncate to len-1 + NUL" per
        // the capture round (CS-回帧布局取证: 110 H -> 99 H + NUL), so a GBK
        // lead byte cut at the boundary is reproduced verbatim, not repaired.
        byte[] bytes = Encoding.GetEncoding(936).GetBytes(value ?? string.Empty);
        int copy = Math.Min(bytes.Length, length - 1); // keep the trailing NUL
        bytes.AsSpan(0, copy).CopyTo(target.AsSpan(offset));
    }

    /// <summary>Builds the 168-byte frame, or null when the body is unusable.</summary>
    public static byte[]? TryBuild(int[] version, ReadOnlySpan<byte> body)
    {
        if (version.Length != 3 || body.Length != BodyLength)
        {
            return null;
        }

        byte[] frame = new byte[FrameLength];
        frame[0] = 0xC1;
        frame[1] = FrameLength;
        frame[2] = 0x05;
        frame[3] = (byte)version[0];
        frame[4] = (byte)version[1];
        frame[5] = (byte)version[2];
        body.CopyTo(frame.AsSpan(6));

        foreach ((int offset, int length) in s_segments)
        {
            for (int i = 0; i < length; i++)
            {
                frame[6 + offset + i] ^= s_key[i % 3];
            }
        }

        return frame;
    }

    /// <summary>Renders a frame as hex for logging (no secrets involved).</summary>
    public static string ToHex(ReadOnlySpan<byte> frame) => Convert.ToHexString(frame);
}
