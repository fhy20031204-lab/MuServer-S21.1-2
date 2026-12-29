using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CItemCompensationLevel (P0, 实装 2026-09-05)。IDA 还原自原版 sub_1400296E0:
///   0xFD/0x56 写 -> sub_14004F360: INSERT(Account,Name,rewardID,rewardIndex,rewardDate=GetDate(),CharacterIndex)
///   0xFD/0x57 读 -> sub_14004F3D0: SELECT WHERE CharacterIndex=? → 回包 rows(8B=rewardID+rewardIndex)+count
/// 请求偏移(写): +12 Account(11B) +23 Name(11B) +36 rewardID(i32) +40 rewardIndex(i32) +48 CharacterIndex(i64)
/// </summary>
internal sealed class CItemCompensationLevelHandler : IDataHandler
{
    private readonly byte _sub;
    public byte Head => 0xFD;
    public byte? SubHead => _sub;
    public string Name => "CItemCompensationLevel(0xFD/" + _sub.ToString("X2") + ")";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CItemCompensationLevelHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _sub = sub;
        _log = log;
        _db = db;
        _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;

        try
        {
            byte[] b = packet.ToArray();
            using var conn = _db.Create();
            if (_sub == 0x56)
            {
                using var cmd = (OdbcCommand)conn.CreateCommand();
                if (packet.Length < 56) { _log.Warn($"[{Name}] too short"); return; }
                // ★ 2026-10-24（P1-1/G3）：Account/Name 是玩家文本，GBK 解码（原版 sub_14004F360 原始字节绑定）。
                GbkInit.Ensure();
                var gbk = System.Text.Encoding.GetEncoding("GBK");
                string account = gbk.GetString(b, 12, 11).TrimEnd('\0');
                string name = gbk.GetString(b, 23, 11).TrimEnd('\0');
                int rewardId = BitConverter.ToInt32(b, 36);
                int rewardIndex = BitConverter.ToInt32(b, 40);
                long ci = BitConverter.ToInt64(b, 48);
                cmd.CommandText = "INSERT INTO ItemCompensationLevel (Account,Name,rewardID,rewardIndex,rewardDate,CharacterIndex) VALUES (?,?,?,?,GetDate(),?)";
                AddP(cmd, account, OdbcType.VarChar); AddP(cmd, name, OdbcType.VarChar);
                AddP(cmd, rewardId, OdbcType.Int); AddP(cmd, rewardIndex, OdbcType.Int);
                AddP(cmd, ci, OdbcType.BigInt);
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                _log.Info($"[{Name}] insert Account={account} rewardID={rewardId}");
                return;
            }

            // 0x57 读
            if (packet.Length < 56) { _log.Warn($"[{Name}] too short"); return; }
            // 请求布局：account@12 / CharacterIndex@48(读 8B 到 [55]，正好卡在包尾)。
            long characterIndex = BitConverter.ToInt64(b, 48);
            var rows = new List<(int RewardId, int RewardIndex)>();
            bool sqlOk = true;
            try
            {
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "SELECT rewardID, rewardIndex FROM ItemCompensationLevel WHERE CharacterIndex=?";
                AddP(cmd, characterIndex, OdbcType.BigInt);
                using (var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        rows.Add((
                            reader.IsDBNull(0) ? -1 : Convert.ToInt32(reader[0]),
                            reader.IsDBNull(1) ? -1 : Convert.ToInt32(reader[1])));
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                sqlOk = false;
                _log.Warn($"[{Name}] query failed: {ex.Message}");
            }

            // ★ 2026-10-24（P0-4，G4 一手复核）：原版 sub_14004F3D0 帧长公式 = n10*4，n10=10 起步、
            //   每行 +2 ⇒ **40 + 8×行数**；[32..35] = 行数 count(i32)（v18），[40..] 每行 8B
            //   （rewardID i32 + rewardIndex i32）。旧实现写死 40B 且行数据从不落帧（零行样本
            //   generalize 的方法论事故）⇒ 补偿等级列表永远空。
            //   SQL 失败（sub_140061E40 返 0）⇒ 只发 40B 头，count 不更新（栈残留 ⇒ 主侧置 0，合规）。
            int bodyLen = 40 + rows.Count * 8;
            var resp = new byte[bodyLen];
            resp[0] = 0x38; resp[5] = 0xF9; resp[6] = _sub; resp[8] = 0xFD;
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), bodyLen);
            // 头部回显：[10..11]=req[10..11]、[12..19]=req[12..19]、[19..22]=req[19..22]、[24..31]=req[24..31]。
            if (b.Length >= 32) Array.Copy(b, 10, resp, 10, Math.Min(22, b.Length - 10));
            if (sqlOk)
            {
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(32, 4), rows.Count);
            }
            for (int i = 0; i < rows.Count; i++)
            {
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(40 + i * 8, 4), rows[i].RewardId);
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(44 + i * 8, 4), rows[i].RewardIndex);
            }
            await connection.SendFrameAsDevsAsync(resp, 0xFD, _sub, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] query CharacterIndex={characterIndex} rows={rows.Count} frameLen={bodyLen}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    private static void AddP(OdbcCommand cmd, object v, OdbcType t) =>
        cmd.Parameters.Add(new OdbcParameter("@" + Guid.NewGuid().ToString("N").Substring(0, 8), t) { Value = v });
}
