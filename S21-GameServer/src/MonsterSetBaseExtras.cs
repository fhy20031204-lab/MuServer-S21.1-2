using System.Globalization;

namespace MuServer.GameServer;

/// <summary>
/// <c>Data\Monster\MonsterSetBase\KanturuMonsterSetBase.txt</c> —— 坎图鲁<b>阶段刷怪表</b>
/// 的装载器复刻（2026-11-01，缺口登记 §九「仍未做」第 11 项）。
///
/// <para><b>一手证据（伪码逐句）</b></para>
///
/// <para>① <b>装载器</b> <c>sub_1403A9090</c>（<c>shard_015.json:0x1403a9090</c>）。
/// 被 <c>sub_14043E940</c>（Monster 域编排器）以
/// <c>Source + a1[47116]</c> 调入，而 <c>a1[47116]</c> 由 <c>sub_140440320</c> 的
/// <c>GetPrivateProfileStringA("PathInfo", "KanturuMonsterSetBase", …)</c> 填充 ⇒
/// 路径键 = <c>[PathInfo] KanturuMonsterSetBase</c>（S21 <c>Path.dat</c> 实测
/// <c>Monster\MonsterSetBase\KanturuMonsterSetBase.txt</c>）。</para>
///
/// <para>② <b>记录 = <b>10 B</b></b>（不是 12、也不是 8）。伪码写点逐字节可推：</para>
/// <code>
/// LOWORD(v12)  = (unsigned __int8)(int)tok0;   // byte +0 = Stage；byte +1 恒 0（零扩展填充）
/// WORD1(v12)   = (int)tok1;                    // bytes +2..+3 = Monster（16 位）
/// BYTE4(v12)   = (int)tok2;                    // byte +4 = Map
/// BYTE5(v12)   = (int)tok3;                    // byte +5 = Range
/// BYTE6(v12)   = (int)tok4;                    // byte +6 = X
/// HIBYTE(v12)  = (int)tok5;                    // byte +7 = Y
/// v13          = (unsigned __int8)(int)tok6;   // bytes +8..+9 = Dir（16 位槽写入）
/// *(_QWORD *)&amp;word_14326279C[5*n] = v12;       // 8 B（word 数组步长 2 ⇒ 字节 10n..10n+7）
/// word_14326279C[5*n + 4]           = v13;     // 2 B（字节 10n+8..10n+9）
/// </code>
/// <para><b>注意</b>：<c>word_14326279C</c> 是 <c>__int16[]</c>，故 <c>5*n</c> 个 word = <c>10n</c> 字节 ——
/// 记录步长 <b>10 B</b>，与「7 列但 Stage/Dir 各被压到 1/2 字节」的写法自洽。</para>
///
/// <para>③ <b>槽数 200 / 段号门 0</b>：<c>j_memset(word_14326279C, 0xFF, sizeof)</c> 先全填 <c>-1</c>
/// （即每字节 <c>0xFF</c>），计数器 <c>n0xC7</c> 从 0 起、写入门 <c>(unsigned)n0xC7 &lt;= 0xC7</c>
/// ⇒ 最多写 <b>200</b> 条；消费侧 <c>sub_1403A9330</c> 也正好循环 <c>n200 &lt; 200</c>
/// ⇒ 有效槽 = <b>200</b>。数据行门 =「首个 token 的值 == 0」（<c>if (!(int)*(float*)(v4+280))</c>），
/// 与部署件首行 <c>0</c> 一致。</para>
///
/// <para>④ <b>消费方</b>（本仓未接，如实登记）：<c>sub_1403A9330(CKanturuMonsterMng*, int Stage)</c>
/// 遍历 200 槽，取 <c>Stage == 入参 &amp;&amp; Monster != 0</c> 的行，再
/// <c>sub_1403C5F30(Map)</c> 取对象槽 → 写 <c>+576 = -1 · +352 X · +354 Y · +358 Map ·
/// +980 Range · +356 Dir</c>，<c>Dir == 0xFF</c> 时取 <c>rand() % 8</c>；随后
/// <c>sub_1403C3150(idx, Monster)</c> 建怪。<b>那是 Kanturu 阶段的运行时子系统，本轮不伪造</b>
/// —— 本类只提供装载 + 类型化访问口，消费端状态 = <b>接而未消费</b>。</para>
/// </summary>
internal sealed record KanturuStageSpawnRow(
    int Stage, int Monster, int Map, int Range, int X, int Y, int Dir, int Slot);

