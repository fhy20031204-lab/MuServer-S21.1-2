using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using System.Text;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CCharacterCreate (实装 2026-09-05)。IDA 还原自原版 sub_140020280 (head=0x02, 无 sub):
///   请求: [12..22]=AccountID, [32..42]=Name, [43]=type(byte)
///   流程: 校验名字非法字符(<=0x27 且 ∈{8,10,32,34,39} 拒绝)
///         → SELECT * FROM AccountCharacter WHERE Id → 找第一个空 GameID 槽(无→result=2)
///         → EXEC WZ_CreateCharacter(account,name,type) → result=首列
///         → result==1: 查 CharacterIndex → 回写 GameID{slot+1}/CharacterIndex_{slot+1}
///                      → CreacteCharacterLimit upsert(CreateCount+1)
///           （回查查空仍写 -1 且照计数，为原版逐支照抄，判决与锚点见 <see cref="DecideSlotWrite"/>）
///   回包 80B: [10..11]=echo req10 [12..22]=echo account [19..22]=echo req19(覆盖)
///             [24..31]=echo AccountIndex区 [32..42]=echo name [43]=result [44]=槽位 [45]=type回显
///             [46..61]=FF×16 [62..69]=-1(原版恒) [70..71]=1 [72..75]=CreateCount
///             [76..79] 原版两支都不写（v56@rsp+A8 占满 [72..75]、v57 从 rsp+B0 起）⇒ 栈垫，A/B 已按此收窗
/// </summary>
internal sealed class CCharacterCreateHandler : IDataHandler
{
    public byte Head => 0x02;
    public byte? SubHead => null;
    public string Name => "CCharacterCreate(0x02)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CCharacterCreateHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 44) { _log.Warn($"[{Name}] too short"); return; }
        GbkInit.Ensure();
        var gbk = Encoding.GetEncoding("GBK");

        string account = CharacterCore.ReadStr(req, 12, 11);
        string name = CharacterCore.ReadStr(req, 32, 11);
        byte type = req[43];

        byte result = 0;
        byte slot = 0;
        long accountIndex = -1;
        int createCount = 0;

