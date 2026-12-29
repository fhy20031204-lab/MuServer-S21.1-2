using System.Globalization;
using System.Xml.Linq;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// BattlePass 运行时状态 —— 对应原版调度对象的三字段 + 场景事件号：
/// <c>ID = a1+32</c>（u32）· <c>StartDate = a1+72</c>（u64，Unix 秒）·
/// <c>EndDate = a1+112</c>（u64，Unix 秒）· 事件号 = 调用方 <c>a3</c>。
/// </summary>
internal readonly record struct BattlePassState(uint Id, ulong StartDate, ulong EndDate, uint EventNumber);

/// <summary>
/// 调度器 10s 扫描的判决结果 —— <b>数值即原版 0x90/02 帧 [30..33] 的事件号</b>
/// （一手伪码 <c>sub_140010DB0</c>：<c>local_a8 = 1</c> 开季 / <c>local_a8 = 2</c> 无激活季；
/// 注册推送 <c>sub_140012610</c> 的 <c>a3 = 0</c> 不在此枚举内）。
/// </summary>
internal enum BattlePassEvent : uint
{
    /// <summary>无变化（激活季仍是当前 ID / 无激活季但事件 2 已发过）⇒ 不写库、不广播。</summary>
    None = 0,

    /// <summary>激活季 ID 变化 ⇒ 清旧季任务行 + INSERT 行 + 广播事件 1。</summary>
    SeasonStart = 1,

    /// <summary>无激活季且尚未广播过 ⇒ 广播事件 2（字段取当前状态），此后不再重复。</summary>
    NoActiveSeason = 2,
}

/// <summary>
/// BattlePass 激活季状态源 —— 原版调度器 <c>sub_140010DB0</c> 的等价物。
///
/// <para><b>原版证据</b>（一手伪码 <c>sub_140010DB0</c>）：调度对象持一个 88 字节步长的
/// Schedule 向量（<c>a1+8/+16</c>），条目时间在 <c>+40</c>（起）/ <c>+80</c>（止）；
/// 每 10s（<c>GetTickCount() - *(a1+120) &gt;= 0x2710</c>）用 <c>time64(nullptr)</c> +
/// <c>difftime64</c> 扫描 <c>start &lt; now &lt; end</c> 的条目。命中且 ID 变化时：
/// <c>UPDATE BattlePassDailyMissionInfo</c>（旧 ID）→ 置 <c>a1+32/+72/+112</c> →
/// <c>INSERT INTO BattlePassSchedule(BattlePassID,tStartDate,tEndDate)</c> →
/// 向 20 槽广播（事件号 <b>1</b>=开季）；无命中时广播 <b>2</b>=无激活季。
/// 注册链（<c>sub_140012610</c>，<c>a3=0</c>）只发当前状态，事件号 <b>0</b>。</para>
///
/// <para><b>原版装载链</b>（2026-09-25 IDA MCP 一手取证 · 会话 C2A69A79）：</para>
/// <list type="bullet">
///   <item>XML 路径来自 INI 键 <c>BattlePassPath</c>（字符串 @ <c>0x140094248</c>，与
///     <c>ItemDropLimitPath</c> / <c>ImperialGuardianRenewalMinute</c> 同表）；</item>
///   <item>装载器 = <c>sub_1400106D0(a1, const char *path)</c>：<c>fopen</c> → 手写 DOM（<c>sub_1400038F0</c>）
///     → 逐节点比对 <c>"BattlePass"</c>(@0x140091c08) / <c>"Schedule"</c>(@0x140091c20) / <c>"Info"</c>
///     + 属性 <c>"ID"</c> / <c>"StartDate"</c>(@0x140091c38) / <c>"EndDate"</c>(@0x140091c48)；
///     失败记 <c>"Error - %s file load failed! (%s)"</c>；</item>
///   <item>条目 = 88 字节 <c>{ dword ID; string StartStr; time64 StartT@+40; string EndStr; time64 EndT@+80 }</c>
///     （<c>sub_140010D30</c> 逐字段拷出，含 16 字节 SSO 短串判定）⇒ <b>日期确为 Unix 秒</b>，
///     DB 列 <c>tStartDate/tEndDate</c> 亦以 <c>%d</c> 整数存（<c>INSERT INTO BattlePassSchedule</c>）。</item>
/// </list>
///
/// <para><b>日期串 → time64 已定案</b>（2026-09-25 一手伪码 <c>sub_140010550</c>；装载器两处调用
/// <c>0x140010b74</c>(StartDate) / <c>0x140010bf1</c>(EndDate)）：
/// <c>strtok</c>（分隔符 <c>'-' ':' ' '</c>）取 年/月/日/时/分 → <c>Tm.tm_sec = 59</c> → <c>mktime64(&amp;Tm)</c>，
/// <c>tm_isdst = -1</c> ⇒ **按本地时间**折算成 UTC epoch 秒（与 <c>time64</c>/<c>difftime64</c> 同一时基）。
/// ⇒ 本实现按**本地时间**、**秒固定 59** 折算，与之一致；非法日期原版 <c>throw ATL::CAtlException(0x80004005)</c>。</para>
/// </summary>
internal sealed class BattlePassSchedule
{
    /// <summary>原版未激活过任何季时注册推送的观测常量（10 次 A/B 采样一致；脱壳 exe .data 加密，无法文件侧取证）。</summary>
    public static readonly BattlePassState IdleState = new(0xFFFF42E7, 0xFFFF, 0, 0);

