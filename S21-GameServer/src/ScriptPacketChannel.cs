using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// ★ <b>Slice-L1：<c>0xFE</c> 脚本自定义包通道</b> —— CG 一级码 <c>0xFE</c> 的帧层与桥交接。
///
/// <para><b>一手依据（IDA 伪码，逐行）</b>：<c>sub_14005CF70</c>
/// （<c>ida_pseudo/GameServer_pseudo/shard_003.json</c> 键 <c>0x14005cf70</c>，2,268 字符）——
/// 它就是 CG 总表 <c>docs/gs_cg_master_rebuilt.tsv:137</c> 里 <c>0xFE</c> 的 handler，
/// 且是 <b>单码</b>（<c>sub_count=0</c>，无二级判别字节）。</para>
///
/// <code>
/// __int64 __fastcall sub_14005CF70(__int64 a1, int a2, __int64 a3, int n6)
/// {
///   if ( n6 &lt; 6 ) return 0;                            // ① 长度门：&lt; 6 直接丢
///   v6 = _byteswap_ushort(*(_WORD *)(a3 + 4));        // ② a3[4..5] 大端 u16 → v6
///   v7 = (char *)(a3 + 6);                            // ③ 负载起点 = a3[6]
///   Size = n6 - 6LL;                                  // ④ 负载长度 = 总长 - 6
///   …j_memcpy_0(::Src &lt;- v7, Size)…                  // ⑤ 追加进全局累加缓冲 ::Src
///   …..."BridgeFunction_OnPacketRecv"................ // ⑥ 按名字取 Lua 钩子
///   sub_140084070(..., &amp;p_Src, &amp;v17);                 // ⑦ 调它，参数 (索引, head, packet)
///   return v16;                                       // ⑧ 返回 Lua 的返回值
/// }
/// </code>
///
/// <para><b>★ 该函数只做四件事，一件游戏业务都不做</b>：长度门 → 取 head → 把 <c>a3[6..]</c> 追加进
/// 全局累加缓冲 → 调 <c>BridgeFunction_OnPacketRecv</c> 并把它的返回值原样上抛。</para>
///
/// <h3>★★★ 2026-09-19 重大订正：<c>a3</c> 是不是帧头，以及那个 100B「真帧」到底是什么</h3>
///
/// <para>本模块初版把 <c>a3</c> 当作<b>含帧头的整帧</b>（即 <c>a3[0] = 帧[0] = C2</c>），
/// 并据此把捕获样本里那条 100 字节记录当作「一个 <c>0xFE</c> 真帧」写进了自检回放。
/// <b>这个基础是错的</b>，而且错在一个更上游的地方 —— <b>捕获工具本身没有正确分帧</b>。</para>
///
/// <para><b>证据（全部可复现，源自 <c>docs/live_capture_客户端_2026-09-19.json</c>）</b>：</para>
/// <list type="number">
/// <item>该 capture 共 <b>9043</b> 条记录，其中 <b>8993 条是 1 字节</b>，且连成 <b>2013/1842/1592/1168</b>… 的
/// 长段 ⇒ 它是<b>逐字节的裸流</b>，不是帧列表。</item>
/// <item>根因在 <c>tools/gs_wire_proxy.py::frame_size()</c>：该函数<b>只认 <c>C1/C2</c>（1 字节长度）
/// 与 <c>C3/C4</c>（2 字节大端长度）</b>，其余头字节一律 <c>return None</c> ⇒ 上层按
/// <b>1 字节步进</b>记录（<c>note="unframed-byte"</c>）。
/// <b>真客户端用的不是 <c>C1..C4</c></b>，所以整份 capture 全程走的是裸字节分支。</item>
/// <item>据此，那条 100B 记录的由来是：字节流在偏移 24 处出现 <c>C2 64</c>，
/// <c>frame_size</c> 恰好在<b>密文里</b>命中一个 <c>C2</c>，把 <c>64</c> 当长度 ⇒ 100 字节「成功」成帧。
/// 解码后（<c>b2 e9 b0 b1</c> = 4 个密文字节）紧接 <c>c2 64 fe 43 b2 b3 71 78 …</c>。</item>
/// <item>★ <b>关键</b>：把「目标切片之前的 24 个单字节」拼回来后，
/// <c>FE 43</c> 落在连续流的偏移 <b>26</b> 上 —— <b>既不是 0，也不是任何已知头长</b>，
/// 且它<b>前后都是高熵字节</b>（<c>0b bf e1 ce 01 88 …</c> / <c>b2 b3 71 78 7d 65 …</c>）。
/// ⇒ 这个 <c>FE 43</c> 是<b>密文列里的巧合</b>，不是包码。</item>
/// </list>
///
/// <para>⇒ <b>「100B 含 <c>0xFE</c>」是假事实</b>。切片恰好落在 <c>C2 64</c>，
/// 于是「偏移 2 是 <c>0xFE</c>」是<b>巧合</b>（密文列的第 2 个字节），
/// 「帧[3] = 0x43」更是把密文里的 <c>0x43</c> 当成了判别字节。
/// 由此衍生的<b>三条结论全部作废</b>：① <c>帧[4..5]</c> 读到的 <c>0xB2B3</c> 无意义；
/// ② 「明文只剩 <c>帧[0]</c>/<c>帧[3]</c>」不成立；③ 「负载自 <c>帧[4]</c> 起不可读」不成立。</para>
///
/// <para>⚠ <b>本条订正本身也订正过一次</b>：我最初写成「<c>FE 43</c> 之后是明文
/// <c>"buffer: not a table, 42, 67"</c>」——经查该字符串在仓库与捕获流里<b>都不存在</b>，
/// 是我写下的<b>假证据</b>（是<b>同一类错误的第四次</b>）。实际字节是高熵的。
/// 详见规格 §八·五 第四组。</para>
///
/// <h3>★★ 订正后仍然成立、且更硬的两条结论</h3>
///
/// <list type="number">
/// <item>★ <b>捕获样本里没有任何一条 <c>0xFE</c> 帧</b>。按 <c>帧[2] == 0xFE</c> 在全 9043 条里检索，
/// 命中数 = <b>1</b>，就是上面那条假帧；其余 0 条。</item>
/// <item>★★★ <b>「<c>a3 = 帧首</c>」已于 2026-09-19 <u>取证成立</u>（不再是假定）</b>。
/// 两处独立交叉验证：
/// <list type="bullet">
/// <item>调用链：<c>sub_1404162C0(a1=head, p_n5057=帧, i=长度, sessionIdx, …)</c> 的
/// <c>case 254</c> 调 <c>sub_14005CF70(…, p_n5057, i)</c> ⇒ <c>a3 = p_n5057</c>，
/// 与所有业务 handler 拿到的是<b>同一个指针</b>。</item>
/// <item>偏移对撞：<c>sub_140395E60</c>（<c>0x22 Get</c>）读 <c>a2+3</c>/<c>a2+4</c>，
/// 与重写版 <c>ItemFamilyProtocol</c> 的 <c>帧[3]</c>/<c>帧[4]</c> <b>逐条对上</b>
/// （帧下标 0 = 头字节）；<c>0xD0</c> 族 <c>switch (p_n5057[3])</c> 亦同。</item>
/// </list>
/// ⇒ <c>a3[0]</c> 就是外层头字节，<c>a3[4..5]</c>/<c>a3[6..]</c> 是**绝对帧偏移**，
/// 默认值 4/6 <b>无需重算</b>。<see cref="ParseWithBasis"/> 仍保留（便于将来证伪），
/// 但<b>不再需要以「假定」名义打日志</b>。</item>
/// <item>★★ <b>0xFE 帧的外层头唯一确定为 <c>C2</c></b>：head 在 <c>[3]</c>（C1/C3 在 <c>[2]</c>），
/// 而伪码读的 <c>[4..5]</c> 紧跟 head —— 若外层是 C1，<c>[3]</c> 会白空一格、与「紧跟」不符。
/// ⇒ 形状 = <c>C2 &lt;lenHi&gt; &lt;lenLo&gt; FE &lt;u16Hi&gt; &lt;u16Lo&gt; &lt;payload&gt;</c>。
/// <b>这也解释了官方文档的 <c>C2 FE</c></b>：C2 是外层头、FE 是帧内 head，两者本来就相容
/// （规格 §八·五 记的「官方文档自相矛盾」由此消解）。</item>
/// </list>
///
/// <h3>待办</h3>
/// <para>✅ <b>分帧器已修</b>（2026-09-19）：<c>tools/gs_wire_proxy.py::frame_size()</c> 的
/// C2/C3 配对曾与伪码相反（旧「C1/C2 短、C3/C4 长」是 OpenMU 的奇偶规则，<b>不是本机</b>）。
/// 已按 <c>sub_14048DC70</c> 的位测试改为 <b>C1/C3 短、C2/C4 长（大端）</b>，
/// 并加了失步状态与 <c>0xFE</c> 帧识别；回归见 <c>tools/_selftest_wire_proxy_framing.py</c>。</para>
///
/// <para>⬜ <b>仍缺 <c>0xFE</c> 的 live-original 真帧</b> —— 但阻塞点已从「分帧器错」变成
/// 「抓包只走到握手阶段」（重分帧后 24529 字节里 24492 仍是裸字节，
/// 全是 <c>5a …</c> 防挂握手 + 未成帧的密文）。修好分帧器后，
/// 干净流已能完美分帧（<c>live_capture_2026-09-18.json</c> 的 client→gs：48 字节 → 2 帧 0 裸字节）。</para>
///
/// <para><b>⚠ 其它未经取证的口径（登记在规格 §八）</b>：返回值的消费方语义（<c>sub_14005CF70</c> 是裸
/// <c>return</c>，消费方在 CG 主分发器，调用者侧未读）· 长度字段不在帧内（用接收长度实参 <c>n6</c>）。</para>
/// </summary>
internal static class ScriptPacketChannel
{
    /// <summary>CG 一级码：脚本自定义包通道。</summary>
    public const byte CgScriptPacket = 0xFE;

