using System.Buffers.Binary;
using System.Text;

namespace MuServer.DataServer;

/// <summary>
/// Wire evidence recovered from DataServerRecovered.gpr.
///
/// - GameServer registration: `[ServerManager][%d] ServerInfo (%s) (%d) (%d)
///   (%d)` — four parameters (name + three numbers), one more than the
///   EXDataServer variant. The frame family matches the C1 3A 00 shape used
///   by JoinServer/ChatServer/EXDataServer (port@4 LE, name@6×50,
///   serverCode@0x38); the fourth log column is the server code.
/// - Main dispatcher `0x1400296E0` reads the head byte at `packet + 8`
///   (`v3 = *(QWORD*)(a2+16); switch (*(BYTE*)(v3+8))`) and switches through a
///   256-entry jump table; `case 0` is the DEVS registration path
///   (`sub_14001F010`). Per-family sub-switches live **inside the callee** and
///   sit on different offsets per family — e.g. `0xE0` enters `sub_140042ED0`,
///   whose first discriminator read is `movzx eax, byte ptr [rdx+7]` (sub @
///   `[7]`, not `[6]`). Exact byte semantics of most heads still need a live
///   census — the rewrite therefore ships a per-(head, sub) counter and full
///   hex logging first.
///   ⚠ 2026-09-25 订正：本节原写「dispatcher FUN_1400287bd switches on the
///   byte at the packet's +4 offset」—— 函数名与偏移均系旧记，已按一手伪码改正。
/// </summary>
internal static class DataProtocol
{
    public const int ServerNameLength = 50;

    public readonly record struct RegistrationRequest(byte Id, ushort Port, string Name, ushort ServerCode, ushort Extra);

