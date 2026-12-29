using System.Buffers.Binary;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CBattleCore (0xE7/0x00·0x01) — 2026-10-24 按 FUN_14000d0d0 / FUN_14000d3a0 函数体整支重写
/// （修复 F1 P2-4 / P1-7：旧实现 Result 写 dword@[10..13]、无回显、0x01 只传 2 参）。
///
/// 0xE7/0x00 回帧 24B（0x00E70000，local_57=0x18）：
///   [12..15]=req[12..15] 回显 · [16]=Result(byte) · [17]=RegisterState · [18]=RegisterMonth ·
///   [19]=RegisterDay · [20]=req[48] 回显；[10..11]/[21..23] 原版栈残留 → 主侧 0。
///   Result：EXEC 失败/无 "Result" 列 → -1(0xFF)；SP（建库脚本 BattleCoreGetUserInfo）恒返回单行，
///   Result=1 带 RegisterState/Month/Day 三列、Result=0 不带 —— Result!=0 才抓三列（缺列→0xFF），
///   Result==0 时 [17..19] 保持初始 0（原版 local_47=0/local_45=0）。
///   EXEC 4 参（函数体 printf 序）：account=str@16、name=str@27、ServerCode=i32@40、IsUBFServer=i32@44。
///
/// 0xE7/0x01 回帧 20B（0x00E70001，local_57=0x14）：
///   [12..15]=req[44..47] 回显 · [16]=Result(byte) · [18..19]=LeftSecond(u16，仅 Result==3 时抓列，
///   缺列→0xFFFF；其余情形恒 0) · [17] 残留 → 0。
///   EXEC **7 参**（函数体 printf 序，SP BattleCoreJoinUser 形参序一致）：
///   AccountID=str@10、Name=str@21、UBFName=str@32、ServerCode=u16@48、
///   RegisterState=u8@50、RegisterMonth=u8@51、RegisterDay=u8@52。
///   SP Result 值域：0=新注册 / 1=已入队 / 2=已激活 / 3=冷却中(+LeftSecond) / 4=满 2 席。
/// </summary>
internal sealed class CBattleCoreHandler : IDataHandler
{
    private readonly byte _sub;
    public byte Head => 0xE7;
    public byte? SubHead => _sub;
    public string Name => "CBattleCore(0xE7/" + _sub.ToString("X2") + ")";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CBattleCoreHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _sub = sub; _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] b = packet.ToArray();

        // 帧体先按原版常量定形（回帧 sub/head dword 0x00E700XX），payload 全部绝对偏移写 [10..]；
        // [0..9] 由 SendFrameAsDevsAsync 统一重写。
        byte frameLen = _sub == 0x00 ? (byte)24 : (byte)20;
        var resp = new byte[frameLen];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), frameLen);
        resp[5] = 0xF9; resp[6] = _sub; resp[8] = 0xE7;

        try
        {
            if (_sub == 0x00)
            {
                if (b.Length < 49) { _log.Warn($"[{Name}] too short: {b.Length}"); return; }
                // [12..15]=req[12..15] 回显、[20]=req[48] 回显（原版 local_4c/local_44 无条件搬运）
                Buffer.BlockCopy(b, 12, resp, 12, 4);
                resp[20] = b[48];

                string account = CharacterCore.ReadStr(b, 16, 11);
                string name = CharacterCore.ReadStr(b, 27, 11);
                int serverCode = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(40, 4));
                int isUbfServer = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(44, 4));
                int result = -1;          // 原版 EXEC 失败/无列 → local_48=-1
                byte regState = 0, regMonth = 0, regDay = 0;   // Result==0 时 [17..19] 初始 0
                try
                {
                    using var conn = _db.Create();
                    using var cmd = (OdbcCommand)conn.CreateCommand();
                    // 原版：EXEC BattleCoreGetUserInfo '%s', '%s', %d, %d —— 4 参序=SP 形参序
                    cmd.CommandText = "EXEC BattleCoreGetUserInfo ?, ?, ?, ?";
                    AddP(cmd, account, OdbcType.VarChar);
                    AddP(cmd, name, OdbcType.VarChar);
                    AddP(cmd, serverCode, OdbcType.Int);
                    AddP(cmd, isUbfServer, OdbcType.Int);
                    using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        result = ReadIntCol(reader, "Result", -1);
                        if (result != 0)
                        {
                            // 仅 Result!=0 才抓 RegisterState/Month/Day（缺列→0xFF）
                            regState = (byte)ReadIntCol(reader, "RegisterState", 0xFF);
                            regMonth = (byte)ReadIntCol(reader, "RegisterMonth", 0xFF);
                            regDay = (byte)ReadIntCol(reader, "RegisterDay", 0xFF);
                        }
                    }
                    else
                    {
                        // SP 恒返回单行；无行仅在异常态出现。原版此路列值缓冲为零页/残留 → atoi=0，
                        // 主侧定 Result=0、[17..19]=0（合规漂移申报）。
                        result = 0;
                    }
                }
                catch (Exception ex)
                {
                    _log.Warn($"[{Name}] db error: {ex.Message}");
                }

                resp[16] = (byte)result;
                resp[17] = regState;
                resp[18] = regMonth;
                resp[19] = regDay;
                _log.Info($"[{Name}] getUserInfo {account}/{name} ServerCode={serverCode} IsUBF={isUbfServer} Result={result} Reg={regState}/{regMonth}/{regDay}");
            }
            else if (_sub == 0x01)
            {
                if (b.Length < 53) { _log.Warn($"[{Name}] too short: {b.Length}"); return; }
                // [12..15]=req[44..47] 回显（原版 local_4c=*(u32*)(req+0x2c)）
                Buffer.BlockCopy(b, 44, resp, 12, 4);

                string account = CharacterCore.ReadStr(b, 10, 11);
                string name = CharacterCore.ReadStr(b, 21, 11);
                string ubfName = CharacterCore.ReadStr(b, 32, 11);
                int serverCode = BitConverter.ToUInt16(b, 48);
                int regState = b[50];
                int regMonth = b[51];
                int regDay = b[52];
                int result = -1;          // EXEC 失败/无 "Result" 列 → -1
                ushort leftSecond = 0;    // 非 Result==3 恒 0（原版 local_46=0 初始）
                try
                {
                    using var conn = _db.Create();
                    using var cmd = (OdbcCommand)conn.CreateCommand();
                    // 原版：EXEC BattleCoreJoinUser '%s', '%s', '%s', %d, %d, %d, %d —— 7 参逐位钉定
                    cmd.CommandText = "EXEC BattleCoreJoinUser ?, ?, ?, ?, ?, ?, ?";
                    AddP(cmd, account, OdbcType.VarChar);
                    AddP(cmd, name, OdbcType.VarChar);
                    AddP(cmd, ubfName, OdbcType.VarChar);
                    AddP(cmd, serverCode, OdbcType.Int);
                    AddP(cmd, regState, OdbcType.Int);
                    AddP(cmd, regMonth, OdbcType.Int);
                    AddP(cmd, regDay, OdbcType.Int);
                    using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        result = ReadIntCol(reader, "Result", -1);
                        if (result == 3)
                        {
                            // 仅 Result==3 抓 LeftSecond（缺列→0xFFFF）
                            leftSecond = (ushort)ReadIntCol(reader, "LeftSecond", 0xFFFF);
                        }
                    }
                    else
                    {
                        result = 0;       // 同 0x00：无行=合规漂移定 0
                    }
                }
                catch (Exception ex)
                {
                    _log.Warn($"[{Name}] db error: {ex.Message}");
                }

                resp[16] = (byte)result;
                BinaryPrimitives.WriteUInt16LittleEndian(resp.AsSpan(18, 2), leftSecond);
                _log.Info($"[{Name}] join {account}/{name}/{ubfName} ServerCode={serverCode} Reg={regState}/{regMonth}/{regDay} Result={result} Left={leftSecond}");
            }

            await connection.SendFrameAsDevsAsync(resp, 0xE7, _sub, cancellationToken).ConfigureAwait(false);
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
