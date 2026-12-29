using System.Globalization;
using System.Text;

namespace MuServer.ConnectServer;

/// <summary>
/// One GameServer entry parsed from the native MUDevs ServerList.dat.
/// The native loader (<c>sub_140016000</c>) reads exactly six tokens per row:
/// code (number), <b>column 2 (number)</b>, name (string), address (string),
/// port (number), "SHOW"/"HIDE" (string). The .dat header calls column 2
/// "PasiveServer": the loader only reads it with <c>GetNumber</c> (never
/// branches), stores it as the record's u8 type@53, and the F4 06 list builder
/// carries it verbatim into entry byte 4 (A-5 swap probe, 2026-10-31) - the
/// client's server-type display byte.
/// Duplicate codes are ignored after the first row (std::map insert), matching
/// <c>FirstOrDefault</c> lookups here.
/// </summary>
internal sealed class ServerListEntry
{
    public int ServerCode { get; init; }

    /// <summary>Payload of column 2 (the header's "PasiveServer" slot), stored
    /// by the native as the record's u8 type@53 and answered verbatim in F4 06
    /// entry byte 4 (A-5): 0 PVP / 1 Non-PVP / 2 Gold-PVP / 3 Gold-Non-PVP
    /// (S18/S20 .dat header comment family, IGCN btPlayType same slot).</summary>
    public int PasiveServer { get; init; }

    /// <summary>Display name shown to the client (e.g. "一个人的世界").</summary>
    public string ServerName { get; init; } = string.Empty;

    /// <summary>IP the client should connect to after choosing this server.</summary>
    public string ServerAddress { get; init; } = string.Empty;

    public int ServerPort { get; init; }

    /// <summary>"SHOW" => offered to client; "HIDE" => internal/GM only.</summary>
    public string ServerType { get; init; } = "SHOW";

    /// <summary>Native SHOW check is j_strcmp == 0 (槽位取证 §2.6): case-sensitive,
    /// so a lowercase "show" stays hidden exactly like the original.</summary>
    public bool Visible => ServerType.Equals("SHOW", StringComparison.Ordinal);

    /// <summary>Current load percentage (0-100). Static 0 in the rewrite for now.</summary>
    public byte LoadPercentage { get; set; }
}

