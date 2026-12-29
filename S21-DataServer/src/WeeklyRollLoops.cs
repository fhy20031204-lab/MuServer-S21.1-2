using System.Buffers.Binary;
using System.Data.Common;
using System.Data.Odbc;
using MuServer.DataServer.Handlers;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer;

/// <summary>
/// 原版 <c>WM_TIMER(100)</c> 一拍六支里主侧缺失的五支（2026-10-24，P0-1/P0-2/P1-5c + 日清/Labyrinth）：
///
/// <list type="bullet">
///   <item><b>MonsterSoulConverter 周滚动</b>（<c>FUN_140057CB0</c>，<c>ds_all_functions.c:57089-57545</c>）：
///     无行 ⇒ 生成 5×16B 任务位 + INSERT <c>MonsterSoulConverterWeeklyInfo</c> + 广播 0xF2(112B, 状态 0)；
///     周五 <c>DayOfWeekly/Hour/Minute</c> 到点且当日未滚 ⇒ 重新生成 + DELETE + 清
///     <c>MonsterSoulConverterWeeklyPurchases.CurrentlyPurchases</c> + INSERT + 广播 0xF2(状态 1)。</item>
///   <item><b>ImperialGuardianRenewal 周滚动</b>（<c>FUN_14004EA40</c>，:49995-50274）：
///     同构；<c>MainAttribute = rand()%5+1</c>；广播 0xF3(32B, init=1 / newday=2)。</item>
///   <item><b>日清族</b>（<c>FUN_140044E10</c>，:42820-42960）：<c>DELETE FROM EventEntryLimit</c> +
///     广播 0xEC/01(10B) + <c>UPDATE CreacteCharacterLimit SET CreateCount=0</c> +
///     <c>UPDATE BattlePassDailyMissionInfo … WHERE ID=当前季</c> +
///     0..2 循环 <c>UPDATE QuestWindows SET Quest*_i=0 … WHERE QuestDaily_i=1</c>。</item>
///   <item><b>Labyrinth 联赛主循环</b>（<c>FUN_140053510</c>，:53896-54030）：
///     <c>UPDATE T_LabyrinthLeague SET FristPlay=1,FloorFristPlay=0(41B blob)</c> + 广播 0x77/09(10B)。</item>
///   <item><b>CustomReward 日删</b>（<c>FUN_14001D710</c>，:21031-21130）：<c>DELETE CustomRewardEveryday</c>。</item>
/// </list>
///
/// <para><b>触发窗口</b>（日清族三条共用，原版逐字；V 轮 F5 订正）：<c>hour ≥ 23 &amp;&amp; minute ≥ 59</c> 或
/// <c>(hour &lt; 1 &amp;&amp; minute &lt; 1)</c>，配「当日一次」标志；窗口外复位标志。</para>
///
/// <para><b>nextRoll 锚点算法</b>（★ 2026-10-24 V 轮 F1 订正：当前年锚点——原版 localtime tm_year +
/// 2/29 跳过偏差；旧表述"1899 锚点公式"系把 isdst=-1 误读成 tm_year=-1）：
/// <c>anchor = mktime(tm{ tm_year=当前年(localtime), mon=now.mon, mday=now.mday, hour=now.hour, min=0, sec=now.sec, isdst=-1 })</c>，
/// <c>nextRoll = anchor + ((Hour + offsetDays[weekday]*24)*60 + Minute)*60</c>；
/// offsetDays = 周日4/周一3/周二2/周三1/周四7/周五6/周六5（<c>switch(local_res8)</c> 0x60/0x48/0x30/0x18/0xA8/0x90/0x78 小时）；
/// 滚动支固定 <c>+0xA8</c>(168h=7天)。2/29 场景原版 mktime 失败即 abort（自 bug）——
/// 本实现跳过本拍（温和化，登记偏差保留）。</para>
///
/// <para><b>missionSize</b> = <c>MonsterSoulConversionMissionInfo.txt</c>（原版 ini 真值
/// <c>..\Data\Item\MonsterSoulConverter\MonsterSoulConversionMissionInfo.txt</c>）里的 Level 段数
/// ——原版装载器 <c>FUN_140057610</c> 按 Level 段号建 map，<c>FUN_140057BD0</c> 只消费 map 大小
/// (<c>param_1+8</c>)。装载失败 ⇒ size=0 ⇒ 任务位保持 -1（原版 "Dont Have Mission" 同向）。</para>
/// </summary>
internal sealed class WeeklyRollLoops
{
    private readonly DataServerOptions _options;
    private readonly IDbConnectionFactory _db;
    private readonly ServerLog _log;
    private readonly Func<uint> _currentBattlePassId;
    private readonly Func<byte[], byte, byte, CancellationToken, Task> _broadcast;

