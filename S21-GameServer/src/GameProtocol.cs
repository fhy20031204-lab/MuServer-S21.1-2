using System.Buffers.Binary;
using System.Text;

namespace MuServer.GameServer;

/// <summary>
/// Wire evidence recovered from GameServerRecovered.gpr (roadmap 18).
///
/// - GameServer is the outbound connector: it reads the upstream targets
///   (DataServer/JoinServer/EXDataServer/ConnectServer) from
///   <c>GameServerInfo - Common.dat</c> and connects to them (offsets
///   +0xece8/+0xecd4/+0xed10/+0xecfc). It also listens on ServerPort for the
///   game client.
/// - The GameServer→upstream registration shares the cross-server
///   <c>C1 3A 00</c> shape already implemented in the DataServer/JoinServer/
///   EXDataServer rewrites (port u16@4, name[50]@6, serverCode u16@0x38).
/// - Head/sub-head observation follows the recovered cross-server law:
///   C1/C3 head@2 sub@3; C2/C4 head@3 sub@4.
///
/// <para><b>Client→GS (CG) dispatch law</b> — corrected 2026-09-16 from
/// <c>sub_1404162C0</c> (the CG dispatcher, 136 cases) and <c>sub_140280270</c>
/// (the name mapper, 58 first-level codes + 11 sub-code families):</para>
///
/// <list type="bullet">
/// <item>Client frames are <c>C1 &lt;size&gt; &lt;code&gt; &lt;sub&gt; &lt;payload&gt;</c>.</item>
/// <item><b>frame[2] = 一级消息码</b> (0x00–0xFE, 136 dispatch cases) — this is what
/// the dispatcher switches on. It is <i>not</i> a "head" in the cross-server sense.</item>
/// <item><b>frame[3] = 二级判别字节</b>, used only by the overloaded codes
/// (0xF1, 0xF3, 0x3E, 0x4C–0x4E, 0x59, 0x75–0x78, 0x7C, 0x7E).</item>
/// </list>
///
/// <para>Earlier docs described this as "161 消息名 / 56 head / 0x00–0x09 多语义重载区";
/// that came from a regex in <c>.ida-mcp/_gs_cg_table.py</c> that spanned case boundaries.
/// The overload region is real, but it is keyed by the code families above — not by
/// heads 0x00–0x09. Re-extraction: <c>.ida-mcp/_gs_cg_parse.py</c>.</para>
/// </summary>
internal static class GameProtocol
{
    public const int ServerNameLength = 50;
    public const byte RegistrationHead = 0x00;

    // ---- CG 一级消息码（帧[2]），仅列 Slice-3 需要的族 ----

    /// <summary>账号 / 客户端控制族；帧[3] 为子码。</summary>
    public const byte CgAccountFamily = 0xF1;

    /// <summary>角色族（选角链路）；帧[3] 为子码。</summary>
    public const byte CgCharacterFamily = 0xF3;

    /// <summary>0xF3 子码：角色列表。</summary>
    public const byte CgSubCharacterList = 0x00;

    /// <summary>0xF3 子码：建角色。</summary>
    public const byte CgSubCharacterCreate = 0x01;

    /// <summary>0xF3 子码：删角色。</summary>
    public const byte CgSubCharacterDelete = 0x02;

    /// <summary>0xF3 子码：角色信息（选中）。</summary>
    public const byte CgSubCharacterInfo = 0x03;

    /// <summary>0xF3 子码：加点提交（原版 <c>sub_14041E6C0</c>，读 <c>帧[4]</c> 作属性下标）。</summary>
    public const byte CgSubCharacterAddPoint = 0x06;

    /// <summary>0xF3 子码：硬件 ID 上报（无第二级 switch，走独立分支）。</summary>
    public const byte CgSubHardwareId = 0xFF;

    public readonly record struct RegistrationFrame(byte Id, ushort Port, string Name, ushort ServerCode);

    /// <summary>
    /// 客户端帧是否属于角色族 <c>C1 &lt;size&gt; F3 …</c>。
    /// 只判族，子码分派交给调用方（0x00 列表 / 0x01 建角 / 0x02 删角 / 0x03 选角 / 0xFF HWID）。
    /// </summary>
    public static bool IsCharacterFamily(ReadOnlySpan<byte> packet)
    {
        return packet.Length >= 4 && packet[0] == 0xC1 && packet[2] == CgCharacterFamily;
    }