    /// <summary>
    /// 负载起点的<b>默认</b>取值（伪码 <c>v7 = a3 + 6</c>）。
    /// ★ <c>a3 = 帧首</c> 已取证（见类注释），故该默认值即<b>正确值</b>。
    /// 需要别的基准时用 <see cref="ParseWithBasis"/>。
    /// </summary>
    public const int DefaultPayloadOffset = 6;

    /// <summary>
    /// 长度门的<b>默认</b>取值（伪码 <c>if (n6 &lt; 6) return 0</c>）。
    /// ⚠ 同 <see cref="DefaultPayloadOffset"/>：这个 <c>6</c> 是「<c>a3</c> 为帧首」假定下的产物。
    /// </summary>
    public const int DefaultMinimumLength = 6;

    /// <summary>
    /// <b>子头</b>（sub-header）字段偏移的默认取值（伪码 <c>*(_WORD *)(a3 + 4)</c>）。
    ///
    /// <para>★ <b>2026-09-19 改名</b>：原叫 <c>DefaultHeadOffset</c>，但它指向的**不是**路由 head
    /// —— 路由 head 是 <c>0xFE</c>（在 <c>[2]</c> 或 <c>[3]</c>），而这里是 <c>[4..5]</c> 的一个 u16。
    /// 两处都叫 "head" 会在调用点造成误读，故改名为 <c>SubHeader</c>。</para>
    /// </summary>
    public const int DefaultSubHeaderOffset = 4;

