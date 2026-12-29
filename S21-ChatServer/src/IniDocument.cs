using System.Text;

namespace MuServer.ChatServer;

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
        foreach (string originalLine in ReadDecodedLines(path))
        {
            string line = originalLine.Trim();
            if (line.Length == 0 || line.StartsWith(';') || line.StartsWith('#'))
            {
                continue;
            }

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                section = line[1..^1].Trim();
                continue;
            }

            int separator = line.IndexOf('=');
            if (separator < 1)
            {
                continue;
            }

            string key = line[..separator].Trim();
            string value = CleanValue(line[(separator + 1)..].Trim());
            result._values[$"{section}:{key}"] = value;
        }

        return result;
    }

    /// <summary>
    /// GetPrivateProfileStringW/A reads the UTF-16 and BOM-marked files the original
    /// distribution ships; the plain reader used to see no key at all in them and then
    /// silently ran on defaults (CHAT2-L-04).
    /// </summary>
    private static IEnumerable<string> ReadDecodedLines(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        Encoding encoding;
        int offset;
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            encoding = Encoding.UTF8;
            offset = 3;
        }
        else if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            encoding = Encoding.Unicode;
            offset = 2;
        }
        else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            encoding = Encoding.BigEndianUnicode;
            offset = 2;
        }
        else
        {
            encoding = Encoding.UTF8;
            offset = 0;
        }

        return encoding.GetString(bytes, offset, bytes.Length - offset)
            .Replace("\r\n", "\n")
            .Replace('\r', '\n')
            .Split('\n');
    }

    /// <summary>
    /// Strips a fully quoted value and an inline semicolon comment. Both are deliberate
    /// tolerances, not native behaviour: GetPrivateProfileString keeps quotes and inline
    /// comments inside the returned string (CHAT2-L-04).
    /// </summary>
    private static string CleanValue(string raw)
    {
        if (raw.Length == 0)
        {
            return raw;
        }

        if (raw[0] == '"')
        {
            int closing = raw.IndexOf('"', 1);
            if (closing > 0)
            {
                return raw[1..closing];
            }
        }

        int comment = raw.IndexOf(';');
        return comment >= 0 ? raw[..comment].TrimEnd() : raw;
    }

    public bool Has(string section, string key) => _values.ContainsKey($"{section}:{key}");

    public int KeyCount => _values.Count;

    public string Get(string section, string key, string fallback) =>
        _values.TryGetValue($"{section}:{key}", out string? value) ? value : fallback;

    public int GetInt32(string section, string key, int fallback)
    {
        // NATIVE-QUIRK(GetPrivateProfileIntA): a present-but-non-numeric value reads
        // as 0 (ControlIPActive = true disables the gate) - a native footgun
        // replicated on purpose; changing it back to a fallback needs a migration
        // note, not a silent edit.
        // GetPrivateProfileIntA semantics (report #29): the value's LEADING decimal
        // prefix is parsed; a present-but-non-numeric value yields 0, never the
        // fallback. "ControlIPActive = true" therefore reads as 0 = disabled on the
        // native side - the old int.TryParse fell back to the built-in default (1 =
        // reject every connection), a deployment footgun.
        if (!Has(section, key))
        {
            return fallback;
        }

        string value = Get(section, key, string.Empty).Trim();
        int index = 0;
        bool negative = false;
        if (index < value.Length && (value[index] == '+' || value[index] == '-'))
        {
            negative = value[index] == '-';
            index++;
        }

        long parsed = 0;
        bool any = false;
        while (index < value.Length && char.IsAsciiDigit(value[index]))
        {
            parsed = Math.Min(parsed * 10 + (value[index] - '0'), int.MaxValue);
            any = true;
            index++;
        }

        if (!any)
        {
            return 0;
        }

        return (int)Math.Clamp(negative ? -parsed : parsed, int.MinValue, int.MaxValue);
    }

    public bool GetBoolean(string section, string key, bool fallback) =>
        GetInt32(section, key, fallback ? 1 : 0) != 0;
}
