// ★ 2026-10-17 刀 1A：客户端 ↔ GameServer 线路密码层（收发双向）。
//
// 证据链（全部一手，不复制第二份表）：
//   · .ida-mcp/_r97_s2c_cipher_recon.md §六（RPM 实测 A/B/键）与 §七（上行 XOR32 链）
//   · tools/gs_capture_decrypt.py —— 同一算法的参考实现 + 自检向量来源
//   · 2026-10-17 L6 采集件（live_capture_…_s2.json）实测：上行 66 帧 / 下行 1,948 帧
//     **零帧**以 C1~C4 开头，首字节 0x58/0x5A/0x59 ⇒ 连服务端首包都是仿射态。
//
// 三层：
//   ① 外层仿射（全帧，收发双向）：wire = A ^ (B + plain)，A=0xDB B=0xC0
//   ② C3/C4 信封：DES-XEX3 / ECB，24B 键；明文[0]=会话计数器，末字节=垫数
//   ③ 上行 C1/C2 帧体 XOR32 链：b[i] ^= b[i-1] ^ key[i%32]，head 不动
//
// ⚠ 下行**无**第③层（原版实测："Welcome to Server" 等明文自证）。
// ⚠ 登录帧（wire 0xF1 sub 0x01）**不走**第③层：24B 帧原始字节直接 XOR[FC,CF,AB]
//   即得账号 "1111"；做链解码反而变乱码（2026-10-17 实测，见 SelfTest 金标）。
// ⚠ 本类只做**密码层**；C3/C4 的选用策略（哪些下行帧该用哪个标记）属接线层，另行取证。

using System.Security.Cryptography;

namespace MuServer.GameServer;

/// <summary>
/// 客户端 ↔ GameServer 线路密码层。每会话一个实例（发送计数器逐包递增）。
/// </summary>
internal sealed class TransportCipher
{
    /// <summary>外层仿射常量 A（运行期实测 0xDB，RPM 自证）。</summary>
    public const byte OuterA = 0xDB;

    /// <summary>外层仿射常量 B（运行期实测 0xC0）。</summary>
    public const byte OuterB = 0xC0;

    // 24B DES-XEX3 键（x1 | k | x3），RPM 实测。
    private static readonly byte[] DesxX1 = [0x0C, 0xB0, 0x66, 0xCC, 0xEF, 0x92, 0x8C, 0x5C];
    private static readonly byte[] DesxK = [0x65, 0xF4, 0xAC, 0x3F, 0x71, 0xF2, 0x7B, 0xCE];
    private static readonly byte[] DesxX3 = new byte[8];

    /// <summary>上行 XOR32 链键（= mu_crypto 的 MU_XOR32_DEFAULT_KEY，同一出处）。</summary>
    internal static readonly byte[] Xor32Key =
    [
        0xAB, 0x11, 0xCD, 0xFE, 0x18, 0x23, 0xC5, 0xA3,
        0xCA, 0x33, 0xC1, 0xCC, 0x66, 0x67, 0x21, 0xF3,
        0x32, 0x12, 0x15, 0x35, 0x29, 0xFF, 0xFE, 0x1D,
        0x44, 0xEF, 0xCD, 0x41, 0x26, 0x3C, 0x4E, 0x4D,
    ];

    private readonly DES _des;
    private readonly object _desLock = new();
    private byte _sendCounter;

    public TransportCipher()
    {
        _des = DES.Create();
        _des.Key = DesxK;
        _des.Mode = CipherMode.ECB;
        _des.Padding = PaddingMode.None;
    }

    /// <summary>发送计数器现值（下一帧会用这个值）。</summary>
    public byte NextSendCounter => _sendCounter;

    // ── ① 外层仿射 ────────────────────────────────────────────────────────────