/// <summary>
/// Parses the MUDevs ServerList.dat format as a MemScript token stream.
/// The native loader <c>sub_140016000</c> never works line-by-line: its lexer
/// (<c>sub_14000EE90</c>, first-hand pseudo) hands out tokens sequentially and
/// each record consumes exactly six, so records may span lines freely.
///
/// <para><b>Token classes (D-02, 审计 32 号)</b> - the native lexer has three
/// real classes plus an "unknown" result, and the class boundary is visible in
/// the record layout:</para>
/// <list type="number">
/// <item><b>number</b>: starts on <c>* - . 0-9</c> (the exact bitmask in the
/// pseudo-code) and continues over <c>- . * digit</c>. Any other character
/// TERMINATES the token and is pushed back - so an unquoted column such as
/// <c>110#1</c> lexes as <c>110</c> + an empty ("unknown") token, and every
/// following column shifts by one. The old whitespace-splitter kept
/// <c>110#1</c> as a single token and therefore never reproduced that;</item>
/// <item><b>quoted string</b>: <c>"..."</c>, quotes stripped, newlines allowed;</item>
/// <item><b>alpha</b>: starts on <c>isalpha</c>, continues over <c>. _ alnum</c>
/// (<c>SHOW</c>, <c>HIDE</c>, <c>192.168.0.100</c> unquoted);</item>
/// <item><b>unknown</b>: anything else is consumed as a single character and
/// yields an EMPTY token (the native returns 3 with a zeroed token buffer),
/// which is what shifts the six-column alignment on malformed rows.</item>
/// </list>
///
/// <para>Deliberate hardening: bytes &gt;= 0x80 (GBK/UTF-8 CJK) are treated as
/// alpha here. The native's C-locale <c>isalpha</c> rejects them, so an UNQUOTED
/// Chinese name splits into empty tokens there; the shipped .dat quotes every
/// string, so this only rescues deployments the native would already mangle.</para>
/// </summary>
internal static class ServerListParser
{
    public static IReadOnlyList<ServerListEntry> Parse(string path)
    {
        var entries = new List<ServerListEntry>();
        if (!File.Exists(path))
        {
            return entries;
        }

        List<string> tokens = Tokenize(ReadAllTextNative(path));
        int index = 0;
        // D-04: the native keeps the records in a std::map keyed by server code,
        // so a duplicated code occupies ONE node - the rewrite used to append it
        // twice and therefore listed the server twice in F4 06.
        var seenCodes = new HashSet<int>();
        while (index < tokens.Count)
        {
            string codeToken = tokens[index++];
            // Native terminator is strcmp against "end" (string-pooled tail of
            // the strftime format, 槽位取证 §2.7): case-sensitive on purpose.
            // Quoted "end" compares equal too - the lexer strips the quotes.
            if (codeToken.Equals("end", StringComparison.Ordinal))
            {
                break;
            }

            // The native consumes exactly six tokens per record unconditionally;
            // the code column is (int)atof(token) (sub_14000F250). A record whose
            // code cannot be read would get the lexer's stale float in the native
            // (unreproducible) - here we drop the record but still consume the
            // remaining five tokens so following records stay aligned.
            if (!TryParseNativeNumber(codeToken, out int code))
            {
                index = Math.Min(index + 5, tokens.Count);
                continue;
            }

            string pasiveToken = NextToken(tokens, ref index);
            string name = NextToken(tokens, ref index);
            string address = NextToken(tokens, ref index);
            string portToken = NextToken(tokens, ref index);
            string type = NextToken(tokens, ref index);

            if (!seenCodes.Add(code))
            {
                continue;
            }

            entries.Add(new ServerListEntry
            {
                ServerCode = code,
                PasiveServer = TryParseNativeNumber(pasiveToken, out int pasive) ? pasive : 0,
                ServerName = name,
                // The native loader stores the address with
                // strcpy_s(dst, 0x10, token) - 15 bytes + NUL - and F4 03 copies
                // that 16-byte field verbatim.
                ServerAddress = TruncateToBytes(address, 15),
                ServerPort = TryParseNativeNumber(portToken, out int port) ? port : 0,
                ServerType = type,
            });
        }

        return entries;
    }

    /// <summary>Byte-wise truncation that never splits a UTF-8 sequence.</summary>
    internal static string TruncateToBytes(string value, int maximumBytes)
    {
        if (Encoding.UTF8.GetByteCount(value) <= maximumBytes)
        {
            return value;
        }

        int bytes = 0;
        int chars = 0;
        foreach (Rune rune in value.EnumerateRunes())
        {
            int length = rune.Utf8SequenceLength;
            if (bytes + length > maximumBytes)
            {
                break;
            }

            bytes += length;
            chars += rune.Utf16SequenceLength;
        }

        return value[..chars];
    }

    private static string NextToken(List<string> tokens, ref int index)
    {
        if (index < tokens.Count)
        {
            return tokens[index++];
        }

        // Truncated record at EOF: the native reads empty/stale fields; an
        // empty token parses as 0 below, which is the closest stable behaviour.
        return string.Empty;
    }

    /// <summary>
    /// MemScript lexer (<c>sub_14000EE90</c>): whitespace and <c>//</c> line
    /// comments are separators, newlines are skipped, and the three token
    /// classes above are consumed greedily with the terminating character
    /// pushed back for the next token.
    /// </summary>
    private static List<string> Tokenize(string text)
    {
        var tokens = new List<string>();
        int index = 0;
        while (index < text.Length)
        {
            char current = text[index];
            if (char.IsWhiteSpace(current))
            {
                index++;
                continue;
            }

            if (current == '/' && index + 1 < text.Length && text[index + 1] == '/')
            {
                while (index < text.Length && text[index] != '\n')
                {
                    index++;
                }

                continue;
            }

            if (IsNumberStart(current))
            {
                int start = index;
                while (index < text.Length && IsNumberBody(text[index]))
                {
                    index++;
                }

                tokens.Add(text[start..index]);
                continue;
            }

            if (current == '"')
            {
                int start = ++index;
                while (index < text.Length && text[index] != '"')
                {
                    index++;
                }

                tokens.Add(text[start..index]);
                if (index < text.Length)
                {
                    index++; // closing quote
                }

                continue;
            }

            if (IsAlphaStart(current))
            {
                int start = index;
                while (index < text.Length && IsAlphaBody(text[index]))
                {
                    index++;
                }

                tokens.Add(text[start..index]);
                continue;
            }

            // unknown: one character, empty token (native returns 3 with a
            // zeroed token buffer) - this is what shifts column alignment.
            index++;
            tokens.Add(string.Empty);
        }

        return tokens;
    }

