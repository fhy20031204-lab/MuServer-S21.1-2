using System.Buffers.Binary;
using System.Data.Odbc;
using System.Text;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CEventEntryLimit (0xEC) —— 按 sub 精确分派（原版 <c>sub_1400296E0</c> case 0xEC。
/// 旧实现是 head 级通配、且只读 5 列、字段偏移全错）。
///
/// <para><b>0xEC/00 读</b>（原版 <c>sub_140045170</c>，帧长 0x1C=28）：
/// <c>SELECT * FROM EventEntryLimit WHERE CharacterIndex=%I64d</c>。回帧 28B：
/// <c>[0]=0x38 [1..4]=28 [5]=0xF9 [6]=0 [8]=0xEC [9]=0</c>，
/// <c>[12..15]=req[12..15]</c> 回显，<c>[16]</c> 有无行标志（有行 1 / 无行 0），
/// <c>[17..24]</c> 八列 Entry 值，<c>[10..11]</c> 原版未赋值 ⇒ 0。</para>
///
/// <para><b>三态出帧</b>（判决见 <see cref="DecideReadOutcome"/>）：<b>有行</b> ⇒ flag=1 + 八列实测值
/// （列缺失或列 NULL ⇒ 该列 0xFF）；<b>无行</b> 与 <b>DB 故障</b> ⇒ 原版并成同一支，
/// <b>两支持帧都照发</b>（原版发送语句在 if/else 之外），flag=0 + 八列全 0。</para>
///
/// <para><b>0xEC/01 写</b>（原版 <c>sub_140045650</c>）：
/// 先 <c>SELECT Name FROM EventEntryLimit WHERE CharacterIndex=%I64d</c>；无行则
/// <c>INSERT INTO EventEntryLimit (Name,EntryBloodCastle,...,EntryMazeOfDimensions,CharacterIndex)
/// VALUES ('%s',0,0,0,0,0,0,0,0,%I64d)</c>。随后按 <c>req[27]</c> EventType 0..7
/// 执行对应单列 <c>UPDATE EventEntryLimit SET EntryXxx=%d WHERE CharacterIndex=%I64d</c>
/// （值 = <c>req[28]</c> 无符号字节）；未知类型只记
/// <c>[GDEventEntryLimitSaveRecv] EventType Unk</c> 日志。<b>无回帧</b>。</para>
///
/// <para>★ <b>2026-11-01 真库对拍（NativeAB <c>ec-*</c> 五支）查清：这条 INSERT 在发行 schema 上是死支</b>。
/// 发行备份的 <c>EventEntryLimit</c> 只有 <b>7</b> 根 <c>Entry%</c> 列（<c>fixture.json.tableBefore=7</c>），
/// 而 INSERT 的列名表点名的 <c>EntryMazeOfDimensions</c> 不在其中 ⇒ 原版的 INSERT 直接报错，
/// 实测两侧<b>一行都没建</b>（<c>ec-01-insert</c> 两侧终态都是空表）⇒ <b>新角色的首次入场保存从不落库</b>，
/// 这是<b>原版自身的行为</b>，本实现写的是同一张列名表 ⇒ 同形、不擅自删那根列名（那会让本栈比原版更能写，
/// 属产品决策，登记见总账 §四）。有行支（<c>ec-01-update</c>）不受影响：单列 UPDATE 正常落库且其余列原样保留。</para>
///
/// <para>★ 同一轮也<b>证实</b>了两条原先只有注释的取值：有行支 <c>[17..24]</c> 六进程逐位稳定为
/// <c>01 02 03 04 05 06 07 FF</c> —— 末位 <c>FF</c> 正是「结果元数据里找不到那根列名」的兜底；
/// 而 <c>[25..27]</c>（两支都有）与无行支的 <c>[24]</c> 是 <b>ASLR 堆指针残骸</b>（六个进程六个值）⇒
/// 对拍不收这些位，判据见总账 §三。</para>
///
/// <para>其余 sub 原版 case 0xEC 静默 return 1（丢帧）⇒ 不注册，交 Census。</para>
/// </summary>
internal sealed class CEventEntryLimitHandler : IDataHandler
{
    private readonly byte _sub;

