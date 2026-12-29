using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// BombHunt 关卡存盘 (0x12/0x21)。IDA: 主分发器 0x1400296E0 内联 <c>case 0x12</c> 的
///   <c>switch(pkt[6]) → case 0x21</c>：
///   <c>EXEC WZ_BombHuntSetSave '%s', '%s', %d, %d, '%s'</c>
///     = acct pkt[10] / name pkt[21] / 关卡格数? pkt[36](u8) / 某序号 pkt[34](u16) / 配置串 pkt[37]。
///   纯 EXEC 存储过程、**不回包**（原版 goto 清理，仅 return 1）。
/// 2026-09-12 缺口重盘列为 ★ 第一优先（旧 P0 已实况丢副作用）；帧偏移经真机帧回读验证
///   （真实帧总长 86：acct@10、name@21、u16@34=0、u8@36=0、配置串@37）。
/// </summary>
internal sealed class CBombHuntSetSaveHandler : IDataHandler
{
    public byte Head => 0x12;
    public byte? SubHead => 0x21;
    public string Name => "CBombHuntSetSave(0x12/21)";

    private const int AcctOff = 10, NameOff = 21, WordOff = 34, ByteOff = 36, SetOff = 37, MinLen = 37;

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CBombHuntSetSaveHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < MinLen) { _log.Warn($"[{Name}] too short ({req.Length}<{MinLen})"); return; }

        string acct = LoginChainUtil.ReadStr(req, AcctOff, NameOff - AcctOff);
        string name = LoginChainUtil.ReadStr(req, NameOff, 11);   // name 域 21..31；[32..33] 不是名字
        int word34 = BitConverter.ToUInt16(req, WordOff);
        byte byte36 = req[ByteOff];
        string setStr = LoginChainUtil.ReadStr(req, SetOff, req.Length - SetOff);

        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            // 参数顺序严格对齐 EXEC 模板：'%s'(acct) '%s'(name) %d(byte36) %d(word34) '%s'(setStr)
            cmd.CommandText = "EXEC WZ_BombHuntSetSave ?, ?, ?, ?, ?";
            cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar, 11) { Value = acct });
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar, 11) { Value = name });
            cmd.Parameters.Add(new OdbcParameter("@b", OdbcType.TinyInt) { Value = byte36 });
            cmd.Parameters.Add(new OdbcParameter("@w", OdbcType.Int) { Value = word34 });
            cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.VarChar) { Value = setStr });
            int rows = await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] acct={acct} name={name} b36={byte36} w34={word34} set.len={setStr.Length} rows={rows} no reply");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}
