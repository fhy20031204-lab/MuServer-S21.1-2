using System.Net.Sockets;

namespace MuServer.GameServer;

/// <summary>
/// ★ <b>F-4 自检：四个 Lua 钩子的「生产接线」正面验证</b>。
///
/// <para>覆盖两层，缺一不可：</para>
/// <list type="number">
/// <item><b>桥契约</b>：直接 <c>new LuaBridgeHost(log)</c>，对
/// <see cref="LuaHook.CharacterEntry"/> / <see cref="LuaHook.CharacterClose"/> /
/// <see cref="LuaHook.TimerThread"/> / <see cref="LuaHook.CommandManager"/> 各做
/// 注册 → 派发 → 实参个数/取值 → 返回值归一（<c>OnCommandManager</c> 的 1 = 拦截）。</item>
/// <item><b>生产入口</b>：<c>new GameServerHost</c>（只构造，不监听、不连上游），直接驱动
/// <see cref="GameServerHost.DispatchCharacterEntryHook"/> /
/// <see cref="GameServerHost.DispatchCharacterCloseHook"/> /
/// <see cref="GameServerHost.DispatchTimerThreadHook"/> /
/// <see cref="GameServerHost.TryDispatchLuaCommandHook"/>，
/// 断言 handler 真被调、实参正确、计数递增；并断言 Close 对非 InGame 会话不触发。</item>
/// </list>
///
/// <para><b>为什么可以 new host</b>：<see cref="GameServerHost"/> 的构造函数只做
/// <c>ValidateMapRoutes</c> + 建 <see cref="AntiHackManager"/>，不碰网络；监听器在
/// <c>RunAsync</c> 里才创建。本自检因此不依赖真实端口，也不产生 accept 循环。</para>
///
/// <para>挂载点：<c>SelfTest.cs</c> 的 <c>Run()</c> 顶部
/// <c>MergeExternalAssertions(SelfTestLuaHookWiring.Run());</c>。</para>
/// </summary>
internal static class SelfTestLuaHookWiring
{
    /// <summary>跑 F-4 接线自检，返回断言条数（失败即抛）。</summary>
    public static int Run()
    {
        int checks = 0;

        checks += VerifyBridgeRegistrationAndNormalization();
        checks += VerifyProductionDispatchPoints();

        return checks;
    }

    // ================================================================
    //  一、LuaBridgeHost 契约（不依赖 GameServerHost）
    // ================================================================

