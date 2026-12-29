namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    /// <summary>
    /// 用户复活 tick —— 原版 <c>sub_1403EF580</c>（163 行，死亡态 tick）+ <c>0x1403EF9A0</c>
    /// 的玩家分支（<c>LABEL_103</c>）两段之合并实现。
    ///
    /// <para><b>原版两段（不同拍）</b>：</para>
    /// <list type="number">
    /// <item><c>sub_1403EF580</c>：<c>+24==3</c>（InGame）∧ <c>DieRegen(+562)==1</c> ∧
    ///   <c>TickCount - RegenTime(+568) &gt; MaxRegenTime(+572) + 1000</c>
    ///   ⇒ <c>DieRegen=2</c>、<c>State(+540)=8</c>、并调属性重算 <c>sub_1404018B0</c>。</item>
    /// <item><c>0x1403EF9A0</c> 的 <c>LABEL_103</c>：<c>Type(+256)==1</c>（玩家）∧ <c>DieRegen==2</c>
    ///   ⇒ <c>Live(+130)=1</c>、<c>ViewState(+545)=0</c>、<c>Teleport(+560)=0</c>、
    ///   <c>Life = AddLife + MaxLife</c>、<c>Mana = AddMana + MaxMana</c>、
    ///   <c>BP = MaxBP + AddBP</c>、<c>Shield = MaxShield + AddShield</c>、
    ///   <c>MiniMapState(+2116)=0</c>、<c>TX=X / TY=Y</c>、<c>DieRegen=0</c>、<c>State=1</c>。</item>
    /// </list>
    ///
    /// <para>★ 本实现**保留 1→2 的中间态**（置 2 后 <c>continue</c>，下一拍才复活），
    /// 与原生「先置 2、下一拍再生函数执行」同节奏；1 s 粒度下玩家侧不可感，
    /// 但将来接客户端「原地复活 / 回城复活」分支时那个中间态是有语义的。</para>
    ///
    /// <para>⚠ **未复刻**：原版复活末尾调 <c>sub_1404AA840</c>（23 行，玩家 Type∈{1,6} 走
    /// <c>1404B81D0/8CF0/9180/93C0</c> 四连、怪物走两连）＝视口成员关系重建。
    /// 我方玩家死亡本就不移出视口（见 §〇·一③ 对 A-N1④ 的订正），复活后周围玩家仍持其条目，
    /// 由 <c>TickViewports</c> 的自然拍续上，故本轮不另造四连；登记为已知差异。</para>
    /// </summary>
    /// <param name="nowMs">GetTickCount 语义的毫秒（uint，天然处理回绕 —— 原版同为 uint 差）。</param>
    internal void TickUserRespawn(uint nowMs)
    {
        ClientListener? listener = _clientListener;
        GameObjectTable? table = _objectTable;
        if (listener is null || table is null) { return; }

        foreach (int id in listener.SessionIds)
        {
            if (!listener.TryGetSession(id, out ClientSession? session) || session is null) { continue; }
            if (session.State != SessionState.InGame) { continue; }
            GameObject? entity = table.GetUser(id);
            if (entity is null || !ReferenceEquals(entity.Session, session)) { continue; }

            // 影子是权威（原版 obj+562 唯一存储）；会话侧那份是给 CanActInGame / 0x22 门用的镜像。
            byte dieRegen = GameObjectStorage.TryGetU8(entity, GameObjectProperties.DieRegen, out byte raw)
                ? raw
                : session.DieRegen;
            if (dieRegen == 0) { continue; }

            if (dieRegen == 1)
            {
                uint regenTime = GameObjectStorage.TryGetU32(entity, GameObjectProperties.RegenTime, out uint rt) ? rt : 0u;
                uint maxRegen = GameObjectStorage.TryGetU32(entity, GameObjectProperties.MaxRegenTime, out uint mr) ? mr : 0u;
                if (nowMs - regenTime <= maxRegen + 1000u) { continue; }
                GameObjectStorage.TrySetU8(entity, GameObjectProperties.DieRegen, 2);
                entity.TrySet("State", 8u);
                session.DieRegen = 2;
                _log.Info($"[Respawn] session {id}: dead ≥ {maxRegen + 1000} ms ⇒ DieRegen 1→2, State=8");
                continue;   // 原生：置 2 与执行复活分属两拍
            }

            RespawnUser(session, entity, id);
        }
    }

    /// <summary>执行复活 —— 原版 <c>0x1403EF9A0 LABEL_103</c> 的字段序，逐条对齐。</summary>
    private void RespawnUser(ClientSession session, GameObject entity, int id)
    {
        ApplyRespawnFields(entity);
        session.DieRegen = 0;
        int killType = GameObjectProperties.Find("KillerType") is { } killerType
            && GameObjectStorage.TryGetU8(entity, killerType.Offset, out byte type)
                ? type
                : 0;
        _ = DispatchLuaHook(LuaHook.UserRespawn, id, killType);
        int map = GetGoInt(entity, "Map");
        short x = GameObjectStorage.TryGetI16(entity, GameObjectProperties.X, out short px) ? px : (short)0;
        short y = GameObjectStorage.TryGetI16(entity, GameObjectProperties.Y, out short py) ? py : (short)0;
        _log.Info($"[Respawn] session {id}: alive again (map={map}, {x},{y})");
    }

    /// <summary>
    /// 复活字段序的**纯实体部分** —— 抽出来是为了让台架能直接断言（不依赖会话/网络）。
    /// 字段与偏移逐条对应原版 <c>0x1403EF9A0 LABEL_103</c>：
    /// <c>Live=1</c> / <c>ViewState=0</c> / <c>Teleport=0</c> /
    /// <c>Life=AddLife+MaxLife</c> / <c>Mana=AddMana+MaxMana</c> /
    /// <c>BP=MaxBP+AddBP</c> / <c>Shield=MaxShield+AddShield</c> /
    /// <c>MiniMapState=0</c> / <c>TX=X</c> / <c>TY=Y</c> / <c>DieRegen=0</c> / <c>State=1</c>。
    /// </summary>
    internal static void ApplyRespawnFields(GameObject entity)
    {
        GameObjectStorage.TrySetU8(entity, GameObjectProperties.Live, 1);
        GameObjectStorage.TrySetU8(entity, GameObjectProperties.ViewState, 0);
        GameObjectStorage.TrySetU8(entity, GameObjectProperties.Teleport, 0);

        // 满血/满蓝/满 BP/满盾：原版写法都是 base + add，不是直接写 max。
        int addLife = GameObjectStorage.TryGetI32(entity, GameObjectProperties.AddLife, out int al) ? al : 0;
        float maxLife = GameObjectStorage.TryGetF32(entity, GameObjectProperties.MaxLife, out float ml) ? ml : 0f;
        entity.TrySet("Life", addLife + maxLife);

        int addMana = GameObjectStorage.TryGetI32(entity, GameObjectProperties.AddMana, out int am) ? am : 0;
        float maxMana = GameObjectStorage.TryGetF32(entity, GameObjectProperties.MaxMana, out float mm) ? mm : 0f;
        entity.TrySet("Mana", addMana + maxMana);

        int maxBp = GameObjectStorage.TryGetI32(entity, GameObjectProperties.MaxBP, out int mb) ? mb : 0;
        int addBp = GameObjectStorage.TryGetI32(entity, GameObjectProperties.AddBP, out int ab) ? ab : 0;
        entity.TrySet("BP", maxBp + addBp);

        int maxShield = GameObjectStorage.TryGetI32(entity, GameObjectProperties.MaxShield, out int ms) ? ms : 0;
        int addShield = GameObjectStorage.TryGetI32(entity, GameObjectProperties.AddShield, out int ash) ? ash : 0;
        entity.TrySet("Shield", maxShield + addShield);

        entity.TrySet("MiniMapState", 0);

        // 原版 `TX(+386) = X(+352)` / `TY(+388) = Y(+354)`：把目标点同步回当前格。
        short x = GameObjectStorage.TryGetI16(entity, GameObjectProperties.X, out short px) ? px : (short)0;
        short y = GameObjectStorage.TryGetI16(entity, GameObjectProperties.Y, out short py) ? py : (short)0;
        entity.TrySet("TX", x);
        entity.TrySet("TY", y);

        GameObjectStorage.TrySetU8(entity, GameObjectProperties.DieRegen, 0);
        entity.TrySet("State", 1u);
    }
}