    /// <summary>
    /// Builds the GameServer→upstream registration frame (C1 3A 00) that the
    /// native GameServer sends after connecting to DataServer/JoinServer/
    /// EXDataServer.
    /// </summary>
    public static byte[] BuildRegistration(RegistrationFrame registration)
    {
        var packet = new byte[0x3A];
        packet[0] = 0xC1;
        packet[1] = 0x3A;
        packet[2] = RegistrationHead;
        packet[3] = registration.Id;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), registration.Port);
        WriteFixedString(packet.AsSpan(6, ServerNameLength), registration.Name);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(0x38, 2), registration.ServerCode);
        return packet;
    }

    /// <summary>
    /// Head/sub-head observation key; mirrors DataProtocol.Observe so each
    /// incoming upstream frame is census-accounted before any handler exists.
    /// </summary>
    public readonly record struct HeadObservation(byte Head, byte? SubHead, int Size);

    public static HeadObservation Observe(ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 3)
        {
            return new HeadObservation(0xFF, null, packet.Length);
        }

        // DEVS 帧（GS↔DataServer 链路，不是 C1）: [0]=0x38 [5]=0xF9 [6]=sub [8]=head
        if (packet[0] == DevsMarker)
        {
            if (packet.Length < DevsHeaderLength)
            {
                return new HeadObservation(0xFF, null, packet.Length);
            }

            return new HeadObservation(packet[8], packet[6], packet.Length);
        }

        bool longFrame = packet[0] is 0xC2 or 0xC4;
        int headOffset = longFrame ? 3 : 2;
        byte head = packet[headOffset];
        byte? sub = packet.Length > headOffset + 1 ? packet[headOffset + 1] : null;
        return new HeadObservation(head, sub, packet.Length);
    }

    // ---- DEVS 帧（GS ↔ DataServer） ----

    /// <summary>DEVS 帧标记（[0]）。与 JS 链路的 C1 帧是两套格式。</summary>
    public const byte DevsMarker = 0x38;

    /// <summary>DEVS 常量字节（[5]）。</summary>
    public const byte DevsConstant = 0xF9;

    /// <summary>DEVS 头长度；业务数据从 [10] 起。</summary>
    public const int DevsHeaderLength = 10;

    /// <summary>
    /// 构造 DEVS 帧：<c>[0]=0x38 [1..4]=总长 [5]=0xF9 [6]=sub [8]=head [10..]=body</c>。
    /// 与 DataServer 重写版 <c>DataProtocol.BuildDevsResponse</c> 同一格式。
    /// </summary>
    public static byte[] BuildDevsFrame(byte head, byte sub, ReadOnlySpan<byte> body)
    {
        int total = DevsHeaderLength + body.Length;
        var frame = new byte[total];
        frame[0] = DevsMarker;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), total);
        frame[5] = DevsConstant;
        frame[6] = sub;
        frame[8] = head;
        body.CopyTo(frame.AsSpan(DevsHeaderLength));
        return frame;
    }

    /// <summary>
    /// 定长槽串解码 —— <b>GBK</b>（本服 DG/角色名/公会名均为 GBK 字节，见
    /// <c>CharacterListProtocol.cs:36</c>）；ASCII 是 GBK 子集，纯英文路径不受影响。
    /// </summary>
    public static string ReadFixedString(ReadOnlySpan<byte> source)
    {
        int length = source.IndexOf((byte)0);
        if (length < 0)
        {
            length = source.Length;
        }

        return Gbk.GetString(source[..length]);
    }

    /// <summary>定长槽串编码 —— <b>GBK</b>；超出槽长按字节截断（原生同样可能截断半个双字节字符）。</summary>
    public static void WriteFixedString(Span<byte> destination, string value)
    {
        destination.Clear();
        byte[] bytes = Gbk.GetBytes(value);
        bytes.AsSpan(0, Math.Min(bytes.Length, destination.Length)).CopyTo(destination);
    }

    private static readonly Encoding Gbk = CreateGbk();

    private static Encoding CreateGbk()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding("GBK");
    }
}

