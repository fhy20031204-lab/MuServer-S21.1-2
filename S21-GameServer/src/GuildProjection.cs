using System.Collections.Concurrent;

namespace MuServer.GameServer;

/// <summary>
/// GS 侧公会投影（guild projection）—— 复刻原版 GS 进程内的公会对象层
/// （<c>+700</c> 公会号 · <c>+704</c> 公会对象指针 · <c>+1164</c> 状态字 · <c>+796</c> 待定对端 ·
/// <c>+1368</c> bit0 允许入会旗），使 <see cref="GuildProtocol"/> 的 15 个 CG 码能**针对真实公会状态**
/// 求值，而不是恒落「无公会」世界同态失败支（<c>E2 04</c>/<c>B1 00</c>/<c>E1 16</c>）。
///
/// <para><b>为什么是 GS 本地投影而不是直接读 <c>GuildRegistry</c></b>：
/// <c>MuServer.GameServer.csproj</c> 只引用 <c>Common/Protocol</c>，**不引用 DataServer**（两者是独立进程/程序集）。
/// 原版 GS  likewise 自持公会对象（<c>+704</c>），由 DS '0x38' 回包在登录/建会/加员时置位。
/// 本类即该「GS 自持层」：协调器把 DS→GS 的公会帧灌进 <see cref="UpsertGuild"/>/<see cref="BindPlayer"/>，
/// 把 <see cref="EvaluateJoin"/> 的裁决接回 <c>GameServerHost.HandleGuildJoinRequest</c>（接线规格见实装档）。</para>
///
/// <para><b>一手判据（JOIN 0x50 = <c>sub_140364770</c>，逐支已核）</b>：判定序与 <c>C1 04 E2 ⟨sub⟩</c> 常量——
/// <code>
/// sub 00  忙标志（自/对端 +1164 低 2 位）或 对端 +1368 bit0 == 0（不收申请）
/// sub 04  对端无公会（+700==0） 或 对端非会长（strcmp(公会 +47 会长名, 对端 +142 角色名) != 0）
/// sub 05  申请人已有公会（+700 &gt; 0）
/// sub 06  公会「满/关闭」旗（公会对象 +1433 != 0）
/// sub A4  职业排除门（((class@+358 − 92) &amp; 0xFFFB) == 0 ⇒ 排除）
/// sub 07  申请人等级（+184）&lt; 最低入会等级配置（dword_1444D458C）
/// sub 02  名额已满（公会 +46 现员数 &gt;= sub_140363F40 上限，硬顶 80）
/// sub A1  （gens 门开 dword_1444D4A0C）对端 gens(+2376) == 0
/// sub A3  申请人 gens(+2376) == 0
/// sub A2  申请人 gens != 对端 gens
/// 成功     双侧 +1164 置 0x101 待定 · +796 互指 · 向**对端（会长）**发 C1 05 96 ⟨申请人 idx 大端⟩
/// </code>
/// 常量换算（Python 双向核）：14812353=<c>0x00E204C1</c> · 81921217=<c>0x04E204C1</c> ·
/// 98698433=<c>0x05E204C1</c> · 115475649=<c>0x06E204C1</c> · 48366785=<c>0x02E204C1</c> ·
/// 132252865=<c>0x07E204C1</c> · −1528691519=<c>0xA4E204C1</c> · −1579023167=<c>0xA1E204C1</c> ·
/// −1562245951=<c>0xA2E204C1</c> · −1545468735=<c>0xA3E204C1</c>。</para>
///
/// <para><b>RESULT 0x51 = <c>sub_140364A40</c></b>（会长答复）：复合前置 = 双侧 <c>+1164</c> 低 2 位非 0
/// 且高 10 位 == <c>0x100</c>（入会待定态）；不满足 ⇒ **静默**（实码无 else 支）。
/// 答复字节 @3 == 0（拒）或申请人不收 ⇒ <c>E2 00</c>；接受 ⇒ 复跑 JOIN 后段同一判定序
/// （04/05/06/07/02/gens），过则 <c>sub_140369D40</c> 加员 + DS '0x38' 帧标签 <c>00 32 E0</c> 落库 + 清双侧待定态。</para>
///
/// <para><b>⚠ 实装边界（诚实登记，默认 OFF）</b>：</para>
/// <list type="bullet">
/// <item><see cref="Enabled"/> 默认 <c>false</c> ⇒ 所有 <c>Evaluate*</c> 返回 <see cref="GuildOpOutcome.NotProjected"/>，
/// 调用方保持既有「世界同态忠实」失败支（<c>E2 04</c> 等），在收到并验证 DS 0x36 全量快照后由宿主置真。</item>
/// <item>LIST 0x52（<c>sub_140364D80</c>，<c>C2 ⟨len⟩ E5 01</c> + 每员 13B）帧布局已逐行取证
/// （2026-10-29）⇒ 生产路径由宿主直接调 <see cref="GuildProtocol.BuildGuildList"/> 组帧；
/// <see cref="EvaluateList"/> 仅保留「有公会/无公会」裁决面，不再承载帧。</item>
/// <item>联盟/敌对族（E1/E2/E5/E6/E9）DS 半边 op 0/230/235 **未实装**（06a §三-2）⇒ 仅记
/// <see cref="GuildProjectionCounters.UnionDeferred"/>，不伪造 <c>G_Union/G_Rival</c> 写入。</item>
/// <item>最低入会等级（<c>dword_1444D458C</c>）与 gens 门开关（<c>dword_1444D4A0C</c>）的**运行期值未取证**
/// ⇒ <see cref="GuildProjectionConfig"/> 取保守默认（MinLevel=0 不设门 · GensEnabled=false 跳过），注释写死待证。</item>
/// <item>名额上限公式 <c>sub_140363F40</c>（按会长等级/领导力）未逐支复刻 ⇒ 取硬顶 <b>80</b>
/// （<c>MAX_USER_GUILD</c>，S9.5 <c>GuildClass.h:12</c> 旁证 + 伪码 <c>if (n80 &gt; 80) return 80</c> 硬证）。</item>
/// </list>
///
/// <para><b>线程安全</b>：公会表与玩家绑定各用一把锁（量级 = 数十公会 × 每秒数次，读写锁不划算）；
/// 计数器走 <see cref="System.Threading.Interlocked"/>（同 <c>HeadCensus.cs:25</c> 约定）。tick 线程与协议线程共用一个实例。</para>
/// </summary>
internal sealed class GuildProjection
{
    private readonly object _guildSync = new();
    private readonly Dictionary<int, GuildEntry> _guildsByNumber = new();
    private readonly Dictionary<string, GuildEntry> _guildsByName = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<ushort, GuildPlayerBinding> _bindings = new();