/// <summary>坎图鲁阶段刷怪表装载结果（行数 / 装载数 / 拒收 / <c>end</c> / 加载标志）。</summary>
internal sealed record KanturuStageSpawnReport(
    string Name, int Rows, int Loaded, int Rejected, int Duplicates, int OutOfRange,
    bool EndSeen, bool EndMarkerSeen, int SlotCount, int CapacityRejects, string? Error)
{
    public bool Ok => Error is null;

    public string Summary => Error is null
        ? $"rows={Rows} loaded={Loaded} rejected={Rejected} duplicates={Duplicates} " +
          $"outOfRange={OutOfRange} capacityRejects={CapacityRejects} end={EndSeen} slots={SlotCount}"
        : $"unavailable ({Error})";
}

internal sealed class KanturuStageSpawnTable
{
    /// <summary>有效槽数（原版 <c>n0xC7 &lt;= 0xC7</c> 写入上界 ⇒ 200）。</summary>
    public const int SlotCapacity = 200;

    /// <summary>数据行段号门（原版 <c>if (!(int)*(float *)(v4 + 280))</c> ⇒ 段号必须 0）。</summary>
    public const int DataSection = 0;

    /// <summary>Dir 的哨兵值（原版 <c>if (v14 == -1)</c> ⇒ 取 <c>rand() % 8</c>）。</summary>
    public const int RandomDirSentinel = 0xFF;

    private readonly Dictionary<int, List<KanturuStageSpawnRow>> _byStage;
    private readonly List<KanturuStageSpawnRow> _rows;

    private KanturuStageSpawnTable(Dictionary<int, List<KanturuStageSpawnRow>> byStage,
        List<KanturuStageSpawnRow> rows, KanturuStageSpawnReport report)
    {
        _byStage = byStage;
        _rows = rows;
        Report = report;
    }

    public KanturuStageSpawnReport Report { get; }

    /// <summary>已装载行（按文件序，<see cref="KanturuStageSpawnRow.Slot"/> 即原版槽号）。</summary>
    public IReadOnlyList<KanturuStageSpawnRow> Rows => _rows;

    public int StageCount => _byStage.Count;

    public bool TryGetStageRows(int stage, out IReadOnlyList<KanturuStageSpawnRow> rows)
    {
        if (_byStage.TryGetValue(stage, out List<KanturuStageSpawnRow>? found))
        {
            rows = found;
            return true;
        }

        rows = [];
        return false;
    }