    // MSConverter 运行态（原版对象 DAT_1401B6600：+0x10..+0x5F 任务位 / +0x100 当日已滚标志 / +0x178 WeeklyResetDate）
    private long _msLastTick;
    private bool _msLoaded;
    private bool _msRolledToday;
    private long _msWeeklyResetDate;
    private byte[][] _msMissions = AllMinusOneMissions();

    // IGRenewal 运行态（原版对象 DAT_1401B65B8：+0 当日已滚 / +0x18 WeeklyResetDate / +0x14 MainAttribute）
    private long _igLastTick;
    private bool _igLoaded;
    private bool _igRolledToday;
    private long _igWeeklyResetDate;
    private int _igMainAttribute = 1;

    // 日清族三条各自的 10s tick + 当日一次标志
    private long _dailyResetTick;
    private bool _dailyResetDone;
    private long _labyrinthTick;
    private bool _labyrinthDone;
    private long _customRewardTick;
    private bool _customRewardDone;

    private readonly int _missionSize;
    private readonly Random _rng = new();

    // 首拍门（冷启动轮 2026-10-31）：MSConverter / IGRenewal 的 fresh-init 落库单飞共享。
    private readonly object _initGate = new();
    private Task? _initTask;
    private CancellationToken _lifetime;

    public WeeklyRollLoops(DataServerOptions options, IDbConnectionFactory db, ServerLog log,
                           Func<uint> currentBattlePassId,
                           Func<byte[], byte, byte, CancellationToken, Task> broadcast)
    {
        _options = options;
        _db = db;
        _log = log;
        _currentBattlePassId = currentBattlePassId;
        _broadcast = broadcast;
        _missionSize = LoadMissionSize(options.MonsterSoulConverterPath);
    }

    /// <summary>
    /// 首拍门：MSConverter / IGRenewal 两支的 fresh-init 落库，<b>幂等且单飞</b> —— 并发注册共用
    /// 同一个 Task，后来者等到的是「INSERT 真的完成」，不是「有人发起过」。
    ///
    /// <para><b>为什么要这根门</b>（总账 §三·二 注册推送行的残余边界）：原版注册帧
    /// <c>sub_14001F010</c> 读的是调度器维护的<b>进程内全局</b>（<c>qword_1401B6778</c> /
    /// <c>dword_1401B65CC</c>），而我方注册腿逐次 SELECT 周表 —— 空库首启时表还没有行，
    /// <see cref="RegistrationPushFrames"/> 只能回退 (0,-1)/(0,1)。旧实现首拍要等满一个
    /// <c>PeriodicTimer</c> 周期（10s）才落库，这段窗口里注册进来的 GS 全部拿到兜底值。
    /// 现在 RunAsync 第一件事就是过这根门，注册腿发帧前也 await 它 ⇒ 窗口按构造消失。</para>
    ///
    /// <para>用 <b>生命周期 CT</b> 而不是请求 CT：这条 Task 被多个连接共享，任一请求断开
    /// 不能把它判成失败。CaptureOnly 不写库 ⇒ 直接完成（注册腿仍按库现状回退，与旧行为一致）。</para>
    /// </summary>
    public Task EnsureInitAsync()
    {
        if (_options.CaptureOnly)
        {
            return Task.CompletedTask;
        }
        lock (_initGate)
        {
            return _initTask ??= InitLanesAsync(_lifetime);
        }
    }

    private async Task InitLanesAsync(CancellationToken ct)
    {
        try
        {
            await MonsterSoulConverterAsync(ct).ConfigureAwait(false);
            await ImperialGuardianAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 不抛：注册腿随后自己 SELECT，读不到行就按既有回退值发帧（失败方向与修复前一致）。
            _log.Warn($"[MainProc] 首拍周状态初始化失败（注册腿按库现状回退）: {ex.Message}");
        }
    }

