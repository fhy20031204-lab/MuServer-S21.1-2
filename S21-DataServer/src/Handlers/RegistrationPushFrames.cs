using System.Buffers.Binary;
using System.Data;
using System.Data.Common;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// 注册后 DS→GS 主动推送三连帧(实装 2026-09-06)。
/// IDA 证据链: head 0x00 case → sub_14001F010(a1=会话槽指针, a2=连接序号)。
///
/// <para><b>★ 2026-10-25（P2-1 取证）<c>sub_14001F010</c> 的<b>全部</b>发送点 = 4 个，一个不多：</b></para>
/// <list type="number">
///   <item>16B ACK —— <c>sub_1400772F0(槽+6, &amp;n56, n16)</c>，n16=16（伪码 :42/:94）；
///     [0]=0x38 [1..4]=16 [5]=0xF9 [6]=0 [8]=0x00(head) [10]=1 [11]=栈垃圾 [12..15]=ItemCount
///     （<c>sub_14007ACC0(v7,&amp;v22,4,…)</c> 把 SELECT 的 ItemCount 取进 v22）。</item>
///   <item>0xF2/0x00 112B —— :121（<c>n15859712=0x00F20000</c>）。<b>载荷来源</b>：
///     [16..23]=<c>qword_1401B6778</c>（低 4B=WeeklyResetDate）、[24..39/40..55/56..71/72..87/88..103]
///     =<c>xmmword_1401B6610/6620/6630/6640/6650</c>（MonsterSoulLevel1..5 各 16B）、[104]=0。</item>
///   <item>0xF3/0x00 32B —— :129（<c>15925248=0x00F30000</c>，<c>n32=32</c>），复用 ACK 那块栈缓冲。
///     <b>载荷来源</b>：<c>n51=(int)::n51</c>（全局 <c>n51</c> → [16..19]=WeeklyResetDate，[20..23]=0）、
///     <c>n63=dword_1401B65CC</c>+<c>BYTE4(n63)=3</c>（→ [24..27]=MainAttribute、[28]=3）。</item>
///   <item>0x90/0x02 40B —— :130 <c>sub_140012610(&amp;qword_1400B21E0, v2, 0)</c>；该函数
///     <c>n9437186=0x00900002</c>、<c>n40=40</c>，<b>载荷来源</b> a1+32→[10..13] BattlePassID、
///     a1+72→[14..21] StartDate、a1+112→[22..29] EndDate、第三实参→[30..33] 事件号；
///     <c>a2==-1</c> 才是 20 槽广播，注册传的是槽号 ⇒ **只发注册的那条连接**。</item>
/// </list>
/// <para><b>⇒ 0x05/0x01(32B) 与 0xF8/0x3A(112B) <b>不在此链上</b></b>（文档 24 §五 P2-1 的断言已推翻，
/// 详见本文件 <c>P2-1 取证结论</c> 段）。</para>
///
/// <para><b>补齐细节</b>：0xF2 与 sub_140058A00（广播路径）同布局，数据源
/// MonsterSoulConverterWeeklyInfo 单行、调度器 sub_140057CB0 每 10s 维护（周几取 ini
/// <c>MonsterSoulConverterDayOfWeekly</c>）；0xF3 与 sub_14004F110 同布局，数据源
/// ImperialGuardianRenewalWeeklyInfo，[28] 注册场景=3（广播路径 1=init/2=newday）；
/// 0x90 数据源 = 调度器 sub_140010DB0 维护的运行时状态（见 <see cref="BattlePassSchedule"/>），
/// 无激活季回退观测空闲态。表缺失/查询失败时回退 = 原版 fresh-init 态：
/// 日期 0、任务 5×16B 全 FF(-1)、IG 属性 1。</para>
/// </summary>
internal static class RegistrationPushFrames
{
    /// <summary>读 GameServerInfo ItemCount(注册 ACK [12..15])。缺行先补 INSERT(Number=0),失败返回 0。</summary>
    public static async Task<int> ReadItemCountAsync(IDbConnectionFactory db, CancellationToken cancellationToken)
    {
        try
        {
            using var conn = db.Create();
            using var chk = (DbCommand)conn.CreateCommand();
            chk.CommandText = "SELECT ItemCount FROM GameServerInfo WHERE Number=0";
            using (var rdr = await chk.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                if (await rdr.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    return rdr.IsDBNull(0) ? 0 : Convert.ToInt32(rdr.GetValue(0));
                }
            }
            using var ins = (DbCommand)conn.CreateCommand();
            ins.CommandText = "INSERT INTO GameServerInfo (Number,ItemCount,ZenCount,AceItemCount) VALUES (0,0,0,0)";
            await ins.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            return 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return 0;
        }
    }

