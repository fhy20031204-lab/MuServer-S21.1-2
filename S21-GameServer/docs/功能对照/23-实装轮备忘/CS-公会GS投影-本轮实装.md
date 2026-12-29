# CS · 公会 GS 投影（本轮实装）

> **交付物**：`S21-GameServer/src/GuildProjection.cs`（新建，唯一新增文件）+ `S21-GameServer/src/GuildProtocol.cs`（增 DS '0x38' 标签常量 + 类注释交叉引用）
> **状态**：build 0 错 0 警（`TreatWarningsAsErrors=true`）；`--self-test` PASSED（**5966** 断言，与基线同数，未加断言——见 §五）；`--golden-test` PASSED **31/32**（1 已知偏差 `live-character-list-amon-53B`，与基线同一条）。
> **约束遵守**：只碰 `GuildProtocol.cs` + 新建 `GuildProjection.cs`；**未改** `GameServerHost.cs`/`ClientListener.cs`/`SelfTest.cs`/DS 侧任何文件。投影**默认 `Enabled=false`** ⇒ 运行期行为零变化（既有「世界同态忠实」失败支原样保留），接线由协调器按 §四执行。
> **域**：D6a 公会/联盟的 **GS 投影面**（X2 判定：GS 不投影公会状态 ⇒ join/list/leave 恒落 `E2 04`/`B1 00`）。对应缺口 = `06a-公会与联盟.md §三-1`（影响最大）+ `15g §一-15`（G4/G7 改判 ◐ 的求值层）。

---

## 一、为什么是「GS 本地投影」而不是直接读 `GuildRegistry`

`GuildRegistry.cs:44` 在 **DataServer 程序集**（`MuServer.DataServer.Handlers`），而 `MuServer.GameServer.csproj` 只 `ProjectReference` 了 `Common/Protocol`——**GS 不引用 DS**（两者独立进程）。原版 GS  likewise 自持公会对象（`+704` 指针），由 DS '0x38' 回包在登录/建会/加员时置位。

⇒ 本刀实装的是**原版 GS 自持层**：`GuildProjection` = GS 进程内的公会对象镜像 + 玩家绑定镜像 + 判定序求值器。数据源 = 协调器把 DS→GS 公会帧灌进 `UpsertGuild`/`BindPlayer`（§四锚点 ⑤）。

**关键安全性质**：投影**未灌注**时（无人有公会），`EvaluateJoin` 对「对端无公会」返回 `E2 04`——与既有 `GameServerHost.cs:2481` 的常量拒帧**逐字节同构**。⇒ 接线后即使 DS 侧尚未灌数据，行为也不退化；灌了数据才解锁成功路径。这正是「把常量 `E2 04` 泛化成完整判定树，无状态时退化为 `E2 04`」。

---

## 二、`GuildProjection.cs` 的 API 形态