    private readonly List<(uint Id, DateTime Start, DateTime End)> _entries = new();
    private readonly string? _loadError;

    public BattlePassSchedule(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                Load(path);
            }
            else
            {
                _loadError = $"not found: {path}";
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _loadError = ex.Message;
        }
    }

    /// <summary>成功解析的 Schedule 条目数（0 = 未加载到任何激活季）。</summary>
    public int EntryCount => _entries.Count;

    /// <summary>加载失败原因（null = 已成功加载文件）；供启动日志点名，不静默。</summary>
    public string? LoadError => _loadError;

    /// <summary>
    /// 根开关（P1-7，2026-10-24）：原版装载时读一次按名开关（写 <c>:11801</c> / 调度器读
    /// <c>:12042</c> <c>if (*param_1 == '\0') return;</c>）。开关 = 根元素 <c>Enabled</c> 属性
    /// （部署文件实证 <c>&lt;BattlePass Enabled="1" ...&gt;</c>；原版判据 = 属性首字符为 '1'，
    /// <c>:11786-11788</c>）。属性名串未在伪码直接定位（G5 证据不足 #6），按部署文件推断。
    /// false ⇒ 调度器静默停摆（不开季、不广播）。
    /// </summary>
    public bool RootEnabled { get; private set; }

    /// <summary>
    /// 解析 <paramref name="nowLocal"/> 时刻的 BattlePass 状态。事件号固定 0（注册场景），
    /// 由 <see cref="RegistrationPushFrames"/> 决定是否覆盖。
    ///
    /// <para><b>「粘性」语义</b>（一手伪码 <c>sub_140010DB0</c> 定案）：原版只在扫描命中
    /// <c>start &lt; now &lt; end</c> 的条目**且其 ID 与当前状态不同**时才写
    /// <c>a1+32/+72/+112</c>，**季结束后并不清空** ⇒ 状态保留最近一季。故本方法取
    /// 「已开始（<c>start &lt;= now</c>）中**最近**的一季」：季间空档与末季结束后都自然回到
    /// 上一季，只有**从未有任何季开始**时才是 fresh-start 的 <see cref="IdleState"/>。</para>
    /// </summary>
    public BattlePassState Resolve(DateTime nowLocal)
    {
        (uint Id, DateTime Start, DateTime End)? latest = null;
        foreach ((uint id, DateTime start, DateTime end) in _entries)
        {
            if (start < nowLocal && (latest is null || start > latest.Value.Start))
            {
                latest = (id, start, end);
            }
        }
        return latest is null
            ? IdleState
            : new BattlePassState(latest.Value.Id, ToUnixSeconds(latest.Value.Start), ToUnixSeconds(latest.Value.End), 0);
    }

    /// <summary>
    /// <b>严格激活窗口</b>：<c>Start &lt; nowLocal &lt; End</c>（两侧均不含）。
    /// 一手伪码 <c>sub_140010DB0</c>：<c>difftime(entry+0x50, now) &gt; 0 &amp;&amp; difftime(now, entry+0x28) &gt; 0</c>
    /// —— 精确落在起/止秒上都不算激活。重叠时取 XML 顺序里的**第一条**（原版命中即
    /// <c>break</c>/跳过后面的条目）。
    /// 与 <see cref="Resolve"/> 的「粘性」语义刻意不同：调度器的季切换判定只认严格窗口。
    /// </summary>
    public bool TryGetActive(DateTime nowLocal, out BattlePassState active)
    {
        foreach ((uint id, DateTime start, DateTime end) in _entries)
        {
            if (start < nowLocal && nowLocal < end)
            {
                active = new BattlePassState(id, ToUnixSeconds(start), ToUnixSeconds(end), 0);
                return true;
            }
        }
        active = default;
        return false;
    }

    /// <summary>
    /// 10s 扫描的**纯判决**（不碰 DB、不发帧，供台架逐分支钉死）：
    /// <list type="bullet">
    /// <item>有激活季且 <c>active.Id != current.Id</c> ⇒ <see cref="BattlePassEvent.SeasonStart"/>，
    ///   <paramref name="emit"/> = 激活季三字段 + 事件号 <b>1</b>（原版 <c>local_a8 = 1</c>）；</item>
    /// <item>有激活季且 ID 相同 ⇒ <see cref="BattlePassEvent.None"/>（原版不写库、不广播，
    ///   且同样跳过下面的空闲支）；</item>
    /// <item>无激活季且 <paramref name="idleBroadcastSent"/> = false ⇒
    ///   <see cref="BattlePassEvent.NoActiveSeason"/>，<paramref name="emit"/> = **当前状态原字段** +
    ///   事件号 <b>2</b>（原版 <c>local_a8 = 2</c>，ID/起/止取自 <c>a1+0x20/+0x48/+0x70</c>）；</item>
    /// <item>无激活季且已广播过 ⇒ <see cref="BattlePassEvent.None"/>（原版 <c>a1+0x7C == 1</c> 即跳过）。</item>
    /// </list>
    /// 事件 1 之后调用方须把 <paramref name="idleBroadcastSent"/> 复位（原版 <c>param_1[0x7C] = 0</c>）。
    /// </summary>
    public BattlePassEvent Decide(
        BattlePassState current, bool idleBroadcastSent, DateTime nowLocal, out BattlePassState emit)
    {
        if (TryGetActive(nowLocal, out BattlePassState active))
        {
            if (active.Id != current.Id)
            {
                emit = active with { EventNumber = (uint)BattlePassEvent.SeasonStart };
                return BattlePassEvent.SeasonStart;
            }

            emit = current;
            return BattlePassEvent.None;
        }

        if (idleBroadcastSent)
        {
            emit = current;
            return BattlePassEvent.None;
        }

        emit = current with { EventNumber = (uint)BattlePassEvent.NoActiveSeason };
        return BattlePassEvent.NoActiveSeason;
    }

    /// <summary>
    /// BattlePassSchedule 行的 DB 取值（INSERT/WHERE 共用，纯函数便于台架断言）：
    /// ID 按 32 位有符号（原版 <c>%d</c> 传 <c>*(int *)(a1+0x20)</c>），日期按 Unix 秒整数
    /// （原版 <c>%d</c> 传 <c>*(u64 *)(a1+0x48/+0x70)</c>，列为整型秒）。
    /// </summary>
    public static (int BattlePassId, long StartDate, long EndDate) ScheduleRow(BattlePassState state) =>
        (unchecked((int)state.Id), unchecked((long)state.StartDate), unchecked((long)state.EndDate));

    private void Load(string path)
    {
        XDocument doc = XDocument.Load(path);
        // 根开关（原版 :11786-11801）：根元素 Enabled 属性首字符 '1' ⇒ 开；缺失/非 '1' ⇒ 关。
        string? enabledText = doc.Root?.Attribute("Enabled")?.Value;
        RootEnabled = enabledText is not null && enabledText.TrimStart().StartsWith('1');
        foreach (XElement info in doc.Descendants("Schedule").Elements("Info"))
        {
            string? idText = info.Attribute("ID")?.Value;
            string? startText = info.Attribute("StartDate")?.Value;
            string? endText = info.Attribute("EndDate")?.Value;
            // 属性缺失 ⇒ 跳过（原版对 NULL 属性无显式防护；此处取更保守的一侧，登记为已知偏差）。
            if (idText is null || startText is null || endText is null) continue;
            if (!uint.TryParse(idText, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint id)) continue;
            // 日期串存在但非法 ⇒ 抛（★ 对齐原版 sub_140010550 的 throw ATL::CAtlException(0x80004005)）。
            DateTime start = ParseDate(startText);
            DateTime end = ParseDate(endText);
            _entries.Add((id, start, end));
        }
    }

    private static readonly char[] DateSeparators = { '-', ':', ' ' };

    /// <summary>
    /// 复刻原版 <c>sub_140010550</c>（2026-09-25 一手伪码定案）：
    /// <c>strtok</c>（分隔符 <c>'-' ':' ' '</c>）取 5 段 → 年/月/日/时/分；
    /// <b>秒硬编码 59</b>（<c>Tm.tm_sec = 59</c>，不解析）；校验 <c>年≥1970 · 月1-12 · 日1-31 · 时0-23 · 分0-59</c>；
    /// 非法即抛（原版 = <c>throw ATL::CAtlException(0x80004005)</c>）。
    /// 日超过当月天数时按 <c>mktime</c> 的归一化语义顺延（如 2/31 → 3/2），**不抛** —— 与 <c>mktime64</c> 一致。
    /// 串长须 1..20（原版 <c>strlen-1 &gt; 0x13</c> 即返回 0）。
    /// </summary>
    private static DateTime ParseDate(string text)
    {
        string trimmed = text.Trim();
        if (trimmed.Length < 1 || trimmed.Length > 20)
        {
            throw new InvalidDataException($"BattlePass date '{text}' length out of 1..20");
        }
        string[] parts = trimmed.Split(DateSeparators, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 5 ||
            !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int year) ||
            !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int month) ||
            !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int day) ||
            !int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int hour) ||
            !int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out int minute))
        {
            throw new InvalidDataException($"BattlePass date '{text}' is not 'yyyy-MM-dd HH:mm'");
        }
        if (year < 1970 || year > 9999 || month < 1 || month > 12 || day < 1 || day > 31 || hour > 23 || minute > 59)
        {
            throw new InvalidDataException($"BattlePass date '{text}' has an out-of-range field");
        }
        // 秒固定 59（原版 Tm.tm_sec = 59）；日按 mktime 归一化（2/31 → 3/2）。
        return new DateTime(year, month, 1, hour, minute, 59, DateTimeKind.Local).AddDays(day - 1);
    }

    /// <summary>
    /// 折算成 Unix 秒。⚠ 直接 <c>new DateTimeOffset(value)</c> —— **让 <c>Kind</c> 生效**
    /// （Local ⇒ 按本机时区偏移，Utc ⇒ 按 0）。
    /// 原先写作 <c>SpecifyKind(value, Local)</c>：那会把 <c>Kind</c> 强制回本地，
    /// 于是「把 <c>ParseDate</c> 的 Kind 改成 Utc」这一变异**语义等价**、测试抓不到
    /// （2026-09-25 变异检查实测跑绿 ⇒ 改掉，使断言真能区分本地/UTC）。
    /// </summary>
    private static ulong ToUnixSeconds(DateTime value) =>
        (ulong)new DateTimeOffset(value).ToUnixTimeSeconds();
}
