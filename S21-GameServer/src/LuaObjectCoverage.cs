using System.Text;
using System.Text.RegularExpressions;

namespace MuServer.GameServer;

/// <summary>Audit the deployed script contract against actual property reads, separating
/// session mirrors from shadow storage. A readable zero is not proof of a live data source.</summary>
internal static class LuaObjectCoverage
{
    internal static string Build(string scriptRoot)
    {
        var members = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(scriptRoot, "*.lua", SearchOption.AllDirectories))
        {
            string source = File.ReadAllText(file);
            source = Regex.Replace(source, @"--\[(=*)\[[\s\S]*?\]\1\]", "");
            source = Regex.Replace(source, @"--[^\r\n]*", "");
            foreach (Match match in Regex.Matches(source, @"\b(?:lpObj|lpTarget|player)\s*[.:]\s*([A-Za-z_]\w*)(?:\s*\.\s*([A-Za-z_]\w*))?"))
            {
                string member = match.Groups[1].Value;
                if (member == "EffectOption" && match.Groups[2].Success) member += "." + match.Groups[2].Value;
                members[member] = members.GetValueOrDefault(member) + 1;
            }
        }
        var probe = new GameObject(GameObjectTable.NonPlayerSlotCount, null);
        var report = new StringBuilder("# Lua 对象成员覆盖核对\n\n");
        report.AppendLine($"脚本目录：`{Path.GetFullPath(scriptRoot)}`。剔除注释后，lpObj/lpTarget/player 的静态成员共 {members.Count} 项。");
        report.AppendLine("\n“影子存储可读”只表示属性类型与读写已建模，不能当作生产数据已填充。Inventory 的具体物品方法由现有真脚本自检另验。\n");
        report.AppendLine("| 成员 | 调用次数 | 数据来源 |\n|---|---:|---|");
        foreach (var (name, count) in members)
        {
            string status;
            if (name is "Name" or "Account") status = "会话身份字符串（只读）";
            else if (name == "Index") status = "对象槽索引";
            else if (name == "Inventory") status = "会话背包二层代理";
            else if (name.StartsWith("EffectOption.", StringComparison.Ordinal))
                status = GameObjectEffectOption.TryFind(name[13..], out _) ? "效果选项子对象" : "缺口：未知效果选项";
            else if (GameObjectProperties.Find(name) is { } binding && probe.TryGet(name, out _))
                status = GameObjectStorage.HasMirror(binding.Offset) ? "会话镜像" : "影子存储可读；需核对业务填充";
            else status = "缺口：当前对象不可读";
            report.AppendLine($"| `{name}` | {count} | {status} |");
        }
        return report.ToString();
    }
}