```csharp
internal sealed class GuildProjection
{
    public bool Enabled { get; set; }                       // ★ 默认 false
    public GuildProjectionConfig Config { get; }
    public int GuildCount { get; }  public int BindingCount { get; }

    // 状态面（协调器从 DS→GS 帧灌注；台架可直填）
    public void UpsertGuild(GuildEntry entry);
    public bool TryGetGuildByNumber(int number, out GuildEntry entry);
    public bool TryGetGuildByName(string name, out GuildEntry entry);
    public bool RemoveGuild(int number);
    public void BindPlayer(ushort playerIndex, int guildNumber);   // ≤0 ⇒ 解绑
    public void UnbindPlayer(ushort playerIndex);
    public bool TryGetBinding(ushort playerIndex, out GuildPlayerBinding binding);

    // 求值面（返回裁决，不发帧、不写日志——调用方拼帧）
    public GuildJoinVerdict   EvaluateJoin(in GuildPlayerView applicant, in GuildPlayerView target);
    public GuildResultVerdict EvaluateResult(in GuildPlayerView responder, in GuildPlayerView applicant, byte answer);
    public GuildOpOutcome     EvaluateLeave(in GuildPlayerView actor);
    public GuildOpOutcome     EvaluateList(in GuildPlayerView actor);
    public bool               TryGetViewport(uint guildNumber, out GuildEntry entry);
    public GuildOpOutcome     EvaluateUnion();

    public static bool IsClassExcludedFromJoin(int classCode);   // ((class−92)&0xFFFB)==0
}

internal enum GuildOpOutcome { NotProjected, Reject, RejectNoGuild, Silent, Deferred, Accepted }
internal readonly record struct GuildJoinVerdict(GuildOpOutcome Outcome, byte ErrorSub, ushort ApplicantIndex, ushort TargetIndex) { bool IsAccepted; }
internal readonly record struct GuildResultVerdict(GuildOpOutcome Outcome, byte ErrorSub, ushort ApplicantIndex, int GuildNumber, string MemberName) { bool IsAccepted; }
internal static class GuildJoinError { BusyOrNotAccepting=00; GuildFull=02; TargetNoGuildOrNotMaster=04; ApplicantAlreadyInGuild=05; GuildFullFlag=06; LevelTooLow=07; TargetGensZero=A1; GensMismatch=A2; ApplicantGensZero=A3; ClassExcluded=A4; }
internal sealed class GuildEntry { Number; Name; Mark[32]; MasterName; MemberCount; MaxMembers=80; FullFlag; Score; Union; Rival; StatusByte; UnionName; Members; }
internal sealed class GuildPlayerBinding { GuildNumber; PendingTarget; WithGuild(); WithPending(); }   // 不可变
internal readonly record struct GuildPlayerView(ushort Index, bool InGame, string CharacterName, int GuildNumber, int Level, int ClassCode, int Gens, int StateWord, int PendingTarget, bool AcceptRequests) { static NoGuild(...); }
internal sealed record GuildProjectionConfig { int MinLevelToJoin=0; bool GensEnabled=false; int MaxMembersCap=80; }
internal static class GuildProjectionCounters { …Interlocked…; string Snapshot(); }
```

`GuildProtocol.cs` 新增（证据见类注释「已验证标签」表 + `sub_140364A40` 接受支实证 `n14692864=0x00E03200`）：
`DsTagGuildCreate{00,30,E0}` · `DsTagMemberAdd{00,32,E0}` · `DsTagMemberDel{00,33,E0}` · `DsTagDisband{53,00,F8}` · `DsTagMasterRegister{05,00,FD}`。

---

## 三、JOIN 0x50 判定序（一手取证，`sub_140364770` 逐支）

| 序 | 判据（原版偏移） | 裁决 | `C1 04 E2 ⟨sub⟩` | 常量换算（Python 双向核） |
|---|---|---|---|---|
| ① | 自/对端 `+1164` 低 2 位 ≠ 0 **或** 对端 `+1368` bit0 == 0 | Reject | `E2 00` | 14812353=`0x00E204C1` |
| ② | 对端 `+700` == 0（无公会） | Reject | `E2 04` | 81921217=`0x04E204C1` |
| ②' | `strcmp(公会+47 会长名, 对端+142 角色名) != 0`（非会长） | Reject | `E2 04` | 同上 |
| ③ | 申请人 `+700` > 0（已有公会） | Reject | `E2 05` | 98698433=`0x05E204C1` |
| ④ | 公会对象 `+1433` ≠ 0（满/关闭旗） | Reject | `E2 06` | 115475649=`0x06E204C1` |
| ⑤ | `((class@+358 − 92) & 0xFFFB) == 0`（职业排除） | Reject | `E2 A4` | −1528691519=`0xA4E204C1` |
| ⑥ | 申请人 `+184` 等级 < `dword_1444D458C` | Reject | `E2 07` | 132252865=`0x07E204C1` |
| ⑦ | 公会 `+46` 现员 ≥ `sub_140363F40`（硬顶 80） | Reject | `E2 02` | 48366785=`0x02E204C1` |
| ⑧ | gens 门开（`dword_1444D4A0C`）：对端 `+2376`==0 | Reject | `E2 A1` | −1579023167=`0xA1E204C1` |
| ⑧' | 申请人 `+2376`==0 | Reject | `E2 A3` | −1545468735=`0xA3E204C1` |
| ⑧'' | 申请人 gens ≠ 对端 gens | Reject | `E2 A2` | −1562245951=`0xA2E204C1` |
| ⑨ | 全过 | **Accepted** | 向**对端（会长）**发 `C1 05 96 ⟨申请人 idx 大端⟩`；双侧 `+1164` 置 `0x101`、`+796` 互指 | `BuildGuildJoinNotify`（已存在，大端序已订正） |

