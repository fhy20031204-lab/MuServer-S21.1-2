using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>公会记录（对应 <c>Guild</c> 表一行 + 内存成员表）。</summary>
internal sealed class GuildRecord
{
    public string Name = string.Empty;
    public int Number;
    public byte[] Mark = new byte[32];
    public string Master = string.Empty;
    public string Notice = string.Empty;
    public int Type;
    public int Score;
    public int Union;
    public int Rival;

    /// <summary>
    /// 原版成员槽数组：公会记录 <c>+136</c> 起、<c>20B × 0x50</c>（<c>sub_140048FF0</c> / <c>sub_1400481E0</c>
    /// / <c>sub_14004A0D0</c> 三处都按这个数组寻址）。槽内布局
    /// <c>name[11] · status(1) · recordCode(2) · pad(2) · LevelSum(4)</c>，槽首字节为 0 即"空槽"。
    /// <para><b>为什么必须是有序槽而不是纯字典</b>：
    /// ① 入会 <c>sub_140048FF0</c> 只在 <b>1..79</b> 找空槽（<b>0 号槽专属会长</b>），无空槽 ⇒ 返 4；
    /// ② 均值 <c>sub_14004A0D0</c> 却遍历 <b>0..79</b>，所以会长那一槽也计入。
    /// 只按 <c>Members.Count &gt;= 80</c> 判容量会在"槽 0 空、1..79 满"时多放一人（2026-11-02 P1 缺陷）。</para>
    /// </summary>
    public GuildMemberRecord?[] Slots = new GuildMemberRecord?[GuildRegistry.MemberSlotCapacity];

    public Dictionary<string, GuildMemberRecord> Members = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 快照副本（★2026-10-25 P2-5）：<see cref="GuildRegistry.TryGetGuild"/> /
    /// <see cref="GuildRegistry.FindByNumber"/> 返回它而不是活引用 —— 旧版返回活引用时，
    /// op229/230 的「读→判→写」在锁外进行，另一连接的 op55/op56/op226 直接字段写
    /// （<c>g.Score=</c> 等）可穿插进来，读到撕裂状态。副本让每次解析拿到一致视图；
    /// 所有写改走注册表的锁内方法（<see cref="GuildRegistry.SetScore"/> 等）。
    /// </summary>
    public GuildRecord Clone()
    {
        var copy = (GuildRecord)MemberwiseClone();
        copy.Mark = (byte[])Mark.Clone();
        var members = new Dictionary<string, GuildMemberRecord>(Members.Count, StringComparer.OrdinalIgnoreCase);
        var slots = new GuildMemberRecord?[Slots.Length];
        for (int i = 0; i < Slots.Length; i++)
        {
            if (Slots[i] is not { } src) continue;
            var dup = Duplicate(src);
            slots[i] = dup;
            members[dup.Name] = dup;
        }
        // 字典里存在但不在槽内的记录（测试夹具直接填 Members 的写法）保持原样，不丢。
        foreach (var kv in Members)
            if (!members.ContainsKey(kv.Key)) members[kv.Key] = Duplicate(kv.Value);
        copy.Members = members;
        copy.Slots = slots;
        return copy;

        static GuildMemberRecord Duplicate(GuildMemberRecord src) => new()
        {
            Name = src.Name, GuildName = src.GuildName, Level = src.Level, Status = src.Status,
            LevelSum = src.LevelSum,
        };
    }
}

/// <summary>公会成员记录（对应 <c>GuildMember</c> 表一行）。</summary>
internal sealed class GuildMemberRecord
{
    public string Name = string.Empty;
    public string GuildName = string.Empty;
    public byte Level;
    public byte Status;

    /// <summary>
    /// 原版成员槽 <c>slot+0x10</c>（记录内 <c>+0x98</c>，步长 <c>0x14</c>）——
    /// <c>FUN_140049F00</c> 逐成员发的两条查询之和：<c>SELECT cLevel FROM Character WHERE Name=?</c>
    /// 加 <c>SELECT MasterLevel FROM MasterSkillTree WHERE Name=?</c>。
    /// ★ 注意<strong>不是</strong> <c>GuildMember.G_Level</c>（那是 <see cref="Level"/>，<c>byte</c> 会被 400+ 级截断）；
    /// 无行时原版<strong>不加任何值</strong>（累加在 `if (取到行)` 内，见 <c>ds_all_functions.c:46271-46287</c>）⇒ 缺行记 0。
    /// </summary>
    public int LevelSum;
}

