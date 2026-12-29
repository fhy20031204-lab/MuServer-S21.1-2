using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>MagicField 表装载结果（机器账）。</summary>
internal sealed record MagicFieldLoadReport
{
    public bool Ok => Error is null;
    public string? Error { get; init; }

    /// <summary><c>&lt;Field&gt;</c> 行数（MagicFieldInfo）。</summary>
    public int FieldCount { get; init; }

    /// <summary><c>&lt;Effect&gt;</c> 行数（MagicFieldBuffInfo）。</summary>
    public int EffectCount { get; init; }
}

/// <summary>
/// MagicField 表（原版 <c>xmmword_147122C40</c> / <c>C50</c> 两块直索引缓冲）的真实数据源装载器 ——
/// 源文件 <c>Data/Skill/EnhanceSkillTree/EnhanceSkillTreeMagicField.xml</c>
/// （原版经 <c>[PathInfo] EnhanceSkillTreeMagicField</c> 键取路径，编排器 <c>sub_140440320</c>）。
///
/// <para><b>一手取证（第四十四轮）</b>，伪码见 <c>.ida-mcp/_magicfield_loader.c</c>：
/// 加载器 <c>sub_14028A6E0</c>（0x1001 B）。两个子节各自直索引入表：</para>
/// <list type="bullet">
/// <item><b>MagicFieldInfo → 20 B/条，Type 直索引</b>（写点 = <c>5 * Type</c> dword）：
///   Type/Class/DisappearSec 走 strtol；<b>CooldownSec = 1000 × strtol</b>（秒 → 毫秒）；
///   BaseRate 走 strtod。缺属性一律落 0（原版 LABEL 分支同形）。</item>
/// <item><b>MagicFieldBuffInfo → 60 B/条，ID 直索引</b>（写点 = <c>60 * ID</c>）：
///   15 槽逐字段见 <see cref="MagicFieldTable.BuffDefinition"/>；
///   ★ 混用 strtol（EffectRateBase/DamagePer/DamageMultiplier/PoisonMultiplier）与
///   strtod（其余数值字段），解析序 = 属性序 = 记录槽序（v158→v23→…→v142 链已逐段核对）；
///   <c>Name</c> 属性无读者、不解析。</item>
/// </list>
/// </summary>
internal static class MagicFieldXmlLoader
{
    /// <summary>根元素名。</summary>
    public const string Root = "MagicField";

    public static (
        IReadOnlyList<MagicFieldTable.FieldDefinition> Fields,
        IReadOnlyList<MagicFieldTable.BuffDefinition> Buffs) Load(
        string path,
        ServerLog? log,
        out MagicFieldLoadReport report)
    {
        List<MagicFieldTable.BuffDefinition> buffs = LoadBuffs(path, log, out MagicFieldLoadReport inner);
        report = inner;
        return (LoadFields(path, log, ref report, buffs), buffs);
    }

    private static List<MagicFieldTable.FieldDefinition> LoadFields(
        string path,
        ServerLog? log,
        ref MagicFieldLoadReport report,
        List<MagicFieldTable.BuffDefinition> buffs)
    {
        var fields = new List<MagicFieldTable.FieldDefinition>();
        if (!TryOpen(path, Root, log, out XDocument? document, ref report))
        {
            return fields;
        }

        XElement? info = document!.Root!.Element("MagicFieldInfo");
        if (info is null)
        {
            log?.Warn($"[MagicField] 无 <MagicFieldInfo> 节：{path}");
        }
        else
        {
            foreach (XElement element in info.Elements("Field"))
            {
                fields.Add(new MagicFieldTable.FieldDefinition(
                    GetInt(element, "Type", 0),
                    GetInt(element, "Class", 0),
                    // ★ 2026-10-31 补（E35）：原版装载器对 DisappearSec 与 CooldownSec 是
                    //   同一段的两个 `1000 * strtol`（sub_14028A6E0 实读，shard_012）——
                    //   表里两列都是秒、运行期都按毫秒比。此前只乘了 CooldownSec ⇒ 量纲差千倍。
                    1000 * GetInt(element, "DisappearSec", 0),
                    // ★ 原版装载期 1000 * strtol —— 表里存的是秒，运行期比的是毫秒。
                    1000 * GetInt(element, "CooldownSec", 0),
                    (float)GetDouble(element, "BaseRate", 0.0)));
            }
        }

        report = report with { FieldCount = fields.Count, EffectCount = buffs.Count };
        log?.Info($"[MagicField] 装载完成：Field {fields.Count} / Effect {buffs.Count}");
        return fields;
    }