> ⑤ 的第二析取项 `(n10 − 3) > 5` 的 `n10` 在反编译里**未绑定**（伪码残迹）⇒ 如实不复刻，仅记待证。
> ⑥/⑧ 的配置值（`dword_1444D458C` 最低等级、`dword_1444D4A0C` gens 开关）**运行期未取证** ⇒ `GuildProjectionConfig` 取保守默认（`MinLevelToJoin=0` 不设门、`GensEnabled=false` 跳过；15g K13「Gens GS 零投影」旁证）。

**RESULT 0x51**（`sub_140364A40`，会长答复）：复合前置 = 双侧 `+1164` 低 2 位 ≠ 0 **且** 高 10 位 == `0x100`；不满足 ⇒ **Silent**（实码无 else 支）。答复 @3 == 0（拒）或申请人不收 ⇒ `E2 00` + 清双侧待定态；接受 ⇒ **复跑 ②'–⑧ 同一判定序**，过则本地加员（`MemberCount++`、`Members.Add`、`BindPlayer`）+ 清待定态，DS egress 帧（标签 `00 32 E0`）由调用方发（§六 R2）。

---

## 四、接线规格（★ 由协调器合入；本次**未改** `GameServerHost.cs`/`ClientListener.cs`）

### 锚点 ① —— `GameServerHost.cs:30`（字段区，紧跟 `_census`）

```csharp
    private readonly HeadCensus _census = new();
    // ★ 公会 GS 投影（原版 GS 自持公会对象层）。★ 默认 Enabled=false ⇒ 求值恒 NotProjected，
    //   既有「世界同态忠实」失败支（E2 04/B1 00/E1 16）原样保留，运行期零变化。
    private readonly GuildProjection _guildProjection = new();
```

### 锚点 ② —— `GameServerHost.cs:2464 HandleGuildJoinRequest`（整方法替换）

