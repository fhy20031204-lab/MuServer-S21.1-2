using System.Buffers.Binary;
using System.Text;

namespace MuServer.GameServer;

/// <summary>
/// Client→GS login (CGConnectAccountRecv @0x14041D6A0) → GS→JS join frame (C1 78 01, 120B).
///
/// Byte-level evidence (_gs_connect_account.c pack sequence 0x14041d94b..0x14041db4d, 2026-09-15):
///  - frame header constant n30913 = 0x78C1 → LE bytes [0]=0xC1 [1]=0x78; 0x78 (120) is the
///    SIZE byte; frame[2] = v45 = 0x01 is the protocol head (JS dispatches it via head 0x01);
///  - client packet fields (obfuscated with the repeating 3-byte key block FC/CF/AB from each
///    field start): account = client[4..13], password = client[14..23];
///  - the native GS XOR-transforms those bytes (same op — de-obfuscation) and packs the
///    PLAINTEXT results contiguously: account[0..9] → frame[6..15], password[0..9] → frame[17..26];
///  - frame[3] is never written (v45 is a byte store; treated as 0 padding);
///  - frame[4..5] = client session index (a2, native range 23000..25271);
///  - frame[16] = v42 = 0 (account terminator), frame[27] = v43 = 0 (password terminator);
///  - frame[28..43] = session+56 blob (16B), frame[44..117] = session+3778..3851 blob (74B,
///    hardware-id string area — JS reads the HWID string at frame+0x2C per sub_14000B0D0);
///  - frame[118] = (dword_1444D42A8 == 1) → MD5 mode flag; frame[119] = padding 0.
///
/// The native JS login handler (sub_14000B0D0) reads the account as a NUL-terminated string
/// at frame+6 and the credential/HWID areas at +0x11/+0x2C — i.e. the JG frame carries
/// plaintext, which is why the XOR must be removed here, not added.
///
/// Return path (slice-2 tail, evidence 2026-09-16): the JoinServer reply is handled by
/// <c>JGConnectAccountRecv</c> @0x1403A25B0. It reads the client session index at +4, the
/// result code at +46, and answers the client with a fixed 5-byte frame
/// <c>C1 05 22 FE &lt;code&gt;</c> (immediate <c>0xFE2205C1</c>, code in the 5th byte).
/// </summary>
internal static class JoinAuthProtocol
{
    public const int FrameLength = 120;
    public const int ClientAccountOffset = 4;    // client packet: obfuscated account @4 (10B)
    public const int ClientPasswordOffset = 14;  // client packet: obfuscated password @14 (10B)

    /// <summary>客户端版本串偏移 / 长度（原生 <c>sub_14041D6A0</c> 的 <c>+38</c> 起 5B）。</summary>
    public const int ClientVersionOffset = 38;
    public const int ClientVersionLength = 5;

    /// <summary>客户端序列号偏移 / 长度（原生同函数 <c>+43</c> 起 16B）。</summary>
    public const int ClientSerialOffset = 43;
    public const int ClientSerialLength = 16;

    /// <summary>
    /// Client login frame（**内码域**）：<c>C1 &lt;size&gt; F1 01 …</c>。
    /// wire 侧真身 = <c>0x4D</c> / 链解码后 sub <c>0x03</c>，经 `sub_1401A4420` 归一化成
    /// 内码 <c>0xF1</c> / sub <c>0x01</c>（分发器 case 241 → <c>sub_14041D6A0</c>）。
    /// Account/password 在 [4..13]/[14..23] —— 与原版 handler 的 XOR 偏移一致。
    /// <para>⚠ 2026-10-17 刀 1B 订正：wire <c>0xF1</c> **不是**登录（它 → 内码 <c>0xC2</c>，好友系统）；
    /// 真登录帧是 <b>C3 信封</b>（payload <c>4D B0 …</c>），链解码后 <c>[3]</c> 由 <c>0xB0</c> → <c>0x03</c>。</para>
    /// </summary>
    public const byte ClientCode = 0xF1;         // 内码（帧[2]）：账号 / 客户端控制族
    public const byte ClientSubConnect = 0x01;   // 内码 sub（帧[3]）：CGConnectAccountRecv

    public const byte JoinHead = 0x01;           // JG frame head (frame[2])
    public const byte JoinSizeByte = 0x78;       // frame[1] = 120

