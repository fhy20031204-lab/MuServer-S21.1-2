namespace MuServer.GameServer;

/// <summary>
/// ★ G-50 采矿族（CG <c>0x4C/00-01-03</c>）业务腿。一手：
/// <c>sub_1403BD4D0</c>（StartRecv）/ <c>sub_1403BDC10</c>（SuccessRecv）/ <c>sub_1403BE2C0</c>（FailureRecv），
/// 分派在 <c>sub_1404162C0</c> 的 <c>case 76LL</c> 按 <c>p_n5057[3]</c>。路由表 = <c>MiningTable.Current</c>
/// （9 列 × 36B，装载器 <c>sub_1403BD0D0</c>，R231 已接）。
///
/// <para><b>三支的分工（2026-11-05 全文重读一手订正，不是命名猜的）</b>：<c>00</c> =
/// <c>CMiningSystem::CGMiningStartRecv</c> —— 扣工具耐久、掷点、置双侧状态，20B 回帧里的 itemCount
/// 只是**表行 ItemCount 的原样回显**（这一支里没有 <c>sub_14034CF90</c> / <c>sub_1403BD2B0</c> 任何一次调用）；
/// <c>01</c> = <c>CGMiningSuccessRecv</c> —— 核对双侧互指后**真正交付**（主产 + 加产各一腿）、清场并回 14B
/// 结果码 3；<c>03</c> 是失败收尾（只清状态，原生这一支没有出帧）。</para>
///
/// <para><b>结果码全集</b>（<c>n3</c>，从两条回帧路径逐支抄）：3=表行/对端 Live/图不合，8=对端被占，
/// 10=<c>Change(+780) &gt;= 0</c>，11=空格 &lt; 40，12=界面字不合，13=个人商店开着，17=Stage/Index 与在途不合，
/// <b>18=工具不合或不能收物</b>（本轮新增，先前误记为 3），2=掷点未中，0=出物，1=出物且 Stage 到 5。</para>
///
/// <para><b>状态握手机制</b>：整条链没有「矿点对象」也没有距离门 —— 占用关系靠
/// <c>MiningStage(+2124)</c> / <c>MiningIndex(+2128)</c> <b>双向互指</b>表达：我 <c>Stage++</c> 且
/// <c>Index = 对端号</c>，同时把对端写成 <c>Stage = 1 / Index = 我号</c>。清场时双侧一起归零
/// （对端另清 <c>+252</c>）。</para>
///
/// <para><b>未建模支（登记，不伪造）</b>：
/// ① 原生每支开头的 <c>*(QWORD*)(obj+5360)</c> 堆对象旗标与 <c>obj+5192</c> 影子件支 —— 该旗标由
/// DS→GS 分发器 <c>sub_1403423F0</c> 侧置位（判据见总账 G-58④），本仓无上游腿 ⇒ 不复刻，命中数记
/// <see cref="MiningProtocol.UnmodelledLegs"/>；
/// ② 原生 <c>sub_1404AF330(obj)</c> 的「还能不能收物」前置与 <c>sub_1401AC690(+5344, obj, 23, 1)</c>
/// 的任务 23 计数腿（全仓无对应，同 0x35 那支的登记口径）；
/// ③ Stage 到 5 时原生另调 <c>sub_140420A20(obj, +352, +354)</c>（取座标的一次收尾动作），本仓只记结果码 1。</para>
/// </summary>
internal sealed partial class GameServerHost
{
    // Pair updates share one gate; never acquire another session's ActionSync under it.
    private readonly object _miningSync = new();

    /// <summary>
    /// 入包分派。原生 <c>case 76LL</c> 的 <c>default</c> 是**空**（未知子码什么都不做、不回帧）⇒
    /// 这里也只记账不造帧。
    /// </summary>
    private void HandleMiningFamily(ClientSession session, ReadOnlySpan<byte> frame)
    {
        lock (session.ActionSync)
        lock (_miningSync)
        {
            switch (frame[3])
            {
                case MiningProtocol.SubStart: HandleMiningStart(session, frame); break;
                case MiningProtocol.SubResult: HandleMiningResult(session, frame); break;
                case MiningProtocol.SubFailure: HandleMiningFailure(session, frame); break;
                default:
                    MiningProtocol.RejectedFrames++;
                    _log.Info($"[Mining] session {session.Id}: 0x4C/{frame[3]:X2} 原生 default 无支 ⇒ 丢弃");
                    break;
            }
        }
    }

