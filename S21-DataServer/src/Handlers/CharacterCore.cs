using System.Data;
using System.Text;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// 账号/角色基础批(head 0x01..0x04C)共用小工具 — 2026-09-05
/// </summary>
internal static class CharacterCore
{
    /// <summary>
    /// 读 NUL 结尾(或定长)字段;GBK 解码与原版 C 字符串语义一致。
    /// 越界按定长缓冲截断：<paramref name="off"/> 已到末尾 ⇒ 空串；
    /// 否则把 <paramref name="len"/> 夹到剩余长度再找 NUL（不再抛 ArgumentException）。
    /// </summary>
    public static string ReadStr(byte[] b, int off, int len)
    {
        GbkInit.Ensure();
        if (off >= b.Length) return string.Empty;
        len = Math.Min(len, b.Length - off);
        int end = Array.IndexOf(b, (byte)0, off, len);
        if (end < 0) end = off + len;
        return Encoding.GetEncoding("GBK").GetString(b, off, end - off);
    }

    /// <summary>
    /// 原版名字槽位图门（<c>0x8500000000</c> ⇒ bit32/34/39，即空格 / 双引号 / 单引号）按
    /// **定宽裸槽**求值：对 <paramref name="slot"/> 全宽逐字节查，<b>不在 NUL 处收口</b>。
    /// 站点：选角 <c>sub_1400210D0:235-255</c> · 建角 <c>sub_140020280</c> · 删角 <c>sub_140020B20</c> ·
    /// 分派器 <c>case 0xA</c> / <c>case 0xB:802-809</c> —— 这五处都是 <c>do/while(i&lt;11)</c>，
    /// 所以 NUL 之后的槽内尾字节照样能否。
    /// ⚠ 攻城写侧那几处（<c>CSiegeWriteHandlersBase</c>）与 BadSyntax 子串表用的是
    ///   <c>strlen</c>/<c>strstr</c> 的 C 串宽度，**不要**改调本方法。
    /// </summary>
    public static bool HasForbiddenNameSlotByte(ReadOnlySpan<byte> slot)
    {
        for (int i = 0; i < slot.Length; i++)
        {
            byte c = slot[i];
            if (c <= 0x27 && ((0x8500000000UL >> c) & 1) != 0) return true;
        }
        return false;
    }

    /// <summary>原版 DAT_1401B6400=0 时的 CheckKeyInvalid 白名单：只允许 ASCII 字母/数字。</summary>
    public static bool IsAsciiAlnumName(string name)
    {
        foreach (char c in name)
        {
            if (!((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')))
                return false;
        }
        return true;
    }

    /// <summary>按列名读字符串,列不存在返回空串(原版列缺失时同样按空处理)。</summary>
    public static string ColStr(IDataRecord r, string col)
    {
        try
        {
            int i = r.GetOrdinal(col);
            return r.IsDBNull(i) ? string.Empty : Convert.ToString(r[i]) ?? string.Empty;
        }
        catch { return string.Empty; }
    }

    /// <summary>按列名读 i64,列缺失/空返回 def(原版 atoi64 缺列 → -1)。</summary>
    public static long ColI64(IDataRecord r, string col, long def)
    {
        try
        {
            int i = r.GetOrdinal(col);
            if (r.IsDBNull(i)) return def;
            string s = Convert.ToString(r[i]) ?? string.Empty;
            return long.TryParse(s, out long v) ? v : def;
        }
        catch { return def; }
    }

    // ===== 0x01/0x4B 物品条目共用(原版 25B/格; async 方法内不能用 Span,一律 byte[]+off) =====

    /// <summary>翅膀核心(WingCore)物品标记: b0==FF && b7 符号位 && (b9&amp;0xF0)==0xF0 && b9!=0。</summary>
    public static bool IsCoreItem(byte[] b, int off) =>
        b[off] == 0xFF && (sbyte)b[off + 7] < 0 && (b[off + 9] & 0xF0) == 0xF0 && b[off + 9] != 0;

    /// <summary>标志值(b0|b9bit0<<13|b9高半×32|b7bit7×2),须 &lt; 0x2A00 才上包。</summary>
    public static int ItemFlagValue(byte[] b, int off) =>
        b[off] | ((b[off + 9] & 1) << 13) | (32 * (b[off + 9] & 0xF0)) | (2 * (b[off + 7] & 0x80));

    /// <summary>32 位物品代码 = b6|b5&lt;&lt;8|(b4|b3&lt;&lt;8)&lt;&lt;16。</summary>
    public static int ItemCode(byte[] b, int off) =>
        b[off + 6] | (b[off + 5] << 8) | ((b[off + 4] | (b[off + 3] << 8)) << 16);

    /// <summary>0x4B 记录: name16 + ownerID(i64) + type(u8) + extra7 + code(i64) = 40B。</summary>
    public static void AppendItemRecord(List<byte[]> list, string name, long owner, byte type, int code)
    {
        var r = new byte[40];
        GbkInit.Ensure();
        byte[] nb = Encoding.GetEncoding("GBK").GetBytes(name);
        Array.Copy(nb, 0, r, 0, Math.Min(16, nb.Length));
        BitConverter.GetBytes(owner).CopyTo(r, 16);
        r[24] = type;
        BitConverter.GetBytes((long)code).CopyTo(r, 32);
        list.Add(r);
    }
}