    /// <summary>
    /// 解析 KanturuMonsterSetBase.txt。
    /// <para>词法 = <see cref="MemScriptTableReader"/>（原版 <c>sub_1403B9CE0</c> 的复刻：
    /// 跳过空白与 <c>//</c>、数字按 <c>atof</c> 落 float 再截断、<c>*</c> ⇒ −1、<c>end</c> 单字 token）。</para>
    /// <para><b>与原版致命路径的差异</b>（本仓惯例）：原版
    /// <c>MemScript</c> 分配失败 / 打开失败走 <c>__debugbreak()</c> 或
    /// <c>JUMPOUT</c>（进程终止）；槽位写满（<c>n0xC7 &gt; 0xC7</c>）时原版<b>静默丢弃</b>该行。
    /// 本仓把「槽位满」计 <c>CapacityRejects</c> 并 WARN，其余坏行（列不足 / 数值不可解析）
    /// 计 <c>Rejected</c>，均不抛。</para>
    /// </summary>
    public static KanturuStageSpawnTable Parse(string path)
    {
        MemScriptTableReader.ScriptDocument document = MemScriptTableReader.Read(path);
        var rows = new List<KanturuStageSpawnRow>();
        var byStage = new Dictionary<int, List<KanturuStageSpawnRow>>();
        int count = 0, rejected = 0, outOfRange = 0, capacityRejects = 0;

        foreach (MemScriptTableReader.ScriptRow row in document.Rows)
        {
            // 原版段号门：`if (!(int)*(float *)(v4 + 280))` —— 只有段号 0 的数据行被读。
            // MemScriptTableReader 已把「单 token 数字行」当段号并只回传该段之后的行，
            // 故这里只需再挡一次段号。
            if (row.Section != DataSection) { continue; }
            count++;
            try
            {
                int stage = MemScriptTableReader.IntAt(row.Tokens, 0) & 0xFF;
                int monster = MemScriptTableReader.IntAt(row.Tokens, 1) & 0xFFFF;
                int map = MemScriptTableReader.IntAt(row.Tokens, 2) & 0xFF;
                int range = MemScriptTableReader.IntAt(row.Tokens, 3) & 0xFF;
                int x = MemScriptTableReader.IntAt(row.Tokens, 4) & 0xFF;
                int y = MemScriptTableReader.IntAt(row.Tokens, 5) & 0xFF;
                // Dir 原版是 `(unsigned __int8)(int)token` 落 16 位槽 ⇒ 先截 8 位；
                // `*` 语义 = −1 ⇒ 截成 0xFF（正好等于运行期的「随机 Dir」哨兵）。
                int dir = MemScriptTableReader.IntAt(row.Tokens, 6) & 0xFF;

                if (rows.Count >= SlotCapacity)
                {
                    // 原版 `if ((unsigned int)n0xC7 <= 0xC7)` 不满足 ⇒ 整行静默丢弃。
                    capacityRejects++;
                    continue;
                }

                if (map >= MapCollisionTables.MapSlotCount) { outOfRange++; rejected++; continue; }

                // 原版没有重复判据（数组直写覆盖）。部署件 90 行全唯一 ⇒ 该路径在真件上 0 次。
                var parsed = new KanturuStageSpawnRow(stage, monster, map, range, x, y, dir, rows.Count);
                rows.Add(parsed);
                if (!byStage.TryGetValue(stage, out List<KanturuStageSpawnRow>? list))
                {
                    list = [];
                    byStage.Add(stage, list);
                }

                list.Add(parsed);
            }
            catch (FormatException) { rejected++; }
        }

        var report = new KanturuStageSpawnReport("KanturuMonsterSetBase", count, rows.Count,
            rejected, 0, outOfRange, document.EndSeen, document.EndSeen, rows.Count,
            capacityRejects, null);
        return new KanturuStageSpawnTable(byStage, rows, report);
    }
}

/// <summary>
/// <c>Data\Monster\AI\MovePath\MovePath_35.dat</c> —— 怪物 AI 五表之一
/// <c>MonsterAIElement</c> 装载器末尾<b>硬编码</b>追加读取的移动路径表
/// （缺口登记 §九「仍未做」第 11 项）。
///
/// <para><b>一手证据</b></para>
/// <para>① <b>路径</b>：<c>sub_1403D0650</c>（MonsterAIElement 装载器）结尾
/// <c>strcpy_s(Dest, 0x64, Source); strcat_s(Dest, 0x64, "Monster\\AI\\MovePath\\MovePath_35.dat");
/// sub_1403D3590(&amp;unk_149E38DE0, Dest)</c> —— <b>硬编码常量</b>，不读 <c>Path.dat</c> 任何键。</para>
///
/// <para>② <b>记录 = 16 B / 4 dword</b>，<b>槽数 300</b>，计数在 <c>+4812</c>，加载标志在 <c>+8</c>
/// （<c>sub_1403D3590</c>，<c>shard_015.json:0x1403d3590</c>）：</para>
/// <code>
/// *(_DWORD *)(a1 + 8) = 0;                       // 加载中
/// for (i = 0; i != 300; ++i) {                   // 300 槽预填 -1
///   v7 = 2 * i;
///   *(_QWORD *)(a1 + 8 * v7 + 12) = -1;          // 字节 16i+12 .. 16i+19
///   *(_QWORD *)(a1 + 8 * v7 + 20) = -1;          // 字节 16i+20 .. 16i+27
/// }
/// *(_DWORD *)(a1 + 4812) = 0;                    // count
/// ...
/// if ((unsigned int)n0x12B &lt;= 0x12B) {           // n0x12B = count ⇒ 最多 300 条
///   v16 = 2 * n0x12B;
///   *(_DWORD *)(a1 + 8*v16 + 12) = v11;  // State
///   *(_DWORD *)(a1 + 8*v16 + 16) = v12;  // Map
///   *(_DWORD *)(a1 + 8*v16 + 20) = (int)v13;  // X（中间量是 float）
///   *(_DWORD *)(a1 + 8*v16 + 24) = v15;  // Y
///   ++*(_DWORD *)(a1 + 4812);
/// }
/// ...
/// *(_DWORD *)(a1 + 8) = 1;                       // 已装载
/// </code>
/// <para><b>注意</b>：<c>8*v16 = 8*(2*n) = 16n</c> ⇒ 记录基址 = <c>a1+12+16n</c>，4 dword 连续
/// ⇒ 首条记录占 <c>a1+12..27</c>，第 299 条占 <c>a1+12+4784..4799</c>，计数在 <c>+4812</c> —— 自洽。</para>
///
/// <para>③ <b>段号门 = 2</b>（不是 0）：<c>if ((int)*(float *)(v5 + 280) == 2)</c> 才进数据行循环，
/// 与部署件首行 <c>2</c> 一致。每行 4 列：<c>State Map X Y</c>（文件头注释
/// <c>//State   Map   X      Y</c> 逐列对上）。</para>
///
/// <para>④ <b>消费方</b>（本仓未接，如实登记）：<c>unk_149E38DE0</c> 在全伪码库中<b>只有
/// 装载器一处引用</b>（<c>0x1403d0650</c>，已实测 grep 全库）—— 即原版 AI 运行时通过指针
/// 间接消费，而本仓无 AI 运行时 ⇒ 消费端 = <b>接而未消费</b>。</para>
/// </summary>
internal sealed record MovePathRow(int Slot, int State, int Map, int X, int Y);