    /// <summary>Native DelCharacterInfo (sub_1403F2950:201-205) releases the other
    /// object's MiningStage/MiningIndex before the current object is removed.</summary>
    private void ForgetMining(ClientSession session)
    {
        lock (_miningSync)
        {
            if (_objectTable?.GetUser(session.Id) is not { } self) { return; }
            int peerIndex = GetGoInt(self, "MiningIndex");
            if (peerIndex >= 0 && peerIndex <= GameObjectProperties.SlotMaxIndex
                && _objectTable.GetUser(peerIndex) is { } peer)
            {
                peer.TrySet("MiningStage", MiningProtocol.IdleMiningStage);
                peer.TrySet("MiningIndex", MiningProtocol.IdleMiningIndex);
            }
            self.TrySet("MiningStage", MiningProtocol.IdleMiningStage);
            self.TrySet("MiningIndex", MiningProtocol.IdleMiningIndex);
        }
    }

    // ══════════════════════════════════════════════════════════════
    //  0x4C/00 —— 起手/续挖：门 → 扣耐久 → 掷点 → 双侧状态（**不给物**）
    // ══════════════════════════════════════════════════════════════
    // ★ 2026-11-05 二轮一手复核（`sub_1403BD4D0` 全文 9,556B 逐行读）订正两处本仓自造的错误：
    //   ① **这一支没有给物腿** —— 函数里零次 `sub_14034CF90` / `sub_1403BD2B0`；20B 回帧的 itemCount
    //     是 `n0x658F_5 = v9[5]` = **表行的 ItemCount 原样回显**（与 DS 是否受理无关），真正的交付在 01 支。
    //   ② 工具不合的结果码是 **18**（`n3 = 18`），不是 3 —— 3 只属于「表行/对端 Live/图」这三条前置。
    //   门的**次序**也照抄原生：两条门同时不合时，客户端看到哪个码由次序决定。
    private void HandleMiningStart(ClientSession session, ReadOnlySpan<byte> frame)
    {
        if (!TryReadMiningCommon(session, frame, out MiningRequest req, out GameObject selfGo, out GameObject targetGo))
        {
            return;
        }

        // 门 1：路由表行。原生用 (Index, Stage+1) 线性首命中 ⇒ 请求里的 Stage 是「已完成轮数」。
        if (!MiningTable.Current.TryGet(req.Index, req.Stage + 1, out MiningTable.Row row))
        {
            RejectMining(session, req, 3, $"Mining.txt 无 (Index={req.Index}, Stage={req.Stage + 1}) 行");
            return;
        }

        // 门 2：对端 +130 Live。⚠ 必须走 GetGoInt：+130 是 Kind.U8（装载器写 `TrySet("Live", 1)`），
        //   而 `IsGoFlagSet` 的契约是 `value is bool`（GameServerHost.cs:3035）⇒ 数值格恒 false，
        //   上一版误用它，0x4C/00 每一次都被结果码 3 挡死（socket 用例一手抓到）。
        if (GetGoInt(targetGo, "Live") == 0)
        {
            RejectMining(session, req, 3, "对端 +130 Live 为 0 ⇒ 不可挖");
            return;
        }

        // 门 3：图三方一致（对端 +358 = 自身 +358 = 请求 [10]）。
        int targetMap = GetGoInt(targetGo, "Map");
        if (targetMap != GetGoInt(selfGo, "Map") || targetMap != req.Map)
        {
            RejectMining(session, req, 3, $"图不合：对端 {targetMap} / 自身 {GetGoInt(selfGo, "Map")} / 请求 {req.Map}");
            return;
        }

        // 门 4：对端已被别人占着挖 ⇒ 拒（它的 MiningIndex 指向第三方）。
        int targetIndex = GetGoInt(targetGo, "MiningIndex");
        if (targetIndex is >= 0 and <= GameObjectProperties.SlotMaxIndex && targetIndex != session.Id)
        {
            RejectMining(session, req, 8, $"对端 MiningIndex={targetIndex} 指向别人");
            return;
        }

        // 门 5：obj+780（原生 `if (v5[195] >= 0) → 10`）= 戒指形态/变身号，静值 **-1**
        //   （一手构造器 `sub_14001AC80`：`*(_QWORD*)(a1+780) = -1`）。本仓在选角装载腿补了同一静值
        //   （`GameServerHost.cs` 的 MiningStage/MiningIndex 旁），故门形照抄原生而不是撤掉；
        //   ⚠ 但 780 的**写者**（戒指形态号流 / `sub_1404AD190` 那批清场）本仓仍零接 ⇒ 这条门恒不合，
        //   等同「永远处于空闲」—— 写者接上之前它不产生任何拒绝，登记见总账 G-50。
        if (GetGoInt(selfGo, "Change") >= 0)
        {
            RejectMining(session, req, 10, $"Change(+780)={GetGoInt(selfGo, "Change")} 非 -1 ⇒ 形态占用中");
            return;
        }

        // 门 6：空格 ≥ 40（域 = 8 × RowsForLevel(ExtInventory)，判据是格字节 == 0xFF）。
        int extLevel = GetGoInt(selfGo, "ExtInventory");
        int freeCells = session.Grid.CountFreeCells(extLevel);
        if (freeCells < MiningProtocol.RequiredFreeCells)
        {
            RejectMining(session, req, 11, $"等级 {extLevel} 的 {freeCells} 空格 < {MiningProtocol.RequiredFreeCells}");
            return;
        }

        // 原生此处另有两条旗标腿（`*(obj+5696)` 锁对象 == 1 ⇒ 静默 return、`*(obj+5360)` 影子件旗标）
        // —— 两件旗标都由 DS→GS 分发器侧置位（总账 G-58④），本仓无上游腿 ⇒ 记 UnmodelledLegs 不复刻。
        MiningProtocol.UnmodelledLegs++;

        // 门 7：界面字。原生分两种形状 —— 带 Stage（续挖）必须正在采矿态；Stage=0（起手）必须界面空闲。
        uint word = session.InterfaceWord;
        if (req.Stage != 0)
        {
            if (!MiningProtocol.IsMiningInterfaceBusy(word))
            {
                RejectMining(session, req, 12, $"续挖但 InterfaceWord=0x{word:X8} 不是采矿态");
                return;
            }
        }
        else if ((word & 3u) != 0)
        {
            RejectMining(session, req, 12, $"起手但 InterfaceWord=0x{word:X8} 低 2 位非 0（别的界面占着）");
            return;
        }

        // 门 8：个人商店开着 ⇒ 拒（原生 obj+1396）。
        if (GetGoInt(selfGo, "PShopOpen") != 0)
        {
            RejectMining(session, req, 13, "PShopOpen(+1396) 非 0 ⇒ 开店中不挖");
            return;
        }

        // 门 9：在途状态必须与请求一致（Stage 相等；若我已指向某对端，那对端也得就是本次的 target）。
        int myStage = GetGoInt(selfGo, "MiningStage");
        int myIndex = GetGoInt(selfGo, "MiningIndex");
        if (myStage != req.Stage)
        {
            RejectMining(session, req, 17, $"MiningStage={myStage} 与请求 Stage={req.Stage} 不合");
            return;
        }

        if (myIndex is >= 0 and <= GameObjectProperties.SlotMaxIndex && myIndex != req.Target)
        {
            RejectMining(session, req, 17, $"MiningIndex={myIndex} 指向别处，本次对端是 {req.Target}");
            return;
        }

        // 门 10：工具 = 装备区（obj+1176 指针）槽 0 的物品编号 41，且该槽耐久 float ≥ row.Value。
        //   原生这一条不合走 **18**（和「不能收物」`sub_1404AF330` 同一个码），不是 3。
        if (session.Inventory is not { } inventory || inventory.Length <= MiningProtocol.ToolSlot
            || inventory[MiningProtocol.ToolSlot].ItemIndex != MiningProtocol.ToolItemIndex)
        {
            RejectMining(session, req, 18, $"装备槽 0 不是采矿工具（编号 {MiningProtocol.ToolItemIndex}）");
            return;
        }

        var tool = inventory[MiningProtocol.ToolSlot];
        if (tool.Durability < row.Value)
        {
            RejectMining(session, req, 18, $"工具耐久 {tool.Durability} < 本次需耗 {row.Value}");
            return;
        }

        // 原生这条前置是 `sub_1404AF330(obj)`（背包还能不能收物 ⇒ 不合也是 18），
        // 与 `sub_1401AC690(+5344, obj, 23, 1)` 的任务 23 计数腿同族 ⇒ 本仓无对应，记未建模腿。
        MiningProtocol.UnmodelledLegs++;

        // ★ 走到这里原生才动手：扣耐久 → 8B 进度帧 → 掷主产。
        if (row.Value > 0)
        {
            float remaining = tool.Durability - row.Value;
            tool.Durability = remaining < 0f ? 0f : remaining;
        }

        _ = SendToClientAsync(session, MiningProtocol.BuildDurabilityNotify(tool.Durability));

        bool gotItem = row.ItemIndex > 0 && MiningProtocol.IsLegalProduct(row.ItemIndex)
            && Random.Shared.Next(MiningProtocol.RateModulus) < row.ItemRate;
        if (!gotItem)
        {
            // 未出物支：低字只清 bit1 再或上采矿族形态，Stage 不回显新值（原生 echo 请求里的 Stage）。
            // ⚠ 原生这一支**仍然占位**：自身 Index 指向对端、对端写 Stage=1/Index=我 —— 只是不 ++Stage。
            MiningProtocol.RollMisses++;
            session.InterfaceWord = (session.InterfaceWord & 0xFFFF04C1u) | MiningProtocol.InterfaceMiningBusy;
            selfGo.TrySet("MiningIndex", req.Target);
            targetGo.TrySet("MiningStage", 1);
            targetGo.TrySet("MiningIndex", (int)req.Self);
            _ = SendToClientAsync(session, MiningProtocol.BuildStartReply(
                req.Self, req.Target, req.Index, req.Map, req.Stage, 0, 2));
            _log.Info($"[Mining] session {session.Id}: 掷点未中 item={row.ItemIndex} rate={row.ItemRate} ⇒ 结果码 2");
            return;
        }

        // 出物支：置双侧状态并回显表行的 ItemCount —— **交付在 01 支**（原生这一支不给物，见函数头注释）。
        int newStage = Math.Min(byte.MaxValue, myStage + 1);
        selfGo.TrySet("MiningStage", newStage);
        selfGo.TrySet("MiningIndex", req.Target);
        targetGo.TrySet("MiningStage", 1);
        targetGo.TrySet("MiningIndex", (int)req.Self);
        session.InterfaceWord = (session.InterfaceWord & 0xFFFF0000u) | MiningProtocol.InterfaceMiningBusy;

        // 结果码：原生 = 「新 Stage 是否到 5」这一条 bool（到 5 = 本档挖完）。
        int result = newStage == MiningProtocol.CompletionStage ? 1 : 0;
        _ = SendToClientAsync(session, MiningProtocol.BuildStartReply(
            req.Self, req.Target, req.Index, req.Map, (byte)newStage, row.ItemCount, result));
        _log.Info($"[Mining] session {session.Id} → 对端 {req.Target}: Stage {myStage}→{newStage} "
            + $"承诺 {row.ItemIndex}×{row.ItemCount}（交付在 01 支）结果码 {result}");
    }