    /// <summary>★ 默认 <c>false</c>：投影未接线时一切求值返回 <see cref="GuildOpOutcome.NotProjected"/>，
    /// 宿主收到有效 DS 0x36 全量快照后启用。</summary>
    public bool Enabled { get; set; }

    public GuildProjectionConfig Config { get; }

    public GuildProjection(GuildProjectionConfig? config = null)
    {
        Config = config ?? new GuildProjectionConfig();
    }

    // ---- 状态面（供协调器从 DS→GS 公会帧灌注；亦供台架直填） ----

    public int GuildCount { get { lock (_guildSync) return _guildsByNumber.Count; } }
    public int BindingCount => _bindings.Count;

    /// <summary>登记/更新一个公会对象（原版 <c>+704</c> 记录的 GS 本地镜像）。号或名重复 ⇒ 覆盖。</summary>
    internal void UpdateGuildNotice(string guildName, string notice)
    {
        lock (_guildSync)
            if (_guildsByName.TryGetValue(guildName, out var guild)) guild.Notice = notice;
    }

    public void UpsertGuild(GuildEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        int clearedUnionRefs = 0;
        bool preempted = false;
        lock (_guildSync)
        {
            GuildEntry? displaced = null;
            if (_guildsByNumber.TryGetValue(entry.Number, out GuildEntry? oldNumber)
                && !string.Equals(oldNumber.Name, entry.Name, StringComparison.OrdinalIgnoreCase))
            {
                _guildsByName.Remove(oldNumber.Name);
                displaced = oldNumber;          // 号不变、名被换 ⇒ 旧对象整体退场
            }
            if (_guildsByName.TryGetValue(entry.Name, out GuildEntry? oldName)
                && oldName.Number != entry.Number)
            {
                _guildsByNumber.Remove(oldName.Number);
                preempted = true;
                displaced = ReferenceEquals(displaced, oldName) ? displaced : oldName;
            }

            // ★ 被挤掉的公会对象必须连它的联盟反向引用一起清。旧写法只摘两张索引 ⇒
            //   别的公会里 `Union == 被挤号` 的后指、以及它自己 `UnionMemberNumbers` 里点到的
            //   那些公会，全部指向一个已经查不到的号：读出来是「有联盟但对端不存在」，
            //   成员绑定（obj+700）也仍按旧号求值。默认配置（Enabled=false）下不触发，
            //   但接真 SQL / 多 GS 后这条就是悬空引用（总账 G-57①）。
            if (displaced is not null)
                clearedUnionRefs = ClearUnionReferences(displaced.Number);

            _guildsByNumber[entry.Number] = entry;
            if (entry.Name.Length > 0)
            {
                _guildsByName[entry.Name] = entry;
            }
        }
        if (preempted) GuildProjectionCounters.NamePreempted();
        if (clearedUnionRefs > 0) GuildProjectionCounters.AddUnionRefsCleared(clearedUnionRefs);
    }

    /// <summary>清掉一切指向 <paramref name="goneNumber"/> 的联盟引用，返回清了几处（须持 <c>_guildSync</c>）。</summary>
    private int ClearUnionReferences(int goneNumber)
    {
        int cleared = 0;
        foreach (GuildEntry other in _guildsByNumber.Values)
        {
            if (other.Number == goneNumber) continue;
            if (other.Union == goneNumber)
            {
                other.Union = 0;
                other.UnionName = string.Empty;
                cleared++;
            }
            if (other.UnionMemberNumbers is { Count: > 0 } set && set.Contains(goneNumber))
            {
                set.Remove(goneNumber);
                if (set.Count <= 1)
                {
                    other.Union = 0;
                    other.UnionName = string.Empty;
                }
                cleared++;
            }
        }
        return cleared;
    }

    /// <summary>Apply relation-list snapshot from DS; the reply's guild is the authoritative leader/target.</summary>
    public bool ApplyRelationSnapshot(int guildNumber, byte type, IReadOnlyList<int> relatedNumbers)
    {
        lock (_guildSync)
        {
            if (!_guildsByNumber.TryGetValue(guildNumber, out GuildEntry? guild)) return false;
            if (type == 1)
            {
                var currentMembers = new HashSet<int>(relatedNumbers);
                if (!currentMembers.Contains(guildNumber)) currentMembers.Add(guildNumber);
                // A complete DS relation snapshot is authoritative. Detach cached
                // guilds formerly attached to this leader but absent from its new list.
                foreach (int staleNumber in guild.UnionMemberNumbers)
                    if (!currentMembers.Contains(staleNumber)
                        && _guildsByNumber.TryGetValue(staleNumber, out GuildEntry? stale)
                        && stale.Union == guildNumber)
                    {
                        stale.Union = 0;
                        stale.UnionName = string.Empty;
                    }
                guild.UnionMemberNumbers = currentMembers;
                guild.UnionMembersComplete = true;
                guild.Union = currentMembers.Count > 1 ? guildNumber : 0;
                foreach (int number in relatedNumbers)
                    if (_guildsByNumber.TryGetValue(number, out GuildEntry? member))
                    {
                        member.Union = guildNumber == number ? (relatedNumbers.Count > 1 ? guildNumber : 0) : guildNumber;
                        member.UnionName = guild.Name;
                    }
            }
            else if (type == 2)
            {
                guild.Rival = relatedNumbers.Count == 0 ? 0 : relatedNumbers[0];
            }
            else return false;
            return true;
        }
    }

    public bool ApplyRelationWrite(byte type, int numberA, int numberB, string nameA, string nameB)
    {
        lock (_guildSync)
        {
            if (!_guildsByNumber.TryGetValue(numberA, out GuildEntry? a)
                || !_guildsByNumber.TryGetValue(numberB, out GuildEntry? b)
                || !string.Equals(a.Name, nameA, StringComparison.Ordinal)
                || !string.Equals(b.Name, nameB, StringComparison.Ordinal)) return false;
            if (type == 1)
            {
                if (a.Union != 0 || a.Rival != 0 || (b.Union != 0 && b.Union != b.Number)) return false;
                bool bWasStandalone = b.Union == 0;
                b.Union = b.Number;
                a.Union = b.Number;
                if (b.UnionMembersComplete)
                {
                    b.UnionMemberNumbers.Add(a.Number);
                }
                else if (bWasStandalone)
                {
                    // A standalone guild becoming leader forms a fully known pair.
                    b.UnionMemberNumbers = new HashSet<int> { b.Number, a.Number };
                    b.UnionMembersComplete = true;
                }
                return true;
            }
            if (type == 2)
            {
                if (a.Rival != 0 || b.Rival != 0
                    || (a.Union != 0 && a.Union != a.Number)
                    || (b.Union != 0 && b.Union != b.Number)) return false;
                a.Rival = b.Number;
                b.Rival = a.Number;
                return true;
            }
            return false;
        }
    }