    /// <summary>帧[2] 是否为脚本包通道。</summary>
    public static bool IsScriptPacket(byte code) => code == CgScriptPacket;

    /// <summary>
    /// 路由 head 的偏移 —— 随**外层头**而定（依据 <c>sub_14048DC70</c> 与 <c>MuPacketFrame.Parse</c>）：
    /// C1/C3 → <c>[2]</c>；C2/C4 → <c>[3]</c>。
    /// </summary>
    /// <returns>无法判定外层头时返回 -1。</returns>
    public static int RoutingHeadOffset(ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 1)
        {
            return -1;
        }

        return packet[0] switch
        {
            0xC1 or 0xC3 => 2,
            0xC2 or 0xC4 => 3,
            _ => -1,
        };
    }

    /// <summary>
    /// 解析一个 <c>0xFE</c> 帧（用默认基准；<c>a3 = 帧首</c> 已于 2026-09-19 取证，见类注释）。
    /// </summary>
    public static bool TryParse(ReadOnlySpan<byte> packet, out ScriptPacketRequest request)
        => ParseWithBasis(packet, DefaultSubHeaderOffset, DefaultPayloadOffset, DefaultMinimumLength, out request);

    /// <summary>
    /// 用<b>显式基准</b>解析一个 <c>0xFE</c> 帧。
    ///
    /// <para><b>为什么保留这个口</b>：即便基准已取证，把它做成参数仍让调用点无法「默默地」
    /// 用一个数字，且将来若被证伪可单点改。默认值即正确值。</para>
    ///
    /// <para><b>字段提取（伪码直译，偏移由参数给出）</b>：</para>
    /// <list type="bullet">
    /// <item><c>RoutingHead</c> = 帧内 head（<c>[2]</c> 或 <c>[3]</c>）—— ★ <b>必须是 <c>0xFE</c></b>，
    /// 否则本函数返回 false。原版的 <c>sub_14005CF70</c> 自身不校验（上游分发器已判过），
    /// 但我们这个入口是**从线况直接调用**的，多一道校验能挡住「非 0xFE 帧被当成 Lua 包」。</item>
    /// <item><c>SubHeader</c> = <c>packet[subHeaderOffset..+2]</c> <b>大端</b>
    /// （伪码 <c>_byteswap_ushort</c>，<b>不是</b>台架自己的选择）。</item>
    /// <item><c>Payload</c> = <c>packet[payloadOffset..]</c>（伪码 <c>a3 + 6</c>）。</item>
    /// <item><c>TotalLength</c> = <paramref name="packet"/>.Length（伪码 <c>n6</c>，接收长度）。</item>
    /// </list>
    /// </summary>
    /// <param name="packet">整帧字节（基准已取证 ⇒ 就是帧首）。</param>
    /// <param name="subHeaderOffset">子头字段偏移（伪码 <c>+4</c>）。</param>
    /// <param name="payloadOffset">负载起点偏移（伪码 <c>+6</c>）。</param>
    /// <param name="minimumLength">长度门（伪码 <c>&lt; 6</c>）。</param>
    /// <param name="request">解析结果。</param>
    /// <returns>长度不足、越界、或路由 head ≠ <c>0xFE</c> 时返回 false。</returns>
    public static bool ParseWithBasis(
        ReadOnlySpan<byte> packet,
        int subHeaderOffset,
        int payloadOffset,
        int minimumLength,
        out ScriptPacketRequest request)
    {
        // 越界即视为长度门失败 —— 不做「部分解析」，避免产出半截真值。
        if (packet.Length < minimumLength
            || subHeaderOffset < 0
            || subHeaderOffset + 2 > packet.Length
            || payloadOffset < 0
            || payloadOffset > packet.Length)
        {
            request = default;
            return false;
        }

        // ★ 路由 head 校验：本入口是从**线况直接调用**的，必须确认这真是一条 0xFE 帧。
        //   原版 sub_14005CF70 自己不查（上游分发器已判过），但我们没有那道前置。
        //   缺了这一步，`new byte[6]`（全零）也会被当成合法 Lua 包 —— 实测过。
        int routingOffset = RoutingHeadOffset(packet);
        if (routingOffset < 0 || routingOffset >= packet.Length
            || packet[routingOffset] != CgScriptPacket)
        {
            request = default;
            return false;
        }

        // 伪码：v6 = _byteswap_ushort(*(_WORD *)(a3 + 4)) ⇒ 大端读
        int subHeader = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(subHeaderOffset, 2));

        request = new ScriptPacketRequest(CgScriptPacket, subHeader, packet[payloadOffset..].ToArray(), packet.Length);
        return true;
    }

    /// <summary>
    /// 把负载追加进累加缓冲（伪码 <c>j_memcpy_0(::Src &lt;- v7, Size)</c> 的托管复刻）。
    ///
    /// <para>★ <b>「追加」是本质，不是实现细节</b>：<c>::Src_0</c> 游标只前移、从不归零，
    /// 所以连续多个 <c>0xFE</c> 包的负载在 Lua 侧是<b>一条连续流</b>。
    /// 把本方法写成「覆盖式赋值」会改变 Lua 看到的字节 —— 这是最容易写错的地方。</para>
    /// </summary>
    /// <param name="accumulator">累加缓冲（跨调用存活）。</param>
    /// <param name="payload">本次负载。</param>
    public static void Accumulate(List<byte> accumulator, ReadOnlySpan<byte> payload)
        => accumulator.AddRange(payload);

    /// <summary>
    /// 当前累加缓冲的<b>子头</b>（= 最后一个 <c>0xFE</c> 帧的 <c>a3[4..5]</c>）。
    ///
    /// <para>⚠ <b>语义登记</b>：<c>::Src</c> 是<b>跨包累加</b>的，但子头是<b>每包更新</b>的
    /// （伪码里 <c>v19 = v6</c> 每次重算，不是累加）。⇒ 「缓冲内容」与「当前子头」<b>生命周期不一致</b>。
    /// 原版怎么处理这个错配<b>未取证</b>（可能靠 Lua 侧每次读完自行清空，也可能本来就是设计缺陷）。
    /// 本骨架如实保留该错配，<b>不擅自加清空逻辑</b>。</para>
    /// </summary>
    public static int CurrentSubHeader(int lastFrameSubHeader) => lastFrameSubHeader;
}

