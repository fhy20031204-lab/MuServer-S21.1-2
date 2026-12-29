using System.Buffers.Binary;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// 0xE0 公会族的**回帧构造器**（纯函数，可在 self-test 里逐字节断言）。
///
/// <para>帧头统一 <c>38 · len(u32) · F9 · 00 · opcode · E0 · 00</c>；
/// 即 <see cref="ServerConnection.SendFrameAsDevsAsync"/> 的 <c>head=0xE0, sub=0x00, tag7=opcode</c>。</para>
///
/// <para><b>偏移来源</b>（IDA 局部变量 = 相对帧基址 <c>0x78/0x48/0xb8</c> 的负偏移）：
/// op48 = <c>FUN_140043d90</c>（72B，<c>local_78</c> 基址）；
/// op49 = <c>FUN_140044050</c>（34B，<c>local_48</c> 基址）；
/// op50 = 分发器 <c>case 0x32</c> 内联（36B，<c>local_b8</c> 基址）；
/// op229/230/235 = 分发器 <c>case 0xE5 / 0xE6 / 0xEB</c> 内联（48B 基址 <c>local_88</c> /
/// 28B、34B 基址 <c>local_b8</c>）。
/// 每个 <c>local_XX</c> 的帧内偏移 = <c>基址 - XX</c>，见各字段旁注。</para>
///
/// <para><b>2026-10-24 P1-1 补齐的分支</b>（都在 <c>sub_140042ED0</c> 体内，帧基址一律是
/// <c>[rbp-59h]</c>（变量 <c>n56</c>）或 <c>[rbp-29h]</c>（变量 <c>n56_1</c>）：
/// op51 <c>case 49</c>（34B）· op55 <c>case 53</c>（24B）· op56 <c>case 54</c>（79B，
/// 基址换成 <c>n56_1</c>）· op225 <c>case 223</c>（38B）· op226 <c>case 224</c>（26B）·
/// op80 <c>case 78</c> 与 op81 <c>case 79</c>（各 88B，基址 <c>n56_1</c>）·
/// op53 <c>case 51 → FUN_1400444b0</c>（34B，帧基址 <c>[rbp-38h]</c>）·
/// op233 <c>case 231 → FUN_140044260</c>（24B + 42B×N，<c>malloc</c> 出来的堆缓冲）。</para>
/// </summary>
internal static class GuildFrames
{
    internal const int CreateSize = 0x48;     // 72
    internal const int DeleteSize = 0x22;     // 34
    internal const int AddMemberSize = 0x24;  // 36
    internal const int Broadcast31Size = 31;  // op2 服务器信息广播
    internal const int GuildSnapshotBaseSize = 96;
    internal const int GuildRelationSnapshotSize = 428;

    /// <summary>
    /// op2 的 31B 广播载荷（原版 <c>case 0</c>，<c>0x140042ED0:159-172</c>）：
    /// <c>[10..29] = req[10..29]</c> 原样透传（<c>v146[0..7]=req[10..17]</c> ·
    /// <c>v146[7..10]=req[17..20]</c> · <c>v146[11..18]=req[21..28]</c> · <c>v146[19]=req[29]</c>），
    /// <c>[30] = 0</c>（<c>v146[20] = 0</c>，:172）。
    /// ★2026-10-25（P2-2 订正）：旧实现把 <c>[28]</c>/<c>[29]</c> 也清零 —— 伪码里这两字节
    /// 就是 <c>req[28]</c>/<c>req[29]</c>（QWORD/DWORD 写入的组成部分），只有 <c>[30]</c> 显式置 0。
    /// </summary>
    internal static byte[] BuildBroadcast31(ReadOnlySpan<byte> req)
    {
        var f = new byte[Broadcast31Size];
        int n = Math.Min(req.Length - 10, 21);
        if (n > 0) req.Slice(10, n).CopyTo(f.AsSpan(10, n));
        f[30] = 0;
        return f;
    }

    /// <summary>
    /// op 48 建公会回帧（72B）。
    /// <c>[10]=result</c>（0 SQL失败 / 1 成功 / 2 已存在 / 3 内存表已有 / 4 名字非法）、
    /// <c>[11]=origin</c>（本服 1、广播给别服 0）、<c>[12..15]=Number</c>，其余为请求字段回显。
    ///
    /// <para><b>同一张帧服务两种收件人</b>（<c>FUN_140043d90</c> 只有一份 72B 缓冲）：
    /// 成功支 <c>:132-151</c> 逐槽遍历 20 个服务器槽位，每槽发送前把 <c>v35</c>（= 帧 <c>[11]</c>）
    /// 改成 <c>j == i_1</c> —— 请求方拿 1、别服拿 0。故 <c>origin:false</c> 造出来的就是
    /// <b>原版那 20 槽广播帧</b>，与请求方帧逐字节只差 <c>[11]</c>。
    /// （<c>v36</c> = 帧 <c>[12..15]</c> 在成功支里被写成内存记录的 Number，两种收件人相同。）</para>
    /// </summary>
    internal static byte[] BuildCreateFrame(ReadOnlySpan<byte> req, byte result, int number, bool origin = true)
    {
        var f = new byte[CreateSize];
        f[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(1, 4), CreateSize);
        f[5] = 0xF9;
        f[6] = 0x00;
        f[7] = 0x30;
        f[8] = 0xE0;
        f[9] = 0x00;

        f[10] = result;                       // local_6e
        f[11] = origin ? (byte)1 : (byte)0;   // local_6d
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(12, 4), number);   // local_6c

