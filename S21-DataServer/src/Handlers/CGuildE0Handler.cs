using System.Buffers.Binary;
using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// <b>0xE0 公会族</b>（原版 <c>sub_140042ED0</c>，0x140042ED0–0x140043D8A）。
///
/// <para><b>为什么这个 head 需要单独一个类</b>：原版分发器 <c>sub_1400296E0</c> 里
/// <c>case 0xE0</c> 是**无条件单调用**，不按 <c>pkt[6]</c> 分流：</para>
/// <code>
/// case 0xE0:
///   sub_140042ED0(*(unsigned int *)(a1 + 536), v3);
///   return 1;
/// </code>
/// <para>真正的分流在函数内部、**按 <c>pkt[7]</c>**：<c>v5 = pkt[7] - 2; switch (v5)</c>，
/// 共 18 个分支组。2026-09-13 之前本 head 由 <c>CLoginNotifyHandler(0xE0, null, …)</c>
/// 以 head 级通配占位，而它**只实现了 <c>pkt[7]==2</c> 的广播那一半**，
/// 于是整个公会 DB 半边（19 条 SQL 分布在 Guild / GuildMember / GuildWarLog）被静默吞掉 ——
/// 与 <c>0xE8/03</c> 被同一个类吞掉是同一模式。</para>
///
/// <para><b>回包帧头规律</b>（从常量反推，已被实测帧验证）：</para>
/// <code>
/// [0]=0x38  [1..4]=整帧长(LE)  [5]=0xF9  [6]=0x00  [7]=opcode  [8]=0xE0  [9]=0x00  [10..]=载荷
/// </code>
/// <para>对照：<c>case 0</c> 写入常量 <c>0x00E00200</c> → <c>[7]=0x02</c>，
/// 与 <c>_cut_proxy.log</c> 实测帧 <c>38 1f000000 f9 00 02 e0 00 …</c> 逐字节一致；
/// <c>case 48</c> 写入 <c>0x00E03200</c> → <c>[7]=0x32=50</c>，与它的 case 值吻合。
/// 故 <c>[7]</c> 即 opcode，发帧走 <see cref="ServerConnection.SendFrameAsDevsAsync"/> 的 <c>tag7</c> 参数。</para>
///
/// <para><b>实现状态（2026-10-25 跨 GS 公会广播补齐后）——逐 op 如实标注，不静默：</b></para>
/// <list type="table">
///   <item><term>pkt[7]=2</term><description>✅ 31B 广播（沿用原 <c>CLoginNotifyHandler</c> 逻辑，行为不变）</description></item>
///   <item><term>48</term><description>✅ **建公会**：<c>WZ_GuildCreate</c> + 3 条后续 SQL + 72B 回帧，result 0/1/2/3/4。
///     ✅ 成功支的 **20 槽广播已接**（★2026-10-25）：其它槽收 <c>BuildCreateFrame(origin:false)</c>、
///     请求方槽收 <c>origin:true</c>，走 <c>BroadcastDevsFrameTaggedAsync(…, tag7:0x30)</c>。
///     ★2026-10-25（P0-1）：成功支**只走广播**（请求方帧由广播循环送达，不再额外直回）——
///     旧实现「直回+广播」让请求方收 2 帧；发送路径收敛到 <see cref="ExecuteCreateGuildSendsAsync"/>，
///     台架按发送次数断言（SelfTestBatchR.VerifyCreateGuildSendCount）。</description></item>
///   <item><term>49</term><description>✅ **删公会**：内存表 → <c>WZ_CS_CheckSiegeGuildList</c>（命中→2）→ 清联盟/敌对 → 删两表 → 34B 回帧。
///     ✅ result=1 时20槽广播，请求槽 <c>[11]=1</c>、其余槽 <c>[11]=0</c>；拒绝/不存在只回请求方。</description></item>
///   <item><term>50</term><description>✅ **加成员**：两道门（不存在→0 / 已存在→3）+ 字面 <c>G_Status=0</c> 的 INSERT → 36B 回帧（result 0/1/3/4）。
///     ✅ result=1 时20槽广播（请求槽 <c>[11]=1</c>），其余结果只回请求方。</description></item>
///   <item><term>51</term><description>✅ **删成员**（P1-1 补帧）：<c>[10]=1</c>（删成功）/ <c>3</c>（内存表查不到该成员），34B tag7=0x33。
///     ⚠ 原版 <c>[10]=1</c> 支忽略 DELETE 的返回值（<c>:488</c> 无分支），本实现照抄但把 DB 异常记 WARN；
///     ✅ result=1 时20槽广播，请求槽 <c>[11]=1</c>、其余槽 <c>[11]=0</c>；result=3 只回请求方。</description></item>
///   <item><term>53</term><description>✅ 成员查公会后按原顺序广播0x36全量快照、union/rival 0xE7快照、0x35回帧。
///     原始调用见 <c>ds_all_functions.c:41398-41400</c>，unionleader/rival 参数分别来自 G_Union/G_Rival；
///     0x36行+12取离线map serverCode，未赋值padding清零。</description></item>
///   <item><term>55</term><description>✅ **写 G_Score**（P1-1 补帧）：<c>UPDATE Guild SET G_Score</c> 成功后发 24B tag7=0x37 原样回显；
///     公会不在表内 / SQL 失败 ⇒ **原版不发帧**（<c>:551-612</c> 两条 return 支），本实现同向并记 WARN。</description></item>
///   <item><term>56</term><description>✅ **写 G_Notice**（P1-1 补帧）：成功后发 79B tag7=0x38（载荷 = 请求 <c>[10..78]</c> 原样回显）；
///     不在表内 / SQL 失败 ⇒ 原版不发帧，本实现同向并记 WARN。
///     ⚠ 公告绑定长度：<b>新取证</b> —— 列宽 <c>0x3C</c>=60 与帧回显终点 <c>req[78]</c>（19+60−1）正好吻合，
///     说明公告是 <c>req[19..78]</c> 的 60B 定长槽；本实现仍沿用既有取向（零结尾串），下一轮可改定长。</description></item>
///   <item><term>80 / 81</term><description>✅ **88B 纯中继**（P1-1 实装）：<c>case 78/79</c> 无 SQL，把请求 <c>[12..86]</c> 原样搬到帧 <c>[12..86]</c>
///     （tag7=0x50 / 0x51）后遍历 20 槽原样转发。</description></item>
///   <item><term>225 / 226</term><description>✅ **写成员状态 / 公会类型**（P1-1 补帧）：38B tag7=0xE1（<c>[10]=origin [15]=result</c>）、
///     26B tag7=0xE2（同形）。两帧**两支都发**（result 0/1），与原版一致。
///     ⚠ 原版对内存表成员槽/公会记录的同步本实现只能同步公会记录（<see cref="GuildRegistry"/> 无按名取成员的 API）。</description></item>
///   <item><term>229</term><description>✅ **关系写**（<c>FUN_1400491E0</c>）：公会序号对 + <c>pkt[0xe]</c> 类型 → **双方** CS 门（任一命中→0x10）→ 两条
///     <c>UPDATE Guild SET G_Union/G_Rival</c> → 48B 回帧（tag7=0xE5）。</description></item>
///   <item><term>230</term><description>✅ **清关系**（<c>FUN_1400496A0</c>）：<c>pkt[0xe]</c>=1 退盟 / 2 停战 → CS 门 → <c>G_Union=0 / G_Rival=0</c> → 28B 回帧（tag7=0xE6）。</description></item>
///   <item><term>233</term><description>✅ **联盟/敌对信息查询**（P1-1 实装，<c>FUN_140044260</c>）：24B 定长头 + 42B×N，tag7=0xE9，无 SQL、
///     只回请求方。★2026-10-25（P1-1 订正）：<c>[11]=v6</c> 的判据**只有公会按序号命中**
///     （<c>0x140044260:55 if (i_3)</c> ⇒ <c>:149 v6=1</c>）—— 全函数不读 <c>a1+19</c>，成员名不是判据。
///     ⚠ 头部 <c>[14..15]</c>/<c>[22..23]</c> 与每行 <c>[26..32]</c> 在原版是**未初始化栈残留**
///     （伪码里对应局部变量从未赋值），本实现清零（有意漂移，见 <see cref="GuildFrames.BuildUnionInfoFrame"/>）。</description></item>
///   <item><term>234</term><description>✅ 原版 **no-op**：<c>case 232</c> 落在 <c>:405-410</c> 那一大串 <c>return v6</c> 里 ⇒ 无 SQL、无回包。
///     本实现记一条 Info 说明（不再当"未实装"报警）。</description></item>
///   <item><term>235</term><description>✅ **联盟除名**（<c>FUN_140049B20</c>）：仅 <c>pkt[6]==1</c> 才走 → 名字对 → 双 CS 门 → <c>G_Union=0</c> →
///     34B 回帧（tag7=0xEB，<c>[6]=0x01</c>）。</description></item>
///   <item><term>其余 pkt[7]</term><description>✅ 全部是原版的**立即 <c>return v6</c>** 支（<c>case 1..45 / 50 / 52 / 55..77 / 80..222 /
///     225 / 226 / 229 / 230 / 232</c>，以及 pkt[7]≥236 落 <c>default</c>）⇒ 无 SQL、无回包。本实现按
///     <see cref="IsOriginalNoOp"/> 识别并记 Info，**不再**对合法空操作发 WARN。覆盖率由
///     <c>SelfTestBatchR</c> 穷举 0..255 断言（实现集合 ∪ no-op 集合 = 全域）。</description></item>
/// </list>
///
/// <para><b>⚠ 未做真机 A/B</b>：真实流量里只观测到 <c>pkt[7]==2</c> 一条路径
/// （<c>_cut_proxy.log</c> 内 2 帧，方向 GS→DS），其余 op 均 <c>observed=False</c>。
/// 本轮所有帧布局都按 IDA 局部变量 <c>[rbp-XXh]</c> 偏移逐字节重建（见 <see cref="GuildFrames"/>），
/// 未取证字段一律清零并在注释里标 <c>⚠ 未取证</c>，**不臆造**。</para>
///
/// <para><b>20 槽广播的现状</b>：原版几乎所有「写成功」支最后都会 <c>for (j=0; j&lt;20; ++j)</c>
/// 遍历服务器槽位发同一帧，并把 <c>[10]</c>/<c>[11]</c> 的 origin 字节改成 <c>(槽 == 请求方槽)</c>。
/// 本类注册到两个入口：<c>_broadcast</c>（<c>DataServerHost.BroadcastFrameAsync</c>，tag7 硬编码 0x02，
/// 只给 op2 用）与 <c>_taggedBroadcast</c>（<c>BroadcastDevsFrameTaggedAsync</c>，tag7 由调用方指定，
/// <b>公会族用它</b>）。★2026-10-25：op48 建会成功支已改走后者并真正广播；
/// op49/50/51/53/55/56/80/81/225/226 现按原版分支经 tagged 广播回调遍历活动槽；
/// 含请求方的广播路径只发送一次请求方帧，op233 仍是只回请求槽的查询。GS 侧证据
/// <c>ida_pseudo/GameServer_pseudo/shard_016.json::0x14041AED0</c> 显示公会公告发 79B <c>0xE0/0x38</c>，
/// 普通公会聊天和联盟聊天分别发 88B <c>0xE0/0x50</c>/<c>0xE0/0x51</c>；DS 对后二者只做帧中继，
/// 成员范围与公告权限仍由 GS 负责。当前 GS 运行时代码尚未连接这些频道的会员/权限/DS消费者。</para>
/// </summary>
internal sealed class CGuildE0Handler : IDataHandler
{
    public byte Head => 0xE0;
    public byte? SubHead => null;                 // 原版无 pkt[6] 分流，故由 head 级承担
    public string Name => "CGuildE0(0xE0/*)";

    /// <summary>原版 <c>sub_140042ED0</c> 顶层 switch 的**分支语义索引**（键 = <c>pkt[7]</c>，值 = 该支的原版行为），
    /// 照伪码抄录，便于下一轮接手。
    ///
    /// <para>★ 分发器的 switch 变量是 <c>pkt[7] - 2</c>（<c>v5 = *(BYTE*)(a2+7) - 2</c>，<c>:154</c>），
    /// 故<b>伪码里的 case 值 = <c>pkt[7] - 2</c></b>；本表键已统一换算成 <c>pkt[7]</c>，别混用。
    /// 三套编号的换算：<c>pkt[7] == case + 2 == 回包 tag7</c>。</para>
    ///
    /// <para>★ 2026-10-24 P1-1 之后：51 / 53 / 55 / 56 / 80 / 81 / 225 / 226 / 233 / 234 **全部已实装**，
    /// 条目保留只为两件事：① 记录原版语义（下一轮接手用）；② 兼容
    /// <c>SelfTest.BatchL:56-57</c> 对这几个键的存在性断言（本轮纪律不允许改 BatchL，
    /// 故不删键，只在值里写清"已实装，见哪个方法"）。运行期**不会再**用它们发 WARN ——
    /// 已实装的 op 走各自的 case，未实装的 op 现在只剩「原版本来就是 no-op」那一类，
    /// 由 <see cref="IsOriginalNoOp"/> 分流成 Info。</para>
    /// </summary>
    internal static readonly Dictionary<int, string> UnimplementedOpsNote = new()
    {
        // ★ 2026-10-19 订正：op48 原注「case 46 内联：无 SQL、无发包」是**错的**。
        //   分发器 case 0x30 → FUN_140043D90 → FUN_140048C00（= WZ_GuildCreate），
        //   帧常量 0x00E03000、帧长 0x48=72B。已实装，见 CreateGuildAsync。
        // ★ 2026-10-24 订正 + 实装：旧键 229「case 227 内联：读 pkt[14]」与旧键 0「default → sub_1400491E0」
        //   指的是**同一条支**——分发器 case 0xE5（读 pkt[0xe]=14）→ FUN_1400491E0。
        // ★ 2026-10-24 P1-1 复核 default（本条任务的必查项）：<c>sub_140042ED0</c> 的
        //   <c>default:</c> 在伪码第 1029-1031 行，体是 <c>LOBYTE(v6) = v5; return v6;</c> ——
        //   **纯 return，无 SQL、无回包**；而第 1047 行的 <c>sub_1400491E0(...)</c> 属于
        //   <c>case 227</c>（pkt[7]=229）里那个 <c>break</c> 之后的收尾循环（第 1033 行起），
        //   与 default **不是**同一条路。故现有 op229 分支的接线是对的，无错位。
        [53]  = "已实装：lookup、96B+14B×N(0x36)、union/rival 428B(0xE7)×2、34B(0x35)",
        [80]  = "已实装（P1-1）：case 78 内联，88B 纯中继（[12..86]=req[12..86]，tag7=0x50）",
        [81]  = "已实装（P1-1）：case 79 内联，88B 纯中继（同 op80，tag7=0x51）",
        [233] = "已实装（P1-1）：case 231 → sub_140044260，24B 头 + 42B×N（tag7=0xE9）",
        [234] = "已按原版 no-op 处理（P1-1）：case 232 落在 :405-410 的 return v6 串里，无 SQL、无回包",
        [0]   = "default 支（含所有未列出的 opcode）：原版 sub_140042ED0 第 1029-1031 行是 "
              + "default: LOBYTE(v6) = v5; return v6; ⇒ **无 SQL、无回包**；"
              + "第 1047 行的 FUN_1400491E0 属 case 227（= op 229）的收尾循环，不是 default",
    };

