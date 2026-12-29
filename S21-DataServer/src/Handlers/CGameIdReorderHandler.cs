using System.Data;
using System.Data.Odbc;
using System.Text;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CGameIdReorder (实装 2026-09-05)。IDA 还原自原版 sub_14001A750 (head=0x4C, 无 sub):
///   请求: [10..20]=AccountID [21..30]=10 个源槽位序号(0-based,>=10 表示该目标槽清空)
///   流程: SELECT * FROM AccountCharacter WHERE Id → 缓存 GameID1..10/CharacterIndex1..10
///         → 按请求顺序逐槽 UPDATE GameID{d}=旧GameID{order} / NULL,-1。无回包。
///
/// <para><b>sub 门（2026-10-30 取证并补）</b>：分发器 <c>sub_1400296E0</c> 的 head 0x4C 支同为窄门，
/// 一手反汇编 <c>0x14002e7ed</c>：
/// <code>
/// 0x14002e7ed  cmp     [rsi+6], r12b          ; r12b = 0；jumptable case 76
/// 0x14002e7f1  jnz     def_1400297AD          ; ★ sub != 0 → default 支
/// 0x14002e7f7  mov     r8d, [rdi+218h]
/// 0x14002e7fe  mov     rdx, rsi
/// 0x14002e801  call    sub_14001A750
/// 0x14002e806  jmp     def_1400297AD          ; return 1
/// </code>
/// ⇒ 只有 <c>sub == 0x00</c> 进 <c>sub_14001A750</c>。本支<b>是写侧</b>（十槽 UPDATE），
/// 旧实现无门 ⇒ 任意非零 sub 都会重排 <c>AccountCharacter</c>，比多回一帧更严重；
/// 现按原版在非零 sub 时零 SQL 直返。</para>
/// </summary>
internal sealed class CGameIdReorderHandler : IDataHandler
{
    public byte Head => 0x4C;
    public byte? SubHead => null;
    public string Name => "CGameIdReorder(0x4C)";

    /// <summary>原生 case 76 的窄门判据：<c>cmp [rsi+6], 0</c> ⇒ 只有 sub 0x00 有职责。</summary>
    internal static bool SubHasDuty(byte sub) => sub == 0x00;

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CGameIdReorderHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        // 原生 case 76：sub != 0 → default return 1（零 SQL、零回帧），见类头反汇编。
        if (obs.SubHead is null || !SubHasDuty(obs.SubHead.Value)) return;
        byte[] req = packet.ToArray();
        if (req.Length < 31) { _log.Warn($"[{Name}] too short"); return; }
        GbkInit.Ensure();

        string account = CharacterCore.ReadStr(req, 10, 11);

        try
        {
            using var conn = _db.Create();
            string[] gameIds = new string[10];
            long[] indices = new long[10];
            bool rowFound;
            using (var cmd = (OdbcCommand)conn.CreateCommand())
            {
                cmd.CommandText = "SELECT * FROM AccountCharacter WHERE Id=?";
                cmd.Parameters.Add(new OdbcParameter("@id", OdbcType.VarChar) { Value = account });
                using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                rowFound = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
                if (rowFound)
                {
                    for (int i = 0; i < 10; i++)
                    {
                        gameIds[i] = CharacterCore.ColStr(reader, $"GameID{i + 1}");
                        indices[i] = CharacterCore.ColI64(reader, $"CharacterIndex_{i + 1}", -1);
                    }
                }
            }
            if (!rowFound)
            {
                _log.Warn($"[{Name}] account not found: {account}");
                return;
            }
            for (int d = 0; d < 10; d++)
            {
                byte src = req[21 + d];
                using var cmd = (OdbcCommand)conn.CreateCommand();
                if (src < 10)
                {
                    cmd.CommandText = $"UPDATE AccountCharacter SET GameID{d + 1}=?,CharacterIndex_{d + 1}=? WHERE Id=?";
                    cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = (object?)gameIds[src] ?? string.Empty });
                    cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.BigInt) { Value = indices[src] });
                }
                else
                {
                    cmd.CommandText = $"UPDATE AccountCharacter SET GameID{d + 1}=NULL,CharacterIndex_{d + 1}=-1 WHERE Id=?";
                    cmd.Parameters.Add(new OdbcParameter("@id", OdbcType.VarChar) { Value = account });
                }
                if (src < 10)
                    cmd.Parameters.Add(new OdbcParameter("@id", OdbcType.VarChar) { Value = account });
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            _log.Info($"[{Name}] reordered Account={account} order={string.Join(',', req[21..31])}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}