    // ══════════════════════════════════════════════════════════════════════════════════
    // P2-1 取证结论（2026-10-25）：**推翻「注册后两记无请求主动推送」的文档断言 ⇒ 不接线。**
    //
    // 文档 24 §五 P2-1 称「原版注册后另发 0x05/01(32B) + 0xF8/3A(112B)，GS 并未请求，交付态丢了」。
    // 一手伪码 + 抓包双向复核，结论相反：这两帧**都不在注册链上**，而且**都已由别的生产支实装**。
    //
    //  ① 0x05/01 32B = **0x05/0x00（开仓）请求的应答**，不是推送。
    //     分发器 sub_1400296E0 `case 5:` → `n64 = *(BYTE*)(pkt+6)`（sub）→ `if (!n64) sub_140066F60(...)`
    //     （shard_000.json 行 609-614）。sub_140066F60 只在「行探测无行 ⇒ INSERT + Items=0xFF」支尾
    //     `n327681 = 327681`（0x00050001 ⇒ [6]=0x01 [8]=0x05）、`n32 = 32` 后发包（行 183-187）。
    //     载荷：[10..11]=req[10..11]、[12..22]=req[12..22]、[24..31]=req[32..39]（AccountIndex i64），
    //     **[23] 是未初始化栈字节**。
    //     实装位置：Handlers/WarehouseHandler.cs:136-144（注释已引 local_1802=0x50001）。
    //     ⇒ 旧实现 BuildWarehouseOpenFrame(account) 把 [10..21] 填 account 的 hex 文本、
    //       [22..23] 写死 "38 02"，是对该帧的**误读**（"38 02" 实为 req[22] 与栈垃圾），故删除。
    //  ② 0xF8/3A 112B = **0xF8/0x38（胜方战盟落库）的广播中继**，不是推送。
    //     分发器 `case 0x38:` → sub_140009BB0（行 5482-5483）；函数尾 `n16252986 = 16252986`
    //     （0x00F8003A ⇒ [6]=0x3A [8]=0xF8）、`n112 = 112`、v21→[10]=count，随后遍历 20 槽按
    //     `*(WORD*)(槽+110) == *(WORD*)(req+12)` 广播（行 92-125）。
    //     实装位置：Handlers/CArcaBattleF8Handlers.cs:377,424-438（CArcaWinGuildInsertHandler）。
    //  ③ 抓包佐证（S21/_s21_re/live_test/取证样本/关键帧_2026-09-11.txt）：
    //     0xF8/3A 两侧都在（ORIG [11]=0x40=未初始化栈，MIRROR 0x00）；0x05/01 **只有 MIRROR 侧**——
    //     因为原版那台库已建行、走 6040B 读支，而镜像库是空库、命中 INSERT 建行支才回 32B ack。
    //     若两者真是注册推送，两侧必须同时出现、且与库状态无关 ⇒ 文档断言不成立。
    //  ④ sub_14001F010 全文只有 4 个发送点（16B ACK / 0xF2 / 0xF3 / 0x90，见类注释），
    //     没有任何 0x05/01 或 0xF8/3A 的帧头写入。
    // ══════════════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 按原版 <c>sub_14001F010</c> 的发送顺序产出推送帧（**不含** 16B ACK —— ACK 由
    /// <see cref="RegistrationHandler"/> 先单独发）。顺序 = 0xF2/0x00(112B) → 0xF3/0x00(32B)
    /// → 0x90/0x02(40B)。
    ///
    /// <para><b>为什么拆成「先产 List、再按序写流」（P2-4，2026-10-25）</b>：台架要能**不连真网**断言
    /// 推送序列与顺序；生产支与台架共用本方法的返回值 ⇒ 断言的对象就是真正上线的对象，
    /// 不再出现「bench 断言 A 形态、生产跑 B 形态」的盲区。返回的 <c>BattlePass</c> 供调用方打日志。</para>
    /// </summary>
    public static async Task<(List<byte[]> Frames, BattlePassState BattlePass)> BuildPushSequenceAsync(
        IDbConnectionFactory db, ServerLog log, BattlePassSchedule schedule, CancellationToken cancellationToken)
    {
        var frames = new List<byte[]>(3);
        frames.Add(BuildMonsterSoulFrame(await ReadMonsterSoulAsync(db, log, cancellationToken).ConfigureAwait(false)));
        frames.Add(BuildGuardianFrame(await ReadGuardianAsync(db, log, cancellationToken).ConfigureAwait(false)));
        // 注册场景事件号 a3=0（原版 sub_140012610 第三实参）。
        BattlePassState bp = schedule.Resolve(DateTime.Now) with { EventNumber = 0 };
        frames.Add(BuildBattlePassFrame(bp));
        return (frames, bp);
    }

    /// <summary>按序把已组装好的帧写进同一条连接流。帧头已是绝对偏移自洽形态，这里**不重写**任何字节。</summary>
    public static async Task WriteSequenceAsync(ServerConnection connection, IReadOnlyList<byte[]> frames,
                                                CancellationToken cancellationToken)
    {
        var stream = connection.Client.GetStream();
        foreach (byte[] frame in frames)
        {
            await stream.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
        }
    }

    // ---------- 0xF2 MonsterSoulConverter ----------