    /// <summary>
    /// 原版 <c>sub_140042ED0</c> 里**落到公共 <c>return v6</c>** 的 case 集合（伪码第 192-410 行那一大串
    /// 共用同一个 <c>return</c>，加上第 1029 行的 <c>default</c>）。这些 <c>pkt[7]</c> 在原版既无 SQL
    /// 也无回包，属真正的空操作 —— 本表把它们从「未实装 WARN」里摘出来，避免对合法空操作报假警报。
    ///
    /// <para>区间来自 case 标签本身（<c>pkt[7] = case + 2</c>）：
    /// <c>pkt[7] = 0/1</c> ⇒ case −2/−1（switch 里没有，落 <c>default</c> ⇒ return）·
    /// <c>case 1..45</c> ⇒ op 3..47 · <c>50</c> ⇒ 52 · <c>52</c> ⇒ 54 · <c>55..77</c> ⇒ 57..79 ·
    /// <c>80..222</c> ⇒ 82..224 · <c>225/226</c> ⇒ 227/228 · <c>229/230</c> ⇒ 231/232 · <c>232</c> ⇒ 234；
    /// <c>pkt[7] ≥ 236</c>（case ≥ 234）同样落 <c>default</c>。</para>
    /// </summary>
    internal static bool IsOriginalNoOp(int op)
        => op <= 1
           || (op >= 3 && op <= 47)
           || op == 52 || op == 54
           || (op >= 57 && op <= 79)
           || (op >= 82 && op <= 224)
           || op == 227 || op == 228
           || op == 231 || op == 232
           || op == 234
           || op >= 236;

    /// <summary>本类**已实装**的 opcode（<c>pkt[7]</c>）。与 <see cref="IsOriginalNoOp"/> 一起应覆盖 0..255 全域，
    /// 由 <c>SelfTestBatchR</c> 穷举断言 —— 这样「任何 op 都不会被静默吞掉」就从口号变成可测性质。</summary>
    internal static bool IsImplementedOp(int op) => op switch
    {
        2 or 48 or 49 or 50 or 51 or 53 or 55 or 56 or 80 or 81
            or 225 or 226 or 229 or 230 or 233 or 235 => true,
        _ => false,
    };

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;
    private readonly BroadcastDelegate? _broadcast;
    private readonly TaggedBroadcastDelegate? _taggedBroadcast;
    private readonly GuildRegistry _guilds;

    public delegate Task BroadcastDelegate(byte[] frame, CancellationToken ct);

    /// <summary>
    /// 带 tag7 的 20 槽广播入口（<c>DataServerHost.BroadcastDevsFrameTaggedAsync</c>）。
    /// 0xE0 族的回包 <c>[7] == pkt[7]</c>，而旧 <see cref="_broadcast"/>（<c>BroadcastFrameAsync</c>）
    /// 把 tag7 硬编码 0x02 ⇒ 公会帧必须走这个入口，否则 <c>[7]</c> 被冲掉、GS 认不出应答。
    /// <c>frameForRequester</c> 非空时，请求方槽收它、其它槽收 <c>frameForOthers</c>。
    /// </summary>
    public delegate Task TaggedBroadcastDelegate(byte[] frameForOthers, byte[]? frameForRequester,
        byte head, byte sub, byte tag7, int requesterConnectionId, CancellationToken ct);

    internal delegate Task GuildDirectSender(byte[] frame, CancellationToken ct);
    internal delegate Task GuildTaggedBroadcastSender(byte[] frameForOthers, byte[]? frameForRequester,
        byte head, byte sub, byte tag7, int requesterConnectionId, CancellationToken ct);

    /// <summary>
    /// Sends one logical guild response. When the original branch broadcasts, the host loop includes
    /// the requester slot, so this method must not also send a direct reply. A missing broadcast
    /// delegate degrades to one direct requester reply for isolated tests/single-slot embeddings.
    /// </summary>
    internal static async Task DispatchGuildFrameAsync(byte[] frameForOthers, byte[]? frameForRequester,
        bool broadcast, byte tag7, int requesterConnectionId, CancellationToken ct,
        GuildDirectSender direct, GuildTaggedBroadcastSender? taggedBroadcast)
    {
        if (broadcast && taggedBroadcast is not null)
        {
            await taggedBroadcast(frameForOthers, frameForRequester, 0xE0, 0x00, tag7,
                requesterConnectionId, ct).ConfigureAwait(false);
            return;
        }

        await direct(frameForRequester ?? frameForOthers, ct).ConfigureAwait(false);
    }

    private Task SendGuildResultAsync(ServerConnection connection, byte[]? frameForOthers,
        byte[] frameForRequester, byte tag7, CancellationToken ct)
        => DispatchGuildFrameAsync(frameForOthers ?? frameForRequester, frameForOthers is null ? null : frameForRequester,
            frameForOthers is not null, tag7, connection.Id, ct,
            (frame, token) => connection.SendFrameAsDevsAsync(frame, 0xE0, 0x00, token, tag7: tag7),
            _taggedBroadcast is null ? null : (others, requester, head, sub, tag, requesterId, token)
                => _taggedBroadcast(others, requester, head, sub, tag, requesterId, token));

    public CGuildE0Handler(ServerLog log, IDbConnectionFactory db, DataServerOptions options,
                           BroadcastDelegate? broadcast, GuildRegistry guilds,
                           TaggedBroadcastDelegate? taggedBroadcast = null)
    {
        _log = log; _db = db; _options = options;
        _broadcast = broadcast; _guilds = guilds; _taggedBroadcast = taggedBroadcast;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection,
                                  CancellationToken cancellationToken)
    {
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 8)
        {
            _log.Warn($"[{Name}] too short ({req.Length}) — 取不到 pkt[7] opcode");
            return;
        }

        int op = req[7];                       // 原版： v5 = *(BYTE*)(a2+7) - 2;  switch (v5)
        // 原版 0x50/0x51 是纯 88B 中继（GS sub_14041AED0 的普通公会/联盟频道）；
        // 它们不访问公会表。跳过懒加载使聊天中继不被 DB 可用性阻塞，并保留取消令牌给 wire send。
        if (op != 80 && op != 81)
            await _guilds.EnsureLoadedAsync(_db, _log, cancellationToken).ConfigureAwait(false);

