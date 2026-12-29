using System.Buffers.Binary;
using System.Data.Odbc;
using System.Text;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CLuckyCoin (0x1A) —— 按 sub 精确分派（原版 <c>sub_1400296E0</c> case 0x1A。
/// 旧实现是 head 级通配、只做 0x00，且回帧是自造的 56B）。
///
/// <para><b>0x1A/00 读</b>（原版 <c>sub_140056580</c>，帧长 0x28=40）：
/// <c>SELECT * FROM LuckyCoin WHERE AccountID=...</c>；无行则
/// <c>INSERT INTO LuckyCoin (AccountID,LuckyCoin) VALUES ('%s',0)</c>。
/// 回帧 40B：<c>[10..31]</c> 回显请求（[12..18] 7B + [19..22] 4B + [24..31] 8B，[23] 不写），
/// <c>[32]=1</c> 仅当 INSERT 失败，<c>[36..39]=LuckyCoin i32</c>（缺列 -1）。</para>
///
/// <para><b>0x1A/01 读</b>：同一条 SELECT，**不建行**。回帧 40B：
/// <c>[10..31]</c> 回显、<c>[32]</c> 有无行标志（无行 1 / 有行 0）、<c>[33]=req[32]</c>、
/// <c>[36..39]=LuckyCoin i32</c>（缺列 -1；无行 0）。</para>
///
/// <para><b>0x1A/02 读</b>：同一条 SELECT，**不建行**。回帧 48B：
/// <c>[10..31]</c> 回显、<c>[32]</c> 有无行标志、<c>[36..39]=req[32..35]</c> 原样回带、
/// <c>[40..43]=LuckyCoin i32</c>（无行时保留请求回带值、[32]=1）。</para>
///
/// <para><b>0x1A/30 写</b>（加币）：SELECT；无行
/// <c>INSERT ... VALUES ('%s',req[24])</c> 后结束；有行 <c>new = current + req[24]</c>，
/// 超过 <see cref="int.MaxValue"/> 钳到 int.Max，再 <c>UPDATE LuckyCoin SET LuckyCoin=new</c>。
/// <b>无回帧</b>。</para>
///
/// <para><b>0x1A/31 写</b>（扣币）：SELECT；无行
/// <c>INSERT ... VALUES ('%s',0)</c> 后结束；有行 <c>new = req[24] &lt;= current ? current-req[24] : 0</c>，
/// 再 UPDATE。<b>无回帧</b>。</para>
///
/// <para>其余 sub 原版 case 0x1A 直接 return 1（丢帧）⇒ 不注册，交 Census。</para>
/// </summary>
internal sealed class CLuckyCoinHandler : IDataHandler
{
    private readonly byte _sub;

    public byte Head => 0x1A;
    public byte? SubHead => _sub;
    public string Name => "CLuckyCoin(0x1A/" + _sub.ToString("X2") + ")";

    /// <summary>0x1A/00 回显到 [10..31] ⇒ 至少 32B。</summary>
    internal const int ReadMinLength = 32;
    /// <summary>0x1A/01 额外读 req[32] ⇒ 至少 33B。</summary>
    internal const int Read01MinLength = 33;
    /// <summary>0x1A/02 额外读 req[32..35] ⇒ 至少 36B。</summary>
    internal const int Read02MinLength = 36;
    /// <summary>0x1A/30·31 读 AccountID@12(11B) + Amount i32@24 ⇒ 至少 28B。</summary>
    internal const int WriteMinLength = 28;

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CLuckyCoinHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _sub = sub; _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;