    /// <summary>The exact number-start mask of the pseudo-code:
    /// <c>'*' '-' '.' '0'..'9'</c>.</summary>
    private static bool IsNumberStart(char value) =>
        value is '*' or '-' or '.' || char.IsAsciiDigit(value);

    private static bool IsNumberBody(char value) =>
        value is '-' or '.' or '*' || char.IsAsciiDigit(value);

    private static bool IsAlphaStart(char value) =>
        char.IsAsciiLetter(value) || value >= '\u0080';

    private static bool IsAlphaBody(char value) =>
        char.IsAsciiLetterOrDigit(value) || value is '.' or '_' || value >= '\u0080';

    /// <summary>
    /// The native number columns are <c>(int)atof(token)</c>: take the longest
    /// valid float prefix (sign, digits, optional fraction, optional exponent)
    /// and truncate toward zero - "1.5" becomes 1, "-3" stays -3. Returns false
    /// when the token has no numeric prefix at all (e.g. "SHOW").
    ///
    /// <para>The single <c>"*"</c> token is special-cased in the native to a
    /// private float constant (<c>DAT_14001d5f4</c>, value not recovered); here
    /// it reads as 0, which is what the visible columns use anyway.</para>
    /// </summary>
    private static bool TryParseNativeNumber(string token, out int value)
    {
        value = 0;
        int end = 0;
        if (end < token.Length && (token[end] == '+' || token[end] == '-'))
        {
            end++;
        }

        int digits = 0;
        while (end < token.Length && char.IsAsciiDigit(token[end]))
        {
            end++;
            digits++;
        }

        if (end < token.Length && token[end] == '.')
        {
            end++;
            while (end < token.Length && char.IsAsciiDigit(token[end]))
            {
                end++;
                digits++;
            }
        }

        if (digits == 0)
        {
            return false;
        }

        if (end < token.Length && (token[end] == 'e' || token[end] == 'E'))
        {
            int exponent = end + 1;
            if (exponent < token.Length && (token[exponent] == '+' || token[exponent] == '-'))
            {
                exponent++;
            }

            int exponentStart = exponent;
            while (exponent < token.Length && char.IsAsciiDigit(token[exponent]))
            {
                exponent++;
            }

            if (exponent > exponentStart)
            {
                end = exponent;
            }
        }

        if (!double.TryParse(token[..end], NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
        {
            return false;
        }

        value = (int)number; // C double->int cast: truncation toward zero
        return true;
    }

    /// <summary>
    /// Reads ServerList.dat with the encoding the native MUDevs tooling writes.
    /// The original file is GBK/ANSI (code page 936) without a BOM (roadmap §11.2),
    /// but the repository copy and any UTF-8 rewrite (e.g. the bundled hotfix) are
    /// UTF-8. Strategy: honor a BOM when present; otherwise decode as strict UTF-8
    /// and fall back to CP936 only when the bytes are not valid UTF-8. ASCII-only
    /// rows decode identically under both encodings, so functional fields never
    /// depend on this choice.
    /// </summary>
    internal static string ReadAllTextNative(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetString(bytes, 3, bytes.Length - 3);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        }

        try
        {
            // Strict UTF-8: throws DecoderFallbackException on GBK byte sequences.
            return new UTF8Encoding(
                encoderShouldEmitUTF8Identifier: false,
                throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(936).GetString(bytes);
        }
    }
}
