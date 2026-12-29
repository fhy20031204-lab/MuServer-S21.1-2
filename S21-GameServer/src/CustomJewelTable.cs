using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// CustomJewel 宝石升级系统 —— 0x26 Use <b>兜底链</b>的核心
/// （原版：<c>sub_1403354E0</c> 命中 → <c>sub_1403FF4A0</c> 应用 → <c>sub_140393E20</c> 消耗）。
///
/// <para><b>一手证据链（2026-09-18）</b>：</para>
/// <list type="bullet">
/// <item><b>表</b>：15 行 × 196B @ <c>off_140BB94D0</c>；运行时加载，静态映像全零（仅首 qword 是指针）。</item>
/// <item><b>加载器</b>：<c>sub_140334D90</c>（MemScript 逐 token，三段式：0=主配置 23 数+模型名、
/// 1=成功分支 10 列、2=失败分支 8 列；<c>*</c> = -1 哨兵）；调用者 <c>sub_14043B850</c>
/// 用配置字段 <c>+6408</c> 拼路径。</item>
/// <item><b>数据文件与代别</b>：配置键链 <c>JewelUpgradeSystem → Jewel</c>
/// ⇒ <c>Data\Custom\CustomJewel.txt</c>（6 行宝石）。★ <b>代别必须写明</b>（第二十七轮）：一手值是
/// <b>S21</b> 包 <c>MUDevs Emulator FULL_BASE_S21.1-2_13.03.2026\Data\Custom\CustomJewel.txt</c>
/// （3,369 B，sha <c>85f1f56d…</c>，section 0 六枚 + section 1 六行 + section 2 空）；
/// 而仓内 <c>reference/…MU-S20.2-3-server_re…</c> 的两份同名件是 <b>S20.2-3</b> 的<b>空配置</b>（26 B）
/// —— 拿错代 = 本链恒空。仓库内可部署的那一份在 <c>S21-GameServer/Data/Custom/CustomJewel.txt</c>。</item>
/// <item><b>命中检查</b>：<c>sub_1403354E0</c> = 行 <c>[0]==索引 ∧ [1]==主码</code> 线性扫 15 行。</item>
/// <item><b>日志定名</b>：<c>sub_140335A80</c> 内 <c>[CustomJewel][GetCustomJewelNewOption #1]</c>
/// —— 整条链就是 CustomJewel 系统，非猜测。</item>
/// </list>
///
/// <para><b>6 颗宝石（权威包一手值，码 7671..7676）</b>：
/// Jewel Of Level(+1 等级，≤14 的目标) / Skill(置技能位) / Luck(置幸运位) /
/// Adicional(Option3+7) / Excellent(NewOption=1) / Socket(解锁 1 个 socket 槽)。
/// 成功率 AL0..AL3 全 100；失败分支（section 2）为空 ⇒ 无降级惩罚。</para>
///
/// <para><b>登记缺口（本实装未做，均因依赖运行时物品 DB / 配置全局）</b>：</para>
/// <list type="bullet">
/// <item><c>sub_140335520</c> 兼容性检查的<b>分类位图</b>（<c>EnableSlot*</c> 五列 →
/// 需物品 DB <c>dword_142C43B88[136*码]</c> 的分类字节）⇒ 分类维度恒放行；
/// 等级/Option1/2/3 上下限等<b>槽内可判</b>的子句已实装（<see cref="PassesCompat"/>）。</item>
/// <item>★ 已收口（2026-09-18 live 读数）—— Option3 全局上限 <c>dword_1444D436C</c> 实测为 <b>4</b>
/// （<see cref="Option3CapLive"/>）⇒ Jewel Of Adicional 的 +7 clamp 到 4。</item>
/// <item><c>sub_140335A80</c> NewOption 随机置位（jewel 4 Excellent；依赖物品 DB 分类位图 +
/// <c>sub_1403A08B0</c> 槽位上限表）。</item>
/// <item><c>sub_1403A0B30</c> SetOption（→ 槽 +226；6 宝石均未配 SetOption，暂无影响）。</item>
/// <item>耐久重算 <c>sub_140379080/140378F90/14038F810</c> 与目标槽客户端刷新
/// <c>sub_14037A450</c>（59KB 属性重算巨链）—— <b>服务端账本已正确，客户端看不到目标槽变化</b>。</item>
/// <item><c>sub_14042F960</c> 广播（feature flag <c>unk_14468BC40</c> 第 184 项）与收尾
/// <c>sub_1403FCF90</c>。</item>
/// </list>
/// </summary>
internal sealed class CustomJewelTable
{
    /// <summary>表容量（加载器判据 <c>index &lt;= 0xE</c>）。</summary>
    public const int Capacity = 15;

