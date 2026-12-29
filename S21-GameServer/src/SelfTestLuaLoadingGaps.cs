using System.Text;
using MoonSharp.Interpreter;

namespace MuServer.GameServer;

internal static class SelfTestLuaLoadingGaps
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("Lua loading gaps: " + message);
            checks++;
        }
        string temp = Path.Combine(Path.GetTempPath(), "gs-lua-loading-" + Guid.NewGuid().ToString("N"));
        string data = Path.Combine(temp, "Data");
        string scripts = Path.Combine(data, "CustomScripts");
        Directory.CreateDirectory(Path.Combine(scripts, "Events"));
        Directory.CreateDirectory(Path.Combine(data, "Episodes"));
        Directory.CreateDirectory(Path.Combine(data, "Formula"));
        string path = Path.Combine(data, "paths.dat");
        File.WriteAllText(path, """
            [PathInfo]
            LuaDefine=CustomScripts\\%s
            LuaDefineQuest=\\Episodes\\%s
            LuaScript=CustomScripts\\Events\\Start.lua
            LuaScriptParce=CustomScripts\\%s
            LuaSkill=Formula\\Skill.lua
            LuaCharacter=Formula\\Character.lua
            """);
        File.WriteAllText(Path.Combine(scripts, "Define.lua"), "function __G__GENERATE_TRACEBACK__(msg) return msg .. debug.traceback('',2) end");
        File.WriteAllText(Path.Combine(scripts, "Events", "Start.lua"), "murequire('../Define.lua'); murequire('RootValue'); loaded_main = true");
        File.WriteAllText(Path.Combine(scripts, "RootValue.lua"), "root_value = 17");
        File.WriteAllText(Path.Combine(data, "Episodes", "Quest_Main.lua"), "murequire('Quest_Ep1.lua')");
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        File.WriteAllBytes(Path.Combine(data, "Episodes", "Quest_Ep1.lua"),
            Encoding.GetEncoding(949).GetBytes("quest_text = '퀘스트'"));
        File.WriteAllText(Path.Combine(data, "Formula", "Skill.lua"), "function ConfiguredSkill() return 91 end");
        File.WriteAllText(Path.Combine(data, "Formula", "Character.lua"), "function ConfiguredCharacter() return 92 end");
        using var log = new ServerLog(temp);
        var paths = new GameServerConfig { PathInfoDataPath = path }.ResolveLuaScripts(temp);
        Check(paths.Root == scripts, "LuaDefine changes script root");
        Check(paths.QuestMain == Path.Combine(data, "Episodes", "Quest_Main.lua"), "leading separator retains Data prefix");
        var bridge = new LuaBridgeHost(log);
        using var lua = new LuaInterpreter(paths.Root, bridge, log, paths);
        Check(lua.LoadAll(), "configured entry and parent-relative import load");
        Check(lua.Underlying.Globals.Get("loaded_main").Boolean, "custom main actually executed");
        Check(lua.Underlying.Globals.Get("root_value").Number == 17, "LuaScriptParce resolves bare modules");
        Check(lua.CallGlobal("__G__GENERATE_TRACEBACK__", "failure").String.Contains("failure"), "traceback formatter remains usable");
        Check(lua.Underlying.Globals.Get("debug").Table.Get("getregistry").IsNil(), "debug remains restricted");
        Check(lua.Underlying.Globals.Get("io").IsNil(), "file I/O remains absent");
        lua.LoadScriptFile(paths.QuestMain);
        Check(lua.Errors.Count == 0, "Quest entry resolves nested bare names");
        Check(lua.Underlying.Globals.Get("quest_text").String == "퀘스트", "vendor Korean source is decoded without replacement");
        lua.LoadScriptFile(paths.Skill);
        lua.LoadScriptFile(paths.Character);
        Check(lua.CallGlobal("ConfiguredSkill").Number == 91, "LuaSkill selects configured file");
        Check(lua.CallGlobal("ConfiguredCharacter").Number == 92, "LuaCharacter selects configured file");
        string sibling = scripts + "-outside";
        Directory.CreateDirectory(sibling);
        string escape = Path.Combine(sibling, "Escape.lua");
        File.WriteAllText(escape, "escaped = true");
        lua.LoadModule("../CustomScripts-outside/Escape.lua");
        Check(lua.Errors.Count == 1 && lua.Underlying.Globals.Get("escaped").IsNil(), "prefix-sharing directory cannot escape configured trees");
        using var session = new ClientSession(23001, new System.Net.Sockets.TcpClient())
        { AccountId = "lua-account", CharacterName = "lua-character" };
        var player = new GameObject(session.Id, session);
        Check(player.TryGet("Account", out object? account) && Equals(account, "lua-account"), "account string reads live session identity");
        Check(player.TryGet("Name", out object? name) && Equals(name, "lua-character"), "character name reads live session identity");
        session.CharacterName = "changed";
        Check(player.TryGet("Name", out name) && Equals(name, "changed"), "name is not a stale cached copy");
        Check(!player.TrySet("Name", "forged"), "identity string stays read only");
        var rawBridge = new LuaBridgeHost(log);
        rawBridge.RegisterHandler(LuaHook.PacketRecv, _ => 7);
        Check(rawBridge.Dispatch(LuaHook.PacketRecv, 23001, 0xF3, new LuaPacket()) == 7,
            "PacketRecv result remains raw rather than being converted to a consumption flag");
        int first = 0, second = 0;
        var fanout = new LuaBridgeHost(log);
        fanout.Attach("CommandManager", _ => { first++; return 0; });
        fanout.Attach("CommandManager", _ => { second++; return 1; });
        Check(fanout.Dispatch(LuaHook.CommandManager, 23001, 1, "") == 1 && first == 1 && second == 1,
            "fan-out command handlers run once each until blocked");
        fanout.Attach("ReadScript", _ => { first++; return 0; });
        fanout.Attach("ReadScript", _ => { second++; return 0; });
        fanout.Dispatch(LuaHook.ReadScript);
        Check(first == 2 && second == 2, "void fan-out dispatch reaches all handlers exactly once");
        Console.WriteLine($"LUA LOADING GAP SELF-TEST PASSED: {checks} assertions");
        return checks;
    }
}
