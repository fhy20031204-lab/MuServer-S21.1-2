using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CGenericStub — head 级兜底桩（当前注册：<c>0xFE</c>，DataServerHost.cs:387）。
///
/// <para><b>一、取证结论（2026-10-25 W 轮）：head 0xFE 原版只有 3 个真实分支，其余 sub 是字面量 no-op，
/// 故 head 级兜底对 subs∈{0x03..0xFF} <b>等价原版</b>。</b></para>
///
/// <para>证据链：
/// ① 分发器 <c>sub_1400296E0</c> case 0xFE 实体在 <c>dump\DataServerU.exe</c> 的
/// <b>0x14003289A-0x1400329D6</b>（IDA/Ghidra 伪码：<c>.ida-mcp</c> 分发器体 case 0xFE 段 / ds_pseudo 同段）：
/// <code>
/// 0x14003289A  movzx ecx, byte [rsi+6]        ; sub
/// 0x14003289E  test ecx,ecx
/// 0x1400328A0  je   0x1400328F4               ; sub == 0x00 → RestoreOffline upsert（SELECT→INSERT/UPDATE）
/// 0x1400328A2  sub  ecx,r15d                  ; sub - 1
/// 0x1400328A5  je   0x1400328E0               ; sub == 0x01 → call 0x140063C50（过期清理+列表下发+Status 归零）
/// 0x1400328A7  cmp  ecx,r15d                  ; (sub-1) == 1 → sub == 0x02
/// 0x1400328AA  jne  0x1400329EF               ; ★ 其余一切 sub → mov eax,1; ret（无 SQL、无回帧）
/// 0x1400328B0  ...                            ; sub == 0x02 → DELETE RestoreOffline WHERE Account=req[10..]
/// </code>
/// ⇒ 三个真实分支 = <b>0x00 / 0x01 / 0x02</b>，全部已在宿主按<b>精确键</b>注册：
/// 0xFE/00 = <c>CLoginNotifyHandler(0xFE,0x00)</c>（DataServerHost.cs:579）、
/// 0xFE/01 = <c>CRestoreOfflineListHandler</c>（:582 → 原版 <c>sub_140063C50</c>）、
/// 0xFE/02 = <c>CLoginNotifyHandler(0xFE,0x02)</c>（:578）。
/// ⇒ 落到 head 级桩上的只可能是 sub ∉ {0,1,2}，而原版对这类包就是
/// <c>case 0xFE</c> 尾部那条 <c>jne 0x1400329EF</c>（= <c>if (*(BYTE*)(v3+6) != 2) return 1;</c>）：
/// 不碰 SQL、不进表、不发帧。<b>head 级兜底因此与原版字节等价</b>，无需在宿主改注册面。</para>
///
/// <para>② 旧注释“S_QueryManager__State___s___D 通用 stub（759 字节）”是
/// <c>ds_dispatcher_profile.tsv</c> 的行 <c>"0xfe" "-" "0x140061E40" "759"</c> 的<b>名字错挂</b>：
/// 759 字节的那个目标是 <c>sub_140061E40</c> = <b>SQL 执行器</b>（vsprintf 拼串 → SQLExecDirectA →
/// SQLRowCount/DescribeCol/BindCol），被 case 0xFE 的三个分支直接调用，不是 head 处理器本身。
/// 同理“0xfe 只调 SQL 执行器”这句也不完整：sub 0x01 走的是 <c>sub_140063C50</c>（经由它再调 SQL 执行器 +
/// <c>sub_1400772F0</c> 发 0x00FE0001 帧），只是 profile 只收分发器体内的直接 call，故未列出。</para>
///
/// <para>③ 三个真实分支的职责（供宿主/日志对照，主侧均已实装，本文件不重复实现）：
/// 0x00 = 按 Account(req[16..]) 查 RestoreOffline，无行或 SQLFetch==100(SQL_NO_DATA) ⇒
/// INSERT(Type=req[10],ServerCode=req[12..15],Account,Name=req[27..],Status=1,PShopText='None',Data=getdate())，
/// 否则 UPDATE SET Type/ServerCode/Status=1/Name/PShopText='None'/Data=getdate() WHERE Account；
/// 0x01 = <c>sub_140063C50</c>：DELETE 过期行（GETDATE() &gt; DATEADD(ss,RestoreDay/Hour/Minute,Data)）→
/// SELECT * WHERE ServerCode=req[12..15] → 逐行取 Status/Account/Name/Type 组 23B 记录（Status=0 跳过、
/// 名字去重）→ 12B 头 + 23B×N 的 0x00FE0001 帧下发 → UPDATE SET Status=0 WHERE ServerCode；
/// 0x02 = DELETE RestoreOffline WHERE Account = <b>req[10..]</b>（注意该支 payload 直读 +10，无 Type/ServerCode 前缀）。</para>
///
/// <para><b>二、行为</b>：sub ∉ {0,1,2} ⇒ 只记日志、不回包（与原版 <c>return 1</c> 等价）。
/// sub ∈ {0,1,2} 而落到本桩 ⇒ 精确键路由异常，打 WARN（原版这三支有 SQL / 有回帧，不能静默）。</para>
///
/// <para>⚠ 剩余的“未取证”只有一条：case 0xFE 分支之外，分发器 <c>case 0xFF</c>
/// （0x1400329D6：sub==0xFE 或 0xFF 时 <c>_InterlockedIncrement64</c> 计数）与本 head 无关，未展开。</para>
/// </summary>
internal sealed class CGenericStubHandler : IDataHandler
{
    /// <summary>0xFE 原版真实分支上界：sub ≤ 0x02 有真实职责（0/1/2）。</summary>
    internal const byte FeLastRealSub = 0x02;