        switch (op)
        {
            case 2:   await BroadcastAsync(req, cancellationToken).ConfigureAwait(false); break;
            case 48:  await CreateGuildAsync(req, connection, cancellationToken).ConfigureAwait(false); break;
            case 49:  await DeleteGuildAsync(req, connection, cancellationToken).ConfigureAwait(false); break;
            case 50:  await AddGuildMemberAsync(req, connection, cancellationToken).ConfigureAwait(false); break;
            case 51:  await DeleteGuildMemberAsync(req, connection, cancellationToken).ConfigureAwait(false); break;
            case 53:  await QueryMemberGuildAsync(req, connection, cancellationToken).ConfigureAwait(false); break;
            case 55:  await UpdateGuildScoreAsync(req, connection, cancellationToken).ConfigureAwait(false); break;
            case 56:  await UpdateGuildNoticeAsync(req, connection, cancellationToken).ConfigureAwait(false); break;
            case 80:
            case 81:  await Relay88Async(req, connection, op, cancellationToken).ConfigureAwait(false); break;
            case 225: await UpdateMemberStatusAsync(req, connection, cancellationToken).ConfigureAwait(false); break;
            case 226: await UpdateGuildTypeAsync(req, connection, cancellationToken).ConfigureAwait(false); break;
            case 229: await RelationWriteAsync(req, connection, cancellationToken).ConfigureAwait(false); break;
            case 230: await ClearRelationAsync(req, connection, cancellationToken).ConfigureAwait(false); break;
            case 233: await GuildUnionInfoAsync(req, connection, cancellationToken).ConfigureAwait(false); break;
            case 234:
                // 原版 case 232（= op 234）落在伪码第 405-410 行那一大串 `return v6` 里：无 SQL、无回包。
                // 属**真实空操作**，按 Info 记一条（不是"未实装"，不再走 WARN）。
                _log.Info($"[{Name}] op=234 原版 no-op（case 232 → 公共 return：无 SQL、无回包）");
                break;
            case 235: await LeaveUnionAsync(req, connection, cancellationToken).ConfigureAwait(false); break;
            default:
                if (IsOriginalNoOp(op))
                {
                    // 原版同一大串 return v6 / default 支：合法空操作。仍留痕，但不报警（避免 200+ 条假警报）。
                    _log.Info($"[{Name}] op={op} 原版 no-op（sub_140042ED0 该 case 立即 return：无 SQL、无回包）");
                }
                else
                {
                    // 兜底：理论不可达（0..255 已被「已实装集合 ∪ 原版 no-op 集合」覆盖，见 IsImplementedOp）。
                    // 真出现说明 case 表解读有洞 —— 点名报出来，绝不静默。
                    string note = UnimplementedOpsNote.TryGetValue(op, out var n) ? n : "未知 op（不在原版 switch 的已解析范围内）";
                    _log.Warn($"[{Name}] op={op} 未实装（{note}）");
                }
                break;
        }
    }

    // ------------------------------------------------- op 2：广播（保持 2026-09-12 修复后的行为）

    /// <summary>原版 case 0（<c>pkt[7]==2</c>）：31B，载荷取 <c>pkt[10..30]</c>，遍历服务器槽位广播。</summary>
    private async Task BroadcastAsync(byte[] req, CancellationToken ct)
    {
        if (_broadcast is null) return;
        // ★2026-10-25（P2-2）：[10..29]=req[10..29] 透传、只有 [30]=0 —— 旧实现把 [28]/[29]
        //   也清了；纯函数化（BuildBroadcast31）供台架逐字节断言。
        var f31 = GuildFrames.BuildBroadcast31(req);
        await _broadcast(f31, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] op=2 broadcast 31B");
    }

    // ------------------------------------------------- op 48：建公会（2026-10-19 补）

    /// <summary>
    /// 原版 <c>case 0x30（pkt[7]==48）→ FUN_140043D90 → FUN_140048C00（WZ_GuildCreate）</c>。
    ///
    /// <para>流程（与 S13 <c>CGuildManager::AddGuild</c> 逐句同构）：</para>
    /// <list type="number">
    ///   <item>内存表已有同名 ⇒ **3**（不触库）；</item>
    ///   <item>名字含 <c>0x20/0x22/0x27</c> ⇒ **4**；</item>
    ///   <item><c>EXEC WZ_GuildCreate</c> 失败/无行 ⇒ **0**；SP 返回非 0 ⇒ 硬编码 **2**（已存在；伪码与 S13 均 <c>return 2</c>）；</item>
    ///   <item>SP 返回 0 ⇒ <c>UPDATE Guild G_Mark/G_Type</c> → <c>UPDATE GuildMember G_Status=128</c>
    ///        → <c>SELECT Number</c> → 入内存表 ⇒ **1**；</item>
    ///   <item>回 72B，<c>[10]=result · [11]=1 · [12..15]=Number</c>。</item>
    /// </list>
    /// 原版成功路径向 20 个服务器槽位广播（<c>[11]</c> 请求槽为 1、其它槽为 0）；失败支只回请求方。
    /// </summary>
    private async Task CreateGuildAsync(byte[] req, ServerConnection connection, CancellationToken ct)
    {
        if (req.Length < 0x41) { _log.Warn($"[{Name}] op=48 too short ({req.Length} < 0x41)"); return; }

        string name = ReadCStr(req, 10, 9);          // Guild.G_Name varchar(8)
        string master = ReadCStr(req, 0x13, 11);     // Guild.G_Master varchar(10)
        int type = req[0x40];
        var mark = new byte[32];
        Array.Copy(req, 0x1E, mark, 0, 32);          // pkt[0x1e..0x3d]

        byte result;
        int number = 0;
        if (_guilds.HasGuild(name))
        {
            result = 3;
        }
        else if (!GuildFrames.IsValidGuildName(NameBytes(req, 10, 9)))
        {
            result = 4;
        }
        else
        {
            (result, number) = await DbCreateGuildAsync(name, master, mark, type, ct).ConfigureAwait(false);
            if (result == 1)
            {
                var g = new GuildRecord
                {
                    Name = name,
                    Number = number,
                    Mark = mark,
                    Master = master,
                    Type = type,
                };
                if (master.Length > 0)
                {
                    var masterRecord = new GuildMemberRecord
                    {
                        Name = master, GuildName = name, Level = 1, Status = 128,
                    };
                    g.Members[master] = masterRecord;
                    // ★ 2026-11-02（第二轮）：原版 sub_140048C00 把会长写进 **0 号槽**（记录 +136，
                    // name[11] + status=0x80 + recordCode=0xFFFF + LevelSum=0），不是写进"成员 1"。
                    // 0 号槽专属会长，入会落槽从 1 起 —— 不写这一槽会让 0 号槽永远空着，
                    // 于是"槽 0 空、1..79 满"这种只有原版会拒绝的状态被提前制造出来。
                    g.Slots[0] = masterRecord;
                }
                _guilds.AddGuild(g);
            }
        }

        var frame = GuildFrames.BuildCreateFrame(req, result, number);
        // ---- 原版 sub_140043D90 的两条发送支（:132-151 成功 / :167 失败）----
        // 成功支（result==1）：只在 20 槽循环里发，每槽发送前把 [11] 改成 (槽==请求方)
        //   ⇒ 请求方那一帧由广播循环送达，**不额外直回**；
        // 失败支：sub_1400772F0(请求方槽, &n56, 0x48) 只回请求方一帧。
        // ★2026-10-25（P0-1 修复）：旧实现成功支「先直回（:319）再广播（:337）」⇒ 广播入口
        //   ActiveSlots() 含请求方 ⇒ 请求方收 2 帧 72B，GS 重复处理建会应答。现发送路径收敛为
        //   ExecuteCreateGuildSendsAsync 一处（计划 + 执行同体），台架按发送次数断言双发不回归。
        await ExecuteCreateGuildSendsAsync(req, result, number, _taggedBroadcast is not null,
            connection.Id, ct,
            direct: (f, c) => connection.SendFrameAsDevsAsync(f, 0xE0, 0x00, c, tag7: 0x30),
            broadcast: (fo, fr, cid, c) => _taggedBroadcast!(fo, fr, 0xE0, 0x00, 0x30, cid, c))
            .ConfigureAwait(false);
        if (result == 1 && _taggedBroadcast is not null && _guilds.TryGetGuild(name, out var created))
            await SendCreatedGuildSnapshotAsync(created, connection, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] op=48 create guild '{name}' master='{master}' type={type} result={result} number={number}"
                  + (result == 1 ? "（成功支只走 20 槽广播：请求方帧 [11]=1 由广播循环送达，不额外直回）"
                                 : "（失败支只回请求方，原版 :167）"));
    }

    // FUN_140043D90 post-send chain: 0x36, each relation helper emits E7 only if its Number lookup hits, then 0x35.
    private async Task SendCreatedGuildSnapshotAsync(GuildRecord guild, ServerConnection connection, CancellationToken ct)
    {
        var members = _guilds.MembersForGuild(guild.Name)
            .Select(m => (m.Name, m.Status, ReadOfflineRecordCode(m.Name))).Take(80).ToArray();
        byte[] snapshot = GuildFrames.BuildGuildSnapshotFrame(guild, string.Empty, members);
        await SendGuildResultAsync(connection, snapshot, snapshot, 0x36, ct).ConfigureAwait(false);

        // FUN_140044c60 returns before frame setup/send unless it finds the guild whose
        // Number equals the requested relation ID. A newly-created guild normally has
        // Union=Rival=0 and no Number-0 record, so neither call emits an E7 frame.
        GuildRecord? unionLeader = await ResolveGuildByNumberAsync(guild.Union, ct).ConfigureAwait(false);
        if (unionLeader is not null)
        {
            var numbers = new List<int>();
            if (unionLeader.Union != 0)
            {
                numbers.Add(unionLeader.Number);
                numbers.AddRange(await CollectUnionMembersAsync(unionLeader.Number, ct).ConfigureAwait(false));
            }
            var frameOthers = GuildFrames.BuildGuildRelationSnapshotFrame(unionLeader, 1, numbers, origin: false);
            var frameRequester = GuildFrames.BuildGuildRelationSnapshotFrame(unionLeader, 1, numbers, origin: true);
            await SendGuildResultAsync(connection, frameOthers, frameRequester, 0xE7, ct).ConfigureAwait(false);
        }

        GuildRecord? rival = await ResolveGuildByNumberAsync(guild.Rival, ct).ConfigureAwait(false);
        if (rival is not null)
        {
            IReadOnlyList<int> numbers = rival.Rival == 0 ? Array.Empty<int>() : new[] { rival.Rival };
            var frameOthers = GuildFrames.BuildGuildRelationSnapshotFrame(rival, 2, numbers, origin: false);
            var frameRequester = GuildFrames.BuildGuildRelationSnapshotFrame(rival, 2, numbers, origin: true);
            await SendGuildResultAsync(connection, frameOthers, frameRequester, 0xE7, ct).ConfigureAwait(false);
        }

        byte[] memberGuild = GuildFrames.BuildMemberGuildFrame(guild.Name, guild.Master, 128, (byte)guild.Type,
            (byte)ReadOfflineRecordCode(guild.Master));
        await SendGuildResultAsync(connection, memberGuild, memberGuild, 0x35, ct).ConfigureAwait(false);
    }

    /// <summary>op48 发送器测试缝：生产传 <c>connection.SendFrameAsDevsAsync</c> 适配，台架传记录型实现。</summary>
    internal delegate Task DirectSender(byte[] frame, CancellationToken ct);

    /// <summary>op48 广播发送器测试缝（省略 head/sub/tag7 固定实参，只留请求方连接号）。</summary>
    internal delegate Task TaggedBroadcastSender(byte[] forOthers, byte[] forRequester, int requesterConnectionId, CancellationToken ct);

    /// <summary>
    /// op48 回帧的**唯一发送路径**（原版 <c>sub_140043D90</c> 两条支）：
    /// <list type="number">
    ///   <item>成功支（<c>result==1</c> 且宿主注入了广播入口）：只走 20 槽广播 —— 请求方收
    ///         <c>BuildCreateFrame(origin:true)</c>（<c>[11]=1</c>）、其它槽收 <c>origin:false</c>（<c>[11]=0</c>），
    ///         与原版 <c>:135-151</c> 逐槽发送（<c>v35 = j == i_1</c>）一致，**不额外直回**；</item>
    ///   <item>其余（失败支，或台架/单测路径未注入广播入口）：只回请求方一帧（原版失败支 <c>:167</c>；
    ///         无广播入口时单 GS 部署下广播的唯一活跃槽就是请求方，直回与之等价）。</item>
    /// </list>
    /// ⇒ **任何 result 下请求方恰好收 1 帧**。台架（SelfTestBatchR）用记录型委托断言发送次数，
    /// 把「改回直回+广播双发」钉成 RED（P0-1 回归护栏）。
    /// </summary>
    internal static async Task ExecuteCreateGuildSendsAsync(byte[] req, byte result, int number,
        bool hasTaggedBroadcast, int requesterConnectionId, CancellationToken ct,
        DirectSender direct, TaggedBroadcastSender broadcast)
    {
        byte[] requesterFrame = GuildFrames.BuildCreateFrame(req, result, number);
        if (result == 1 && hasTaggedBroadcast)
        {
            byte[] forOthers = GuildFrames.BuildCreateFrame(req, result, number, origin: false);
            await broadcast(forOthers, requesterFrame, requesterConnectionId, ct).ConfigureAwait(false);
            return;
        }
        await direct(requesterFrame, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// <c>WZ_GuildCreate</c> + 三条后续 SQL。返回 <c>(result, number)</c>；
    /// result 语义同 <see cref="CreateGuildAsync"/>（0/1/2）。
    /// </summary>
    private async Task<(byte Result, int Number)> DbCreateGuildAsync(
        string name, string master, byte[] mark, int type, CancellationToken ct)
    {
        try
        {
            using var conn = _db.Create();

            int spResult;
            using (var cmd = (DbCommand)conn.CreateCommand())
            {
                cmd.CommandText = "EXEC WZ_GuildCreate ?, ?";
                AddStr(cmd, name);
                AddStr(cmd, master);
                using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                if (!await reader.ReadAsync(ct).ConfigureAwait(false)) return (0, 0);
                spResult = reader.IsDBNull(0) ? 0 : Convert.ToInt32(reader.GetValue(0));
            }
            if (spResult != 0) return (2, 0);   // 伪码与 S13 都是 return 2；不做 (byte) 强转（会回绕成 0）

            using (var cmd = (DbCommand)conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE Guild SET G_Mark=?, G_Type=? WHERE G_Name=?";
                var p = cmd.CreateParameter();
                p.ParameterName = "?";
                p.DbType = DbType.Binary;
                p.Size = 32;
                p.Value = mark;
                cmd.Parameters.Add(p);
                AddInt(cmd, type);
                AddStr(cmd, name);
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            using (var cmd = (DbCommand)conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE GuildMember SET G_Status=128 WHERE Name=?";
                AddStr(cmd, master);
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            int number = 0;
            using (var cmd = (DbCommand)conn.CreateCommand())
            {
                cmd.CommandText = "SELECT Number FROM Guild WHERE G_Name=?";
                AddStr(cmd, name);
                using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                if (await reader.ReadAsync(ct).ConfigureAwait(false) && !reader.IsDBNull(0))
                {
                    number = Convert.ToInt32(reader.GetValue(0));
                }
            }

            return (1, number);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] op=48 DB error → result 0: {ex.Message}");
            return (0, 0);
        }
    }

    // ------------------------------------------------- op 48/49 共用守卫

    /// <summary>原版 <c>FUN_140048B50</c>：<c>WZ_CS_CheckSiegeGuildList '%s'</c>；失败/无行 ⇒ 0（放行）。</summary>
    private async Task<int> CheckSiegeGuildListAsync(string name, CancellationToken ct)
    {
        try
        {
            using var conn = _db.Create();
            using var cmd = (DbCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC WZ_CS_CheckSiegeGuildList ?";
            AddStr(cmd, name);
            using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await reader.ReadAsync(ct).ConfigureAwait(false)) return 0;
            return reader.IsDBNull(0) ? 0 : Convert.ToInt32(reader.GetValue(0));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] CS guard query failed → 放行: {ex.Message}");
            return 0;
        }
    }

    /// <summary>内存表未装载时的 SQL 存在性兜底（装载失败不得误判「不存在」）。</summary>
    private async Task<bool> GuildExistsAsync(string name, CancellationToken ct)
    {
        try
        {
            using var conn = _db.Create();
            using var cmd = (DbCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT 1 FROM Guild WHERE G_Name=?";
            AddStr(cmd, name);
            object? v = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            return v is not null && v is not DBNull;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] guild existence query failed → 按存在处理: {ex.Message}");
            return true;
        }
    }

    /// <summary>内存表未装载时的成员存在性 SQL 兜底（查询失败按「已存在」处理，避免重复插入）。</summary>
    private async Task<bool> MemberExistsAsync(string name, CancellationToken ct)
    {
        try
        {
            using var conn = _db.Create();
            using var cmd = (DbCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT 1 FROM GuildMember WHERE Name=?";
            AddStr(cmd, name);
            object? v = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            return v is not null && v is not DBNull;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] member existence query failed → 按已存在处理: {ex.Message}");
            return true;
        }
    }

    /// <summary>
    /// 清联盟/敌对引用：<c>G_Union/G_Rival</c> 指向本公会的行 + 本行自身字段。
    ///
    /// <para>★ 与原版**形状不同**（审计 P2-6，登记为有意漂移）：原版 <c>FUN_1400496A0</c>
    /// （<c>ds_all_functions.c:45882</c>）是 <c>UPDATE Guild SET G_Union=0 WHERE Number IN (%d,%d)</c>
    /// / <c>WHERE Number=%d</c>（按**编号**清关系双方）；本实现按**关系字段**清全部入向引用 + 自身，
    /// 覆盖面更宽、幂等，不会留下悬挂的 <c>G_Union/G_Rival</c> 指向。**不是**逐字抄自反编译。</para>
    /// </summary>
    private async Task ClearRelationsAsync(int number, CancellationToken ct)
    {
        await ExecAsync(ct,
            ("UPDATE Guild SET G_Union=0 WHERE G_Union=? OR Number=?", new object?[] { number, number }),
            ("UPDATE Guild SET G_Rival=0 WHERE G_Rival=? OR Number=?", new object?[] { number, number })).ConfigureAwait(false);
        _guilds.ClearRelations(number);
    }

    private static void AddStr(DbCommand cmd, string value)
    {
        var parameter = cmd.CreateParameter();
        parameter.ParameterName = "?";
        parameter.DbType = DbType.AnsiString;
        parameter.Value = value;
        cmd.Parameters.Add(parameter);
    }

    private static void AddInt(DbCommand cmd, int value)
    {
        var parameter = cmd.CreateParameter();
        parameter.ParameterName = "?";
        parameter.DbType = DbType.Int32;
        parameter.Value = value;
        cmd.Parameters.Add(parameter);
    }

    private static ReadOnlySpan<byte> NameBytes(byte[] b, int off, int max)
    {
        int n = 0;
        while (n < max && off + n < b.Length && b[off + n] != 0) n++;
        return b.AsSpan(off, n);
    }

    // ------------------------------------------------- 已实装的 DB op（SQL 逐字抄自反编译，唯一例外见 ClearRelationsAsync 的 P2-6 注记）

    /// <summary>
    /// 原版 <c>case 47（pkt[7]==49）→ FUN_140044050</c>：先查内存表（不存在→3），
    /// 再 <c>WZ_CS_CheckSiegeGuildList</c> 守卫（命中→2，**拒绝删除攻城战公会**），
    /// 然后清联盟/敌对引用、删两表、清内存，回 34B（<c>[10]=1/2/3</c>）。
    /// 原版成功路径遍历 20 个服务器槽位广播（<c>[11]</c> 请求槽为 1、其它槽为 0）；拒绝/不存在只回请求方。
    /// </summary>
    private async Task DeleteGuildAsync(byte[] req, ServerConnection connection, CancellationToken ct)
    {
        if (req.Length < 23) { _log.Warn($"[{Name}] op=49 too short"); return; }
        string gname = ReadCStr(req, 12);

        byte result;
        bool exists = _guilds.Loaded ? _guilds.HasGuild(gname) : await GuildExistsAsync(gname, ct);
        if (!exists)
        {
            result = 3;
        }
        else if (await CheckSiegeGuildListAsync(gname, ct) != 0)
        {
            result = 2;   // 攻城战名单里 ⇒ 原版拒绝删除
        }
        else
        {
            int number = _guilds.TryGetGuild(gname, out var guild) ? guild.Number : 0;
            if (number != 0) await ClearRelationsAsync(number, ct).ConfigureAwait(false);

            // 删除顺序：先 GuildMember 后 Guild —— 与伪码（sub_140044050：先 Guild 后 GuildMember）
            // 及 S13 GuildManager.cpp:297-303 不同，属有意漂移：有 FK 时先删子表更安全，勿按伪码改回。
            await ExecAsync(ct,
                ("DELETE FROM GuildMember WHERE G_Name=?", new object?[] { gname }),
                ("DELETE FROM Guild WHERE G_Name=?", new object?[] { gname })).ConfigureAwait(false);

            _guilds.RemoveGuild(gname);
            result = 1;
        }

        var frameForRequester = GuildFrames.BuildDeleteFrame(req, result, origin: true);
        var frameForOthers = result == 1 ? GuildFrames.BuildDeleteFrame(req, result, origin: false) : null;
        await SendGuildResultAsync(connection, frameForOthers, frameForRequester, 0x31, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] op=49 delete guild '{gname}' result={result}（34B；成功支20槽广播，请求方只收广播帧）");
    }

    /// <summary>
    /// 原版 <c>case 0x32（pkt[7]==50）</c>（分发器内联，<c>ds_all_functions.c:41271-41323</c>）→
    /// <c>FUN_140048FF0</c>（<c>ds_all_functions.c:45587-45672</c>）。门序与原版一致：
    /// 公会不存在 ⇒ 0；成员已存在 ⇒ 3；否则
    /// <c>INSERT INTO GuildMember (Name,G_Name,G_Level,G_Status) VALUES (?,?,1,0)</c>
    /// —— <b>G_Level=1、G_Status=0 都是字面量</b>（伪码 SQL 实参 <c>...,1,0</c>；
    /// <c>req[18]</c> 只进回帧 <c>[22]</c>，不参与 SQL）。成功 ⇒ 1 并写内存表，失败 ⇒ 4。
    /// 四种结果都回 36B（<c>[10]=result</c>，tag7=0x32）。原版成功时遍历 20 个服务器槽位广播，
    /// <c>[11]</c> 请求槽为 1、其它槽为 0；错误结果只回请求方。
    /// ★ 2026-11-04 成功支已由 NativeAB <c>e0-32-join</c> 原版对拍坐实（前置帧 <c>0xE0/48</c> 运行期建会 ⇒
    /// 36B 整帧两侧逐字节相同、请求方副本 <c>[11]=1</c>／他槽副本 <c>[11]=0</c>、库里终态两侧同为
    /// <c>|ABGD32|1|0|</c>，证据 <c>build/ds-native-ab/20261104-041646_3bfb91/</c>）。
    /// </summary>
    private async Task AddGuildMemberAsync(byte[] req, ServerConnection connection, CancellationToken ct)
    {
        if (req.Length < 27) { _log.Warn($"[{Name}] op=50 too short"); return; }
        string gname = ReadCStr(req, 10);
        string name = ReadCStr(req, 19);

        byte result;
        bool guildExists = _guilds.Loaded ? _guilds.HasGuild(gname) : await GuildExistsAsync(gname, ct).ConfigureAwait(false);
        if (!guildExists)
        {
            result = 0;
        }
        else
        {
            bool memberExists = _guilds.Loaded ? _guilds.HasMember(name) : await MemberExistsAsync(name, ct).ConfigureAwait(false);
            if (memberExists)
            {
                result = 3;
            }
            else if (await ExecAsync(ct,
                ("INSERT INTO GuildMember (Name,G_Name,G_Level,G_Status) VALUES (?,?,1,0)",
                 new object?[] { name, gname })).ConfigureAwait(false))
            {
                var added = new GuildMemberRecord
                {
                    Name = name, GuildName = gname, Level = 1, Status = 0,
                };

                // ★ 2026-11-02（第二轮）按原版 sub_140048FF0 的**语句顺序**重排：
                //   INSERT 成功 → 先在 1..79 找空槽落槽（无空槽 ⇒ 直接 return 4，**此时库里的行已插入、不回滚**）
                //   → 再调 sub_140049F00 取 cLevel/MasterLevel → 末尾无条件 sub_14004A0D0 重算 +0x84。
                //   旧实现把两条查询放在 AddMember 之前且裸抛异常 ⇒ 任一查询/建连失败都会冒到
                //   HeadDispatcher 的 catch，形成「库中已入会、内存没入会、请求方连 36B 应答都没有」。
                bool placed = _guilds.AddMember(gname, added);
                if (placed && _guilds.Loaded)
                {
                    GuildRegistry.MemberLevelLegs legs =
                        await _guilds.LoadMemberLevelAsync(_db, added, ct, _log).ConfigureAwait(false);
                    // 原版 sub_140049F00 末尾无条件重算：即使两条查询都失败也照样发布均值（此时槽值为 0）。
                    _guilds.RepublishAverage(gname);
                    if (!legs.Both)
                        _log.Warn($"[{Name}] op=50 成员 '{name}' 等级取值腿失败"
                                  + $"（cLevel={(legs.CharLevelOk ? "ok" : "fail")} master={(legs.MasterLevelOk ? "ok" : "fail")}）"
                                  + " — 原版：该腿不加值、仍重算均值并返回 1；此处同值");
                }
                else if (!placed)
                {
                    // 原版 :79-86：1..79 无空槽 ⇒ return 4。DB 里那行**已经写进去**（原版不回滚）。
                    _log.Warn($"[{Name}] op=50 成员 '{name}' → '{gname}' 成员槽 1..79 已满 ⇒ result=4；"
                              + "INSERT 已落库且原版不回滚（槽 0 专属会长、不参与落槽）");
                }
                result = placed ? (byte)1 : (byte)4;
            }
            else
            {
                result = 4;
            }
        }

        // ★2026-10-25（P2-1）：[34..35] = 按成员名查离线数据 map（0x70 写侧那张表）命中的 40B
        //   记录 [34..35]（发送方 ServerCode），miss ⇒ 0xFFFF（原版 case 0x32 :433-437）。
        ushort recordCode = ReadOfflineRecordCode(name);
        var frameForRequester = GuildFrames.BuildAddMemberFrame(req, result, recordCode, origin: true);
        var frameForOthers = result == 1 ? GuildFrames.BuildAddMemberFrame(req, result, recordCode, origin: false) : null;
        await SendGuildResultAsync(connection, frameForOthers, frameForRequester, 0x32, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] op=50 add member '{name}' → '{gname}' result={result} recordCode=0x{recordCode:X4}"
                  + "（36B；成功支20槽广播，请求方只收广播帧）");
    }

    /// <summary>
    /// 原版 <c>case 0x32</c>（<c>0x140042ED0:433-437</c>）的 <c>sub_14001B2C0(i, &amp;n56_1, a2+19)</c>：
    /// 按**成员名**查离线数据 map（<c>qword_1400B23A8</c>，与 0x70 写侧 / 0x71 删侧同表），
    /// 命中取拷出的 40B 记录 <c>[34..35]</c>（= 0x70 写入时存下的发送方 ServerCode）；
    /// miss ⇒ <c>0xFFFF</c>（<c>:435-436</c>）。该值落 op50 回帧 <c>[34..35]</c>，也是原版
    /// <c>FUN_140048ff0</c> 的首参（成员槽 +12 名字码；主侧 GuildRegistry 无该字段，只落帧）。
    /// </summary>
    private static ushort ReadOfflineRecordCode(string memberName)
    {
        if (memberName.Length > 0
            && COfflineDataMapHandler.OfflineMap.TryGetValue(memberName, out byte[]? rec)
            && rec.Length >= 36)
        {
            return BinaryPrimitives.ReadUInt16LittleEndian(rec.AsSpan(34, 2));
        }
        return 0xFFFF;
    }

    /// <summary>
    /// 原版 <c>case 49</c>（<c>pkt[7]==51</c>）：按角色名删成员行，名字取 <c>pkt[21]</c>
    /// （<c>v22 = (const char *)(a2 + 21)</c>，帧回显也用它）。伪码第 465-520 行。
    ///
    /// <para>结构与原版逐句同构：</para>
    /// <list type="number">
    ///   <item><c>v28 = sub_140048AD0(i, pkt+21)</c> —— 内存表里按名找成员槽（20B/槽，扫 80 槽 × N 公会）；</item>
    ///   <item>找到 ⇒ <c>DELETE FROM GuildMember WHERE Name='%s'</c>，然后把槽清零
    ///        （<c>*(_QWORD*)v28=0 / +8=0 / +10=-65536 / +16=0</c>）⇒ <c>[10]=1</c>，再遍历 20 槽广播；</item>
    ///   <item>没找到 ⇒ <c>[10]=3</c>，**只回请求方自己那一槽**。</item>
    /// </list>
    ///
    /// <para>⚠ 漂移（有意，沿用 P3-1 的取向）：原版不看 DELETE 的返回值（<c>:485-488</c> 之后无条件
    /// <c>v146[0]=1</c>）；本实现保留 <c>result=1</c> 的原版语义，但 DB 抛错时记 WARN 且不动内存表，
    /// 避免"库没删、内存已删"的分叉。</para>
    /// </summary>
    private async Task DeleteGuildMemberAsync(byte[] req, ServerConnection connection, CancellationToken ct)
    {
        if (req.Length < 32) { _log.Warn($"[{Name}] op=51 too short（{req.Length} < 32）— 取不到 pkt[21..31]"); return; }
        string name = ReadCStr(req, 21);

        bool inMemory = _guilds.Loaded ? _guilds.HasMember(name) : await MemberExistsAsync(name, ct).ConfigureAwait(false);
        byte result;
        if (!inMemory)
        {
            result = 3;   // 原版 else 支（:515-519）：成员槽不存在 ⇒ 3，只回请求方
            _log.Info($"[{Name}] op=51 member '{name}' 不在内存表 ⇒ result=3（原版 :515-519，不发 SQL）");
        }
        else
        {
            bool ok = await ExecAsync(ct,
                ("DELETE FROM GuildMember WHERE Name=?", new object?[] { name })).ConfigureAwait(false);
            if (ok && _guilds.Loaded) _guilds.RemoveMember(name);
            result = 1;   // 原版 :488 无条件置 1
            if (!ok) _log.Warn($"[{Name}] op=51 member '{name}' DELETE 失败 —— 原版不看返回值仍回 1；本实现保留 1 但不动内存（有意漂移）");
        }

        var frameForRequester = GuildFrames.BuildDeleteMemberFrame(req, result, origin: true);
        var frameForOthers = result == 1 ? GuildFrames.BuildDeleteMemberFrame(req, result, origin: false) : null;
        await SendGuildResultAsync(connection, frameForOthers, frameForRequester, 0x33, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] op=51 delete member '{name}' result={result}（34B；result==1 时20槽广播且 [11] 按请求槽置位）");
    }

    /// <summary>
    /// 原版 <c>case 51</c>（<c>pkt[7]==53</c>）：按成员名反查所属公会并回 34B（<c>[7]=0x35</c>）。
    /// 伪码第 521-546 行 + <c>FUN_1400444b0</c>（<c>ds_all_functions.c:0x1400444b0</c>）。
    ///
    /// <para>原版**完全不碰库**：<c>v33 = sub_140048A20(i, pkt+12)</c> 扫内存表找"哪个公会里有这个成员名"，
    /// <c>v6 = sub_140048AD0(i, pkt+12)</c> 再取成员槽；两者都命中才继续，否则直接 return（**无回包**）。
    /// 命中后依次：把名字码写回成员槽 <c>+12</c>（<c>FUN_14001b2c0</c>）→
    /// <c>FUN_140044570</c>（96B+14B×N 公会全量帧，tag7=0x36）→
    /// <c>FUN_140044C60</c>×2（428B 联盟/敌对名单，tag7=0xE7）→
    /// <c>FUN_1400444b0</c>（34B tag7=0x35）。</para>
    ///
    /// <para>成员行slot+12取离线map中的16-bit serverCode，不能把 G_Level 当作该字段；0x36 未赋值padding清零。</para>
    /// </summary>
    private async Task QueryMemberGuildAsync(byte[] req, ServerConnection connection, CancellationToken ct)
    {
        // 帧会把 req[12..22] 原样回显（11B），成员名槽在 [12..20] ⇒ 至少 23 字节才够。
        if (req.Length < 23) { _log.Warn($"[{Name}] op=53 too short（{req.Length} < 23）— 取不到 pkt[12..22]"); return; }

        string name = ReadCStr(req, 12, 9);
        if (name.Length == 0) { _log.Warn($"[{Name}] op=53 成员名为空（pkt[12] 起 9B）— 原版扫不到即 return，无回包"); return; }

        GuildMemberRecord? member = _guilds.Loaded
            ? (_guilds.TryGetMember(name, out var loadedMember) ? loadedMember : null)
            : await LoadMemberRowAsync(name, ct).ConfigureAwait(false);
        if (member is null)
        {
            // 原版 if (v33 && v6) 不成立：既不写槽也不回包。
            _log.Warn($"[{Name}] op=53 成员 '{name}' 查不到（原版 sub_140048A20/sub_140048AD0 未命中 ⇒ 不写库、不回包）");
            return;
        }

        GuildRecord? guild = await ResolveGuildByNameAsync(member.GuildName, ct).ConfigureAwait(false);
        if (guild is null)
        {
            _log.Warn($"[{Name}] op=53 成员 '{name}' 所属公会 '{member.GuildName}' 不在表内 ⇒ 原版同样不回包");
            return;
        }

        var memberRows = await LoadGuildSnapshotMembersAsync(guild.Name, ct).ConfigureAwait(false);
        if (memberRows is null) return; // A failed row query must not be published as an authoritative empty guild.
        GuildRecord? rival = await ResolveGuildByNumberAsync(guild.Rival, ct).ConfigureAwait(false);
        var snapshot = GuildFrames.BuildGuildSnapshotFrame(guild, rival?.Name ?? string.Empty, memberRows);
        await SendGuildResultAsync(connection, snapshot, snapshot, 0x36, ct).ConfigureAwait(false);

        // case 0x35 caller passes the selected record's G_Union (puVar12[1]) and G_Rival
        // (puVar12[2]) to FUN_140044C60, in that order.
        GuildRecord? unionLeader = await ResolveGuildByNumberAsync(guild.Union, ct).ConfigureAwait(false);
        if (unionLeader is not null)
        {
            var numbers = new List<int>();
            if (unionLeader.Union != 0)
            {
                numbers.Add(unionLeader.Number);
                numbers.AddRange(await CollectUnionMembersAsync(unionLeader.Number, ct).ConfigureAwait(false));
            }
            var other = GuildFrames.BuildGuildRelationSnapshotFrame(unionLeader, 1, numbers, origin: false);
            var requester = GuildFrames.BuildGuildRelationSnapshotFrame(unionLeader, 1, numbers, origin: true);
            await SendGuildResultAsync(connection, other, requester, 0xE7, ct).ConfigureAwait(false);
        }
        if (rival is not null)
        {
            IReadOnlyList<int> numbers = rival.Rival == 0 ? Array.Empty<int>() : new[] { rival.Rival };
            var other = GuildFrames.BuildGuildRelationSnapshotFrame(rival, 2, numbers, origin: false);
            var requester = GuildFrames.BuildGuildRelationSnapshotFrame(rival, 2, numbers, origin: true);
            await SendGuildResultAsync(connection, other, requester, 0xE7, ct).ConfigureAwait(false);
        }

        var frame = GuildFrames.BuildMemberGuildFrame(guild.Name, req, member.Status, (byte)guild.Type,
            (byte)ReadOfflineRecordCode(name));
        await SendGuildResultAsync(connection, frame, frame, 0x35, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] op=53 member '{name}' → guild '{guild.Name}' type={guild.Type} status={member.Status} "
                  + $"members={memberRows.Count} union={guild.Union} rival={guild.Rival} "
                  + "（按原序0x36、union E7、rival E7、0x35广播）");
    }

    private async Task<IReadOnlyList<(string Name, byte Status, ushort ServerCode)>?> LoadGuildSnapshotMembersAsync(
        string guildName, CancellationToken ct)
    {
        if (_guilds.Loaded)
            return _guilds.MembersForGuild(guildName)
                .Select(m => (m.Name, m.Status, ReadOfflineRecordCode(m.Name))).Take(80).ToArray();
        try
        {
            using var conn = _db.Create();
            using var cmd = (DbCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT Name, G_Status FROM GuildMember WHERE G_Name=?";
            AddStr(cmd, guildName);
            var rows = new List<(string Name, byte Status, ushort ServerCode)>();
            using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (rows.Count < 80 && await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                if (reader.IsDBNull(0)) continue;
                string memberName = Convert.ToString(reader.GetValue(0)) ?? string.Empty;
                if (memberName.Length == 0) continue;
                byte status = reader.IsDBNull(1) ? (byte)0 : Convert.ToByte(reader.GetValue(1));
                rows.Add((memberName, status, ReadOfflineRecordCode(memberName)));
            }
            return rows;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] op=53 member snapshot query failed: {ex.Message}; snapshot suppressed");
            return null;
        }
    }

    /// <summary>
    /// 原版 <c>case 53</c>（<c>pkt[7]==55</c>）：<c>UPDATE Guild SET G_Score=%d WHERE G_Name='%s'</c>
    /// （实参 <c>*(_DWORD*)(a2+20)</c> 与 <c>a2+10</c>），伪码第 547-612 行。
    ///
    /// <para>回帧 24B（tag7=0x37）**只在成功支发**：<c>v47 = sub_140061e40(...)</c> 为真才建帧 + 遍历 20 槽；
    /// 公会名扫不到（<c>:551-566</c> 的 <c>return v6</c>）或 SQL 失败（<c>:607-611</c>）都<b>不发帧</b>。</para>
    /// </summary>
    private async Task UpdateGuildScoreAsync(byte[] req, ServerConnection connection, CancellationToken ct)
    {
        if (req.Length < 24) { _log.Warn($"[{Name}] op=55 too short（{req.Length} < 24）— 取不到 pkt[20..23]"); return; }
        int score = BitConverter.ToInt32(req, 20);
        string gname = ReadCStr(req, 10);

        bool exists = _guilds.Loaded ? _guilds.HasGuild(gname) : await GuildExistsAsync(gname, ct).ConfigureAwait(false);
        if (!exists)
        {
            _log.Warn($"[{Name}] op=55 公会 '{gname}' 不在表内 —— 原版扫内存表未命中即 return（无 SQL、无回帧）");
            return;
        }

        bool ok = await ExecAsync(ct,
            ("UPDATE Guild SET G_Score=? WHERE G_Name=?", new object?[] { score, gname })).ConfigureAwait(false);
        if (!ok)
        {
            _log.Warn($"[{Name}] op=55 公会 '{gname}' UPDATE 失败 —— 原版 :607-611 同样不发回帧");
            return;
        }
        // ★2026-10-25（P2-5）：TryGetGuild 现返回快照，直接字段写会落到副本上 ⇒ 改走注册表锁内写。
        if (_guilds.Loaded) _guilds.SetScore(gname, score);   // 原版记录 +12 = G_Score

        var frame = GuildFrames.BuildUpdateScoreFrame(req);
        await SendGuildResultAsync(connection, frame, frame, 0x37, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] op=55 guild '{gname}' G_Score={score}（24B tag7=0x37 成功后20槽广播）");
    }

    /// <summary>
    /// 原版 <c>case 54</c>（<c>pkt[7]==56</c>）：<c>UPDATE Guild SET G_Notice=? WHERE G_Name='%s'</c>，
    /// 公告以 <c>?</c> 参数绑定（<c>SQLBindParameter</c> 第 1 参、列类型 12 / 列宽 <c>0x3C</c>、数据指针 <c>a2+19</c>），
    /// 伪码第 613-705 行。
    ///
    /// <para>回帧 79B（tag7=0x38）：载荷 <c>[10..78]</c> = 请求 <c>[10..78]</c> 原样回显（69B，无 result）。
    /// 同样**只在成功支发**（公会名扫不到 ⇒ return；SQL 失败 ⇒ 不发帧）。</para>
    ///
    /// <para>⚠ 绑定长度：原版 <c>SQLBindParameter</c> 用列类型 12 / 列宽 <c>0x3C</c> 而数据指针是 <c>a2+19</c>。
    /// <b>新取证</b>：帧回显终点是 <c>req[78]</c>，而 19 + 0x3C − 1 = 78 —— 两者正好吻合 ⇒
    /// 公告字段就是 <c>req[19..78]</c> 的 <b>60B 定长槽</b>（不是零结尾串）。
    /// 本实现仍沿用既有取向（零结尾串读取）以免同时改动 SQL 行为与帧行为、混在一刀里；
    /// 下一轮可直接改成定长 60B，本注释即为依据。
    /// 回帧要回显到 <c>req[78]</c>，故请求必须 ≥ 79 字节，否则本实现拒发（原版会读越界）。</para>
    ///
    /// <para><b>GS 出站证据</b>：<c>ida_pseudo/GameServer_pseudo/shard_016.json::0x14041AED0</c> 中原版
    /// <c>sub_14041AED0</c> 的公告分支先验证频道/公会首领条件（<c>n64==62</c> 且发送者与公会首领名相等），
    /// 再限文本长度并通过 <c>sub_1404CA2E0</c> 发送 79B <c>0xE0/0x38</c> 封套。权限校验属于 GS；
    /// DS 收到该封套后负责持久化并向 GS 槽广播，不额外猜测身份或权限。</para>
    /// </summary>
    private async Task UpdateGuildNoticeAsync(byte[] req, ServerConnection connection, CancellationToken ct)
    {
        if (req.Length < 79)
        {
            _log.Warn($"[{Name}] op=56 too short（{req.Length} < 79）— 原版回帧要回显 pkt[10..78]，不发（不读越界）");
            return;
        }
        string gname = ReadCStr(req, 10);
        byte[] notice = ReadCStrBytes(req, 19);

        bool exists = _guilds.Loaded ? _guilds.HasGuild(gname) : await GuildExistsAsync(gname, ct).ConfigureAwait(false);
        if (!exists)
        {
            _log.Warn($"[{Name}] op=56 公会 '{gname}' 不在表内 —— 原版扫内存表未命中即 return（无 SQL、无回帧）");
            return;
        }

        bool ok = await ExecAsync(ct,
            ("UPDATE Guild SET G_Notice=? WHERE G_Name=?", new object?[] { notice, gname })).ConfigureAwait(false);
        if (!ok)
        {
            _log.Warn($"[{Name}] op=56 公会 '{gname}' UPDATE 失败 —— 原版 :700-704 同样不发回帧");
            return;
        }
        if (_guilds.Loaded) _guilds.SetNotice(gname, ReadCStr(req, 19));   // P2-5：锁内写（原版同步内存记录的公告字段）

        var frame = GuildFrames.BuildUpdateNoticeFrame(req);
        await SendGuildResultAsync(connection, frame, frame, 0x38, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] op=56 guild '{gname}' G_Notice {notice.Length}B（79B tag7=0x38 成功后20槽广播；公告绑定按既有零结尾串处理）");
    }

    /// <summary>
    /// 原版 <c>case 78 / 79</c>（<c>pkt[7]==80 / 81</c>）：<b>88B 纯中继</b>，无 SQL、无 result。
    /// 伪码第 706-744（case 78）/ 745-783（case 79）行：把请求 <c>[12..86]</c> 共 75B 搬到帧 <c>[12..86]</c>，
    /// 帧常量 <c>14700544 = 0x00E05000</c> ⇒ tag7=0x50；<c>14700800 = 0x00E05100</c> ⇒ tag7=0x51。
    /// 两 case 唯一差别就是那个常量（帧体逐字节相同）。
    /// GS 侧直接依据：<c>ida_pseudo/GameServer_pseudo/shard_016.json::0x14041AED0</c>，<c>sub_14041AED0</c> 的
    /// 普通公会聊天写 <c>0x00E05000</c>，联盟频道写 <c>0x00E05100</c>，都经 <c>sub_1404CA2E0</c> 出站；
    /// DS 仅原样转发被明确构造的 88B 帧，不判公会成员或发言权限。
    ///
    /// <para>原版遍历 20 槽**全量转发**（含请求方自己）；本实现经 tagged 广播回调全量转发。</para>
    /// </summary>
    private async Task Relay88Async(byte[] req, ServerConnection connection, int op, CancellationToken ct)
    {
        if (req.Length < 87) { _log.Warn($"[{Name}] op={op} too short（{req.Length} < 87）— 取不到 pkt[12..86]"); return; }

        byte tag7 = op == 80 ? (byte)0x50 : (byte)0x51;
        var frame = GuildFrames.BuildRelay88Frame(req, tag7);
        await SendGuildResultAsync(connection, frame, frame, tag7, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] op={op} 88B 中继20槽全量转发（tag7=0x{tag7:X2}，载荷 = req[12..86] 原样）");
    }

    /// <summary>
    /// 原版 <c>case 223</c>（<c>pkt[7]==225</c>）：<c>UPDATE GuildMember SET G_Status=%d WHERE Name='%s'</c>
    /// （实参 <c>*(BYTE*)(a2+13)</c> 与 <c>a2+23</c>），伪码第 784-846 行。
    /// 回帧 38B（tag7=0xE1）：<c>[10]=origin</c>、<c>[15]=result</c>（成员槽找到且 UPDATE 成功 ⇒ 1，否则 0），
    /// **两支都发帧**（<c>:826-845</c> 的 20 槽循环在 if 之外）。
    /// </summary>
    private async Task UpdateMemberStatusAsync(byte[] req, ServerConnection connection, CancellationToken ct)
    {
        if (req.Length < 34) { _log.Warn($"[{Name}] op=225 too short（{req.Length} < 34）— 取不到 pkt[23..33]"); return; }
        int status = req[13];
        string name = ReadCStr(req, 23);

        bool found = _guilds.Loaded ? _guilds.HasMember(name) : await MemberExistsAsync(name, ct).ConfigureAwait(false);
        byte result = 0;   // 原版 v88 初值 0（成员槽没找到 ⇒ 保持 0）
        if (found)
        {
            bool ok = await ExecAsync(ct,
                ("UPDATE GuildMember SET G_Status=? WHERE Name=?", new object?[] { status, name })).ConfigureAwait(false);
            result = ok ? (byte)1 : (byte)0;   // 原版 :805-812：成功 1、失败 0
            if (ok) _guilds.SetMemberStatus(name, (byte)status);
        }

        var frameForRequester = GuildFrames.BuildMemberStatusFrame(req, result, origin: true);
        var frameForOthers = GuildFrames.BuildMemberStatusFrame(req, result, origin: false);
        await SendGuildResultAsync(connection, frameForOthers, frameForRequester, 0xE1, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] op=225 member '{name}' G_Status={status} result={result}（38B tag7=0xE1 两种结果都20槽广播）");
    }

    /// <summary>
    /// 原版 <c>case 224</c>（<c>pkt[7]==226</c>）：<c>UPDATE Guild SET G_Type=%d WHERE G_Name='%s'</c>
    /// （实参 <c>*(BYTE*)(a2+12)</c> 与 <c>a2+13</c>），伪码第 847-918 行。
    /// 回帧 26B（tag7=0xE2）：<c>[10]=origin</c>、<c>[15]=result</c>；<b>扫不到公会也照样发帧</b>（<c>LABEL_98</c>，
    /// result=0），成功后把记录 <c>+16</c>（G_Type）同步成新值。
    /// </summary>
    private async Task UpdateGuildTypeAsync(byte[] req, ServerConnection connection, CancellationToken ct)
    {
        if (req.Length < 22) { _log.Warn($"[{Name}] op=226 too short（{req.Length} < 22）— 取不到 pkt[13..21]"); return; }
        int gtype = req[12];
        string gname = ReadCStr(req, 13);

        bool found = _guilds.Loaded ? _guilds.HasGuild(gname) : await GuildExistsAsync(gname, ct).ConfigureAwait(false);
        byte result = 0;   // 原版 v105：扫不到 ⇒ LABEL_98 ⇒ 0
        if (found)
        {
            bool ok = await ExecAsync(ct,
                ("UPDATE Guild SET G_Type=? WHERE G_Name=?", new object?[] { gtype, gname })).ConfigureAwait(false);
            if (ok)
            {
                result = 1;
                if (_guilds.Loaded) _guilds.SetType(gname, gtype);   // P2-5：锁内写（原版记录 +16 = G_Type）
            }
        }

        var frameForRequester = GuildFrames.BuildGuildTypeFrame(req, result, origin: true);
        var frameForOthers = GuildFrames.BuildGuildTypeFrame(req, result, origin: false);
        await SendGuildResultAsync(connection, frameForOthers, frameForRequester, 0xE2, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] op=226 guild '{gname}' G_Type={gtype} result={result}（26B tag7=0xE2 两种结果都20槽广播）");
    }

    /// <summary>
    /// 原版 <c>case 231</c>（<c>pkt[7]==233</c>）→ <c>FUN_140044260</c>（<c>0x140044260</c>）：
    /// **联盟/敌对信息查询**，24B 定长头 + 42B×N，tag7=0xE9，<b>无 SQL</b>、只回请求方自己那一槽。
    ///
    /// <para>入参：<c>pkt[10..11]</c>（回显）、<c>pkt[12..15]</c> = 公会序号 —— 原生请求就这 16B
    /// （S21 GS <c>sub_140367880</c>）且全函数只读这两个字段；pkt[19..27] 的"角色名"是旧季
    /// EXDS 族形状，S21 wire 没有（P1-1：也从未是判据；本实现仅在帧 ≥28B 时取出来打日志）。</para>
    ///
    /// <para>原版判定链（<c>sub_140044260</c>）：</para>
    /// <list type="number">
    ///   <item>按序号找公会（找不到 ⇒ 后面全空，但仍发 24B 帧，<c>[11]=0</c>）；</item>
    ///   <item>按 <c>G_Union</c> 找首领；首领 <c>G_Union != 0</c> 时收集「首领 + <c>G_Union</c> 指向首领的其它公会」
    ///         （上限 5 条：<c>v22[0]</c> 是首领本身，循环里 <c>n5 &gt;= 5</c> 即 break）；</item>
    ///   <item><c>[11]=1</c> 的条件**只有「按序号找到公会」**（<c>:55 if (i_3)</c> ⇒ <c>:149 v6 = 1</c>）；
    ///         ★2026-10-25（P1-1 订正）：全函数不读 <c>a1+19</c>，**成员名不是判据**——旧实现要求
    ///         「公会命中且成员名命中」是把别处的匹配逻辑误挂进来，成员表为空时联盟窗口恒空；</item>
    ///   <item><c>[20]</c> = 按 <c>G_Rival</c> 找到的敌对行，其 <c>G_Rival</c> 是否非 0。</item>
    /// </list>
    /// </summary>
    private async Task GuildUnionInfoAsync(byte[] req, ServerConnection connection, CancellationToken ct)
    {
        // ★ 2026-11-04：原生 GS 请求只有 16B（一手 sub_140367880：[10..11]=槽位小端、[12..15]=联盟号），
        //   且 FUN_140044260 只读 pkt[10..15] ⇒ 门收 0x1C 会把原生形状整帧拒掉（S21 GS 侧 op233
        //   生产腿接上后当场断链）。旧 28B 形状来自旧季 EXDS 族的 EXSDHP_UNION_LIST，不是本条 wire。
        if (req.Length < 0x10) { _log.Warn($"[{Name}] op=233 too short（{req.Length} < 0x10）— 取不到 pkt[10..15]（回显+公会号）"); return; }

        int number = ReadInt32At(req, 12);
        // 仅日志用：原版全函数不读 pkt[19..27]（P1-1 订正）；16B 原生请求根本没有这段 ⇒ 缺省空串。
        string memberName = req.Length >= 0x1C ? ReadCStr(req, 19, 9) : string.Empty;

        // 原版无 0 值特判：直接按序号扫内存表（含 Number==0 的边界），故这里也不加守卫。
        GuildRecord? guild = await ResolveGuildByNumberAsync(number, ct).ConfigureAwait(false);
        // ★2026-10-25（P1-1 修复）：[11]=v6 的判据只有「公会按序号命中」（伪码 0x140044260:55/149）。
        bool found = guild is not null;

        var numbers = new List<int>();
        if (guild is not null && guild.Union != 0)
        {
            GuildRecord? leader = await ResolveGuildByNumberAsync(guild.Union, ct).ConfigureAwait(false);
            if (leader is not null && leader.Union != 0)
            {
                numbers.Add(leader.Number);                                  // v22[0] = 首领自身
                foreach (int n in await CollectUnionMembersAsync(leader.Number, ct).ConfigureAwait(false))
                {
                    if (numbers.Count >= 5) break;                           // 原版 n5 >= 5 即 break
                    numbers.Add(n);
                }
            }
        }

        var rows = new List<GuildFrames.UnionInfoRow>(numbers.Count);
        foreach (int n in numbers)
        {
            GuildRecord? r = await ResolveGuildByNumberAsync(n, ct).ConfigureAwait(false);
            if (r is null) continue;   // 原版该号找不到 ⇒ 不写行（行数与收集数就会分叉，[10] vs [21]）
            rows.Add(new GuildFrames.UnionInfoRow((byte)r.Members.Count, r.Mark, r.Name));
        }

        bool rivalBackRef = false;
        if (guild is not null && guild.Rival != 0)
        {
            GuildRecord? rival = await ResolveGuildByNumberAsync(guild.Rival, ct).ConfigureAwait(false);
            rivalBackRef = rival is not null && rival.Rival != 0;
        }

        var frame = GuildFrames.BuildUnionInfoFrame(req, found, rivalBackRef, rows, numbers.Count);
        await connection.SendFrameAsDevsAsync(frame, 0xE0, 0x00, ct, tag7: 0xE9).ConfigureAwait(false);
        _log.Info($"[{Name}] op=233 guild#{number} found={found} rows={rows.Count} collected={numbers.Count} "
                  + $"rivalBackRef={rivalBackRef}（{frame.Length}B tag7=0xE9 已回请求方）");
    }

    // ------------------------------------------------- op 229 / 230 / 235：公会关系写支（2026-10-24 补）
    //
    // 三条支路的**门与前置的先后次序**逐条对齐审计 12 号文档 §二 B6（三支各不相同，故各测各的）：
    //   FUN_1400491E0（:45676）:45725-45728 —— 双方各跑一次 WZ_CS_CheckSiegeGuildList，任一非 0 ⇒ return 0x10；
    //   FUN_1400496A0（:45882）:45919-45922（清联盟）与 :46031-46034（清敌对）—— 各自一道同形门 ⇒ return 0x10；
    //   FUN_140049B20（:46083）:46141-46144 —— 前置成立后才跑门，任一非 0 ⇒ return 0x10。
    // ⚠ 门本身在 DB 出错时**放行**（FUN_140048B50 :45430-45443 两支都落 return 0）—— 见审计 §〇/§五 V1，
    //   本实现照抄（CheckSiegeGuildListAsync 三路归 0），不做"失败即拒"的加固。
    // 结果码只有三种：0（前置不满足 / SQL 失败）、1（成功）、0x10（攻城名单门拒）；
    // 分发器一律按 `result == 1` 决定是否跨 20 个服务器槽位广播，其余值只回请求方 ⇒ 回帧里的 result 字节
    // 就是这三个原始返回值（不做二次映射）。

    /// <summary>关系写支的执行计划 —— 由纯函数产出，可在 self-test 里逐条断言 SQL 形状/实参/结果码，不触库。</summary>
    internal sealed class RelationPlan
    {
        /// <summary>0 前置不满足 / 1 可写 / 0x10 攻城名单门拒（对齐原版的三个 return 值）。</summary>
        public byte Result;
        /// <summary>Result=0 时点名卡在哪道前置（仅日志用，不参与协议）。</summary>
        public string Deny = string.Empty;
        public List<(string Sql, object?[] Args)> Writes = new();
        /// <summary>成功落库后要同步的内存字段：<c>IsUnion=true</c> 写 <c>G_Union</c>，否则写 <c>G_Rival</c>。</summary>
        public List<(int Number, bool IsUnion, int Value)> MemoryUpdates = new();
        public bool Allowed => Result == 1;
    }

    /// <summary>opcode → 关系写支的原版函数（非关系 op 返回 null）。供自检断言"哪个 op 走哪个 sub"。</summary>
    internal static string? DescribeRelationOp(int op) => op switch
    {
        229 => "FUN_1400491E0（ds_all_functions.c:45676）结盟/宣战",
        230 => "FUN_1400496A0（:45882）退盟/停战",
        235 => "FUN_140049B20（:46083）联盟除名",
        _ => null,
    };

    /// <summary>取 4 字节小端整数；不足 4 字节返回 0（原版不判长度，本实现自加的保护，见各 op 的 too-short 早退）。</summary>
    internal static int ReadInt32At(byte[] b, int off) => off + 4 <= b.Length ? BitConverter.ToInt32(b, off) : 0;

    /// <summary>取 1 字节；越界返回 0。</summary>
    internal static byte ReadByteAt(byte[] b, int off) => off < b.Length ? b[off] : (byte)0;

    /// <summary>
    /// op 229 计划（<c>FUN_1400491E0</c>）：先双公会存在性（:45719-45724 ⇒ 0），
    /// 再**双方** CS 门（:45725-45728 ⇒ 0x10），最后才按 <c>type = pkt[0xe]</c> 分流（:45729-45732，非 1/2 ⇒ 0）。
    /// type=2 宣战（:45733-45760）：四条前置（双方都无敌对、双方都不是"别人联盟里的成员"）+ 两条互写 SQL；
    /// type=1 结盟（:45786-45842）：A 必须无联盟且无敌对，B 若已带成员则满编（≥4 个其它成员）⇒ 0。
    /// </summary>
    internal static RelationPlan PlanRelationWrite(GuildRecord? a, GuildRecord? b, int type,
                                                   bool gateA, bool gateB, IReadOnlyList<int> otherMembersOfB)
    {
        var p = new RelationPlan();
        if (a is null || b is null)
        {
            p.Deny = "公会序号在内存表（和 SQL 兜底）里找不到（:45719-45724 return 0）";
            return p;
        }
        if (gateA || gateB) { p.Result = 0x10; return p; }        // :45727 return 0x10

        if (type != 1 && type != 2)
        {
            p.Deny = "pkt[0xe] 既不是 1 也不是 2（:45729-45732 return 0）";
            return p;
        }

        if (type == 2)                                            // 宣战：互指 G_Rival
        {
            if (a.Rival != 0) { p.Deny = "A 已有敌对（:45733）"; return p; }
            if (b.Rival != 0) { p.Deny = "B 已有敌对（:45736）"; return p; }
            if (a.Union != 0 && a.Union != a.Number) { p.Deny = "A 是他盟成员（G_Union 不指向自身，:45739）"; return p; }
            if (b.Union != 0 && b.Union != b.Number) { p.Deny = "B 是他盟成员（G_Union 不指向自身，:45742）"; return p; }

            // "UPDATE Guild SET G_Rival=%d WHERE Number=%d"（:45746 实参 *puVar10,*puVar11 ⇒ 把 B 的敌对写成 A）
            p.Writes.Add(("UPDATE Guild SET G_Rival=? WHERE Number=?", new object?[] { a.Number, b.Number }));
            // 同形第二条（:45753 实参 *puVar11,*puVar10 ⇒ 把 A 的敌对写成 B）
            p.Writes.Add(("UPDATE Guild SET G_Rival=? WHERE Number=?", new object?[] { b.Number, a.Number }));
            p.MemoryUpdates.Add((b.Number, false, a.Number));     // puVar11[2] = *puVar10（:45752）
            p.MemoryUpdates.Add((a.Number, false, b.Number));     // puVar10[2] = *puVar11（:45758）
            p.Result = 1;
            return p;
        }

        // 结盟：B 当首领（G_Union 指向自身），A 指过去
        if (a.Union != 0) { p.Deny = "A 已在联盟里（:45786）"; return p; }
        if (a.Rival != 0) { p.Deny = "A 有敌对（:45789）"; return p; }
        // 原版只在 B.G_Union != 0 时扫描成员（:45794-45802），收集到第 4 个即停 ⇒ 4 < 计数 ⇒ return 0（:45825-45827）
        if (b.Union != 0 && otherMembersOfB.Count >= GuildRegistry.UnionScanLimit)
        {
            p.Deny = "B 的联盟已满（其它成员 ≥ 4，:45825 return 0）";
            return p;
        }

        // "UPDATE Guild SET G_Union=%d WHERE Number=%d"（:45830 实参 uVar6,uVar6 ⇒ 首领自指，先立帽子）
        p.Writes.Add(("UPDATE Guild SET G_Union=? WHERE Number=?", new object?[] { b.Number, b.Number }));
        // 同形第二条（:45837 实参 *puVar11,*puVar10 ⇒ A 指向 B）
        p.Writes.Add(("UPDATE Guild SET G_Union=? WHERE Number=?", new object?[] { b.Number, a.Number }));
        p.MemoryUpdates.Add((b.Number, true, b.Number));          // puVar11[1] = *puVar11（:45836）
        p.MemoryUpdates.Add((a.Number, true, b.Number));          // puVar10[1] = *puVar11（:45842）
        p.Result = 1;
        return p;
    }

    /// <summary>
    /// op 230 计划（<c>FUN_1400496A0</c>）：先查 self（:45910-45917 ⇒ 0），再按 <c>type = pkt[0xe]</c> 分流，
    /// 两条支各有一道 CS 门（:45919-45922 / :46031-46034 ⇒ 0x10）。
    /// type=1 退盟（:45923-46023）：首领自指者直接 return 0；找不到首领或首领 G_Union=0 ⇒ 0；
    /// 联盟只剩"首领 + 自己"⇒ 一条 <c>IN (?,?)</c> 清两行，否则只清自己那行。
    /// type=2 停战（:46028-46073）：按 <c>self.Rival</c> 找对手行，一条 <c>G_Rival=0 WHERE Number IN (?,?)</c> 清两行。
    /// </summary>
    internal static RelationPlan PlanClearRelation(GuildRecord? self, int type, bool gateSelf,
                                                   GuildRecord? partner, IReadOnlyList<int> otherMembers)
    {
        var p = new RelationPlan();
        if (self is null)
        {
            p.Deny = "pkt[0x10] 的公会序号在内存表（和 SQL 兜底）里找不到（:45912-45914 return 0）";
            return p;
        }

        if (type == 1)                                            // 退盟
        {
            if (gateSelf) { p.Result = 0x10; return p; }          // :45921 return 0x10
            if (self.Union == self.Number) { p.Deny = "自己是联盟首领（G_Union 指向自身，:45925 return 0）"; return p; }
            if (partner is null) { p.Deny = "G_Union 指向的首领行不存在（:45929-45931 return 0）"; return p; }
            if (partner.Union == 0) { p.Deny = "首领的 G_Union 已是 0（:45944-45946 return 0）"; return p; }

            if (otherMembers.Count == 1)                          // iVar12 == 2 ⇒ 只剩首领 + 自己
            {
                // "UPDATE Guild SET G_Union=0 WHERE Number IN (%d,%d)"（:45965-45967 实参 local_1f8[0]=首领, [1]=另一个成员）
                p.Writes.Add(("UPDATE Guild SET G_Union=0 WHERE Number IN (?,?)",
                              new object?[] { partner.Number, otherMembers[0] }));
                p.MemoryUpdates.Add((self.Number, true, 0));      // piVar8[1] = 0（:45972）
                p.MemoryUpdates.Add((partner.Number, true, 0));   // piVar11[1] = 0（:45973）
            }
            else                                                  // 还有别的成员 ⇒ 只清自己
            {
                // "UPDATE Guild SET G_Union=0 WHERE Number=%d"（:45997-45998 实参 iVar2 = self.Number）
                p.Writes.Add(("UPDATE Guild SET G_Union=0 WHERE Number=?", new object?[] { self.Number }));
                p.MemoryUpdates.Add((self.Number, true, 0));      // piVar8[1] = 0（:46003）
            }
            p.Result = 1;
            return p;
        }

        if (type != 2)
        {
            p.Deny = "pkt[0xe] 既不是 1 也不是 2（:46028-46030 return 0）";
            return p;
        }

        if (gateSelf) { p.Result = 0x10; return p; }              // :46032 return 0x10
        if (partner is null) { p.Deny = "G_Rival 指向的对手行不存在（:46036-46039 return 0）"; return p; }

        // "UPDATE Guild SET G_Rival=0 WHERE Number IN (%d,%d)"（:46044-46045）。
        // ⚠ 原版只传了**一个**实参 *piVar8 ⇒ 第二个 %d 读栈垃圾（取证事实，非推断）；
        //   内存侧却明写两行清零（piVar8[2]=0 :46050、piVar11[2]=0 :46051），意图就是清掉双方。
        //   本实现按语义补成两个参数化实参（self + 对手），属**有意漂移**，勿按伪码改回单个参数。
        p.Writes.Add(("UPDATE Guild SET G_Rival=0 WHERE Number IN (?,?)",
                      new object?[] { self.Number, partner.Number }));
        p.MemoryUpdates.Add((self.Number, false, 0));
        p.MemoryUpdates.Add((partner.Number, false, 0));
        p.Result = 1;
        return p;
    }

    /// <summary>
    /// op 235 计划（<c>FUN_140049B20</c>）：两条按**公会名**的查找（:46113-46136，字段 = 记录偏移 +0x11 即 G_Name），
    /// 前置 <c>member.G_Union == leader.Number &amp;&amp; leader.G_Union == leader.Number</c>（:46137-46140 ⇒ 0），
    /// 然后才跑双 CS 门（:46141-46144 ⇒ 0x10）。
    /// 联盟只剩"首领 + 该成员"⇒ <c>IN (?,?)</c> 清两行并清内存两行，否则只清成员那行（首领继续当首领）。
    /// </summary>
    internal static RelationPlan PlanLeaveUnion(GuildRecord? member, GuildRecord? leader,
                                                bool gateMember, bool gateLeader, IReadOnlyList<int> otherMembers)
    {
        var p = new RelationPlan();
        if (member is null || leader is null)
        {
            p.Deny = "两个公会名在内存表（和 SQL 兜底）里没都找到（:46113-46136 ⇒ 0）";
            return p;
        }
        if (member.Union != leader.Number) { p.Deny = "成员的 G_Union 不指向该首领（:46137 ⇒ 0）"; return p; }
        if (leader.Union != leader.Number) { p.Deny = "首领的 G_Union 不指向自身（:46138 ⇒ 0）"; return p; }

        if (gateMember || gateLeader) { p.Result = 0x10; return p; }   // :46141-46144

        if (otherMembers.Count == 1)                                   // iVar3 == 2 ⇒ 只有这一个成员
        {
            // "UPDATE Guild SET G_Union=0 WHERE Number IN (%d,%d)"（:46210 实参 uVar14=成员, uVar10=首领）
            p.Writes.Add(("UPDATE Guild SET G_Union=0 WHERE Number IN (?,?)",
                          new object?[] { member.Number, leader.Number }));
            p.MemoryUpdates.Add((member.Number, true, 0));              // puVar9[1] = 0（:46215）
            p.MemoryUpdates.Add((leader.Number, true, 0));              // puVar11[1] = 0（:46216）
        }
        else
        {
            // "UPDATE Guild SET G_Union=0 WHERE Number=%d"（:46163 实参 uVar14 = 成员 Number）
            p.Writes.Add(("UPDATE Guild SET G_Union=0 WHERE Number=?", new object?[] { member.Number }));
            p.MemoryUpdates.Add((member.Number, true, 0));              // puVar9[1] = 0（:46167）
        }
        p.Result = 1;
        return p;
    }

    /// <summary>
    /// op 229 落地（<c>case 0xE5 → FUN_1400491E0</c>，<c>ds_all_functions.c:45676-45878</c>）。
    /// 入参偏移：<c>type = pkt[0xe]</c>（1 结盟 / 2 宣战）、<c>A = pkt[0x10]</c>、<c>B = pkt[0x14]</c>（公会序号）。
    /// 恒回 48B（<c>[7]=0xE5</c>，<c>[16]=result</c>）；★ D-04（2026-11-04）成功支**先发 E7×2 + 416B E8，
    /// 再发结果帧**（原版帧序，实测 <c>build/ds-dyn-e1/cap-20261103-111949-e5-fixed/</c>）。
    ///
    /// <para>★ 那帧 416B **确实存在，勿再翻案**（订正单 3.15 与 37 号册 DS37-C1 都判它「系误判」，
    /// 两处均读错）：<c>ds_all_functions.c:45767</c>（宣战支）与 <c>:45857</c>（结盟支）各有一句
    /// <c>local_1c2 = 0xe0e800</c> —— 0xE8 藏在这个立即数里，按字面量搜 "0xE8" 搜不到。
    /// 以帧基址 <c>local_1c8</c> 为 [0] 起算，<c>local_1c2</c> 落在 [6..9]，小端展开
    /// ⇒ <c>[6]=00 [7]=E8 [8]=E0 [9]=00</c>；帧长 <c>local_1c7 = 0x1a0 = 416</c>，
    /// 由 <c>FUN_1400772f0</c> 发满 20 槽，<c>[10]</c>=origin（请求槽 1 / 其余 0）、
    /// <c>[12]</c>=公会数（宣战恒 2；结盟 <c>iVar3</c>，≤5）、<c>[16..]</c>=公会序号数组。
    /// 订正单 3.15 引的伪码是 <c>sub_140042ED0 case227</c>（另一族），且其主张只在「回帧是否走 20 槽广播」，
    /// 那一点已由下面的 <c>frameForOthers</c> 闭合。</para>
    ///
    /// <para>⚠ GS 侧白名单（<c>GameServerHost.GuildDataServer.cs:21</c>）认 E5/E6/E7/EB 但**不含 E8**
    /// ⇒ 本帧现在发出去会被 GS 丢掉。DS 侧不再以"零消费者"为由不发原版帧（原口径作废），
    /// GS 消费腿已登记 [跨服联动台账 §13.7](../../../文档/跨服联动缺陷台账_2026-10-26.md)。</para>
    /// </summary>
    private async Task RelationWriteAsync(byte[] req, ServerConnection connection, CancellationToken ct)
    {
        if (req.Length < 0x18) { _log.Warn($"[{Name}] op=229 too short ({req.Length} < 0x18) — 取不到 pkt[0x14]"); return; }
        int type = ReadByteAt(req, 0x0E);
        int numberA = ReadInt32At(req, 0x10);
        int numberB = ReadInt32At(req, 0x14);

        GuildRecord? a = await ResolveGuildByNumberAsync(numberA, ct).ConfigureAwait(false);
        GuildRecord? b = await ResolveGuildByNumberAsync(numberB, ct).ConfigureAwait(false);

        // 门：任一非 0 ⇒ 0x10，且不碰库。第二道只在第一道放行时才跑（原版 || 短路，:45726）。
        bool gateA = false, gateB = false;
        if (a is not null && b is not null)
        {
            gateA = await CheckSiegeGuildListAsync(a.Name, ct).ConfigureAwait(false) != 0;
            gateB = !gateA && await CheckSiegeGuildListAsync(b.Name, ct).ConfigureAwait(false) != 0;
        }

        // 结盟支的原版成员扫描：位置在 A 的两道前置**之后**（:45786-45792 先判 A，:45794 才扫描），
        // 且只在 b.G_Union != 0 时进行 ⇒ 这里连 a.Union/a.Rival 一起当扫描前置，避免兜底 SQL 白跑一趟。
        IReadOnlyList<int> members = Array.Empty<int>();
        if (a is not null && b is not null && !gateA && !gateB && type == 1
            && a.Union == 0 && a.Rival == 0 && b.Union != 0)
            members = await CollectUnionMembersAsync(b.Number, ct).ConfigureAwait(false);

        var plan = PlanRelationWrite(a, b, type, gateA, gateB, members);
        byte result = await ApplyAsync(plan, ct).ConfigureAwait(false);

        // D-04：成功支先广播 E7 快照 + E8 通知，再发 48B 结果帧（原版帧序）。
        if (result == 1 && a is not null && b is not null)
        {
            if (type == 1)
            {
                var notify = new List<int> { b.Number };
                notify.AddRange(await CollectUnionMembersAsync(b.Number, ct).ConfigureAwait(false));
                await SendRelationTailAsync(connection, 0x00, new[] { (b, (byte)1) }, notify, ct)
                    .ConfigureAwait(false);
            }
            else
            {
                await SendRelationTailAsync(connection, 0x00,
                    new[] { (a, (byte)2), (b, (byte)2) }, new[] { a.Number, b.Number }, ct)
                    .ConfigureAwait(false);
            }
        }

        var frameForRequester = GuildFrames.BuildRelationWriteFrame(req, result,
            result == 1 ? a?.Name : null, result == 1 ? b?.Name : null);
        var frameForOthers = result == 1 ? GuildFrames.BuildRelationWriteFrame(req, result, a?.Name, b?.Name, origin: false) : null;
        await SendGuildResultAsync(connection, frameForOthers, frameForRequester, 0xE5, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] op=229 relation type={type} A={numberA} B={numberB} result={result}"
                  + (result == 0 && plan.Deny.Length > 0 ? $"（{plan.Deny}）" : string.Empty)
                  + "（48B 成功广播到活动槽并按请求槽标 origin；失败只回请求方）");
    }

    /// <summary>
    /// op 230 落地（<c>case 0xE6 → FUN_1400496A0</c>，<c>ds_all_functions.c:45882-46079</c>）。
    /// 入参偏移：<c>type = pkt[0xe]</c>（1 退盟 / 2 停战）、<c>self = pkt[0x10]</c>（公会序号）。
    /// 恒回 28B（<c>[7]=0xE6</c>，<c>[16]=result</c>）；成功广播到活动槽并按请求槽标 origin。
    /// </summary>
    private async Task ClearRelationAsync(byte[] req, ServerConnection connection, CancellationToken ct)
    {
        if (req.Length < 0x18) { _log.Warn($"[{Name}] op=230 too short ({req.Length} < 0x18) — 取不到 pkt[0x14]"); return; }
        int type = ReadByteAt(req, 0x0E);
        int selfNumber = ReadInt32At(req, 0x10);

        GuildRecord? self = await ResolveGuildByNumberAsync(selfNumber, ct).ConfigureAwait(false);
        // 原版门只查 self 一方（:45919 / :46031 各一次 FUN_140048b50，实参都是 piVar8+0x11）
        bool gate = self is not null && await CheckSiegeGuildListAsync(self.Name, ct).ConfigureAwait(false) != 0;

        GuildRecord? partner = null;
        IReadOnlyList<int> others = Array.Empty<int>();
        if (self is not null && !gate)
        {
            if (type == 1 && self.Union != self.Number)
            {
                partner = await ResolveGuildByNumberAsync(self.Union, ct).ConfigureAwait(false);
                if (partner is not null && partner.Union != 0)
                    others = await CollectUnionMembersAsync(partner.Number, ct).ConfigureAwait(false);
            }
            else if (type == 2)
            {
                partner = await ResolveGuildByNumberAsync(self.Rival, ct).ConfigureAwait(false);
            }
        }

        var plan = PlanClearRelation(self, type, gate, partner, others);
        byte result = await ApplyAsync(plan, ct).ConfigureAwait(false);

        // D-04：成功支先广播 E7 快照 + E8 通知，再发 28B 结果帧。
        // 停战实测两支 E7 的 [12] 都归 0（关系已在内存里清零）；E8 名单=[自号,对方号]、支别常量 0x00。
        // 退盟按伪码给 1 帧 E7（首领侧）+ E8（[自号,对方号]，支别常量 0x10）；单行 UPDATE 变体未采过样，见总账。
        if (result == 1 && self is not null && partner is not null)
        {
            if (type == 1)
                await SendRelationTailAsync(connection, 0x10, new[] { (partner, (byte)1) },
                    new[] { self.Number, partner.Number }, ct).ConfigureAwait(false);
            else
                await SendRelationTailAsync(connection, 0x00,
                    new[] { (self, (byte)2), (partner, (byte)2) },
                    new[] { self.Number, partner.Number }, ct).ConfigureAwait(false);
        }

        var frameForRequester = GuildFrames.BuildClearRelationFrame(req, result, origin: true);
        var frameForOthers = result == 1 ? GuildFrames.BuildClearRelationFrame(req, result, origin: false) : null;
        await SendGuildResultAsync(connection, frameForOthers, frameForRequester, 0xE6, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] op=230 clear relation type={type} self={selfNumber}"
                  + (partner is not null ? $" partner={partner.Number}" : string.Empty)
                  + $" result={result}"
                  + (result == 0 && plan.Deny.Length > 0 ? $"（{plan.Deny}）" : string.Empty)
                  + "（28B 成功广播到活动槽并按请求槽标 origin；失败只回请求方）");
    }

    /// <summary>
    /// op 235 落地（<c>case 0xEB → FUN_140049B20</c>，<c>ds_all_functions.c:46083-46244</c>）。
    /// <b>首道前置是分发器给的</b>：<c>case 0xEB</c> 整段包在 <c>if (pkt[6] == 1)</c> 里
    /// （<c>:41823</c>）⇒ 不等 1 时**既不写库也不回包**（:41870 无 else 支），本实现照抄。
    /// 入参偏移：首领名 <c>pkt[0xd]</c>（9B，= 记录 +0x11 的 G_Name）、成员名 <c>pkt[0x16]</c>（9B）。
    /// 走支时恒回 34B（<c>[6]=0x01 [7]=0xEB</c>，<c>[15]=result</c>）；成功广播到活动槽并按请求槽标 origin。
    /// </summary>
    private async Task LeaveUnionAsync(byte[] req, ServerConnection connection, CancellationToken ct)
    {
        if (ReadByteAt(req, 0x06) != 1)
        {
            _log.Warn($"[{Name}] op=235 pkt[6]={ReadByteAt(req, 0x06)} ≠ 1 —— 原版 case 0xEB 整段跳过：不写库、不回包（:41823）");
            return;
        }
        if (req.Length < 0x1F) { _log.Warn($"[{Name}] op=235 too short ({req.Length} < 0x1f) — 取不到成员名 pkt[0x16]"); return; }

        string leaderName = ReadCStr(req, 0x0D, 9);
        string memberName = ReadCStr(req, 0x16, 9);

        GuildRecord? leader = await ResolveGuildByNameAsync(leaderName, ct).ConfigureAwait(false);
        GuildRecord? member = await ResolveGuildByNameAsync(memberName, ct).ConfigureAwait(false);

        // 前置在门**之前**（:46137-46140 return 0 ⇒ 不跑门）
        bool preOk = member is not null && leader is not null
                     && member.Union == leader.Number && leader.Union == leader.Number;

        bool gateMember = false, gateLeader = false;
        if (preOk)
        {
            // ⚠ :46141-46142 两次 FUN_140048b50 的实参被反编译丢空，只从伪码看不出谁先；
            //   按"双方各一道门"（审计 §二 B6）与 S12 EDSprotocol.cpp:2341-2348 的
            //   lpReqGuild/lpTargGuild 各调一次 IsCSGuild 的同语义实现，取成员→首领两查。
            gateMember = await CheckSiegeGuildListAsync(member!.Name, ct).ConfigureAwait(false) != 0;
            gateLeader = !gateMember && await CheckSiegeGuildListAsync(leader!.Name, ct).ConfigureAwait(false) != 0;
        }

        IReadOnlyList<int> others = Array.Empty<int>();
        if (preOk && !gateMember && !gateLeader)
            others = await CollectUnionMembersAsync(leader!.Number, ct).ConfigureAwait(false);

        var plan = PlanLeaveUnion(member, leader, gateMember, gateLeader, others);
        byte result = await ApplyAsync(plan, ct).ConfigureAwait(false);

        // D-04：成功支先 1 帧 E7（首领，除名后关系清零 ⇒ 实测 [12]=0）+ 1 帧 E8（[首领号,成员号]、0x10），
        // 再发 34B 结果帧。实测 build/ds-dyn-e1/20261103-112542-op235/frames/。
        if (result == 1 && leader is not null && member is not null)
            await SendRelationTailAsync(connection, 0x10, new[] { (leader, (byte)1) },
                new[] { leader.Number, member.Number }, ct).ConfigureAwait(false);

        var frameForRequester = GuildFrames.BuildLeaveUnionFrame(req, result, origin: true);
        var frameForOthers = result == 1 ? GuildFrames.BuildLeaveUnionFrame(req, result, origin: false) : null;
        await DispatchLeaveUnionFrameAsync(connection, frameForOthers, frameForRequester, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] op=235 union leave member='{memberName}' leader='{leaderName}' result={result}"
                  + (result == 0 && plan.Deny.Length > 0 ? $"（{plan.Deny}）" : string.Empty)
                  + "（34B 成功广播到活动槽并按请求槽标 origin；失败只回请求方）");
    }

    /// <summary>
    /// D-04 尾链：原版三支成功支都先广播 <b>428B <c>0xE7</c> 关系快照</b>（每个受影响公会一帧），
    /// 再广播 <b>416B <c>0xE8</c> 关系变更通知</b>，最后才发结果帧（实测帧序
    /// <c>build/ds-dyn-e1/20261103-112444-op230/frames/</c>＝E7·E7·E8·E6，
    /// <c>…112542-op235/frames/</c>＝E7·E8·EB，<c>cap-20261103-111949-e5-fixed/</c>＝E7·E7·E8·E5）。
    /// 快照的名单一律按**写库并同步内存之后**的现值重算（原版 <c>FUN_140044c60</c> 就是在内存更新之后调的，
    /// 所以停战/除名支发出来的 <c>[12]=0</c> 而不是旧关系）。
    /// </summary>
    private async Task SendRelationTailAsync(ServerConnection connection, byte legFlag,
        IReadOnlyList<(GuildRecord Guild, byte Type)> snapshots, IReadOnlyList<int> notifyNumbers,
        CancellationToken ct)
    {
        foreach (var (guild, type) in snapshots)
        {
            GuildRecord? current = await ResolveGuildByNumberAsync(guild.Number, ct).ConfigureAwait(false);
            if (current is null) continue;
            // 关系已清零 ⇒ 空名单（count=0），与原版「先清内存再扫描」同形。
            IReadOnlyList<int> numbers = Array.Empty<int>();
            if (type == 1 && current.Union != 0)
            {
                var list = new List<int> { current.Number };
                list.AddRange(await CollectUnionMembersAsync(current.Number, ct).ConfigureAwait(false));
                numbers = list;
            }
            else if (type == 2 && current.Rival != 0)
            {
                numbers = new[] { current.Rival };
            }
            await SendGuildResultAsync(connection,
                GuildFrames.BuildGuildRelationSnapshotFrame(current, type, numbers, origin: false),
                GuildFrames.BuildGuildRelationSnapshotFrame(current, type, numbers, origin: true),
                0xE7, ct).ConfigureAwait(false);
        }

        byte count = (byte)Math.Min(notifyNumbers.Count, 255);
        await SendGuildResultAsync(connection,
            GuildFrames.BuildRelationNotificationFrame(origin: false, legFlag, count, notifyNumbers),
            GuildFrames.BuildRelationNotificationFrame(origin: true, legFlag, count, notifyNumbers),
            0xE8, ct).ConfigureAwait(false);
    }

    private Task DispatchLeaveUnionFrameAsync(ServerConnection connection, byte[]? others, byte[] requester, CancellationToken ct)
    {
        if (others is not null && _taggedBroadcast is not null)
            return _taggedBroadcast(others, requester, 0xE0, 0x01, 0xEB, connection.Id, ct);
        return connection.SendFrameAsDevsAsync(requester, 0xE0, 0x01, ct, tag7: 0xEB);
    }

    /// <summary>执行计划：Result≠1 直接原样返回（不碰库）；写库失败 ⇒ 按原版落 0
    /// （SQL 失败支 <c>LAB_14004930f</c> / <c>:45974</c> 之后一律 <c>return 0</c>），成功才同步内存表。
    /// ⚠ 漂移：原版宣战支第一条 SQL 成功后就写内存 <c>puVar11[2]</c>（:45752），第二条失败会留下半边状态；
    /// 本实现要求两条都成功才同步，避免内存与库分叉（与 op49 删除顺序同一取向）。</summary>
    private async Task<byte> ApplyAsync(RelationPlan plan, CancellationToken ct)
    {
        if (plan.Result != 1) return plan.Result;
        if (!await ExecAsync(ct, plan.Writes.ToArray()).ConfigureAwait(false)) return 0;
        foreach (var (number, isUnion, value) in plan.MemoryUpdates)
            _guilds.SetRelation(number, isUnion, value);
        return 1;
    }

    /// <summary>公会序号 → 记录。内存表已装载走 <see cref="GuildRegistry.FindByNumber"/>；
    /// 未装载时按序号回查一行（原版只有内存向量一条路，SQL 兜底是我方加的）。
    /// 查询异常 ⇒ 按"找不到"处理（写支取保守侧；与 op49 存在性兜底 V2 的放行方向不同，此处误写代价更高）。</summary>
    private async Task<GuildRecord?> ResolveGuildByNumberAsync(int number, CancellationToken ct)
    {
        if (_guilds.Loaded) return _guilds.FindByNumber(number);
        return await LoadGuildAsync("SELECT G_Name, Number, G_Union, G_Rival, G_Master, G_Mark, G_Score, G_Type FROM Guild WHERE Number=?",
                                    AddIntArg, number, ct).ConfigureAwait(false);
    }

    /// <summary>公会名 → 记录（同上，兜底按 <c>G_Name=?</c> 回查）。</summary>
    private async Task<GuildRecord?> ResolveGuildByNameAsync(string name, CancellationToken ct)
    {
        if (_guilds.Loaded) return _guilds.TryGetGuild(name, out var g) ? g : null;
        return await LoadGuildAsync("SELECT G_Name, Number, G_Union, G_Rival, G_Master, G_Mark, G_Score, G_Type FROM Guild WHERE G_Name=?",
                                    AddStrArg, name, ct).ConfigureAwait(false);
    }

    private static void AddIntArg(DbCommand cmd, object v) => AddInt(cmd, Convert.ToInt32(v));
    private static void AddStrArg(DbCommand cmd, object v) => AddStr(cmd, (string)v);

    private async Task<GuildRecord?> LoadGuildAsync(string sql, Action<DbCommand, object> addArg,
                                                    object key, CancellationToken ct)
    {
        try
        {
            using var conn = _db.Create();
            using var cmd = (DbCommand)conn.CreateCommand();
            cmd.CommandText = sql;
            addArg(cmd, key);
            using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await reader.ReadAsync(ct).ConfigureAwait(false)) return null;
            return new GuildRecord
            {
                Name = reader.IsDBNull(0) ? string.Empty : (Convert.ToString(reader.GetValue(0)) ?? string.Empty),
                Number = reader.IsDBNull(1) ? 0 : Convert.ToInt32(reader.GetValue(1)),
                Union = reader.IsDBNull(2) ? 0 : Convert.ToInt32(reader.GetValue(2)),
                Rival = reader.IsDBNull(3) ? 0 : Convert.ToInt32(reader.GetValue(3)),
                Master = reader.IsDBNull(4) ? string.Empty : Convert.ToString(reader.GetValue(4)) ?? string.Empty,
                Mark = reader.IsDBNull(5) ? new byte[32] : (byte[])reader.GetValue(5),
                Score = reader.IsDBNull(6) ? 0 : Convert.ToInt32(reader.GetValue(6)),
                Type = reader.IsDBNull(7) ? 0 : Convert.ToInt32(reader.GetValue(7)),
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] 公会单行兜底查询失败 → 按不存在处理: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 按成员名回查 <c>GuildMember</c> 一行（op53 的成员→公会反查用）。
    ///
    /// <para>⚠ <b>这是有意漂移</b>：原版 <c>case 51</c> 只扫内存表（<c>sub_140048A20</c> 找"哪个公会有这个成员名"、
    /// <c>sub_140048AD0</c> 取 20B 成员槽），**从不查库**。本实现的 <see cref="GuildRegistry"/> 只暴露
    /// <c>HasMember</c> / <c>TryGetGuild</c>，没有"成员名 → (公会名, 等级, 状态)"的入口，
    /// 而本轮纪律不允许改注册表所在的文件 ⇒ 用等价 SQL 取同一份信息（内存表装载时两者同源）。
    /// 查询失败按"找不到"处理（原版该支不回包，取保守侧）。</para>
    /// </summary>
    private async Task<GuildMemberRecord?> LoadMemberRowAsync(string name, CancellationToken ct)
    {
        try
        {
            using var conn = _db.Create();
            using var cmd = (DbCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT G_Name, G_Level, G_Status FROM GuildMember WHERE Name=?";
            AddStr(cmd, name);
            using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await reader.ReadAsync(ct).ConfigureAwait(false)) return null;
            return new GuildMemberRecord
            {
                Name = name,
                GuildName = reader.IsDBNull(0) ? string.Empty : (Convert.ToString(reader.GetValue(0)) ?? string.Empty),
                Level = reader.IsDBNull(1) ? (byte)0 : (byte)Convert.ToInt32(reader.GetValue(1)),
                Status = reader.IsDBNull(2) ? (byte)0 : (byte)Convert.ToInt32(reader.GetValue(2)),
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] op=53 成员行兜底查询失败 → 按找不到处理: {ex.Message}");
            return null;
        }
    }

    /// <summary>联盟成员收集（排除首领自身）。内存表走原版同款向量扫描；未装载时用等价的 SQL 侧扫描
    /// （<c>G_Union=? AND Number&lt;?</c>）——⚠ 原版此处**从不查库**，该 SQL 是我为装载失败路径写的等价物，
    /// 不是伪码取证；上限同为 4（原版 <c>4 &lt; 计数</c> 即停）。</summary>
    private async Task<IReadOnlyList<int>> CollectUnionMembersAsync(int leaderNumber, CancellationToken ct)
    {
        if (_guilds.Loaded) return _guilds.CollectUnionMembers(leaderNumber);
        try
        {
            using var conn = _db.Create();
            using var cmd = (DbCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT Number FROM Guild WHERE G_Union=? AND Number<>?";
            AddInt(cmd, leaderNumber);
            AddInt(cmd, leaderNumber);
            var list = new List<int>();
            using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (list.Count < GuildRegistry.UnionScanLimit && await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                if (!reader.IsDBNull(0)) list.Add(Convert.ToInt32(reader.GetValue(0)));
            }
            return list;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] 联盟成员扫描失败 → 按无其它成员处理: {ex.Message}");
            return Array.Empty<int>();
        }
    }

    // ------------------------------------------------- 工具

    /// <summary>读零结尾串，最多 11 字节（Guild/GuildMember 的名字列宽惯例）。</summary>
    private static string ReadCStr(byte[] b, int off) => ReadCStr(b, off, 11);

    /// <summary>按 <paramref name="max"/> 上限读零结尾串（关系支的两个公会名字段用 9 = 记录 +0x11 起的 8+1 字节槽）。
    /// internal 是为了能在 <c>SelfTest.BatchL</c> 里直接断言偏移，无其它调用面差异。</summary>
    internal static string ReadCStr(byte[] b, int off, int max)
    {
        if (off >= b.Length) return string.Empty;
        int n = 0;
        while (n < max && off + n < b.Length && b[off + n] != 0) n++;
        GbkInit.Ensure();
        return System.Text.Encoding.GetEncoding("GBK").GetString(b, off, n);
    }

    private static byte[] ReadCStrBytes(byte[] b, int off)
    {
        if (off >= b.Length) return Array.Empty<byte>();
        int n = 0;
        while (off + n < b.Length && b[off + n] != 0) n++;
        var r = new byte[n];
        Array.Copy(b, off, r, 0, n);
        return r;
    }

    /// <summary>按顺序执行若干参数化语句；任一失败只记日志、不抛（单帧错误不得断链）。
    /// 返回 <c>true</c> 仅当全部语句执行无异常（调用方用它决定成功码/是否改内存）。</summary>
    private async Task<bool> ExecAsync(CancellationToken ct, params (string Sql, object?[] Args)[] stmts)
    {
        try
        {
            using var conn = _db.Create();
            foreach (var (sql, args) in stmts)
            {
                using var cmd = (DbCommand)conn.CreateCommand();
                cmd.CommandText = sql;
                foreach (var a in args)
                {
                    var p = new OdbcParameter("?", a ?? DBNull.Value);
                    if (a is byte[] vb) { p.OdbcType = OdbcType.VarBinary; p.Size = vb.Length; }
                    cmd.Parameters.Add(p);
                }
                int rows = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                _log.Info($"[{Name}] rows={rows} sql={sql}");
            }
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
            return false;
        }
    }
}
