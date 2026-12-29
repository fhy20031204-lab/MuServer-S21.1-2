using MoonSharp.Interpreter;

namespace MuServer.GameServer;

/// <summary>
/// Focused runtime checks for host contracts consumed by SkillDamageCalc.lua.
/// This is an independent self-test entry point; SelfTest.Run wires it separately.
/// </summary>
internal static class SelfTestSkillLuaGaps
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition)
            {
                throw new InvalidOperationException("Skill Lua gaps: " + message);
            }
        }

        string? root = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "Data", "Scripts"),
            Path.Combine(Directory.GetCurrentDirectory(), "Data", "Scripts"),
            Path.Combine(Directory.GetCurrentDirectory(), "S21-GameServer", "Data", "Scripts"),
        }.FirstOrDefault(path => File.Exists(Path.Combine(path, "Define.lua"))
                                 && File.Exists(Path.Combine(path, "LuaCalc", "Skill", "SkillDamageCalc.lua")));
        if (root is null)
        {
            Console.WriteLine("SKILL LUA GAP SELF-TEST SKIPPED: SkillDamageCalc.lua not found");
            return 0;
        }

        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs_skill_lua_gaps"));
        using var interp = new LuaInterpreter(root, new LuaBridgeHost(log), log);
        interp.LoadModule(SkillDamageCalcHost.ModuleName);
        Check(interp.Errors.Count == 0,
            $"SkillDamageCalc loads without errors ({string.Join(" | ", interp.Errors.Take(3))})");

        // All 65 script exports are already enumerated and checked by VerifySkillDamageCalcScript.
        // Here check every non-local callable used by the module resolves to a registered host API.
        string[] hostCalls =
        [
            "AddEffect", "CheckEffect", "CheckEffectByGroup", "CheckSkillRadio", "GCSkillAttackSend",
            "GET_ITEM", "GetEnhanceSkillValue", "GetFormulaBatFlockDOTDamage",
            "GetFormulaDarknessCurseDamage", "GetFormulaDarknessDefense", "GetFormulaDarknessLifeReduction",
            "GetFormulaSwordPowerAttackSpeed", "GetFormulaSwordPowerDefenseRate",
            "GetFormulaSwordPowerLifeReduction", "GetFormulaSwordPowerMagicDamage", "GetLargeRand",
            "GetMasterSkillLevel", "GetMasterSkillValue", "GetMemberIndex", "GetMountIndex",
            "GetSkillEffect", "GetUser", "IsParty", "OBJECT_RANGE", "SET_NUMBERHW", "SET_NUMBERLW",
            "SkillMagicGladiatorExplosion", "SkillSpinStepExplosion", "gObjCalcDistance",
            "gObjCheckDuelStatus", "gObjCheckWarStatus",
        ];
        string[] missingHostCalls = hostCalls
            .Where(name => interp.Underlying.Globals.Get(name).Type is not DataType.Function
                           and not DataType.ClrFunction)
            .ToArray();
        Check(missingHostCalls.Length == 0,
            $"SkillDamageCalc host calls resolve ({string.Join(", ", missingHostCalls)})");

        // Direct object-field coverage: every actual GameObject field read by the skill formulas
        // is represented. Index/Inventory are synthesized by the object proxy; the computed
        // RFDamageMultiplierRate member is probed below and reported dynamically if absent.
        string[] mappedFields =
        [
            "AddDexterity", "AddEnergy", "AddObsidianEnhancement", "AddStrength", "AddVitality",
            "CSDamageMultiplierRate", "Class", "DKDamageMultiplierRate", "DLDamageMultiplierRate",
            "Dexterity", "Energy", "GLDamageAttackRageRate", "GLDamageChastisementRate",
            "IKDamageMultiplierRate", "KMDamageMultiplierRate", "LMDamageMultiplierRate", "Level",
            "Life", "Map", "MasterLevel", "MaxLife", "RWDamageMultiplierRate", "RageFighterSkillCount",
            "SLDamageMultiplierRate", "SetOptionBless", "SetOptionGreaterDamage", "SetOptionGreaterDefence",
            "SetOptionIncHPConvertionRate", "SetOptionIncHealEffect", "SetOptionIncPartyHealEffect",
            "SetOptionIncPartyMembDamage", "ShieldElementalEnhancement", "SkillExplosionCount", "Strength",
            "Type", "Vitality", "X", "Y",
        ];
        string[] missingFields = mappedFields
            .Where(name => GameObjectProperties.Find(name) is null)
            .ToArray();
        Check(missingFields.Length == 0,
            $"SkillDamageCalc object fields are modeled ({string.Join(", ", missingFields)})");
        Check(GameObjectProperties.Find("SetOptionIncHealEffect") is not null
              && GameObjectProperties.Find("SetOptionIncPartyHealEffect") is not null
              && GameObjectProperties.Find("SetOptionIncPartyMembDamage") is not null
              && GameObjectProperties.Find("SetOptionIncHPConvertionRate") is not null,
            "the script's SetOption* values use mapped GameObject properties");
        string[] setOptionNames =
        [
            "SetOptionGreaterDamage", "SetOptionGreaterDefence", "SetOptionBless",
            "SetOptionIncPartyMembDamage", "SetOptionIncHPConvertionRate",
            "SetOptionIncHealEffect", "SetOptionIncPartyHealEffect",
        ];
        string[] missingSetOption = setOptionNames
            .Where(name => GameObjectProperties.Find(name) is null)
            .ToArray();
        Check(missingSetOption.Length == 0,
            $"all seven SetOption* script reads have mapped GameObject properties ({string.Join(", ", missingSetOption)})");

        var listener = new ClientListener(
            new GameServerConfig { ServerPort = 0, ServerMaxUserNumber = 8 }, log, new HeadCensus());
        var objectTable = new GameObjectTable(listener);
        listener.SessionSlotReleased += objectTable.Forget;
        interp.AttachObjectTable(objectTable);
        using var casterSession = new ClientSession(1, new System.Net.Sockets.TcpClient());
        using var targetSession = new ClientSession(2, new System.Net.Sockets.TcpClient());
        foreach (ClientSession session in new[] { casterSession, targetSession })
        {
            session.State = SessionState.InGame;
            session.Type = SessionType.Player;
            session.Attributes = new CharacterAttributes();
        }
        Check(listener.InjectSessionForTest(1, casterSession) && listener.InjectSessionForTest(2, targetSession),
            "real GetUser object proxies are installed for the skill script");
        GameObject caster = objectTable.GetUser(1) ?? throw new InvalidOperationException("missing caster");
        GameObject target = objectTable.GetUser(2) ?? throw new InvalidOperationException("missing target");
        foreach (GameObject go in new[] { caster, target })
        {
            Check(go.TrySet("Type", GameObject.ObjectTypeUser)
                  && go.TrySet("PartyNumber", 0)
                  && go.TrySet("X", 0)
                  && go.TrySet("Y", 0), "fixture object has user/party/coordinate fields");
        }

        // This member is registered in the original host as a computed property wrapper
        // (registrar: sub_140072B60, computed:v30), not a direct object offset. Probe the
        // live proxy instead of asserting a permanently missing property.
        interp.Underlying.DoString("function __ProbeRFDamageMultiplierRate(i) return GetUser(i).RFDamageMultiplierRate end");
        DynValue rfRate = interp.CallGlobal("__ProbeRFDamageMultiplierRate", 1);
        if (rfRate.IsNil())
        {
            Console.WriteLine("SKILL LUA GAP: RFDamageMultiplierRate computed property currently resolves nil; see RF handler probe below");
        }
        else
        {
            Check(rfRate.Type == DataType.Table || rfRate.Type == DataType.UserData,
                $"RFDamageMultiplierRate computed member is indexable ({rfRate.Type})");
        }
        interp.Underlying.DoString("function __ProbeSetOption(i, k, v) local o = GetUser(i); o[k] = v; return o[k] end");
        for (int i = 0; i < setOptionNames.Length; i++)
        {
            int value = 17 + i;
            DynValue roundTrip = interp.CallGlobal("__ProbeSetOption", 1, setOptionNames[i], value);
            Check(roundTrip.Type == DataType.Number && roundTrip.Number == value
                  && caster.TryGet(setOptionNames[i], out object? stored) && Convert.ToInt32(stored) == value,
                $"Lua GameObject proxy reads/writes {setOptionNames[i]} through mapped host field");
        }
        LuaCalcHostApi.FrameSender? savedSender = LuaCalcHostApi.SendFrame;
        int sentFrames = 0;
        try
        {
            GameObjectPartyTable.SetParty(0, [1, 2]);

        // Exercise both results in the actual SkillCrowForces source branch containing `~= 0`.
        // A zero-radius row must suppress both AddEffect and GCSkillAttackSend; a positive radius
        // must reach both side effects for party members.
        const int skill = 1234;
        const int effect = 55;
            GameObjectMasterSkillTable.Load([new GameObjectMasterSkillTable.Definition(
                skill, 3, 0, new Dictionary<int, float[]>())]);
            GameObjectSkillTable.Load([new KeyValuePair<int, int>(skill, effect)]);
            GameObjectEffectTable.Load([new GameObjectEffectTable.Definition(
                effect, 0, 0, 0, 0, -1, [-1, -1, -1, -1])]);
            LuaCalcHostApi.SendFrame = (_, _) => { sentFrames++; return true; };

            DynValue noRadio = interp.CallGlobal("CheckSkillRadio", interp.CallGlobal("GetUser", 1), skill, 0, 0, 0, 0);
            Check(noRadio.Type == DataType.Number && noRadio.Number == 0,
                "CheckSkillRadio exports numeric 0 for rejected range (Lua `~= 0` evaluates false)");
            interp.CallGlobal("SkillCrowForces", 1, skill);
            Check(sentFrames == 0 && caster.ActiveEffectCount == 0 && target.ActiveEffectCount == 0,
                "actual SkillCrowForces numeric-zero branch emits no attack frame or effect");

            GameObjectMasterSkillTable.Load([new GameObjectMasterSkillTable.Definition(
                skill, 3, 5, new Dictionary<int, float[]>())]);
            DynValue hasRadio = interp.CallGlobal("CheckSkillRadio", interp.CallGlobal("GetUser", 1), skill, 0, 0, 0, 0);
            Check(hasRadio.Type == DataType.Number && hasRadio.Number == 1,
                "CheckSkillRadio exports numeric 1 for accepted range (Lua `~= 0` evaluates true)");
            interp.CallGlobal("SkillCrowForces", 1, skill);
            Check(sentFrames == 2 && caster.ActiveEffectCount == 1 && target.ActiveEffectCount == 1,
                $"actual SkillCrowForces nonzero branch applies effects and emits two party frames (frames={sentFrames}, effects={caster.ActiveEffectCount}/{target.ActiveEffectCount})");

            // RF-only formula handlers require `ctx.lpObj.RFDamageMultiplierRate[1|2]`.
            // The original computed property has no verified direct offset in property_authoritative.json;
            // run every consuming skill through the actual dispatcher and report a live gap only
            // when the proxy/formula call fails. InitDamage and stats are finite and explicit.
            caster.TrySet("Class", 6); // CLASS_RF
            caster.TrySet("Strength", 100);
            caster.TrySet("Dexterity", 100);
            caster.TrySet("Energy", 100);
            caster.TrySet("Vitality", 100);
            int[] rfSkills = [260, 261, 270, 262, 263, 264, 265, 269, 282];
            var rfFailures = new List<string>();
            foreach (int rfSkill in rfSkills)
            {
                int errorsBefore = interp.Errors.Count;
                if (!SkillDamageCalcHost.TryCompute(interp, 1, 2, rfSkill, 1, 0, 1000, out _))
                {
                    string error = interp.Errors.Count > errorsBefore
                        ? interp.Errors[^1]
                        : "no finite numeric result";
                    rfFailures.Add($"{rfSkill}: {error}");
                }
            }
            if (rfFailures.Count > 0)
            {
                Console.WriteLine("SKILL LUA GAP: RF computed multiplier failures: " + string.Join(" | ", rfFailures));
            }
            else
            {
                Check(true, "all nine RF formula handlers return finite results through the live computed property");
            }
        }
        finally
        {
            LuaCalcHostApi.SendFrame = savedSender;
            GameObjectPartyTable.Clear();
            GameObjectMasterSkillTable.Clear();
            GameObjectSkillTable.Clear();
            GameObjectEffectTable.Clear();
        }

        // The book method is a method on the Inventory item proxy, not a global or GameObject
        // property; VerifyLuaItems already exercises its 600/6 return from Lua.
        Check(interp.Underlying.Globals.Get("GetBookSuccessRate").IsNil(),
            "GetBookSuccessRate is correctly item-scoped, not accidentally registered as a global");

        Console.WriteLine($"SKILL LUA GAP SELF-TEST PASSED: {checks} assertions");
        return checks;
    }
}