    /// <summary>线上字节 → 明文（p = (c ^ A) - B）。</summary>
    public static byte[] DecodeOuter(ReadOnlySpan<byte> wire)
    {
        var plain = new byte[wire.Length];
        for (int i = 0; i < wire.Length; i++)
        {
            plain[i] = (byte)((wire[i] ^ OuterA) - OuterB);
        }

        return plain;
    }

    /// <summary>明文 → 线上字节（wire = A ^ (B + p)）。</summary>
    public static byte[] EncodeOuter(ReadOnlySpan<byte> plain)
    {
        var wire = new byte[plain.Length];
        for (int i = 0; i < plain.Length; i++)
        {
            wire[i] = (byte)((plain[i] + OuterB) ^ OuterA);
        }

        return wire;
    }

    // ── ③ 上行 XOR32 链 ──────────────────────────────────────────────────────

    /// <summary>链起点：C1/C3 为 [2]（head 不动），C2/C4 为 [3]。</summary>
    private static int ChainStart(ReadOnlySpan<byte> frame) => frame[0] is 0xC1 or 0xC3 ? 2 : 3;

    /// <summary>上行帧体解码（降序，保证 b[i-1] 已是明文）。</summary>
    public static void ChainDecodeInPlace(Span<byte> frame)
    {
        int start = ChainStart(frame);
        for (int i = frame.Length - 1; i > start; i--)
        {
            frame[i] ^= (byte)(frame[i - 1] ^ Xor32Key[i % Xor32Key.Length]);
        }
    }

    /// <summary>上行帧体编码（升序，链的逆运算；与解码对称）。</summary>
    public static void ChainEncodeInPlace(Span<byte> frame)
    {
        int start = ChainStart(frame);
        for (int i = start + 1; i < frame.Length; i++)
        {
            frame[i] ^= (byte)(frame[i - 1] ^ Xor32Key[i % Xor32Key.Length]);
        }
    }

    // ── ② DES-XEX3 单块 ──────────────────────────────────────────────────────

    private void DesxEncryptBlock(ReadOnlySpan<byte> plain, Span<byte> cipher)
    {
        Span<byte> t = stackalloc byte[8];
        for (int i = 0; i < 8; i++)
        {
            t[i] = (byte)(plain[i] ^ DesxX1[i]);
        }

        lock (_desLock)
        {
            _des.EncryptEcb(t, cipher, PaddingMode.None);
        }

        for (int i = 0; i < 8; i++)
        {
            cipher[i] ^= DesxX3[i];
        }
    }

    private void DesxDecryptBlock(ReadOnlySpan<byte> cipher, Span<byte> plain)
    {
        Span<byte> t = stackalloc byte[8];
        for (int i = 0; i < 8; i++)
        {
            t[i] = (byte)(cipher[i] ^ DesxX3[i]);
        }

        lock (_desLock)
        {
            _des.DecryptEcb(t, plain, PaddingMode.None);
        }

        for (int i = 0; i < 8; i++)
        {
            plain[i] ^= DesxX1[i];
        }
    }

    // ── 整帧解码 / 编码 ──────────────────────────────────────────────────────

    /// <summary>登录帧识别（**已归一化后**的内码域：0xF1 sub 0x01）。</summary>
    public static bool IsLoginFrame(ReadOnlySpan<byte> frame) =>
        frame.Length >= 4 && frame[2] == 0xF1 && frame[3] == 0x01;

    /// <summary>
    /// 解一帧**下行**（GS→客户端）：C1/C2 原样（下行无第③层），C3/C4 解信封。
    /// 输出统一为 C1 形态（[0]=C1 [1]=len [2]=head [3]=sub …）。
    /// </summary>
    public byte[] DecodeServerFrame(byte[] wireFrame)
    {
        byte marker = wireFrame[0];
        if (marker is 0xC1 or 0xC2)
        {
            return wireFrame;
        }

        if (marker is 0xC3 or 0xC4)
        {
            return WrapAsC1(DecryptEnvelope(wireFrame));
        }

        throw new InvalidDataException($"TransportCipher: 不支持的帧标记 0x{marker:X2}");
    }

