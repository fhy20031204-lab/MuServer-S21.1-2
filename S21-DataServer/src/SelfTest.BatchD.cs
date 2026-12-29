using MuServer.DataServer.Handlers;

namespace MuServer.DataServer;

/// <summary>
/// 批D 自检：ItemDropLimit 可选属性缺省 0、同 DropType 一节点（std::map 语义）、
/// CharacterCore.ReadStr 短缓冲截断。
/// </summary>
internal static class SelfTestBatchD
{
    public static void Run()
    {
        VerifyOptionalAttributeDefaults();
        VerifyDuplicateDropTypeIsSingleNode();
        VerifyReadStrTruncation();
    }

    /// <summary>
    /// 原版 <c>sub_14004F680</c>：八条「属性缺失」缺省支全是 0（不是 -1）。
    /// 每条用例只省略被测属性，其余显式 -1，隔离单条语义。
    /// </summary>
    private static void VerifyOptionalAttributeDefaults()
    {
        const string xml = """
            <ItemDropLimit Enabled="1">
              <ItemList DayOfWeek="4" DropType="10">
                <Item Index="100" IsLuck="-1" IsSkill="-1" IsSetItem="-1" IsExeItem="-1" IsSocket="-1" MaxDrop="1" Name="level-omitted"/>
                <Item Index="101" Level="-1" IsSkill="-1" IsSetItem="-1" IsExeItem="-1" IsSocket="-1" MaxDrop="1" Name="luck-omitted"/>
                <Item Index="102" Level="-1" IsLuck="-1" IsSetItem="-1" IsExeItem="-1" IsSocket="-1" MaxDrop="1" Name="skill-omitted"/>
                <Item Index="103" Level="-1" IsLuck="-1" IsSkill="-1" IsExeItem="-1" IsSocket="-1" MaxDrop="1" Name="set-omitted"/>
                <Item Index="104" Level="-1" IsLuck="-1" IsSkill="-1" IsSetItem="-1" IsSocket="-1" MaxDrop="1" Name="exe-omitted"/>
                <Item Index="105" Level="-1" IsLuck="-1" IsSkill="-1" IsSetItem="-1" IsExeItem="-1" MaxDrop="1" Name="socket-omitted"/>
                <Item Index="106" Level="-1" IsLuck="-1" IsSkill="-1" IsSetItem="-1" IsExeItem="-1" IsSocket="-1" Name="maxdrop-omitted"/>
              </ItemList>
            </ItemDropLimit>
            """;

        ItemDropLimitTable table = ItemDropLimitTable.Parse(xml);
        Assert(table.LoadError is null, "IDL defaults: parse without error");
        Assert(table.RuleCount == 1 && table.EntryCount == 7, "IDL defaults: 1 list / 7 entries");

        byte[] noSocket = [0xFF, 0xFF, 0xFF, 0xFF, 0xFF];
        byte[] withSocket = [0x00, 0xFF, 0xFF, 0xFF, 0xFF];

        // Level 缺省 0 ⇒ 只匹配 0 级
        Assert(table.Match(10, 100, 0, false, false, false, false, noSocket) is not null,
            "IDL defaults: Level omitted = 0 matches level 0");
        Assert(table.Match(10, 100, 1, false, false, false, false, noSocket) is null,
            "IDL defaults: Level omitted = 0 does not match level 1");

        // IsLuck 缺省 0 ⇒ 非 luck 永不命中；luck 走原版怪癖跳过校验
        Assert(table.Match(10, 101, 0, isLuck: false, false, false, false, noSocket) is null,
            "IDL defaults: IsLuck omitted = 0 never matches non-luck item");
        Assert(table.Match(10, 101, 0, isLuck: true, false, false, false, noSocket) is not null,
            "IDL defaults: luck item skips rule IsLuck (original quirk)");

        // IsSkill / IsSetItem / IsExeItem 缺省 0 ⇒ 要求物品真带该属性
        Assert(table.Match(10, 102, 0, false, isSkill: false, false, false, noSocket) is null,
            "IDL defaults: IsSkill omitted = 0 does not match non-skill item");
        Assert(table.Match(10, 102, 0, false, isSkill: true, false, false, noSocket) is not null,
            "IDL defaults: IsSkill omitted = 0 matches skill item");
        Assert(table.Match(10, 103, 0, false, false, isSetItem: false, false, noSocket) is null,
            "IDL defaults: IsSetItem omitted = 0 does not match non-set item");
        Assert(table.Match(10, 103, 0, false, false, isSetItem: true, false, noSocket) is not null,
            "IDL defaults: IsSetItem omitted = 0 matches set item");
        Assert(table.Match(10, 104, 0, false, false, false, isExeItem: false, noSocket) is null,
            "IDL defaults: IsExeItem omitted = 0 does not match non-exe item");
        Assert(table.Match(10, 104, 0, false, false, false, isExeItem: true, noSocket) is not null,
            "IDL defaults: IsExeItem omitted = 0 matches exe item");

        // IsSocket 缺省 0 ⇒ 要求物品真带孔
        Assert(table.Match(10, 105, 0, false, false, false, false, noSocket) is null,
            "IDL defaults: IsSocket omitted = 0 does not match socketless item");
        Assert(table.Match(10, 105, 0, false, false, false, false, withSocket) is not null,
            "IDL defaults: IsSocket omitted = 0 matches socket item");

        // MaxDrop 缺省 0 ⇒ 记录仍在（闸门侧 MaxDrop<1 一律拦）
        ItemDropEntry? maxZero = table.Match(10, 106, 0, false, false, false, false, noSocket);
        Assert(maxZero is not null && maxZero.MaxDrop == 0, "IDL defaults: MaxDrop omitted = 0, entry still present");
    }