    // ══════════════════════════════════════════════════════════════
    //  0x4C/01 —— SuccessRecv：状态核对 → **交付产物** → 双侧清场 → 14B 回帧
    // ══════════════════════════════════════════════════════════════
    // ★ 2026-11-05 二轮一手复核（`sub_1403BDC10` 全文）订正三处：
    //   ① 给物在这一支（`sub_1403BD2B0` 主产 + 加产各一腿），不在 00；
    //   ② 状态互指不合的三支原生**全是裸 return**，不是「回 result=0」—— 0 只属于
    //      「表行查不到 / Stage 不比 / 不能收物」这三条；
    //   ③ 表行的键是 **(Index, 我当前 Stage)**（00 支用的是 Stage+1），且 Stage 比对口径是
    //      「我 Stage==5 ⇒ 请求带 4，否则请求 == 我 Stage」。
    private void HandleMiningResult(ClientSession session, ReadOnlySpan<byte> frame)
    {
        if (!TryReadMiningCommon(session, frame, out MiningRequest req, out GameObject selfGo, out GameObject targetGo))
        {
            return;
        }

        uint word = session.InterfaceWord;
        if (!MiningProtocol.IsMiningInterfaceBusy(word))
        {
            MiningProtocol.RejectedFrames++;
            _log.Info($"[Mining] session {session.Id}: 01 支 InterfaceWord=0x{word:X8} 不是采矿态 ⇒ 不发帧");
            return;
        }

        // 三支状态比对：我的 Index 必须是有界值且就是回帧里的对端；对端的 Index 必须指回我。
        //   ⚠ 原生这五条全是裸 return（不出帧）。
        int myIndex = GetGoInt(selfGo, "MiningIndex");
        if (myIndex is < 0 or > GameObjectProperties.SlotMaxIndex || myIndex != req.Target)
        {
            MiningProtocol.RejectedFrames++;
            _log.Info($"[Mining] session {session.Id}: 01 支 MiningIndex={myIndex} 与对端 {req.Target} 不合 ⇒ 原生裸 return（不发帧）");
            return;
        }

        int targetIndex = GetGoInt(targetGo, "MiningIndex");
        if (targetIndex is < 0 or > GameObjectProperties.SlotMaxIndex || targetIndex != req.Self)
        {
            MiningProtocol.RejectedFrames++;
            _log.Info($"[Mining] session {session.Id}: 01 支对端 MiningIndex={targetIndex} 不指回我 ⇒ 原生裸 return");
            return;
        }

        // 原生 `*(obj+5696)` / `*(obj+5360)` / `*(obj+5192)` 三条旗标腿同上：无上游腿 ⇒ 记账不复刻。
        MiningProtocol.UnmodelledLegs++;

        int myStage = GetGoInt(selfGo, "MiningStage");
        if (!MiningTable.Current.TryGet(req.Index, myStage, out MiningTable.Row row))
        {
            _ = SendToClientAsync(session, MiningProtocol.BuildResultReply(
                req.Self, req.Target, req.Index, req.Map, req.Stage, 0));
            _log.Info($"[Mining] session {session.Id}: 01 支表行 (Index={req.Index}, Stage={myStage}) 查不到"
                + $" ⇒ result 0（当前表 {MiningTable.Current.Count} 行，首行 "
                + $"{(MiningTable.Current.Rows.Count > 0 ? MiningTable.Current.Rows[0].ToString() : "无")}）");
            return;
        }

        // Stage 比对（原生口径）：满档（5）时客户端回的是 4，其余照等值比。
        bool stageMatches = myStage == MiningProtocol.CompletionStage
            ? req.Stage == MiningProtocol.CompletionStage - 1
            : req.Stage == myStage;
        if (!stageMatches)
        {
            _ = SendToClientAsync(session, MiningProtocol.BuildResultReply(
                req.Self, req.Target, req.Index, req.Map, req.Stage, 0));
            _log.Info($"[Mining] session {session.Id}: 01 支 Stage 不合（我 {myStage} / 请求 {req.Stage}）⇒ result 0");
            return;
        }

        // `sub_1404AF330(obj)`（还能不能收物）本仓无对应 ⇒ 未建模腿；原生这条不合 ⇒ result 0 且**不清场**。
        MiningProtocol.UnmodelledLegs++;

        // ── 交付：主产 ──（白名单查不到 ⇒ 原生直接跳到加产段，主产不给）
        if (MiningProtocol.IsLegalProduct(row.ItemIndex))
        {
            if (myStage == MiningProtocol.CompletionStage)
            {
                // 原生另调 `sub_140420A20(obj, +352, +354)`（按座标的一次收尾动作）⇒ 未建模腿。
                MiningProtocol.UnmodelledLegs++;
            }

            GrantMiningProduct(session, row.ItemIndex, row.ItemCount);
        }
        else
        {
            MiningProtocol.UnmodelledLegs++;
            _log.Warn($"[Mining] session {session.Id}: 01 支主产 {row.ItemIndex} 不在十档白名单 ⇒ 不给（原生同形）");
        }

        // ── 交付：加产 ──（`BonusItemRate` 可写 `*` ⇒ -1；原生 `if (v20 >= 0)` 先判有无，再掷点）
        if (row.BonusItemRate >= 0 && Random.Shared.Next(MiningProtocol.RateModulus) < row.BonusItemRate)
        {
            if (MiningProtocol.IsLegalProduct(row.BonusItemIndex))
            {
                GrantMiningProduct(session, row.BonusItemIndex, row.BonusItemCount);
            }
        }

        ClearMiningState(session, selfGo, targetGo);
        _ = SendToClientAsync(session, MiningProtocol.BuildResultReply(
            req.Self, req.Target, req.Index, req.Map, req.Stage, 3));
        _log.Info($"[Mining] session {session.Id}: 01 支交付并清场（主产 {row.ItemIndex}×{row.ItemCount} "
            + $"加产 {row.BonusItemIndex}×{row.BonusItemCount} rate={row.BonusItemRate}）⇒ result 3");
    }

