namespace MuServer.JoinServer;

/// <summary>
/// Tolerant <c>JoinServer.ini</c> reader: <c>[Section]</c> headers,
/// <c>key = value</c> pairs, <c>;</c>/<c>#</c> comment lines, CRLF or LF.
/// The format is the deployment one, not the native binary's, so this stays a
/// plain parser with a silent fallback: a missing, empty or unreadable file
/// produces the caller's defaults instead of stopping the process.
/// </summary>
internal sealed class IniDocument
{
    private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Reason the file could not be read (<c>null</c> when the file was read or
    /// simply absent). The lines parsed before the failure are kept, so a
    /// partially readable configuration still contributes its values; the host
    /// is expected to log this string as a warning rather than exit.
    /// <para>
    /// Deliberately a warning, not a fatal: the native loader has no path that
    /// aborts the process on a bad ini, and the rewrite's <c>Program</c> writes
    /// <c>runtime/status.json</c> only from inside its own try block -- an
    /// exception escaping here would leave no trace on disk at all.
    /// </para>
    /// </summary>
    public string? LoadError { get; private set; }

    public static IniDocument Load(string path)
    {
        var result = new IniDocument();
        if (!File.Exists(path))
        {
            return result;
        }

        string section = string.Empty;

        // Read eagerly line by line inside try: File.ReadLines is a lazy
        // iterator, so the open/first MoveNext used to throw past Program.Main.
        try
        {
            using var reader = new StreamReader(path);
            string? originalLine;
            while ((originalLine = reader.ReadLine()) is not null)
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
        }
        catch (IOException exception)
        {
            result.LoadError = $"配置文件读取失败(IOException): {path} -- {exception.Message}";
        }
        catch (UnauthorizedAccessException exception)
        {
            result.LoadError = $"配置文件读取失败(UnauthorizedAccessException): {path} -- {exception.Message}";
        }

        return result;
    }

    public string Get(string section, string key, string fallback) =>
        _values.TryGetValue($"{section}:{key}", out string? value) ? value : fallback;

    public int GetInt32(string section, string key, int fallback) =>
        int.TryParse(Get(section, key, fallback.ToString()), out int value) ? value : fallback;

    public bool GetBoolean(string section, string key, bool fallback) =>
        GetInt32(section, key, fallback ? 1 : 0) != 0;

    /// <summary>
    /// Numeric read with the NATIVE degradation semantics (measured live
    /// 2026-11-05, runB `build/js_native_inivalid/` + `_js_live_sample.py`):
    /// the unpacked JoinServer's ini reader behaves like C <c>atoi</c> —
    /// leading whitespace skipped, optional sign, digits consumed up to the
    /// first non-digit (<c>"3.7"</c> → <c>3</c>), no digits at all →
    /// <c>0</c> (<c>"abc"</c> → 0), values beyond 32 bits wrap to the low
    /// 32 bits (<c>"99999999999"</c> → 1215752191), negatives kept as-is
    /// (<c>"-9"</c> stays −9; byte-width fields truncate to the low byte,
    /// <c>"-7"</c> → 0xF9). <c>int.TryParse</c> refuses all four shapes, so
    /// every native-mirrored key must go through here or a malformed config
    /// silently changes limiter/credential behaviour differently from the
    /// native. Only a MISSING key yields <paramref name="fallback"/>.
    /// </summary>
    public int GetInt32Native(string section, string key, int fallback) =>
        _values.TryGetValue($"{section}:{key}", out string? value)
            ? NativeAtoi(value)
            : fallback;

    public static int NativeAtoi(string value)
    {
        int index = 0;
        while (index < value.Length && char.IsWhiteSpace(value[index]))
        {
            index++;
        }

        bool negative = false;
        if (index < value.Length && (value[index] is '+' or '-'))
        {
            negative = value[index] == '-';
            index++;
        }

        bool anyDigit = false;
        ulong magnitude = 0;
        while (index < value.Length && char.IsAsciiDigit(value[index]))
        {
            anyDigit = true;
            magnitude = ((magnitude * 10) + (ulong)(value[index] - '0')) & 0xFFFF_FFFF;
            index++;
        }

        if (!anyDigit)
        {
            return 0;
        }

        return negative ? unchecked((int)(-(long)magnitude)) : unchecked((int)magnitude);
    }
}