```csharp
    private void HandleGuildJoinRequest(ClientSession session, GuildProtocol.GuildJoinRequest join)
    {
        if (_clientListener is null || !_clientListener.TryGetSession(join.TargetIndex, out ClientSession? target) || target is null || !target.CanActInGame())
        {
            _log.Warn($"[Guild] session {session.Id}: 0x50 target {join.TargetIndex} not in game ⇒ silent (native target gate).");
            return;
        }

        GuildPlayerView applicant = BuildGuildPlayerView(session);
        GuildPlayerView targetView = BuildGuildPlayerView(target);
        GuildJoinVerdict verdict = _guildProjection.EvaluateJoin(applicant, targetView);

        switch (verdict.Outcome)
        {
            case GuildOpOutcome.NotProjected:
                // 投影未接线 ⇒ 落回既有世界同态忠实支（目标无公会 ⇒ E2 04）。
                _log.Warn($"[Guild] session {session.Id}: 0x50 projection off ⇒ E2 04 (native-faithful).");
                _ = SendToClientAsync(session, GuildProtocol.BuildGuildError(GuildJoinError.TargetNoGuildOrNotMaster));
                return;
            case GuildOpOutcome.Silent:
                _log.Warn($"[Guild] session {session.Id}: 0x50 target gate ⇒ silent.");
                return;
            case GuildOpOutcome.Reject:
                _log.Warn($"[Guild] session {session.Id}: 0x50 ⇒ E2 {verdict.ErrorSub:X2} (projected).");
                _ = SendToClientAsync(session, GuildProtocol.BuildGuildError(verdict.ErrorSub));
                return;
            case GuildOpOutcome.Accepted:
                // ★ 成功：向对端（会长）发 C1 05 96 ⟨申请人 idx 大端⟩；并按原版 +1164 置双侧 0x101 待定态。
                session.GuildStateWord = (session.GuildStateWord & unchecked((int)0xFFFF0000)) | 0x101;
                target.GuildStateWord = (target.GuildStateWord & unchecked((int)0xFFFF0000)) | 0x101;
                _log.Warn($"[Guild] session {session.Id}: 0x50 accepted ⇒ C1 05 96 to master {verdict.TargetIndex}.");
                _ = SendToClientAsync(target, GuildProtocol.BuildGuildJoinNotify(verdict.ApplicantIndex));
                return;
        }
    }

    /// <summary>从 session + GameObject 拼投影求值所需的玩家快照（偏移语义见 GuildProjection 类注释）。</summary>
    private GuildPlayerView BuildGuildPlayerView(ClientSession session)
    {
        GameObject? go = _objectTable?.GetUser((int)session.Id);
        int guildNumber = go?.GetPropertyInt(GameObjectProperties.GuildNumber) ?? 0;   // +700
        // 若投影已绑定该玩家，以绑定号为准（DS 灌注优先于 GameObject 缓存）。
        if (_guildProjection.TryGetBinding((ushort)session.Id, out var b) && b is not null && b.GuildNumber > 0)
        {
            guildNumber = b.GuildNumber;
        }
        return new GuildPlayerView(
            Index: (ushort)session.Id,
            InGame: session.CanActInGame(),
            CharacterName: session.CharacterName ?? string.Empty,
            GuildNumber: guildNumber,
            Level: go?.GetPropertyInt(GameObjectProperties.Level) ?? 0,        // +184（按 GameObjectProperties 实际键名调整）
            ClassCode: go?.GetPropertyInt(GameObjectProperties.Class) ?? 0,    // +358（同上）
            Gens: 0,                                                           // +2376：Gens GS 零投影（15g K13）⇒ 0
            StateWord: session.GuildStateWord,                                 // +1164
            PendingTarget: -1,
            AcceptRequests: session.AcceptGuildRequests);                      // +1368 bit0
    }
```

> ⚠ `GetPropertyInt`/属性键名（`Level`/`Class`）以 `GameObjectProperties.cs` 实际定义为准（`GuildNumber=700` 已核，见 `GameObjectProperties.cs:219/899`）。`Gens` 在 GS 未建模 ⇒ 传 0（`GensEnabled=false` 时该门整体跳过，0 无害）。

### 锚点 ③ —— `GameServerHost.cs:2415`（0x51 RESULT 分支替换）

```csharp
            case GuildProtocol.CgGuildResult when GuildProtocol.TryParseGuildJoinAnswer(packet, out var ans51):
            {
                if (_clientListener is null || !_clientListener.TryGetSession(ans51.ApplicantIndex, out ClientSession? applicant) || applicant is null)
                {
                    _log.Warn($"[Guild] session {session.Id}: 0x51 applicant {ans51.ApplicantIndex} gone ⇒ silent.");
                    return;
                }
                GuildResultVerdict rv = _guildProjection.EvaluateResult(BuildGuildPlayerView(session), BuildGuildPlayerView(applicant), ans51.Answer);
                switch (rv.Outcome)
                {
                    case GuildOpOutcome.NotProjected:
                    case GuildOpOutcome.Silent:
                        _log.Warn($"[Guild] session {session.Id}: 0x51 no pending 0x100 on both sides ⇒ silent (native-faithful).");
                        return;
                    case GuildOpOutcome.Reject:
                        session.GuildStateWord &= unchecked((int)0xFFFF0000);
                        applicant.GuildStateWord &= unchecked((int)0xFFFF0000);
                        _ = SendToClientAsync(applicant, GuildProtocol.BuildGuildError(rv.ErrorSub));
                        return;
                    case GuildOpOutcome.Accepted:
                        session.GuildStateWord &= unchecked((int)0xFFFF0000);
                        applicant.GuildStateWord &= unchecked((int)0xFFFF0000);
                        // ★ DS egress：加员帧（标签 00 32 E0）。32B 载荷布局见 §六 R2（部分取证）。
                        _log.Warn($"[Guild] session {session.Id}: 0x51 accepted member \"{rv.MemberName}\" into guild {rv.GuildNumber}.");
                        // _ = SendToDataServerAsync(BuildGuildMemberAddDsFrame(...));   // 协调器按 R2 布局补
                        return;
                }
                return;
            }
```