    public bool ApplyRelationClear(byte type, int selfNumber, int partnerNumber)
    {
        lock (_guildSync)
        {
            if (!_guildsByNumber.TryGetValue(selfNumber, out GuildEntry? self)) return false;
            if (type == 1)
            {
                // DS op 230 type=1 resolves the union leader from self.G_Union;
                // reply [24..27] is only an echo of request[0x14] and may be zero.
                if (self.Union <= 0 || self.Union == self.Number
                    || !_guildsByNumber.TryGetValue(self.Union, out GuildEntry? leader)
                    || leader.Union != leader.Number) return false;
                bool completeTwoGuildUnion = leader.UnionMembersComplete
                    && leader.UnionMemberNumbers.Count == 2
                    && leader.UnionMemberNumbers.Contains(leader.Number)
                    && leader.UnionMemberNumbers.Contains(self.Number);
                leader.UnionMemberNumbers.Remove(self.Number);
                self.Union = 0;
                self.UnionName = string.Empty;
                if (completeTwoGuildUnion)
                {
                    leader.Union = 0;
                    leader.UnionName = string.Empty;
                    leader.UnionMemberNumbers.Clear();
                }
                return true;
            }
            if (type == 2)
            {
                // DS chooses the opponent from self.G_Rival; E6's second dword is
                // an opaque echo and is not the relation authority.
                if (self.Rival <= 0 || !_guildsByNumber.TryGetValue(self.Rival, out GuildEntry? partner)
                    || partner.Rival != self.Number) return false;
                self.Rival = 0;
                partner.Rival = 0;
                return true;
            }
            return false;
        }
    }

    public bool ApplyUnionLeave(string leaderName, string memberName)
    {
        lock (_guildSync)
        {
            if (!_guildsByName.TryGetValue(leaderName, out GuildEntry? leader)
                || !_guildsByName.TryGetValue(memberName, out GuildEntry? member)
                || leader.Number == member.Number || leader.Union != leader.Number
                || member.Union != leader.Number) return false;
            member.Union = 0;
            return true;
        }
    }

    /// <summary>
    /// ★ E8 关系变更通知落地（一手 <c>sub_14035A630</c>，shard_014；台账 §13.7「0xE0/0xE8」行）。
    /// <para>原生两支，先后执行：</para>
    /// <list type="bullet">
    /// <item><b>联盟支</b>（仅 <c>frame[11]==0x10</c>）：按 <c>[16]</c> 查公会，命中 ⇒
    /// <c>+1840</c>(关系版本) 自增、<c>+1832</c>(联盟号) 清 0，并把这个公会返回给宿主
    /// （宿主再按 80 成员槽给在线成员发消息 443 公告 —— 本仓按镜像 <c>Members</c> 等价实现）。</item>
    /// <item><b>无条件支</b>：<c>for i &lt; frame[12]</c> 逐个按 <c>[16+4i]</c> 查公会，
    /// 命中 ⇒ 只 <c>+1840</c> 自增。<c>[16]</c> 在联盟支已自增过一次 ⇒ 该号净 +2，照抄不合并。</item>
    /// </list>
    /// <para>⚠ <c>+1840</c> 的消费者是主循环 <c>sub_14035EB30</c>（case 5）的 C2 0x67 视口推送 +
    /// 29B 联盟信息帧 —— 那半边本仓未复刻 ⇒ 本字段目前只写不读，等推送链接上才有可观察效果。</para>
    /// <param name="legFlag">帧[11]：0x10 = 联盟族（清联盟），其余值只走无条件支（原生同判据）。</param>
    /// <param name="numbers">帧[16+4i] 的编号表（宿主已按帧长截断）。</param>
    /// <returns>联盟支实际清了联盟号的公会；未命中或非联盟支 ⇒ null。</returns>
    /// </summary>
    public GuildEntry? ApplyRelationNotification(byte legFlag, IReadOnlyList<int> numbers)
    {
        GuildEntry? undone = null;
        lock (_guildSync)
        {
            if (legFlag == 0x10 && numbers.Count > 0
                && _guildsByNumber.TryGetValue(numbers[0], out GuildEntry? cleared))
            {
                cleared.RelationVersion++;
                cleared.Union = 0;
                cleared.UnionName = string.Empty;
                undone = cleared;
            }
            for (int i = 0; i < numbers.Count; i++)
            {
                if (_guildsByNumber.TryGetValue(numbers[i], out GuildEntry? guild)) guild.RelationVersion++;
            }
        }
        return undone;
    }

    public bool TryGetGuildByNumber(int number, out GuildEntry entry)
    {
        lock (_guildSync)
        {
            return _guildsByNumber.TryGetValue(number, out entry!);
        }
    }

    public bool TryGetGuildByName(string name, out GuildEntry entry)
    {
        lock (_guildSync)
        {
            return _guildsByName.TryGetValue(name, out entry!);
        }
    }

    public bool RemoveGuild(int number)
    {
        lock (_guildSync)
        {
            if (!_guildsByNumber.Remove(number, out GuildEntry? entry))
            {
                return false;
            }

            if (entry is not null && entry.Name.Length > 0)
            {
                _guildsByName.Remove(entry.Name);
            }
            foreach (var binding in _bindings)
                if (binding.Value.GuildNumber == number) UnbindPlayerFromGuild(binding.Key, number);

            return true;
        }
    }

    /// <summary>把玩家 index 绑到公会号（原版登录/加员时置 <c>+700</c>/<c>+704</c>）。<paramref name="guildNumber"/> ≤ 0 ⇒ 解绑。</summary>
    public void BindPlayer(ushort playerIndex, int guildNumber)
    {
        if (guildNumber <= 0)
        {
            _bindings.TryRemove(playerIndex, out _);
            return;
        }

        _bindings.AddOrUpdate(
            playerIndex,
            _ => new GuildPlayerBinding(guildNumber),
            (_, existing) => existing.WithGuild(guildNumber));
    }

    public void UnbindPlayer(ushort playerIndex) => _bindings.TryRemove(playerIndex, out _);

    /// <summary>Remove a live binding only when it still names this guild; used by authoritative snapshots.</summary>
    public bool UnbindPlayerFromGuild(ushort playerIndex, int guildNumber)
    {
        if (!_bindings.TryGetValue(playerIndex, out GuildPlayerBinding? binding) || binding is null
            || binding.GuildNumber != guildNumber) return false;
        return ((ICollection<KeyValuePair<ushort, GuildPlayerBinding>>)_bindings)
            .Remove(new KeyValuePair<ushort, GuildPlayerBinding>(playerIndex, binding));
    }

    public bool TryGetBinding(ushort playerIndex, out GuildPlayerBinding binding) =>
        _bindings.TryGetValue(playerIndex, out binding!);