    private readonly byte _head;
    public byte Head => _head;
    public byte? SubHead => null;  // head级通配（精确键优先命中）
    public string Name => "CGenericStub(0x" + _head.ToString("X2") + "/*)";

    private readonly ServerLog _log;
    private readonly DataServerOptions _options;

    public CGenericStubHandler(byte head, ServerLog log, DataServerOptions options)
    {
        _head = head;
        _log = log;
        _options = options;
    }

    /// <summary>
    /// 0xFE 的 sub 是否有真实职责（带 SQL / 带发送）。
    /// 定案依据：0x14003289A-0x1400328AA（见类头 ①）——只有 0x00/0x01/0x02 有分支体，其余直返 1。
    /// </summary>
    internal static bool FeHasRealDuty(byte sub) => sub <= FeLastRealSub;

    /// <summary>0xFE 各 sub 的原版语义（WARN 用；0x03..0xFF 为 no-op）。</summary>
    internal static string FeOriginalSemantics(byte sub) => sub switch
    {
        0x00 => "RestoreOffline upsert（SELECT/INSERT/UPDATE，sub_140061E40）",
        0x01 => "RestoreOffline 过期清理 + 按 ServerCode 列表下发 0x00FE0001 + Status 归零（sub_140063C50）",
        0x02 => "DELETE RestoreOffline WHERE Account=req[10..]（sub_140061E40）",
        _ => "no-op（原版 case 0xFE 尾部 if (sub != 2) return 1；零 SQL、零回帧）",
    };

    public Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        byte sub = obs.SubHead ?? 0xFF;

        if (_head == 0xFE && FeHasRealDuty(sub))
        {
            // 原版这三支有 SQL/发送，落到 head 级兜底说明精确键路由没接上 —— 不能静默。
            _log.Warn($"[{Name}] conn={connection.Id} sub=0x{sub:X2} size={obs.Size} " +
                      $"精确键未命中而落到 head 级兜底；原版语义 = {FeOriginalSemantics(sub)}（本桩不执行，需宿主精确键）");
            return Task.CompletedTask;
        }

        // 其余 sub：原版 case 0xFE 尾部直返 1（no-op）⇒ 本桩只记日志，行为等价。
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{sub:X2} size={obs.Size} " +
                  $"(head 级兜底 = 原版 no-op，等价；见 CGenericStubHandler 类头 0x1400328AA)");
        return Task.CompletedTask;
    }
}