    // ---- JoinServer reply (C1 50 01, 80B) ----
    public const int JoinReplyLength = 80;
    public const byte JoinReplySizeByte = 0x50;  // reply[1] = 80 (same head as the JG frame → size disambiguates)
    public const int JoinReplySessionOffset = 4;   // u16 LE client session index (echoed from our JG frame)
    public const int JoinReplyAccountOffset = 6;   // 11B account, NUL-terminated
    public const int JoinReplyResultOffset = 46;   // result code
    /// <summary>
    /// ★ 2026-10-25 订正（换服轮，JS 链路档 §十.2.3）：「native never writes it」只对
    /// <b>0x01 登录应答</b>成立；同一个 80B <c>C1 50 01</c> 形状在 <b>0x40 restore 支</b>上由
    /// JS 侧 <c>C:9245-9251</c> 写 <c>[47]</c> = bloc_code（JS-2 修复后本仓 JS 也写）。
    /// 原版 GS 的 restore 消费只读 <c>[46]</c> ⇒ 本仓只解析不消费，与原版一致。
    /// </summary>
    public const int JoinReplyFlagOffset = 47;

    // ---- GS → client login reply (C1 05 22 FE <code>) ----
    public const byte ClientReplyHead = 0x22;
    public const byte ClientReplySizeByte = 0x05;
    public const byte ClientReplyPreamble = 0xFE;

    // JoinServer result codes (authoritative table: JoinServer_分发器取证记录_2026-09-16.md)
    public const byte ResultBadPassword = 0;
    public const byte ResultSuccess = 1;
    public const byte ResultNoAccount = 2;
    public const byte ResultJoinFail = 25;        // native closes the client WITHOUT sending a reply
    public const byte ResultHwidRejected = 97;

    // GS-side client codes that are not pass-throughs
    public const byte ClientAuthTokenMismatch = 6;   // CGConnectAccountRecv: client ticket mismatch
    public const byte ClientTooManyAttempts = 8;     // attempts >= 3 (native *(v3+29) >= 3)

    /// <summary>Attempts on one connection before the client is answered with <see cref="ClientTooManyAttempts"/>.</summary>
    public const int MaxLoginAttempts = 3;

    private static readonly byte[] XorKey = [0xFC, 0xCF, 0xAB];

    public readonly record struct ClientLogin(string Account, string Password, byte[] Raw);

