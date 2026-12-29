using System.Buffers.Binary;
using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using System.Text;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CRename（实装 2026-09-14，A 档手工项）。IDA 还原自主分发器 case 0xB（无 sub 分流）:
///   请求: [12..22]=旧名(11B) [32..42]=账号(11B) [43..53]=新名(11B)（三段 '%s' 依次入参）
///   校验（仅对新名 @43，11 字节）:
///     ① 禁字符位图 v28=0x8500000000：byte≤0x27 且 ∈{32,34,39}（空格/双引号/单引号）→ 拒绝
///     ② BadSyntax.txt 屏蔽子串表（原版 CMemScript 读至 "end"，本部署文件为空表 → 恒通过；
///        运行时构造的 std::string 数组静态不可恢复，此处按文件解析实现，条目即屏蔽词）
///   SQL: EXEC WZ_RenameCharacter '%s','%s','%s' → 有行时 result=atoi(**第一列**)，否则 result=1
///     ★ 三个 %s 的实参是 (req+12 旧名, req+32 账号, req+43 新名)，而 SP 声明是
///       <c>(@Account, @OldName, @NewName)</c> ⇒ 位置化绑定后 @Account 收到**旧名**、@OldName 收到**账号**，
///       SP 里 <c>UPDATE Character … WHERE Name=@OldName AND AccountID=@Account</c> 永不命中
///       ⇒ <b>原版这条腿压根改不动名字</b>（2026-11-01 A/B 实测：两侧库里名字都没动）。
///       我方保持同形（对拍两侧终态一致），不擅自「修好」它 —— 那是产品决策，登记见 DS 总账 §四。
///     ★ SP 的返回是 <c>SELECT @Result</c>（列**无名字**）⇒ 只能按列 0 读，见 <see cref="ResultFromRow"/>。
///   回包恒发 56B: [6..9]=0x000B0000（[6]=sub=0 [8]=head=0x0B）
///     [10..22]=req 回显 [23] 残留→0 [24..53]=req 回显 [54]=result(v469=rsp+126h-rsp+F0h=0x36)
///     [55] 残留→0
/// </summary>
internal sealed class CRenameHandler : IDataHandler
{
    public byte Head => 0x0B;
    public byte? SubHead => null;
    public string Name => "CRename(0x0B)";

    private static readonly Lazy<List<string>> Blocklist = new(LoadBlocklist);

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CRenameHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    /// <summary>BadSyntax 子串表命中（原版 strstr 区分大小写）。建角/改名/0x0A 共用。</summary>
    internal static bool IsBlockedByList(string name) =>
        Blocklist.Value.Any(b => b.Length > 0 && name.Contains(b, StringComparison.Ordinal));

    /// <summary>
    /// 把 <c>WZ_RenameCharacter</c> 结果集的一行读成结果码：<b>按列 0</b> 取（NULL ⇒ 0，非数字串按 atoi ⇒ 0）。
    /// <para>★ 2026-11-01 A/B（<c>0b-taken</c>）判出的真缺陷：该 SP 的返回是 <c>SELECT @Result</c> ⇒
    /// <b>列没有名字</b>，而旧实现按列名 <c>QueryResult</c> 找、找不到就 <c>result = 0</c> ⇒
    /// 「新名已被占（@Result=1）」也照样回成功（原版 <c>[54]=1</c>、我方 <c>0</c>）。
    /// 原版读的是绑定缓冲上的**第一列**（<c>atoi(&amp;byte_1401B73D2[v32])</c>），按列 0 取才是同形。</para>
    /// </summary>
    internal static int ResultFromRow(IDataRecord reader) =>
        reader.IsDBNull(0)
            ? 0
            : BattleCoreCharacterCopy.Atoi(Convert.ToString(reader.GetValue(0)) ?? string.Empty);

    /// <summary>复刻原版 sub_14000CDA0：逐行读 BadSyntax.txt 至 "end"，// 注释跳过。</summary>
    private static List<string> LoadBlocklist()
    {
        var list = new List<string>();
        try
        {
            var candidates = new[] { "BadSyntax.txt", "../dump/BadSyntax.txt" };
            foreach (var path in candidates)
            {
                if (!File.Exists(path)) continue;
                foreach (var raw in File.ReadAllLines(path, Encoding.GetEncoding("GBK")))
                {
                    var line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("//")) continue;
                    if (line.Equals("end", StringComparison.OrdinalIgnoreCase)) break;
                    list.Add(line);
                }
                break;
            }
        }
        catch { /* 读不到 → 空表（等价本部署状态） */ }
        return list;
    }

    /// <summary>
    /// 原版分发器 <c>case 0xB:802-809</c> 的内联校验：对**定宽 11 字节裸槽**逐字节查位图
    /// 0x8500000000（byte≤0x27 且 ∈{32,34,39} ⇒ 空格/双引号/单引号）。
    /// ⚠ 原版是 <c>do { … } while (n11 &lt; 11)</c>，**不在 NUL 处收口** ⇒ NUL 之后的槽内尾字节
    ///   照样能否（与 <c>sub_1400210D0</c> 选角门同形）。旧实现在这里写了 <c>if (c == 0) break;</c>，
    ///   比原版少拒一类请求；2026-11-02 按代码裁定改回全宽扫描。
    ///   紧随其后的 BadSyntax 子串表用的是 <c>strstr</c>（C 串语义），宽度不同、不可一并改成裸槽。
    /// </summary>
    private static bool HasForbiddenChar(byte[] name, int off, int len)
        => CharacterCore.HasForbiddenNameSlotByte(name.AsSpan(off, len));

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 54) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }
        GbkInit.Ensure();

        string oldName = CharacterCore.ReadStr(req, 12, 11);
        string account = CharacterCore.ReadStr(req, 32, 11);
        string newName = CharacterCore.ReadStr(req, 43, 11);

        int result = 1;
        bool blocked = HasForbiddenChar(req, 43, 11)
                       || IsBlockedByList(newName)
                       || (!_options.EnableSymbolsOnName && !CharacterCore.IsAsciiAlnumName(newName));
        if (!blocked)
        {
            try
            {
                using var conn = (DbConnection)_db.Create();
                using var cmd = (DbCommand)conn.CreateCommand();
                cmd.CommandText = "EXEC WZ_RenameCharacter ?, ?, ?";
                cmd.Parameters.Add(new OdbcParameter("@o", OdbcType.VarChar) { Value = oldName });
                cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = newName });
                using var r = (DbDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                result = await r.ReadAsync(cancellationToken).ConfigureAwait(false)
                    ? ResultFromRow(r)
                    : 1;    // 无行 → 原版 LABEL_55 result=1
            }
            catch (Exception ex)
            {
                _log.Warn($"[{Name}] db error: {ex.Message}");
                result = 1;         // exec 失败 → result=1
            }
        }
        else _log.Info($"[{Name}] name blocked: '{newName}'");

        var resp = new byte[56];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), 56);
        resp[5] = 0xF9;
        resp[8] = 0x0B;
        Buffer.BlockCopy(req, 10, resp, 10, 13);    // [10..22]
        Buffer.BlockCopy(req, 24, resp, 24, 30);    // [24..53]
        resp[54] = (byte)result;
        await connection.SendFrameAsDevsAsync(resp, 0x0B, 0x00, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] '{oldName}' -> '{newName}' result={result} blocked={blocked}");
    }
}
