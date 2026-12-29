using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace MuServer.GameServer;

internal static class ChatProtocol
{
    internal const int FrameLength = 137;
    internal const int TextOffset = 13;
    internal const int MaxTextBytes = 123;
    internal static bool CanSendAt(uint now, uint last, int waitMilliseconds)
        => waitMilliseconds <= 0 || unchecked(now - last) >= (uint)waitMilliseconds;
    internal sealed record Message(string Sender, byte[] Text)
    {
        internal byte Prefix => Text[0];
        internal string CommandText => Encoding.ASCII.GetString(Text);
    }

    /// <summary>0x14041AED0: sender[10] @3, text @13, forced NUL @136.</summary>
    internal static bool TryRead(ReadOnlySpan<byte> frame, out Message? message)
    {
        message = null;
        if (frame.Length is < 14 or > FrameLength || frame[0] != 0xC1
            || frame[1] != frame.Length || frame[2] != 0) { return false; }
        var text = frame.Slice(TextOffset, Math.Min(MaxTextBytes, frame.Length - TextOffset));
        int nul = text.IndexOf((byte)0);
        if (nul >= 0) { text = text[..nul]; }
        if (text.IsEmpty || text.ToArray().All(b => b == 32)) { return false; }
        message = new(GameProtocol.ReadFixedString(frame.Slice(3, 10)), text.ToArray());
        return true;
    }

    internal static byte[] Build(string sender, ReadOnlySpan<byte> text)
    {
        var frame = new byte[FrameLength];
        frame[0] = 0xC1; frame[1] = FrameLength; frame[2] = 0;
        GameProtocol.WriteFixedString(frame.AsSpan(3, 10), sender);
        text[..Math.Min(MaxTextBytes, text.Length)].CopyTo(frame.AsSpan(TextOffset));
        return frame;
    }

    internal static bool HasBlocked(GameObject recipient, string sender)
    {
        ReadOnlySpan<byte> names = recipient.Shadow(GmCommandHandlers.BlockedChatListOffset);
        for (int i = 0; i < GmCommandHandlers.BlockedChatListCapacity; i++)
        {
            var entry = names.Slice(i * GmCommandHandlers.BlockedChatEntrySize, GmCommandHandlers.BlockedChatEntrySize);
            if (entry[11] != 0 && GameProtocol.ReadFixedString(entry[..11]) == sender) { return true; }
        }
        return false;
    }
}

/// <summary>Native command words are localized data (0x140319390), not the inferred labels in the code registry.</summary>
internal sealed class ChatRuntime
{
    internal int GlobalPostType { get; private set; } = 1;
    internal Dictionary<string, GmCommandProtocol.GmCommandSpec> Commands { get; } = new(StringComparer.Ordinal);
    internal Dictionary<int, string> Messages { get; } = new();
    internal List<GmCommandProtocol.GmAccountEntry> GameMasters { get; } = [];
    internal Dictionary<string, GmCommandContext.GmCommandSettings> Settings { get; } = new(StringComparer.Ordinal);

    internal static ChatRuntime Load(string language, string masters, string commandConfig,
        int masterSkillTreeMaxLevel = 0, int masterSkillTreePoint = 0)
    {
        var runtime = new ChatRuntime();
        string languageText = File.ReadAllText(language);
        // The vendor Message section contains unescaped '<' in Text attributes. Extract
        // the independent, well-formed Command section without changing any message bytes.
        var sections = Regex.Matches(languageText, "<Command>.*?</Command>", RegexOptions.Singleline);
        if (sections.Count != 1) { throw new InvalidDataException("Missing/ambiguous language Command section"); }
        foreach (var row in XElement.Parse(sections[0].Value).Elements("Msg"))
        {
            int tag = (int?)row.Attribute("ID") ?? -1;
            string word = ((string?)row.Attribute("Text") ?? string.Empty).ToLowerInvariant();
            if (word.StartsWith('/') && GmCommandProtocol.FindByTag(tag) is { } spec)
            { runtime.Commands.TryAdd(word, spec); }
        }
        // Only these two words are hard-coded by the original command-map constructor.
        runtime.Commands["/test"] = GmCommandProtocol.FindByTag(75)!;
        runtime.Commands["test_"] = GmCommandProtocol.FindByTag(76)!;
        foreach (string original in File.ReadLines(masters))
        {
            string line = original.Split("//", 2)[0].Trim();
            if (line.Length == 0) { continue; }
            // 一手：MemScript 收尾逐字节 Ordinal（`aEnd_87` = "end" + NUL）⇒ `END` 是一条数据（见 MiningTable 同注）。
            if (line.Equals("end", StringComparison.Ordinal)) { break; }
            string[] tokens = Regex.Matches(line, "\"[^\"]*\"|\\S+").Select(m => m.Value.Trim('"')).ToArray();
            if (tokens.Length != 3 || tokens[0].Length is 0 or > 10 || tokens[1].Length is 0 or > 10
                || !byte.TryParse(tokens[2], out byte level))
            { throw new InvalidDataException("Invalid GameMaster.txt row"); }
            runtime.GameMasters.Add(new(tokens[0], tokens[1], level));
        }
        IniDocument ini = IniDocument.Load(commandConfig);
        runtime.GlobalPostType = ini.GetInt32("GameServerInfo", "CommandGMGlobalPostType", 1);
        foreach (var spec in GmCommandProtocol.Commands)
        {
            string key = spec.ConfigKey;
            runtime.Settings[spec.Word] = new()
            {
                Switch = ini.GetBoolean("GameServerInfo", key + "Switch", false),
                GameMasterLevel = ini.GetInt32("GameServerInfo",
                    spec.Tag == GmCommandProtocol.Tag.GmGlobalPost ? "CommandGMGlobalPostGMMinLevel" : key + "GameMasterLevel", 0),
                FormEnabled = Enumerable.Range(0, 4).Select(i => ini.GetInt32("GameServerInfo", key + "Enable_AL" + i, 0)).ToArray(),
                FormCost = Enumerable.Range(0, 4).Select(i => ini.GetInt32("GameServerInfo", key + "Money_AL" + i, 0)).ToArray(),
            };
        }
        // /setmasterlvl uses three native GameServerInfo globals: the cap base
        // (dword_1444D4980 ← Common.dat MasterSkillTreeMaxLevel), the cap bonus
        // (dword_1444D498C ← no recovered source; command config supplies it), and
        // points per level (dword_1444D497C ← Common.dat MasterSkillTreePoint).
        // Factory Switch=false is the E1 GM lock; the values are wired so the command
        // is correct the moment an operator unlocks it.
        if (GmCommandProtocol.FindByTag(GmCommandProtocol.Tag.SetMasterLevel) is { } master)
        {
            runtime.Settings[master.Word] = new()
            {
                Switch = false,
                MasterLevelCap = masterSkillTreeMaxLevel,
                MasterPointPerLevel = masterSkillTreePoint,
            };
        }
        // Native sub_1403BBE00 looks messages up by ID in this table; the vendor file has
        // unescaped '<' inside Text attributes, so a per-row regex is used instead of XElement.
        Match messageSection = Regex.Match(languageText, "<Message>.*?</Message>", RegexOptions.Singleline);
        if (messageSection.Success)
        {
            foreach (Match row in Regex.Matches(messageSection.Value, "<Msg\\s+ID=\"(\\d+)\"[^>]*?Text=\"([^\"]*)\""))
            {
                if (int.TryParse(row.Groups[1].Value, out int id))
                {
                    runtime.Messages[id] = System.Net.WebUtility.HtmlDecode(row.Groups[2].Value);
                }
            }
        }
        return runtime;
    }
}