    /// <summary>
    /// 每 10s 一拍：五支按原版 <c>WM_TIMER(100)</c> 顺序依次执行（日清 → MSConverter →
    /// Labyrinth → IGRenewal → CustomReward；ItemDropLimit/BattlePass 由既有 loop 承担）。
    /// capture-only 模式不写库、不广播（与既有两条 loop 同口径）。
    /// 首拍（周状态两支）在进入定时器循环<b>之前</b>过 <see cref="EnsureInitAsync"/> 这根门，
    /// 所以落库不再等到 +10s。
    /// </summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        _lifetime = cancellationToken;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        try
        {
            await EnsureInitAsync().ConfigureAwait(false);
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                if (_options.CaptureOnly)
                {
                    continue;
                }
                try
                {
                    await DailyResetAsync(cancellationToken).ConfigureAwait(false);
                    await MonsterSoulConverterAsync(cancellationToken).ConfigureAwait(false);
                    await LabyrinthAsync(cancellationToken).ConfigureAwait(false);
                    await ImperialGuardianAsync(cancellationToken).ConfigureAwait(false);
                    await CustomRewardDailyDeleteAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _log.Warn($"[MainProc] WM_TIMER(100) lane error: {ex.Message}");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }

    // ==================== MonsterSoulConverter 周滚动（FUN_140057CB0） ====================

    private async Task MonsterSoulConverterAsync(CancellationToken ct)
    {
        long now = Environment.TickCount64;
        if (now - _msLastTick < 10000)
        {
            return;
        }
        _msLastTick = now;

        DateTime local = DateTime.Now;
        int weekday = (int)local.DayOfWeek + 1;   // 原版 tm_wday+1：1=周日 .. 7=周六

        bool hasRow = false;
        try
        {
            using var conn = _db.Create();
            using var cmd = (DbCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT WeeklyResetDate, MonsterSoulLevel1, MonsterSoulLevel2, MonsterSoulLevel3, MonsterSoulLevel4, MonsterSoulLevel5 FROM MonsterSoulConverterWeeklyInfo";
            using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                hasRow = true;
                if (!_msLoaded)
                {
                    // 原版「+0x178 == 0 ⇒ Restore」：对象首次从 DB 恢复任务位（[MainProc][2][Restore]）。
                    _msWeeklyResetDate = reader.IsDBNull(0) ? 0 : Convert.ToInt64(reader.GetValue(0));
                    for (int i = 0; i < 5; i++)
                    {
                        _msMissions[i] = ReadBlob16(reader, i + 1);
                    }
                    _msLoaded = true;
                    _log.Info($"[MonsterSoulConverter][MainProc][2][Expire Mission Info][Restore] " +
                              $"WeeklyResetDate={_msWeeklyResetDate}");
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[MonsterSoulConverter] weekly select failed: {ex.Message}");
            return;
        }

        if (!hasRow)
        {
            // fresh-init：任务位全 -1 → 生成 → 算 nextRoll → INSERT → 广播（状态 0）。
            _msMissions = AllMinusOneMissions();
            GenerateMissions(_msMissions);
            long anchor = EpochAnchor(local);
            long nextRoll = anchor + ((_options.MonsterSoulConverterHour + OffsetDays(weekday) * 24) * 60L
                                       + _options.MonsterSoulConverterMinute) * 60;
            if (nextRoll < 0)
            {
                return;   // 2/29 兜底：原版 mktime 失败即 abort（自 bug），此处温和跳过本拍（V 轮 F1 订正后锚点为当前年，登记偏差保留）
            }
            try
            {
                using var conn = _db.Create();
                using var ins = (DbCommand)conn.CreateCommand();
                ins.CommandText = "INSERT INTO MonsterSoulConverterWeeklyInfo " +
                                  "(WeeklyResetDate,MonsterSoulLevel1,MonsterSoulLevel2,MonsterSoulLevel3," +
                                  "MonsterSoulLevel4,MonsterSoulLevel5) VALUES (?,?,?,?,?,?)";
                AddP(ins, nextRoll, OdbcType.BigInt);
                for (int i = 0; i < 5; i++)
                {
                    ins.Parameters.Add(new OdbcParameter("@m" + i, OdbcType.Binary, 16) { Value = _msMissions[i] });
                }
                await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.Warn($"[MonsterSoulConverter] weekly insert failed: {ex.Message}");
                return;
            }
            _msWeeklyResetDate = nextRoll;
            _msLoaded = true;
            _log.Info($"[MonsterSoulConverter][MainProc][1][Expire Mission Info] nextRoll={nextRoll} missionSize={_missionSize}");
            await BroadcastMonsterSoulAsync(0, ct).ConfigureAwait(false);
            return;
        }

        // 有行：周五 Hour:Minute 到点且当日未滚 ⇒ 滚动。
        if (weekday != _options.MonsterSoulConverterDayOfWeekly)
        {
            _msRolledToday = false;
            return;
        }
        if (local.Hour < _options.MonsterSoulConverterHour ||
            local.Minute < _options.MonsterSoulConverterMinute ||
            _msRolledToday)
        {
            return;
        }

        _msMissions = AllMinusOneMissions();
        GenerateMissions(_msMissions);
        long rollAnchor = EpochAnchor(local);
        long newReset = rollAnchor + ((_options.MonsterSoulConverterHour + 168) * 60L
                                      + _options.MonsterSoulConverterMinute) * 60;
        if (newReset < 0)
        {
            return;
        }
        try
        {
            using var conn = _db.Create();
            using (var del = (DbCommand)conn.CreateCommand())
            {
                del.CommandText = "DELETE FROM MonsterSoulConverterWeeklyInfo";
                await del.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            using (var clr = (DbCommand)conn.CreateCommand())
            {
                clr.CommandText = "UPDATE MonsterSoulConverterWeeklyPurchases SET CurrentlyPurchases=0";
                await clr.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            using (var ins = (DbCommand)conn.CreateCommand())
            {
                ins.CommandText = "INSERT INTO MonsterSoulConverterWeeklyInfo " +
                                  "(WeeklyResetDate,MonsterSoulLevel1,MonsterSoulLevel2,MonsterSoulLevel3," +
                                  "MonsterSoulLevel4,MonsterSoulLevel5) VALUES (?,?,?,?,?,?)";
                AddP(ins, newReset, OdbcType.BigInt);
                for (int i = 0; i < 5; i++)
                {
                    ins.Parameters.Add(new OdbcParameter("@m" + i, OdbcType.Binary, 16) { Value = _msMissions[i] });
                }
                await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[MonsterSoulConverter] weekly roll failed: {ex.Message}");
            return;
        }

        _msWeeklyResetDate = newReset;
        _msRolledToday = true;
        for (int level = 0; level < 5; level++)
        {
            _log.Info($"[MonsterSoulConverter][MainProc] MissionInfo [Level:{level}]" +
                      $"[MissionInx1:{MissionSlot(_msMissions[level], 0)}][MissionInx2:{MissionSlot(_msMissions[level], 1)}]" +
                      $"[MissionInx3:{MissionSlot(_msMissions[level], 2)}][MissionInx4:{MissionSlot(_msMissions[level], 3)}]");
        }
        _log.Info($"[MonsterSoulConverter][MainProc][3][Expire Mission Info][ReInfo] WeeklyResetDate={newReset}");
        await BroadcastMonsterSoulAsync(1, ct).ConfigureAwait(false);
    }

    /// <summary>0xF2 112B 广播（原版 <c>FUN_140058A00</c>）：[16..23]=WeeklyResetDate(i64)、[24..103]=5×16B、[104]=状态(0=init/1=newday)。</summary>
    private async Task BroadcastMonsterSoulAsync(byte status, CancellationToken ct)
    {
        var frame = new byte[112];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), 112);
        frame[5] = 0xF9;
        frame[6] = 0x00;
        frame[8] = 0xF2;
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(16, 8), _msWeeklyResetDate);
        for (int i = 0; i < 5; i++)
        {
            _msMissions[i].AsSpan(0, 16).CopyTo(frame.AsSpan(24 + 16 * i, 16));
        }
        frame[104] = status;
        await _broadcast(frame, 0xF2, 0x00, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 原版 <c>FUN_140057BD0</c>：每槽 4×i32 初值 -1；count = clamp(rand()%4, 1, missionSize)；
    /// 任务 idx = rand()%missionSize，槽内判重。
    /// </summary>
    private void GenerateMissions(byte[][] missions)
    {
        if (_missionSize <= 0)
        {
            _log.Info("[MonsterSoulConverter][GenerateMissionInfo] Dont Have Mission [MissionSize:0]");
            return;
        }
        for (int level = 0; level < 5; level++)
        {
            int count = _rng.Next() % 4;
            if (count < 1)
            {
                count = 1;
            }
            if (count > _missionSize)
            {
                count = _missionSize;
            }
            for (int filled = 0; filled < count; )
            {
                int idx = _rng.Next() % _missionSize;
                bool dup = false;
                for (int k = 0; k < 4; k++)
                {
                    if (MissionSlot(missions[level], k) == idx)
                    {
                        dup = true;
                        break;
                    }
                }
                if (dup)
                {
                    continue;
                }
                SetMissionSlot(missions[level], filled++, idx);
                _log.Info($"[MonsterSoulConverter][GenerateMissionInfo] Add Mission [Level:{level}][Count:{count}][Index:{idx}]");
            }
        }
    }

    // ==================== ImperialGuardianRenewal 周滚动（FUN_14004EA40） ====================

    private async Task ImperialGuardianAsync(CancellationToken ct)
    {
        long now = Environment.TickCount64;
        if (now - _igLastTick < 10000)
        {
            return;
        }
        _igLastTick = now;

        DateTime local = DateTime.Now;
        int weekday = (int)local.DayOfWeek + 1;

        bool hasRow = false;
        try
        {
            using var conn = _db.Create();
            using var cmd = (DbCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT WeeklyResetDate, MainAttribute FROM ImperialGuardianRenewalWeeklyInfo";
            using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                hasRow = true;
                if (!_igLoaded)
                {
                    _igWeeklyResetDate = reader.IsDBNull(0) ? 0 : Convert.ToInt64(reader.GetValue(0));
                    _igMainAttribute = reader.IsDBNull(1) ? 1 : Convert.ToInt32(reader.GetValue(1));
                    _igLoaded = true;
                    _log.Info($"[ImperialGuardianRenewal][MainProc][Play Info][Restore] " +
                              $"[{_igWeeklyResetDate}][MainAttr:{_igMainAttribute}]");
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[ImperialGuardianRenewal] weekly select failed: {ex.Message}");
            return;
        }

        if (!hasRow)
        {
            _igMainAttribute = _rng.Next() % 5 + 1;
            long anchor = EpochAnchor(local);
            long nextRoll = anchor + ((_options.ImperialGuardianRenewalHour + OffsetDays(weekday) * 24) * 60L
                                       + _options.ImperialGuardianRenewalMinute) * 60;
            if (nextRoll < 0)
            {
                return;
            }
            try
            {
                using var conn = _db.Create();
                using var ins = (DbCommand)conn.CreateCommand();
                ins.CommandText = "INSERT INTO ImperialGuardianRenewalWeeklyInfo (WeeklyResetDate,MainAttribute) VALUES (?,?)";
                AddP(ins, nextRoll, OdbcType.BigInt);
                AddP(ins, _igMainAttribute, OdbcType.Int);
                await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.Warn($"[ImperialGuardianRenewal] weekly insert failed: {ex.Message}");
                return;
            }
            _igWeeklyResetDate = nextRoll;
            _igLoaded = true;
            _log.Info($"[ImperialGuardianRenewal][MainProc][Play Info][InitData] [{nextRoll}][MainAttr:{_igMainAttribute}]");
            await BroadcastGuardianAsync(1, ct).ConfigureAwait(false);
            return;
        }

        if (weekday != _options.ImperialGuardianRenewalDayOfWeekly)
        {
            _igRolledToday = false;
            return;
        }
        if (local.Hour < _options.ImperialGuardianRenewalHour ||
            local.Minute < _options.ImperialGuardianRenewalMinute ||
            _igRolledToday)
        {
            return;
        }

        long rollAnchor = EpochAnchor(local);
        long newReset = rollAnchor + ((_options.ImperialGuardianRenewalHour + 168) * 60L
                                      + _options.ImperialGuardianRenewalMinute) * 60;
        if (newReset < 0)
        {
            return;
        }
        try
        {
            using var conn = _db.Create();
            using (var del = (DbCommand)conn.CreateCommand())
            {
                del.CommandText = "DELETE FROM ImperialGuardianRenewalWeeklyInfo";
                await del.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            // 原版顺序：先算 nextRoll、再 rand 属性、再 INSERT（:50220-50247）。
            using (var ins = (DbCommand)conn.CreateCommand())
            {
                _igMainAttribute = _rng.Next() % 5 + 1;
                ins.CommandText = "INSERT INTO ImperialGuardianRenewalWeeklyInfo (WeeklyResetDate,MainAttribute) VALUES (?,?)";
                AddP(ins, newReset, OdbcType.BigInt);
                AddP(ins, _igMainAttribute, OdbcType.Int);
                await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[ImperialGuardianRenewal] weekly roll failed: {ex.Message}");
            return;
        }

        _igWeeklyResetDate = newReset;
        _igRolledToday = true;
        _log.Info($"[ImperialGuardianRenewal][MainProc][Play Info][New Day Info] [{newReset}][MainAttr:{_igMainAttribute}]");
        await BroadcastGuardianAsync(2, ct).ConfigureAwait(false);
    }

    /// <summary>0xF3 32B 广播（原版 <c>FUN_14004F110</c>）：[16..23]=WeeklyResetDate(i64)、[24..27]=MainAttribute(i32)、[28]=状态(1=init/2=newday)。</summary>
    private async Task BroadcastGuardianAsync(byte status, CancellationToken ct)
    {
        var frame = new byte[32];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), 32);
        frame[5] = 0xF9;
        frame[6] = 0x00;
        frame[8] = 0xF3;
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(16, 8), _igWeeklyResetDate);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(24, 4), _igMainAttribute);
        frame[28] = status;
        await _broadcast(frame, 0xF3, 0x00, ct).ConfigureAwait(false);
    }

    // ==================== 日清族（FUN_140044E10） ====================

    private async Task DailyResetAsync(CancellationToken ct)
    {
        long now = Environment.TickCount64;
        if (now - _dailyResetTick < 10000)
        {
            return;
        }
        _dailyResetTick = now;

        DateTime local = DateTime.Now;
        if (IsDailyWindow(local))
        {
            if (_dailyResetDone)
            {
                return;
            }
            try
            {
                using var conn = _db.Create();
                using (var del = (DbCommand)conn.CreateCommand())
                {
                    del.CommandText = "DELETE FROM EventEntryLimit";
                    await del.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                // 通知 GS：事件入场限制已清（原版 10B 广播，[6..9]=0x00EC0001）。
                var frame = new byte[10];
                frame[0] = 0x38;
                BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), 10);
                frame[5] = 0xF9;
                frame[6] = 0x01;
                frame[8] = 0xEC;
                await _broadcast(frame, 0xEC, 0x01, ct).ConfigureAwait(false);

                using (var cc = (DbCommand)conn.CreateCommand())
                {
                    cc.CommandText = "UPDATE CreacteCharacterLimit SET CreateCount=0,Date=GETDATE()";
                    await cc.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
                using (var bp = (DbCommand)conn.CreateCommand())
                {
                    // 原版 WHERE ID=%d 取调度器当前季（DAT_1400B2200）。
                    bp.CommandText = "UPDATE BattlePassDailyMissionInfo SET MissionStatus=0," +
                                     "MissionRequiereCount=0,MissionRepeatCount=0,StartDate=GETDATE() WHERE ID=?";
                    AddP(bp, unchecked((int)_currentBattlePassId()), OdbcType.Int);
                    await bp.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
                // 原版有内置开关门 FUN_14007cba0(0xB8)；主侧常开（登记为已知偏差）。
                for (int i = 0; i < 3; i++)
                {
                    using var qw = (DbCommand)conn.CreateCommand();
                    // 原版串里有 ",,QuestCnt"（双逗号，其自身 SQL bug）；主侧按正确语法单逗号。
                    qw.CommandText = $"UPDATE QuestWindows SET QuestStart_{i}=0,QuestNum_{i}=0,QuestDaily_{i}=0," +
                                     $"QuestCnt_{i}_0=0,QuestCnt_{i}_1=0,QuestCnt_{i}_2=0,QuestCnt_{i}_3=0," +
                                     $"QuestCnt_{i}_4=0 WHERE QuestDaily_{i}=1";
                    await qw.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.Warn($"[EventEntryLimit] daily reset failed: {ex.Message}");
                return;
            }
            _log.Info($"[EventEntryLimit][MainProc] Delete All Info [Time:{local:yyyy-MM-dd hh:mm}]");
            _dailyResetDone = true;
        }
        else
        {
            _dailyResetDone = false;
        }
    }

    // ==================== Labyrinth 联赛主循环（FUN_140053510） ====================

    private async Task LabyrinthAsync(CancellationToken ct)
    {
        long now = Environment.TickCount64;
        if (now - _labyrinthTick < 10000)
        {
            return;
        }
        _labyrinthTick = now;

        DateTime local = DateTime.Now;
        if (IsDailyWindow(local))
        {
            if (_labyrinthDone)
            {
                return;
            }
            try
            {
                using var conn = _db.Create();
                using var cmd = (DbCommand)conn.CreateCommand();
                // 原版绑定 41B 全 0 blob 为 FloorFristPlay 参数（0x29）。
                cmd.CommandText = "UPDATE T_LabyrinthLeague SET FristPlay=1,FloorFristPlay=?";
                cmd.Parameters.Add(new OdbcParameter("@blob", OdbcType.Binary, 41) { Value = new byte[41] });
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

                var frame = new byte[10];
                frame[0] = 0x38;
                BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), 10);
                frame[5] = 0xF9;
                frame[6] = 0x09;
                frame[8] = 0x77;
                await _broadcast(frame, 0x77, 0x09, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.Warn($"[Labyrinth] league reset failed: {ex.Message}");
                return;
            }
            _log.Info($"[Labyrinth][MainProc] Delete All Info [Time:{local:yyyy-MM-dd hh:mm}]");
            _labyrinthDone = true;
        }
        else
        {
            _labyrinthDone = false;
        }
    }

    // ==================== CustomReward 日删（FUN_14001D710） ====================

    private async Task CustomRewardDailyDeleteAsync(CancellationToken ct)
    {
        long now = Environment.TickCount64;
        if (now - _customRewardTick < 10000)
        {
            return;
        }
        _customRewardTick = now;

        DateTime local = DateTime.Now;
        if (IsDailyWindow(local))
        {
            if (_customRewardDone)
            {
                return;
            }
            try
            {
                using var conn = _db.Create();
                using var cmd = (DbCommand)conn.CreateCommand();
                cmd.CommandText = "DELETE CustomRewardEveryday";
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.Warn($"[CustomReward] daily delete failed: {ex.Message}");
                return;
            }
            _log.Info($"[CustomReward][MainProc] Delete All Info [Time:{local:yyyy-MM-dd hh:mm}]");
            _customRewardDone = true;
        }
        else
        {
            _customRewardDone = false;
        }
    }

    // ==================== 共用件 ====================

    /// <summary>
    /// 日清窗口（★ 2026-10-24 V 轮 F5/P2 订正）：原版 <c>hour &gt; 22 &amp;&amp; min ≥ 0x3b &amp;&amp; sec ≥ 0</c>
    /// （23:59:xx）或 <c>hour &lt; 1 &amp;&amp; min &lt; 1</c>（00:00:xx）才进清理——旧实现 23:00-23:58 也放行，
    /// 清理提前 ≤59 分钟。三支（日清 FUN_140044E10 :42864-42868 / Labyrinth FUN_140053510 :53948-53952 /
    /// CustomReward FUN_14001D710 :21079-21083）同构内联同窗，本函数为三支共用 ⇒ 一处改全生效。
    /// </summary>
    private static bool IsDailyWindow(DateTime local) =>
        (local.Hour >= 23 && local.Minute >= 59) || (local.Hour < 1 && local.Minute < 1);

    /// <summary>原版 switch(weekday) 的距离天数：周日4/周一3/周二2/周三1/周四7/周五6/周六5（单位：天）。</summary>
    private static int OffsetDays(int weekday) => weekday switch
    {
        1 => 4,
        2 => 3,
        3 => 2,
        4 => 1,
        5 => 7,
        6 => 6,
        7 => 5,
        _ => 0,
    };

    /// <summary>
    /// 当前年锚点（★ 2026-10-24 V 轮 F1/P1 订正：原版 mktime 的 tm 由 localtime 填充，仅覆写
    /// min=0/isdst=-1，tm_year 保持当前年——滚动支更显式重算 local_54=year-1900（
    /// FUN_14004EA40 :50225/:50230、FUN_140057CB0 :57476/:57480），年合法性校验 year+1900 ≥ 1970
    /// （0x7b2）也排除 tm_year=-1 ⇒ 锚点 = 当年当月当日 HH:00:SS。旧实现误写 1899，系把
    /// isdst=-1 误读成 tm_year=-1）。2/29 跳过偏差保留：原版 mktime 失败返 -1 即 abort（自 bug），
    /// 本实现温和跳过本拍。
    /// </summary>
    private static long EpochAnchor(DateTime now)
    {
        try
        {
            var anchor = new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, now.Second, DateTimeKind.Local);
            return new DateTimeOffset(anchor).ToUnixTimeSeconds();
        }
        catch (ArgumentOutOfRangeException)
        {
            return -1;   // 2/29 兜底（当年必为闰年，理论不可达）；登记偏差保留（2026-10-24 V 轮 F1）
        }
    }

    /// <summary>
    /// 解析 <c>MonsterSoulConversionMissionInfo.txt</c> 的 Level 段数（原版 map size）。
    /// 段结构（原版部署文件实证）：注释行 / 段号数字行 / 表头注释 / 条目行 / "end"。
    /// 装载失败或无段 ⇒ 0（原版 "Dont Have Mission" 同向）。
    /// </summary>
    private int LoadMissionSize(string configuredPath)
    {
        try
        {
            string path = Path.IsPathRooted(configuredPath)
                ? configuredPath
                : Path.Combine(AppContext.BaseDirectory, configuredPath);
            if (!File.Exists(path))
            {
                // 部署布局回退（csproj 复制到输出目录的 Data\Item\MonsterSoulConverter\）。
                string fallback = Path.Combine(AppContext.BaseDirectory, "Data", "Item",
                    "MonsterSoulConverter", Path.GetFileName(configuredPath));
                if (File.Exists(fallback))
                {
                    path = fallback;
                }
            }
            if (!File.Exists(path))
            {
                _log.Warn($"[MonsterSoulConverter] mission file not found: {path} (missionSize=0)");
                return 0;
            }
            int sections = 0;
            foreach (string raw in File.ReadLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("//") || line.StartsWith("end"))
                {
                    continue;
                }
                // 段号行是单独的整数（不带制表符）；条目行以 "ID\tMap\tMonster" 开头（首字段数字+Tab）。
                if (int.TryParse(line, out _) && !line.Contains('\t'))
                {
                    sections++;
                }
            }
            _log.Info($"[MonsterSoulConverter] mission file loaded: sections={sections} path={path}");
            return sections;
        }
        catch (Exception ex)
        {
            _log.Warn($"[MonsterSoulConverter] mission file load failed: {ex.Message} (missionSize=0)");
            return 0;
        }
    }

    private static byte[][] AllMinusOneMissions()
    {
        var missions = new byte[5][];
        for (int i = 0; i < 5; i++)
        {
            missions[i] = new byte[16];
            Array.Fill(missions[i], (byte)0xFF);
        }
        return missions;
    }

    /// <summary>槽内第 <paramref name="k"/> 个任务索引（i32 视图）。</summary>
    private static int MissionSlot(byte[] mission, int k) =>
        System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(mission.AsSpan(4 * k, 4));

    private static void SetMissionSlot(byte[] mission, int k, int value) =>
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(mission.AsSpan(4 * k, 4), value);

    private static byte[] ReadBlob16(System.Data.Common.DbDataReader reader, int ordinal)
    {
        var blob = new byte[16];
        if (!reader.IsDBNull(ordinal) && reader.GetValue(ordinal) is byte[] raw)
        {
            raw.AsSpan(0, Math.Min(16, raw.Length)).CopyTo(blob);
        }
        else
        {
            Array.Fill(blob, (byte)0xFF);   // 原版无行/NULL ⇒ 保留 -1 位型
        }
        return blob;
    }

    private static void AddP(DbCommand cmd, object v, OdbcType t) =>
        cmd.Parameters.Add(new OdbcParameter("@" + Guid.NewGuid().ToString("N").Substring(0, 8), t) { Value = v });
}
