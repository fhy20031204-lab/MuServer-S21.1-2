using System.Text;

namespace MuServer.GameServer;

/// <summary>
/// 账号个人码判据 —— 一手 <c>sub_1404A9040(userIndex, supplied, 10)</c>（shard_017）。
/// 原生把这一个函数同时给**仓库密码**（<c>sub_1404BA3E0</c> 的 type 1/2）、
/// **角色删除**（<c>sub_14041E180</c>）与**公会 0x53**（<c>sub_140365390</c> 内联三次）用，
/// 故本类不属于任何单一业务族，判据只有一份。
/// <para>原生形态：<c>PersonalCodeCheck == 0 ⇒ 恒放行</c>（缺省即 0，本包 <c>Common.dat:145</c>）；
/// 开启时与账号个人码（会话对象 <c>+153..+166</c> 的 14 字节 NUL 槽）比，
/// 两种宽度由 <c>PersonalCodeChange</c> / 特性表第 65 项择一。</para>
/// </summary>
internal static class PersonalCode
{
    static PersonalCode() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>原生槽宽 = 对象 <c>+153..+166</c>（<c>strncpy_s(dst, 0xE, …)</c> ⇒ 13 字符 + NUL；
    /// 断线清理 <c>sub_1404A8540</c> 同时归零 <c>+153/+161/+165</c> 亦证该跨度）。</summary>
    public const int SlotBytes = 14;

    /// <summary>调用方实参上限（<c>sub_1404A9040(idx, pkt + 6, 10)</c>）。</summary>
    public const int CompareLimit = 10;

    /// <summary><c>PersonalCodeChange == 1</c>（或特性表第 65 项命中）形态的定宽前缀比较字节数。</summary>
    public const int PrefixBytes = 4;

    /// <summary>MSVC <c>j_strncmp</c> 的逐字节语义：比到 <paramref name="count"/> 或第一个差异/共同 NUL 为止。
    /// 越界按 0 读（原生两串都在自己缓冲内以 NUL 收尾，等价）。</summary>
    public static int Strncmp(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right, int count)
    {
        for (int i = 0; i < count; i++)
        {
            byte a = i < left.Length ? left[i] : (byte)0;
            byte b = i < right.Length ? right[i] : (byte)0;
            if (a != b) return a - b;
            if (a == 0) return 0;
        }

        return 0;
    }

    /// <summary>把个人码文本铺成原生 <c>+153..+166</c> 的 14 字节 NUL 槽。
    /// ⚠ 超 13 字节时本仓截断；原生 <c>strncpy_s(dst, 0xE, src, -1)</c> 在该情形是约束错误
    /// （可观测结果未取证 = EVIDENCE GAP）⇒ 不据它伪造行为。</summary>
    public static byte[] Slot(string code)
    {
        var slot = new byte[SlotBytes];
        if (code.Length == 0) return slot;
        byte[] bytes = Encoding.GetEncoding("GBK").GetBytes(code);
        bytes.AsSpan(0, Math.Min(bytes.Length, SlotBytes - 1)).CopyTo(slot);
        return slot;
    }

    /// <summary>
    /// <c>sub_1404A9040</c> 的比较核（不含 <c>PersonalCodeCheck</c> 开关，开关由调用方判）。两种形态逐字照抄：
    /// <list type="bullet">
    /// <item><paramref name="prefixOnly"/>（原生 <c>PersonalCodeChange == 1</c>，或特性表第 65 项命中 —— 后者未建模）
    /// ⇒ <c>strncmp(供, 存, 4) == 0</c>。存串为空 ⇒ 只有供串也以 NUL 开头才过。</item>
    /// <item>否则 ⇒ <c>n = min(10, strlen(存))</c>，<c>strncmp(供, 存, n) == 0</c>。
    /// ★ 长度取自<b>存量</b>侧，故「供比存长」仍算过（原生真有的前缀接受，如实复刻不擅自修严）；
    /// 且<b>存量为空 ⇒ n = 0 ⇒ 恒过</b> —— 原生没有「未设码即拒」的分支。</item>
    /// </list>
    /// </summary>
    public static bool Matches(ReadOnlySpan<byte> stored, ReadOnlySpan<byte> supplied, bool prefixOnly)
    {
        if (prefixOnly)
        {
            return Strncmp(supplied, stored, PrefixBytes) == 0;
        }

        int storedLength = stored.IndexOf((byte)0);
        if (storedLength < 0) storedLength = stored.Length;
        return Strncmp(supplied, stored, Math.Min(CompareLimit, storedLength)) == 0;
    }
}