        // 原版 sub_140020280 的门是**定宽 11 字节裸槽**逐字节查位图（do/while n11<11，不在 NUL 收口），
        // 而 BadSyntax 子串表与 ASCII 白名单两支走 strlen/strstr ⇒ 只看 NUL 截断后的名字。两者不能混用。
        bool nameBlocked = CharacterCore.HasForbiddenNameSlotByte(req.AsSpan(32, 11))
                           || CRenameHandler.IsBlockedByList(name)
                           || (!_options.EnableSymbolsOnName && !CharacterCore.IsAsciiAlnumName(name));
        if (nameBlocked)
        {
            _log.Warn($"[{Name}] CheckTextSyntax Error [Account:{account}][Name:{name}]");
        }
        else
        {
            try
            {
                using var conn = _db.Create();
                // SELECT * FROM AccountCharacter WHERE Id → 空槽 + AccountIndex
                bool rowFound = false;
                string[] gameIds = new string[10];
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT * FROM AccountCharacter WHERE Id=?";
                    cmd.Parameters.Add(new OdbcParameter("@id", OdbcType.VarChar) { Value = account });
                    using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        rowFound = true;
                        for (int i = 0; i < 10; i++)
                            gameIds[i] = CharacterCore.ColStr(reader, $"GameID{i + 1}");
                        accountIndex = CharacterCore.ColI64(reader, "AccountIndex", -1);
                    }
                }
                if (!rowFound)
                {
                    _log.Warn($"[{Name}] account dont exist in AccountCharacter.dbo [Account:{account}][Name:{name}]");
                }
                else
                {
                    int empty = -1;
                    for (int i = 0; i < 10; i++)
                        if (string.IsNullOrEmpty(gameIds[i])) { empty = i; break; }   // 与 SP Len=0 判定对齐
                    if (empty < 0)
                    {
                        result = 2;
                        _log.Warn($"[{Name}] GetCharacterSlot character slot invalid [Account:{account}][Name:{name}]");
                    }
                    else
                    {
                        slot = (byte)empty;
                        // EXEC WZ_CreateCharacter — 结果列是 CASE..binary(1)(0x01 成功/0x00 重名/0x03 槽满/0x02 其它)
                        using (var cmd = (OdbcCommand)conn.CreateCommand())
                        {
                            cmd.CommandText = "{ CALL WZ_CreateCharacter(?,?,?) }";
                            cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
                            cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.TinyInt) { Value = type });
                            using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                            {
                                object v = reader.GetValue(0);
                                if (v is byte[] ba && ba.Length > 0) result = ba[0];
                                else if (v is not null && v is not DBNull) result = Convert.ToByte(v);
                            }
                        }
                        if (result == 1)
                        {
                            // 审计 12 §一 A1 / §六 6.3 的"取空仍写 -1"遗留项，已按 S21 DS 二进制逐支定案，
                            // 判决集中在 DecideSlotWrite()（含反编译锚点），本处只照抄判决。
                            long? lookedUpIndex = null;
                            using (var cmd = (OdbcCommand)conn.CreateCommand())
                            {
                                cmd.CommandText = "SELECT CharacterIndex FROM Character WHERE AccountID=? AND Name=?";
                                cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
                                var r = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                                if (r is not null && r is not DBNull)
                                {
                                    try { lookedUpIndex = Convert.ToInt64(r); }
                                    catch (Exception e)
                                    {
                                        _log.Warn($"[{Name}] CharacterIndex convert failed: {e.Message}");
                                        lookedUpIndex = null;
                                    }
                                }
                            }

                            var write = DecideSlotWrite(result, lookedUpIndex);
                            if (write.LinkMissing)
                            {
                                // 纯可观测性：不改写库、不改 result、不省计数 ⇒ 与原版逐支仍同构。
                                // 这条支在真机上近乎不可达（SP 的 Character INSERT 与结果码同事务提交，
                                // 见 MuOnline Create Script.sql:4004-4014），命中即说明连接/元数据层已病态。
                                _log.Warn($"[{Name}] character index link missing, write -1 per native parity " +
                                    $"[Account:{account}][Name:{name}][Slot:{empty}]");
                            }
                            if (write.WriteSlot)
                            {
                                using (var cmd = (OdbcCommand)conn.CreateCommand())
                                {
                                    cmd.CommandText = $"UPDATE AccountCharacter SET GameID{empty + 1}=?,CharacterIndex_{empty + 1}=? WHERE Id=?";
                                    cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
                                    cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.BigInt) { Value = write.CharacterIndex });
                                    cmd.Parameters.Add(new OdbcParameter("@id", OdbcType.VarChar) { Value = account });
                                    await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                                }
                            }
                            if (write.BumpCreateLimit)
                            {
                            // CreacteCharacterLimit upsert
                            using (var cmd = (OdbcCommand)conn.CreateCommand())
                            {
                                cmd.CommandText = "SELECT CreateCount FROM CreacteCharacterLimit WHERE AccountIndex=?";
                                cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.BigInt) { Value = accountIndex });
                                var r = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                                if (r is null || r is DBNull)
                                {
                                    createCount = 1;
                                    using var cmd2 = (OdbcCommand)conn.CreateCommand();
                                    cmd2.CommandText = "INSERT INTO CreacteCharacterLimit (Account,CreateCount,Date,AccountIndex) VALUES (?,1,GETDATE(),?)";
                                    cmd2.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                                    cmd2.Parameters.Add(new OdbcParameter("@i", OdbcType.BigInt) { Value = accountIndex });
                                    await cmd2.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                                }
                                else
                                {
                                    createCount = Convert.ToInt32(r) + 1;
                                    using var cmd2 = (OdbcCommand)conn.CreateCommand();
                                    cmd2.CommandText = "UPDATE CreacteCharacterLimit SET CreateCount=? WHERE AccountIndex=?";
                                    cmd2.Parameters.Add(new OdbcParameter("@c", OdbcType.Int) { Value = createCount });
                                    cmd2.Parameters.Add(new OdbcParameter("@i", OdbcType.BigInt) { Value = accountIndex });
                                    await cmd2.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                                }
                            }
                            }
                        }
                        _log.Info($"[{Name}] Account={account} Name={name} type={type} result={result} slot={slot}");
                    }
                }
            }
            catch (Exception ex)
            {
                _log.Warn($"[{Name}] db error: {ex.Message}");
            }
        }

        byte[] resp = new byte[80];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), 80);
        resp[5] = 0xF9; resp[6] = 0; resp[8] = 0x02;
        Array.Copy(req, 10, resp, 10, 2);   // [10..11]
        Array.Copy(req, 12, resp, 12, 8);   // account qword
        Array.Copy(req, 19, resp, 19, 4);   // dword 覆盖
        Array.Copy(req, 24, resp, 24, 8);   // AccountIndex 区
        Array.Copy(req, 32, resp, 32, 11);  // name
        resp[43] = result;  // A/B 实测: [43]=result [44]=slot [45]=type回显(与初版推断差一位)
        resp[44] = slot;
        resp[45] = type;
        // [46..61] = FF×16(xmmword_1400A1D30 取证; 非零)
        for (int i = 0; i < 16; i++) resp[46 + i] = 0xFF;
        // [62..69] 原版恒 -1(其 AccountIndex 列读取失败路径),A/B 实测对齐
        BinaryPrimitives.WriteInt64LittleEndian(resp.AsSpan(62, 8), -1);
        BinaryPrimitives.WriteUInt16LittleEndian(resp.AsSpan(70, 2), 1);
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(72, 4), createCount);
        await connection.SendFrameAsDevsAsync(resp, 0x02, 0x00, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] resp result={result} slot={slot} createCount={createCount}");
    }

    /// <summary>
    /// 0x02 建角色"SP 已成功但槽位外键取空"这一支的判决（审计 12 §一 A1、§六 6.3 的待取证项，此处结案）。
    /// </summary>
    /// <param name="spResult"><c>WZ_CreateCharacter</c> 结果列（0x01=成功）。</param>
    /// <param name="lookedUpIndex">回查 <c>SELECT CharacterIndex FROM Character</c> 得到的值；
    /// 无行 / DBNull / 转换失败一律传 <see langword="null"/>。</param>
    internal readonly record struct SlotWriteDecision(
        bool WriteSlot, long CharacterIndex, bool BumpCreateLimit, bool LinkMissing);

    /// <summary>
    /// <b>判决：取空仍写 -1、仍占槽、仍计数 —— 这是与原版逐支同构的照抄，不是我方漏门。</b>
    ///
    /// <para>逐支真值（<c>reverse-artifacts/analysis_outputs/ds_all_functions.c</c> 22560-22610，
    /// <c>FUN_140020280</c> 建角色体）：<c>lVar18 = -1</c> 先置，随后
    /// <c>SELECT CharacterIndex FROM Character WHERE AccountID='%s' AND Name='%s'</c> 的<b>三条</b>取空路径
    /// ①<c>ExecQuery==0</c>、②<c>SQLFetch==100</c>（无行）、③列名在结果元数据里找不到（<c>LAB_1400207cc: lVar18=-1</c>）
    /// 全部 <c>goto LAB_1400207d4</c> 汇流，而 <c>LAB_1400207d4</c> 处唯一的门是
    /// <c>if (cVar3 == '\x01')</c>（cVar3 = SP 结果列，<b>不是</b> lVar18）⇒ 门后无条件
    /// <c>UPDATE AccountCharacter SET GameID%d='%s',CharacterIndex_%d=%I64d WHERE Id='%s'</c> 带上 lVar18，
    /// 紧接着同一个 <c>if</c> 块里做 <c>CreacteCharacterLimit</c> upsert。
    /// 即<b>原版对 lVar18 取值没有任何分支</b>：取空就是 -1 照写、计数照加、结果码照回 1。</para>
    ///
    /// <para>旁证一：<c>CharacterIndex_%d = -1</c> 在原版里本来就是"槽位空"的规范哨兵值，不是脏外键 ——
    /// 删角/清槽支就是 <c>UPDATE AccountCharacter SET GameID%d=NULL,CharacterIndex_%d=-1 WHERE Id='%s'</c>
    /// （同文件 <c>:18823</c>、<c>:22873</c>）；本文件 <c>[62..69]</c> 也早已按"原版恒 -1"对齐。
    /// 旁证二：SP 自身 <c>SET XACT_ABORT ON</c> + <c>BEGIN TRAN</c>，<c>INSERT INTO dbo.Character</c> 与
    /// 返回 0x01 同事务提交（<c>reference/.../MuOnline Create Script.sql:4004-4014</c>、结果码 CASE 表 <c>:4030-4038</c>）
    /// ⇒ "SP 成功却查无行"只在连接/元数据层病态时出现，原作者没有为它设分支的动机。</para>
    ///
    /// <para><b>所以 A1 的"fail-open"定性被真值否证</b>：改成"取空即拒 + 回滚槽位"会破坏与二进制的逐支一致性，
    /// 属未授权的行为变更，故不实施；本判决只做透明化（<see cref="SlotWriteDecision.LinkMissing"/> 供调用方打 WARN），
    /// 写库/计数/回帧三件事一律维持原样。若日后要改成防御式收口，必须先以真机 A/B 抓一帧
    /// "SP=1 且回查无行"的样本，并把本注释连同审计 12 §六 6.3 一并改判。</para>
    /// </summary>
    internal static SlotWriteDecision DecideSlotWrite(byte spResult, long? lookedUpIndex)
    {
        if (spResult != 1)
            return new SlotWriteDecision(false, -1, false, false);
        return new SlotWriteDecision(true, lookedUpIndex ?? -1, true, lookedUpIndex is null);
    }
}
