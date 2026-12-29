using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CMUQuest (0x10/0x40) — IDA sub_14005AC00 + 原版 golden 实证(2026-09-07)。
/// 旧版 88B 布局臆造且行数据从 off=4 起覆盖帧长字段(越界/乱帧根因之一)。
/// 请求 56B: CharacterIndex[48..55](i64)。
/// 回包 len=40+rows*24:
///   [6]=0x40回显 [10..17]=req[12..19]回显 [18..23]=req[20..25]回显 [24..31]=req[24..31]回显
///   [32..33]=GS号(req[10..11])回显 [34..35]=行数(u16) [36..39]=0
/// 行 24B: QuestChapter/QuestIndex/QuestState/QuestObjective/QuestRepeatCycleCount(5×i32) + [20]=0 + [21..23]=0
/// </summary>
internal sealed class CMUQuestHandler : IDataHandler
{
    public byte Head => 0x10;
    public byte? SubHead => 0x40;
    public string Name => "CMUQuest(0x10/40)";

    private const int RowSize = 24;

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CMUQuestHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        if (packet.Length < 56) { _log.Warn($"[{Name}] too short"); return; }
        byte[] b = packet.ToArray();
        long characterIndex = BitConverter.ToInt64(b, 48);

        try
        {
            var rows = new List<byte[]>();
            using (var conn = _db.Create())
            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                cmd.CommandText = "SELECT QuestChapter, QuestIndex, QuestState, QuestObjective, QuestRepeatCycleCount FROM MuQuestInfo WHERE CharacterIndex=?";
                cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = characterIndex });
                using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    var row = new byte[RowSize];
                    for (int i = 0; i < 5; i++)
                        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(row.AsSpan(i * 4, 4),
                            reader.IsDBNull(i) ? -1 : Convert.ToInt32(reader[i]));
                    // ★ 2026-10-24（P1-9b，G4）：行尾 [20]=0（已有）、[21..22]=req[23..24]、[23]=req[25]
                    //   —— 原版 *(_WORD*)&v6[n40_1+21]=*(_WORD*)&v23[11]、v6[n40_1+23]=v23[13]
                    //   （v23 = 请求回显区，v23[k] = req[12+k]）。
                    if (b.Length >= 26)
                    {
                        row[21] = b[23];
                        row[22] = b[24];
                        row[23] = b[25];
                    }
                    rows.Add(row);
                }
            }

            int bodyLen = 40 + rows.Count * RowSize;
            var resp = new byte[bodyLen];
            resp[0] = 0x38;
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), bodyLen);
            resp[5] = 0xF9; resp[6] = 0x40; resp[8] = 0x10;
            // [10..17]=req[12..19], [18..23]=req[20..25]
            if (b.Length >= 23) Array.Copy(b, 12, resp, 10, 8);
            if (b.Length >= 23) Array.Copy(b, 20, resp, 18, 3);
            // ★ 2026-10-24（V 轮 F4/P2 微）：帧头 [21..23]=req[23..25]——原版 FUN_14005AC00 :59415-59416
            //   *(uint*)(帧+0x12)=CONCAT13(uStack_63,uStack_66)、*(ushort*)(帧+0x16)=CONCAT11(local_61,uStack_62)，
            //   uStack_66=req[20..22]、uStack_63/62/61=req[23..25]（与行尾 [21..23] 同源栈区，req[12+k] 回显区）；
            //   旧实现只拷 [18..20]，[21..23] 恒 0。
            if (b.Length >= 26) Array.Copy(b, 23, resp, 21, 3);
            CopyEcho(b, resp, 24, 31);
            if (b.Length >= 12) Array.Copy(b, 10, resp, 32, 2); // GS号@32
            System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(resp.AsSpan(34, 2), (short)rows.Count);
            int off = 40;
            foreach (var r in rows) { Array.Copy(r, 0, resp, off, RowSize); off += RowSize; }
            await connection.SendFrameAsDevsAsync(resp, 0x10, 0x40, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] CharacterIndex={characterIndex} rows={rows.Count}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    private static void CopyEcho(byte[] req, byte[] resp, int start, int endInclusive)
    {
        int len = endInclusive - start + 1;
        if (req.Length >= endInclusive + 1)
            Array.Copy(req, start, resp, start, len);
    }
}
