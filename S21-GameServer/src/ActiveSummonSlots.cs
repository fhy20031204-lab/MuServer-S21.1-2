namespace MuServer.GameServer;

/// <summary>
/// ★ 四件前置② —— <b>会话激活物品三元组</b>(原版会话 <c>+1348..+1363</c>)的行为兼容实装。
///
/// <para><b>语义(一手伪码,2026-09-20 取证,见
/// docs/会话引用三元组_1360_取证_2026-09-20.md)</b>:召唤/跟随类物品被「激活」后,
/// 会话对象上留下三组引用 —— 每组 = 激活物品的 itemID(DWORD)+ <b>来源背包槽号</b>(BYTE)。
/// 扣背包槽时(<c>sub_140391CB0</c> 开头)三组来源槽号逐一与被扣槽比对,命中 ⇒
/// 经 <c>sub_140377D50</c> 清组状态并发 6B 客户端通知。</para>
///
/// <para><b>组语义(一手)</b>:激活入口 <c>sub_140377EB0</c> 的 <c>v11</c> ——
/// 物品表「列2==20 ∧ 列3==79」(召唤类)⇒ 组 0;其余 ⇒ 组 1;
/// <c>+1363</c> 即该组号。组 2(<c>+1356/+1362</c>)目前只有清理侧证据
/// (<c>sub_140391CB0</c> 比对了 +1362),<b>激活写点未取证</b>(遗留账)——
/// 本类照实保留三组槽位,组 2 恒空直到取证补上。</para>
///
/// <para><b>★ 对总账 §19.2-2 的两处订正(实装即固化)</b>:</para>
/// <list type="number">
/// <item><c>sub_140377D50(slot = -1)</c> 的 <c>-1</c> 是<b>子码 0xFF</b>(第 3 参,
/// 255=移除 / 254=激活),不是写入值;真正的清理写入是「itemID:=-1 ∧ 槽号:=0xFF」。</item>
/// <item>只清 +1360/1361/1362 槽号不够 —— <b>itemID 与组号必须一并清</b>,且原版清理
/// 以「发 6B 通知帧」收尾。本类 <see cref="ClearReferenceForSlot"/> 返回被清的组号,
/// 通知帧的发送决策留给调用方。★ <b>2026-09-20 第十四轮订正</b>:该 6B 帧的<b>字节域已取证</b>
/// —— <c>C1 06 BF 20 ⟨槽号⟩ ⟨子码⟩</c>(常量 <c>549390017 = 0x20BF06C1</c>,[4]=槽号、
/// [5]=子码 254/255,实发长度 6,一手反汇编 <c>sub_140377D50</c>),
/// 构造器 = <see cref="ItemFamilyProtocol.BuildSummonRefNotify"/> + 金标向量 <c>summon-ref-notify-6B</c>。
/// ⚠ 但**发送决策**仍不可忠实决定:它要 <c>sub_1403780A0</c> 返 1,而那要过三重未建模的门
/// (物品类型表列3/4 · <c>record+248</c> · 500 项全局表) —— 详见该构造器的文档。</item>
/// </list>
///
/// <para><b>接线现状(诚实登记)</b>:激活入口(子码 254)依赖 500 项全局表与物品类型表,
/// 均未取证 ⇒ <b>本类不实装激活</b>;移除联动(扣背包第一件事)以
/// <see cref="ClearReferenceForSlot"/> 就位。★ <b>2026-09-20 更新</b>:
/// 生产调用点**已有两处** —— 0x23 Drop 成功路径(扣源槽前)与 0x26 Use 消耗清空分支
/// (经 <c>CustomJewelTable.ProcessFallback</c>);总账 §二十四 / §二十七。
/// 仍缺:0x22 入包是**增**不是减,无需联动;<c>sub_140394300</c> 的两个移除点
/// (归 0x24 Move)未实装。激活侧(<see cref="TryActivate"/>)仍只由自检消费 —— 与「不伪造成功」规矩一致。</para>
///
/// <para><b>⚠ 偏移绑对象(本取证最大的坑)</b>:原版 <c>+1348..+1363</c> 在
/// CBossFightSystem(怪物索引表)与 PersonalShopReqDB(请求数据)上是**完全不同的字段**;
/// 本类只表达<b>会话对象</b>视角。跨对象复用本结构 = 假实装。</para>
/// </summary>
internal sealed class ActiveSummonSlots
{
    /// <summary>组数 —— 原版清理侧比对 +1360/1361/1362 三处。</summary>
    public const int GroupCount = 3;