    // ---- 求值面（调用方 = GameServerHost 的分派分支；返回裁决，不发帧、不写日志） ----

    /// <summary>
    /// JOIN 0x50 裁决（<c>sub_140364770</c> 判定序逐支复刻）。
    /// 五重门（自/对端 <c>CanActInGame</c>）由调用方先行；本方法从「对端在游」之后接手。
    /// </summary>
    public GuildJoinVerdict EvaluateJoin(in GuildPlayerView applicant, in GuildPlayerView target)
    {
        if (!Enabled)
        {
            GuildProjectionCounters.NotProjected();
            return GuildJoinVerdict.NotProjected;
        }

        if (!target.InGame)
        {
            // 对端五重门失败 ⇒ 静默（实码无 else 支）。
            GuildProjectionCounters.JoinSilentTargetGate();
            return GuildJoinVerdict.SilentTargetGate;
        }

        // ① 忙标志 / 对端不收申请 ⇒ E2 00。
        if ((applicant.StateWord & 3) != 0 || (target.StateWord & 3) != 0 || !target.AcceptRequests)
        {
            GuildProjectionCounters.JoinRejectBusy();
            return GuildJoinVerdict.Reject(GuildJoinError.BusyOrNotAccepting);
        }

        // ② 对端无公会 或 非会长 ⇒ E2 04。
        if (target.GuildNumber <= 0 || !TryGetGuildByNumber(target.GuildNumber, out GuildEntry? guild) || guild is null)
        {
            GuildProjectionCounters.JoinRejectTargetNoGuild();
            return GuildJoinVerdict.Reject(GuildJoinError.TargetNoGuildOrNotMaster);
        }

        if (!string.Equals(guild.MasterName, target.CharacterName, StringComparison.OrdinalIgnoreCase))
        {
            GuildProjectionCounters.JoinRejectTargetNotMaster();
            return GuildJoinVerdict.Reject(GuildJoinError.TargetNoGuildOrNotMaster);
        }

        // ③ 申请人已有公会 ⇒ E2 05。
        if (applicant.GuildNumber > 0)
        {
            GuildProjectionCounters.JoinRejectApplicantHasGuild();
            return GuildJoinVerdict.Reject(GuildJoinError.ApplicantAlreadyInGuild);
        }

        // ④ 公会满/关闭旗 ⇒ E2 06。
        if (guild.FullFlag)
        {
            GuildProjectionCounters.JoinRejectGuildFullFlag();
            return GuildJoinVerdict.Reject(GuildJoinError.GuildFullFlag);
        }

        // ⑤ 职业排除门 ⇒ E2 A4。判据 ((class − 92) & 0xFFFB) == 0 ⇒ 排除。
        //   （第二析取项 (n10 − 3) > 5 的 n10 在反编译里未绑定 = 伪码残迹，如实不复刻，仅记待证。）
        if (IsClassExcludedFromJoin(applicant.ClassCode))
        {
            GuildProjectionCounters.JoinRejectClass();
            return GuildJoinVerdict.Reject(GuildJoinError.ClassExcluded);
        }

        // ⑥ 等级门 ⇒ E2 07。
        if (applicant.Level < Config.MinLevelToJoin)
        {
            GuildProjectionCounters.JoinRejectLevel();
            return GuildJoinVerdict.Reject(GuildJoinError.LevelTooLow);
        }

        // ⑦ 名额门 ⇒ E2 02。
        if (guild.MemberCount >= guild.MaxMembers)
        {
            GuildProjectionCounters.JoinRejectCapacity();
            return GuildJoinVerdict.Reject(GuildJoinError.GuildFull);
        }

        // ⑧ gens 门（配置开时）⇒ A3 / A1 / A2。
        if (Config.GensEnabled)
        {
            if (applicant.Gens == 0)
            {
                GuildProjectionCounters.JoinRejectGensApplicant();
                return GuildJoinVerdict.Reject(GuildJoinError.ApplicantGensZero);
            }

            if (target.Gens == 0)
            {
                GuildProjectionCounters.JoinRejectGensTarget();
                return GuildJoinVerdict.Reject(GuildJoinError.TargetGensZero);
            }

            if (applicant.Gens != target.Gens)
            {
                GuildProjectionCounters.JoinRejectGensMismatch();
                return GuildJoinVerdict.Reject(GuildJoinError.GensMismatch);
            }
        }

        // ⑨ 成功：双侧置 0x101 待定 + 互指 +796，向对端（会长）发 C1 05 96 ⟨申请人 idx 大端⟩。
        SetPendingJoin(applicant.Index, target.Index);
        SetPendingJoin(target.Index, applicant.Index);
        GuildProjectionCounters.JoinAccepted();
        return GuildJoinVerdict.Accepted(applicant.Index, target.Index);
    }

