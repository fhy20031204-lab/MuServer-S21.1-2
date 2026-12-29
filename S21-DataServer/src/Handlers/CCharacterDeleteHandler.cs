using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using System.Text;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CCharacterDelete (实装 2026-09-05)。IDA 还原自原版 sub_140020B20 (head=0x03, 无 sub):
///   请求: [12..22]=AccountID, [32..42]=Name
///   流程: 校验名字 → EXEC WZ_DeleteCharacter(account,name) → result=首列
///         → result==1: 读 AccountCharacter GameID1..10 → 找到被删角色槽位后前移压实,
///           GameID10=NULL/CharacterIndex_10=-1(仅当【目的槽】名字长度>=2 才搬 —— DS39-A1)
///   回包 40B: [10..11]=echo req10 [12..22]=echo account 区 [19..22] dword 覆盖
///             [24..31]=echo [32]=result(1=成功 0=失败)
/// </summary>
internal sealed class CCharacterDeleteHandler : IDataHandler
{
    public byte Head => 0x03;
    public byte? SubHead => null;
    public string Name => "CCharacterDelete(0x03)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CCharacterDeleteHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 43) { _log.Warn($"[{Name}] too short"); return; }
        GbkInit.Ensure();
        var gbk = Encoding.GetEncoding("GBK");

        string account = CharacterCore.ReadStr(req, 12, 11);
        string name = CharacterCore.ReadStr(req, 32, 11);

        byte result = 0;
        // 原版 sub_140020B20 的门查的是**定宽 11 字节裸槽**（do/while n11<11，不在 NUL 收口），
        // 命中即回 40B 且 result=0，`WZ_DeleteCharacter` 一腿不发。
        if (!CharacterCore.HasForbiddenNameSlotByte(req.AsSpan(32, 11)))
        {
            try
            {
                using var conn = _db.Create();
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    cmd.CommandText = "{ CALL WZ_DeleteCharacter(?,?) }";
                    cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                    cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
                    var r = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                    result = r is null || r is DBNull ? (byte)0 : Convert.ToByte(r);
                }
                if (result == 0)
                {
                    _log.Warn($"[{Name}] char dont exist IN Character.dbo [Name:{name}]");
                }
                else
                {
                    // 槽位压实
                    string[] gameIds = new string[10];
                    long[] indices = new long[10];
                    bool rowFound = false;
                    using (var cmd = (OdbcCommand)conn.CreateCommand())
                    {
                        cmd.CommandText = "SELECT * FROM AccountCharacter WHERE Id=?";
                        cmd.Parameters.Add(new OdbcParameter("@id", OdbcType.VarChar) { Value = account });
                        using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                        if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                        {
                            rowFound = true;
                            for (int i = 0; i < 10; i++)
                            {
                                gameIds[i] = CharacterCore.ColStr(reader, $"GameID{i + 1}");
                                indices[i] = CharacterCore.ColI64(reader, $"CharacterIndex_{i + 1}", -1);
                            }
                        }
                    }
                    if (rowFound)
                    {
                        int at = -1;
                        for (int i = 0; i < 10; i++)
                            if (string.Equals(gameIds[i], name, StringComparison.OrdinalIgnoreCase)) { at = i; break; }
                        if (at >= 0)
                        {
                            foreach (var (column, shiftName, shiftIndex) in PlanCompaction(gameIds, indices, at))
                            {
                                using var cmd = (OdbcCommand)conn.CreateCommand();
                                cmd.CommandText = $"UPDATE AccountCharacter SET GameID{column}=?,CharacterIndex_{column}=? WHERE Id=?";
                                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = shiftName });
                                cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.BigInt) { Value = shiftIndex });
                                cmd.Parameters.Add(new OdbcParameter("@id", OdbcType.VarChar) { Value = account });
                                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                            }
                            using var cmdNull = (OdbcCommand)conn.CreateCommand();
                            cmdNull.CommandText = "UPDATE AccountCharacter SET GameID10=NULL,CharacterIndex_10=-1 WHERE Id=?";
                            cmdNull.Parameters.Add(new OdbcParameter("@id", OdbcType.VarChar) { Value = account });
                            await cmdNull.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                        }
                    }
                }
                _log.Info($"[{Name}] Account={account} Name={name} result={result}");
            }
            catch (Exception ex)
            {
                _log.Warn($"[{Name}] db error: {ex.Message}");
                result = 0;
            }
        }
        else
        {
            _log.Warn($"[{Name}] CheckTextSyntax Error [Name:{name}]");
        }

        byte[] resp = new byte[40];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), 40);
        resp[5] = 0xF9; resp[6] = 0; resp[8] = 0x03;
        Array.Copy(req, 10, resp, 10, 2);
        Array.Copy(req, 12, resp, 12, 8);
        Array.Copy(req, 19, resp, 19, 4);
        Array.Copy(req, 24, resp, 24, 8);
        resp[32] = result;
        await connection.SendFrameAsDevsAsync(resp, 0x03, 0x00, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] resp result={result}");
    }

    /// <summary>
    /// 原版 <c>sub_140020B20</c> 的压实计划（<b>纯函数</b>）。<paramref name="at"/> = 被删名所在槽（0..9）。
    ///
    /// <para>原版伪码：<c>n9 = at; do { n9_1 = n9; n2 = j_strlen(v43 + 11*n9++); if (n2 &gt;= 2)
    /// UPDATE AccountCharacter SET GameID(n9) ← v43[n9_1+1], CharacterIndex(n9) ← v44[n9_1+1] } while (n9 &lt; 9)</c>。
    /// 列名 <c>GameID%d</c> 用 1-based <c>n9 = k+1</c>，即目的槽 <c>k</c>；源槽是 <c>k+1</c>。
    /// <b>守卫读的是目的槽 <c>v43[k]</c> 的现名</b>（不是源槽 <c>k+1</c>）。</para>
    ///
    /// <para>DS39-A1：旧实现把守卫写成源槽 <c>gameIds[k+1]</c>（差一）—— 被删名后跟空槽时整段
    /// <c>continue</c>，已删角色名留在原列（幽灵槽），且后续槽会整列错位重名。原版在空槽处
    /// 只跳过该次搬运，<b>hole 之后的非空槽仍照常左移</b>，本函数逐条复刻。</para>
    /// </summary>
    internal static List<(int Column, string Name, long Index)> PlanCompaction(
        string[] gameIds, long[] indices, int at)
    {
        var shifts = new List<(int Column, string Name, long Index)>(9);
        if (at < 0 || at >= 10) return shifts;
        for (int k = at; k < 9; k++)
        {
            if ((gameIds[k] ?? string.Empty).Length < 2) continue;   // 原版 j_strlen(v43[k]) >= 2
            shifts.Add((k + 1, gameIds[k + 1] ?? string.Empty, indices[k + 1]));
        }
        return shifts;
    }
}