    // ══════════════════════════════════════════════════════════════
    //  0x4C/03 —— 失败收尾：同一串门 → 双侧清场。原生这一支**不出帧**。
    // ══════════════════════════════════════════════════════════════
    private void HandleMiningFailure(ClientSession session, ReadOnlySpan<byte> frame)
    {
        if (!TryReadMiningCommon(session, frame, out MiningRequest req, out GameObject selfGo, out GameObject targetGo))
        {
            return;
        }

        uint word = session.InterfaceWord;
        if (!MiningProtocol.IsMiningInterfaceBusy(word))
        {
            MiningProtocol.RejectedFrames++;
            _log.Info($"[Mining] session {session.Id}: 03 支 InterfaceWord=0x{word:X8} 不是采矿态 ⇒ 不清场");
            return;
        }

        int myIndex = GetGoInt(selfGo, "MiningIndex");
        if (myIndex is < 0 or > GameObjectProperties.SlotMaxIndex || myIndex != req.Target)
        {
            MiningProtocol.RejectedFrames++;
            _log.Info($"[Mining] session {session.Id}: 03 支 MiningIndex={myIndex} 与对端 {req.Target} 不合 ⇒ 丢弃");
            return;
        }

        // 原生这一支同样要求双侧互指才清场（对端 Index 不指回我 ⇒ 裸 return，不清任何状态）。
        int targetIndex = GetGoInt(targetGo, "MiningIndex");
        if (targetIndex is < 0 or > GameObjectProperties.SlotMaxIndex || targetIndex != req.Self)
        {
            MiningProtocol.RejectedFrames++;
            _log.Info($"[Mining] session {session.Id}: 03 支对端 MiningIndex={targetIndex} 不指回我 ⇒ 丢弃");
            return;
        }

        // `*(obj+5696)` 锁 + `*(obj+5360)`/`*(obj+5192)` 旗标三支（命中即反作弊关会话）⇒ 未建模腿。
        MiningProtocol.UnmodelledLegs++;

        ClearMiningState(session, selfGo, targetGo);
        _log.Info($"[Mining] session {session.Id}: 03 支清场完成（原生此支无客户端回帧）");
    }