    private static int VerifyBridgeRegistrationAndNormalization()
    {
        int checks = 0;

        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs_lua_hook_wiring_bridge"));
        var bridge = new LuaBridgeHost(log);

        // 元数据：四个钩子的实参个数必须与一手伪码一致（Entry/Close = 1，Timer = 0，Command = 3）。
        checks += Assert(LuaHookTable.Get(LuaHook.CharacterEntry).Arity == 1,
            "CharacterEntry 元数据 arity = 1");
        checks += Assert(LuaHookTable.Get(LuaHook.CharacterClose).Arity == 1,
            "CharacterClose 元数据 arity = 1");
        checks += Assert(LuaHookTable.Get(LuaHook.TimerThread).Arity == 0,
            "TimerThread 元数据 arity = 0");
        checks += Assert(LuaHookTable.Get(LuaHook.CommandManager).Arity == 3,
            "CommandManager 元数据 arity = 3");

        // ── CharacterEntry：注册 → 派发 → 实参 ──
        int entryCalls = 0;
        object?[] entryArgs = [];
        bridge.RegisterHandler(LuaHook.CharacterEntry, args =>
        {
            entryCalls++;
            entryArgs = args.ToArray();
            return 0;
        });
        checks += Assert(bridge.HasHandler(LuaHook.CharacterEntry),
            "CharacterEntry 注册后 HasHandler = true");
        checks += Assert(bridge.Dispatch(LuaHook.CharacterEntry, 23001) == 0,
            "CharacterEntry 无返回值档归一为 0（放行）");
        checks += Assert(entryCalls == 1, "CharacterEntry handler 被调用 1 次");
        checks += Assert(entryArgs.Length == 1 && entryArgs[0] is int entryIndex && entryIndex == 23001,
            "CharacterEntry 实参 = (index)");

        // ── CharacterClose：注册 → 派发 → 实参 ──
        int closeCalls = 0;
        object?[] closeArgs = [];
        bridge.RegisterHandler(LuaHook.CharacterClose, args =>
        {
            closeCalls++;
            closeArgs = args.ToArray();
            return 0;
        });
        checks += Assert(bridge.HasHandler(LuaHook.CharacterClose),
            "CharacterClose 注册后 HasHandler = true");
        checks += Assert(bridge.Dispatch(LuaHook.CharacterClose, 23002) == 0,
            "CharacterClose 无返回值档归一为 0（放行）");
        checks += Assert(closeCalls == 1, "CharacterClose handler 被调用 1 次");
        checks += Assert(closeArgs.Length == 1 && closeArgs[0] is int closeIndex && closeIndex == 23002,
            "CharacterClose 实参 = (index)");

        // ── TimerThread：注册 → 派发 → 0 实参 ──
        int timerCalls = 0;
        int timerArity = -1;
        bridge.RegisterHandler(LuaHook.TimerThread, args =>
        {
            timerCalls++;
            timerArity = args.Length;
            return 0;
        });
        checks += Assert(bridge.HasHandler(LuaHook.TimerThread),
            "TimerThread 注册后 HasHandler = true");
        checks += Assert(bridge.Dispatch(LuaHook.TimerThread) == 0,
            "TimerThread 无返回值档归一为 0（放行）");
        checks += Assert(timerCalls == 1, "TimerThread handler 被调用 1 次");
        checks += Assert(timerArity == 0, "TimerThread 实参个数 = 0");

        // ── CommandManager：注册 → 派发 → 3 实参 → 归一（非 0 = 拦截）──
        int commandCalls = 0;
        int commandRaw = 0;
        object?[] commandArgs = [];
        bridge.RegisterHandler(LuaHook.CommandManager, args =>
        {
            commandCalls++;
            commandArgs = args.ToArray();
            return commandRaw;
        });
        checks += Assert(bridge.HasHandler(LuaHook.CommandManager),
            "CommandManager 注册后 HasHandler = true");
        checks += Assert(bridge.Dispatch(LuaHook.CommandManager, 23003, 21, "HERO 500") == 0,
            "CommandManager 返回 0 ⇒ 引擎判据 0（放行）");
        checks += Assert(commandCalls == 1, "CommandManager handler 被调用 1 次");
        checks += Assert(commandArgs.Length == 3
            && commandArgs[0] is int commandIndex && commandIndex == 23003
            && commandArgs[1] is int commandCode && commandCode == 21
            && commandArgs[2] is string commandText && commandText == "HERO 500",
            "CommandManager 实参 = (index, code, arg)");

        commandRaw = 1;
        checks += Assert(bridge.Dispatch(LuaHook.CommandManager, 23003, 21, "HERO 500") == 1,
            "★ CommandManager 返回 1 ⇒ 归一为 1（拦截）");
        checks += Assert(commandCalls == 2, "CommandManager 第二次派发也被调用");

        // ── attach fan-out 的归一（脚本侧 ScriptCore.lua:70-75 的路径）──
        var fanout = new LuaBridgeHost(log);
        checks += Assert(fanout.Attach("CommandManager", _ => 0), "CommandManager attach 第 1 个 handler");
        checks += Assert(fanout.Attach("CommandManager", _ => 1), "CommandManager attach 第 2 个 handler");
        checks += Assert(fanout.Dispatch(LuaHook.CommandManager, 1, 2, "x") == 1,
            "★ CommandManager 任一 fan-out handler 返回非 0 ⇒ 归一为 1（拦截）");

        // ── 后注册覆盖（复刻 Lua 同名全局函数 last-loaded-wins）──
        fanout.RegisterHandler(LuaHook.CommandManager, _ => 0);
        checks += Assert(fanout.Dispatch(LuaHook.CommandManager, 1, 2, "x") == 0,
            "CommandManager RegisterHandler 覆盖 attach fan-out");

        return checks;
    }

    // ================================================================
    //  二、四个生产入口（GameServerHost 实例，不监听）
    // ================================================================