### 锚点 ④ —— 0x53 / 0x52 / 0x66 分支（ consult 投影，保留既有失败支为 NotProjected 兜底）

```csharp
            case GuildProtocol.CgGuildDelete when GuildProtocol.TryParseGuildDelete(packet, out var del):
            {
                var outcome = _guildProjection.EvaluateLeave(BuildGuildPlayerView(session));
                // NotProjected / RejectNoGuild ⇒ B1 00（与既有 GameServerHost.cs:2385 同构）；Deferred ⇒ 留桩不回帧。
                if (outcome is GuildOpOutcome.NotProjected or GuildOpOutcome.RejectNoGuild)
                    _ = SendToClientAsync(session, GuildProtocol.BuildGuildDeleteError(0));
                return;
            }
            case GuildProtocol.CgGuildViewport when GuildProtocol.TryParseGuildViewport(packet, out var gnum):
            {
                if (_guildProjection.TryGetViewport(gnum, out var ge))
                    _ = SendToClientAsync(session, GuildProtocol.BuildGuildViewport(gnum, ge.StatusByte, ge.UnionName, ge.Name, ge.Mark));
                return;   // 未命中 ⇒ 不回帧（既有支）
            }
            // 0x52 LIST：EvaluateList 恒 Deferred（帧布局未取证，06a §五 待证 #5）⇒ 不回帧，仅计数。
```

### 锚点 ⑤ —— DS→GS 公会帧灌注（**当前缺失**，本刀新暴露的子缺口）

`grep 0x38/Guild S21-GameServer/src/UpstreamConnection.cs` = **零命中** ⇒ GS 侧尚无 DS 公会回包的接收处理。协调器需在 DS 上行帧分派处（`GameServerHost` 收 `_upstreams["DataServer"]` 帧的回调）按 DS '0x38' 标签灌投影：

```csharp
    // 收到 DS 建会/加员/删员/会员信息回包时：
    //   00 30 E0（建会成功）/ 00 32 E0（加员）⇒ _guildProjection.UpsertGuild(new GuildEntry{ Number=…, Name=…, MasterName=…, Mark=…, MemberCount=… });
    //                                            _guildProjection.BindPlayer(playerIdx, guildNumber);
    //   00 33 E0（删员）/ 53 00 F8（解散）    ⇒ _guildProjection.UnbindPlayer(playerIdx); / RemoveGuild(number);
    //   登录时的会员信息回包（原版 +700/+704 置位点）⇒ BindPlayer + UpsertGuild。
```

> ★ **不灌数据则投影恒空** ⇒ 所有求值退化为「无公会」失败支（= 既有行为）。灌注是把「能建能存」接到「玩家侧走得通」的最后一根线，属 DS→GS 协议面，超出本刀「GS 投影」边界，如实登记为协调器接线项。

---

## 五、建议补的自测断言（**本次未改 `SelfTest.cs`**，故 5966 不变）