    /// <summary>
    /// RESULT 0x51 裁决（<c>sub_140364A40</c>）。<paramref name="responder"/> = 会长（发帧方），
    /// <paramref name="applicant"/> = 申请人（帧内 idx 大端 @4..5）。<paramref name="answer"/> = @3（0=拒）。
    /// 复合前置（双侧 0x100 待定态）不满足 ⇒ <see cref="GuildOpOutcome.Silent"/>（实码无 else 支）。
    /// </summary>
    public GuildResultVerdict EvaluateResult(in GuildPlayerView responder, in GuildPlayerView applicant, byte answer,
        bool applyMembership = true)
    {
        if (!Enabled)
        {
            GuildProjectionCounters.NotProjected();
            return GuildResultVerdict.NotProjected;
        }

        if (!applicant.InGame)
        {
            GuildProjectionCounters.ResultSilentTargetGate();
            return GuildResultVerdict.Silent;
        }

        // 复合前置：双侧低 2 位非 0 且高 10 位 == 0x100。
        bool responderPending = (responder.StateWord & 3) != 0 && (responder.StateWord & 0xFFC0) == 0x100;
        bool applicantPending = (applicant.StateWord & 3) != 0 && (applicant.StateWord & 0xFFC0) == 0x100;
        if (!responderPending || !applicantPending)
        {
            GuildProjectionCounters.ResultSilentNoPending();
            return GuildResultVerdict.Silent;
        }

        // 拒绝支：answer==0 或**答复方（会长）**不收 ⇒ E2 00 发**申请人** + 清双侧待定态。
        // 一手：`sub_140364A40` 的 `if ( !a2[3] || (*(_BYTE *)(v4 + 1368) & 1) == 0 )`，v4 = 发帧的会长
        // 而非申请人 ⇒ 读的是答复方的 +1368（与 JOIN `sub_140364770` 读 v7+1368 同一字段，那里 v7 正是会长）。
        if (answer == 0 || !responder.AcceptRequests)
        {
            ClearPending(responder.Index);
            ClearPending(applicant.Index);
            GuildProjectionCounters.ResultRejected();
            return GuildResultVerdict.Reject(GuildJoinError.BusyOrNotAccepting, applicant.Index);
        }

        // 接受支：复跑 JOIN 后段同一判定序（对端=会长 responder，申请人=applicant）。
        if (responder.GuildNumber <= 0 || !TryGetGuildByNumber(responder.GuildNumber, out GuildEntry? guild) || guild is null)
        {
            ClearPending(responder.Index);
            ClearPending(applicant.Index);
            GuildProjectionCounters.ResultRejectTargetNoGuild();
            return GuildResultVerdict.Reject(GuildJoinError.TargetNoGuildOrNotMaster, applicant.Index);
        }

        if (!string.Equals(guild.MasterName, responder.CharacterName, StringComparison.OrdinalIgnoreCase))
        {
            ClearPending(responder.Index);
            ClearPending(applicant.Index);
            GuildProjectionCounters.ResultRejectNotMaster();
            return GuildResultVerdict.Reject(GuildJoinError.TargetNoGuildOrNotMaster, applicant.Index);
        }

        if (applicant.GuildNumber > 0)
        {
            ClearPending(responder.Index);
            ClearPending(applicant.Index);
            GuildProjectionCounters.ResultRejectApplicantHasGuild();
            return GuildResultVerdict.Reject(GuildJoinError.ApplicantAlreadyInGuild, applicant.Index);
        }

        if (guild.FullFlag)
        {
            ClearPending(responder.Index);
            ClearPending(applicant.Index);
            GuildProjectionCounters.ResultRejectGuildFullFlag();
            return GuildResultVerdict.Reject(GuildJoinError.GuildFullFlag, applicant.Index);
        }

        if (applicant.Level < Config.MinLevelToJoin)
        {
            ClearPending(responder.Index);
            ClearPending(applicant.Index);
            GuildProjectionCounters.ResultRejectLevel();
            return GuildResultVerdict.Reject(GuildJoinError.LevelTooLow, applicant.Index);
        }

        if (guild.MemberCount >= guild.MaxMembers)
        {
            ClearPending(responder.Index);
            ClearPending(applicant.Index);
            GuildProjectionCounters.ResultRejectCapacity();
            return GuildResultVerdict.Reject(GuildJoinError.GuildFull, applicant.Index);
        }

        // gens 门（`dword_1444D4A0C`）。★ 一手 `sub_140364A40`：三支都 `goto LABEL_40` =
        //   `sub_14048E280(v13, n0x658F, &code, 4)` ⇒ 收件人是 <b>n0x658F = 答复方（会长）本人</b>，
        //   与前面几支发 n0x6590（申请人）不同 —— 这是本族唯一三支「发给答复者」的拒绝。
        //   子码按「发帧方自己 / 对端 / 不等」排：+2376(自)==0 ⇒ 0xA3，+2376(对端)==0 ⇒ 0xA1，不等 ⇒ 0xA2。
        //   常量名是 JOIN 视角的「applicant=发帧方 / target=对端」，RESULT 里发帧方换成了会长，
        //   所以 responder 用 ApplicantGensZero(0xA3) 是<b>逐字正确</b>的，不是笔误。
        if (Config.GensEnabled)
        {
            if (responder.Gens == 0)
            {
                ClearPending(responder.Index);
                ClearPending(applicant.Index);
                GuildProjectionCounters.ResultRejectGens();
                return GuildResultVerdict.Reject(GuildJoinError.ApplicantGensZero, responder.Index);
            }

            if (applicant.Gens == 0)
            {
                ClearPending(responder.Index);
                ClearPending(applicant.Index);
                GuildProjectionCounters.ResultRejectGens();
                return GuildResultVerdict.Reject(GuildJoinError.TargetGensZero, responder.Index);
            }

            if (responder.Gens != applicant.Gens)
            {
                ClearPending(responder.Index);
                ClearPending(applicant.Index);
                GuildProjectionCounters.ResultRejectGens();
                return GuildResultVerdict.Reject(GuildJoinError.GensMismatch, responder.Index);
            }
        }

        // 接受成功：本地加员 + 绑定 + 清双侧待定态。DS '0x38' 帧（标签 00 32 E0）由调用方发出
        // （GuildProtocol.BuildDataServerFrame / BuildGuildMemberAddDsFrame）。
        if (applyMembership)
        {
            guild.MemberCount = (byte)Math.Min(guild.MaxMembers, guild.MemberCount + 1);
            if (applicant.CharacterName.Length > 0 && !guild.Members.Contains(applicant.CharacterName))
                guild.Members.Add(applicant.CharacterName);
            BindPlayer(applicant.Index, guild.Number);
        }
        ClearPending(responder.Index);
        ClearPending(applicant.Index);
        GuildProjectionCounters.ResultAccepted();
        return GuildResultVerdict.Accepted(guild.Number, applicant.Index, applicant.CharacterName);
    }

    /// <summary>
    /// LEAVE/KICK/DISBAND 0x53 裁决（<c>sub_140365390</c>）。本重写版深支（会长自动转让/踢人权限/空会回收）
    /// **未逐行取证** ⇒ 只判「有无公会」：无 ⇒ <see cref="GuildOpOutcome.RejectNoGuild"/>（调用方回 <c>B1 00</c>，
    /// 与既有世界同态忠实支一致）；有 ⇒ <see cref="GuildOpOutcome.Deferred"/> + 计数，不伪造成功路径。
    /// </summary>
    public GuildOpOutcome EvaluateLeave(in GuildPlayerView actor)
    {
        if (!Enabled)
        {
            GuildProjectionCounters.NotProjected();
            return GuildOpOutcome.NotProjected;
        }

        if (actor.GuildNumber <= 0)
        {
            GuildProjectionCounters.LeaveNoGuild();
            return GuildOpOutcome.RejectNoGuild;
        }

        // 有公会：退会/踢人/解散的权限与副作用深支未取证 ⇒ 如实留桩。
        GuildProjectionCounters.LeaveDeferred();
        return GuildOpOutcome.Deferred;
    }

    /// <summary>
    /// LIST 0x52 裁决（<c>sub_140364D80</c>，<c>C2 ⟨len⟩ E5 01</c> + 每员 13B）。
    /// 帧布局未逐行核完（06a §五 待证 #5）⇒ 恒 <see cref="GuildOpOutcome.Deferred"/> + 计数，不伪造列表帧。
    /// </summary>
    public GuildOpOutcome EvaluateList(in GuildPlayerView actor)
    {
        if (!Enabled)
        {
            GuildProjectionCounters.NotProjected();
            return GuildOpOutcome.NotProjected;
        }

        if (actor.GuildNumber <= 0)
        {
            GuildProjectionCounters.ListNoGuild();
            return GuildOpOutcome.RejectNoGuild;
        }

        GuildProjectionCounters.ListDeferred();
        return GuildOpOutcome.Deferred;
    }