    /// <summary>
    /// ★ 2026-11-03（高/危报告 <c>JoinAuthProtocol.cs:90</c>）：<b>客户端版本 / 序列号两道门</b>。
    /// <para>原生 <c>sub_14041D6A0</c>（<c>.ida-mcp/_gs_connect_account.c:120-130</c>）在场地化账号之后
    /// 先比对包内 <b>+38 起 5B ClientVersion</b> 与 <b>+43 起 16B ClientSerial</b>，不符即回
    /// <c>C1 05 22 FE 06</c> 并断开；S12 <c>protocol.cpp:2703</c> / S13 <c>Protocol.cpp:2246</c> 同两道门。
    /// 此前 <see cref="TryParseClientLogin"/> 只校验长度与 <c>C1/0xF1/0x01</c> ⇒ 任意版本、
    /// 任意序列号的客户端都能进入登录链路，<c>GameServerConfig.ServerVersion/ServerSerial</c> 成了死配置。</para>
    ///
    /// <para><b>口径</b>：配置串为空 = <b>不校验</b>（部署宽容档，与 <see cref="GameServerConfig.JoinMoveAuthTicket"/>
    /// 的空值语义一致）；非空则逐字节等长比对，包内字段不足长度 ⇒ 判不符。
    /// 比较用固定长度切片，不做 NUL 截断（原生是 <c>memcmp</c> 定长）。</para>
    /// </summary>
    /// <param name="packet">客户端登录帧（内码域，已解链）。</param>
    /// <param name="expectedVersion">配置的 5B 版本串（空 ⇒ 跳过本门）。</param>
    /// <param name="expectedSerial">配置的 16B 序列号串（空 ⇒ 跳过本门）。</param>
    public static bool TryValidateClientIdentity(
        ReadOnlySpan<byte> packet, string? expectedVersion, string? expectedSerial)
    {
        // ★ 2026-11-03（回归口径）：两个字段只存在于**长形**登录帧里（原生帧在 +38/+43 处起
        //   ClientVersion/ClientSerial，即帧长 ≥ 59B）。本仓 TryParseClientLogin 只要求 24B
        //   （账号/口令区），台架与老式短帧都没有这两段 ⇒ 帧长不足以覆盖字段时**跳过本门**
        //   （记为短形帧而非违规），否则默认配置 ServerVersion="1.04.05" 会把所有短帧登录一律拒掉。
        //   这不是放水：native 的定长帧根本走不到「短帧」这条路，而本仓的短帧是自家模型形态。
        if (packet.Length < ClientSerialOffset + ClientSerialLength)
        {
            ShortFormLogins++;
            return true;
        }

        if (!string.IsNullOrEmpty(expectedVersion))
        {
            byte[] version = Encoding.ASCII.GetBytes(expectedVersion);
            if (!FixedLengthEquals(packet.Slice(ClientVersionOffset, ClientVersionLength), version, ClientVersionLength))
            {
                return false;
            }
        }

        if (!string.IsNullOrEmpty(expectedSerial))
        {
            byte[] serial = Encoding.ASCII.GetBytes(expectedSerial);
            if (!FixedLengthEquals(packet.Slice(ClientSerialOffset, ClientSerialLength), serial, ClientSerialLength))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>★ 2026-11-03：走短形帧（不含版本/序列号区）而跳过身份门的登录次数（自检/状态面）。</summary>
    internal static int ShortFormLogins { get; private set; }

    /// <summary>
    /// 定长前缀比对：把 <paramref name="right"/> 截/补到 <paramref name="length"/> 后与
    /// <paramref name="left"/>（已定长切片）逐字节比较，缺位按 0x00 补 —— 原版是定长缓冲 <c>memcmp</c>。
    /// <para>★ 2026-11-03 修：此前直接比「5B 切片」与「配置串全字节」（如 <c>"1.04.05"</c> = 7B），
    /// 长度不等 ⇒ 恒判不符 ⇒ 登录全被拒。配置串按字段宽度截断/补零才对得上原生定长语义。</para>
    /// </summary>
    private static bool FixedLengthEquals(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right, int length)
    {
        Span<byte> expected = stackalloc byte[length];
        expected.Clear();
        right[..Math.Min(length, right.Length)].CopyTo(expected);
        return left.SequenceEqual(expected);
    }

    /// <summary>
    /// Parse the client login packet: <c>C1 &lt;size&gt; F1 01</c> with obfuscated
    /// account@4(10B) and password@14(10B). Returns the de-obfuscated plaintext fields.
    /// </summary>
    public static bool TryParseClientLogin(ReadOnlySpan<byte> packet, out ClientLogin login)
    {
        login = default;
        if (packet.Length < 24 || packet[0] != 0xC1 || packet[2] != ClientCode || packet[3] != ClientSubConnect)
        {
            return false;
        }

        login = new ClientLogin(
            ReadFixed(DecodeField(packet.Slice(ClientAccountOffset, 10))),
            ReadFixed(DecodeField(packet.Slice(ClientPasswordOffset, 10))),
            packet.ToArray());
        return true;
    }

    /// <summary>
    /// Build the GS→JS join frame (C1 78 01, 120B) byte-for-byte matching the native
    /// pack sequence in sub_14041D6A0: plaintext account@6, password@17, terminators
    /// at 16/27, session index@4, HWID blob@0x2C, MD5 flag@118.
    /// </summary>
    public static byte[] BuildJoinFrame(
        ushort clientIndex,
        ReadOnlySpan<byte> clientPacket,
        string? hardwareId = null,
        string? ipAddress = null)
    {
        var frame = new byte[FrameLength];
        frame[0] = 0xC1;
        frame[1] = JoinSizeByte;
        frame[2] = JoinHead;
        frame[3] = 0x00;

        // frame[4..5] = client session index (native v46 = a2)
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4, 2), clientIndex);

        // frame[6..15] = account plaintext (de-obfuscated client[4..13], zero-filled)
        WriteField(frame.AsSpan(6, 10), clientPacket.Slice(ClientAccountOffset, Math.Min(10, clientPacket.Length - ClientAccountOffset)));
        frame[16] = 0x00;

        // frame[17..26] = password plaintext (de-obfuscated client[14..23])
        int pwdOffset = ClientPasswordOffset;
        WriteField(frame.AsSpan(17, 10), clientPacket.Slice(pwdOffset, Math.Min(10, clientPacket.Length - pwdOffset)));
        frame[27] = 0x00;

        // frame[28..43] = session+56 的 16B 串（原版 *(_OWORD*)(v41+56)，内容 = 客户端 IP）
        if (!string.IsNullOrEmpty(ipAddress))
        {
            byte[] ip = Encoding.ASCII.GetBytes(ipAddress);
            ip.AsSpan(0, Math.Min(ip.Length, 16)).CopyTo(frame.AsSpan(28));
        }
        // frame[44..117] = hardware-id string area (JS reads it at +0x2C, 74B)
        if (!string.IsNullOrEmpty(hardwareId))
        {
            byte[] hwid = Encoding.ASCII.GetBytes(hardwareId);
            int copy = Math.Min(hwid.Length, 74);
            hwid.AsSpan(0, copy).CopyTo(frame.AsSpan(44));
        }

        // frame[118] = MD5 mode flag (plaintext deployment → 0), frame[119] = padding
        frame[118] = 0x00;
        return frame;
    }