```csharp
// ① 默认 OFF ⇒ 恒 NotProjected（接线前零行为变化）。
var gp = new GuildProjection();
var none = GuildPlayerView.NoGuild(1, true, "APPLICANT");
Assert(gp.EvaluateJoin(none, none).Outcome == GuildOpOutcome.NotProjected, "GuildProjection: Enabled=false ⇒ NotProjected");

// ② 灌注后：对端无公会 ⇒ E2 04（与常量拒帧同构）。
gp.Enabled = true;
var master = new GuildPlayerView(2, true, "MASTER", 0, 100, 0, 0, 0, -1, true);
Assert(gp.EvaluateJoin(none, master).ErrorSub == GuildJoinError.TargetNoGuildOrNotMaster, "无公会 ⇒ E2 04");

// ③ 对端是会长、申请人体清 ⇒ Accepted（成功路径解锁）。
gp.UpsertGuild(new GuildEntry { Number = 7, Name = "GUILD", MasterName = "MASTER", MemberCount = 1 });
master = master with { GuildNumber = 7 };
var v = gp.EvaluateJoin(none, master);
Assert(v.IsAccepted && v.ApplicantIndex == 1 && v.TargetIndex == 2, "会长在线 + 申请人体清 ⇒ Accepted");

// ④ 申请人已有公会 ⇒ E2 05。
var hasGuild = none with { GuildNumber = 9 };
Assert(gp.EvaluateJoin(hasGuild, master).ErrorSub == GuildJoinError.ApplicantAlreadyInGuild, "已有公会 ⇒ E2 05");

// ⑤ 名额满 ⇒ E2 02；满旗 ⇒ E2 06。
gp.UpsertGuild(new GuildEntry { Number = 7, Name = "GUILD", MasterName = "MASTER", MemberCount = 80, MaxMembers = 80 });
Assert(gp.EvaluateJoin(none, master).ErrorSub == GuildJoinError.GuildFull, "满员 ⇒ E2 02");

// ⑥ 职业排除门（class 92/96 ⇒ A4；class 0 ⇒ 放行）。
Assert(GuildProjection.IsClassExcludedFromJoin(92) && GuildProjection.IsClassExcludedFromJoin(96), "class 92/96 排除");
Assert(!GuildProjection.IsClassExcludedFromJoin(0), "class 0（未填）放行");

// ⑦ LIST/Union 恒 Deferred（留桩计数）。
Assert(gp.EvaluateList(master with { GuildNumber = 7 }) == GuildOpOutcome.Deferred, "LIST 留桩");
Assert(gp.EvaluateUnion() == GuildOpOutcome.Deferred, "Union 留桩");
```

---

## 六、遗留风险（按严重度）

| # | 风险 | 说明 / 缓解 |
|---|---|---|
| **R1** | **DS→GS 灌注路径缺失（锚点 ⑤）** —— GS 侧无 DS 公会回包接收处理 ⇒ 投影恒空 ⇒ 接线后仍退化 `E2 04`。这是「能建能存」接到「走得通」的最后一根线，属 DS↔GS 协议面，**超出本刀 GS 投影边界**。缓解：本刀把求值层与状态面 API 备齐，灌注是协调器的独立接线项；不灌则行为与今日逐字节同构（安全）。 |
| **R2** | **加员/删员 DS egress 帧载荷只部分取证** —— `sub_140364A40` 接受支的 32B 局部缓冲布局已读出（`[0]=0x38 [1..4]=len [5]=0xF9 [6..9]=00 32 E0 00 [10..17]=申请人角色名8B [18]=公会状态字节 [19..29]=名字11B [30..31]=申请人 idx 大端`），但与通用 `BuildDataServerFrame`（`[10..11]=idx · [12..]=payload`）布局**不同** ⇒ **未伪造专用构造器**。缓解：RESULT 接受支只置本地态 + 记 `ResultAccepted` 计数，DS 帧留待协调器按上列 32B 布局接线（`GuildProtocol.DsTagMemberAdd` 已备）。 |
| **R3** | **LIST 0x52 帧布局未逐行核完** —— `sub_140364D80` 的 `C2 ⟨len⟩ E5 01` + 每员 13B（`[name 8B][word][status]`）只读出骨架，`06a §五 待证 #5` 明记「成员列表发给谁未逐行核对」。缓解：`EvaluateList` 恒 `Deferred` + 计数，不伪造列表帧。 |
| **R4** | **联盟/敌对（E1/E2/E5/E6/E9）DS 半边未实装** —— op 0/230/235 缺（`06a §三-2`），`G_Union/G_Rival` 无写入来源。缓解：`EvaluateUnion` 恒 `Deferred` + 计数，不伪造联盟状态；既有 0xE1→`result 16`、0xE2→`(b,16)`、0xE9→`E2 03` 世界同态忠实支由调用方保留。 |
| **R5** | **待定态（`+1164`=0x101）写回在调用方** —— 投影的 `SetPendingJoin/ClearPending` 只维护绑定镜像的 `PendingTarget`（`+796`），**状态字 `+1164` 归 session 所有**（`session.GuildStateWord` 已存在）。⇒ JOIN Accepted 后调用方须置双侧 `GuildStateWord |= 0x101`（锚点 ② 已写），RESULT 后须清 `&= 0xFFFF0000`（锚点 ③ 已写）。漏写 ⇒ RESULT 复合前置恒不满足 ⇒ 接受支不可达。 |
| **R6** | **`MinLevelToJoin`/`GensEnabled`/名额公式为保守默认** —— 最低等级（`dword_1444D458C`）与 gens 开关（`dword_1444D4A0C`）运行期值未取证；名额公式 `sub_140363F40`（按会长等级/领导力）未逐支复刻，取硬顶 80。缓解：默认值使各门「不拦」（MinLevel=0、Gens 跳过、Max=80），接线取到真值后由 `GuildProjectionConfig` 注入，不改判定序。 |
| **R7** | **计数器为静态全局** —— `GuildProjectionCounters` 走静态 `Interlocked`（同 `HeadCensus` 约定），多实例共享。单服单实例下无碍；若将来多投影实例需改实例级计数。 |

