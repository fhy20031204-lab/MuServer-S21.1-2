namespace MuServer.GameServer;

/// <summary>Path.dat's six Lua keys. Relative values use the directory containing Path.dat
/// (the native ..\Data prefix); a leading slash in LuaDefineQuest is a prefix separator.</summary>
internal sealed record LuaScriptPaths(
    string Root, string Define, string Main, string QuestMain, string Skill,
    string Character, string ParseTemplate, string QuestTemplate)
{
    internal static LuaScriptPaths FromScriptRoot(string root)
    {
        root = Path.GetFullPath(root);
        return new(root, Path.Combine(root, "Define.lua"),
            Path.Combine(root, "LuaScript", "ScriptMain.lua"),
            Path.Combine(root, "Quest", "Quest_Main.lua"),
            Path.Combine(root, "LuaCalc", "Skill", "SkillDamageCalc.lua"),
            Path.Combine(root, "LuaCalc", "Character", "CharacterCalc.lua"),
            Path.Combine(root, "%s"), Path.Combine(root, "Quest", "%s"));
    }

    internal static LuaScriptPaths Load(string pathInfoFile, string fallbackRoot)
    {
        if (!File.Exists(pathInfoFile)) return FromScriptRoot(fallbackRoot);
        var ini = IniDocument.Load(pathInfoFile);
        string data = Path.GetDirectoryName(Path.GetFullPath(pathInfoFile))!;
        string Resolve(string key, string fallback)
        {
            string value = ini.Get("PathInfo", key, fallback).Replace('\\', '/');
            // Do not let Path.Combine discard the native Data prefix on \Scripts\Quest.
            if (!(value.Length > 1 && value[1] == ':')) value = value.TrimStart('/');
            return Path.GetFullPath(Path.Combine(data, value));
        }
        string define = Expand(Resolve("LuaDefine", "Scripts/%s"), "Define.lua");
        string quest = Resolve("LuaDefineQuest", "Scripts/Quest/%s");
        return new(Path.GetDirectoryName(define)!, define,
            Resolve("LuaScript", "Scripts/LuaScript/ScriptMain.lua"),
            Expand(quest, "Quest_Main.lua"),
            Resolve("LuaSkill", "Scripts/LuaCalc/Skill/SkillDamageCalc.lua"),
            Resolve("LuaCharacter", "Scripts/LuaCalc/Character/CharacterCalc.lua"),
            Resolve("LuaScriptParce", "Scripts/%s"), quest);
    }

    private static string Expand(string template, string name)
        => template.Contains("%s", StringComparison.Ordinal)
            ? template.Replace("%s", name, StringComparison.Ordinal)
            : Path.Combine(template, name);

    internal string ResolveModule(string module, string? caller)
    {
        string relative = module.Replace('\\', '/');
        bool filename = relative.EndsWith(".lua", StringComparison.OrdinalIgnoreCase);
        if (!filename && !relative.Contains('/')) relative = relative.Replace('.', '/');
        if (!filename) relative += ".lua";
        if (relative.StartsWith("../", StringComparison.Ordinal) || relative.StartsWith("./", StringComparison.Ordinal))
            return Path.GetFullPath(Path.Combine(caller is null ? Root : Path.GetDirectoryName(caller)!, relative));
        if (caller is not null && IsUnder(caller, Path.GetDirectoryName(QuestMain)!)
            && !relative.Contains('/')) return Path.GetFullPath(Expand(QuestTemplate, relative));
        return Path.GetFullPath(Expand(ParseTemplate, relative));
    }

    // Explicitly configured trees may live outside Root. Script-supplied paths must
    // remain in one of those trees, including a directory separator in the check.
    internal bool Allows(string file) => AllowedRoots().Any(root => IsUnder(file, root));
    private IEnumerable<string> AllowedRoots()
    {
        yield return Root;
        foreach (string file in new[] { Main, QuestMain, Skill, Character, Expand(ParseTemplate, "_.lua") })
            yield return Path.GetDirectoryName(file)!;
    }
    private static bool IsUnder(string file, string root)
        => file.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);
}
