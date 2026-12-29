using System.Buffers.Binary;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// 0xFC 恶魔广场最终战（DevilSquareFinal, DSF）缺口批 — 2026-09-14，B 档 6 项。
///
/// 证据：主分发器 0x1400296E0 <c>case 0xFC</c>（底稿 <c>.ida-mcp/_case_0xFC.c</c> /
/// <c>.ida-mcp/_dsf_subs.c</c>）。0x03/0x05 已由 CDevilSquareFinalHandler 覆盖，本批补 6 项：
/// 真 SQL 三项（0x00/0x02/0x07）+ 原版 "DONT USE" 纯日志三项（0x01/0x04/0x06，照抄成 stub）。
///
/// 回包法则：帧头常量 16515072/16515079 = 0x00FC00XX 打包 [6..9] → [6]=sub、[8]=0xFC
/// （DSF 回包头即 0xFC，与请求同码，不同于 ITL 的 0x7D）。
/// </summary>

/// <summary>
/// 0xFC/0x00 双人组队入场校验（sub_1400275E0）→ 回包 <b>0xFC/0x00</b>（20B，<b>恒回包</b>）。
///   EXEC WZ_DevilSquareFinal_CanPartyEnter '%s'(acct1@16), '%s'(name1@27), '%s'(acct2@38), '%s'(name2@49), %d(u8@60)。
///   fetch 有行：col1 → EnterCount、col0 → result（均按槽位 atoi，缺列/无行/失败 → 0）。
///   回包: [12..15]=req[12..15](i32 原样)，[16]=EnterCount，[17]=result。
/// </summary>
internal sealed class CDSFCanPartyEnterHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CDSFCanPartyEnterHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public byte Head => 0xFC;
    public byte? SubHead => 0x00;
    public string Name => "CDSFCanPartyEnter(0xFC/00)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 61) { _log.Warn($"[{Name}] too short ({req.Length} < 61)"); return; }

        int enterCount = 0, result = 0;
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC WZ_DevilSquareFinal_CanPartyEnter ?, ?, ?, ?, ?";
            cmd.Parameters.Add(new OdbcParameter("@a1", OdbcType.VarChar) { Value = CharacterCore.ReadStr(req, 16, 11) });
            cmd.Parameters.Add(new OdbcParameter("@n1", OdbcType.VarChar) { Value = CharacterCore.ReadStr(req, 27, 11) });
            cmd.Parameters.Add(new OdbcParameter("@a2", OdbcType.VarChar) { Value = CharacterCore.ReadStr(req, 38, 11) });
            cmd.Parameters.Add(new OdbcParameter("@n2", OdbcType.VarChar) { Value = CharacterCore.ReadStr(req, 49, 11) });
            cmd.Parameters.Add(new OdbcParameter("@md", OdbcType.SmallInt) { Value = req[60] });
            using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                result = ArcaF8Util.ColI32ByIndex(reader, 0);
                enterCount = ArcaF8Util.ColI32ByIndex(reader, 1);
                _log.Info($"[{Name}] acct1={CharacterCore.ReadStr(req, 16, 11)} result={result} enterCount={enterCount}");
            }
            else
            {
                _log.Warn($"[{Name}] no row (#2) → 0/0");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error → 0/0: {ex.Message}");
        }

        var payload = new byte[10];
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(2, 4), BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(12, 4)));
        payload[6] = unchecked((byte)enterCount);
        payload[7] = unchecked((byte)result);
        await connection.SendFrameAsync(0xFC, 0x00, payload, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] → 0xFC/00 20B");
    }
}