internal sealed record MovePathLoadReport(
    string Name, int Rows, int Loaded, int Rejected, int CapacityRejects, bool EndSeen, string? Error)
{
    public bool Ok => Error is null;

    public string Summary => Error is null
        ? $"rows={Rows} loaded={Loaded} rejected={Rejected} capacityRejects={CapacityRejects} end={EndSeen}"
        : $"unavailable ({Error})";
}

internal sealed class MovePathTable
{
    /// <summary>槽数（原版 <c>n0x12B &lt;= 0x12B</c> ⇒ 300）。</summary>
    public const int SlotCapacity = 300;

    /// <summary>数据行段号门（原版 <c>== 2</c>）。</summary>
    public const int DataSection = 2;

    /// <summary>原版硬编码的相对路径（<c>sub_1403D0650</c> 末尾 <c>strcat_s</c> 的字面量）。</summary>
    public const string RelativePath = @"Monster\AI\MovePath\MovePath_35.dat";

    private readonly List<MovePathRow> _rows;

    private MovePathTable(List<MovePathRow> rows, MovePathLoadReport report)
    {
        _rows = rows;
        Report = report;
    }

    public MovePathLoadReport Report { get; }

    public IReadOnlyList<MovePathRow> Rows => _rows;

    public int Count => _rows.Count;

    /// <summary>按槽号取（槽号 = 文件序，与原版 <c>a1+12+16n</c> 同序）。</summary>
    public bool TryGetSlot(int slot, out MovePathRow row)
    {
        if ((uint)slot < (uint)_rows.Count) { row = _rows[slot]; return true; }
        row = null!;
        return false;
    }

    /// <summary>解析 MovePath_35.dat（段号门 <c>2</c>、4 列、300 槽）。</summary>
    public static MovePathTable Parse(string path)
    {
        MemScriptTableReader.ScriptDocument document = MemScriptTableReader.Read(path);
        var rows = new List<MovePathRow>();
        int count = 0, rejected = 0, capacityRejects = 0;
        foreach (MemScriptTableReader.ScriptRow row in document.Rows)
        {
            if (row.Section != DataSection) { continue; }
            count++;
            try
            {
                int state = MemScriptTableReader.IntAt(row.Tokens, 0);
                int map = MemScriptTableReader.IntAt(row.Tokens, 1);
                int x = MemScriptTableReader.IntAt(row.Tokens, 2);
                int y = MemScriptTableReader.IntAt(row.Tokens, 3);
                if (rows.Count >= SlotCapacity) { capacityRejects++; continue; }
                if (map >= MapCollisionTables.MapSlotCount || (uint)x > 255 || (uint)y > 255)
                {
                    rejected++;
                    continue;
                }

                rows.Add(new MovePathRow(rows.Count, state, map, x, y));
            }
            catch (FormatException) { rejected++; }
        }

        return new MovePathTable(rows,
            new MovePathLoadReport("MovePath_35", count, rows.Count, rejected, capacityRejects,
                document.EndSeen, null));
    }
}
