namespace MuServer.DataServer.Handlers;

/// <summary>
/// 复刻原版 <c>sub_1400621D0</c>：hex 串 → 字节（**全服通用件**）。
///
/// <para>★ IDA 实测 <c>idautils.XrefsTo(0x1400621D0)</c> 有 **60+ 调用者**
/// （<c>Handler_0x01</c> · <c>Handler_0x04</c> · <c>Handler_0x08</c> · <c>Handler_0xF9</c> ·
/// <c>Handler_0x75_00_ArtifactSystem</c> · <c>Handler_0x77_sub_A</c> · <c>ProtocolCore</c> 等），
/// 不是某个族的私有件 —— 所以它放在这里，谁要谁调，不要各写一份。</para>
///
/// <para>原版行为（伪码 <c>ida_pseudo/ds_pseudo/shard_001.json</c> 键 <c>0x1400621d0</c>）：</para>
/// <list type="bullet">
/// <item>先 <c>j_memset(a4, 0, Size)</c> 清零，再逐字符解；</item>
/// <item>nibble 取值 <c>c &lt; 65 ? c - 48 : c - 55</c>（0-9 / A-F / a-f 通吃）；</item>
/// <item>偶位（高位）⇒ <c>buf[n] = 16 * nibble</c>；奇位（低位）⇒ <c>buf[n++] |= nibble</c>；</item>
/// <item>遇 <c>'\0'</c> 停止；<c>n &gt; Size</c> 即止（不写越界）。</item>
/// </list>
///
/// <para>⚠ <b>有意的收紧</b>：原版没有显式白名单，遇非 hex 字符会按 <c>c-55</c> 继续算出垃圾；
/// 本实现停在首个非法字节。差异已登记在
/// <c>DataServer_零条目族取证_2026-10-17.md</c> §三 的未证项里。</para>
/// </summary>
internal static class HexCodec
{
    /// <summary>把 <paramref name="hex"/> 解码进 <paramref name="destination"/>（会先清零）。</summary>
    /// <returns>实际写入的字节数。</returns>
    public static int Decode(string hex, Span<byte> destination)
    {
        destination.Clear();
        int written = 0;
        for (int i = 0; i < hex.Length; i++)
        {
            char c = hex[i];
            if (c == '\0')
            {
                break;
            }
            if (c <= ' ' || c > 'f')
            {
                break;
            }
            int nibble = c < 65 ? c - 48 : c - 55;
            if (nibble < 0 || nibble > 15)
            {
                break;
            }
            if (written >= destination.Length)
            {
                return written;
            }
            if ((i & 1) == 0)
            {
                destination[written] = (byte)(16 * nibble);
            }
            else
            {
                destination[written] |= (byte)nibble;
                written++;
            }
        }
        return written;
    }
}