/// <summary>解析后的 <c>0xFE</c> 脚本包。</summary>
/// <param name="RoutingHead">
/// 帧内路由 head —— 恒为 <c>0xFE</c>（在 <c>[2]</c> 或 <c>[3]</c>，随外层头而定）。
/// <see cref="ScriptPacketChannel.ParseWithBasis"/> 已校验过它，故此处是**已验证值**。
/// </param>
/// <param name="SubHeader">
/// <c>a3[4..5]</c> 大端 u16（伪码 <c>_byteswap_ushort(*(_WORD *)(a3+4))</c>）。
/// ★ <b>2026-09-19 改名</b>：原叫 <c>Head</c>，与「路由 head = 0xFE」撞名，易被误当路由判据。
/// 基准 <c>a3 = 帧首</c> 已取证，故这就是**帧内真实位置**。
/// 含义仍未取证 ⇒ 本字段只作<b>原样透传</b>给 Lua，<b>禁止</b>据此分支或做路由判断。
/// </param>
/// <param name="Payload"><c>a3[6..]</c> 的负载副本 —— 交给 Lua <c>Packet</c> 对象读的内容。</param>
/// <param name="TotalLength">整帧长度（含外层头）。</param>
internal readonly record struct ScriptPacketRequest(
    int RoutingHead,
    int SubHeader,
    byte[] Payload,
    int TotalLength);