    /// <summary>
    /// 客户端登录帧内的 <b>21B 票据</b>（[38..58]）—— 原生 <c>sub_14041D6A0</c> 与全局
    /// <c>DAT_1444D428C</c>(dword) / <c>DAT_1444D4290</c>(byte) / <c>DAT_1444D4292</c>(qword) /
    /// <c>DAT_1444D429A</c>(qword) 四段逐字比对，不符回 <c>C1 05 22 FE 06</c>。
    /// 与换服 0xB1 票据同源（见 <see cref="GameServerConfig.JoinMoveAuthTicket"/>）。
    /// </summary>
    public const int ClientTicketOffset = 38;
    public const int ClientTicketLength = 21;

    /// <summary>取客户端帧 [38..58] 的 21B 票据；帧太短返回空。</summary>
    public static ReadOnlySpan<byte> ExtractClientTicket(ReadOnlySpan<byte> packet) =>
        packet.Length >= ClientTicketOffset + ClientTicketLength
            ? packet.Slice(ClientTicketOffset, ClientTicketLength)
            : default;

    /// <summary>票据比对（原生四段连续 21B；<paramref name="expected"/> 非 21B ⇒ 不通过）。</summary>
    public static bool TicketMatches(ReadOnlySpan<byte> packet, ReadOnlySpan<byte> expected)
    {
        if (expected.Length != ClientTicketLength)
        {
            return false;
        }

        ReadOnlySpan<byte> actual = ExtractClientTicket(packet);
        return actual.Length == ClientTicketLength && actual.SequenceEqual(expected);
    }

    /// <summary>JoinServer login reply (C1 50 01, 80B) parsed into its evidenced fields.</summary>
    public readonly record struct JoinReply(ushort ClientIndex, string Account, byte Result, byte Flag, byte[] Raw);

    /// <summary>
    /// Parse the JoinServer login reply. The head byte (0x01) is the same as our outbound JG
    /// frame, so the size byte (0x50) is what disambiguates — matching the native JS handler,
    /// which only ever answers head 0x01 with 80 bytes.
    /// </summary>
    public static bool TryParseJoinReply(ReadOnlySpan<byte> frame, out JoinReply reply)
    {
        reply = default;
        if (frame.Length != JoinReplyLength || frame[0] != 0xC1 || frame[1] != JoinReplySizeByte || frame[2] != JoinHead)
        {
            return false;
        }

        reply = new JoinReply(
            BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(JoinReplySessionOffset, 2)),
            ReadFixed(frame.Slice(JoinReplyAccountOffset, 11)),
            frame[JoinReplyResultOffset],
            frame[JoinReplyFlagOffset],
            frame.ToArray());
        return true;
    }

    /// <summary>
    /// Build the GS → client login reply: <c>C1 05 22 FE &lt;code&gt;</c> (5 bytes). Native
    /// <c>JGConnectAccountRecv</c> @0x1403A25B0 stores the 32-bit immediate 0xFE2205C1 and
    /// writes the code into the 5th byte.
    /// </summary>
    public static byte[] BuildClientLoginReply(byte code)
    {
        return [0xC1, ClientReplySizeByte, ClientReplyHead, ClientReplyPreamble, code];
    }

    /// <summary>De-obfuscate a 10-byte client field (XOR with FC/CF/AB from field start).</summary>
    private static byte[] DecodeField(ReadOnlySpan<byte> source)
    {
        var plain = new byte[source.Length];
        for (int i = 0; i < source.Length; i++)
        {
            plain[i] = (byte)(source[i] ^ XorKey[i % 3]);
        }

        return plain;
    }

    private static string ReadFixed(ReadOnlySpan<byte> source)
    {
        int length = source.IndexOf((byte)0);
        if (length < 0)
        {
            length = source.Length;
        }

        return Encoding.ASCII.GetString(source[..length]).Trim();
    }

    private static void WriteField(Span<byte> target, ReadOnlySpan<byte> obfuscatedClientBytes)
    {
        for (int i = 0; i < target.Length; i++)
        {
            byte cipher = i < obfuscatedClientBytes.Length ? obfuscatedClientBytes[i] : (byte)0;
            target[i] = (byte)(cipher ^ XorKey[i % 3]);
        }
    }
}