    /// <summary>物品主码上限（槽 +6，与物品族同域）。</summary>
    public const int ItemIndexMax = 0x2BFF;

    /// <summary>Option3 全局上限的**一手实测值** —— 原版 <c>dword_1444D436C</c>。
    /// IDB 静态值为 0，但 live RPM 实测（2026-09-18，PID 46584，
    /// <c>.ida-mcp/_gs_live_probe_7dc.py</c> 可复跑）= <b>4</b>。
    /// ⚠ 与 <c>dword_1444D46E4</c> 同族：这批 <c>.data</c> 全局由配置加载器**运行时**改写，
    /// 静态读与 IDA 全量 xref **都看不见写者** ⇒ 只有 live 读数算证据。</summary>
    public const int Option3CapLive = 4;

    /// <summary>Option3 全局上限（可被配置覆盖；缺省取 <see cref="Option3CapLive"/>）。</summary>
    public int Option3CapGlobal { get; init; } = Option3CapLive;

    private readonly JewelEntry?[] _entries = new JewelEntry?[Capacity];

    /// <summary>按物品主码查宝石行（原版 <c>sub_1403354E0</c>：行 <c>[0]==索引 ∧ [1]==主码</c>）。</summary>
    public JewelEntry? FindByItemIndex(ushort itemIndex)
    {
        for (int i = 0; i < Capacity; i++)
        {
            JewelEntry? entry = _entries[i];
            if (entry is not null && entry.Index == i && entry.ItemIndex == itemIndex)
            {
                return entry;
            }
        }

        return null;
    }

    // ------------------------------------------------------------------
    //  配置加载（CustomJewel.txt 三段式；格式对齐 sub_140334D90）
    // ------------------------------------------------------------------

    /// <summary>从文件加载；文件缺失/解析失败时返回<b>空表</b>并告警
    /// （原版此处是致命错误 <c>[MemScript] Could not ...</c> + break —— 重写版按安全默认降级，登记偏差）。</summary>
    /// <param name="log">日志器；<b>可空</b>（本方法体一直用 <c>log?.</c>，★ 第二十七轮把签名对齐到自己的
    /// body —— 原声明成非空却按可空用，与 <see cref="EffectTable.Load"/> 的口径也不一致）。</param>
    public static CustomJewelTable Load(string path, ServerLog? log)
    {
        if (!File.Exists(path))
        {
            log?.Warn($"[CustomJewel] 配置缺失（{path}）⇒ 宝石表为空；兜底链对一切物品主码不命中（与原版零表行为一致）");
            return new CustomJewelTable();
        }

        try
        {
            CustomJewelTable table = Parse(File.ReadAllText(path));
            log?.Info($"[CustomJewel] 已加载 {path}：{table.Count} 颗宝石");
            return table;
        }
        catch (Exception exception)
        {
            log?.Warn($"[CustomJewel] 配置解析失败（{path}）：{exception.Message} ⇒ 宝石表为空");
            return new CustomJewelTable();
        }
    }

    /// <summary>解析 CustomJewel.txt 内容。三段式（0=主配置 / 1=成功 / 2=失败），<c>*</c> = -1。</summary>
    public static CustomJewelTable Parse(string content)
    {
        var table = new CustomJewelTable();
        int? section = null;
        foreach (string rawLine in content.Split('\n'))
        {
            string line = rawLine;
            int comment = line.IndexOf("//", StringComparison.Ordinal);
            if (comment >= 0)
            {
                line = line[..comment];
            }

            string[] tokens = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0)
            {
                continue;
            }

            if (tokens.Length == 1 && tokens[0] == "end")
            {
                section = null;
                continue;
            }

            if (section is null)
            {
                if (tokens.Length == 1 && int.TryParse(tokens[0], out int id))
                {
                    section = id;
                }

                continue;
            }

            switch (section)
            {
                case 0 when tokens.Length == 24:
                    table.Store(JewelEntry.ParseMain(tokens));
                    break;
                case 1 when tokens.Length == 10:
                    table.AttachSuccess(JewelUpgradeOp.ParseSuccess(tokens));
                    break;
                case 2 when tokens.Length == 8:
                    table.AttachFailure(JewelUpgradeOp.ParseFailure(tokens));
                    break;
            }
        }