/// <summary>
/// 0xFC/0x02 组队积分落库（sub_140027820）。**不回包**。
///   EXEC WZ_DevilSquareFinal_UpdatePartyPoint '%s'(acct1@10), '%s'(name1@21), %d(i32@32),
///   '%s'(acct2@36), '%s'(name2@47), %d(i32@60), %d(i32@64), %d(i32@68), %d(u8@72), %d(i32@76), %d(u8@80), %d(u8@81)。
///   12 参；fetch 失败仅记错误。
/// </summary>
internal sealed class CDSFUpdatePartyPointHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CDSFUpdatePartyPointHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public byte Head => 0xFC;
    public byte? SubHead => 0x02;
    public string Name => "CDSFUpdatePartyPoint(0xFC/02)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 82) { _log.Warn($"[{Name}] too short ({req.Length} < 82)"); return; }

        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC WZ_DevilSquareFinal_UpdatePartyPoint ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?";
            cmd.Parameters.Add(new OdbcParameter("@a1", OdbcType.VarChar) { Value = CharacterCore.ReadStr(req, 10, 11) });
            cmd.Parameters.Add(new OdbcParameter("@n1", OdbcType.VarChar) { Value = CharacterCore.ReadStr(req, 21, 11) });
            cmd.Parameters.Add(new OdbcParameter("@l1", OdbcType.Int) { Value = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(32, 4)) });
            cmd.Parameters.Add(new OdbcParameter("@a2", OdbcType.VarChar) { Value = CharacterCore.ReadStr(req, 36, 11) });
            cmd.Parameters.Add(new OdbcParameter("@n2", OdbcType.VarChar) { Value = CharacterCore.ReadStr(req, 47, 11) });
            cmd.Parameters.Add(new OdbcParameter("@l2", OdbcType.Int) { Value = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(60, 4)) });
            cmd.Parameters.Add(new OdbcParameter("@type", OdbcType.Int) { Value = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(64, 4)) });
            cmd.Parameters.Add(new OdbcParameter("@point", OdbcType.Int) { Value = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(68, 4)) });
            cmd.Parameters.Add(new OdbcParameter("@b72", OdbcType.SmallInt) { Value = req[72] });
            cmd.Parameters.Add(new OdbcParameter("@d76", OdbcType.Int) { Value = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(76, 4)) });
            cmd.Parameters.Add(new OdbcParameter("@b80", OdbcType.SmallInt) { Value = req[80] });
            cmd.Parameters.Add(new OdbcParameter("@b81", OdbcType.SmallInt) { Value = req[81] });
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] ok, no reply");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}

/// <summary>
/// 0xFC/0x07 奖励领取（内联 case）→ 回包 <b>0xFC/0x07</b>（20B，<b>恒回包</b>）。
///   EXEC WZ_DSF_GetReward '%s'(acct@10), '%s'(name@21), %d(i32@32), %d(i32@40), %d(u8@44), %d(u8@45)。
///   fetch 有行 → [16]=atoi(col0) 截 byte；无行 / exec 失败 → [16]=0xFF(-1)。
///   回包: [12..15]=req[36..39](i32 原样)，[16]=结果。
/// </summary>
internal sealed class CDSFGetRewardHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CDSFGetRewardHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public byte Head => 0xFC;
    public byte? SubHead => 0x07;
    public string Name => "CDSFGetReward(0xFC/07)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 46) { _log.Warn($"[{Name}] too short ({req.Length} < 46)"); return; }

        int result = -1;
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC WZ_DSF_GetReward ?, ?, ?, ?, ?, ?";
            cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = CharacterCore.ReadStr(req, 10, 11) });
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = CharacterCore.ReadStr(req, 21, 11) });
            cmd.Parameters.Add(new OdbcParameter("@d32", OdbcType.Int) { Value = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(32, 4)) });
            cmd.Parameters.Add(new OdbcParameter("@d40", OdbcType.Int) { Value = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(40, 4)) });
            cmd.Parameters.Add(new OdbcParameter("@b44", OdbcType.TinyInt) { Value = req[44] });
            cmd.Parameters.Add(new OdbcParameter("@b45", OdbcType.TinyInt) { Value = req[45] });
            using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                result = ArcaF8Util.ColI32ByIndex(reader, 0);
            }
            else
            {
                _log.Warn($"[{Name}] no row (#2) → result=-1");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error → result=-1: {ex.Message}");
        }

        var payload = new byte[10];
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(2, 4), BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(36, 4)));
        payload[6] = unchecked((byte)result);
        await connection.SendFrameAsync(0xFC, 0x07, payload, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] result={result} → 0xFC/07 20B");
    }
}

/// <summary>
/// 0xFC/0x01·0x04·0x06 —— 原版 "DONT USE." 废弃分支（内联 case 仅记 ERROR 日志、无 SQL、不回包）。
///   照抄行为：WARN 日志 + return。语义上属"原版亦无 SQL"的合理假覆盖。
/// </summary>
internal sealed class CDSFDeprecatedStubHandler : IDataHandler
{
    private readonly byte _sub;
    private readonly string _note;
    private readonly ServerLog _log;
    private readonly DataServerOptions _options;

    public CDSFDeprecatedStubHandler(byte sub, string note, ServerLog log, DataServerOptions options)
    {
        _sub = sub; _note = note; _log = log; _options = options;
    }

    public byte Head => 0xFC;
    public byte? SubHead => _sub;
    public string Name => $"CDSFDeprecated(0xFC/{_sub:X2})";

    public Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Warn($"[{Name}] {(_note.Length > 60 ? _note[..60] : _note)}—— 原版 DONT USE，仅日志不回包");
        return Task.CompletedTask;
    }
}