    /// <summary>空来源槽哨兵 —— 原版 <c>0xFF</c>(占用门判 <c>!= 0xFF</c>)。</summary>
    public const byte EmptySourceSlot = 0xFF;

    /// <summary>空 itemID 哨兵 —— 原版写 <c>-1</c>(DWORD)。</summary>
    public const int EmptyItemId = -1;

    /// <summary>激活子码 —— <c>sub_140377D50</c> 第 3 参;254=激活(→ sub_140377EB0)。</summary>
    public const byte NotifyActivate = 254;

    /// <summary>移除子码 —— 255=移除(→ sub_1403780A0);★ 总账「slot=-1」的订正点。</summary>
    public const byte NotifyRemove = 255;

    private readonly int[] _itemIds = [EmptyItemId, EmptyItemId, EmptyItemId];
    private readonly byte[] _sourceSlots = [EmptySourceSlot, EmptySourceSlot, EmptySourceSlot];

    /// <summary>原版 <c>+1363</c>:激活时写组号(0=召唤类 / 1=非召唤类);
    /// <c>sub_1403EA210</c> 另见写 2(语义未取证)。清理侧本类不回写它 —— 原版
    /// <c>sub_1403780A0</c> 移除时写的是「被移除物品的召唤类旗」,不还原组号。</summary>
    public byte ActiveGroup { get; set; }

    /// <summary>组 0/1/2 的激活 itemID(原版 <c>+1348+4n</c>;哨兵 <see cref="EmptyItemId"/>)。</summary>
    public int GetItemId(int group) => _itemIds[group];

    /// <summary>组 0/1/2 的来源背包槽(原版 <c>+1360+n</c>;哨兵 <see cref="EmptySourceSlot"/>)。</summary>
    public byte GetSourceSlot(int group) => _sourceSlots[group];

    /// <summary>
    /// ★ 扣背包联动 —— 原版 <c>sub_140391CB0</c> 开头的三次比对
    /// (<c>if (*(u8*)(sess+1360+n) == slot) ⇒ 走移除</c>)。
    /// </summary>
    /// <param name="sourceSlot">被扣/被移除的背包槽号。</param>
    /// <param name="removedGroup">输出:被清的组号(仅返回 true 时有意义)。</param>
    /// <returns><c>true</c> = 命中并已清该组(调用方应走 6B 通知的决策点);
    /// <c>false</c> = 无引用。</returns>
    public bool ClearReferenceForSlot(byte sourceSlot, out int removedGroup)
    {
        for (int group = 0; group < GroupCount; ++group)
        {
            if (_sourceSlots[group] != sourceSlot)
            {
                continue;
            }

            _itemIds[group] = EmptyItemId;
            _sourceSlots[group] = EmptySourceSlot;
            removedGroup = group;
            return true;
        }

        removedGroup = -1;
        return false;
    }

    /// <summary>
    /// ★ 激活写入 —— 按 <c>sub_140377EB0</c> 的字段形状(组号由调用方按物品类型决定:
    /// 召唤类(表 20/79)⇒ 0,其余 ⇒ 1)。⚠ <b>生产未接线</b>:入口依赖的 500 项全局表
    /// 与物品类型表未取证;仅供自检与后续 0x26 二级分发接线。
    /// </summary>
    /// <returns><c>false</c> = 该组已被占用(原版报 902),调用方不得覆盖。</returns>
    public bool TryActivate(int group, int itemId, byte sourceSlot)
    {
        if (_sourceSlots[group] != EmptySourceSlot)
        {
            return false;                       // 原版:!= 0xFF ⇒ 消息 902 拒
        }

        _itemIds[group] = itemId;
        _sourceSlots[group] = sourceSlot;
        ActiveGroup = (byte)group;              // 原版:*(BYTE*)(a2+1363) = v11
        return true;
    }

    /// <summary>测试/诊断视图 —— 三组快照(不暴露可变内部)。</summary>
    public (int ItemId, byte SourceSlot)[] Snapshot()
    {
        var result = new (int, byte)[GroupCount];
        for (int i = 0; i < GroupCount; ++i)
        {
            result[i] = (_itemIds[i], _sourceSlots[i]);
        }

        return result;
    }
}