    public byte Head => 0xEC;
    public byte? SubHead => _sub;
    public string Name => "CEventEntryLimit(0xEC/" + _sub.ToString("X2") + ")";

    /// <summary>回显 CharacterIndex@32 需至少 40B（读/写同）。</summary>
    internal const int MinLength = 40;

    /// <summary>按 EventType 0..7 顺序排列的单列（原版 switch case 0..7）。</summary>
    internal static readonly string[] EntryColumns =
    {
        "EntryBloodCastle",
        "EntryChaosCastle",
        "EntryDevilSquare",
        "EntryDoubleGoer",
        "EntryImperialGuardian",
        "EntryIllusionTemple",
        "EntryBattleBoss",
        "EntryMazeOfDimensions",
    };

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CEventEntryLimitHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _sub = sub; _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;

        if (_sub == 0x00)
        {
            await HandleReadAsync(packet, connection, cancellationToken).ConfigureAwait(false);
            return;
        }
        if (_sub == 0x01)
        {
            await HandleSaveAsync(packet, cancellationToken).ConfigureAwait(false);
            return;
        }
        _log.Warn($"[{Name}] unhandled sub=0x{_sub:X2}; dropped (native case 0xEC returns 1)");
    }

    private async Task HandleReadAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        if (packet.Length < MinLength) { _log.Warn($"[{Name}] read too short: {packet.Length} < {MinLength}"); return; }

        byte[] b = packet.ToArray();
        long characterIndex = BinaryPrimitives.ReadInt64LittleEndian(b.AsSpan(32, 8));
        // rowEntries=null 表示"未取到行数据"（无行 / DB 故障），两支按原版合并同处理。
        bool found = false;
        byte[]? rowEntries = null;

        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT * FROM EventEntryLimit WHERE CharacterIndex=?";
            AddP(cmd, characterIndex, OdbcType.BigInt);
            using (var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    found = true;
                    rowEntries = new byte[EntryColumns.Length];
                    for (int i = 0; i < EntryColumns.Length; i++)
                        rowEntries[i] = ReadEntry(reader, EntryColumns[i]);
                }
            }
        }
        catch (Exception ex)
        {
            // 审计 12 §一 A3 主体修复：原版把 ExecQuery 失败与 SQLFetch==100（无行）并成同一支，
            // 两支都照样发 28B 帧（FUN_140045170 的 FUN_1400772f0(...,0x1c) 在 if/else 之外无条件执行）。
            // 我方原先异常支一帧不发 ⇒ GS 侧等不到上限答复。异常支回落成与无行支同一形态后**继续发帧**。
            _log.Warn($"[{Name}] db error: {ex.Message}");
            found = false;
            rowEntries = null;
        }

        var (frameFound, frameEntries) = DecideReadOutcome(found, rowEntries);
        byte[] frame = BuildReadFrame(b, frameEntries, frameFound);
        await connection.SendFrameAsDevsAsync(frame, 0xEC, 0x00, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] query CharacterIndex={characterIndex} found={frameFound}");
    }

    /// <summary>
    /// 0xEC/00 三态归一判决（审计 12 §一 A3 遗留项）：
    /// 有行 ⇒ 原样回八列（缺列/NULL 由 <see cref="ReadEntry"/> 给 0xFF，这是原版本有的分支，<b>未改</b>）；
    /// 无行与 DB 故障 ⇒ <c>flag=0</c> + 八列全 0。
    ///
    /// <para><b>原版逐支真值</b>（<c>ds_all_functions.c:42995-43010</c>，<c>FUN_140045170</c>）：
    /// <c>local_38 = 0</c> 在建帧前就置好，<c>if (cVar2=='\0' || SQLFetch==100)</c> 把
    /// "ExecQuery 失败"与"无行"<b>并成一支</b>，该支只释放句柄、<b>不给 local_37..local_30 赋值</b>
    /// （八个字节是未初始化栈），随后落到函数尾 <c>Fun_1400772f0(...,&amp;local_48,0x1c)</c> —— 发送在
    /// if/else <b>之外</b>，两支都发满 28B。0xFF 只在"有行"支出现，含义是"结果元数据里找不到该列名"
    /// （每个列块尾部的 <c>local_3x = 0xff</c>）。</para>
    ///
    /// <para><b>取 0 而非 0xFF 的依据在收帧侧</b>（<c>S21/_s21_re/dumps/GameServer_mini/GameServer_recovered.c</c>
    /// 616345-616351，<c>FUN_1402ffc80</c> 对 0xEC/00 答复的消费）：
    /// <c>if (*(char *)(frame+0x10) == 0) uVar3 = 0; else uVar3 = *(u8*)(frame+0x11);</c>
    /// 再 <c>*(puVar2+0x3ef) = uVar3;</c> —— GS 按 <c>[16]</c> 有无行标志门控：<b>标志为 0 时八个计数字节
    /// 根本不读，一律写 0 进角色对象</b>。所以原版那坨栈垃圾在可观测面上等价于"八列全 0"，
    /// 而"新角色/周清表后无行"因此<b>不</b>被挡在任何活动之外（审计 A3 担心的 0xFF 挡入场，在原版链路上不成立；
    /// <c>0xEC/01</c> 首存播种全 0 也是同一水位）。</para>
    ///
    /// <para><b>诚实边界</b>：全 0 是"与原版观测等价的确定性取值"，<b>不是</b>原版字面字节（原版此处不确定）。
    /// 选它而非继续填 0xFF 是<b>主动安全选择</b>：0xFF 只有在消费者一律尊重 <c>[16]</c> 时才与原版等价，
    /// 而全 0 无论消费者读不读 <c>[16]</c> 都落在原版给 GS 的同一终态上，去掉了一层隐式依赖。
    /// 同理，DB 故障也归一到"flag=0 + 全 0"（=放行入场），这是<b>照抄原版的 fail-open 方向</b>
    /// （原版两支合并，故障即无行），我方不在此处自行加码成"故障即拦"。</para>
    /// </summary>
    internal static (bool Found, byte[] Entries) DecideReadOutcome(bool found, byte[]? rowEntries)
    {
        if (found && rowEntries is not null && rowEntries.Length == EntryColumns.Length)
            return (true, rowEntries);
        return (false, new byte[EntryColumns.Length]);
    }

    private async Task HandleSaveAsync(ReadOnlyMemory<byte> packet, CancellationToken cancellationToken)
    {
        if (packet.Length < MinLength) { _log.Warn($"[{Name}] save too short: {packet.Length} < {MinLength}"); return; }

        var req = ParseSaveRequest(packet.Span);

        try
        {
            using var conn = _db.Create();
            bool exists;

            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                cmd.CommandText = "SELECT Name FROM EventEntryLimit WHERE CharacterIndex=?";
                AddP(cmd, req.CharacterIndex, OdbcType.BigInt);
                using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                exists = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            }

            if (!exists)
            {
                using var ins = (OdbcCommand)conn.CreateCommand();
                ins.CommandText =
                    "INSERT INTO EventEntryLimit (Name,EntryBloodCastle,EntryChaosCastle,EntryDevilSquare,EntryDoubleGoer," +
                    "EntryImperialGuardian,EntryIllusionTemple,EntryBattleBoss,EntryMazeOfDimensions,CharacterIndex) " +
                    "VALUES (?,0,0,0,0,0,0,0,0,?)";
                AddP(ins, req.Name, OdbcType.VarChar);
                AddP(ins, req.CharacterIndex, OdbcType.BigInt);
                await ins.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            if (req.EventType < EntryColumns.Length)
            {
                using var upd = (OdbcCommand)conn.CreateCommand();
                upd.CommandText =
                    "UPDATE EventEntryLimit SET " + EntryColumns[req.EventType] + "=? WHERE CharacterIndex=?";
                AddP(upd, req.Count, OdbcType.Int);
                AddP(upd, req.CharacterIndex, OdbcType.BigInt);
                await upd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                _log.Info($"[{Name}] save Name={req.Name} CharacterIndex={req.CharacterIndex} " +
                    $"EventType={req.EventType} Count={req.Count} created={!exists}");
            }
            else
            {
                // 原版 default: FUN_140066d20(1, "[GDEventEntryLimitSaveRecv] EventType Unk ...")
                _log.Warn($"[GDEventEntryLimitSaveRecv] EventType Unk [EventType:{req.EventType}]" +
                    $"[Count:{req.Count}][Name:{req.Name}]");
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    /// <summary>
    /// <b>仅有行支调用</b>。按列名读取单列；列名在结果元数据里找不到 ⇒ 0xFF（原版每个列块尾部
    /// 都有 <c>local_3x = 0xff</c> 的兜底，逐字可证）。
    /// <para><b>列存在但值为 NULL ⇒ 也回 0xFF，这半句是我方取值、原版无对应分支</b>：
    /// 原版对该列只做一次 <c>SQLGetData</c> 直取，没有显式 IS NULL 判支（建库脚本里这八列是
    /// <c>int NULL</c> + <c>DEFAULT 0</c>，<c>reference/.../MuOnline Create Script.sql:11739-11752</c>，
    /// 正常写入不会留 NULL，故原版不判也读不到）。0xFF 交 GS 后即"该活动 255 次 = 拦"，
    /// 方向与"缺列"一致，故维持不动；若要改判需真机抓一帧 NULL 列样本。</para>
    /// </summary>
    internal static byte ReadEntry(System.Data.Common.DbDataReader reader, string column)
    {
        int ordinal;
        try { ordinal = reader.GetOrdinal(column); }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException) { return 0xFF; }
        if (reader.IsDBNull(ordinal)) return 0xFF;
        // 列是 int：>255/负值不能让 Convert.ToByte 抛掉整帧；按上限语义收敛（>255 ⇒ 255=拦，<0 ⇒ 0）。
        try
        {
            int n = Convert.ToInt32(reader[ordinal], System.Globalization.CultureInfo.InvariantCulture);
            if (n < 0) return 0;
            return n > 255 ? (byte)255 : (byte)n;
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
        {
            return 0xFF;
        }
    }

    internal readonly record struct SaveRequest(string Name, byte EventType, byte Count, long CharacterIndex);

    /// <summary>
    /// 0xEC/01 纯解析（伪码锚 sub_140045650）：
    /// Name ASCII 11B @16 · EventType u8 @27 · Count u8 @28 · CharacterIndex i64 @32。
    /// </summary>
    internal static SaveRequest ParseSaveRequest(ReadOnlySpan<byte> packet) =>
        new(System.Text.Encoding.GetEncoding("GBK").GetString(packet.Slice(16, 11)).TrimEnd('\0'),   // P1-1
            packet[27],
            packet[28],
            BinaryPrimitives.ReadInt64LittleEndian(packet.Slice(32, 8)));

    /// <summary>
    /// 0xEC/00 回帧（伪码锚 sub_140045170 的 local_48 帧）：28B，<b>三态共用同一帧形</b>
    /// （有行 / 无行 / DB 故障都发，原版发送语句在 if/else 之外）。
    /// [12..15] 回显请求（原版 <c>local_3c = *(DWORD*)(a2+0xc)</c>，GS 用它索引挂起请求）；
    /// [16] 有无行标志（原版 <c>local_38</c>，建帧前置 0、仅有行支置 1）；[17..24] 八列 Entry
    /// （原版 <c>local_37..local_30</c>，无行支不赋值 ⇒ 我方按 <see cref="DecideReadOutcome"/> 归一为 0）。
    /// </summary>
    internal static byte[] BuildReadFrame(ReadOnlySpan<byte> request, ReadOnlySpan<byte> entries, bool found)
    {
        var frame = new byte[28];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), 28);
        frame[5] = 0xF9;
        frame[8] = 0xEC;                 // [6]=0, [9]=0（零初始化）
        request.Slice(12, 4).CopyTo(frame.AsSpan(12));   // *(DWORD*)(a2+0xc)
        frame[16] = found ? (byte)1 : (byte)0;           // local_38
        entries.Slice(0, 8).CopyTo(frame.AsSpan(17));    // local_37..local_30
        return frame;
    }

    private static void AddP(OdbcCommand cmd, object v, OdbcType t) =>
        cmd.Parameters.Add(new OdbcParameter("@" + Guid.NewGuid().ToString("N").Substring(0, 8), t) { Value = v });
}