        return table;
    }

    /// <summary>已加载的宝石行数。</summary>
    public int Count => _entries.Count(e => e is not null);

    private void Store(JewelEntry entry)
    {
        if (entry.Index >= 0 && entry.Index < Capacity)
        {
            _entries[entry.Index] = entry;
        }
    }

    private void AttachSuccess(JewelUpgradeOp op)
    {
        if (op.Index >= 0 && op.Index < Capacity && _entries[op.Index] is { } entry)
        {
            entry.Success = op;
        }
    }

    private void AttachFailure(JewelUpgradeOp op)
    {
        if (op.Index >= 0 && op.Index < Capacity && _entries[op.Index] is { } entry)
        {
            entry.Failure = op;
        }
    }

    // ------------------------------------------------------------------
    //  兜底链编排（原版 sub_1403995A0 尾部 → sub_1403FF4A0 → sub_140393E20）
    // ------------------------------------------------------------------

    /// <summary>
    /// 兜底链槽域（原版 <c>sub_1403FF4A0</c> / <c>sub_140393E20</c> 入口判据
    /// <c>slot &gt; 0xCB &amp;&amp; slot - 236 &gt; 2 ⇒ 拒</c>）：<c>[0x00,0xCB] ∪ [0xEC,0xEE]</c>。
    /// 外层分发器同样使用 <c>(u8)(slot+20) &lt;= 2</c>，即236..238；旧D0/D1注记为算术误读。
    /// </summary>
    public static bool IsUsableFallbackSlot(byte slot) =>
        slot <= 0xCB || (slot >= 0xEC && slot <= 0xEE);

    /// <summary>
    /// 0x26 Use 兜底链（在 24B 受理帧已发出之后调用）。
    ///
    /// <para>原版顺序：①脚本/注册表处理器（<c>sub_1402AA5F0</c> 的 i_6 红黑树 /
    /// <c>sub_1404C3F20</c>）命中 ⇒ 已处理，静默 return —— 重写版无 Lua 面 ⇒ 恒不命中（登记）；
    /// ②<see cref="TryApplyJewel"/>（含全部入口守卫）；③命中且应用 ⇒ <see cref="TryConsumeOne"/>
    /// 消耗源槽 1 个并回帧；④未命中 → 技能树兜底（未实装）→ 原版「通用失败 = 静默」收口。</para>
    /// </summary>
    /// <param name="itemTable">544B 物品表 —— 消耗清空时要按主码取宽高去释放网格占格；
    /// null ⇒ 只清账本不释放网格（会重现 §二十三.5 的泄漏，生产调用点务必传）。</param>
    public static void ProcessFallback(
        CustomJewelTable? table,
        ClientSession session,
        ItemFamilyProtocol.UseRequest request,
        ServerLog? log,
        Action<byte[]> sendToClient,
        Random? rng = null,
        ItemTable? itemTable = null)
    {
        ItemSlot[]? inventory = session.Inventory;
        if (inventory is null)
        {
            // 五重门（CanActInGame）已过 ⇒ 理论不可达；防御性静默。
            return;
        }

        byte source = request.SourceSlot;
        byte target = request.TargetSlot;

        if (source == target || !IsUsableFallbackSlot(source) || !IsUsableFallbackSlot(target))
        {
            return;
        }

        ItemSlot sourceSlot = inventory[source];
        ItemSlot targetSlot = inventory[target];
        if (sourceSlot.ItemIndex > ItemIndexMax || targetSlot.ItemIndex > ItemIndexMax)
        {
            return;
        }

        if (targetSlot.IsEmpty || targetSlot.Flag230 != 0)
        {
            // +230 守卫字段（0x22/0x23 交叉验证过的同一字段）。
            // ★ 2026-09-20 订正：本行旧注释把该检查标成「sub_1404AED80 占用检查」——
            //   张冠李戴。sub_1404AED80 是 0x23 Drop 的防复制门（按 Serial 全容器扫），
            //   与本兜底链无关；语义见 docs/地面物品模型取证_2026-09-20.md §七-①。
            return;
        }

        JewelEntry? entry = table?.FindByItemIndex(sourceSlot.ItemIndex);
        if (entry is null)
        {
            // 非宝石 → 技能树兜底链（sub_140352EA0 / sub_140352EE0）未实装 ⇒ 静默。
            log?.Warn(
                $"[ItemUse] session {session.Id}: 源槽 {source} 物品 0x{sourceSlot.ItemIndex:X4} " +
                $"不命中宝石表（{table?.Count ?? 0} 行）⇒ 兜底链收口为静默（目标槽 {target} 不变）");
            return;
        }

        if (!PassesCompat(entry, targetSlot))
        {
            // 兼容性不足 ⇒ sub_1403FF4A0 返 0 ⇒ 不消耗、静默（客户端只收到 24B 受理帧）。
            log?.Info(
                $"[ItemUse] session {session.Id}: {entry.ModelName}(0x{entry.ItemIndex:X4}) 对目标槽 {target} " +
                "(0x" + $"{targetSlot.ItemIndex:X4}) 兼容性不足 ⇒ 静默拒");
            return;
        }

        bool success = TryApplyJewel(entry, targetSlot, rateIndex: 0, rng, out bool rollSucceeded, table!.Option3CapGlobal);
        if (!success)
        {
            return;
        }

        // 登记缺口：耐久重算（sub_140379080/140378F90/14038F810）、目标槽客户端刷新
        // （sub_14037A450 属性重算巨链）、广播（sub_14042F960）—— 服务端账本已正确，
        // 客户端暂时看不到目标槽变化；物品 DB 落地后补。

        log?.Info(
            $"[ItemUse] session {session.Id}: {entry.ModelName}(0x{entry.ItemIndex:X4}) " +
            $"→ 目标槽 {target} (0x{targetSlot.ItemIndex:X4}) " +
            (rollSucceeded ? "升级成功" : "升级失败(无惩罚)") +
            "；消耗源槽 1 个");

        TryConsumeOne(inventory, source, out byte[]? consumeFrame, session.Grid, itemTable, w => log?.Warn(w));
        if (consumeFrame is not null)
        {
            // ★ 2026-09-20 第十三轮：源槽被**清空**时补三元组联动。
            // 原版 sub_140393E20 的清空分支走 sub_140391CB0（扣背包），后者**开头**就是
            // +1360/+1361/+1362 三组来源槽逐一比对（一手反汇编 0x140391cda..0x140391d29），
            // 命中 ⇒ 清 itemID+槽号并经 sub_140377D50 走 6B 通知。托管版 TryConsumeOne
            // 直清槽位，故在此补上；**只扣减**（8B 帧）时槽未空，不联动 —— 与原版分支一致。
            // 与 0x23 Drop 同一规矩（ActiveSummonSlots 类注释：「一切从背包移除物品的路径都要接」）。
            if (inventory[source].IsEmpty
                && session.SummonRefs.ClearReferenceForSlot(source, out int removedGroup))
            {
                log?.Info(
                    $"[ItemUse] session {session.Id}: 扣槽联动 —— 三元组组 {removedGroup} 引用清空 " +
                    "(原版此处另发 6B 子码 255 通知,未实装)");
            }

            sendToClient(consumeFrame);
        }
    }

    /// <summary>
    /// 兼容性检查 —— 原版 <c>sub_140335520</c> 的<b>槽内可判子集</b>（判据全部来自宝石行配置）。
    /// 分类位图（EnableSlot* 五列）依赖物品 DB，未实装恒放行（登记缺口）。
    /// </summary>
    private static bool PassesCompat(JewelEntry entry, ItemSlot target)
    {
        if (entry.MinItemLevel >= 0 && target.Level < entry.MinItemLevel)
        {
            return false;
        }

        if (entry.MaxItemLevel >= 0 && target.Level > entry.MaxItemLevel)
        {
            return false;
        }

        if (entry.MaxItemOption1 >= 0 && target.Flag200 > entry.MaxItemOption1)
        {
            return false;
        }

        if (entry.MaxItemOption2 >= 0 && target.Flag201 > entry.MaxItemOption2)
        {
            return false;
        }

        if (entry.MinItemOption3 >= 0 && target.Flag202 < entry.MinItemOption3)
        {
            return false;
        }

        if (entry.MaxItemOption3 >= 0 && target.Flag202 > entry.MaxItemOption3)
        {
            return false;
        }

        // +255..259 socket/option 槽占用计数（原版判据：Min/MaxItemSocketOption ≥ 0 才启用；
        // 掩码表 dword_144561B18 零值时该子句为真 ⇒ 检查执行 —— 与零表分支一致）。
        if (entry.MinItemSocketOption >= 0 || entry.MaxItemSocketOption >= 0)
        {
            int occupied = CountOccupiedSocketBytes(target);
            if (entry.MinItemSocketOption >= 0 && occupied < entry.MinItemSocketOption)
            {
                return false;
            }

            if (entry.MaxItemSocketOption >= 0 && occupied > entry.MaxItemSocketOption)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>兼容性检查的测试暴露点（<see cref="PassesCompat"/> 为 private）。</summary>
    internal static bool PassesCompatForTest(JewelEntry entry, ItemSlot target) =>
        PassesCompat(entry, target);

    /// <summary>+255..259 中非 0xFF（已占用）的字节数（0xFF = 空 socket 槽哨兵）。</summary>
    private static int CountOccupiedSocketBytes(ItemSlot slot)
    {
        int count = 0;
        for (int offset = 255; offset <= 259; offset++)
        {
            if (slot.GetByte(offset) != 0xFF)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// 宝石应用（原版 <c>sub_1403FF4A0</c> 主链；调用方已过入口守卫与兼容性）。
    /// 返回 <c>false</c> = 内部异常防御（正常时成/败都返回 true ⇒ 都要消耗宝石）。
    ///
    /// <para>成功率：<c>rand()%100 ≥ SuccessRate_AL[rateIndex]</c> ⇒ 失败分支（<c>rateIndex</c>
    /// = 原版 <c>sess+2012</c>，重写版未建模恒 0 = AL0）。</para>
    /// </summary>
    public static bool TryApplyJewel(
        JewelEntry entry,
        ItemSlot target,
        int rateIndex,
        Random? rng,
        out bool rollSucceeded,
        int option3CapGlobal = Option3CapLive)
    {
        rollSucceeded = false;
        try
        {
            int rate = entry.SuccessRates[Math.Clamp(rateIndex, 0, 3)];
            if ((rng ?? Random.Shared).Next(100) >= rate)
            {
                ApplyFailure(entry.Failure, target);
                return true;
            }

            rollSucceeded = true;
            ApplySuccess(entry.Success, option3CapGlobal, target);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>成功分支（原版 else 路，配置 section 1 → 行 +136..+168）。</summary>
    private static void ApplySuccess(JewelUpgradeOp op, int option3Cap, ItemSlot target)
    {
        if (op.Level > 0)
        {
            int level = Math.Min(target.Level + op.Level, 15);
            if (op.MaxLevelUp > 0 && level > op.MaxLevelUp)
            {
                level = op.MaxLevelUp;
            }

            target.Level = (ushort)level;
        }

        if (op.Option1 > 0)
        {
            target.Flag200 = (byte)Math.Min(target.Flag200 + op.Option1, 1);
        }

        if (op.Option2 > 0)
        {
            target.Flag201 = (byte)Math.Min(target.Flag201 + op.Option2, 1);
        }

        if (op.Option3 == 100)
        {
            target.Flag202 = 0;
        }
        else if (op.Option3 > 0)
        {
            // 全局上限 = dword_1444D436C，live 实测 4（见 Option3CapLive）。
            // Flag202 的域是 [0,7]（a3[1]&3 + (a3[7]>>4)&4）⇒ clamp 到 4 是**抬高后封顶**，
            // 而 clamp 到 0 等价于清零 —— 早先按「零表分支」写成 0 是把缺口当成了无操作。
            target.Flag202 = (byte)Math.Min(target.Flag202 + op.Option3, option3Cap);
        }

        if (op.NewOption > 0)
        {
            // sub_140335A80（[CustomJewel][GetCustomJewelNewOption]）未实装：
            // 依赖物品 DB 分类位图 + sub_1403A08B0 槽位上限表 ⇒ Jewel Of Excellent 暂不生效（登记）。
        }

        if (op.SetOption > 0 && (target.ItemIndex < 6649 || target.ItemIndex > 6652))
        {
            // sub_1403A0B30（→ 槽 +226）未实装（表依赖）；6 颗宝石均未配 SetOption（登记）。
        }

        if (op.SocketOption > 0)
        {
            int remaining = op.SocketOption;
            for (int offset = 255; offset <= 259 && remaining > 0; offset++)
            {
                if (target.GetByte(offset) == 0xFF)
                {
                    target.SetByte(offset, 0xFE);
                    remaining--;
                }
            }
        }
    }

    /// <summary>失败分支（原版 <c>rand()%100 ≥ rate</c> 路，配置 section 2 → 行 +176..+188）。
    /// 权威包当前 section 2 为空 ⇒ 全 0 ⇒ 无惩罚（与原版一致）。</summary>
    private static void ApplyFailure(JewelUpgradeOp op, ItemSlot target)
    {
        if (op.Level > 0)
        {
            target.Level = (ushort)Math.Max(target.Level - op.Level, 0);
        }

        if (op.Option1 > 0)
        {
            target.Flag200 = (byte)Math.Max(target.Flag200 - op.Option1, 0);
        }

        if (op.Option2 > 0)
        {
            target.Flag201 = (byte)Math.Max(target.Flag201 - op.Option2, 0);
        }

        if (op.Option3 > 0)
        {
            target.Flag202 = (byte)Math.Max(target.Flag202 - op.Option3, 0);
        }
    }

    /// <summary>
    /// 消耗源槽 1 个（原版 <c>sub_140393E20</c>，a4=1）：耐久/数量 ≤ 1 ⇒ 清槽 + 5B
    /// <c>C1 05 28 ⟨槽⟩ 01</c>（与 Use 通用成功帧同字节）；否则扣 1 + 8B
    /// <c>C1 08 2A ⟨槽⟩ ⟨剩余⟩ 00 00 00</c>。
    ///
    /// <para>★ 2026-09-20：<b>清槽分支补上网格释放</b>。原版 <c>sub_140393E20</c> 在
    /// <c>v8 ≤ a4</c>（耐久不足以扣）时调 <c>sub_140391CB0</c>（扣背包），后者内部对
    /// 网格域槽位调 <c>sub_1403911A0(…,0xFF)</c>（一手反汇编 <c>0x140393ec3</c> →
    /// <c>0x140391d5b</c>）。<b>只扣减不清空的分支不释放</b> —— 物品还在槽里。</para>
    /// </summary>
    /// <param name="grid">会话网格；null ⇒ 跳过释放（无网格场景，如纯单元自检）。</param>
    /// <param name="table">544B 物品表（释放需按主码取宽高）；null ⇒ 跳过释放。</param>
    /// <param name="warn">缺表告警回调。</param>
    public static bool TryConsumeOne(
        ItemSlot[] inventory,
        byte slot,
        out byte[]? replyFrame,
        InventoryGrid? grid = null,
        ItemTable? table = null,
        Action<string>? warn = null)
    {
        replyFrame = null;
        if (!IsUsableFallbackSlot(slot))
        {
            return false;
        }

        ItemSlot target = inventory[slot];
        if (target.ItemIndex > ItemIndexMax)
        {
            return false;
        }

        float durability = target.Durability;
        if (durability <= 1f)
        {
            // 原版 sub_140391CB0：释放占区发生在 312B 槽记录被清空**之前**。
            if (grid is not null && table is not null)
            {
                grid.ReleaseByRecord(slot, target, table, warn);
            }

            inventory[slot] = ItemSlot.CreateCleared();
            InventoryLedger.RebuildEquipmentOccupiedFlags(inventory);
            replyFrame = ItemFamilyProtocol.BuildUseSuccess(slot);
        }
        else
        {
            target.Durability = durability - 1f;
            replyFrame = ItemFamilyProtocol.BuildUseConsumePartial(slot, (byte)(int)(durability - 1f));
        }

        return true;
    }
}

/// <summary>
/// 宝石应用操作（配置 section 1 = 成功 / section 2 = 失败；行内 +136..+168 / +176..+200）。
/// 所有字段 <c>-1</c> = 配置 <c>*</c>（通配），<c>0</c> = 显式不动作（判据是 <c>&gt; 0</c> 才执行）。
/// </summary>
internal sealed class JewelUpgradeOp
{
    public int Index { get; init; }
    public int Level { get; init; }
    public int MaxLevelUp { get; init; }
    public int Option1 { get; init; }
    public int Option2 { get; init; }
    public int Option3 { get; init; }
    public int NewOption { get; init; }
    public int NewOptionMode { get; init; }
    public int SetOption { get; init; }
    public int SocketOption { get; init; }

    /// <summary>section 1（成功）：Index Level MaxLevelUP Option1 Option2 Option3 NewOption NewOptionMode SetOption SocketOption。</summary>
    public static JewelUpgradeOp ParseSuccess(string[] t) => new()
    {
        Index = Parse(t[0]), Level = Parse(t[1]), MaxLevelUp = Parse(t[2]),
        Option1 = Parse(t[3]), Option2 = Parse(t[4]), Option3 = Parse(t[5]),
        NewOption = Parse(t[6]), NewOptionMode = Parse(t[7]),
        SetOption = Parse(t[8]), SocketOption = Parse(t[9]),
    };

    /// <summary>section 2（失败）：Index Level Option1 Option2 Option3 NewOption SetOption SocketOption
    /// （原版失败分支只读 Level/Option1/2/3；其余字段为布局完整性保留）。</summary>
    public static JewelUpgradeOp ParseFailure(string[] t) => new()
    {
        Index = Parse(t[0]), Level = Parse(t[1]),
        Option1 = Parse(t[2]), Option2 = Parse(t[3]), Option3 = Parse(t[4]),
        NewOption = Parse(t[5]), SetOption = Parse(t[6]), SocketOption = Parse(t[7]),
    };

    private static int Parse(string token) =>
        token == "*" ? -1 : int.Parse(token);
}

/// <summary>
/// 宝石行（196B 主配置 + 成功/失败两个操作段）。
/// 主配置列序 = 权威包 CustomJewel.txt section 0 的 23 数 + 模型名。
/// </summary>
internal sealed class JewelEntry
{
    public int Index { get; init; }
    public int ItemIndex { get; init; }
    public int MinItemLevel { get; init; }
    public int MaxItemLevel { get; init; }
    public int MaxItemOption1 { get; init; }
    public int MaxItemOption2 { get; init; }
    public int MinItemOption3 { get; init; }
    public int MaxItemOption3 { get; init; }
    public int MinItemNewOption { get; init; }
    public int MaxItemNewOption { get; init; }
    public int MaxItemSetOption { get; init; }
    public int MinItemSocketOption { get; init; }
    public int MaxItemSocketOption { get; init; }
    public int EnableSlotWeapon { get; init; }
    public int EnableSlotArmor { get; init; }
    public int EnableSlotRingPendant { get; init; }
    public int EnableSlotWing { get; init; }
    public int EnableSlotEarring { get; init; }

    /// <summary>成功率 AL0..AL3（行 +80..+92；索引 = 原版 sess+2012，语义 = 账号等级档位，未建模）。</summary>
    public int[] SuccessRates { get; init; } = new int[4];

    public int SalePrice { get; init; }
    public string ModelName { get; init; } = "";

    public JewelUpgradeOp Success { get; set; } = new();
    public JewelUpgradeOp Failure { get; set; } = new();

    /// <summary>section 0 行解析：23 个数 + 带引号模型名。</summary>
    public static JewelEntry ParseMain(string[] t) => new()
    {
        Index = Parse(t[0]),
        ItemIndex = Parse(t[1]),
        MinItemLevel = Parse(t[2]),
        MaxItemLevel = Parse(t[3]),
        MaxItemOption1 = Parse(t[4]),
        MaxItemOption2 = Parse(t[5]),
        MinItemOption3 = Parse(t[6]),
        MaxItemOption3 = Parse(t[7]),
        MinItemNewOption = Parse(t[8]),
        MaxItemNewOption = Parse(t[9]),
        MaxItemSetOption = Parse(t[10]),
        MinItemSocketOption = Parse(t[11]),
        MaxItemSocketOption = Parse(t[12]),
        EnableSlotWeapon = Parse(t[13]),
        EnableSlotArmor = Parse(t[14]),
        EnableSlotRingPendant = Parse(t[15]),
        EnableSlotWing = Parse(t[16]),
        EnableSlotEarring = Parse(t[17]),
        SuccessRates = [Parse(t[18]), Parse(t[19]), Parse(t[20]), Parse(t[21])],
        SalePrice = Parse(t[22]),
        ModelName = t[23].Trim('"'),
    };

    private static int Parse(string token) =>
        token == "*" ? -1 : int.Parse(token);
}