    private static int VerifyProductionDispatchPoints()
    {
        int checks = 0;

        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs_lua_hook_wiring_prod"));
        var host = new GameServerHost(new GameServerConfig(), new GameOptions(), log);

        using var session = new ClientSession(25001, new TcpClient())
        {
            AccountId = "gm01",
            CharacterName = "GMONE",
            State = SessionState.InGame,
            Type = SessionType.Player,
        };
        session.Attributes = new CharacterAttributes { FormIndex = 0 };

        using var notInGame = new ClientSession(25002, new TcpClient())
        {
            AccountId = "user",
            CharacterName = "NOTINGAME",
            State = SessionState.LoggedIn,
            Type = SessionType.Player,
        };

        // ── ① CharacterEntry ──
        int entryCalls = 0;
        object?[] entryArgs = [];
        host.Lua.RegisterHandler(LuaHook.CharacterEntry, args =>
        {
            entryCalls++;
            entryArgs = args.ToArray();
            return 0;
        });
        int entryBefore = host.LuaHookDispatchCount(LuaHook.CharacterEntry);
        checks += Assert(host.DispatchCharacterEntryHook(notInGame) == 0,
            "非 InGame 会话的 CharacterEntry 入口返回 0");
        checks += Assert(entryCalls == 0,
            "★ 非 InGame 会话不触发 CharacterEntry handler（found=0 的等价保险）");
        checks += Assert(host.LuaHookDispatchCount(LuaHook.CharacterEntry) == entryBefore,
            "★ 非 InGame 会话不增加 CharacterEntry 派发计数");

        checks += Assert(host.DispatchCharacterEntryHook(session) == 0,
            "生产 CharacterEntry 入口返回 0");
        checks += Assert(entryCalls == 1, "生产 CharacterEntry handler 被调用 1 次");
        checks += Assert(entryArgs.Length == 1 && entryArgs[0] is int entryId && entryId == session.Id,
            "生产 CharacterEntry 实参 = session.Id");
        checks += Assert(host.LuaHookDispatchCount(LuaHook.CharacterEntry) == entryBefore + 1,
            "生产 CharacterEntry 派发计数 +1");

        // ── ② CharacterClose：InGame 触发 / 非 InGame 不触发 ──
        int closeCalls = 0;
        object?[] closeArgs = [];
        host.Lua.RegisterHandler(LuaHook.CharacterClose, args =>
        {
            closeCalls++;
            closeArgs = args.ToArray();
            return 0;
        });

        int closeBefore = host.LuaHookDispatchCount(LuaHook.CharacterClose);
        checks += Assert(host.DispatchCharacterCloseHook(notInGame) == 0,
            "非 InGame 会话的 CharacterClose 入口返回 0");
        checks += Assert(closeCalls == 0, "★ 非 InGame 会话不触发 CharacterClose handler");
        checks += Assert(host.LuaHookDispatchCount(LuaHook.CharacterClose) == closeBefore,
            "★ 非 InGame 会话不增加 CharacterClose 派发计数");

        checks += Assert(host.DispatchCharacterCloseHook(session) == 0,
            "InGame 会话的 CharacterClose 入口返回 0");
        checks += Assert(closeCalls == 1, "InGame 会话触发 CharacterClose handler 1 次");
        checks += Assert(closeArgs.Length == 1 && closeArgs[0] is int closeId && closeId == session.Id,
            "生产 CharacterClose 实参 = session.Id");
        checks += Assert(host.LuaHookDispatchCount(LuaHook.CharacterClose) == closeBefore + 1,
            "生产 CharacterClose 派发计数 +1");

        // ── ③ TimerThread ──
        int timerCalls = 0;
        int timerArity = -1;
        host.Lua.RegisterHandler(LuaHook.TimerThread, args =>
        {
            timerCalls++;
            timerArity = args.Length;
            return 0;
        });
        int timerBefore = host.LuaHookDispatchCount(LuaHook.TimerThread);
        checks += Assert(host.DispatchTimerThreadHook() == 0,
            "生产 TimerThread 入口返回 0");
        checks += Assert(timerCalls == 1 && timerArity == 0,
            "生产 TimerThread handler 被调用 1 次且 0 实参");
        checks += Assert(host.LuaHookDispatchCount(LuaHook.TimerThread) == timerBefore + 1,
            "生产 TimerThread 派发计数 +1");

        // ── ④ CommandManager：返回 1 ⇒ blocked = true ──
        GmCommandProtocol.GmCommandSpec spec = GmCommandProtocol.FindByWord("/setmoney")
            ?? throw new InvalidOperationException("[SelfTestLuaHookWiring] 找不到 /setmoney 登记项");
        int commandCalls = 0;
        int commandRaw = 1;
        object?[] commandArgs = [];
        host.Lua.RegisterHandler(LuaHook.CommandManager, args =>
        {
            commandCalls++;
            commandArgs = args.ToArray();
            return commandRaw;
        });
        int commandBefore = host.LuaHookDispatchCount(LuaHook.CommandManager);

        checks += Assert(host.TryDispatchLuaCommandHook(session, spec, "HERO 500"),
            "★ 生产 CommandManager 钩子返回 1 ⇒ blocked = true");
        checks += Assert(commandCalls == 1, "生产 CommandManager handler 被调用 1 次");
        checks += Assert(commandArgs.Length == 3
            && commandArgs[0] is int issuerId && issuerId == session.Id
            && commandArgs[1] is int specTag && specTag == spec.Tag
            && commandArgs[2] is string rawArgs && rawArgs == "HERO 500",
            "生产 CommandManager 实参 = (session.Id, spec.Tag, args)");

        commandRaw = 0;
        checks += Assert(!host.TryDispatchLuaCommandHook(session, spec, "HERO 500"),
            "★ 生产 CommandManager 钩子返回 0 ⇒ blocked = false（原命令继续）");
        checks += Assert(commandCalls == 2, "生产 CommandManager 第二次派发也被调用");
        checks += Assert(host.LuaHookDispatchCount(LuaHook.CommandManager) == commandBefore + 2,
            "生产 CommandManager 派发计数 +2");

        host.DisposeAsync().AsTask().GetAwaiter().GetResult();
        return checks;
    }

    // ================================================================
    //  工具
    // ================================================================

    private static int Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("[SelfTestLuaHookWiring] 断言失败：" + message);
        }

        return 1;
    }
}