/// <summary>
/// 公会内存表 —— 原版 DataServer 的 <c>CGuildManager</c>（<c>DAT_1400b23d0..d8</c>）。
///
/// <para><b>为什么必须有</b>：原版三个入口都先查内存表再决定走不走 SQL：
/// ① 建公会 <c>FUN_140048c00</c>：同名已在表内 ⇒ 返回 3（不触库）；
/// ② 删公会 <c>FUN_140044050</c>：表内找不到 ⇒ 返回 3；
/// ③ 加成员 <c>FUN_140048ff0</c>：公会不存在 ⇒ 0、成员已存在 ⇒ 3。
/// 没有这张表，结果码 3 这一支永远不可达，且删公会的「不存在」判断会退化成 SQL 空操作。</para>
///
/// <para><b>装载</b>：原版启动期 <c>SELECT * FROM Guild</c> + <c>SELECT * FROM GuildMember</c>。
/// 本实现走**首请求懒装载 + 宿主启动期预装载**（<see cref="EnsureLoadedAsync"/>，
/// <c>DataServerHost.RunCoreAsync</c> 里那条腿对应原版的 init 期调用），失败不致命、带 10s 退避，
/// 并在日志点名；装载失败时调用方改用 SQL 存在性判断，不臆断「不存在」。</para>
///
/// <para><b>④ 行尾 dword 的生产者</b>：原版装载公会成员时对每个公会收尾调
/// <c>FUN_14004A0D0</c>，把「前 80 名成员 <c>cLevel + MasterLevel</c> 之和 ÷ 成员数」写进记录的
/// <c>+0x84</c> —— 那个偏移就是 0x28 浏览行 <c>[224..227]</c> 的来源（见
/// <see cref="CQueryManagerHandler"/> 类头 §②）。本类装载后逐公会发布同一算法
/// （<see cref="ComputeAverageLevel"/>），加/减成员时按原版 <c>FUN_140049F00 → FUN_14004A0D0</c>
/// 的时机重算并发布；未装载 ⇒ 不发布，取值路径确定性落 0。</para>
///
/// <para><b>★ 2026-11-02（第二轮）槽位模型补全</b>：成员表从「纯字典 + <c>Count&gt;=80</c>」改成
/// <see cref="GuildRecord.Slots"/> 的 <b>80 个定长槽</b>（布局见该字段注释）。三条与原版对齐的性质：
/// ① 入会只在 <b>1..79</b> 找空槽（0 号槽专属会长，建会/装载才写）；② 均值遍历 <b>0..79</b>（会长计入）；
/// ③ 装载与删员都按槽定位，删掉的槽可复用。改回按 <c>Members.Count</c> 判容量，会在
/// 「槽 0 空 + 1..79 满」时多放一人（原版此时返回 4，且 INSERT 已执行、不回滚）。</para>
/// </summary>
internal sealed class GuildRegistry
{
    private readonly object _sync = new();
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private readonly Dictionary<string, GuildRecord> _guilds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, GuildMemberRecord> _members = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>
    /// ★ 2026-11-02：两张等级表的**进程级缓存已移除**。旧实现把装载期读到的
    /// <c>Character.cLevel</c>/<c>MasterSkillTree.MasterLevel</c> 存成实例字典，入会时缓存命中即返回，
    /// 造成 P1「公会等级缓存时效」缺陷（启动后升级的角色首次入会仍按旧级算均值）。
    /// 现在装载期只做一次批量投影（局部变量，算完即丢），入会取值走
    /// <see cref="LoadMemberLevelAsync"/> 的当场查询 —— 与原版 <c>FUN_140049F00</c> 同形。
    /// </summary>
    private volatile bool _loaded;
    private DateTime _lastAttemptUtc = DateTime.MinValue;
    private string? _lastError;

    public bool Loaded => _loaded;
    public string? LastError => _lastError;
    public int GuildCount { get { lock (_sync) return _guilds.Count; } }
    public int MemberCount { get { lock (_sync) return _members.Count; } }