    /// <summary>把 payload（[0]=head [1]=sub …）包成 C1 形态。</summary>
    /// <remarks>
    /// ★ 2026-11-03（高/危报告 <c>TransportCipher.cs:185</c>）：C1 的长度字段只有**一个字节**，
    /// <c>frame[1] = (byte)frame.Length</c> 会把 &gt;255B 的长度静默回绕（256 → 0、300 → 44），
    /// 下游若按 <c>[1]</c> 取长就会错帧。C4 信封头本身是 16 位长度 ⇒ 客户端可以构造出
    /// &gt;253B 的解密载荷来触发这条截断。C1 形态在协议上装不下 253B 以上，
    /// 故此处**显式拒绝**（抛 InvalidDataException，由会话层的 InvalidDataException 分支
    /// 记档后断链），不再发一个自相矛盾的帧。
    /// </remarks>
    private static byte[] WrapAsC1(byte[] payload)
    {
        var frame = new byte[2 + payload.Length];
        if (frame.Length > byte.MaxValue)
        {
            throw new InvalidDataException(
                $"TransportCipher: C1 形态装不下 {payload.Length}B 载荷（单字节长度域上限 {byte.MaxValue - 2}B）");
        }

        frame[0] = 0xC1;
        frame[1] = (byte)frame.Length;
        payload.CopyTo(frame.AsSpan(2));
        return frame;
    }

    /// <summary>
    /// 解一帧（输入：已过外层仿射逆变换、已按 C1~C4 分帧的帧）。
    /// C1/C2 → 上行 XOR32 链；C3/C4 → 拆信封 + DESX，**再**对重构出的 C1 帧走链解码。
    /// 输出统一为 **C1 形态的明文帧**（[0]=C1 [1]=len [2]=head [3]=sub …），供下游按内码判。
    /// <para>★ 刀 1B 订正：链解码**无例外**（原「登录帧跳过」特判已删）。真登录帧是
    /// <c>C3</c> 信封（payload <c>4D B0 …</c>），链解码后 <c>[3]</c> 由 <c>0xB0</c> → <c>0x03</c>，
    /// 账号 <c>1111</c> 也只在链解码后出现 —— 2026-10-17 实测（L6 采集 58B 帧）。</para>
    /// </summary>
    public byte[] DecodeInboundFrame(byte[] wireFrame)
    {
        byte marker = wireFrame[0];
        if (marker is 0xC1 or 0xC2)
        {
            var frame = (byte[])wireFrame.Clone();
            ChainDecodeInPlace(frame);
            return frame;
        }

        if (marker is 0xC3 or 0xC4)
        {
            byte[] frame = WrapAsC1(DecryptEnvelope(wireFrame));
            ChainDecodeInPlace(frame);
            return frame;
        }

        throw new InvalidDataException($"TransportCipher: 不支持的帧标记 0x{marker:X2}");
    }

    /// <summary>
    /// 编一帧（输入：C1 形态的明文帧；输出：可直接写 socket 的线上字节，含外层仿射）。
    /// <paramref name="marker"/> 为 C1/C2 ⇒ 下行原样（无第③层）；
    /// 为 C3/C4 ⇒ 取 <c>plainFrame[2..]</c> 作 payload 包信封 + DESX。
    /// </summary>
    public byte[] EncodeOutboundFrame(ReadOnlySpan<byte> plainFrame, byte marker = 0xC1)
    {
        if (plainFrame.Length < 3)
        {
            throw new InvalidDataException("TransportCipher: 明文帧短于 3 字节");
        }

        byte[] wire = marker is 0xC3 or 0xC4
            ? EncryptEnvelope(plainFrame, marker)
            : plainFrame.ToArray();
        return EncodeOuter(wire);
    }

