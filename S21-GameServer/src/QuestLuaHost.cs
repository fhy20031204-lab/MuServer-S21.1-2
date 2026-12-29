using MoonSharp.Interpreter;

namespace MuServer.GameServer;

/// <summary>QuestExpLuaBind 脚本面及其宿主适配器。未接到线协议/库存提交的操作只记录拒绝诊断，不假报成功。</summary>
internal static class QuestLuaHost
{
    internal static void Register(Script script, QuestLuaState state, Func<int, GameObject?> getUser)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(getUser);
        script.Globals.Set("QuestExpLuaBind", DynValue.NewCallback((ctx, args) =>
        {
            if (args.Count != 0) throw new ScriptRuntimeException("QuestExpLuaBind expects no arguments");
            var table = new Table(script);
            foreach (string name in QuestLuaState.ApiMembers)
            {
                table.Set(name, DynValue.NewCallback((callContext, callArgs) =>
                {
                    int offset = callArgs.IsMethodCall ? 1 : 0;
                    DynValue[] values = Enumerable.Range(offset, callArgs.Count - offset).Select(i => callArgs[i]).ToArray();
                    try { return Invoke(script, state, getUser, name, values); }
                    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or OverflowException)
                    {
                        state.Report(name, ex.Message);
                        throw new ScriptRuntimeException($"QuestExpLuaBind.{name}: {ex.Message}");
                    }
                }));
            }
            table.Set("NpcShadowPhantomBuff", DynValue.NewCallback((_, _) =>
                Unsupported(state, "NpcShadowPhantomBuff", "NPC buff application is not connected")));
            // One script calls this sample helper from SetQuestInfo; it is deliberately
            // outside the 53-member contract and always fails with an explicit reason.
            table.Set("temp", DynValue.NewCallback((_, _) => throw UnsupportedException(state, "temp", "sample helper is not part of QuestExpLuaBind's 53-member contract")));
            return DynValue.NewTable(table);
        }));
    }

    private static DynValue Invoke(Script script, QuestLuaState state, Func<int, GameObject?> getUser, string name, DynValue[] a)
    {
        int I(int n) => n < a.Length ? checked((int)(a[n].CastToNumber() ?? throw new ArgumentException($"argument {n + 1} must be numeric"))) : throw new ArgumentException($"missing argument {n + 1}");
        void Need(int count) { if (a.Length < count) throw new ArgumentException($"expected at least {count} arguments, received {a.Length}"); }
        switch (name)
        {
            case "SetQuestSwitch": Need(3); state.SetSwitch(I(0), I(1), I(2), RequiredUser(state, getUser, name, I(2))); return DynValue.Nil;
            case "GetQuestSwitch": Need(2); return DynValue.NewNumber(state.GetSwitch(I(0), I(1), RequiredUser(state, getUser, name, I(1)))!.Value);
            case "SetQuestProgress": state.DefineProgress(I(0), I(1), I(2)); return DynValue.Nil;
            case "SendQuestProgress": return Unsupported(state, name, "Quest progress packet encoder/transport is not connected");
            case "SetQuestMonsterKill": Need(5); state.DefineMonsterKill(I(0), I(1), I(2), I(3), I(4), a.Skip(5).Select(x => x.ToObject()).ToArray()); return DynValue.Nil;
            case "SetQuestGetItem": Need(8); state.DefineItemCondition(I(0), I(1), I(2), a.Skip(3).Select(x => x.ToObject()).ToArray()); return DynValue.Nil;
            case "SetQuestRewardItem": Need(8); state.DefineReward(I(0), I(1), "item", a.Skip(2).Select(x => x.ToObject()).ToArray()); return DynValue.Nil;
            case "SetQuestRewardExp": case "SetQuestRewardZen": case "SetQuestRewardRandom": case "SetQuestRewardContribute":
                state.DefineReward(I(0), I(1), name, a.Skip(2).Select(x => x.ToObject()).ToArray()); return DynValue.Nil;
            case "GetUserLv": return UserInt(RequiredUser(state, getUser, name, I(0)), "Level");
            case "GetCharClass": return UserInt(RequiredUser(state, getUser, name, I(0)), "Class");
            case "GetGensInfluence": return UserInt(RequiredUser(state, getUser, name, I(0)), "GensFamily");
            case "GetNpcIndex":
            {
                int playerIndex = I(0);
                return DynValue.NewNumber(state.GetCurrentNpcOrThrow(playerIndex, getUser(playerIndex)));
            }
            case "IsMasterLevel": return DynValue.NewNumber(UserInt(RequiredUser(state, getUser, name, I(0)), "MasterLevel").Number > 0 ? 1 : 0);
            case "AddItemAndEtcQuestList": state.AddItemEventQuest(I(0), I(1)); return DynValue.Nil;
            case "AddQuestExpNpcTalk": state.AddNpcQuest(I(0), I(1)); return DynValue.Nil;
            case "SetQuestProg": state.SetProgressFlag(I(0), I(1), I(2), RequiredUser(state, getUser, name, I(1))); return DynValue.Nil;
            case "SubQuestZen": return Unsupported(state, name, "atomic money debit/persistence is not connected");
            case "GetInvenItemFind": return DynValue.NewNumber(CountInventoryMatches(RequiredUser(state, getUser, name, I(6)), I(0), I(1), I(2), I(3), I(4), I(5)));
            case "GetQuestTimeLimitState": return Unsupported(state, name, "deadline persistence/clock source is not connected");
            case "SetQuestTimeLimit": state.DefineOpaque(name, a.Select(x => x.ToObject()).ToArray()); return DynValue.Nil;
            case "SetQuestNPCTalk": case "SetQuestEventMapClear": case "SetQuestEventMapKillPoint": case "SetQuestEventMapDevilPoint":
            case "SetQuestDropItem": case "SetQuestGetZen": case "SetQuestItemInfo": case "SetQuestLevelUp": case "SetQuestNPCTeleportPosInfo":
            case "SetQuestPVP_Point": case "SetQuestBuff": case "SetQuestSkillLearn": case "SetQuestUseItemList":
            case "SetTutorial":
                state.DefineOpaque(name, a.Select(x => x.ToObject()).ToArray()); return DynValue.Nil;
            case "ChkProgQuest": return DynValue.NewNumber(state.HasActiveSwitch(I(0), I(1), RequiredUser(state, getUser, name, I(1))) ? 1 : 0);
            case "IsQuestComplete": return DynValue.NewBoolean(state.IsEpisodeComplete(I(0), I(1), RequiredUser(state, getUser, name, I(1))));
            case "GetCheatChangeDay": case "GetCurrentQuestIndexID_NpcTalk": case "GetServerType":
            case "IsGlobalQuest": case "IsFreeServer": case "IsUsingExtendedWarehouse": case "Make_QuestIndexIDToEP":
                return Unsupported(state, name, "required server/NPC/session field is not available in this bridge");
            case "DeleteInvenItem":
                return Unsupported(state, name, "inventory identity, option-bit filtering and mutation are not fully established");
            case "SendQuestComplete": case "SendQuestConfirmBtn": case "SendQuestItemAndEventList": case "SendQuestItemUseList":
            case "SendQuestReward": case "SendQuestSwitchList": case "NpcShadowPhantomBuff":
                return Unsupported(state, name, "Quest client packet encoder/transport is not connected");
            case "temp":
                return Unsupported(state, name, "script contract does not establish an executable host effect");
            default: state.Report(name, "declared API member has no evidenced behavior in this bridge"); return DynValue.Nil;
        }
    }

    private static GameObject RequiredUser(QuestLuaState state, Func<int, GameObject?> getUser, string member, int index)
        => getUser(index) ?? throw UnsupportedException(state, member, $"no live GameObject exists for index {index}");

    private static DynValue UserInt(GameObject user, string property)
    {
        if (user.TryGet(property, out object? value) && value is not null) return DynValue.NewNumber(Convert.ToDouble(value));
        throw new ScriptRuntimeException($"QuestExpLuaBind cannot read modeled GameObject property {property} for index {user.Index}");
    }

    private static int CountInventoryMatches(GameObject user, int itemType, int itemIndex, int level, int skill, int option, int excellent)
    {
        if (itemType < 0 || itemIndex < 0 || itemLevelOutOfRange(level) || skill is < 0 or > 1 || option < 0 || excellent < 0)
            throw new ArgumentException("invalid inventory query constraints");
        ItemSlot[]? inventory = user.Session?.Inventory;
        if (inventory is null) throw new InvalidOperationException($"inventory is not loaded for GameObject {user.Index}");
        int wantedCode = checked((itemType << 9) + itemIndex);
        int count = 0;
        foreach (ItemSlot slot in inventory)
        {
            if (slot.IsEmpty || slot.ItemIndex != wantedCode || slot.Level != level) continue;
            // 312B slot fields mirror the encoded 15B record: +200 carries the skill bit,
            // +202 reconstructs the three-bit item option from a3[1]/a3[7], +203 carries six option bits.
            if ((slot.Flag200 & 1) != skill || slot.Flag202 != option) continue;
            if ((slot.Flag203 & excellent) != excellent) continue;
            count++;
        }
        return count;
        static bool itemLevelOutOfRange(int value) => value is < 0 or > 15;
    }

    private static ScriptRuntimeException UnsupportedException(QuestLuaState state, string member, string reason)
    { state.ReportOnce($"unsupported:{member}:{reason}", member, "unsupported call rejected: " + reason); return new ScriptRuntimeException($"QuestExpLuaBind.{member} is unsupported: {reason}"); }

    private static DynValue Unsupported(QuestLuaState state, string member, string reason)
    {
        throw UnsupportedException(state, member, reason);
    }
}
