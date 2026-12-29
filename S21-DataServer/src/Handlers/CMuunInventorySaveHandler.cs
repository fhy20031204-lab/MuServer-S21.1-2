using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CMuunInventory 存盘 (0x27/0x30)。IDA: 主分发器 0x1400296E0 内联 <c>case 0x27</c> 的
///   <c>switch(pkt[6]) → case 0x30</c>，先 <c>SELECT Name FROM MuunInventory WHERE CharacterIndex=pkt[2616]</c>：
///   无行(查询失败/SQLFetch==100) → INSERT INTO MuunInventory (Name,Items,CharacterIndex) VALUES('%s',?,%I64d)；
///   有行 → UPDATE MuunInventory SET Items=? WHERE CharacterIndex=%I64d。Items 绑 SQL_C_BINARY 0xA0F=2575B
///   取自 pkt[34]；Name pkt[23..33]；CharacterIndex pkt[2616]（小端）。**不回包**。
///   与 <see cref="CEventInventorySaveHandler"/> 同形（Items 更大 2575B、ci 偏移 2616）。
/// 2026-09-12 缺口重盘 ★ 第一优先末项；真实帧回读验证（定长 2624B：name@23、ci@2616、items@34 起 0xFF 空包）。
/// </summary>
internal sealed class CMuunInventorySaveHandler : IDataHandler
{
    public byte Head => 0x27;
    public byte? SubHead => 0x30;
    public string Name => "CMuunInvenSave(0x27/30)";

    private const int NameOff = 23, ItemsOff = 34, ItemsLen = 2575, CiOff = 2616, MinLen = 2624;

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CMuunInventorySaveHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < MinLen) { _log.Warn($"[{Name}] too short ({req.Length}<{MinLen})"); return; }

        string name = LoginChainUtil.ReadStr(req, NameOff, 11);
        byte[] items = new byte[ItemsLen];
        Array.Copy(req, ItemsOff, items, 0, ItemsLen);
        long charIndex = BitConverter.ToInt64(req, CiOff);

        try
        {
            using var conn = _db.Create();
            bool exists;
            using (var chk = (OdbcCommand)conn.CreateCommand())
            {
                chk.CommandText = "SELECT Name FROM MuunInventory WHERE CharacterIndex=?";
                chk.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = charIndex });
                using var rdr = await chk.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                exists = await rdr.ReadAsync(cancellationToken).ConfigureAwait(false);
            }

            using var cmd = (OdbcCommand)conn.CreateCommand();
            if (exists)
            {
                cmd.CommandText = "UPDATE MuunInventory SET Items=? WHERE CharacterIndex=?";
                cmd.Parameters.Add(new OdbcParameter("@items", OdbcType.VarBinary, ItemsLen) { Value = items });
                cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = charIndex });
            }
            else
            {
                cmd.CommandText = "INSERT INTO MuunInventory (Name,Items,CharacterIndex) VALUES (?,?,?)";
                cmd.Parameters.Add(new OdbcParameter("@name", OdbcType.VarChar, 11) { Value = name });
                cmd.Parameters.Add(new OdbcParameter("@items", OdbcType.VarBinary, ItemsLen) { Value = items });
                cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = charIndex });
            }
            int rows = await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] charIdx={charIndex} name={name} {(exists ? "UPDATE" : "INSERT")} items={ItemsLen}B rows={rows} no reply");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}