    /// <summary>台架用：模拟**客户端**发送（上行 = 第③层 + 仿射）。</summary>
    /// <remarks>
    /// ★ 2026-11-03（高/危报告 <c>TransportCipher.cs:237</c>）：**链编码与服务端对称**。
    /// 原先此处对 <see cref="IsLoginFrame"/> 为真的帧跳过 <c>ChainEncodeInPlace</c>，
    /// 而服务端 <see cref="DecodeInboundFrame"/> 对所有上行帧一律走
    /// <c>ChainDecodeInPlace</c>（刀 1B 之后已无登录帧特判）⇒ 台架造出的 C1 形态登录帧
    /// 会被服务端按链解码成错误明文。现删掉这条残留特判，两侧逐帧对称。
    /// </remarks>
    public static byte[] EncodeClientFrame(ReadOnlySpan<byte> plainFrame)
    {
        var frame = plainFrame.ToArray();
        ChainEncodeInPlace(frame);
        return EncodeOuter(frame);
    }

    /// <summary>拆 C3/C4 信封并解密，返回 payload（[0]=head [1]=sub …，无 C1 头）。</summary>
    private byte[] DecryptEnvelope(ReadOnlySpan<byte> wire)
    {
        int headerSize = wire[0] == 0xC3 ? 2 : 3;
        ReadOnlySpan<byte> body = wire[headerSize..];
        if (body.Length < 9 || (body.Length - 1) % 8 != 0)
        {
            throw new InvalidDataException(
                $"TransportCipher: C{(wire[0] == 0xC3 ? 3 : 4)} 信封长度非法（body={body.Length}）");
        }

        int pad = body[^1];
        if (pad is 0 or > 8)
        {
            throw new InvalidDataException($"TransportCipher: 垫数字节非法（{pad}）");
        }

        ReadOnlySpan<byte> cipher = body[..^1];
        var plain = new byte[cipher.Length];
        Span<byte> block = stackalloc byte[8];
        for (int offset = 0; offset < cipher.Length; offset += 8)
        {
            DesxDecryptBlock(cipher[offset..], block);
            block.CopyTo(plain.AsSpan(offset));
        }

        // plain[0] = 会话计数器；payload = plain[1 .. ^pad]
        int payloadLength = plain.Length - 1 - pad;
        if (payloadLength <= 0)
        {
            throw new InvalidDataException("TransportCipher: 解密后 payload 为空");
        }

        return plain.AsSpan(1, payloadLength).ToArray();
    }

    /// <summary>把 payload 包成 C3/C4 信封并加密（返回未过仿射的线帧）。</summary>
    private byte[] EncryptEnvelope(ReadOnlySpan<byte> plainFrame, byte marker)
    {
        // 输入是 C1 形态（[0]=C1 [1]=len [2..]=payload），信封里只装 payload。
        ReadOnlySpan<byte> payload = plainFrame[2..];
        int total = 1 + payload.Length;                 // counter + payload
        int pad = 8 - (total % 8);
        if (pad == 0)
        {
            pad = 8;
        }

        var plain = new byte[total + pad];
        plain[0] = _sendCounter++;
        payload.CopyTo(plain.AsSpan(1));
        for (int i = total; i < plain.Length; i++)
        {
            plain[i] = (byte)pad;
        }

        var cipher = new byte[plain.Length];
        Span<byte> block = stackalloc byte[8];
        for (int offset = 0; offset < plain.Length; offset += 8)
        {
            DesxEncryptBlock(plain.AsSpan(offset), block);
            block.CopyTo(cipher.AsSpan(offset));
        }

        int headerSize = marker == 0xC3 ? 2 : 3;
        int totalLength = headerSize + cipher.Length + 1;
        var wire = new byte[totalLength];
        wire[0] = marker;
        if (headerSize == 2)
        {
            wire[1] = (byte)totalLength;
        }
        else
        {
            wire[1] = (byte)(totalLength >> 8);
            wire[2] = (byte)totalLength;
        }

        cipher.CopyTo(wire.AsSpan(headerSize));
        wire[^1] = (byte)pad;
        return wire;
    }
}
