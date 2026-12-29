using MoonSharp.Interpreter;

namespace MuServer.GameServer;

/// <summary>Focused Quest bridge smoke verification, intentionally separate from shared SelfTest.cs.</summary>
internal static class SelfTestQuestLua
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("Quest Lua self-test: " + message);
            checks++;
        }
        Check(QuestLuaState.ApiMembers.Length == 53, "QuestExpLuaBind member contract has 53 entries");
        var state = new QuestLuaState();
        var user = new GameObject(23000, null);
        var script = new Script(CoreModules.Preset_Complete);
        QuestLuaHost.Register(script, state, index => index == 23000 ? user : null);
        script.DoString(@"
            local q = QuestExpLuaBind()
            assert(q:SetQuestSwitch(1, 5, 23000) == nil)
            assert(q:GetQuestSwitch(1, 23000) == 5)
            assert(q:SetQuestProg(1, 23000, 1) == nil)
            assert(q:ChkProgQuest(1, 23000) == 1)
            q:SetQuestMonsterKill(1, 1, 5, 100, 2)
            q:SetQuestRewardExp(1, 5, 1000)
            assert(q:IsQuestComplete(1, 23000) == false)
        ");
        Check(state.GetSwitch(1, 23000, user) == 5, "Lua Set/GetQuestSwitch round-trip");
        Check(state.HasActiveSwitch(1, 23000, user), "SetQuestProg and ChkProgQuest use the per-player progress flag");
        state.RecordMonsterKill(23000, user, 100);
        Check(!state.IsEpisodeComplete(1, 23000, user), "kill counter remains incomplete below target");
        state.RecordMonsterKill(23000, user, 100);
        Check(state.IsEpisodeComplete(1, 23000, user), "kill counter reaches configured target");
        int commits = 0;
        if (!state.TryCommitReward(23000, user, 1, 5, rewards => { commits++; return rewards.Count == 1; })
            || state.TryCommitReward(23000, user, 1, 5, _ => { commits++; return true; }) || commits != 1)
            throw new InvalidOperationException("Quest reward commit was not atomic/idempotent");

        string root = Path.Combine(AppContext.BaseDirectory, "Data", "Scripts");
        if (!File.Exists(Path.Combine(root, "Quest", "Quest_Main.lua")))
            root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Data", "Scripts"));
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "quest-lua-selftest-" + Guid.NewGuid().ToString("N")));
        var bridge = new LuaBridgeHost(log);
        var paths = LuaScriptPaths.FromScriptRoot(root);
        using var lua = new LuaInterpreter(root, bridge, log, paths);
        lua.LoadScriptFile(paths.QuestMain);
        Check(lua.Errors.Count == 0, "Quest_Main and its required episode/NPC modules load without Lua errors");
        foreach (string global in new[] { "CGReqQuestSwitch", "CGReqQuestProgress", "CGReqQuestComplete", "ChkProgQuest", "Make_QuestIndexIDToEP" })
            Check(lua.Underlying.Globals.Get(global).Type == DataType.Function, $"Quest_Main defines {global}");
        lua.LoadScriptFile(Path.Combine(root, "Quest", "Quest_Info.lua"));
        Check(lua.Errors.Count == 0, "Quest_Info and same-directory reward imports load without Lua errors");
        Check(lua.Underlying.Globals.Get("SetQuestInfo").Type == DataType.Function, "Quest_Info defines SetQuestInfo");
        Console.WriteLine($"QUEST LUA SELF-TEST PASSED: {checks} assertions");
        return checks;
    }
}
