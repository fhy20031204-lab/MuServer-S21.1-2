using System.IO;

namespace MuServer.ConnectServer;

/// <summary>
/// Minimal INI reader matching what the native MUDevs ConnectServer observes
/// through the Win32 profile API (<c>GetPrivateProfileIntA</c> /
/// <c>GetPrivateProfileStringA</c>), i.e. through the ANSI = system GBK code
/// page. Keys are looked up as "Section:Key" with case-insensitive matching.
///
/// <para><b>Semantics are the Windows measurements, not Wine's</b> (审计 32 号
/// INI-01 / 28 号 §3.3, P/Invoke on this machine - the two disagree):</para>
/// <list type="number">
/// <item>duplicate key ⇒ the <b>first</b> value wins (an appended override block
/// does nothing);</item>
/// <item>a repeated section header makes the SECOND block invisible (the parser
/// stops at the next header), so its keys never register;</item>
/// <item>a value wrapped in double quotes is returned without them
/// (<c>Quoted = "44405"</c> ⇒ 44405);</item>
/// <item>a trailing <c>; comment</c> after a value is PART of the value
/// (<c>"1234 ; tail"</c>); only a value starting with <c>;</c> is a comment. The
/// old reader stripped <c>;</c> from every value, which silently changed the
/// C1 A8 body fields;</item>
/// <item><c>#</c> is NOT a comment character (the profile API only knows
/// <c>;</c>);</item>
/// <item>numbers: decimal, or hexadecimal for a lowercase <c>0x</c> prefix;
/// <b>no octal</b> (<c>0010</c> = 10, <c>0X1F</c> = 0); conversion stops at the
/// first invalid character (<c>55zz</c> ⇒ 55).</item>
/// </list>
/// All of it only matters for pathological inis - the shipped ini uses none of
/// these shapes - but each one used to silently change a port, a limit or the
/// announcement body with no log line at all.
/// </summary>
internal sealed class IniDocument
{
    private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

    public static IniDocument Load(string path)
    {
        var result = new IniDocument();
        if (!File.Exists(path))
        {
            return result;
        }

        string section = string.Empty;
        HashSet<string> seenSections = new(StringComparer.OrdinalIgnoreCase);
        using var reader = new StringReader(ServerListParser.ReadAllTextNative(path));
        while (reader.ReadLine() is string originalLine)
        {
            string line = originalLine.Trim();
            if (line.Length == 0 || line.StartsWith(';'))
            {
                continue;
            }

            int sectionEnd = line.StartsWith('[') ? line.IndexOf(']') : -1;
            if (sectionEnd > 0)
            {
                section = line[1..sectionEnd].Trim();
                // Windows: the parser stops a section at the next header, so a
                // second occurrence of the same name is unreachable.
                if (!seenSections.Add(section))
                {
                    section = "\0duplicate:" + section;
                }

                continue;
            }

            int separator = line.IndexOf('=');
            if (separator < 1)
            {
                continue;
            }

            string key = line[..separator].Trim();
            string value = line[(separator + 1)..].Trim();
            // Windows strips ONE pair of surrounding double quotes; everything
            // else (including a trailing "; note") stays in the value.
            if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
            {
                value = value[1..^1];
            }

            // First occurrence wins.
            result._values.TryAdd($"{section}:{key}", value);
        }

        return result;
    }

    public string Get(string section, string key, string fallback) =>
        _values.TryGetValue($"{section}:{key}", out string? value) ? value : fallback;

    public int GetInt32(string section, string key, int fallback) =>
        TryParseNativeInteger(Get(section, key, string.Empty), out int value) ? value : fallback;

    /// <summary>
    /// 数值语义对齐 Windows <c>GetPrivateProfileIntA</c>（P/Invoke 实测，
    /// 28 号 §3.3 / INI-01；Wine 的 base-0 口径与真机不一致，勿再引用）：
    /// 十进制为默认，仅<b>小写</b> <c>0x</c> 前缀按十六进制（大写 <c>0X</c> 得到
    /// 0），<b>没有八进制</b>（<c>0010</c> → 10），在首个非法字符处截断
    /// （<c>55zz</c> → 55），无可解析数字时回退默认值。
    /// </summary>
    internal static bool TryParseNativeInteger(string value, out int result)
    {
        result = 0;
        int index = 0;
        while (index < value.Length && (value[index] == ' ' || value[index] == '\t'))
        {
            index++;
        }

        bool negative = false;
        if (index < value.Length && (value[index] == '+' || value[index] == '-'))
        {
            negative = value[index] == '-';
            index++;
        }

        int numberBase = 10;
        if (index + 2 < value.Length
            && value[index] == '0'
            && value[index + 1] == 'x'
            && Uri.IsHexDigit(value[index + 2]))
        {
            // Lowercase 0x only: Windows returns 0 for "0X1F".
            numberBase = 16;
            index += 2;
        }

        uint accumulator = 0;
        int digits = 0;
        while (index < value.Length)
        {
            int digit = value[index] switch
            {
                >= '0' and <= '9' => value[index] - '0',
                >= 'a' and <= 'f' => value[index] - 'a' + 10,
                >= 'A' and <= 'F' => value[index] - 'A' + 10,
                _ => int.MaxValue,
            };
            if (digit >= numberBase)
            {
                break;
            }

            accumulator = unchecked(accumulator * (uint)numberBase + (uint)digit);
            index++;
            digits++;
        }

        if (digits == 0)
        {
            return false;
        }

        result = negative ? unchecked((int)(0u - accumulator)) : unchecked((int)accumulator);
        return true;
    }

    public bool GetBoolean(string section, string key, bool fallback) =>
        GetInt32(section, key, fallback ? 1 : 0) != 0;

    /// <summary>
    /// 原生两个日志开关是严格 <c>== 1</c> 判真：<c>dword_14062B990</c>
    /// （AntiDDosLogs，0x140001ac2 处 <c>cmp …, 1</c>）与
    /// <c>dword_14062B998</c>（DisconnectLog，0x140010a0b 处同款）——ini 写 2
    /// 时原生判「关」；而 <c>UseControlIP</c>（dword_14062BA7C）用真值（<c>!x</c>）。
    /// 两种语义并存（16 号报告 §六.1.7 / A-13），故日志键必须走本口径：
    /// 键缺席/不可解析回退默认值，否则按原生数值取 <c>== 1</c>。
    /// </summary>
    public bool GetStrictBoolean(string section, string key, bool fallback) =>
        TryParseNativeInteger(Get(section, key, string.Empty), out int value) ? value == 1 : fallback;
}
