namespace MuServer.DataServer;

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
        foreach (string originalLine in File.ReadLines(path))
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
            string value = line[(separator + 1)..].Trim();
            result._values[$"{section}:{key}"] = value;
        }

        return result;
    }

    public string Get(string section, string key, string fallback) =>
        _values.TryGetValue($"{section}:{key}", out string? value) ? value : fallback;

    public int GetInt32(string section, string key, int fallback) =>
        int.TryParse(Get(section, key, fallback.ToString()), out int value) ? value : fallback;

    public bool GetBoolean(string section, string key, bool fallback)
    {
        if (!_values.TryGetValue($"{section}:{key}", out string? raw))
        {
            return fallback;
        }

        string value = raw.Trim();
        if (int.TryParse(value, out int numeric)) return numeric != 0;
        if (bool.TryParse(value, out bool boolean)) return boolean;
        return value.ToLowerInvariant() switch
        {
            "yes" or "on" => true,
            "no" or "off" => false,
            _ => fallback,
        };
    }
}