    private static async Task<(long ResetDate, byte[][] Missions)> ReadMonsterSoulAsync(IDbConnectionFactory db, ServerLog log, CancellationToken cancellationToken)
    {
        try
        {
            using var conn = db.Create();
            using var cmd = (DbCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT TOP 1 WeeklyResetDate, MonsterSoulLevel1, MonsterSoulLevel2, MonsterSoulLevel3, MonsterSoulLevel4, MonsterSoulLevel5 FROM MonsterSoulConverterWeeklyInfo";
            using var rdr = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await rdr.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                long date = rdr.IsDBNull(0) ? 0 : Convert.ToInt64(rdr.GetValue(0));
                var missions = new byte[5][];
                for (int i = 0; i < 5; i++) missions[i] = ReadBlob16(rdr, i + 1);
                return (date, missions);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.Warn($"[PushFrames] MonsterSoulConverterWeeklyInfo read failed: {ex.Message}");
        }
        return (0, AllMinusOne());
    }

    private static byte[] BuildMonsterSoulFrame((long ResetDate, byte[][] Missions) msc)
    {
        var body = new byte[102]; // 帧 [10..111]
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(6, 4), (uint)msc.ResetDate); // 帧[16..19]
        for (int i = 0; i < 5; i++)
        {
            msc.Missions[i].AsSpan(0, 16).CopyTo(body.AsSpan(14 + 16 * i, 16)); // 帧[24+16i..]
        }
        // body[94]=帧[104] restore 标志=0;垃圾区置 0
        return DataProtocol.BuildDevsResponse(0xF2, 0x00, body);
    }

    // ---------- 0xF3 ImperialGuardianRenewal ----------

    private static async Task<(long ResetDate, int MainAttribute)> ReadGuardianAsync(IDbConnectionFactory db, ServerLog log, CancellationToken cancellationToken)
    {
        try
        {
            using var conn = db.Create();
            using var cmd = (DbCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT TOP 1 WeeklyResetDate, MainAttribute FROM ImperialGuardianRenewalWeeklyInfo";
            using var rdr = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await rdr.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                long date = rdr.IsDBNull(0) ? 0 : Convert.ToInt64(rdr.GetValue(0));
                int attr = rdr.IsDBNull(1) ? 1 : Convert.ToInt32(rdr.GetValue(1));
                return (date, attr);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.Warn($"[PushFrames] ImperialGuardianRenewalWeeklyInfo read failed: {ex.Message}");
        }
        return (0, 1); // 原版 fresh-init: dword_1401B65CC=1
    }

    private static byte[] BuildGuardianFrame((long ResetDate, int MainAttribute) ig)
    {
        var body = new byte[22]; // 帧 [10..31]
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(6, 4), (uint)ig.ResetDate); // 帧[16..19]
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(14, 4), ig.MainAttribute);    // 帧[24..27]
        body[18] = 3; // 帧[28] 注册场景状态
        return DataProtocol.BuildDevsResponse(0xF3, 0x00, body);
    }

    // ---------- 0x90/0x02 BattlePass ----------

    /// <summary>
    /// 40B 0x90/0x02 BattlePass 注册推送。字段布局按实测抓包逐字节核对
    /// （DS→GS 帧 <c>38 28 00 00 00 F9 02 00 90 00 | e7 42 ff ff ff ff 00 00 …</c>）：
    /// <code>
    /// body[0..3]   = 帧[10..13] = BattlePassID（u32）
    /// body[4..11]  = 帧[14..21] = StartDate（u64，Unix 秒）
    /// body[12..19] = 帧[22..29] = EndDate（u64，Unix 秒）
    /// body[20..23] = 帧[30..33] = 事件号（注册=0 / 开季=1 / 无激活季=2）
    /// body[24..29] = 帧[34..39] = 垃圾区，置 0
    /// </code>
    /// ⚠ 旧实现把 StartDate 只写 2 字节、EndDate/事件号恒 0 —— 激活季时 GS 会收到不完整状态。
    /// </summary>
    internal static byte[] BuildBattlePassFrame(BattlePassState state)
    {
        var body = new byte[30]; // 帧 [10..39]
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(0, 4), state.Id);             // 帧[10..13]
        BinaryPrimitives.WriteUInt64LittleEndian(body.AsSpan(4, 8), state.StartDate);      // 帧[14..21]
        BinaryPrimitives.WriteUInt64LittleEndian(body.AsSpan(12, 8), state.EndDate);       // 帧[22..29]
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(20, 4), state.EventNumber);   // 帧[30..33]
        return DataProtocol.BuildDevsResponse(0x90, 0x02, body);
    }

    // ---------- 辅助 ----------

    private static byte[] ReadBlob16(IDataReader rdr, int ordinal)
    {
        var blob = new byte[16];
        if (!rdr.IsDBNull(ordinal))
        {
            var raw = rdr.GetValue(ordinal) as byte[];
            if (raw is not null) raw.AsSpan(0, Math.Min(16, raw.Length)).CopyTo(blob);
        }
        return blob;
    }

    private static byte[][] AllMinusOne()
    {
        var missions = new byte[5][];
        for (int i = 0; i < 5; i++)
        {
            missions[i] = new byte[16];
            for (int k = 0; k < 4; k++) BinaryPrimitives.WriteInt32LittleEndian(missions[i].AsSpan(4 * k, 4), -1);
        }
        return missions;
    }
}