    /// <summary>
    /// VIEWPORT 0x66 数据源：按公会号取投影条目，供 <see cref="GuildProtocol.BuildGuildViewport"/> 填帧。
    /// 命中 ⇒ true（调用方发 60B 帧）；未命中/未接线 ⇒ false（调用方保持既有支）。
    /// </summary>
    public bool TryGetViewport(uint guildNumber, out GuildEntry entry)
    {
        if (!Enabled)
        {
            GuildProjectionCounters.NotProjected();
            entry = null!;
            return false;
        }

        if (TryGetGuildByNumber((int)guildNumber, out GuildEntry? found) && found is not null)
        {
            GuildProjectionCounters.ViewportHit();
            entry = found;
            return true;
        }

        GuildProjectionCounters.ViewportMiss();
        entry = null!;
        return false;
    }

    /// <summary>
    /// 联盟/敌对族（E1/E2/E5/E6/E9）裁决：DS 半边 op 0/230/235 未实装（06a §三-2），
    /// <c>G_Union/G_Rival</c> 无写入来源 ⇒ 恒 <see cref="GuildOpOutcome.Deferred"/> + 计数，不伪造联盟状态。
    /// </summary>
    public GuildOpOutcome EvaluateUnion()
    {
        if (!Enabled)
        {
            GuildProjectionCounters.NotProjected();
            return GuildOpOutcome.NotProjected;
        }

        GuildProjectionCounters.UnionDeferred();
        return GuildOpOutcome.Deferred;
    }

    // ---- 状态字副作用（原版 +1164/+1168/+796 配对置/清；写回绑定镜像） ----

    private void SetPendingJoin(ushort index, int pendingTarget)
    {
        _bindings.AddOrUpdate(
            index,
            _ => new GuildPlayerBinding(0).WithPending(pendingTarget),
            (_, existing) => existing.WithPending(pendingTarget));
    }

    private void ClearPending(ushort index)
    {
        if (_bindings.TryGetValue(index, out GuildPlayerBinding? existing) && existing is not null)
        {
            _bindings[index] = existing.WithPending(-1);
        }
    }

    /// <summary>职业排除门：判据 <c>((class − 92) &amp; 0xFFFB) == 0</c> ⇒ 排除（<c>sub_140364770</c> 一手）。
    /// 默认 class==0（未填）⇒ <c>(−92) &amp; 0xFFFB != 0</c> ⇒ 放行（安全默认）。</summary>
    public static bool IsClassExcludedFromJoin(int classCode) => ((classCode - 92) & 0xFFFB) == 0;
}

/// <summary>公会求值的统一裁决类别（JOIN/RESULT 另有专用 verdict 携带 sub/idx）。</summary>
internal enum GuildOpOutcome
{
    /// <summary>投影未接线（<see cref="GuildProjection.Enabled"/>==false）⇒ 调用方保持既有失败支。</summary>
    NotProjected = 0,

    /// <summary>JOIN/RESULT 拒绝 ⇒ 调用方回 <c>C1 04 E2 ⟨sub⟩</c>（sub 见专用 verdict 的 <c>ErrorSub</c>）。</summary>
    Reject = 1,

    /// <summary>可服务但无公会 ⇒ 调用方回「无公会」帧（0x53 → <c>B1 00</c>，0x52 → <c>E2 03</c> 等）。</summary>
    RejectNoGuild = 2,

    /// <summary>实码无 else 支的静默（如对端五重门失败 / RESULT 无待定态）。</summary>
    Silent = 3,

    /// <summary>分支形状已建、深支未取证 ⇒ 如实留桩（计数已记），不伪造成功路径。</summary>
    Deferred = 4,

    /// <summary>JOIN/RESULT 接受成功 ⇒ 调用方发成功帧（JOIN: <c>C1 05 96</c> 给会长；RESULT: 加员 + DS <c>00 32 E0</c>）。</summary>
    Accepted = 5,
}

/// <summary>JOIN 0x50 裁决。</summary>
internal readonly record struct GuildJoinVerdict(GuildOpOutcome Outcome, byte ErrorSub, ushort ApplicantIndex, ushort TargetIndex)
{
    public static GuildJoinVerdict NotProjected { get; } = new(GuildOpOutcome.NotProjected, 0, 0, 0);
    public static GuildJoinVerdict SilentTargetGate { get; } = new(GuildOpOutcome.Silent, 0, 0, 0);
    public static GuildJoinVerdict Reject(byte sub) => new(GuildOpOutcome.Reject, sub, 0, 0);
    public static GuildJoinVerdict Accepted(ushort applicantIndex, ushort targetIndex) =>
        new(GuildOpOutcome.Accepted, 0, applicantIndex, targetIndex);

    /// <summary>成功类别单列（便于调用方 <c>if (verdict.IsAccepted)</c> 判定）。</summary>
    public bool IsAccepted => Outcome == GuildOpOutcome.Accepted;
}

/// <summary>RESULT 0x51 裁决。</summary>
internal readonly record struct GuildResultVerdict(GuildOpOutcome Outcome, byte ErrorSub, ushort RecipientIndex, int GuildNumber, string MemberName)
{
    public static GuildResultVerdict NotProjected { get; } = new(GuildOpOutcome.NotProjected, 0, 0, 0, string.Empty);
    public static GuildResultVerdict Silent { get; } = new(GuildOpOutcome.Silent, 0, 0, 0, string.Empty);
    /// <summary>拒绝帧 <c>C1 04 E2 ⟨ErrorSub⟩</c> 的<b>收件人</b>由 <paramref name="recipientIndex"/> 决定 ——
    /// 原版不是恒发申请人：gens 三支发答复方本人（<c>n0x658F</c>），其余支发帧内 idx（<c>n0x6590</c>）。</summary>
    public static GuildResultVerdict Reject(byte sub, ushort recipientIndex) =>
        new(GuildOpOutcome.Reject, sub, recipientIndex, 0, string.Empty);
    public static GuildResultVerdict Accepted(int guildNumber, ushort applicantIndex, string memberName) =>
        new(GuildOpOutcome.Accepted, 0, applicantIndex, guildNumber, memberName);

    public bool IsAccepted => Outcome == GuildOpOutcome.Accepted;
}

/// <summary>JOIN/RESULT 共用的 <c>C1 04 E2 ⟨sub⟩</c> 子码（一手常量，见 <see cref="GuildProjection"/> 类注释换算）。</summary>
internal static class GuildJoinError
{
    public const byte BusyOrNotAccepting = 0x00;
    public const byte GuildFull = 0x02;
    public const byte TargetNoGuildOrNotMaster = 0x04;
    public const byte ApplicantAlreadyInGuild = 0x05;
    public const byte GuildFullFlag = 0x06;
    public const byte LevelTooLow = 0x07;
    public const byte TargetGensZero = 0xA1;
    public const byte GensMismatch = 0xA2;
    public const byte ApplicantGensZero = 0xA3;
    public const byte ClassExcluded = 0xA4;
}