    public static bool TryParseRegistration(ReadOnlySpan<byte> packet, out RegistrationRequest registration)
    {
        registration = default;
        // 旧季 C1 注册帧：S12 发送侧 size=sizeof(SDHP_SERVERINFO)=0x3D（尾含 ServerVIP@58、
        // MaxHWIDUseCount@59..60），本季 DEVS 路径另走 0x38。这里按 ≥0x3A 放行，不再强等 0x3A。
        if (packet.Length < 0x3A || packet[0] != 0xC1 || packet[1] < 0x3A || packet[2] != 0x00)
        {
            return false;
        }

        registration = new RegistrationRequest(
            packet[3],
            BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(4, 2)),
            ReadFixedString(packet.Slice(6, ServerNameLength)),
            BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(0x38, 2)),
            // C1 帧没有分组字段：[0x3A] 起是 ServerVIP/MaxHWIDUseCount，旧实现读 [0x38..39]
            // 只是把 ServerCode 复制一遍（Extra 恒等于 ServerCode）。分组广播请走 DEVS 路径 [66..67]。
            0);
        return true;
    }

    /// <summary>
    /// Head/sub-head observation key. Mirrors the recovered cross-server law
    /// (EXDataServer roadmap 16.1): C1/C3 frames carry head at offset 2 and
    /// sub at 3; C2/C4 long frames shift both by one (head at 3, sub at 4).
    /// </summary>
    public readonly record struct HeadObservation(byte Head, byte? SubHead, int Size);

    public static HeadObservation Observe(ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 3)
        {
            return new HeadObservation(0xFF, null, packet.Length);
        }

        // DEVS 帧(0x38, 2026-09-05 抓包确认): head=pkt[8]；判别字节分两种：
        //   - 0xE0 公会族：判别字节在 [7]（原版 sub_140042ED0 首读 movzx eax,byte ptr [rdx+7]；
        //     CGuildE0Handler 亦按 pkt[7] 分流），而 [6] 恒为 0x00。
        //   - 其余 head：判别字节在 [6]（实测 0xF8/0xFC 帧 [6] 即 sub、[7]=0x00）。
        // ⚠ 2026-09-25 订正：旧实现对 0xE0 也读 [6]，于是 Census / 未知帧日志 / 精确 sub 注册
        //   一律记成 "0xE0/0x00"。head 级派发仍可达（CGuildE0Handler 注册为 sub=null），故此前未暴露。
        if (packet[0] == 0x38)
        {
            if (packet.Length < 9)
            {
                return new HeadObservation(0xFF, null, packet.Length);
            }
            byte devsHead = packet[8];
            byte? devsSub = devsHead == 0xE0 ? packet[7] : packet[6];
            return new HeadObservation(devsHead, devsSub, packet.Length);
        }

        bool longFrame = packet[0] is 0xC2 or 0xC4;
        int headOffset = longFrame ? 3 : 2;
        byte head = packet[headOffset];
        byte? sub = packet.Length > headOffset + 1 ? packet[headOffset + 1] : null;
        return new HeadObservation(head, sub, packet.Length);
    }

    /// <summary>
    /// 构造 DEVS 回包(2026-09-05 抓包: 原版回包 [0]=0x38 [1]=len [5]=F9 [6]=sub [8]=head,与请求一致)。
    /// body 即帧 [10..] 起的业务数据。
    /// </summary>
    public static byte[] BuildDevsResponse(byte head, byte sub, ReadOnlySpan<byte> body)
    {
        int total = 10 + body.Length;
        var resp = new byte[total];
        resp[0] = 0x38;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), total);
        resp[5] = 0xF9;
        resp[6] = sub;
        resp[8] = head;
        body.CopyTo(resp.AsSpan(10));
        return resp;
    }

    /// <summary>
    /// ★ 2026-10-24（P1-1/G3）：ServerName 等 DEVS 文本字段是 GBK（实测注册名 "神罚一区"），
    /// 原版 <c>S13 DataServerProtocol.cpp:872</c> 亦按原始字节 '%s' 绑定 —— 旧 ASCII 解码把
    /// 高位字节变 '?'。GBK 对纯 ASCII 前向兼容，IP/hex 类字段无回归。
    /// </summary>
    public static string ReadFixedString(ReadOnlySpan<byte> source)
    {
        int length = source.IndexOf((byte)0);
        if (length < 0)
        {
            length = source.Length;
        }

        Handlers.GbkInit.Ensure();
        return Encoding.GetEncoding("GBK").GetString(source[..length]);
    }

    public static void WriteFixedString(Span<byte> destination, string value)
    {
        destination.Clear();
        Handlers.GbkInit.Ensure();
        byte[] bytes = Encoding.GetEncoding("GBK").GetBytes(value);
        bytes.AsSpan(0, Math.Min(bytes.Length, destination.Length)).CopyTo(destination);
    }

    /// <summary>
    /// 把请求 payload（[10..] 起）整段回显到回包 payload 里。
    ///
    /// 为什么必须回显（2026-09-11 实测）：原版 DataServer 的所有 DEVS 回包都会把请求
    /// 的 payload 原样带回（如 0x0C/0x00 回包 [12..17] = "calib01"）。GS 侧各
    /// `*Recv` 处理函数会从回包解析 Account/CharacterIndex 来核对会话，缺失即判
    /// `Invalid Account` → `CloseClient` → 客户端掉线重连（症状：进图后被踢）。
    ///
    /// 注意：请求里 account 位于 [12]、CharacterIndex 位于 [50]，
    /// 与早期推断的 [10]/[48] 相差 2 —— 所以**不要只挑字段写，整段回显最稳**。
    /// </summary>
    public static int EchoRequestPayload(ReadOnlySpan<byte> request, Span<byte> response)
    {
        const int PayloadOffset = 10;
        if (request.Length <= PayloadOffset || response.Length <= PayloadOffset)
        {
            return 0;
        }

        int count = Math.Min(response.Length - PayloadOffset, request.Length - PayloadOffset);
        request.Slice(PayloadOffset, count).CopyTo(response.Slice(PayloadOffset, count));
        return count;
    }
}