    /// <summary>
    /// 三支共用的前置门：帧形 → 自身对象 → 类型/关闭中/换服中 → 自身号自指 → 对端号有界且有在场对象（玩家/怪物/NPC均可）。
    /// 返回 false 时**不出帧**（原生这些支全是裸 <c>return</c>）。
    /// </summary>
    private bool TryReadMiningCommon(ClientSession session, ReadOnlySpan<byte> frame,
        out MiningRequest req, out GameObject selfGo, out GameObject targetGo)
    {
        req = default;
        selfGo = null!;
        targetGo = null!;

        if (!MiningProtocol.TryReadRequest(frame, out int self, out int target, out int index,
                out byte map, out byte stage))
        {
            MiningProtocol.RejectedFrames++;
            _log.Info($"[Mining] session {session.Id}: 帧长 {frame.Length}B < {MiningProtocol.RequestLength}B ⇒ 拒");
            return false;
        }

        req = new MiningRequest(self, target, index, map, stage);

        if (session.Id > GameObjectProperties.SlotMaxIndex
            || _objectTable?.GetUser((int)session.Id) is not { } mine)
        {
            MiningProtocol.RejectedFrames++;
            _log.Info($"[Mining] session {session.Id}: 自身玩家像不可解析 ⇒ 拒");
            return false;
        }

        int type = GetGoInt(mine, "Type");
        if (type is not (1 or 6))
        {
            MiningProtocol.RejectedFrames++;
            _log.Info($"[Mining] session {session.Id}: obj+128 Type={type} 既不是 1 也不是 6 ⇒ 拒");
            return false;
        }

        if ((sbyte)(GetGoInt(mine, "CloseCount") & 0xFF) > 0)
        {
            MiningProtocol.RejectedFrames++;
            _log.Info($"[Mining] session {session.Id}: CloseCount 按 signed char 为正 ⇒ 会话关闭中，拒");
            return false;
        }

        if (GetGoInt(mine, "MapServerMoveQuit") != 0)
        {
            MiningProtocol.RejectedFrames++;
            _log.Info($"[Mining] session {session.Id}: 正在换服（+3432）⇒ 拒");
            return false;
        }

        if (self != session.Id)
        {
            MiningProtocol.RejectedFrames++;
            _log.Info($"[Mining] session {session.Id}: 帧内自身号 {self} 与会话号不合 ⇒ 拒");
            return false;
        }

        if (target > GameObjectProperties.SlotMaxIndex || _objectTable?.GetUser(target) is not { } peer)
        {
            MiningProtocol.RejectedFrames++;
            _log.Info($"[Mining] session {session.Id}: 对端 {target} 没有在场对象 ⇒ 拒");
            return false;
        }

        selfGo = mine;
        targetGo = peer;
        return true;
    }

