using System.Buffers.Binary;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CMuRummyMng (0x12/0x00) — 2026-10-24 按 FUN_14005b060 函数体整支重写
/// （修复 F1 P1-9：旧实现 TotalScore 写 i32@[12..15]、卡行 10B×13 —— 原版为 5B×27）。
///
/// 回帧 152B（0x00120000，local_e7=0x98）：
///   [10..11]=req[32..33] u16 回显（请求 GameType）· [12..13]=TotalScore u16（缺列→0xFFFF；
///   MuRummyData 无行/SQL 失败 → 原版栈残留，主侧定 0 并申报合规漂移）·
///   [14]=1（常量，仅 MuRummyData 取到行时；否则 0 —— 原版 local_da=1 后 &0xff00）·
///   [15]=GameType 列值 byte（缺列→0xFF）· [16]=SPUseCnt byte（缺列→0xFF，无行→0 初始）·
///   [17..151]=卡行 27×5B，**整段 0xFF 预填**（local_d7..local_51），行下标=**Sequence 列值**（非取序）。
/// 每卡 5 字节（写点次序，S13 MuRummy.h _tagMuRummyCardInfoDS 同构）：
///   +0=Color +1=Number +2=Slot +3=Sequence +4=Status（各 1B，缺列→0xFF）。
/// SQL：SELECT TotalScore,GameType,SPUseCnt FROM MuRummyData WHERE Name=? ／
///      SELECT Color,Number,Slot,Status,Sequence FROM MuRummyCard WHERE Name=?（Name=str@21）；
///      卡查询仅 MuRummyData 取到行才执行（原版在 else 支内，L59587），无行 ⇒ 卡区保持 FF。
/// Sequence 越界（<0 或 >26）行原版会越界写（潜在溢出），主侧跳过该行并 WARN（防溢申报）。
/// </summary>
internal sealed class CMuRummyMngHandler : IDataHandler
{
    private const int FrameSize = 152;
    private const int CardBase = 17;      // &local_d7 落帧偏移
    private const int CardCount = 27;
    private const int CardStride = 5;

    private readonly byte _sub;
    public byte Head => 0x12;
    public byte? SubHead => _sub;
    public string Name => "CMuRummy(0x12/" + _sub.ToString("X2") + ")";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CMuRummyMngHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _sub = sub; _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        if (packet.Length < 34) { _log.Warn($"[{Name}] too short: {packet.Length}"); return; }   // 需 u16@32
        byte[] b = packet.ToArray();
        string name = CharacterCore.ReadStr(b, 21, 11);
        ushort gameTypeEcho = BitConverter.ToUInt16(b, 32);

        var resp = new byte[FrameSize];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), FrameSize);
        resp[5] = 0xF9; resp[6] = 0x00; resp[8] = 0x12;
        // [10..11] 请求 GameType 回显（原版 local_de=*(u16*)(req+0x20) 无条件落帧）
        BinaryPrimitives.WriteUInt16LittleEndian(resp.AsSpan(10, 2), gameTypeEcho);
        // [17..151] 卡区 0xFF 预填（原版 local_d7..local_51 初始化），[12..16] 先按"无行"态清零
        Array.Fill(resp, (byte)0xFF, CardBase, CardCount * CardStride);
        ushort totalScore = 0;
        byte scoreLo = 0;        // [14] 常量 1 仅在 MuRummyData 有行时置位
        byte gameTypeCol = 0;
        byte spUseCnt = 0;

        try
        {
            using var conn = _db.Create();
            bool dataRow = false;
            try
            {
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "SELECT TotalScore,GameType,SPUseCnt FROM MuRummyData WHERE Name=?";
                AddP(cmd, name, OdbcType.VarChar);
                using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    dataRow = true;
                    // TotalScore u16（缺列→0xFFFF；NULL→atoi=0）
                    totalScore = (ushort)ReadIntCol(reader, "TotalScore", 0xFFFF);
                    gameTypeCol = (byte)ReadIntCol(reader, "GameType", 0xFF);
                    spUseCnt = (byte)ReadIntCol(reader, "SPUseCnt", 0xFF);
                }
            }
            catch (Exception ex)
            {
                // 原版 MuRummyData 查询失败 → 照样发帧（[12..16] 零值 + 卡区 FF）
                _log.Warn($"[{Name}] MuRummyData error: {ex.Message}");
            }

            if (dataRow)
            {
                scoreLo = 1;      // 原版 local_da=1 后低字节保留 1
                resp[12] = (byte)(totalScore & 0xFF);
                resp[13] = (byte)(totalScore >> 8);
                resp[14] = scoreLo;
                resp[15] = gameTypeCol;
                resp[16] = spUseCnt;
            }
            // MuRummyData 无行/失败：原版先 local_da &= 0xff00（FUN_14005b060 L59707）→ [14..15]=0，
            // [12..13]=栈残留 → 主侧 0（合规漂移申报）

            // 2026-10-24 复核补钉：原版 MuRummyCard 查询在 MuRummyData 取行成功的 else 支内
            // （FUN_14005b060 L59531→L59587），无行/失败 ⇒ 整段跳过、卡区保持 0xFF 预填 —— 补同款门控。
            if (dataRow)
            {
                try
                {
                    using var cmd2 = (OdbcCommand)conn.CreateCommand();
                    cmd2.CommandText = "SELECT Color,Number,Slot,Status,Sequence FROM MuRummyCard WHERE Name=?";
                    AddP(cmd2, name, OdbcType.VarChar);
                    using var reader = await cmd2.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        // 行下标 = Sequence 列值（原版 lVar14=atoi(Sequence)，非取序）
                        int seq = ReadIntCol(reader, "Sequence", -1);
                        if (seq < 0 || seq >= CardCount)
                        {
                            _log.Warn($"[{Name}] Sequence={seq} out of range, row skipped (原版此处越界写)");
                            continue;
                        }

                        int off = CardBase + seq * CardStride;
                        resp[off] = (byte)ReadIntCol(reader, "Color", 0xFF);
                        resp[off + 1] = (byte)ReadIntCol(reader, "Number", 0xFF);
                        resp[off + 2] = (byte)ReadIntCol(reader, "Slot", 0xFF);
                        resp[off + 3] = (byte)seq;
                        resp[off + 4] = (byte)ReadIntCol(reader, "Status", 0xFF);
                    }
                }
                catch (Exception ex)
                {
                    // 原版 MuRummyCard 查询失败 → 照样发帧（卡区保持 FF 预填）
                    _log.Warn($"[{Name}] MuRummyCard error: {ex.Message}");
                }
            }

            await connection.SendFrameAsDevsAsync(resp, 0x12, _sub, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] query Name={name} GameType={gameTypeEcho} TotalScore={totalScore}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] error: {ex.Message}");
        }
    }

    /// <summary>按列名取 int：缺列 → fallback；NULL → 0（原版空值缓冲 atoi=0）。</summary>
    private static int ReadIntCol(System.Data.Common.DbDataReader reader, string column, int fallback)
    {
        try
        {
            int ordinal = reader.GetOrdinal(column);
            return reader.IsDBNull(ordinal) ? 0 : Convert.ToInt32(reader[ordinal]);
        }
        catch (IndexOutOfRangeException)
        {
            return fallback;
        }
    }

    private static void AddP(OdbcCommand cmd, object v, OdbcType t) =>
        cmd.Parameters.Add(new OdbcParameter("@" + Guid.NewGuid().ToString("N").Substring(0, 8), t) { Value = v });
}