    private static List<MagicFieldTable.BuffDefinition> LoadBuffs(
        string path,
        ServerLog? log,
        out MagicFieldLoadReport report)
    {
        report = new MagicFieldLoadReport();
        var buffs = new List<MagicFieldTable.BuffDefinition>();
        if (!TryOpen(path, Root, log, out XDocument? document, ref report))
        {
            return buffs;
        }

        XElement? buffInfo = document!.Root!.Element("MagicFieldBuffInfo");
        if (buffInfo is null)
        {
            log?.Warn($"[MagicField] 无 <MagicFieldBuffInfo> 节：{path}");
            return buffs;
        }

        foreach (XElement element in buffInfo.Elements("Effect"))
        {
            buffs.Add(new MagicFieldTable.BuffDefinition(
                GetInt(element, "ID", 0),
                GetInt(element, "EffectTimeSec", 0),
                GetInt(element, "EffectCountBase", 0),
                GetInt(element, "EffectRateBase", 0),
                GetInt(element, "DamagePer", 0),
                (float)GetDouble(element, "AddDamageBase", 0.0),
                GetInt(element, "DamageMultiplier", 0),
                (float)GetDouble(element, "Defense", 0.0),
                (float)GetDouble(element, "AddDefenseBase", 0.0),
                (float)GetDouble(element, "AttackSpeed", 0.0),
                (float)GetDouble(element, "AddAttackSpeedBase", 0.0),
                (float)GetDouble(element, "PoisonDamage", 0.0),
                (float)GetDouble(element, "PoisonDamageRange", 0.0),
                (float)GetDouble(element, "AddPoisonDamageBase", 0.0),
                GetInt(element, "PoisonMultiplier", 0)));
        }

        return buffs;
    }

    private static bool TryOpen(
        string path,
        string rootName,
        ServerLog? log,
        out XDocument? document,
        ref MagicFieldLoadReport report)
    {
        document = null;
        if (!File.Exists(path))
        {
            string error = $"表文件缺失：{path}";
            log?.Warn($"[MagicField] {error}");
            report = report with { Error = error };
            return false;
        }

        try
        {
            document = XDocument.Load(path);
        }
        catch (Exception ex)
        {
            string error = $"解析失败：{path}（{ex.GetType().Name}: {ex.Message}）";
            log?.Warn($"[MagicField] {error}");
            report = report with { Error = error };
            return false;
        }

        if (document.Root is null || document.Root.Name.LocalName != rootName)
        {
            string error = $"根元素不是 <{rootName}>：{path}（实得 <{document.Root?.Name.LocalName ?? "null"}>）";
            log?.Warn($"[MagicField] {error}");
            report = report with { Error = error };
            return false;
        }

        return true;
    }

    private static int GetInt(XElement element, string attribute, int fallback)
    {
        XAttribute? value = element.Attribute(attribute);
        if (value is null)
        {
            return fallback;
        }

        return int.TryParse(value.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
            ? parsed
            : fallback;
    }

    private static double GetDouble(XElement element, string attribute, double fallback)
    {
        XAttribute? value = element.Attribute(attribute);
        if (value is null)
        {
            return fallback;
        }

        return double.TryParse(value.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)
            ? parsed
            : fallback;
    }
}
