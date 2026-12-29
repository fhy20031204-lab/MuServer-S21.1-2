using System.Buffers.Binary;
using System.Text;

namespace MuServer.GameServer;

/// <summary>
/// 反外挂处置的**上行线帧**（2026-11-03，按 21.1-2 反汇编落码）。
///
/// <para><b>封号帧 = DEVS <c>0x0F/0x02</c>，32B</b>。一手来源 <c>0x14031C950</c>（处置键
/// <c>AntihackBanCharacter</c> = 槽 <c>0x1444D44A4</c> 命中后调它）的组帧序列：</para>
/// <code>
/// [0]      = 0x38                    ; DEVS 头
/// [1..4]   = 0x20 (32)               ; 整帧长
/// [5]      = 0xF9
/// [6]      = 0x02                    ; sub
/// [8]      = 0x0F                    ; head
/// [0x0A..0x14] = 名字 11B            ; malloc 自 obj+0x8e；由 0x140319930(name, buf, 0xB) 截断写入
/// [0x15..0x17] = 0
/// [0x18..0x1B] = 对象索引 (u32)      ; mov dword [rsp+0x68], eax ← *obj
/// [0x1C]       = 0                   ; mov byte  [rsp+0x6C], sil（调用方 r9d = 0）
/// [0x1D..0x1F] = 0
/// 发送 = sub_1404CA2E0([0x144829228], frame, 0x20)
/// </code>
///
/// <para><b>本仓的边界</b>：帧形已 1:1；但「DS 侧收到后怎么封」未取证，且本仓仍保留
/// 进程内拒绝表（登录时比对）作为不依赖上游的兜底。只有当 ini <c>AntihackBanCharacter=1</c>
/// 时才发 —— 缺省 0，故默认部署一帧不发。</para>
/// </summary>
internal static class AntiHackDispositionProtocol
{
    /// <summary>封号帧 head（DEVS 帧 <c>[8]</c>）。</summary>
    public const byte BanHead = 0x0F;

    /// <summary>封号帧 sub（DEVS 帧 <c>[6]</c>）。</summary>
    public const byte BanSub = 0x02;

    /// <summary>帧内名字区长度（原生 <c>0x140319930(..., 0xB)</c> 的缓冲 11B：10 字符 + NUL）。</summary>
    public const int NameLength = 11;

    /// <summary>正文长度（去掉 10B DEVS 头）。</summary>
    public const int BanBodyLength = 22;

    /// <summary>整帧长度（原生 <c>[1..4] = 0x20</c>）。</summary>
    public const int BanFrameLength = GameProtocol.DevsHeaderLength + BanBodyLength;

    private static readonly Encoding Gbk = CreateGbk();

    private static Encoding CreateGbk()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding("GBK");
    }

    /// <summary>
    /// 组 32B 封号帧：<c>38 20 00 00 00 F9 02 00 0F 00</c> + 名字 11B + 3B 零 +
    /// 索引 4B + 1B 零 + 3B 零。
    /// </summary>
    /// <param name="characterName">角色名（GBK 截断到 <see cref="NameLength"/>-1 字节 + NUL）。</param>
    /// <param name="objectIndex">对象索引（= <c>*(DWORD*)obj</c>，本仓 = 会话号）。</param>
    public static byte[] BuildBanFrame(string? characterName, int objectIndex)
    {
        var body = new byte[BanBodyLength];

        byte[] name = Gbk.GetBytes(characterName ?? string.Empty);
        int copy = Math.Min(name.Length, NameLength - 1);   // 末字节留 NUL
        name.AsSpan(0, copy).CopyTo(body);

        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(14, 4), unchecked((uint)objectIndex));
        // body[11..13] 与 body[18..21] 保持 0（原生同样是 0）

        return GameProtocol.BuildDevsFrame(BanHead, BanSub, body);
    }
}