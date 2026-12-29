namespace MuServer.GameServer;

/// <summary>
/// 复活支台架 —— 断言 <see cref="GameServerHost.ApplyRespawnFields"/> 的字段序与原版
/// <c>0x1403EF9A0 LABEL_103</c> 逐条一致。
///
/// <para>纯实体级：不建会话、不起网络，只用 <see cref="GameObjectTable.TryCreateNonPlayer"/>
/// 拿一个槽。字段偏移对实体类型无依赖（原版 <c>LABEL_103</c> 的 <c>Type==1</c> 只是**分支选择**，
/// 字段恢复本身通用），故选怪物槽即可覆盖同一套偏移。</para>
///
/// <para>覆盖点：<c>Live=1</c> / <c>ViewState=0</c> / <c>Teleport=0</c> /
/// <c>Life=AddLife+MaxLife</c>（**不是**直接写 MaxLife）/ <c>Mana</c> / <c>BP</c> / <c>Shield</c> 同式 /
/// <c>MiniMapState=0</c> / <c>TX=X</c> / <c>TY=Y</c> / <c>DieRegen=0</c> / <c>State=1</c>。</para>
/// </summary>
internal static class SelfTestRespawn
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition) { throw new InvalidOperationException("respawn: " + message); }
        }

        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs-respawn"));
        var listener = new ClientListener(new GameServerConfig(), log, new HeadCensus());
        {
            GameObject? entity = new GameObjectTable(listener).TryCreateNonPlayer(GameObject.ObjectTypeMonster);
            Check(entity is not null, "non-player slot created");
            GameObject go = entity!;

            // 预置死亡态 + 各项 base/add，故意让 base ≠ add，确保断言抓得住「写错成 Max」这类错。
            GameObjectStorage.TrySetU8(go, GameObjectProperties.Live, 0);
            go.TrySet("State", 4u);
            GameObjectStorage.TrySetU8(go, GameObjectProperties.DieRegen, 1);
            GameObjectStorage.TrySetU8(go, GameObjectProperties.ViewState, 5);
            GameObjectStorage.TrySetU8(go, GameObjectProperties.Teleport, 2);
            go.TrySet("MiniMapState", 9);
            GameObjectStorage.TrySetF32(go, GameObjectProperties.MaxLife, 100f);
            GameObjectStorage.TrySetI32(go, GameObjectProperties.AddLife, 20);
            GameObjectStorage.TrySetF32(go, GameObjectProperties.MaxMana, 50f);
            GameObjectStorage.TrySetI32(go, GameObjectProperties.AddMana, 5);
            GameObjectStorage.TrySetI32(go, GameObjectProperties.MaxBP, 10);
            GameObjectStorage.TrySetI32(go, GameObjectProperties.AddBP, 2);
            GameObjectStorage.TrySetI32(go, GameObjectProperties.MaxShield, 30);
            GameObjectStorage.TrySetI32(go, GameObjectProperties.AddShield, 3);
            GameObjectStorage.TrySetI16(go, GameObjectProperties.X, 77);
            GameObjectStorage.TrySetI16(go, GameObjectProperties.Y, 88);
            GameObjectStorage.TrySetI16(go, GameObjectProperties.TX, 0);
            GameObjectStorage.TrySetI16(go, GameObjectProperties.TY, 0);
            GameObjectStorage.TrySetF32(go, GameObjectProperties.Life, 0f);
            GameObjectStorage.TrySetF32(go, GameObjectProperties.Mana, 0f);
            GameObjectStorage.TrySetI32(go, GameObjectProperties.BP, 0);
            GameObjectStorage.TrySetI32(go, GameObjectProperties.Shield, 0);

            GameServerHost.ApplyRespawnFields(go);

            Check(GameObjectStorage.TryGetU8(go, GameObjectProperties.Live, out byte live) && live == 1,
                "Live 复活为 1");
            Check(GameObjectStorage.TryGetU8(go, GameObjectProperties.DieRegen, out byte dieRegen) && dieRegen == 0,
                "DieRegen 清 0（否则 CanActInGame 死亡门永远关着）");
            Check(GameObjectStorage.TryGetU32(go, GameObjectProperties.State, out uint state) && state == 1,
                "State 回 1（原版 p[135] = 1）");
            Check(GameObjectStorage.TryGetU8(go, GameObjectProperties.ViewState, out byte view) && view == 0,
                "ViewState 清 0");
            Check(GameObjectStorage.TryGetU8(go, GameObjectProperties.Teleport, out byte tp) && tp == 0,
                "Teleport 清 0");
            Check(GameObjectStorage.TryGetI32(go, GameObjectProperties.MiniMapState, out int mini) && mini == 0,
                "MiniMapState 清 0");

            // ★ 关键：满血是 base + add，不是直接写 Max。若实现写成 MaxLife 这里只有 100，抓得住。
            Check(GameObjectStorage.TryGetF32(go, GameObjectProperties.Life, out float life) && Math.Abs(life - 120f) < 0.001f,
                $"Life = AddLife(20) + MaxLife(100) = 120，实得 {life}");
            Check(GameObjectStorage.TryGetF32(go, GameObjectProperties.Mana, out float mana) && Math.Abs(mana - 55f) < 0.001f,
                $"Mana = AddMana(5) + MaxMana(50) = 55，实得 {mana}");
            Check(GameObjectStorage.TryGetI32(go, GameObjectProperties.BP, out int bp) && bp == 12,
                $"BP = MaxBP(10) + AddBP(2) = 12，实得 {bp}");
            Check(GameObjectStorage.TryGetI32(go, GameObjectProperties.Shield, out int shield) && shield == 33,
                $"Shield = MaxShield(30) + AddShield(3) = 33，实得 {shield}");

            Check(GameObjectStorage.TryGetI16(go, GameObjectProperties.TX, out short tx) && tx == 77,
                "TX 同步回 X(77)");
            Check(GameObjectStorage.TryGetI16(go, GameObjectProperties.TY, out short ty) && ty == 88,
                "TY 同步回 Y(88)");
            Check(GameObjectStorage.TryGetI16(go, GameObjectProperties.X, out short x) && x == 77,
                "X 本身不被复活改写");
        }

        return checks;
    }
}
