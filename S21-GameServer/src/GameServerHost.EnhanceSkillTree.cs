namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    /// <summary>
    /// S21 <b>强化技能树装载回帧</b> —— 原版 <c>CEnhanceSkillTree::DGEnhanceSkillTreeRecv</c>
    /// （<c>sub_14028F1A0</c>，185 行伪码）。
    ///
    /// <para><b>★ 这是 <c>EnhancePassivePoints</c> 的唯一生产者</b>（G-06/20/26 ③ 的收口点）：
    /// 此前本仓只在台架里手工赋值 ⇒ 生产上点数恒 0、0x7E/05 恒判「点数不足」。</para>
    ///
    /// <para><b>门序（逐行照抄）</b>：会话号 ≥ 0x6590 ⇒ <c>[DGEnhanceSkillTreeRecv] Index Overflow</c>；
    /// 四段会话校验（<c>obj+24 != 0</c> ∧ 账号非空且与 <c>obj+131</c> 相等 ∧ <c>obj+8 != -1</c> ∧
    /// 句柄 <c>-2</c> 通配或相等）不过 ⇒ <c>[DGEnhanceSkillTreeRecv] Invalid Account</c> + <c>[CloseClient]</c>
    /// （本仓沿用既有 <c>DropSession</c> 口径）；<b>然后是一次性门 <c>obj[1092]</c></b> ——
    /// 已装载过就直接返回，<b>不重载、不刷新点数</b>。</para>
    ///
    /// <para><b>装载内容</b>：<c>obj+4372</c> = <c>raw+44</c> 的点数池；<c>obj+4376</c> 的 120 槽强化数组
    /// 与 <c>obj+4384</c> 的 40 槽被动数组，各按 <c>raw+48</c> / <c>raw+528</c> 的 4B 记录逐槽落值；
    /// 收尾三段 = <c>sub_1404018B0</c>（<c>+228</c> 旗重建，本仓有等价物）+ <c>sub_14028EBC0</c> +
    /// <c>sub_14028EE90</c>。</para>
    ///
    /// <para><b>★ 未取证边界（不伪造）</b>：① 原版逐槽先调 <c>sub_140464BA0</c> / <c>sub_140464EB0</c>
    /// （<c>CSkillManager::AddEnhanceSkill</c> / <c>AddEnhancePassiveSkill</c>：等级/能量/领导力三门前置校验
    /// + 32B 槽写），本仓只落 <c>{SkillIndex, Level, Group}</c> 三个已证字段，槽的
    /// <c>MatchIndex</c>/<c>DefinitionMarker</c> 保持初值；② 收尾后两段 <c>sub_14028EBC0</c> /
    /// <c>sub_14028EE90</c> 未建模，只登记。</para>
    /// </summary>
    private void HandleEnhanceSkillTreeReply(ReadOnlySpan<byte> packet)
    {
        if (!EnhanceSkillTreeProtocol.TryParseReply(packet, out EnhanceSkillTreeProtocol.Reply reply))
        {
            _log.Warn($"[EnhanceTree] DG frame lacks enhance-tree fields ({packet.Length}B)");
            return;
        }

        if (reply.Session >= EnhanceSkillTreeProtocol.SessionCeiling)
        {
            _log.Warn($"[EnhanceTree] [DGEnhanceSkillTreeRecv] Index Overflow session={reply.Session}");
            return;
        }

        if (_clientListener is null
            || !_clientListener.TryGetSession(reply.Session, out ClientSession? session)
            || session is null)
        {
            _log.Warn($"[EnhanceTree] [DGEnhanceSkillTreeRecv] Invalid Account [{reply.Session}]({reply.Account})" +
                "（会话表无此槽）");
            return;
        }

        if (!ItemCointFlow.IsReplySessionValid(
                reply.Session, reply.Account, reply.Handle,
                session.AccountId ?? string.Empty, session.SessionToken))
        {
            _log.Warn($"[EnhanceTree] session {session.Id}: [DGEnhanceSkillTreeRecv] Invalid Account " +
                $"({reply.Account}) handle={reply.Handle} token={session.SessionToken} → closing client");
            _clientListener.DropSession(session);
            return;
        }

        // 原版一次性门 obj[1092]：已装载 ⇒ 直接返回（点数不刷新、槽不重载）。
        if (session.EnhanceSkillTreeLoaded)
        {
            _log.Info($"[EnhanceTree] session {session.Id}: 已装载过（原版 obj+4368 一次性门）⇒ 忽略重发");
            return;
        }

        session.EnhanceSkillTreeLoaded = true;
        session.EnhancePassivePoints = reply.Points;

        int enhanceWritten = 0;
        int enhanceSkipped = 0;
        GameObjectEnhanceSkillSlot[] enhance = _objectTable?.GetUser(session.Id)?.EnhanceSlots ?? [];
        for (int i = 0; i < enhance.Length && i < reply.Enhance.Count; ++i)
        {
            if (ApplyRecord(enhance, i, reply.Enhance[i], isPassive: false))
            {
                ++enhanceWritten;
            }
            else if (!reply.Enhance[i].IsEmpty)
            {
                ++enhanceSkipped;
            }
        }

        int passiveWritten = 0;
        int passiveSkipped = 0;
        GameObjectEnhanceSkillSlot[] passive = session.PassiveSkillSlots;
        for (int i = 0; i < passive.Length && i < reply.Passive.Count; ++i)
        {
            if (ApplyRecord(passive, i, reply.Passive[i], isPassive: true))
            {
                ++passiveWritten;
            }
            else if (!reply.Passive[i].IsEmpty)
            {
                ++passiveSkipped;
            }
        }

        // 收尾①：+228 有效旗重建（原版 sub_1404018B0，本仓等价物）。
        if (session.Inventory is { } inventory)
        {
            InventoryLedger.RebuildEquipmentOccupiedFlags(inventory);
        }

        _log.Info($"[EnhanceTree] session {session.Id}: points={reply.Points} " +
            $"enhance={enhanceWritten}/{enhance.Length}（拒 {enhanceSkipped}）" +
            $"passive={passiveWritten}/{passive.Length}（拒 {passiveSkipped}）" +
            "（收尾 sub_14028EBC0 / sub_14028EE90 未建模，登记）");
    }

    /// <summary>
    /// 把一条 4B 记录落到第 <paramref name="index"/> 槽 —— 原版 <c>sub_14028F1A0</c> 的内层三步：
    /// ① 空记录 ⇒ 还原成空槽形态（原版先整片重置，再按记录落值）；
    /// ② 去重门 <c>sub_140465260</c>（<c>#5 GetSkill error</c>）—— 树里已有同技能同组 ⇒ 拒写；
    /// ③ 槽写 <c>sub_14045D970</c>（含「已占用槽只接受 key ≥ 300」覆盖门）。
    /// </summary>
    private static bool ApplyRecord(
        GameObjectEnhanceSkillSlot[] slots, int index, EnhanceSkillTreeProtocol.Record record, bool isPassive)
    {
        if (record.IsEmpty)
        {
            slots[index] = EnhanceSkillSlotWriter.EmptySlot;
            return false;
        }

        // 原版两个数组的「已登记」判据同形（marker != 0xFFFF ∨ 大师头有效），探针共用同一个。
        EnhanceSkillPassiveProtocol.MasterHeaderProbe probe =
            GameObjectMasterSkillTable.IsValidPassiveMasterHeader;
        if (EnhanceSkillSlotWriter.AlreadyPresent(slots, record.SkillIndex, record.Group, probe))
        {
            return false;
        }

        // ★ 装载路径的定义标记恒为 0xFFFF —— 原版两处调用都是
        //   `sub_14045D970(slot, key, class, level, group, 0xFFFF)`，最后一个实参就是槽 +16。
        slots[index] = EnhanceSkillSlotWriter.Write(
            slots[index], record.SkillIndex, record.Level, record.Group,
            definitionMarker: GameObjectEnhanceSkillSlot.DefinitionFree,
            mappedIndex: null, out bool written);
        return written;
    }

    /// <summary>
    /// ★ <b>0x7E 01 —— 强化主树加点</b>（原版 <c>sub_14028DD50</c>）。
    ///
    /// <para>门序：特性开关 → 五重门 → 200ms 节流（基准先写）→ Class 界 → 224B 表查
    /// （按 Group + Skill + Class）→ 点数门（<c>MinLevel</c> 即每次消耗）→
    /// 已有 120 槽命中的升级腿 / 无槽的“需求链 + 空槽插入”腿 → 扣点 → +228 旗重建 → 19B 回帧。</para>
    ///
    /// <para>★ 已按反汇编落地的部分：<c>+20</c> 消耗/步长、<c>+24</c> 上限、<c>+200..223</c> 三组需求、
    /// 19B/11B 两帧、已有槽的 <c>sub_14028D1C0</c> 基础技能同步、无槽的 AddEnhanceSkill 四道需求门。
    /// ⚠ 登记：① <c>sub_140465260</c> 的 <c>qword_14482EE58</c> 职业重映射表未建模（按自号匹配）；
    /// ② <c>sub_1404018B0</c> 以 +228 旗重建等价；③ <c>sub_1404850D0</c> 通知未建模只登记；
    /// ④ 关联扫描的 <c>+1008</c> 3B 索引图按权威 82 槽数组等价实现。</para>
    /// </summary>
    internal void HandleMainTreeAdd(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (!_config.EnhancePassiveEnabled)
        {
            return;
        }

        if (!session.CanActInGame())
        {
            _log.Warn($"[MainTree] session {session.Id}: 0x7E 01 rejected by the five-gate guard");
            return;
        }

        if (session.Attributes is not { } attrs)
        {
            _log.Warn($"[MainTree] session {session.Id}: 0x7E 01 without attributes ⇒ dropped");
            return;
        }

        // ★ 2026-11-03（原生 `sub_14003DB20`）：**强化树可用性总门**（六道，逐行见 EnhanceSkillTreeGate）。
        //   本仓此前只有自造的 `EnhancePassiveEnabled` ⇒ 部署件把 `EnhanceSkillTree`/`MasterSkillTree`
        //   置 0 也照样能加点。缺省 1/1/400 ⇒ 与本轮之前行为一致（当前部署恰好满足所有门）。
        if (!EnhanceSkillTreeGate.CanUse(_config, attrs))
        {
            _log.Info(
                $"[MainTree] session {session.Id}: 0x7E 01 未过强化树总门" +
                $"（EnhanceSkillTree={_config.EnhanceSkillTree} · MasterSkillTree={_config.MasterSkillTree} · " +
                $"Level={attrs.Level}/{EnhanceSkillTreeGate.RequiredLevel} · " +
                $"ChangeUp={attrs.ChangeUp}/{EnhanceSkillTreeGate.RequiredChangeUp} · " +
                $"MasterLevel={attrs.MasterLevel}/{_config.MasterSkillTreeMaxLevel}）⇒ 静默丢弃（原生 sub_14003DB20 同形）");
            return;
        }

        uint now = (uint)Environment.TickCount;
        if (now - session.PassiveCooldownTick < EnhanceSkillPassiveProtocol.RateLimitMilliseconds)
        {
            return;
        }

        // 原版 0x14028ddbe 先写节流基准，再做后续校验。
        session.PassiveCooldownTick = now;

        if (!EnhanceSkillMainTreeProtocol.TryParse(packet, out byte group, out ushort skill))
        {
            _log.Warn($"[MainTree] session {session.Id}: frame too short ({packet.Length}B) ⇒ dropped");
            return;
        }

        ushort cls = session.SessionClass;
        if (cls > EnhanceSkillPassiveProtocol.MaxSessionClass)
        {
            _log.Warn($"[MainTree] session {session.Id}: Dont Have Info [Group:{group}][Skill:{skill}][Class:{cls}]");
            return;
        }

        if (!GameObjectEnhanceSkillTable.TryGet(skill, cls, group,
                out GameObjectEnhanceSkillTable.Definition record))
        {
            _log.Warn($"[MainTree] session {session.Id}: Dont Have Info [Group:{group}][Skill:{skill}][Class:{cls}]");
            SendMainTreeReply(session, EnhanceSkillMainTreeProtocol.ResultInvalid, record: null, level: 0);
            return;
        }

        if (session.EnhancePassivePoints < record.MinLevel)
        {
            SendMainTreeReply(session, EnhanceSkillMainTreeProtocol.ResultPointsInsufficient, record, 0);
            return;
        }

        GameObject? obj = _objectTable?.GetUser(session.Id);
        GameObjectEnhanceSkillSlot[] enhance = obj?.EnhanceSlots ?? [];
        if (enhance.Length == 0)
        {
            SendMainTreeReply(session, EnhanceSkillMainTreeProtocol.ResultInvalid, record, 0);
            return;
        }

        EnhanceSkillPassiveProtocol.MasterHeaderProbe probe =
            GameObjectMasterSkillTable.IsValidPassiveMasterHeader;

        int existing = EnhanceSkillPassiveProtocol.FindSlot(enhance, record.SkillIndex, record.Group, probe);
        if (existing >= 0)
        {
            GameObjectEnhanceSkillSlot slot = enhance[existing];
            if (slot.Level + 1 >= record.MaxLevel)
            {
                SendMainTreeReply(session, EnhanceSkillMainTreeProtocol.ResultInvalid, record, 0);
                return;
            }

            // sub_14028D1C0：基础技能存在时先同步其等级；不存在 ⇒ 直接放行。
            ObjectSkillList? skills = session.Skills;
            if (skills is not null
                && skills.FindSlotIndex(record.SkillIndex) >= 0
                && !skills.TrySetLevel(record.SkillIndex, slot.Level))
            {
                SendMainTreeReply(session, EnhanceSkillMainTreeProtocol.ResultInvalid, record, 0);
                return;
            }

            int newLevel = record.MinLevel + slot.Level;
            enhance[existing] = EnhanceSkillSlotWriter.Write(
                slot, record.SkillIndex, newLevel, record.Group,
                definitionMarker: GameObjectEnhanceSkillSlot.DefinitionFree,
                mappedIndex: null, out bool written);
            if (!written)
            {
                SendMainTreeReply(session, EnhanceSkillMainTreeProtocol.ResultInvalid, record, 0);
                return;
            }

            session.EnhancePassivePoints -= record.MinLevel;
            RebuildEnhanceFlags(session);
            SendMainTreeReply(session, EnhanceSkillMainTreeProtocol.ResultSuccess, record,
                enhance[existing].Level + 1);
            _log.Info($"[MainTree] session {session.Id}: skill={record.SkillIndex} 升级 ⇒ Lv{enhance[existing].Level + 1}，" +
                $"余点 {session.EnhancePassivePoints}");
            return;
        }

        // 无槽：三条 RequireSkill 依次找 120 强化槽 / 120 大师槽 / 82 基础技能槽，等级+1 ≥ 需求点。
        for (int i = 0; i < 3; i++)
        {
            int required = record.RequireSkills[i];
            if (required == 0)
            {
                continue;
            }

            int need = record.Color != 3 ? record.RequireSkillPoints[i] : 10;
            int level = FindRequirementLevel(session, obj, enhance, required, record.Group);
            if (level < 0 || level + 1 < need)
            {
                SendMainTreeReply(session, EnhanceSkillMainTreeProtocol.ResultInvalid, record, 0);
                return;
            }
        }

        // sub_140464BA0 的四道需求门（玩家态恒开）。
        if (session.Skills is { } gateSkills
            && !gateSkills.MeetsRequirements(record.SkillIndex, attrs, ReadSkillRecordField))
        {
            SendMainTreeReply(session, EnhanceSkillMainTreeProtocol.ResultInvalid, record, 0);
            return;
        }

        int empty = EnhanceSkillPassiveProtocol.FindInsertIndex(enhance, probe);
        if (empty < 0)
        {
            SendMainTreeReply(session, EnhanceSkillMainTreeProtocol.ResultInvalid, record, 0);
            return;
        }

        enhance[empty] = EnhanceSkillSlotWriter.Write(
            enhance[empty], record.SkillIndex, record.MinLevel - 1, record.Group,
            definitionMarker: GameObjectEnhanceSkillSlot.DefinitionFree,
            mappedIndex: null, out bool inserted);
        if (!inserted)
        {
            SendMainTreeReply(session, EnhanceSkillMainTreeProtocol.ResultInvalid, record, 0);
            return;
        }

        // 无 RequireSkill1 或 Color==3 ⇒ 再落基础技能 82 槽（原版不检查返回值）。
        if (record.RequireSkills[0] != 0 || record.Color == 3)
        {
            _ = session.Skills?.TryAdd(record.SkillIndex, record.MinLevel - 1,
                attrs, ReadSkillRecordField);
        }

        // RequireSkill1 非 0 时先发 11B 关联帧（原版 LABEL_39，扣点之前）。
        if (record.RequireSkills[0] != 0)
        {
            int relatedSlot = session.Skills?.FindSlotIndex(record.RequireSkills[0]) ?? -1;
            if (relatedSlot >= 0x52)
            {
                relatedSlot = -1;
            }

            _ = SendToClientAsync(session,
                EnhanceSkillMainTreeProtocol.BuildRelatedNotify(relatedSlot, (ushort)record.SkillIndex));
        }

        session.EnhancePassivePoints -= record.MinLevel;
        RebuildEnhanceFlags(session);
        SendMainTreeReply(session, EnhanceSkillMainTreeProtocol.ResultSuccess, record,
            enhance[empty].Level + 1);
        _log.Info($"[MainTree] session {session.Id}: skill={record.SkillIndex} 新学 ⇒ Lv{enhance[empty].Level + 1}，" +
            $"余点 {session.EnhancePassivePoints}");
    }

    private int FindRequirementLevel(
        ClientSession session, GameObject? obj, GameObjectEnhanceSkillSlot[] enhance,
        int required, int group)
    {
        EnhanceSkillPassiveProtocol.MasterHeaderProbe probe =
            GameObjectMasterSkillTable.IsValidPassiveMasterHeader;
        // 原码 0x14028de6f：强化槽查用记录自身 Group（不是 -1 通配）；大师/基础两容器无组参数。
        int enhanceSlot = EnhanceSkillPassiveProtocol.FindSlot(enhance, required, group, probe);
        if (enhanceSlot >= 0)
        {
            return enhance[enhanceSlot].Level;
        }

        if (obj is not null && obj.TryFindMasterSkillSlot(required, out GameObjectMasterSkillSlot master))
        {
            return master.Level;
        }

        return session.Skills?.TryGetLevel(required, out int level) == true ? level : -1;
    }

    private void SendMainTreeReply(
        ClientSession session, byte result, GameObjectEnhanceSkillTable.Definition? record,
        int level)
    {
        ushort points = (ushort)Math.Clamp(session.EnhancePassivePoints, 0, ushort.MaxValue);
        byte group = (byte)(record?.Group ?? 0);
        ushort index = (ushort)Math.Clamp(record?.Index ?? 0, 0, ushort.MaxValue);
        uint valueBits = 0;
        uint nextBits = 0;
        byte replyLevel = 0;
        if (result == EnhanceSkillMainTreeProtocol.ResultSuccess && record is not null)
        {
            replyLevel = (byte)Math.Clamp(level, 0, byte.MaxValue);
            valueBits = EnhanceSkillMainTreeProtocol.ValueBits(record, replyLevel);
            nextBits = EnhanceSkillMainTreeProtocol.ValueBits(record, replyLevel + 1);
        }

        _ = SendToClientAsync(session, EnhanceSkillMainTreeProtocol.BuildReply(
            result, points, group, replyLevel, index, valueBits, nextBits));
        // 原版 sub_14028E230/sub_14028DD50 成功支在回帧后调 sub_1404850D0 刷新 82 槽技能表。
        if (result == EnhanceSkillMainTreeProtocol.ResultSuccess && session.Skills is { } skills)
        {
            _ = SendToClientAsync(session, skills.BuildClientFrame());
        }
    }

    private static void RebuildEnhanceFlags(ClientSession session)
    {
        if (session.Inventory is { } inventory)
        {
            InventoryLedger.RebuildEquipmentOccupiedFlags(inventory);
        }
    }

    /// <summary>台架探针：会话对象的 120 强化技能槽（原版 <c>obj+4376</c>）。</summary>
    internal GameObjectEnhanceSkillSlot[] EnhanceSlotsForTest(ClientSession session) =>
        _objectTable?.GetUser(session.Id)?.EnhanceSlots ?? [];

}