    /// <summary>
    /// 双侧清场，与原生 <c>LABEL_64</c> 一致：<c>InterfaceWord</c> 低字整段归零、双侧
    /// <c>MiningStage=0 / MiningIndex=-1</c>，对端另清 <c>+252</c>。
    /// </summary>
    private void ClearMiningState(ClientSession session, GameObject selfGo, GameObject targetGo)
    {
        // 原生 LABEL_64 只写 `v5[291] &= 0xFFFF0000` —— 即**发起方自己**的界面字低字归零，
        // 对端只被清 +252/+2124/+2128。⇒ 不做会话扫描，也不越权改对端界面态。
        session.InterfaceWord &= 0xFFFF0000u;
        selfGo.TrySet("MiningStage", MiningProtocol.IdleMiningStage);
        selfGo.TrySet("MiningIndex", MiningProtocol.IdleMiningIndex);
        targetGo.TrySet("MiningStage", MiningProtocol.IdleMiningStage);
        targetGo.TrySet("MiningIndex", MiningProtocol.IdleMiningIndex);
        targetGo.TrySet("GroundItemOwner", 0);   // 原生 +252；本仓该字段的既有语义见 GameObjectProperties
    }

    /// <summary>
    /// 给物腿 = 原生 <c>sub_1403BD2B0</c>（SuccessRecv 的主产与加产各调一次）。22 参逐项抄来的四条：
    /// ① 目的地 <c>235</c>（背包直投）；② **数量走 a7 = 落格耐久字节 <c>DG[39]</c>**（不是 a19/slot+184：
    /// 原生这两处传 0），可堆叠物品按表 <c>+512 ItemOverlap</c> 整包拆分；③ 末参 <c>a22 = 8</c>
    /// （DropType，怪物掉落是 30、ItemCoint 是 0 ⇒ 按调用者取）；④ a11 owner = **发起者自己的会话号**
    /// （不是 <c>-1</c>，与 ItemCoint 那支相反）。
    ///
    /// <para><b>两处已登记偏差</b>（不静默）：
    /// ① 原生在整数倍时**无条件再补发一次**（<c>count % overlap == 0</c> 也发 ⇒ 多造一件耐久现算的物），
    ///    本仓不伪造这件额外物，零头为 0 就停；
    /// ② 本仓每会话只允许一个在途 07；整批进入既有队列，由匹配的 DS 回程逐件续发。
    ///    超过队列上限或断线仍可能整批拒收并告警；本支尚无奖励持久化补偿。</para>
    /// </summary>
    private void GrantMiningProduct(ClientSession session, int itemIndex, int count)
    {
        if (count <= 0 || itemIndex <= 0 || itemIndex > ItemTable.ItemIndexMax
            || _itemTable.Find((ushort)itemIndex) is not { } entry)
        {
            MiningProtocol.UnmodelledLegs++;
            _log.Warn($"[Mining] session {session.Id}: 给物不合 item={itemIndex} count={count} ⇒ 不造物");
            return;
        }

        int stackMax = entry.ItemOverlap;
        long required = stackMax > 0 ? ((long)count + stackMax - 1) / stackMax : count;
        if (required > ItemSerialRequests.BatchCapacity)
        {
            _log.Warn($"[Mining] session {session.Id}: 造物批次超限 item={itemIndex} count={count} packets={required}");
            return;
        }

        var drops = new List<ItemSerialProtocol.Drop>((int)required);
        for (int remaining = count; remaining > 0;)
        {
            int quantity = stackMax > 0 ? Math.Min(remaining, stackMax) : 0;
            drops.Add(new ItemSerialProtocol.Drop(
                itemIndex, 0, 0, 0, 0, 0,
                ItemSerialProtocol.InventoryDestination, 0, 0, (int)session.Id, MiningProtocol.ProductDropType,
                Durability: quantity, SpecialOption: 0xFF));
            remaining -= stackMax > 0 ? quantity : 1;
        }

        // The 07 protocol has no nonce. Admit the complete product batch, keep one
        // request on the wire, and let verified DS replies advance the existing queue.
        // A bonus batch may queue behind the main product without losing its items.
        if (!_upstreams.TryGetValue("DataServer", out var ds) || !ds.Connected
            || !_itemSerialRequests.TryBeginBatch(session, drops, _itemTable,
                unchecked((uint)Environment.TickCount64), out var first))
        {
            _log.Warn($"[Mining] session {session.Id}: 造物批次未受理（DS 断线/队列满/不确定）item={itemIndex} count={count}");
            return;
        }
        if (first is not null) { SendNextItemSerial(session, first); }
        MiningProtocol.GrantedItems += drops.Count;
    }

    private void RejectMining(ClientSession session, MiningRequest req, int code, string reason)
    {
        MiningProtocol.RejectedFrames++;
        _log.Info($"[Mining] session {session.Id}: {reason} ⇒ 00 回帧结果码 {code}");
        _ = SendToClientAsync(session, MiningProtocol.BuildStartReply(
            req.Self, req.Target, req.Index, req.Map, req.Stage, 0, code));
    }

    /// <summary>请求公共字段（原生三支读的都是这五个）。</summary>
    private readonly record struct MiningRequest(int Self, int Target, int Index, byte Map, byte Stage);
}
