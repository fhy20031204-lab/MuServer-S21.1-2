namespace MuServer.JoinServer;

/// <summary>
/// <c>HardwareIdExceptionList.txt</c>: HWIDs exempt from the per-HWID
/// concurrent connection limit. Native <c>FUN_140004C40</c> (this dump names
/// functions <c>FUN_</c> + lowercase hex, not <c>sub_</c>) stores the file's strings
/// in a flat <c>std::set&lt;std::string&gt;</c> — it has <b>no</b> section index
/// (report §7.2: the "section 0 / section 1" model only holds for
/// <c>FUN_1400049b0</c>). <c>FUN_140006730</c> returns 0 when the HWID is present,
/// so the only consumers -- the restore and connect-short limit gates -- treat
/// the machine as having no connections. The list does NOT exempt a HWID from
/// BanMacInfo.
/// The set compares case-sensitively and native never folds case on an HWID,
/// so membership is ordinal -- the same rule the connection table uses.
/// </summary>
internal sealed class HardwareIdExceptionList
{
    private readonly object _gate = new();
    private readonly HashSet<string> _hardwareIds = new(StringComparer.Ordinal);

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _hardwareIds.Count;
            }
        }
    }

    /// <summary>
    /// Reason <c>HardwareIdExceptionList.txt</c> could not be read (<c>null</c>
    /// when it was read, or when it is simply absent). Set by
    /// <see cref="Load"/> from <see cref="AccessListScript.Load(string, out string?)"/>;
    /// it never changes the membership rule below, it only gives the host
    /// something to log instead of dying in its constructor.
    /// <para>
    /// ⚠ 2026-10-24 订正（报告 §7.2）：旧注释称「缺文件 = 合法的原生配置」——
    /// <b>不成立</b>。原生 loader 的 open 失败支汇入不返回的抛出尾
    /// （<c>C:2932-2944</c>）⇒ 原版缺文件起不来；主侧降级为空集是工程决策，
    /// 不得标成「与原版同向」。
    /// </para>
    /// </summary>
    public string? ListLoadError { get; private set; }

    public static HardwareIdExceptionList Load(string path)
    {
        var list = new HardwareIdExceptionList();
        list.Reload(path);
        return list;
    }

    /// <summary>
    /// F-3 (缺口总账 2026-10-26 §四): headless hot reload — clears and refills the
    /// set in place under <see cref="_gate"/>, so the limit gates never observe a
    /// half-loaded list.
    /// </summary>
    public void Reload(string path)
    {
        AccessListScript script = AccessListScript.Load(path, out string? error);
        var values = new HashSet<string>(StringComparer.Ordinal);
        if (script.TryGetSection(0, out IReadOnlyList<string> section))
        {
            foreach (string value in section)
            {
                string normalized = value.Trim();
                if (normalized.Length > 0)
                {
                    values.Add(normalized);
                }
            }
        }

        lock (_gate)
        {
            _hardwareIds.Clear();
            foreach (string value in values)
            {
                _hardwareIds.Add(value);
            }

            ListLoadError = error;
        }
    }

    public bool Contains(string hardwareId)
    {
        if (string.IsNullOrWhiteSpace(hardwareId))
        {
            return false;
        }

        lock (_gate)
        {
            return _hardwareIds.Contains(hardwareId.Trim());
        }
    }
}