---

## 七、验证记录

| 项 | 结果 |
|---|---|
| `dotnet build MuServer.GameServer.csproj -c Debug` | **0 错 0 警**（`TreatWarningsAsErrors=true`，新文件零抑制） |
| `--self-test` | **PASSED**，断言 **5966**（与基线同数；本刀未加断言——见 §五） |
| `--golden-test` | **PASSED 31/32**，1 已知偏差 `live-character-list-amon-53B`（与基线同一条，非本刀引入） |

**改动文件清单**（worktree `agent-general-purpose-a320657d`，已 ff 到 HEAD `033e571`）：
- 新增 `S21-GameServer/src/GuildProjection.cs`（投影 + 判定序 + 计数器，默认 OFF）。
- 改 `S21-GameServer/src/GuildProtocol.cs`（+5 DS 标签常量 + 类注释交叉引用投影层；**未动**任何既有帧构造器/解析器）。

**关键证据引用**：
1. `ida_pseudo/GameServer_pseudo/shard_014.json@0x140364770`（JOIN 判定序 + 10 个 E2 子码常量，逐支换算见 §三）。
2. `ida_pseudo/GameServer_pseudo/shard_014.json@0x140364a40`（RESULT 复合前置 0x100 + 接受支 `sub_140369D40` 加员 + DS 帧 `n14692864=0x00E03200` ⇒ 标签 `00 32 E0`）。
3. `ida_pseudo/GameServer_pseudo/shard_014.json@0x140363f40`（名额上限 `if (n80 > 80) return 80` ⇒ 硬顶 80）。
4. `_功能面对照/06a-公会与联盟.md §三-1`（GS 公会对象缺失 = 影响最大缺口；`GameServerHost.cs:2481` 恒 `E2 04`）+ `§六-A`（`BuildDataServerFrame` 全仓零调用）。
5. `S21-GameServer/src/GameServerHost.cs:2464-2482`（既有 `HandleGuildJoinRequest` 常量拒帧）+ `:2415-2419`（0x51 恒静默）。
6. `S21-GameServer/src/ClientListener.cs:657-665`（`GuildHandle`/`GuildStateWord`/`AcceptGuildRequests` 占位）+ `MuServer.GameServer.csproj`（不引用 DataServer ⇒ 必须 GS 本地投影）。
