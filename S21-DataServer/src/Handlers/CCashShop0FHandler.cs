using System.Buffers.Binary;
using System.Data.Common;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// 0x18/30 —— 商城三币**加币**（一手伪码 `sub_140016860`，**零回帧**）。
///
/// 类名是历史名：该类一度还实现过 <c>0x0F/03·04·13</c> 三支，而派发表上从来没有它们的位
/// （<c>DataServerHost</c> 只注册 <c>(0x18,0x30)</c>）—— 2026-11-01 按「不能两套并存还各记一本账」
/// 删除。删掉的三支里 <c>0x0F/04</c> 由 <see cref="CCashShopPointHandler"/> 承担、
/// <c>0x0F/03</c> 由 <see cref="CRenameCharacterPointsHandler"/> 承担；<c>0x0F/13</c> 由
/// <see cref="CCashShopMultiPointHandler"/> 承担。旧 <c>0x0F/03</c> 支把这一支当成「查两币」实现
/// （回帧里写 WCoinP/WCoinC），而一手伪码 <c>sub_14001CA50</c> 是「查两币 → 判够不够 →
/// <c>EXEC WZ_RenameCharacter</c> → 按结果扣币」，状态落在回帧 <c>[54]</c> —— 死支的语义是错的，
/// 留着只会把后续轮次往错方向带。
///
/// 本支原版形状（逐步，2026-11-01 由 <c>ida_export_2026-09-05/ds_pseudo</c> 的 <c>0x140016860</c> 复核）：
///   账号起点 = <c>req[23] != 0 ? 23 : 12</c>（原版 <c>n12</c>），取 8B + 4B 重叠拷贝 ⇒ 11B 名 + NUL；
///   <c>SELECT WCoinC,WCoinP,GoblinPoint FROM CashShopData WHERE AccountID='%s'</c>；
///   SQL 失败或无行 ⇒ <c>INSERT INTO CashShopData (AccountID,WCoinC,WCoinP,GoblinPoint)</c>
///     用 <c>req[36]/req[40]/req[44]</c>，**不 UPDATE**；
///   有行 ⇒ 三币各加对应增量后**只在超过 0x7FFFFFFF 时**钉到 0x7FFFFFFF（无下钳），
///     <c>UPDATE … SET WCoinC=…,WCoinP=…,GoblinPoint=… WHERE AccountID=…</c>；
///   两条支都不碰发送汇点 ⇒ 零回帧。
/// </summary>
internal sealed class CCashShop0FHandler : IDataHandler
{
    public byte Head => 0x18;
    public byte? SubHead => 0x30;
    public string Name => "CCashShopAdd30(0x18/30)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CCashShop0FHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        if (packet.Length < 23) { _log.Warn($"[{Name}] too short"); return; }
        byte[] b = packet.ToArray();
        GbkInit.Ensure();

        int acctOffset = b[23] != 0 ? 23 : 12;
        string acct = System.Text.Encoding.GetEncoding("GBK")
            .GetString(b, acctOffset, Math.Min(11, b.Length - acctOffset)).TrimEnd('\0');
        int addWc = BitConverter.ToInt32(b, 36);
        int addWp = BitConverter.ToInt32(b, 40);
        int addGp = BitConverter.ToInt32(b, 44);
        try
        {
            using var conn = _db.Create();
            bool hasRow;
            int wc = 0, wp = 0, gp = 0;
            using (var sel = (OdbcCommand)conn.CreateCommand())
            {
                sel.CommandText = "SELECT WCoinC,WCoinP,GoblinPoint FROM CashShopData WHERE AccountID=?";
                AddP(sel, acct, OdbcType.VarChar);
                using var r = await sel.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                hasRow = await r.ReadAsync(cancellationToken).ConfigureAwait(false);
                if (hasRow)
                {
                    wc = r.IsDBNull(0) ? 0 : Convert.ToInt32(r[0]);
                    wp = r.IsDBNull(1) ? 0 : Convert.ToInt32(r[1]);
                    gp = r.IsDBNull(2) ? 0 : Convert.ToInt32(r[2]);
                }
            }
            if (!hasRow)
            {
                using var ins = (OdbcCommand)conn.CreateCommand();
                ins.CommandText = "INSERT INTO CashShopData (AccountID,WCoinC,WCoinP,GoblinPoint) VALUES (?,?,?,?)";
                AddP(ins, acct, OdbcType.VarChar);
                AddP(ins, addWc, OdbcType.Int);
                AddP(ins, addWp, OdbcType.Int);
                AddP(ins, addGp, OdbcType.Int);
                await ins.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                _log.Info($"[{Name}] add30 Account={acct} inserted (+{addWc},+{addWp},+{addGp}) no reply");
            }
            else
            {
                // 原版逐式：三币各加法后封顶 0x7FFFFFFF（UPDATE 参数序 WCoinC/WCoinP/GoblinPoint）。
                long newWc = Math.Min((long)wc + addWc, 0x7FFFFFFF);
                long newWp = Math.Min((long)wp + addWp, 0x7FFFFFFF);
                long newGp = Math.Min((long)gp + addGp, 0x7FFFFFFF);
                using var upd = (OdbcCommand)conn.CreateCommand();
                upd.CommandText = "UPDATE CashShopData SET WCoinC=?,WCoinP=?,GoblinPoint=? WHERE AccountID=?";
                AddP(upd, (int)newWc, OdbcType.Int);
                AddP(upd, (int)newWp, OdbcType.Int);
                AddP(upd, (int)newGp, OdbcType.Int);
                AddP(upd, acct, OdbcType.VarChar);
                await upd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                _log.Info($"[{Name}] add30 Account={acct} ({wc},{wp},{gp})+(+{addWc},+{addWp},+{addGp}) no reply");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] add30 db error: {ex.Message}");
        }
    }

    private static void AddP(DbCommand cmd, object v, OdbcType t) =>
        cmd.Parameters.Add(new OdbcParameter("@" + Guid.NewGuid().ToString("N").Substring(0, 8), t) { Value = v });
}