/// <summary>公会对象（原版 <c>+704</c> 记录的 GS 本地镜像）。字段偏移语义见 <see cref="GuildProjection"/> 类注释。</summary>
internal sealed class GuildEntry
{
    public string Notice { get; set; } = string.Empty;
    /// <summary>原版公会号（DS <c>Guild.Number</c>）。</summary>
    public int Number { get; set; }

    /// <summary>公会名（8B，DS <c>G_Name</c>）。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>纹章 32B（DS <c>G_Mark</c>）。</summary>
    public byte[] Mark { get; set; } = new byte[32];

    /// <summary>会长角色名（原版公会对象 <c>+47</c>，11B；strcmp 判会长）。</summary>
    public string MasterName { get; set; } = string.Empty;

    /// <summary>现员数（原版 <c>+46</c>，byte）。</summary>
    public byte MemberCount { get; set; }

    /// <summary>名额上限（<c>sub_140363F40</c>，硬顶 80；公式按会长等级/领导力，未逐支复刻 ⇒ 取顶）。</summary>
    public int MaxMembers { get; set; } = 80;

    /// <summary>满/关闭旗（原版 <c>+1433</c>）。</summary>
    public bool FullFlag { get; set; }

    /// <summary>公会积分（DS <c>G_Score</c>）。</summary>
    public int Score { get; set; }

    /// <summary>联盟号（DS <c>G_Union</c>；★ DS 写侧 op 0/230/235 未实装 ⇒ 恒 0，仅读镜像）。</summary>
    public int Union { get; set; }

    /// <summary>Known member guild numbers for the union whose guild is this leader.</summary>
    public HashSet<int> UnionMemberNumbers { get; set; } = new();

    /// <summary>True only when populated from a complete DS E7 snapshot or a proven new two-guild alliance.</summary>
    public bool UnionMembersComplete { get; set; }

    /// <summary>敌对号（DS <c>G_Rival</c>；同上）。</summary>
    public int Rival { get; set; }

    /// <summary>DS Guild.Type (0x36 snapshot byte [72]).</summary>
    public byte GuildType { get; set; }

    /// <summary>union 名（8B，0x66 回帧 [9..16] 用；无联盟 ⇒ 空）。</summary>
    public string UnionName { get; set; } = string.Empty;

    /// <summary>敌对公会名（0x36 snapshot [84..92]；不可误作联盟名）。</summary>
    public string RivalName { get; set; } = string.Empty;

    /// <summary>
    /// 原版公会对象 <c>+1840</c> 的关系版本号 —— 只由 E8 通知自增（E7 消费者
    /// <c>sub_14035A7E0</c> 明确不自增）。原生主循环 <c>sub_14035EB30</c>（case 5）拿它和
    /// 每个成员缓存的 <c>playerObj+728</c> 比对，不等就重推 C2 0x67 视口名单 + 29B 联盟信息帧；
    /// 那条推送链本仓未复刻 ⇒ 当前只写不读（见 <see cref="GuildProjection.ApplyRelationNotification"/>）。
    /// </summary>
    public int RelationVersion { get; set; }

    /// <summary>成员角色名（本地镜像，供加员/退会维护；非 wire 顺序）。</summary>
    public List<string> Members { get; set; } = new();