    /// <summary>首请求装载；失败则 10s 内不重试（避免每帧打库），并留下 <see cref="LastError"/>。</summary>
    public async Task EnsureLoadedAsync(IDbConnectionFactory db, ServerLog log, CancellationToken ct)
    {
        if (_loaded) return;
        if (DateTime.UtcNow - _lastAttemptUtc < TimeSpan.FromSeconds(10)) return;

        await _loadGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_loaded) return;
            _lastAttemptUtc = DateTime.UtcNow;
            try
            {
                await LoadAsync(db, log, ct).ConfigureAwait(false);
                _loaded = true;
                _lastError = null;
                log.Info($"[GuildRegistry] loaded guilds={GuildCount} members={MemberCount}");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _lastError = ex.Message;
                log.Warn($"[GuildRegistry] load failed: {ex.Message}（本次按空表运行，存在性判断回退到 SQL）");
            }
        }
        finally
        {
            _loadGate.Release();
        }
    }

    private async Task LoadAsync(IDbConnectionFactory db, ServerLog log, CancellationToken ct)
    {
        using var conn = db.Create();
        var guilds = new Dictionary<string, GuildRecord>(StringComparer.OrdinalIgnoreCase);
        var members = new Dictionary<string, GuildMemberRecord>(StringComparer.OrdinalIgnoreCase);

        using (var cmd = (DbCommand)conn.CreateCommand())
        {
            cmd.CommandText =
                "SELECT G_Name, G_Mark, G_Score, G_Master, G_Notice, Number, G_Type, G_Rival, G_Union FROM Guild";
            using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                var g = new GuildRecord
                {
                    Name = Str(reader, 0),
                    Mark = Blob(reader, 1, 32),
                    Score = Int(reader, 2),
                    Master = Str(reader, 3),
                    Notice = Str(reader, 4),
                    Number = Int(reader, 5),
                    Type = Int(reader, 6),
                    Rival = Int(reader, 7),
                    Union = Int(reader, 8),
                };
                if (g.Name.Length > 0) guilds[g.Name] = g;
            }
        }

        using (var cmd = (DbCommand)conn.CreateCommand())
        {
            cmd.CommandText = "SELECT Name, G_Name, G_Level, G_Status FROM GuildMember";
            using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                var m = new GuildMemberRecord
                {
                    Name = Str(reader, 0),
                    GuildName = Str(reader, 1),
                    Level = (byte)Int(reader, 2),
                    Status = (byte)Int(reader, 3),
                };
                if (m.Name.Length == 0) continue;
                // 原版 sub_1400481E0（:266-304）逐行落槽，规则两条：
                //   ① 成员名 == Guild.G_Master ⇒ 写 0 号槽（`stricmp(guild+26, name) == 0` → 记录 +136）；
                //   ② 否则在 1..79 找第一个空槽；80 槽都没有 ⇒ 该行**直接丢弃**（LABEL_97 跳过），
                //      既不进槽也不参与后续按名查找 —— 本字典只是槽的按名索引，故同样不登记。
                //   ③ 公会找不到 ⇒ 同样跳过（孤儿 GuildMember 行在内存表里不可见）。
                if (!guilds.TryGetValue(m.GuildName, out var g)) continue;
                int slot = string.Equals(m.Name, g.Master, StringComparison.OrdinalIgnoreCase)
                    ? 0
                    : FirstFreeMemberSlot(g);
                if (slot < 0) continue;
                g.Slots[slot] = m;
                g.Members[m.Name] = m;
                members[m.Name] = m;
            }
        }

        lock (_sync)
        {
            _guilds.Clear();
            _members.Clear();
            foreach (var kv in guilds) _guilds[kv.Key] = kv.Value;
            foreach (var kv in members) _members[kv.Key] = kv.Value;
        }

        // 原版 FUN_1400481E0 的成员装载里，每个成员发两条查询取 cLevel 与 MasterLevel
        // （FUN_140049F00 → 槽位 +0x10 累加 → FUN_14004A0D0 重算公会记录 +0x84 = 0x28 浏览行尾 dword）。
        // 这里同值、但把 2×N 次往返压成两次全表读并缓存，之后加成员只对「缓存里没这个名字」的成员补查。
        // ★ 这是**辅助面**：读失败绝不拖累核心面（公会存在性/重复判断只依赖上面 Guild + GuildMember），
        //   失败就不发布 ⇒ 行尾取值按既有语义确定性落 0。
        int published = 0;
        try
        {
            var charLevels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            using (var cmd = (DbCommand)conn.CreateCommand())
            {
                cmd.CommandText = "SELECT Name, cLevel FROM Character";
                using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    charLevels[Str(reader, 0)] = Int(reader, 1);
            }
            var masterLevels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            using (var cmd = (DbCommand)conn.CreateCommand())
            {
                cmd.CommandText = "SELECT Name, MasterLevel FROM MasterSkillTree";
                using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    masterLevels[Str(reader, 0)] = Int(reader, 1);
            }
            foreach (var m in members.Values)
                m.LevelSum = (charLevels.TryGetValue(m.Name, out int c) ? c : 0)
                           + (masterLevels.TryGetValue(m.Name, out int mm) ? mm : 0);
            // 投影用完即丢（不再存成实例缓存，见字段区的 2026-11-02 记录）。
            published = PublishTailDwords(guilds.Keys);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.Warn($"[GuildRegistry] 成员等级投影读取失败: {ex.Message}（不发布 0xE4 行尾 dword；公会存在性判断不受影响）");
        }

        log.Info($"[GuildRegistry] guild rows={guilds.Count} member rows={members.Count} tail-dwords={published}");
    }

    /// <summary>原版成员槽上界：<c>FUN_14004A0D0</c> 的采集循环是 <c>uVar7 &lt; 0x50</c> ⇒ 80 名。</summary>
    internal const int MemberSlotCapacity = 0x50;

    /// <summary>
    /// <see cref="LoadMemberLevelAsync"/> 两条取值腿的成败（原版 <c>sub_140049F00</c> 分别判
    /// <c>sub_140061E40</c> 与 <c>SQLFetch</c>）。<see cref="Both"/>=false 只是"有腿失败"，
    /// **不代表入会失败**：原版照样重算均值并返回 1。
    /// </summary>
    internal readonly record struct MemberLevelLegs(bool CharLevelOk, bool MasterLevelOk)
    {
        public bool Both => CharLevelOk && MasterLevelOk;
    }

    /// <summary>
    /// 原版 <c>FUN_14004A0D0</c>（公会记录 <c>+0x84</c> 的唯一生产者）：
    /// 取前 <see cref="MemberSlotCapacity"/> 名成员的 <see cref="GuildMemberRecord.LevelSum"/> 之和，
    /// 整除成员数；<strong>0 名成员 ⇒ 0</strong>（原版走 <c>0.0/0.0 = NaN</c>，
    /// <c>cvttsd2si</c> 对 NaN 返回 <c>0x8000000000000000</c>，截断到 int 落 0）。
    /// 原版是 <c>(int)(double)sum / (double)count</c>（向零截断）；成员累加值非负 ⇒ 与整除同值。
    /// </summary>
    internal static uint ComputeAverageLevel(IReadOnlyList<int> memberLevelSums)
    {
        int n = Math.Min(memberLevelSums.Count, MemberSlotCapacity);
        if (n <= 0) return 0u;
        long sum = 0;
        for (int i = 0; i < n; i++) sum += memberLevelSums[i];
        return unchecked((uint)(int)(sum / n));
    }

    /// <summary>
    /// 按当前成员数据重算并发布这些公会的 0xE4 行尾 dword。
    /// 调用方须已持有 <see cref="_sync"/>（<see cref="AddMember"/>/<see cref="RemoveMember"/> 路径）。
    /// </summary>
    private void PublishOneLocked(GuildRecord g)
    {
        // 原版 sub_14004A0D0 的采集循环是 `i = 0 .. 0x4F`、`if (slot[0] != 0)` 才收 ⇒
        // **0 号槽（会长）也计入**，且按槽序而非插入序。空槽跳过、不占分母。
        var sums = new List<int>(MemberSlotCapacity);
        for (int i = 0; i < MemberSlotCapacity; i++)
            if (g.Slots[i] is { } m) sums.Add(m.LevelSum);
        CQueryManagerHandler.GuildExtraDword[g.Name] = ComputeAverageLevel(sums);
    }

    /// <summary>
    /// 入会/取值之后重算并发布某公会的 <c>+0x84</c>（原版 <c>sub_140049F00</c> 末尾**无条件**
    /// 调 <c>sub_14004A0D0</c>）。返回 false = 内存表里没有该公会（未装载或装载失败）。
    /// </summary>
    public bool RepublishAverage(string guildName)
    {
        lock (_sync)
        {
            if (!_guilds.TryGetValue(guildName, out var g)) return false;
            PublishOneLocked(g);
            return true;
        }
    }

    /// <summary>装载路径用：逐个公会在锁外发布（内部各自取锁）。</summary>
    private int PublishTailDwords(IEnumerable<string> guildNames)
    {
        int n = 0;
        lock (_sync)
        {
            foreach (string name in guildNames)
                if (_guilds.TryGetValue(name, out var g)) { PublishOneLocked(g); n++; }
        }
        return n;
    }

    /// <summary>
    /// 原版 <c>FUN_140049F00</c>（S20 <c>sub_140049340</c>）的取值腿：**每次**加入成员时按名当场取
    /// <c>Character.cLevel</c> 与 <c>MasterSkillTree.MasterLevel</c>，两值之和填进成员槽
    /// （无行 ⇒ 该列不加、记 0）。随后 <see cref="AddMember"/> 走 <see cref="PublishOneLocked"/> 重算
    /// 公会均值，由 <c>0x28</c> 浏览行 `[224..227]` 带出。
    ///
    /// <para><b>★ 2026-11-02 修掉 P1 时效缺陷</b>：旧实现把装载期读到的两张表当缓存、**缓存命中就直接返回**，
    /// 于是「DS 启动时缓存 100 级 → 角色升到 200 级 → 首次入会/退会重入」会拿 100 而原版拿 200，
    /// 误差一路传播到 0x28 浏览行尾 dword。原版的取值时机就是**入会那一刻**，缓存不是它的形状 ⇒
    /// 这里改成无条件重查（仍是原版那两条参数化查询、同顺序），缓存只保留为装载期的**批量投影**，
    /// 不再参与入会取值。改回「命中缓存即返回」会当场复现该缺陷。</para>
    /// </summary>
    /// <para><b>★ 2026-11-02（第二轮）修掉「查询异常打断已落库入会」</b>：原版 <c>sub_140049F00</c>
    /// 对两条查询**各自独立判定**（<c>sub_140061E40(...) != 0 &amp;&amp; SQLFetch(Handle) != 100</c>），
    /// 失败/无行都只是「这一腿不加值」，函数末尾照样调 <c>sub_14004A0D0</c> 重算，调用方
    /// <c>sub_140048FF0</c> 照样 <c>return 1</c>。旧实现把两条查询裸抱在 <c>using db.Create()</c> 里，
    /// 任一建连/SQL 异常都会冒到 <c>HeadDispatcher.DispatchAsync</c> 的 catch ⇒
    /// **INSERT 已落库、内存没入会、请求方连 36B 应答都收不到**。现在本方法自己吞异常、
    /// 按腿返回成败，绝不向外抛（取消除外）。</para>
    ///
    /// <para>口径三条：① 无行 ⇒ 该腿不加（原版 <c>SQLFetch == 100 (SQL_NO_DATA)</c>）；
    /// ② 查询/建连失败 ⇒ 该腿不加、记 WARN、不抛出；③ 原版"列名查不到 ⇒ 加 -1"这一支
    /// 在本实现不可达（SQL 里点名列），故不复制。</para>
    /// </summary>
    /// <returns>两条查询腿各自的成败。<see cref="MemberLevelLegs.Both"/>=false 表示至少一腿失败。</returns>
    public async Task<MemberLevelLegs> LoadMemberLevelAsync(IDbConnectionFactory db, GuildMemberRecord member,
        CancellationToken ct, ServerLog? log = null)
    {
        member.LevelSum = 0;                       // 原版 a3+16 = 0（每次都先清）

        IDbConnection? conn = null;
        try
        {
            conn = db.Create();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 原版这一支等价于第一条 SQL 执行失败：不累加、不抛出。
            log?.Warn($"[GuildRegistry] 成员 '{member.Name}' 等级取值建连失败"
                      + $"（按原版：该腿不加值、仍算均值并返回 1）: {ex.Message}");
            return new MemberLevelLegs(false, false);
        }

        using (conn)
        {
            bool charOk = await TryAddLevelAsync(
                conn, "SELECT cLevel FROM Character WHERE Name=?", member.Name, "cLevel", member, log, ct)
                .ConfigureAwait(false);
            bool masterOk = await TryAddLevelAsync(
                conn, "SELECT MasterLevel FROM MasterSkillTree WHERE Name=?", member.Name, "MasterLevel", member, log, ct)
                .ConfigureAwait(false);
            return new MemberLevelLegs(charOk, masterOk);
        }
    }

    /// <summary>单腿取值：成功执行且取到行 ⇒ 累加；无行 ⇒ 加 0；异常 ⇒ 不加、返回 false。</summary>
    private static async Task<bool> TryAddLevelAsync(IDbConnection conn, string sql, string name, string column,
        GuildMemberRecord member, ServerLog? log, CancellationToken ct)
    {
        try
        {
            using var cmd = (DbCommand)conn.CreateCommand();
            cmd.CommandText = sql;
            cmd.Parameters.Add(NameParam(name));
            using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (await reader.ReadAsync(ct).ConfigureAwait(false)) member.LevelSum += Int(reader, 0);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log?.Warn($"[GuildRegistry] 成员 '{member.Name}' 的 {column} 取值失败"
                      + $"（按原版：该腿不加值、继续重算均值）: {ex.Message}");
            return false;
        }
    }

    private static OdbcParameter NameParam(string value) => new() { Value = value };

    /// <summary>
    /// 公会名 → 记录**快照**（★2026-10-25 P2-5：返回 <see cref="GuildRecord.Clone"/> 而非活引用，
    /// 读→判→写不再能被其它连接的字段写穿插；写请用 <see cref="SetScore"/>/<see cref="SetType"/>/
    /// <see cref="SetNotice"/> 等锁内方法）。
    /// </summary>
    public bool TryGetGuild(string name, out GuildRecord record)
    {
        lock (_sync)
        {
            if (_guilds.TryGetValue(name, out var g)) { record = g.Clone(); return true; }
        }
        record = null!;
        return false;
    }

    public bool HasGuild(string name) { lock (_sync) return _guilds.ContainsKey(name); }

    public bool HasMember(string name) { lock (_sync) return _members.ContainsKey(name); }

    public bool TryGetMember(string name, out GuildMemberRecord member)
    {
        lock (_sync)
        {
            if (_members.TryGetValue(name, out var value))
            {
                member = new GuildMemberRecord
                {
                    Name = value.Name, GuildName = value.GuildName, Level = value.Level, Status = value.Status,
                    LevelSum = value.LevelSum,   // 2026-11-02：快照带上槽值，便于按名核对入会取值结果
                };
                return true;
            }
        }
        member = null!;
        return false;
    }

    /// <summary>Return the original guild-slot order as available in the registry's member rows.</summary>
    public IReadOnlyList<GuildMemberRecord> MembersForGuild(string guildName)
    {
        lock (_sync)
        {
            if (!_guilds.TryGetValue(guildName, out var g)) return Array.Empty<GuildMemberRecord>();
            // 原版 0x36 快照按**槽序**发（sub_140044570 遍历记录 +136 起 20B×0x50），
            // 会长在 0 号槽 ⇒ 它排在最前。改成槽序后与 0x35/均值口径一致。
            var rows = new List<GuildMemberRecord>(MemberSlotCapacity);
            for (int i = 0; i < MemberSlotCapacity; i++)
                if (g.Slots[i] is { } m)
                    rows.Add(new GuildMemberRecord
                    {
                        Name = m.Name, GuildName = m.GuildName, Level = m.Level, Status = m.Status,
                        LevelSum = m.LevelSum,   // 2026-11-02：快照带上槽值（帧构造不用，核对用）
                    });
            return rows;
        }
    }

    public bool SetMemberStatus(string name, byte status)
    {
        lock (_sync)
        {
            if (!_members.TryGetValue(name, out var m)) return false;
            m.Status = status;
            if (_guilds.TryGetValue(m.GuildName, out var g) && g.Members.TryGetValue(name, out var gm)) gm.Status = status;
            return true;
        }
    }

    /// <summary>公会序号 → 记录**快照**（同 <see cref="TryGetGuild"/> 的 P2-5 取向）。</summary>
    public GuildRecord? FindByNumber(int number)
    {
        lock (_sync)
        {
            foreach (var g in _guilds.Values) if (g.Number == number) return g.Clone();
        }
        return null;
    }

    /// <summary>写 G_Score（原版 op55 成功后同步内存记录 +12）。锁内按名找行再改，返回是否命中。</summary>
    public bool SetScore(string name, int score)
    {
        lock (_sync)
        {
            if (!_guilds.TryGetValue(name, out var g)) return false;
            g.Score = score;
            return true;
        }
    }

    /// <summary>写 G_Type（原版 op226 成功后同步内存记录 +16）。锁内按名找行再改，返回是否命中。</summary>
    public bool SetType(string name, int type)
    {
        lock (_sync)
        {
            if (!_guilds.TryGetValue(name, out var g)) return false;
            g.Type = type;
            return true;
        }
    }

    /// <summary>写 G_Notice（原版 op56 成功后同步内存记录）。锁内按名找行再改，返回是否命中。</summary>
    public bool SetNotice(string name, string notice)
    {
        lock (_sync)
        {
            if (!_guilds.TryGetValue(name, out var g)) return false;
            g.Notice = notice;
            return true;
        }
    }

    public void AddGuild(GuildRecord g)
    {
        lock (_sync)
        {
            _guilds[g.Name] = g;
            // 槽内记录与字典记录是同一批实例；两者都要进按名索引，否则先建槽后入表的写法会漏。
            foreach (var m in g.Members.Values) _members[m.Name] = m;
            for (int i = 0; i < g.Slots.Length; i++)
                if (g.Slots[i] is { } s) _members[s.Name] = s;
        }
    }

    public void RemoveGuild(string name)
    {
        lock (_sync)
        {
            if (!_guilds.Remove(name, out var g)) return;
            foreach (var m in g.Members.Keys) _members.Remove(m);
            for (int i = 0; i < g.Slots.Length; i++)
                if (g.Slots[i] is { } s) _members.Remove(s.Name);
        }
    }

    /// <summary>
    /// 原版 <c>sub_140048FF0</c>（:79-90）的落槽段：**只在 1..79 找第一个空槽**，0 号槽不参与
    /// （它是会长专属，装载/建会时才写）。无空槽 ⇒ 返 4，注意此时 INSERT <b>已经执行</b>、
    /// 原版不回滚 —— 调用方 <c>AddGuildMemberAsync</c> 保持同一顺序（先 INSERT，再判容量）。
    /// </summary>
    /// <returns>false = 1..79 已满（原版结果码 4）。</returns>
    public bool AddMember(string guildName, GuildMemberRecord m)
    {
        lock (_sync)
        {
            if (_guilds.TryGetValue(guildName, out var g))
            {
                if (g.Members.TryGetValue(m.Name, out var existing))
                {
                    // 重复入会由调用方在 INSERT 前判成结果 3；走到这里说明调用方漏判，
                    // 这里**不再占第二个槽**，只刷新既有槽的值（不能让一个名字吃两格）。
                    existing.LevelSum = m.LevelSum;
                    _members[m.Name] = existing;
                    PublishOneLocked(g);
                    return true;
                }

                int slot = FirstFreeMemberSlot(g);
                if (slot < 0) return false;

                g.Slots[slot] = m;
                g.Members[m.Name] = m;
                _members[m.Name] = m;
                PublishOneLocked(g);
                return true;
            }

            // 内存表未装载（走 SQL 兜底的存在性判断）：只登记按名索引，不发布均值。
            _members[m.Name] = m;
            return true;
        }
    }

    /// <summary>原版 <c>sub_140048FF0</c> 的落槽起点：<c>v19 = 1</c>，到 <c>++v19 &gt;= 80</c> 判满 ⇒ 只试 1..79。</summary>
    private static int FirstFreeMemberSlot(GuildRecord g)
    {
        for (int i = 1; i < MemberSlotCapacity; i++)
            if (g.Slots[i] is null) return i;
        return -1;
    }

    /// <summary>按名找槽号（-1 = 不在槽内）。删除/改状态都要按槽定位，不能只删字典。</summary>
    private static int FindMemberSlot(GuildRecord g, string name)
    {
        for (int i = 0; i < MemberSlotCapacity; i++)
            if (g.Slots[i] is { } s && string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    public void RemoveMember(string name)
    {
        lock (_sync)
        {
            if (!_members.Remove(name, out var m)) return;
            if (_guilds.TryGetValue(m.GuildName, out var g))
            {
                g.Members.Remove(name);
                // 原版 sub_140048AD0 找到槽后整槽清零（name/status/recordCode/LevelSum 全 0），
                // 空出来的槽可被下一次入会复用。只删字典不清槽会永久吃掉一个格位。
                int slot = FindMemberSlot(g, name);
                if (slot >= 0) g.Slots[slot] = null;
                PublishOneLocked(g);
            }
        }
    }

    /// <summary>清掉指向 <paramref name="number"/> 的联盟/敌对引用（含自身字段）。</summary>
    public void ClearRelations(int number)
    {
        lock (_sync)
        {
            foreach (var g in _guilds.Values)
            {
                if (g.Union == number) g.Union = 0;
                if (g.Rival == number) g.Rival = 0;
                if (g.Number == number) { g.Union = 0; g.Rival = 0; }
            }
        }
    }

    /// <summary>
    /// 按公会序号写单个关系字段（<paramref name="isUnion"/>=true 写 <c>G_Union</c>，否则 <c>G_Rival</c>）。
    /// 对应原版对内存记录 <c>piVar[1]</c>（G_Union）/ <c>piVar[2]</c>（G_Rival）的直接赋值
    /// （<c>ds_all_functions.c:45752/45758/45836/45842/45972-45973/46003/46050-46051/46167/46215-46216</c>）。
    /// 表内没有该序号 ⇒ 空操作（SQL 兜底路径下内存表本就未装载，无需同步）。
    /// </summary>
    public void SetRelation(int number, bool isUnion, int value)
    {
        lock (_sync)
        {
            foreach (var g in _guilds.Values)
            {
                if (g.Number != number) continue;
                if (isUnion) g.Union = value; else g.Rival = value;
                return;
            }
        }
    }

    /// <summary>
    /// 原版内存表的联盟成员扫描（<c>ds_all_functions.c:45794-45824 / 45949-45958 / 46147-46157</c>）：
    /// <c>for (p = head; p != end; p += 0x6c8) if (*p != leader &amp;&amp; p[1] == leader) push(*p)</c>
    /// —— 收集 <c>G_Union</c> 指向 <paramref name="leaderNumber"/> 的公会序号，**排除首领自身**
    /// （首领的 <c>G_Union</c> 指向自身，故它落在 <c>local_1e8[0]</c> 而非本列表）。
    /// 原版循环在计数超过 4 时跳出（<c>if (4 &lt; iVarN) break;</c>），本实现用 <paramref name="limit"/> 表达同一上界。
    /// </summary>
    public List<int> CollectUnionMembers(int leaderNumber, int limit = UnionScanLimit)
    {
        var r = new List<int>();
        lock (_sync)
        {
            foreach (var g in _guilds.Values)
            {
                if (g.Number == leaderNumber || g.Union != leaderNumber) continue;
                r.Add(g.Number);
                if (r.Count >= limit) break;
            }
        }
        return r;
    }

    /// <summary>原版收集数组的上界：计数从 1 起、<c>4 &lt; count</c> 即停 ⇒ 最多 4 个成员（首领另算，联盟满编 5）。</summary>
    public const int UnionScanLimit = 4;

    private static string Str(IDataRecord r, int i)
    {
        if (r.IsDBNull(i)) return string.Empty;
        string s = Convert.ToString(r.GetValue(i)) ?? string.Empty;
        int n = s.IndexOf('\0');
        return n >= 0 ? s[..n] : s;
    }

    private static int Int(IDataRecord r, int i) => r.IsDBNull(i) ? 0 : Convert.ToInt32(r.GetValue(i));

    private static byte[] Blob(IDataRecord r, int i, int size)
    {
        var buf = new byte[size];
        if (r.IsDBNull(i)) return buf;
        if (r.GetValue(i) is byte[] raw) Array.Copy(raw, buf, Math.Min(size, raw.Length));
        return buf;
    }
}