        f[16] = At(req, 0x3E);                // local_68
        f[17] = At(req, 0x3F);                // local_67
        Copy(req, 0x13, f, 18, 7);            // local_66（7B）
        Copy(req, 0x1A, f, 25, 4);            // uStack_5f
        Copy(req, 0x0A, f, 29, 8);            // local_5b（公会名 8B，伪码 +10 = 0x0A）
        f[37] = At(req, 0x12);                // local_53
        Copy(req, 0x1E, f, 38, 4);            // local_52
        Copy(req, 0x22, f, 42, 4);            // uStack_4e
        Copy(req, 0x26, f, 46, 4);            // uStack_4a
        Copy(req, 0x2A, f, 50, 4);            // uStack_46
        Copy(req, 0x2E, f, 54, 4);            // local_42
        Copy(req, 0x32, f, 58, 4);            // uStack_3e
        Copy(req, 0x36, f, 62, 4);            // uStack_3a
        Copy(req, 0x3A, f, 66, 4);            // uStack_36
        f[70] = At(req, 0x40);                // local_32
        return f;
    }

    /// <summary>
    /// op 49 删公会回帧（34B）。<c>[10]=result</c>（1 成功 / 2 攻城战占用拒绝 / 3 公会不存在），
    /// 其余为请求字段回显。
    /// </summary>
    internal static byte[] BuildDeleteFrame(ReadOnlySpan<byte> req, byte result, bool origin = true)    {
        var f = new byte[DeleteSize];
        f[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(1, 4), DeleteSize);
        f[5] = 0xF9;
        f[6] = 0x00;
        f[7] = 0x31;
        f[8] = 0xE0;
        f[9] = 0x00;

        f[10] = result;                       // local_3e
        f[11] = origin ? (byte)1 : (byte)0;   // local_3d
        f[12] = At(req, 10);                  // local_3c
        f[13] = At(req, 11);                  // local_3b
        Copy(req, 0x0C, f, 14, 8);            // local_3a
        f[22] = At(req, 0x14);                // local_32
        Copy(req, 0x15, f, 23, 7);            // local_31
        Copy(req, 0x1C, f, 30, 4);            // uStack_2a
        return f;
    }

    /// <summary>
    /// op 50 加成员回帧（36B）。原版由分发器 <c>case 0x32</c>（<c>ds_all_functions.c:41271-41323</c>）
    /// 在调用 <c>FUN_140048ff0</c> 前预填、调用后发送；<c>[10]=result</c>
    /// （0 公会不存在 / 1 成功 / 3 成员已存在 / 4 SQL 失败或成员槽满）。
    ///
    /// <para>偏移对照（帧基址 <c>local_b8</c>）：<c>[12]=req[0x1e]</c>（=30）· <c>[13]=req[0x1f]</c>（=31）·
    /// <c>[14..21]=req[10..17]</c>（8B）· <c>[22]=req[0x12]</c>（=18）· <c>[23..30]=req[0x13..0x1a]</c>（8B，随后
    /// <c>[30..33]</c> 被 <c>req[0x1a..0x1d]</c> 的 4B 覆盖）· <c>[11]=origin</c>（本服 1 / 广播给别服 0）。</para>
    ///
    /// <para><b>[34..35] = recordCode</b>（★2026-10-25 P2-1 订正，旧实现恒 0）：原版 <c>:433-437</c>
    /// <c>v17 = sub_14001B2C0(i, &amp;n56_1, a2 + 19)</c> —— 按**成员名**（<c>req[19..]</c>）查离线数据
    /// map（<c>qword_1400B23A8</c>，即 0x70 写侧那张表），命中则取拷出的 40B 记录 <c>[34..35]</c>
    /// （= 0x70 写入时存下的发送方 ServerCode），**miss ⇒ 0xFFFF**（<c>:435-436</c>）。该值同时是
    /// <c>FUN_140048ff0</c> 的首参（成员槽 <c>+12</c> 的名字码）。主侧 GuildRegistry 无名字码字段，
    /// 故只落帧（内存侧不同步，登记在案）。</para>
    /// </summary>
    internal static byte[] BuildAddMemberFrame(ReadOnlySpan<byte> req, byte result, ushort recordCode,
                                               bool origin = true)
    {
        var f = new byte[AddMemberSize];
        f[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(1, 4), AddMemberSize);
        f[5] = 0xF9;
        f[6] = 0x00;
        f[7] = 0x32;
        f[8] = 0xE0;
        f[9] = 0x00;

        f[10] = result;                       // local_ae
        f[11] = origin ? (byte)1 : (byte)0;   // uStack_ad
        f[12] = At(req, 0x1E);                // uStack_ac
        f[13] = At(req, 0x1F);                // uStack_ab
        Copy(req, 0x0A, f, 14, 8);            // uStack_aa（8B）
        f[22] = At(req, 0x12);                // uStack_a2
        Copy(req, 0x13, f, 23, 8);            // uStack_a1（8B）
        Copy(req, 0x1A, f, 30, 4);            // uStack_9a（4B，覆盖 [30..33]）
        BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(34, 2), recordCode);   // v146[24..25] = v18（:437）
        return f;
    }

    /// <summary>FUN_140044570: 96B 公会快照头 + 14B 每成员。未赋值padding清零。</summary>
    internal static byte[] BuildGuildSnapshotFrame(GuildRecord guild, string rivalName,
        IReadOnlyList<(string Name, byte Status, ushort ServerCode)> members)
    {
        int count = Math.Min(80, members.Count);
        var f = new byte[GuildSnapshotBaseSize + count * 14];
        WriteHeader(f, 0x36);
        // sub_140044570 never assigns [10..11] and its slot loop never adjusts them.
        // Keep both recipient variants byte-identical there; only E7 carries origin.
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(12, 4), guild.Number);
        WriteFixed(f, 16, guild.Name, 9);
        WriteFixed(f, 25, guild.Master, 11);
        Copy(guild.Mark, 0, f, 36, 32);
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(68, 4), guild.Score);
        f[72] = (byte)guild.Type;
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(76, 4), guild.Union);
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(80, 4), guild.Rival);
        WriteFixed(f, 84, rivalName, 9);
        f[93] = (byte)count;
        for (int i = 0; i < count; i++)
        {
            int at = 96 + i * 14;
            WriteFixed(f, at, members[i].Name, 11);
            f[at + 11] = members[i].Status;
            BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(at + 12, 2), members[i].ServerCode);
        }
        return f;
    }

    /// <summary>FUN_140044C60: 428B 联盟/敌对快照；type=1最多5个编号，type=2最多1个。</summary>
    internal static byte[] BuildGuildRelationSnapshotFrame(GuildRecord guild, byte type,
        IReadOnlyList<int> numbers, bool origin)
    {
        int count = Math.Min(type == 1 ? 5 : 1, numbers.Count);
        var f = new byte[GuildRelationSnapshotSize];
        WriteHeader(f, 0xE7);
        f[10] = origin ? (byte)1 : (byte)0;
        f[11] = type;
        f[12] = (byte)count;
        WriteFixed(f, 13, guild.Name, 9);
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(24, 4), guild.Number);
        for (int i = 0; i < count; i++)
            BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(28 + i * 4, 4), numbers[i]);
        return f;
    }

    /// <summary>
    /// FUN_1400491E0/496A0/49B20 成功支尾部的 <b>416B <c>0xE0/0xE8</c> 关系变更通知</b>（D-04）。
    /// 原版把帧直接摊在栈上（<c>local_1d8=0x38</c>/<c>local_1d7=0x1a0</c>/<c>local_1d3=0xf9</c>/
    /// <c>local_1d2=0xe0e800</c>/<c>local_1ce</c>(2B)/<c>local_1cc</c>(1B)/<c>local_1c8</c> 起的 i32 列表），
    /// 逐字节实测（<c>build/ds-dyn-e1/20261103-112444-op230/frames/05·12_416_opE8.bin</c>、
    /// <c>…112542-op235/frames/04·10_416_opE8.bin</c>）：
    /// <c>[10]</c>=origin（请求槽 1 / 其它 0）、<c>[11]</c>=支别常量（敌对族 0x00、联盟族 0x10，
    /// 来自原版 2 字节量 <c>0x0000</c>/<c>0x1001</c> 的高字节）、<c>[12]</c>=**编号个数**
    /// （不是关系类型：op235 联盟除名支实测 <c>[12]=2</c> 而该支类型是 1，旧文档记成"type"有误）、
    /// <c>[16+4i]</c>=编号表、<c>[24..415]</c> 原版从不赋值（实测是上一帧残骸）⇒ 本实现清零并排除比较。
    /// </summary>
    internal const int RelationNotificationSize = 416;

    internal static byte[] BuildRelationNotificationFrame(bool origin, byte legFlag, byte count,
        IReadOnlyList<int> numbers)
    {
        var f = new byte[RelationNotificationSize];
        WriteHeader(f, 0xE8);
        f[10] = origin ? (byte)1 : (byte)0;
        f[11] = legFlag;
        f[12] = count;
        for (int i = 0; i < count && 16 + (i + 1) * 4 <= RelationNotificationSize; i++)
            BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(16 + i * 4, 4), i < numbers.Count ? numbers[i] : 0);
        return f;
    }

    private static void WriteHeader(Span<byte> f, byte opcode)
    {
        f[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(f.Slice(1, 4), f.Length);
        f[5] = 0xF9; f[6] = 0; f[7] = opcode; f[8] = 0xE0; f[9] = 0;
    }

    private static void WriteFixed(Span<byte> dst, int offset, string value, int length)
    {
        GbkInit.Ensure();
        var bytes = System.Text.Encoding.GetEncoding("GBK").GetBytes(value ?? string.Empty);
        int n = Math.Min(length, bytes.Length);
        bytes.AsSpan(0, n).CopyTo(dst.Slice(offset, n));
    }

    // ============================================ 公会关系写支回帧（op 229 / 230 / 235，2026-10-24 补）
    //
    // 三帧的字节布局都按 IDA 局部变量 = 帧基址负偏移还原：
    //   op 229 = 分发器 case 0xE5（帧基址 local_88，长 0x30=48）—— 失败走 LAB_1400439b4、成功走广播循环，
    //            **两条路都发**（ds_all_functions.c:41752-41778、41878-41909）；
    //   op 230 = 分发器 case 0xE6（帧基址 local_b8，长 0x1c=28）—— result==1 时广播 20 槽，否则只回请求方
    //            （:41779-41818）；
    //   op 235 = 分发器 case 0xEB（帧基址 local_b8，长 0x22=34）—— 仅当 pkt[6]==1 才发（:41822-41871）。
    // 原版未赋值的字节（栈残留）一律清零，与 BuildAddMemberFrame 的 [34..35] 同一处理方式（有意漂移，不复制未初始化内存）。

    internal const int RelationWriteSize = 0x30;   // 48  op 229 → FUN_1400491E0
    internal const int ClearRelationSize = 0x1c;   // 28  op 230 → FUN_1400496A0
    internal const int LeaveUnionSize = 0x22;      // 34  op 235 → FUN_140049B20

    /// <summary>
    /// op 229 关系写（结盟/宣战）回帧（48B，<c>[7]=0xE5</c>）。
    /// <c>[10]=origin</c>（本服 1 / 别服 0）、<c>[16]=result</c>（0 拒 / 1 成 / 0x10 攻城名单门拒）、
    /// <c>[17]=req[0xe]</c> 关系类型、<c>[20..23]=req[0x10]</c>（公会 A 序号）、<c>[24..27]=req[0x14]</c>（公会 B 序号）、
    /// 成功后再把**内存记录里的公会名**（记录偏移 <c>+0x11</c> 起 9 字节）写进 <c>[28..36]</c>=A、<c>[37..45]</c>=B
    /// （原版 <c>:41883-41891</c> 的 <c>uStack_6c/uStack_66/uStack_65/local_64</c> 与
    /// <c>uStack_63/local_5d/uStack_5b</c> 两段拷贝，失败路径不填 ⇒ 保持 0）。
    /// </summary>
    internal static byte[] BuildRelationWriteFrame(ReadOnlySpan<byte> req, byte result,
                                                   string? guildNameA = null, string? guildNameB = null,
                                                   bool origin = true)
    {
        var f = new byte[RelationWriteSize];
        f[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(1, 4), RelationWriteSize);
        f[5] = 0xF9;
        f[6] = 0x00;
        f[7] = 0xE5;
        f[8] = 0xE0;
        f[9] = 0x00;

        f[10] = origin ? (byte)1 : (byte)0;   // local_7e
        Copy(req, 0x0A, f, 12, 2);            // uStack_7c（req[10..11]）
        Copy(req, 0x0C, f, 14, 2);            // uStack_7a（req[0x0c..0x0d]）
        f[16] = result;                       // cStack_78
        f[17] = At(req, 0x0E);                // uStack_77（关系类型 1=联盟 2=敌对）
        Copy(req, 0x10, f, 20, 4);            // uStack_75/uStack_71/uStack_6d：iVar9 = req[0x10] 公会 A 序号
        Copy(req, 0x14, f, 24, 4);            // iVar8 = req[0x14] 公会 B 序号
        if (guildNameA is not null) CopyName(guildNameA, f, 28, 9);
        if (guildNameB is not null) CopyName(guildNameB, f, 37, 9);
        return f;
    }

    /// <summary>
    /// op 230 清关系（退盟 / 停战）回帧（28B，<c>[7]=0xE6</c>）。
    /// <c>[16]=result</c>（0 / 1 / 0x10）、<c>[17]=req[0xe]</c>（1 清联盟、2 清敌对）、
    /// <c>[20..23]=req[0x10]</c>（公会序号）、<c>[24..27]=req[0x14]</c>（原版照抄回显，被调方不使用）。
    /// </summary>
    internal static byte[] BuildClearRelationFrame(ReadOnlySpan<byte> req, byte result, bool origin = true)
    {
        var f = new byte[ClearRelationSize];
        f[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(1, 4), ClearRelationSize);
        f[5] = 0xF9;
        f[6] = 0x00;
        f[7] = 0xE6;
        f[8] = 0xE0;
        f[9] = 0x00;

        f[10] = origin ? (byte)1 : (byte)0;   // local_ae
        Copy(req, 0x0A, f, 12, 2);            // uStack_ac/uStack_ab
        Copy(req, 0x0C, f, 14, 2);            // uStack_aa/cStack_a9
        f[16] = result;                       // cStack_a8
        f[17] = At(req, 0x0E);                // uStack_a7
        Copy(req, 0x10, f, 20, 4);            // uStack_a4..uStack_a1：uVar22 = req[0x10] 公会序号
        Copy(req, 0x14, f, 24, 4);            // uStack_a0..uStack_9e：uVar19 = req[0x14]（回显，被调方不使用）
        return f;
    }

    /// <summary>
    /// op 235 除名（把成员踢出首领 <c>req[0x0d]</c> 的联盟）回帧（34B，<c>[7]=0xEB</c>）。
    /// <b>帧头 <c>[6]=0x01</b></b>：原版常量 <c>local_b2 = 0xe0eb01</c>（<c>:41842</c>），
    /// 且整条支路只在 <c>req[6]==1</c> 时才发帧。
    /// <c>[15]=result</c>（0 / 1 / 0x10）、<c>[16..24]=req[0x0d..0x15]</c>（首领名 9B）、
    /// <c>[25..32]=req[0x16..0x1d]</c> + <c>[33]=req[0x1e]</c>（成员名 9B）。
    /// </summary>
    internal static byte[] BuildLeaveUnionFrame(ReadOnlySpan<byte> req, byte result, bool origin = true)
    {
        var f = new byte[LeaveUnionSize];
        f[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(1, 4), LeaveUnionSize);
        f[5] = 0xF9;
        f[6] = 0x01;
        f[7] = 0xEB;
        f[8] = 0xE0;
        f[9] = 0x00;

        f[10] = origin ? (byte)1 : (byte)0;   // local_ae
        f[11] = 0;                            // uStack_ad：原版未赋值 ⇒ 清零
        Copy(req, 0x0A, f, 12, 2);            // uStack_ac/uStack_ab（req[10..11]）
        f[14] = At(req, 0x0C);                // uStack_aa
        f[15] = result;                       // cStack_a9
        Copy(req, 0x0D, f, 16, 9);            // cStack_a8..uStack_a1（首领名，8B 载入 + req[0x15]）
        Copy(req, 0x16, f, 25, 8);            // uStack_9f..uStack_99（成员名 8B）
        f[33] = At(req, 0x1E);                // local_97（成员名第 9 字节）
        return f;
    }

    // =========================== 分发器内联分支的回帧（P1-1 补齐，2026-10-24） ===========================
    //
    // 取证方式（可复现）：`python S21-DataServer/tools/pseudo_get.py 0x140042ED0`，
    // 帧内偏移 = 局部变量的 [rbp-YYh] 与帧首字节变量的 [rbp-YYh] 之差：
    //   case 49/223/224 的帧首是 n56 = [rbp-59h]；case 53/78/79/54 的帧首是 n56_1 = [rbp-29h]。
    // 例：v146 = [rbp-4Fh] 且 n56 = [rbp-59h] ⇒ v146 就是帧 [10]（0x59-0x4F = 10），故 "v146[k]" = 帧 [10+k]。
    // 反向同理：v151 = [rbp-1Fh] 相对 n56_1 = [rbp-29h] 也是 +10。"v151[k]" = 帧 [10+k]。
    // 分支体里显式写了 n56=56 / v144=-7 / n14680576=常量 的三元组，就是 [0]=0x38 / [5]=0xF9 / [6..9]=LE(常量)；
    // 长度则来自 n31_1 / n79_1 / n26 / n38 / n34_1（= 帧 [1..4]）。
    //
    // 常量 → tag7 的换算（本次全部实算，勿凭印象）：
    //   case 49  14693120 = 0x00E03300 ⇒ [7]=0x33=51      case 53  14694144 = 0x00E03700 ⇒ [7]=0x37=55
    //   case 54  14694400 = 0x00E03800 ⇒ [7]=0x38=56      case 223 14737664 = 0x00E0E100 ⇒ [7]=0xE1=225
    //   case 224 14737920 = 0x00E0E200 ⇒ [7]=0xE2=226     case 78  14700544 = 0x00E05000 ⇒ [7]=0x50=80
    //   case 79  14700800 = 0x00E05100 ⇒ [7]=0x51=81      case 51  14693632（FUN_1400444b0）= 0x00E03500 ⇒ [7]=0x35=53
    //   case 231 14739712（FUN_140044260）= 0x00E0E900 ⇒ [7]=0xE9=233
    // 即 **tag7 恒等于 pkt[7]**，与已确认的地面真值一致。
    //
    // 原版未赋值的字节（栈残留 / malloc 未初始化）一律清零 —— 与 BuildAddMemberFrame 的 [34..35]
    // 同一处理方式（有意漂移：不复制未初始化内存），每个 builder 里逐字节标注。

    internal const int DeleteMemberSize = 0x22;   // 34  op51 ← case 49
    internal const int UpdateScoreSize = 0x18;    // 24  op55 ← case 53
    internal const int UpdateNoticeSize = 0x4F;   // 79  op56 ← case 54
    internal const int MemberStatusSize = 0x26;   // 38  op225 ← case 223
    internal const int GuildTypeSize = 0x1A;      // 26  op226 ← case 224
    internal const int Relay88Size = 0x58;        // 88  op80/op81 ← case 78/79
    internal const int MemberGuildSize = 0x22;    // 34  op53 ← case 51 → FUN_1400444b0
    internal const int UnionInfoHeaderSize = 0x18; // 24 op233 ← case 231 → FUN_140044260 的定长头
    internal const int UnionInfoRowSize = 0x2A;    // 42 op233 每条联盟成员行

    /// <summary>
    /// op 51 删成员回帧（34B，<c>case 49</c>，<c>[7]=0x33</c>）。
    /// <c>[10]=result</c>（1 删成功 / 3 内存表里找不到该成员 —— 原版 <c>:483-520</c> 两支都发帧）、
    /// <c>[11]=origin</c>（初值 1，20 槽循环里改成 <c>(槽==自己)</c>）、
    /// <c>[12..13]=req[10..11]</c>（<c>v146[2]</c> 的 WORD 拷贝）、
    /// <c>[14..33]=req[12..31]</c>：<c>v146[4..11]=req[12..19]</c> → <c>v146[12]=req[20]</c> →
    /// <c>v146[13..20]=req[21..28]</c> → <c>v146[20..23]=req[28..31]</c>（末一段覆盖 <c>[30]</c>，
    /// 但两侧都等于 <c>req[28]</c>，故此 20B 实为 <c>req[12..31]</c> 的连续回显）。
    /// </summary>
    internal static byte[] BuildDeleteMemberFrame(ReadOnlySpan<byte> req, byte result, bool origin = true)
    {
        var f = NewFrame(DeleteMemberSize, 0x33);

        f[10] = result;                                 // v146[0]
        f[11] = origin ? (byte)1 : (byte)0;              // v146[1]（原版初值 1，逐槽改）
        Copy(req, 0x0A, f, 12, 2);                       // v146[2..3] = *(WORD*)(a2+10)
        Copy(req, 0x0C, f, 14, 8);                       // v146[4..11] = *(QWORD*)(a2+12)
        f[22] = At(req, 0x14);                           // v146[12] = *(BYTE*)(a2+20)
        Copy(req, 0x15, f, 23, 8);                       // v146[13..20] = *(QWORD*)(a2+21)
        Copy(req, 0x1C, f, 30, 4);                       // v146[20..23] = *(DWORD*)(a2+28)，覆盖 [30]
        return f;
    }

    /// <summary>
    /// op 55 写公会积分回帧（24B，<c>case 53</c>，<c>[7]=0x37</c>）。
    /// <b>无 result、无 origin</b>：<c>[10..17]=req[10..17]</c>（<c>*(QWORD*)v146 = *(QWORD*)(a2+10)</c>）、
    /// <c>[18]=req[18]</c>（<c>v146[8]</c>）、<c>[20..23]=req[20..23]</c>（<c>*(DWORD*)&amp;v146[10]</c> = G_Score）。
    /// <c>[19]</c> 原版未赋值（栈残留）⇒ 清零。原版只在 SQL 成功后发本帧（<c>:573-605</c>），失败/找不到公会不发。
    /// </summary>
    internal static byte[] BuildUpdateScoreFrame(ReadOnlySpan<byte> req)
    {
        var f = NewFrame(UpdateScoreSize, 0x37);

        Copy(req, 0x0A, f, 10, 8);                       // *(QWORD*)v146 = *(QWORD*)(a2+10)
        f[18] = At(req, 0x12);                           // v146[8] = *(BYTE*)(a2+18)
        // [19]：原版未赋值 ⇒ 0（有意漂移：不复制未初始化内存）
        Copy(req, 0x14, f, 20, 4);                       // *(DWORD*)&v146[10] = *(DWORD*)(a2+20) ⇒ G_Score
        return f;
    }

    /// <summary>
    /// op 56 写公会公告回帧（79B，<c>case 54</c>，<c>[7]=0x38</c>）。
    /// <b>整帧载荷就是请求 [10..78] 的 69 字节原样回显</b>（<c>:671-680</c> 的四段写入拼起来正好连续）：
    /// <c>v151[0..8]=req[10..18]</c>（8B 拷贝 + <c>v151[8]=req[18]</c>）·
    /// <c>v151[9..24]=req[19..34]</c>（<c>*(OWORD*)&amp;v151[9] = *v56</c>，<c>v56 = a2+19</c>）·
    /// <c>v151[25..40]=req[35..50]</c> · <c>v151[41..68]=req[51..78]</c>（两段 OWORD：
    /// <c>[41]&lt;-a2+51</c>、<c>[53]&lt;-a2+63</c>，后者覆盖前者的尾部但取值连续一致）。
    /// 故 <c>[10..78] = req[10..78]</c>，帧长 = 10 + 69 = 79。无 result；原版只在 SQL 成功后发（<c>:657-698</c>）。
    /// </summary>
    internal static byte[] BuildUpdateNoticeFrame(ReadOnlySpan<byte> req)
    {
        var f = NewFrame(UpdateNoticeSize, 0x38);

        for (int i = 0; i < 69; i++) f[10 + i] = At(req, 10 + i);   // [10..78] = req[10..78]
        return f;
    }

    /// <summary>
    /// op 225 写成员状态回帧（38B，<c>case 223</c>，<c>[7]=0xE1</c>）。
    /// <c>[10]=origin</c>（<c>v146[0]=1</c>，逐槽改）、<c>[15]=result</c>（<c>v146[5]=v88</c>：
    /// 成员槽找到且 UPDATE 成功 ⇒ 1，否则 0 —— <b>两支都发帧并广播 20 槽</b>，<c>:826-845</c>）、
    /// <c>[16]=req[13]</c>（新状态值回显）、<c>[12..14]=req[10..12]</c>、<c>[17..36]=req[14..33]</c>
    /// （<c>v146[7..14]=req[14..21]</c> → <c>v146[15]=req[22]</c> → <c>v146[16..23]=req[23..30]</c> →
    /// <c>v146[23..26]=req[30..33]</c>，末段覆盖 <c>[33]</c> 两侧同值）。<c>[11]</c> 与 <c>[37]</c> 原版未赋值 ⇒ 0。
    /// </summary>
    internal static byte[] BuildMemberStatusFrame(ReadOnlySpan<byte> req, byte result, bool origin = true)
    {
        var f = NewFrame(MemberStatusSize, 0xE1);

        f[10] = origin ? (byte)1 : (byte)0;              // v146[0]
        // [11]：原版未赋值 ⇒ 0
        Copy(req, 0x0A, f, 12, 2);                       // v146[2..3] = *(WORD*)(a2+10)
        f[14] = At(req, 0x0C);                           // v146[4] = *(BYTE*)(a2+12)
        f[15] = result;                                  // v146[5] = v88
        f[16] = At(req, 0x0D);                           // v146[6] = *(BYTE*)(a2+13) ⇒ G_Status
        Copy(req, 0x0E, f, 17, 8);                       // v146[7..14] = *(QWORD*)(a2+14)
        f[25] = At(req, 0x16);                           // v146[15] = *(BYTE*)(a2+22)
        Copy(req, 0x17, f, 26, 8);                       // v146[16..23] = *(QWORD*)(a2+23)
        Copy(req, 0x1E, f, 33, 4);                       // v146[23..26] = *(DWORD*)(a2+30)，覆盖 [33]
        // [37]：原版未赋值 ⇒ 0
        return f;
    }

    /// <summary>
    /// op 226 写公会类型回帧（26B，<c>case 224</c>，<c>[7]=0xE2</c>）。
    /// <c>[10]=origin</c>（<c>v146[0]=1</c>，逐槽改）、<c>[15]=result</c>
    /// （<c>v146[5]=v105</c>：公会名扫到且 UPDATE 成功 ⇒ 1，否则 0；**扫不到也走 LABEL_98 发帧**，<c>:860-918</c>）、
    /// <c>[12..13]=req[10..11]</c>、<c>[14]=req[12]</c>（新 G_Type 回显）、
    /// <c>[16..23]=req[13..20]</c>、<c>[24]=req[21]</c>。<c>[11]</c> 与 <c>[25]</c> 原版未赋值 ⇒ 0。
    /// </summary>
    internal static byte[] BuildGuildTypeFrame(ReadOnlySpan<byte> req, byte result, bool origin = true)
    {
        var f = NewFrame(GuildTypeSize, 0xE2);

        f[10] = origin ? (byte)1 : (byte)0;              // v146[0]
        // [11]：原版未赋值 ⇒ 0
        Copy(req, 0x0A, f, 12, 2);                       // v146[2..3] = *(WORD*)(a2+10)
        f[14] = At(req, 0x0C);                           // v146[4] = *(BYTE*)(a2+12) ⇒ G_Type
        f[15] = result;                                  // v146[5] = v105
        Copy(req, 0x0D, f, 16, 8);                       // v146[6..13] = *(QWORD*)(a2+13)
        f[24] = At(req, 0x15);                           // v146[14] = *(BYTE*)(a2+21)
        // [25]：原版未赋值 ⇒ 0
        return f;
    }

    /// <summary>
    /// op 80 / op 81 的 88B 中继帧（<c>case 78 / case 79</c>，<c>[7]=0x50 / 0x51</c>）。
    /// <b>无 SQL、无 result、无 origin</b>：整条支就是「把请求 [12..86] 共 75 字节搬到帧 [12..86]，
    /// 再遍历 20 槽原样转发」（<c>:706-744</c> / <c>:745-783</c>）。<c>[10]/[11]/[87]</c> 原版未赋值 ⇒ 0。
    /// 两 case 的帧体逐字节相同，唯一差别是 <c>n14694400</c> 常量解出的 tag7（0x00E05000 vs 0x00E05100）。
    /// GS 出站锚点：<c>ida_pseudo/GameServer_pseudo/shard_016.json::0x14041AED0</c> 的 <c>sub_14041AED0</c>
    /// 普通公会聊天与联盟聊天分支分别写入这两个 DWORD 并调用 <c>sub_1404CA2E0</c>；payload 从请求 [12..86]
    /// 原样透传。DS 不在此构造授权或公会成员信息。
    /// </summary>
    internal static byte[] BuildRelay88Frame(ReadOnlySpan<byte> req, byte tag7)
    {
        var f = NewFrame(Relay88Size, tag7);

        // [10]/[11]：原版未赋值 ⇒ 0
        for (int i = 0; i < 75; i++) f[12 + i] = At(req, 12 + i);   // [12..86] = req[12..86]
        // [87]：原版未赋值 ⇒ 0
        return f;
    }

    /// <summary>
    /// op 53 的 34B 回执（<c>case 51 → FUN_1400444b0</c>，<c>[7]=0x35</c>）。
    /// 原版由被调函数自己逐槽广播（<c>qword_142E71C00 + 30*n + 2 &lt;= 0x13</c> 的 20 槽循环），
    /// 帧内字段：<c>[10..18]</c> = <b>内存记录 +17 起的公会名 9B</b>（<c>v17/v18</c>，取自记录而非请求）、
    /// <c>[19..29]</c> = 原样名字槽：op53 取 <c>req[12..22]</c>（<c>a3=req+12</c>），op48 取 <c>req[19..29]</c>
    /// （<c>a3=req+19</c>，即 Master）、<c>[30]</c> = <b>成员槽 +11</b>（<c>v20 = a4</c>，即 G_Status）、
    /// <c>[31]</c> = <b>公会记录 +16</b>（<c>v21 = a5</c>，即 G_Type）、
    /// <c>[32]</c> = <b>成员槽 +12</b> 的低字节（<c>v22 = (unsigned __int8)a6</c>，int16 存 u8 ⇒ <c>[33]=0</c>）。
    /// </summary>
    /// <param name="guildName">内存记录 <c>+0x11</c> 的 <c>G_Name</c>（9B 定长槽）。</param>
    /// <param name="nameCode">成员槽 <c>+12</c> 的名字码低字节：原版由 <c>FUN_14001b2c0</c> 算，
    /// 失败/删除后置 <c>0xFF</c>（<c>:529-534</c> 的 <c>v39 = -1</c>）。本实现不建模该码表 ⇒ 传 0xFF（= 原版"无效"值）。</param>
    internal static byte[] BuildMemberGuildFrame(string guildName, ReadOnlySpan<byte> req,
                                                byte memberStatus, byte guildType, byte nameCode)
    {
        var f = NewFrame(MemberGuildSize, 0x35);
        CopyName(guildName, f, 10, 9);
        Copy(req, 0x0C, f, 19, 8);
        Copy(req, 0x13, f, 26, 4);
        f[30] = memberStatus; f[31] = guildType; f[32] = nameCode; f[33] = 0;
        return f;
    }

    /// <summary>op48 supplies the member name as a C string at request +19; op53's source is req[12..22].</summary>
    internal static byte[] BuildMemberGuildFrame(string guildName, string memberName,
                                                byte memberStatus, byte guildType, byte nameCode)
    {
        var f = NewFrame(MemberGuildSize, 0x35);

        CopyName(guildName, f, 10, 9);                   // v17/v18：*(QWORD*)String2 + String2[8] ⇒ [10..18]
        CopyName(memberName, f, 19, 11);                  // FUN_1400444b0 param_3; op48 passes req+19, op53 passes req+12
        f[30] = memberStatus;                            // v20 = a4 = 成员槽 +11
        f[31] = guildType;                               // v21 = a5 = 公会记录 +16
        f[32] = nameCode;                                // v22 = (u8)a6 = 成员槽 +12
        f[33] = 0;                                       // v22 是 int16，赋 u8 ⇒ 高字节 0
        return f;
    }

    /// <summary>op 233 的一条 42B 联盟成员行（原版每个"联盟内公会"一行）。</summary>
    /// <param name="MemberCount">公会非空成员槽计数（<c>FUN_140042cb0</c>：扫 80 槽，<c>name[0]!=0</c> 即计 1）。</param>
    /// <param name="Mark">公会 <c>G_Mark</c>（记录 <c>+97</c> 起 32B，本行只搬前 25B）。</param>
    /// <param name="Name">公会 <c>G_Name</c>（记录 <c>+17</c> 起 9B）。</param>
    internal readonly record struct UnionInfoRow(byte MemberCount, ReadOnlyMemory<byte> Mark, string Name);

    /// <summary>
    /// op 233 的联盟/敌对信息帧（24B 定长头 + 42B×N，<c>case 231 → FUN_140044260</c>，<c>[7]=0xE9</c>）。
    /// 只发请求方自己那一槽（<c>qword_142E71C30[15 * i_1]</c>），**不广播、无 SQL**。
    ///
    /// <para>头：<c>[10]</c>=已写行数（<c>v3[10]=v5</c>）、<c>[11]</c>=<c>v6</c>
    /// （★2026-10-25 P1-1 订正：**只有「公会按序号找到」这一个判据** —— <c>sub_140044260:55 if (i_3)</c> ⇒
    /// <c>:149 v6=1</c>；成员名（<c>pkt[19]</c>）全函数不读，不是判据）、<c>[12..13]=req[10..11]</c>（<c>v27</c>）、
    /// <c>[16..19]</c> 显式清零（<c>*((DWORD*)v3+4) = 0</c>）、<c>[20]</c>=<c>v7</c>（"敌对公会回指我"）、
    /// <c>[21]</c>=<c>n5</c>（收集到的联盟公会数，含首领）。
    /// <c>[14..15]</c>（<c>v23</c>）与 <c>[22..23]</c>（<c>v24</c>）<b>⚠ 未取证</b>：伪码里这两个 <c>__int16</c>
    /// 局部变量从未被赋值（反编译体里没有对应 store），原版发出去的是栈残留 ⇒ 本实现清零。</para>
    ///
    /// <para>行（42B，<c>:134-138</c>）：<c>row[0]=FUN_140042cb0(记录)</c>；会徽按 4 个 <c>undefined8</c> 从 <c>记录+0x61/+0x69/+0x71/+0x79</c>
    /// 读出（<c>ds_all_functions.c:42235-42242</c>），先写成 <c>row[1..8]/[9..16]/[17..24]/[25..32]</c>，
    /// 紧接着 <c>puVar1</c> 那四道 4 字节写（<c>:42246-42249</c>，<c>row[26]/[30]/[34]/[38]</c>）把
    /// <c>row[26..32]</c> 用同一批会徽字节的<b>位移副本</b>覆写、并把公会名从 <c>row[33]</c> 起接上 ——
    /// 反编译里 <c>uStack_66/uStack_62/uStack_5e/uStack_5a</c> 是互相重叠的栈槽，旧注释据此把净效果误读成
    /// 「<c>row[1..25]</c> ＋ <c>row[26..32]</c> 未取证」。<b>★ D-05（2026-11-04 订正）：逐字节展开后净效果是
    /// <c>row[1..32] = 记录+97 起满 32B 会徽</c>、<c>row[33..41] = 记录+17 起 9B 公会名</c>；
    /// S9.5 <c>EDSprotocol.cpp:234/876</c> 按 <c>sizeof(Mark)</c>=32 存取、S13 <c>ESProtocol.h:326</c>
    /// <c>EXSDHP_UNION_LIST</c> 声明 <c>Mark[32]</c> 同向；2026-11-03 运行期实样（夹具 0x41×32/0x5A×32）
    /// 亦逐字节落地满 32B ⇒ 旧实现只搬 25B 会让跨服面板会徽尾 7 字节恒 0。</b></para>
    /// </summary>
    /// <param name="req">请求（只用到 <c>[10..11]</c> 的回显）。</param>
    /// <param name="found"><c>v6</c>：公会按序号命中 ⇒ true（★2026-10-25 P1-1：成员名不参与判据）。</param>
    /// <param name="rivalBackRef"><c>v7</c>：按 <c>G_Rival</c> 找到的敌对行，其 <c>G_Rival</c> 非 0 ⇒ true。</param>
    /// <param name="rows">已写出的成员行（最多 5：首领 + 4 个成员）。</param>
    /// <param name="collected"><c>n5</c>：收集到的联盟公会数（行里若有找不到记录的空洞，它会 &gt; rows.Count）。</param>
    internal static byte[] BuildUnionInfoFrame(ReadOnlySpan<byte> req, bool found, bool rivalBackRef,
                                               IReadOnlyList<UnionInfoRow> rows, int collected)
    {
        int length = UnionInfoHeaderSize + UnionInfoRowSize * rows.Count;
        var f = NewFrame(length, 0xE9);

        f[10] = (byte)rows.Count;                        // v3[10] = v5（已写行数）
        f[11] = found ? (byte)1 : (byte)0;               // v3[11] = v6
        Copy(req, 0x0A, f, 12, 2);                       // *((WORD*)v3+6) = v27 = *(WORD*)(a1+10)
        // [14..15] = v23：⚠ 未取证（伪码从未赋值）⇒ 0
        // [16..19]：*((DWORD*)v3+4) = 0 显式清零
        f[20] = rivalBackRef ? (byte)1 : (byte)0;        // v3[20] = v7
        f[21] = (byte)collected;                         // v3[21] = n5
        // [22..23] = v24：⚠ 未取证（伪码从未赋值）⇒ 0

        for (int i = 0; i < rows.Count; i++)
        {
            int o = UnionInfoHeaderSize + i * UnionInfoRowSize;
            f[o] = rows[i].MemberCount;                  // row[0]
            CopyMark(rows[i].Mark, f, o + 1, 32);        // row[1..32] = 记录+97 起满 32B 会徽（D-05）
            CopyName(rows[i].Name, f, o + 33, 9);        // row[33..41] = 记录+17 起 9B 公会名
        }
        return f;
    }

    /// <summary>
    /// 原版 <c>FUN_140048c00</c> 的公会名校验：<c>c &lt; 0x28</c> 且
    /// <c>(0x8500000000 &gt;&gt; (c &amp; 0x3f)) &amp; 1</c> 命中 ⇒ 非法（返回 4）。
    /// 该掩码只覆盖 <c>0x20/0x22/0x27</c>（空格、双引号、单引号）—— 与原版逐位一致，不额外加码。
    /// </summary>
    internal static bool IsValidGuildName(ReadOnlySpan<byte> name)
    {
        foreach (byte c in name)
        {
            if (c < 0x28 && ((0x8500000000UL >> (c & 0x3F)) & 1) != 0) return false;
        }
        return true;
    }

    private static byte At(ReadOnlySpan<byte> b, int off) => off < b.Length ? b[off] : (byte)0;

    /// <summary>建一个 0xE0 族的空帧：头 <c>38 · len(u32) · F9 · 00 · tag7 · E0 · 00</c>，业务数据从 <c>[10]</c> 起。
    /// <see cref="ServerConnection.SendFrameAsDevsAsync"/> 发送前会把同样这 5 个字段按
    /// (head,sub,tag7) 重写一遍，故这里的值只是"帧自身自洽"，便于台架用
    /// <see cref="ServerConnection.VerifyFrame"/> 直接校验。</summary>
    private static byte[] NewFrame(int length, byte tag7, byte sub = 0x00)
    {
        var f = new byte[length];
        f[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(1, 4), length);
        f[5] = 0xF9;
        f[6] = sub;
        f[7] = tag7;
        f[8] = 0xE0;
        f[9] = 0x00;
        return f;
    }

    /// <summary>把公会徽章（<c>G_Mark</c>）的定长前缀搬进帧；源短于 <paramref name="len"/> 时余下补 0。</summary>
    private static void CopyMark(ReadOnlyMemory<byte> mark, byte[] dst, int dstOff, int len)
    {
        var src = mark.Span;
        for (int i = 0; i < len; i++) dst[dstOff + i] = i < src.Length ? src[i] : (byte)0;
    }

    /// <summary>把公会名按 UTF-8 编进帧内 <paramref name="len"/> 字节定长槽（不足补 0，与原版记录 +0x11 起的 9 字节字段一致）。</summary>
    private static void CopyName(string text, byte[] dst, int dstOff, int len)
    {
        GbkInit.Ensure();
        byte[] raw = System.Text.Encoding.GetEncoding("GBK").GetBytes(text);
        for (int i = 0; i < len && i < raw.Length; i++) dst[dstOff + i] = raw[i];
    }

    private static void Copy(ReadOnlySpan<byte> src, int srcOff, byte[] dst, int dstOff, int len)
    {
        for (int i = 0; i < len; i++) dst[dstOff + i] = At(src, srcOff + i);
    }
}