    /// <summary>Member G_Status from snapshot rows or 0x35 member result.</summary>
    public Dictionary<string, byte> MemberStatuses { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, ushort> MemberServerCodes { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>玩家公会绑定镜像（原版 <c>+700/+1164/+796</c> 的 GS 本地态；不可变，改态走 <c>With*</c>）。</summary>
internal sealed class GuildPlayerBinding
{
    public GuildPlayerBinding(int guildNumber, int pendingTarget = -1)
    {
        GuildNumber = guildNumber;
        PendingTarget = pendingTarget;
    }

    /// <summary>原版 <c>+700</c>：所属公会号（0 = 无）。</summary>
    public int GuildNumber { get; }

    /// <summary>原版 <c>+796</c>：入会待定对端 index（−1 = 无）。</summary>
    public int PendingTarget { get; }

    public GuildPlayerBinding WithGuild(int guildNumber) => new(guildNumber, PendingTarget);
    public GuildPlayerBinding WithPending(int pendingTarget) => new(GuildNumber, pendingTarget);
}

/// <summary>
/// 求值所需的玩家快照（调用方从 <c>ClientSession</c> + <c>GameObject</c> 填）。
/// 偏移语义见 <see cref="GuildProjection"/> 类注释；未填字段取安全默认（0 ⇒ 各门放行）。
/// </summary>
internal readonly record struct GuildPlayerView(
    ushort Index,
    bool InGame,
    string CharacterName,
    int GuildNumber,
    int Level,
    int ClassCode,
    int Gens,
    int StateWord,
    int PendingTarget,
    bool AcceptRequests)
{
    /// <summary>便捷构造：仅 index + 在游 + 角色名（其余取默认，用于「无人有公会」世界同态）。</summary>
    public static GuildPlayerView NoGuild(ushort index, bool inGame, string characterName) =>
        new(index, inGame, characterName, 0, 0, 0, 0, 0, -1, true);
}

/// <summary>投影配置（运行期值未取证项取保守默认，注释写死待证）。</summary>
internal sealed record GuildProjectionConfig
{
    /// <summary>最低入会等级（原版 <c>dword_1444D458C</c>）。★ 运行期值未取证 ⇒ 默认 0（不设门）。</summary>
    public int MinLevelToJoin { get; init; }

    /// <summary>gens 门开关（原版 <c>dword_1444D4A0C</c>）。★ Gens GS 零投影（15g K13）⇒ 默认 false（跳过）。</summary>
    public bool GensEnabled { get; init; }

    /// <summary>名额硬顶（<c>MAX_USER_GUILD</c>，伪码 <c>if (n80 &gt; 80) return 80</c> 硬证）。</summary>
    public int MaxMembersCap { get; init; } = 80;
}

/// <summary>诊断计数器（honest-stub 约定：每条未取证/留桩分支都留痕）。<see cref="System.Threading.Interlocked"/> 递增。</summary>
internal static class GuildProjectionCounters
{
    private static int _notProjected;
    private static int _joinAccepted;
    private static int _joinSilentTargetGate;
    private static int _joinRejectBusy;
    private static int _joinRejectTargetNoGuild;
    private static int _joinRejectTargetNotMaster;
    private static int _joinRejectApplicantHasGuild;
    private static int _joinRejectGuildFullFlag;
    private static int _joinRejectClass;
    private static int _joinRejectLevel;
    private static int _joinRejectCapacity;
    private static int _joinRejectGensApplicant;
    private static int _joinRejectGensTarget;
    private static int _joinRejectGensMismatch;
    private static int _resultAccepted;
    private static int _resultRejected;
    private static int _resultSilentNoPending;
    private static int _resultSilentTargetGate;
    private static int _resultRejectTargetNoGuild;
    private static int _resultRejectNotMaster;
    private static int _resultRejectApplicantHasGuild;
    private static int _resultRejectGuildFullFlag;
    private static int _resultRejectLevel;
    private static int _resultRejectCapacity;
    private static int _resultRejectGens;
    private static int _leaveNoGuild;
    private static int _leaveDeferred;
    private static int _listNoGuild;
    private static int _listDeferred;
    private static int _viewportHit;
    private static int _viewportMiss;
    private static int _unionDeferred;
    /// <summary>同名被别号挤掉的 upsert 次数（DS 快照自相矛盾的信号，原生不该出现这一支）。</summary>
    private static int _namePreempted;
    /// <summary>因公会对象退场而清掉的联盟反向引用处数（悬空引用计数的反向指标）。</summary>
    private static int _unionRefsCleared;

    public static int NotProjectedCount => _notProjected;
    public static int JoinAcceptedCount => _joinAccepted;
    public static int LeaveDeferredCount => _leaveDeferred;
    public static int ListDeferredCount => _listDeferred;
    public static int UnionDeferredCount => _unionDeferred;
    public static int NamePreemptedCount => _namePreempted;
    public static int UnionRefsClearedCount => _unionRefsCleared;
    public static int ViewportHitCount => _viewportHit;
    public static int ViewportMissCount => _viewportMiss;

    public static void NotProjected() => Interlocked.Increment(ref _notProjected);
    public static void JoinAccepted() => Interlocked.Increment(ref _joinAccepted);
    public static void JoinSilentTargetGate() => Interlocked.Increment(ref _joinSilentTargetGate);
    public static void JoinRejectBusy() => Interlocked.Increment(ref _joinRejectBusy);
    public static void JoinRejectTargetNoGuild() => Interlocked.Increment(ref _joinRejectTargetNoGuild);
    public static void JoinRejectTargetNotMaster() => Interlocked.Increment(ref _joinRejectTargetNotMaster);
    public static void JoinRejectApplicantHasGuild() => Interlocked.Increment(ref _joinRejectApplicantHasGuild);
    public static void JoinRejectGuildFullFlag() => Interlocked.Increment(ref _joinRejectGuildFullFlag);
    public static void JoinRejectClass() => Interlocked.Increment(ref _joinRejectClass);
    public static void JoinRejectLevel() => Interlocked.Increment(ref _joinRejectLevel);
    public static void JoinRejectCapacity() => Interlocked.Increment(ref _joinRejectCapacity);
    public static void JoinRejectGensApplicant() => Interlocked.Increment(ref _joinRejectGensApplicant);
    public static void JoinRejectGensTarget() => Interlocked.Increment(ref _joinRejectGensTarget);
    public static void JoinRejectGensMismatch() => Interlocked.Increment(ref _joinRejectGensMismatch);
    public static void ResultAccepted() => Interlocked.Increment(ref _resultAccepted);
    public static void ResultRejected() => Interlocked.Increment(ref _resultRejected);
    public static void ResultSilentNoPending() => Interlocked.Increment(ref _resultSilentNoPending);
    public static void ResultSilentTargetGate() => Interlocked.Increment(ref _resultSilentTargetGate);
    public static void ResultRejectTargetNoGuild() => Interlocked.Increment(ref _resultRejectTargetNoGuild);
    public static void ResultRejectNotMaster() => Interlocked.Increment(ref _resultRejectNotMaster);
    public static void ResultRejectApplicantHasGuild() => Interlocked.Increment(ref _resultRejectApplicantHasGuild);
    public static void ResultRejectGuildFullFlag() => Interlocked.Increment(ref _resultRejectGuildFullFlag);
    public static void ResultRejectLevel() => Interlocked.Increment(ref _resultRejectLevel);
    public static void ResultRejectCapacity() => Interlocked.Increment(ref _resultRejectCapacity);
    public static void ResultRejectGens() => Interlocked.Increment(ref _resultRejectGens);
    public static void LeaveNoGuild() => Interlocked.Increment(ref _leaveNoGuild);
    public static void LeaveDeferred() => Interlocked.Increment(ref _leaveDeferred);
    public static void ListNoGuild() => Interlocked.Increment(ref _listNoGuild);
    public static void ListDeferred() => Interlocked.Increment(ref _listDeferred);
    public static void ViewportHit() => Interlocked.Increment(ref _viewportHit);
    public static void ViewportMiss() => Interlocked.Increment(ref _viewportMiss);
    public static void UnionDeferred() => Interlocked.Increment(ref _unionDeferred);
    public static void NamePreempted() => Interlocked.Increment(ref _namePreempted);
    public static void AddUnionRefsCleared(int n) => Interlocked.Add(ref _unionRefsCleared, n);

    /// <summary>把全部计数器拍平成一行（台架/状态面可见性；同「死接线普查」规矩：留桩要看得见）。</summary>
    public static string Snapshot() =>
        $"notProjected={_notProjected} join[acc={_joinAccepted} silent={_joinSilentTargetGate} " +
        $"busy={_joinRejectBusy} noGuild={_joinRejectTargetNoGuild} notMaster={_joinRejectTargetNotMaster} " +
        $"hasGuild={_joinRejectApplicantHasGuild} fullFlag={_joinRejectGuildFullFlag} class={_joinRejectClass} " +
        $"level={_joinRejectLevel} cap={_joinRejectCapacity} gensA={_joinRejectGensApplicant} " +
        $"gensT={_joinRejectGensTarget} gensX={_joinRejectGensMismatch}] " +
        $"result[acc={_resultAccepted} rej={_resultRejected} silentNoPend={_resultSilentNoPending} " +
        $"silentGate={_resultSilentTargetGate} noGuild={_resultRejectTargetNoGuild} notMaster={_resultRejectNotMaster} " +
        $"hasGuild={_resultRejectApplicantHasGuild} fullFlag={_resultRejectGuildFullFlag} level={_resultRejectLevel} " +
        $"cap={_resultRejectCapacity} gens={_resultRejectGens}] " +
        $"leave[noGuild={_leaveNoGuild} deferred={_leaveDeferred}] list[noGuild={_listNoGuild} deferred={_listDeferred}] " +
        $"viewport[hit={_viewportHit} miss={_viewportMiss}] unionDeferred={_unionDeferred}";
}