        switch (_sub)
        {
            case 0x00:
            case 0x01:
            case 0x02:
                await HandleReadAsync(packet, connection, cancellationToken).ConfigureAwait(false);
                return;
            case 0x30:
            case 0x31:
                await HandleWriteAsync(packet, cancellationToken).ConfigureAwait(false);
                return;
            default:
                _log.Warn($"[{Name}] unhandled sub=0x{_sub:X2}; dropped (native case 0x1A returns 1)");
                return;
        }
    }

    private async Task HandleReadAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        int min = _sub switch
        {
            0x01 => Read01MinLength,
            0x02 => Read02MinLength,
            _ => ReadMinLength,
        };
        if (packet.Length < min) { _log.Warn($"[{Name}] read too short: {packet.Length} < {min}"); return; }

        byte[] b = packet.ToArray();
        string account = ParseAccountId(b);

        try
        {
            using var conn = _db.Create();
            int coins = 0;
            bool found = false;
            bool insertFailed = false;

            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                cmd.CommandText = "SELECT * FROM LuckyCoin WHERE AccountID=?";
                AddP(cmd, account, OdbcType.VarChar);
                using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    found = true;
                    coins = ReadLuckyCoin(reader);
                }
            }

            // 仅 0x1A/00 自动建行（原版 sub_140056580 的 INSERT ... VALUES('%s',0)）。
            if (!found && _sub == 0x00)
            {
                try
                {
                    using var ins = (OdbcCommand)conn.CreateCommand();
                    ins.CommandText = "INSERT INTO LuckyCoin (AccountID,LuckyCoin) VALUES (?,0)";
                    AddP(ins, account, OdbcType.VarChar);
                    await ins.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                    coins = 0;
                }
                catch (Exception ex)
                {
                    insertFailed = true;
                    _log.Warn($"[{Name}] auto-create failed: {ex.Message}");
                }
            }

            byte[] frame = BuildReadFrame(_sub, b, coins, found, insertFailed);
            await connection.SendFrameAsDevsAsync(frame, 0x1A, _sub, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] Account={account} found={found} coins={coins} insertFailed={insertFailed}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    private async Task HandleWriteAsync(ReadOnlyMemory<byte> packet, CancellationToken cancellationToken)
    {
        if (packet.Length < WriteMinLength) { _log.Warn($"[{Name}] write too short: {packet.Length} < {WriteMinLength}"); return; }

        var req = ParseWriteRequest(packet.Span);

        try
        {
            using var conn = _db.Create();
            bool found = false;
            int current = 0;

            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                cmd.CommandText = "SELECT LuckyCoin FROM LuckyCoin WHERE AccountID=?";
                AddP(cmd, req.AccountId, OdbcType.VarChar);
                using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    found = true;
                    current = reader.IsDBNull(0) ? 0 : Convert.ToInt32(reader[0]);
                }
            }

            if (!found)
            {
                // 0x30 建请求值；0x31 建 0（伪码/反汇编分支逐句：0x14002c0ca 加币支 / 0x14002c08c 插入 0）。
                int initial = _sub == 0x30 ? req.Amount : 0;
                using var ins = (OdbcCommand)conn.CreateCommand();
                ins.CommandText = "INSERT INTO LuckyCoin (AccountID,LuckyCoin) VALUES (?,?)";
                AddP(ins, req.AccountId, OdbcType.VarChar);
                AddP(ins, initial, OdbcType.Int);
                await ins.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                _log.Info($"[{Name}] Account={req.AccountId} insert={initial}");
                return;
            }

            int next = ComputeNext(_sub, current, req.Amount);

            using var upd = (OdbcCommand)conn.CreateCommand();
            upd.CommandText = "UPDATE LuckyCoin SET LuckyCoin=? WHERE AccountID=?";
            AddP(upd, next, OdbcType.Int);
            AddP(upd, req.AccountId, OdbcType.VarChar);
            await upd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] Account={req.AccountId} current={current} req={req.Amount} next={next}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    /// <summary>AccountID = ASCII 11B @12（与旧实现一致，NUL 尾部裁掉）。</summary>
    internal static string ParseAccountId(ReadOnlySpan<byte> packet) =>
        System.Text.Encoding.GetEncoding("GBK").GetString(packet.Slice(12, 11)).TrimEnd('\0');   // P1-1

    internal readonly record struct WriteRequest(string AccountId, int Amount);

    /// <summary>0x1A/30·31 纯解析：AccountID@12(11B) · Amount i32@24。</summary>
    internal static WriteRequest ParseWriteRequest(ReadOnlySpan<byte> packet) =>
        new(ParseAccountId(packet), BinaryPrimitives.ReadInt32LittleEndian(packet.Slice(24, 4)));

    /// <summary>
    /// 0x1A/30·31 数值支（反汇编锚 0x14002c0ca / 0x14002c03c）：
    /// 30 = current + req，超过 int.Max 封顶；31 = current - req，req &gt; current 时归 0。
    /// </summary>
    internal static int ComputeNext(byte sub, int current, int amount)
    {
        if (sub == 0x31)
            return amount <= current ? current - amount : 0;
        long sum = (long)current + amount;
        return sum > int.MaxValue ? int.MaxValue : (int)sum;
    }

    /// <summary>按 LuckyCoin 列名取值；缺列返回 -1（原版 atoi 前的默认 0xFFFFFFFF）。</summary>
    private static int ReadLuckyCoin(System.Data.Common.DbDataReader reader)
    {
        int ordinal;
        try { ordinal = reader.GetOrdinal("LuckyCoin"); }
        catch (IndexOutOfRangeException) { return -1; }
        return reader.IsDBNull(ordinal) ? 0 : Convert.ToInt32(reader[ordinal]);
    }

    /// <summary>
    /// 0x1A 读回帧（绝对偏移；发送前 SendFrameAsDevsAsync 会重写 [0][1..4][5][6][7][8][9]）。
    /// 00/01=40B，02=48B。伪码锚：sub_140056580（00）· sub_1400296E0 case 0x1A（01/02）。
    /// </summary>
    internal static byte[] BuildReadFrame(byte sub, ReadOnlySpan<byte> request, int coins, bool found, bool insertFailed = false)
    {
        int length = sub == 0x02 ? 48 : 40;
        var frame = new byte[length];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), length);
        frame[5] = 0xF9;
        frame[6] = sub;
        frame[8] = 0x1A;

        // 回显：*(WORD*)(a2+10) · *(7B)(a2+0xc) · *(DWORD*)(a2+0x13) · *(QWORD*)(a2+0x18)。
        frame[10] = request[10];
        frame[11] = request[11];
        request.Slice(12, 7).CopyTo(frame.AsSpan(12));    // [12..18]
        request.Slice(19, 4).CopyTo(frame.AsSpan(19));    // [19..22]（[23] 原版不写）
        request.Slice(24, 8).CopyTo(frame.AsSpan(24));    // [24..31]

        switch (sub)
        {
            case 0x01:
                frame[32] = found ? (byte)0 : (byte)1;
                frame[33] = request[32];
                WriteI32(frame, 36, coins);
                break;
            case 0x02:
                frame[32] = found ? (byte)0 : (byte)1;
                request.Slice(32, 4).CopyTo(frame.AsSpan(36));
                if (found) WriteI32(frame, 40, coins);
                break;
            default:
                // 0x1A/00：[32] 仅表示 INSERT 失败，不是“无行”。
                frame[32] = insertFailed ? (byte)1 : (byte)0;
                WriteI32(frame, 36, coins);
                break;
        }
        return frame;
    }

    private static void WriteI32(byte[] frame, int offset, int value) =>
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(offset, 4), value);

    private static void AddP(OdbcCommand cmd, object v, OdbcType t) =>
        cmd.Parameters.Add(new OdbcParameter("@" + Guid.NewGuid().ToString("N").Substring(0, 8), t) { Value = v });
}
