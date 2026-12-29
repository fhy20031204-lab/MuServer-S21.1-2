using System.Runtime.CompilerServices;

namespace MuServer.GameServer;

/// <summary>
/// 380 物品选项施加 —— 复刻 <c>sub_1402B7F40</c>（原版在 <c>sub_1404018B0</c>
/// 里以 <c>a3=1</c>（引导轮，空跑）与 <c>a3=0</c>（终轮，真施加）各调一次）。
///
/// <para><b>两道门</b>（逐字照抄伪码）：</para>
/// <code>
/// slot[+6]  &lt;= 0x2BFF            // 主码有效
/// slot[+228] != 0                  // m_IsValidItem（属性计算候选）
/// (signed char)slot[+254] &lt; 0      // 0x80 = a3[9] bit3（380 选项位）
/// </code>
///
/// <para><b>逐槽两枚选项</b>：<c>380ItemType</c> 行的 OptionIndex1/2 落在 1..9，且
/// <c>380ItemOption</c> 同号行存在（原版自索引门）⇒ 取值 = OptionValue（<c>*</c> = -1 时
/// 回退 380ItemOption 行的 Value），按 <c>380ItemOption</c> 行的 OptionIndex 施加：</para>
/// <list type="table">
/// <item><term>1</term><description><c>+3224</c> AttackSuccessRatePvP</description></item>
/// <item><term>2</term><description><c>+3216</c> DamagePvP（<c>CombatPipeline</c> PvP 分支已消费）</description></item>
/// <item><term>3</term><description><c>+3228</c> DefenseSuccessRatePvP</description></item>
/// <item><term>4</term><description><c>+3220</c> DefensePvP</description></item>
/// <item><term>5</term><description><c>+360</c>（MaxLife 累加器）</description></item>
/// <item><term>6</term><description><c>+376</c> AddShield</description></item>
/// <item><term>7</term><description><c>=3180</c>（u8，SDRecoveryType，赋值）</description></item>
/// <item><term>8</term><description><c>+3172</c>（f32，SDRecoveryRate）</description></item>
/// <item><term>9</term><description>原版 switch 无 case ⇒ 只计不写</description></item>
/// </list>
///
/// <para><b>偏差登记</b>：① 原版 PvP 四值与 <c>+3068/+3076</c> 等由 Lua 公式族/其它 pass 先
/// <b>赋值</b>再被本 pass 累加；本仓这些公式未建模（基值 = 0），对象偏移经
/// <see cref="ObjectContributionLedger"/> 以「贡献差值」写入 ⇒ 不与大师树等 pass 的 <c>+=</c> 互踩，
/// 移除 380 物品后贡献回退为 0。<c>+360</c> 则在
/// <see cref="CharacterRecalc.Recalculate"/> 的派生重算之后追加。② <c>a3=1</c> 引导轮
/// 只空跑，不产生写点，故本仓单轮等价。</para>
/// </summary>
internal static class Item380OptionApply
{
    internal readonly record struct Stats(int Applied, int Unmapped);

    /// <summary>
    /// 施加 380 选项。<paramref name="go"/> 为 null 时只做账（自检/无对象路径）。
    /// </summary>
    public static Stats Apply(CharacterAttributes attrs, ItemSlot[] inventory, GameObject? go)
    {
        ArgumentNullException.ThrowIfNull(attrs);
        ArgumentNullException.ThrowIfNull(inventory);

        Item380TypeTable types = Item380TypeTable.Current;
        Item380OptionTable options = Item380OptionTable.Current;
        int attackRatePvp = 0, damagePvp = 0, defenseRatePvp = 0, defensePvp = 0;
        int addLife = 0, addShield = 0, sdType = 0, sdRate = 0;
        bool sdTypeSet = false;
        int applied = 0, unmapped = 0;

        int slots = Math.Min(InventoryLedger.EquipmentSlotCount, inventory.Length);
        for (int slotIndex = 0; slotIndex < slots; slotIndex++)
        {
            ItemSlot slot = inventory[slotIndex];
            ushort itemIndex = slot.ItemIndex;
            if (itemIndex > ItemTable.ItemIndexMax
                || slot.EquipmentOccupiedFlag == 0
                || (sbyte)slot.GetByte(254) >= 0)
            {
                continue;
            }

            if (!types.TryGet(itemIndex, out Item380TypeTable.Row type))
            {
                continue;
            }

            for (int i = 0; i < 2; i++)
            {
                int optionIndex = i == 0 ? type.OptionIndex1 : type.OptionIndex2;
                int optionValue = i == 0 ? type.OptionValue1 : type.OptionValue2;
                if (optionIndex is < 1 or > 9 || !options.TryGet(optionIndex, out var option))
                {
                    continue;
                }

                int value = optionValue == -1 ? option.Value : optionValue;
                switch (option.Index)
                {
                    case 1: attackRatePvp += value; break;
                    case 2: damagePvp += value; break;
                    case 3: defenseRatePvp += value; break;
                    case 4: defensePvp += value; break;
                    case 5: addLife += value; break;
                    case 6: addShield += value; break;
                    case 7: sdType = value; sdTypeSet = true; break;
                    case 8: sdRate += value; break;
                    default: unmapped++; continue;   // 9：原版 switch 无 case
                }

                applied++;
            }
        }

        // +360：派生重算之后追加（SessInt168 每轮被重算，追加即幂等）。
        attrs.SessInt168 += addLife;

        if (go is not null)
        {
            ObjectContributionLedger.Apply(
                go,
                typeof(Item380OptionApply),
                new Dictionary<int, int>
                {
                    [3216] = damagePvp,
                    [3220] = defensePvp,
                    [3224] = attackRatePvp,
                    [3228] = defenseRatePvp,
                    [376] = addShield,
                },
                new Dictionary<int, float> { [3172] = sdRate });
            if (sdTypeSet)
            {
                GameObjectStorage.TrySetU8(go, 3180, unchecked((byte)sdType));
            }
        }

        return new Stats(applied, unmapped);
    }
}