    /// <summary>
    /// 原版 <c>sub_14004F680</c> 把 ItemList 插入 <c>std::map&lt;DropType, …&gt;</c>：
    /// 同键只保留首个节点，后一条 ItemList 整条丢弃（含其 DayOfWeek）。
    /// </summary>
    private static void VerifyDuplicateDropTypeIsSingleNode()
    {
        const string xml = """
            <ItemDropLimit Enabled="1">
              <ItemList DayOfWeek="4" DropType="10">
                <Item Index="200" Level="-1" IsLuck="-1" IsSkill="-1" IsSetItem="-1" IsExeItem="-1" IsSocket="-1" MaxDrop="5" Name="first"/>
              </ItemList>
              <ItemList DayOfWeek="5" DropType="10">
                <Item Index="201" Level="-1" IsLuck="-1" IsSkill="-1" IsSetItem="-1" IsExeItem="-1" IsSocket="-1" MaxDrop="5" Name="second"/>
              </ItemList>
            </ItemDropLimit>
            """;

        ItemDropLimitTable table = ItemDropLimitTable.Parse(xml);
        Assert(table.LoadError is null, "IDL dup: parse without error");
        Assert(table.RuleCount == 1, "IDL dup: same DropType keeps one node");
        Assert(table.EntryCount == 1, "IDL dup: later ItemList discarded entirely");

        byte[] noSocket = [0xFF, 0xFF, 0xFF, 0xFF, 0xFF];
        Assert(table.Match(10, 200, 0, false, false, false, false, noSocket) is not null,
            "IDL dup: first list matchable");
        Assert(table.Match(10, 201, 0, false, false, false, false, noSocket) is null,
            "IDL dup: second list not merged");

        var wednesday = new DateTime(2026, 10, 21, 10, 0, 0);   // DayOfWeek=4
        var thursday = new DateTime(2026, 10, 22, 10, 0, 0);    // DayOfWeek=5
        Assert(table.TakeDueRules(wednesday).Count == 1, "IDL dup: first DayOfWeek due");
        Assert(table.TakeDueRules(thursday).Count == 0, "IDL dup: discarded second DayOfWeek never due");
    }

    /// <summary>ReadStr 短缓冲按剩余长度截断，不抛 ArgumentException；NUL 终止与 GBK 解码不变。</summary>
    private static void VerifyReadStrTruncation()
    {
        byte[] shortBuffer = new byte[10];
        shortBuffer[8] = (byte)'A';
        shortBuffer[9] = (byte)'B';
        Assert(CharacterCore.ReadStr(shortBuffer, 8, 11) == "AB",
            "ReadStr: len clamped to remaining 2 bytes");

        byte[] nulTerminated = new byte[10];
        nulTerminated[8] = (byte)'A';
        nulTerminated[9] = 0;
        Assert(CharacterCore.ReadStr(nulTerminated, 8, 11) == "A",
            "ReadStr: NUL terminates inside clamped range");

        Assert(CharacterCore.ReadStr(shortBuffer, 10, 5) == string.Empty,
            "ReadStr: off == Length returns empty");

        byte[] gbk = new byte[10];
        gbk[8] = 0xD6;
        gbk[9] = 0xD0;
        Assert(CharacterCore.ReadStr(gbk, 8, 11) == "中",
            "ReadStr: GBK decode preserved after clamp");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("[BatchD] self test failed: " + message);
        }
    }
}
