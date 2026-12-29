# JS D 域取证 —— 账号链业务语义（登录验号 / 摘要 / 状态记录 / SQL / 结果码）

> ★ **现值注（2026-11-06 复核）**：本表主体与行内「主侧证据」列＝**2026-10-24 实现快照**，行号不随现树维护（读法同 [JS-A.md](JS-A.md) 订正 C-8）；对拍语义（状态列）仍是原版×重写的真值判定，**不代表缺陷仍开**。机读现值唯一承载点＝[JS-D.json](JS-D.json)：登记缺陷 **10 条 = `verified_fixed` 9 + `documented_difference` 1（D-14 明文支基准的库形限制，`memb__pwd varchar(10)` 装不下 32 位摘要），0 open**，逐条证据锚见 JSON `defects[].fix_evidence`。开篇「`CaptureOnly=1` 不派发」段为当时事实——现交付前提已是 `CaptureOnly=0`（[统一总账](../JoinServer_总览_2026-10-27.md) 卷首），该前提失效段只作历史读。2026-11-05 真机 A/B 又改判/改码三处（明文支会话副本基准、`[46]=97` HWID 形状门、`[118]` 跳过支），现值见总账 §二「登录/口令/顶号」行。 **2026-11-06**：D-42（0x01 成功建会话记录）已闭合并改码（`TryAddLogin` insert-if-absent，字段面与微选择登记见 [JS-D.json](JS-D.json) D-42 行 2026-11-06 注），同族 0x02-accept/0x30-推送两支随此闭合；进世界链与 GS 配套收尾见 [联动台账](../../文档/跨服联动缺陷台账_2026-10-26.md) §13.8。

对照口径：主侧（S21 .NET 8 重写 `S21-JoinServer/src`）× S21 原版二进制伪码
（`S21/_s21_re/dumps/JoinServer/JoinServer_recovered.c`，行号记 `C:xxxx`）。旧季 S12/S13 不参与判定。

**先声明本域最大事实**：默认配置 `CaptureOnly = 1`（`JoinServer.ini:34`）下，
`JoinServerHost.cs:236-243` 把 **除 head 0x00 之外的所有帧只记日志、完全不派发**，
且 `Program.cs:104-106` 注入的是 `OfflineAccountRepository`。因此本域所有 SQL 条目
（读库与写库）**既是"潜伏代码"也是"永不到达"**：下表凡是判 `一致` 的 SQL/结果码条目，
其"在线一致"只在 `--capture-only 0` 或 `CaptureOnly = 0` 时成立。

字段偏移一律用**节点相对**口径（记录体在 `node+0x30..node+0xE7`，184 字节，见 `C:769-810`）。

| # | 对照项（职责/语句/分支） | 原版证据 | 主侧证据 | 状态 | 缺口 | 判定理由 | 影响 |
|---|---|---|---|---|---|---|---|
| D-01 | `SELECT memb__pwd FROM MEMB_INFO WHERE memb___id=…`：1 列 / 1 参，仅摘要支执行 | `FUN_14000b0d0 @ C:7839-7840`（`DAT_1402f7e80 != 0` 才走） | `SqlAccountRepository.cs:40-65`、`JoinServerHost.cs:532-542` | 一致 | P3（默认不可达） | 列集合（1 列 `memb__pwd`）、参数（1 个、账号）、调用时机（登录验号前、发帧前）逐条对上；主侧把 `varbinary` 转 32 位大写十六进制再解回 16B，语义等价 | 仅当 `MD5Encryption=1` 才有在线意义；默认 0 时该句不参与 |
| D-02 | `SELECT sno__numb,bloc_code FROM MEMB_INFO`：2 列 / 1 参，head 0x04 | `FUN_14000ccd0 @ C:8731-8752` | `SqlAccountRepository.cs:67-97`、`JoinServerHost.cs:723-733` | 一致 | P3 | 原版按列名取（`sno__numb` strncpy 13B→14B 槽、`bloc_code` atoi、列缺失取 `0xff`），主侧 `GetAccountRowAsync` 同两列 + `GetString(0)`/`ToByte(2)`；无漏列 | 仅默认配置下不可达 |
| D-03 | `SELECT sno__numb,memb__pwd,bloc_code,memb_guid,memb___id FROM MEMB_INFO`：5 列 / 1 参，head 0x40 | `FUN_14000d480 @ C:9204-9251` | `SqlAccountRepository.cs:67-97`、`JoinServerHost.cs:1064-1081` | 一致 | P2（`memb_guid` 读了不用，见 D-37） | 列序/集合完全一致，主侧按 ordinal 0..4 映射 `SerialNumber/Password/BlocCode/MemberGuid/AccountId`，5 列一个不缺；调用点同样在 `SELECT IP,HWID` 之后、`WZ_GetAccountLevel` 之前 | 无（列面完整）；`memb_guid` 的下游缺失另计 |
| D-04 | `SELECT IP,HWID FROM MEMB_STAT WHERE memb___id=…`：head 0x40 独有 | `FUN_14000d480 @ C:9147-9177`（IP→15B/0x10 槽、HWID→73B/0x4a 槽） | `SqlAccountRepository.cs:142-162`、`JoinServerHost.cs:1033-1038` | 一致 | P3 | 两列、一参、且只有 0x40 调用；宽度对得上（IP 16B 槽、HWID 74B 槽＝记录 `+0x58` / `+0x68`） | 默认配置下 `GetMembStatAsync` 恒 null ⇒ 0x40 恒回 25（见 D-11） |
| D-05 | `SELECT AccountIndex FROM AccountCharacter WHERE Id=…` 的**取不到行**分支 | `FUN_14000d480 @ C:9283-9292`（`SQLFetch==100` 时落到 `LAB_14000dbdb` ⇒ `[46]=0x19`） | `JoinServerHost.cs:1104`（`GetAccountIndexAsync` 返回 `-1` 后**无任何判断**，继续 `1106` 发成功帧） | 有差 | P1 | 原版把"AccountCharacter 无行"当成致命失败（回 25、不写记录）；主侧把它当成 `AccountIndex = -1` 的正常继续，仍发 `RestoreAccepted` 并建记录 | 角色表缺行的账号在原版进不了服，在主侧（开库模式）会被放行并把 `-1` 当 AccountIndex 回给 GameServer，`C1 20 30`/`C1 28 02` 携带的身份字段随之错值 |
| D-06 | `SELECT Account FROM BanMacInfo WHERE HardwareId=?`（1 个绑定参数，`SQL_CHAR`） | `FUN_14000b0d0 @ C:7919-7937`（先 `SQLBindParameter(…,1,1,1)`，`SQLFetch!=100` ⇒ `[46]=0x61`） | `SqlAccountRepository.cs:29-38`、`JoinServerHost.cs:522-531` | 加严 | P2 | 语义（有行⇒97）一致，但主侧把 **HWID 形状不合正则**（`JoinServerHost.cs:522-526`）也直接判 97；原版 `FUN_14000e620`（`C:7725`）返回 0 时是**跳过** BanMac 查询、继续走口令校验，不回 97 | 形状不合（小写 hex、缺段、长度≠0x47）的客户端在原版能继续登录，在主侧被判 HWID 封禁 |
| D-07 | `EXEC WZ_CONNECT_MEMB '%s','%s','%s','%s'`：调用点集合 + 参数语义 + 发帧/写库次序 | 3 点：`C:8487`（0x03，**发帧后**）、`C:8786`（0x04，**发帧后**）、`C:9279`（0x40，**发帧前**）；第 2 参恒为 `&DAT_144308198 + param_2*0x88`＝**本连接所属服**的名字 | `JoinServerHost.cs:1274-1279`（0x03）、`775-780`（0x04）、`1096-1101`（0x40）；`SqlAccountRepository.cs:187-203` | 有差 | P1 | 三点齐备、次序三点全对（0x03/0x04 先帧后库、0x40 先库后帧）、参数名 `@memb___id,@ServerName,@IP,@HarwareID` 也对；**但 0x03 的第 2 参主侧传 `target.Name`（目标服），原版传 `param_2` 所属槽＝源服名字** | 开库模式下每次跨服转移都把源服名写成目标服名，MEMB_STAT/MEMB_LOGIN 的 ServerName 列被系统性写错（这正是 D-07 注释里自认修过的同类"串列"缺陷的新实例） |
| D-08 | `EXEC WZ_DISCONNECT_MEMB '%s','%s','%s','%s'`：调用点集合与时机 | 本域 2 点：`C:8183`（head 0x02，发帧**前**）、`C:645-646`（清扫 `FUN_140002540`，日志后、踢帧前）；另有 `C:17549` 未归因 | `JoinServerHost.cs:650-658`（0x02，经 `CleanupSessionsAsync`）+ `1405-1410`；`SqlAccountRepository.cs:206-222` | 一致 | P3 | 两处职责与参数（账号、服名、记录 IP、记录 HWID）与顺序都对上；主侧清扫同样先写库再推 `C1 28 02` | 无功能差；`C:17549` 站点归属未取证（见剩余缺口） |
| D-09 | `EXEC WZ_GetAccountLevel '%s'`：3 调用点 + 结果列取法 | `C:8762`（0x04）、`C:8940`（0x05）、`C:9255`（0x40）；按列名取 `AccountLevel`（缺列⇒`0xffff`）、`AccountExpireDate`（strncpy 19B→20B 槽，缺列⇒全 0） | `SqlAccountRepository.cs:99-134`、`JoinServerHost.cs:735/822/1085` | 有差 | P3 | 调用点集合与"无行 vs 缺列"两档默认值都对（主侧 `reader` 无行⇒null、第 0 列 DBNull⇒`0xFFFF`、`FormatExpireDate` 19 字符）；差异在**取列方式**：原版按列名，主侧按 ordinal 0/1 | 存储过程一旦多返回一列或换列序，主侧静默读到错列；正常库上无差 |
| D-10 | `EXEC WZ_SetAccountLevel '%s','%d','%d'` 参数集（dispatcher case 0x11） | `C:7301-7308`：`(账号＝req+6, 等级＝u16 req+0x12, 到期 DWORD＝req+0x14)`，取返回值但**不回任何帧** | `JoinServerHost.cs:880-899`、`SqlAccountRepository.cs:224-223` 区（`224-236`） | 一致 | P3 | 三参与顺序（account/level/expireTime）取证一致，主侧 `unchecked((int)expireTime)` 保住了无符号语义；同样不回帧 | 无 |
| D-11 | 默认配置下整条账号链是否可达 | 原版无条件执行全部 SQL 与状态机 | `JoinServer.ini:31-34`、`Program.cs:88-106`、`AccountRepository.cs:51-70`、`JoinServerHost.cs:236-243` | 缺失 | **P0** | `CaptureOnly=1` 时帧派发被 `HeadCode != 0x00` 整体拦下：0x01/0x02/0x03/0x04/0x05/0x40/0x10/0x11/0x20/0x30 全部**不处理、不回帧**；即使放行，仓储也是 `OfflineAccountRepository`（读回 null/-1、写空操作）⇒ 0x01 恒 2、0x04 恒 2、0x40 恒 25 |  shipped 默认值下端到端不可用；ini 自述"run in-memory state machines, but perform NO database writes"与代码不符（代码连状态机也不跑） |
| D-12 | 连接方式换代 + 原版 SQL 文本拼接面 | 全篇 `FUN_140016ea0(&PTR_PTR_14002c910, "…'%s'…", 账号)` 直拼；ODBC DSN `MuOnline` | `SqlAccountRepository.cs:16-27`（`DbServer/DbUser/DbPassword`）+ 全句参数化 | 一致 | 原版缺陷 | 实现换代按口径判一致；拼接注入面属原版缺陷（账号已在 `C:7630-7653` 过白名单，实测可利用面窄），主侧参数化后不存在该面 | 主侧无注入面；记录为原版缺陷 |
| D-13 | 摘要开关的取值来源与极性 | `C:7795` `if (DAT_1402f7e80 == 0)` ⇒ 记录口令比对支；`!= 0` ⇒ `SELECT memb__pwd` 摘要支 | `JoinServerOptions.cs:134`（`MD5Encryption`）、`JoinServerHost.cs:532-553` | 一致 | P3 | 极性对齐：`true`（非 0）走摘要、`false` 走另一支；ini 默认 0 与原版现场值一致 | 无 |
| D-14 | 明文支的**比对基准** | `C:7797` `FUN_14001d642(req+0x11, &local_1b0)`，`local_1b0` ＝ 记录 `+0x48` 的口令（由 `C:9226-9234` 在 0x40 从 `memb__pwd` 拷进记录） | `JoinServerHost.cs:543-553`（`GetPasswordHashAsync` 现查 `MEMB_INFO.memb__pwd`）、`601-611` | 有差 | **P1** | 原版明文支**根本不查库**，比的是状态记录里的口令副本；主侧比的是 DB 现值 ⇒ 责任来源不同 | ①开库模式下改过密码的在线会话，原版仍放行、主侧判 0；②默认仓储下主侧恒 2；③原版在记录口令为空时行为与"库中口令为空"不可互换 |
| D-15 | 自定义摘要：1 字节账号键 + 按键索引的 MD5 初值表 | `C:7889-7902`（`key = (Σ(0x11+c) − 0x11*len − 0x56) & 0xff`，`*(char*)` **有符号**）、`FUN_140001550 @ C:134-152`（`key<0x100` 时从 `DAT_1400220b0..bc + key*16` 载入 4 个初值字） | `WzMd5.cs:347-357`（`(sum − 86) & 0xFF`）、`WzMd5.cs:94-277` 区（256 组×4 字初值表）、`JoinServerHost.cs:539` | 有差 | P3 | 键公式与"按键取定制 IV"的机制逐字对上（86＝0x56）；差在**求和的字节符号性**：原版用 signed char，主侧用 UTF-16 `char` 值 | 仅含 ≥0x80 字节的账号（异常/非法输入）算出不同键；对合法 ASCII 账号无差 |
| D-16 | `memb__pwd` 十六进制解码宽度与取不到列的兜底 | `C:7846-7887`：列名找不到 ⇒ 16 字节全 0；否则按半字节解码，`while (i < 0x10)` ⇒ **正好 16 字节** | `SqlAccountRepository.cs:58-64`（`byte[]→ToHexString` / string 原样）、`WzMd5.cs:465-476`（`TryParseStoredDigest` 失败⇒false） | 一致 | P3 | 宽度 16B 一致；"列缺失/解析失败"在主侧表现为 `Verify` 返回 false（⇒0），原版是拿全 0 摘要去比（⇒多半不等，也是 0） | 无 |
| D-17 | 口令按**原始字节**参与比对（2026-11 修过，本轮复核） | `C:7797` 传 `req+0x11` 裸指针、`C:7901` 亦传裸帧指针给摘要 | `JoinServerHost.cs:511-515`（`login.PasswordBytes` 直传）、`601-611`（`SequenceEqual` 原始字节）、`WzMd5.cs:465`（raw 重载） | 一致 | P3 | 复核结论：当前树仍按帧窗口字节比对，未再经 ASCII/字符串转码；`passwordBytes.Length==0` 时才回落 UTF8 解码（不影响非空口令） | 高位字节口令不再被转码吃掉 |
| D-18 | 账号字符白名单：两道掩码 | `C:7630-7632`（`c<0x28` 且命中 `0x8500000000` ⇒ 拒，位集＝`{32,34,39}`＝空格/双引号/单引号）、`C:7636-7653`（`0x7fffffe03ff >> (c-0x30)` 放行 `0-9`/`A-Z`，`(c+0x9f)<=0x19` 放行 `a-z`） | `JoinProtocol.cs:930-949` | 一致 | P3 | 主侧显式拒 `' ' " '` 三者 + 只放行 `[0-9A-Za-z]`，与两处掩码的**集合**完全一致（`_ - . @` 现已被拒） | 无；残留见 D-21（第一道掩码原版不打日志） |
| D-19 | 账号大小写归一化的**方向**（影响入库值与记录键） | `C:7604-7611`/`C:8670-8677`/`C:9098-9105`/`C:740-745`：对帧内账号做 `std::ctype` 归类改写后使用；掩码由 `FUN_140003bc0` 给出 | `JoinProtocol.cs:915-919`（`ToLowerInvariant`）、`AccountRegistry.cs:84`（`OrdinalIgnoreCase`） | 证据不足 | P2 | 静态无法判定原版是 `upper` 还是 `lower`（伪码把 `ctype::is` 的返回值当字节写回，已失真）；作为**记录查找键**主侧靠 `OrdinalIgnoreCase` 抵消了方向；但作为 **SQL 实参**方向仍会外泄 | 若库排序为二进制/区分大小写，`@account` 传小写而列里存大写 ⇒ 主侧读不到行、登录恒 2 |
| D-20 | 请求 `[0x76]` 阻塞位 | `C:7791-7794`：置位则 `FUN_148cb827c(); return;` —— **不回帧** | `JoinServerHost.cs:498-506` | 一致 | P3 | 主侧同样"命中即 return 且不发帧"，只落一条 Warn | 无（2026-11 已定案项，当前树仍成立） |
| D-21 | AntiDup 非法字符告警链的**动作与日志覆盖面** | `C:7639-7649`：第二道掩码命中才 `FUN_140019bf0(1,"[AntiDup]warning …")`；`C:7630-7632` 第一道直接 `goto LAB_14000b3f8`（**不打印**）；两者都是 `[46]=2` + 发 80B 帧 + `return`，不关连接 | `JoinServerHost.cs:517-521`（两条路径合并成一条 Warn + `result=2`）、`591-593`（发帧） | 有差 | P3 | 拒绝动作、结果码、是否回帧、是否断线四项一致；差异是主侧对"空格/引号"这一支也打日志（原版静默） | 仅日志面差异，运维可按原版对齐去噪 |
| D-22 | 184B 状态记录的**创建点唯一性** | `FUN_1400029c0` 调用点全集：`C:7298`(0x10)、`C:8527`(0x03)、`C:8727→8827`(0x04)、`C:9334`(0x40)；0x01 区间 `C:7472-7943` **零命中** | `JoinServerHost.cs:1115`（`_accounts.Login` **唯一**调用点，在 0x40 尾部）、`AccountRegistry.cs:117-147` | 一致 | P3 | 复核 2026-11 定案顺序「记录只能由 0x40 创建」：当前树仍成立（`Login()` 无第二调用点，0x01 只读） | 无 |
| D-23 | 记录只读查询 `FUN_140002750` 的读点与 0x40 的反向门 | `C:7790`(0x01)、`C:8164`(0x02)、`C:8388`(0x03)、`C:8720`(0x04)、`C:8932`(0x05)、`C:9145`(0x40，**查到即失败** `C:9146`→`[46]=0x19`) | `JoinServerHost.cs:517…` 区各 handler：`AccountRegistry.cs:155`（`HasRecord`）/`162`/`215`/`346`/`Find`；0x40 用 `JoinServerHost.cs:1026-1030` | 一致 | P3 | 六个读点齐备，且 0x40 的门在主侧确实**反置**（有记录⇒回 25），0x05 无记录时确实**不回帧**（`JoinServerHost.cs:816-820`） | 无 |
| D-24 | 记录写回 `FUN_1400029c0` 的语义（upsert）与写点 | `C:897`（临界区）、`C:924-931`（FNV-1a `0xcbf29ce484222325/0x100000001b3`）、`C:934-946`（找到⇒覆盖 / 没有⇒插入），拷贝 184B（`param_2[0..0x16]`） | `AccountRegistry.cs:82-84`（`ConcurrentDictionary`）、`117-147`（`_sessions[key] = session`＝upsert）、`258-303`、`311-338`、`346-384` | 一致 | P3 | 四个写点各自对应主侧四个显式提交方法，且都是"整条覆盖"语义；主侧另带 `Generation` 代数用于陈旧清扫（原版由节点删除天然满足） | 无 |
| D-25 | 记录字段偏移表逐个对齐 | 拷贝区间 `C:769-810`＝`node+0x30..0xE7`；已坐实 `+0x40` AccountIndex（`C:9295`）、`+0x48` 口令 16B（`C:9226-9234`，被 `C:7797` 读）、`+0x58` IP、`+0x68..0xB1` HWID 74B、`+0xB2` UserIndex（`C:7819`、`C:8165`）、`+0xB4` memb_guid（`C:9297`）、`+0xB8` 所属服码、`+0xBA` 换服标志、`+0xBC` 置位 tick、`+0xC0/0xC2/0xC4/0xC6/0xC7` 请求 `+0x2c/0x2e/0x30/0x32/0x33` 回声、`+0xC8..0xD7` 16B 戳、`+0xD8/+0xDC` 限速窗/计数、`+0xE0..E2` 请求 `+0x36/0x37/0x38` | `AccountRegistry.cs:6-68`（字段表注释 + `AccountSession` 26 个字段） | 有差 | **P1** | 绝大多数偏移有对应建模字段；**两处空**：①`+0x48` 口令副本无建模字段（因此 D-14 才改成现查库）；②`+0xB4` `memb_guid` 完全未存未回 | 口令副本缺失使明文登录支的比对基准从"会话快照"变成"库现值"（行为差）；guid 缺失见 D-37 |
| D-26 | 16B 换服戳：0x03 生成/写入、0x04 校验 | `C:8477-8483`（`tick`、`tick%10000`、`tick%0x309`、`tick%0x22cf`）→ 同时进响应 `[52..67]`（`C:8493-8496`）与记录 `+0xC8`（`C:8523-8526`）；`C:8727-8730` 校验请求 `+0x20..0x2F` | `JoinProtocol.cs:614-622`（四个模数逐一同值）、`JoinServerHost.cs:1173/1183`、`AccountRegistry.cs:162-172` | 一致 | P3 | 生成式（含三个模数常量）、"响应与记录同源"、"0x04 全 16 字节比对"三点都实装且一致 | 无 |
| D-27 | 换服标志（`+0xBA`）与置位 tick（`+0xBC`）的读点 | 置位：`C:8491-8492`（0x03）；读取：`C:8173-8174`（0x02 要求"标志为 0 或距今 >29999"）、`C:8727`（0x04 要求标志为 1）、`C:636-638`（清扫要求标志为 1 且 >30000）；清除：`C:8792-8793`（0x04）、`C:7278-7297`（0x10） | `AccountRegistry.cs:242-246`（0x03 要求标志为 0）、`162-172`（0x04 要求为 1）、`447-468`（清扫）、`311-338`、`346-384`；**0x02 用 `JoinServerHost.cs:639-643` 的 `_lastDisconnectUtc`** | 有差 | P2 | 0x03/0x04/清扫三处一致；0x02 的门换了载体：原版问"这条记录是不是刚被 0x03 置过标志"，主侧问"这个账号上次**断线**是不是 30 秒内" | 原版"移动后 30 秒内禁止 0x02"在主侧变成"30 秒内重复 0x02 才拒"，两者触发的帧不同（正常在线玩家主动下线主侧仍会放行，原版若刚换服则拒） |
| D-28 | head 0x01 `[46]` 结果码写入点全集 | 6 个写点：`C:7625`=1（默认/成功）、`C:7646`=2（非法字符）、`C:7800`=3（重复登录）、`C:7835`=0（口令不符）、`C:7912`=2（SQL/取行失败）、`C:7937`=0x61（HWID 封禁） | `JoinProtocol.cs:37-40`（只有 1/0/2/0x61）、`JoinServerHost.cs:498-553` | 有差 | **P1** | 主侧四个值齐、语义与 A/B 真值表一致；**唯独 `3` 在全仓无写者**（`LoginDuplicate` 常量都不存在） | 重复登录场景主侧回 1（放行）而不是 3（踢旧会话），双开窗口打开 |
| D-29 | `result=3` 分支到帧级：触发条件、踢谁、发几帧、顺序 | `C:7798-7833`：口令比对命中 ⇒ `local_1ea=3`；`C:7802` 先把自己的 80B `C1 50 01` 发给请求连接；`C:7803-7814` 扫 400 槽会话表找"槽所属服码 == 记录 `+0xB8`"的旧连接；`C:7816-7828` 向**那条旧连接**推 `C1 20 30`（长度 0x20：`[4..5]`=记录 `+0xB2`、`[6..16]`=账号、`[24..31]`=记录 `+0x40` AccountIndex）；`C:7829/7832` 返回 | `JoinProtocol.cs:828-857`（`BuildForceLogout` 存在）、**全仓无调用点**（`JoinServerHost.cs` 检索 `BuildForceLogout` 0 命中） | 未复刻 | **P1** | 该分支在主侧完全不存在：既不发 3，也没有第二帧；且既有 builder 按已定案规格整体偏一字节（`[3..4]/[5..15]` vs `[4..5]/[6..16]`），补调用点时须同步改 | 玩家重复登录时原版是"给旧 GameServer 一帧强制下线 + 给新连接 result=3"，主侧两者全无 ⇒ 旧客户端会话悬挂 |
| D-30 | head 0x04 `[42]` 结果码全集 | 3 个值：`C:8686`=1（默认，成功路径在 `C:8783` 发帧时仍为 1）、`C:8833`=2（`MEMB_INFO`/`WZ_GetAccountLevel` 无行）、`C:8837`=4（记录不存在 / 标志为 0 / 戳不符） | `JoinProtocol.cs:74-76`、`JoinServerHost.cs:710-746`、`752-769` | 一致 | P3 | 三个值各有唯一对应分支，顺序（先帧后写库、后清标志）也对；2 的两条来源（MEMB_INFO 空 / 等级空）主侧拆成两个 return，落值同为 2 | 无 |
| D-31 | head 0x03 `[43]` 结果码全集 | 3 个值：`C:8360`=1（默认，成功）、`C:8393`=0（记录/归属/标志门、目标服满、容量拒绝）、`C:8412`=0x37(55)（限速命中） | `JoinProtocol.cs:83-85`、`JoinServerHost.cs:1201/1216/1225/1263`（0）、`1242`（55）、`1271`（1） | 一致 | P2（55 的载荷见 D-35） | 三个取值都发得出，触发集合也覆盖门失败/满员/限速；差异在 55 的**条件与附加字段**，单列 D-35 | 值面完整 |
| D-32 | head 0x02 `[32]` 结果码全集 + `req+0x30` 直通门 | `C:8131`=1 默认；`C:8166/8170/8226`=0；**`C:8132` 若 `req[0x30] != 1` 才做全套校验** ⇒ 该字节为 1 时直接跳到 `C:8233` 发 `result=1`，**不跑 `WZ_DISCONNECT_MEMB`、不删记录** | `JoinProtocol.cs:66-67`、`JoinServerHost.cs:632-663` | 有差 | P2 | 1/0 两值齐；但主侧无 `req+0x30` 直通门，所有 0x02 一律走校验 + 写库 + 删记录 | 使用"强制断线"标志的 GameServer 指令在原版是纯回执（不动库、不动状态），在主侧会真的清会话并写 `WZ_DISCONNECT_MEMB` |
| D-33 | head 0x05 响应字段（`[4..5]`、`[6..16]`、`[24..31]`、`[32..33]`、`[34..53]`）与两级默认 | `C:8934-8939` 回声、`C:8944`=0（无行⇒等级 0）、`C:8949`=0xffff（有行缺列）、`C:8961`（`AccountExpireDate` strncpy 19B→20B 槽）、`C:8966` 发帧；无记录时 `C:8932-8933` 直接 return 不回帧 | `JoinProtocol.cs:624-638` + `BuildAccountLevelResponse`（`661` 起）、`JoinServerHost.cs:810-838` | 一致 | P3 | 承载帧宽 0x38、到期日 20B 槽、"无行 0 / 缺列 0xffff"两档、以及"无记录不回帧"四点全对 | 无 |
| D-34 | 0x03 容量门 `Cur < Max` 的严格性 | `C:8399-8404`：会话表 `slot+0x1d8 < slot+0x1dc`；`C:7310-7311`（case 0x20）写这两个字；从未上报 ⇒ 0<0 假 ⇒ 判满 | `JoinServerHost.cs:1220-1227`（`target.UserCount >= target.MaxUsers` ⇒ 拒）、注释 `1205-1211` | 一致 | P3 | 复核 2026-11 定案：主侧已删自造兜底，判定为**严格小于**且 0/0 判满，与原版同 | 无 |
| D-35 | 0x03 `result=55` 限速表与剩余秒数回写 | `C:8405-8423`：仅当 `req[0x34]==1`；按 `req[0x35]` 取 `DAT_1402f7e68[4*i]`（间隔秒）、`DAT_1402f7e70[4*i]`（最大次数）、`DAT_1402f7e78`（窗口）；计数器落在记录 `+0xD8`（窗起点）/`+0xDC`（次数）；命中时 `[43]=0x37` 且 `C:8413` `local_1c4 = (间隔*1000 − 已过)/1000` 即响应 **`[68..71]`＝剩余秒** | `JoinProtocol.cs:579-605`（`[68..71]` 从不写；仅 `status==1` 才写 `[44..67]`）、`JoinServerHost.cs:1232-1245`（单一 `ConnectShortRateLimitMs`，键在 **连接** 而非记录）、`JoinServer.ini:46-50`（默认 0＝不启用） | 有差 | P2 | 值 55 发得出，但：①载体错（原版按账号记录计次，主侧按 TCP 连接）②三张表退化为一个标量且默认 0 ⇒ 在线等价于"无限速"③剩余秒不落 `[68..71]` | GameServer 拿不到重试倒计时；默认配置下重连轰炸不受限（原版受限） |
| D-36 | 0x03 源/目标服类型四分支（DEL / CHANGE / 容量门 ADD） | `C:8424-8462`（按 `req+0x2c`、`req+0x2e` 在 `DAT_1483257a0` 树上取节点 `+0x24` 标志）；`C:8463-8471`：源 0→目标 1 走 `FUN_140005b70`(DEL)、其余走 `FUN_1400060d0`(CHANGE)；`C:8530-8535`：源 1→目标 0 才用 `FUN_140006730` 比 `DAT_1483257c0`，超了 ⇒ `[43]=0` | `JoinServerHost.cs:1247-1267`（`_connections.Transition`，注释即该三分支）、`HardwareIdExceptionList.cs` | 一致 | P3 | 四分支的触发组合与"只有 FreeServer→ServerLimit 才查 HWID 上限"一致；拒绝值同为 0 | 无 |
| D-37 | head 0x40 的 `bloc_code == 1` 拦截与 `memb_guid` 承载 | `C:9236-9244`（`memb_guid` atoi，缺列⇒`-1`）、`C:9245-9251`（`bloc_code`，缺列⇒`-1`）、`C:9254` `if (bloc_code == 1) goto LAB_14000dbdb`（⇒25）；`memb_guid` 在 `C:9297` 写进记录 `+0xB4` | `JoinServerHost.cs:1075-1081`（`row.BlocCode == 1` ⇒ 25）；记录侧 `AccountRegistry.cs:40-65` **无 guid 字段**、`SqlAccountRepository.cs:84` 读了 `guid` 却无人使用 | 未复刻 | P2 | 拦截点（仅 0x40、值 1 精确匹配、缺列不误拦）完全一致；`memb_guid` 的"存入记录并供后续帧/校验使用"这一职责在主侧为空 | 依赖 guid 的下行链路（GameServer 侧账号唯一标识）拿不到值；本域内不阻断登录 |
| D-38 | `RestoreUsesMembPwd`（原版 `byte_1402f7e63`）两支凭证与承载宽度 | `C:9209-9225`：为 1 时取 `memb__pwd`、否则取 `sno__numb`，两者都 `strncpy_s(&local_138, 0xe, …, 0xd)`（14B 槽）；两支都继续读 `memb__pwd` 到 `+0x48`（`C:9226-9234`） | `JoinServerOptions.cs:62/144`、`JoinServerHost.cs:1071-1073`、`JoinProtocol.cs:504-520`（写在响应 `[32..45]`） | 一致 | P3 | 开关语义、默认支（`sno__numb`）、14/16 字节宽度、"无论哪支都把 memb__pwd 拷进记录"三点，主侧前两点一致（第三点因 D-25 无记录口令字段而缺） | 与 D-14/D-25 同源 |
| D-39 | 记录清除点与"踢旧会话"帧 | 删除：`C:8190`（0x02，`FUN_140005b70`）、`C:651`（清扫）；清扫额外在 `C:649-650` 调 `FUN_14000dc30` 推 `C1 28 02`（`[4..5]`=`+0xB2`、`[6..16]`=账号、`[24..31]`=`AccountIndex`、`[32]=0`）；**0x02 自身只回一帧**（`C:8187-8189`） | `JoinServerHost.cs:646-658`（0x02 删记录后 `CleanupSessionsAsync` 又推一帧 `1430-1432`）、`1353-1356`（清扫）、`260-261`（连接关闭删除） | 有差 | P2 | 删除点齐（主侧另有点 260 的"连接关闭即删"，本域伪码未覆盖，不下判）；但 0x02 路径主侧**多发一帧 `C1 28 02`**，且该帧 `[24..31]` 传 0 而非 AccountIndex | GameServer 在同一账号主动下线时收到两帧 C1 28 02（一帧 result=1、一帧 result=0），可能出现"重复踢线/误判下线" |
| D-40 | 主侧自造分支普查（原版无该职责） | — | `JoinServerHost.cs:522-526`（形状不合⇒97，见 D-06）、`639-643`（`_lastDisconnectUtc`，见 D-27）、`564-574`（`LoginWritesConnectMemb`）、`1232`（`ConnectShortRateLimitMs`）、`JoinProtocol.cs:957-982` | 加严 | P3 | `LoginWritesConnectMemb` 默认 false ⇒ 与原版"0x01 不写 CONNECT"一致（兼容开关本身不算差）；`ConnectShortRateLimitMs` 默认 0 ⇒ 与原版限速语义不等价（D-35）；其余两项是真自造门 | 三处自造门中两处会改变原版可放行的输入集，已在 D-06/D-27 落判 |

## 缺陷登记

1. **D-11（P0）默认配置整条账号链不派发。**
   触发条件：使用随包 `JoinServer.ini`（`CaptureOnly = 1`）直接起服。
   现象：`JoinServerHost.cs:236-243` 只放行 head 0x00，其余帧仅打 `[CaptureOnly] observed` 日志；
   GameServer 登录后永远收不到 `C1 50 01`，`0x40/0x03/0x04` 全链路不可达。
   修法：①`JoinServer.ini` 的默认值翻成 `CaptureOnly = 0`（并把"仅写库关闭"这层含义单独交给一个 `DisableDbWrites` 开关），
   或 ②保留 `CaptureOnly` 但把门改成"只关写库、照常派发与回帧"。二选一即可，但**注释与代码必须同一事实**。
   验证：`--capture-only 1` 下让 GameServer 发 `C1 50 01`，断言收到 80B 回帧；`--capture-only 0` 下断言 SQL Profiler 出现十条语句全集。

2. **D-29 + D-28（P1）`result=3` 重复登录分支未复刻。**
   触发条件：账号已有状态记录（0x40 建过）且本次登录口令与该记录命中。
   修法：在 `JoinProtocol.cs:37-40` 增 `LoginDuplicate = 3`；`ProcessLoginAsync` 在口令通过后、发自身 80B 帧**之后**，
   按记录的 `ServerCode`（`AccountSession.ServerCode`＝节点 `+0xB8`）找属主连接，向该连接推 `BuildForceLogout(UserIndex, account, AccountIndex)`；
   `BuildForceLogout`（`JoinProtocol.cs:841-857`）需先按已定案规格修偏移：`[4..5]`＝UserIndex、`[6..16]`＝账号、`[24..31]`＝AccountIndex、长度 0x20。
   验证：同账号两次 0x01（中间不发 0x02），断言第二次收到 `[46]=3` 且属主服收到一帧 `C1 20 30 …`。

3. **D-14 + D-25（P1）明文登录支比对基准错源。**
   触发条件：`MD5Encryption = 0`（即随包默认）。
   现象：原版比的是状态记录 `+0x48`（0x40 从 `memb__pwd` 拷入的会话快照）；主侧现查 `MEMB_INFO`。
   修法：给 `AccountSession` 增加 `Password`（16B，对应 `+0x48`）与 `MemberGuid`（`+0xB4`）字段，
   `_accounts.Login()`（`JoinServerHost.cs:1115`）落 `row.Password`；`ProcessLoginAsync` 的非摘要支改为
   `_accounts.Find(account).Password` 比对，记录不存在时走原版 `C:7790` 的"直接 return 不回帧"。
   验证：改库中 `memb__pwd` 后立刻用旧口令重登，原版放行、修复后主侧也应放行。

4. **D-07（P1）0x03 的 `WZ_CONNECT_MEMB.ServerName` 传成目标服。**
   触发条件：任何跨服转移成功。
   现象：原版第 2 参恒为**本连接所属槽**的名字（`&DAT_144308198 + param_2*0x88`，`C:8488`）；主侧 `JoinServerHost.cs:1276` 传 `target.Name`。
   修法：改传 `_servers.FindBySlot(connection.Id)?.Name ?? "undefined"`。
   验证：A 服→B 服转移后查 `MEMB_STAT`/`MEMB_LOGIN`，ServerName 应为 A。

5. **D-05（P1）0x40 在 `AccountCharacter` 无行时仍放行。**
   触发条件：账号有 `MEMB_INFO` 行但没有 `AccountCharacter` 行。
   现象：原版 `C:9283-9292` 落入 `LAB_14000dbdb` ⇒ `[46]=0x19` 且不建记录；主侧 `JoinServerHost.cs:1104` 拿到 `-1` 继续发成功帧。
   修法：`if (accountIndex < 0) { await RejectAsync("AccountCharacter row missing"); return; }`。
   验证：删角色表行后发 0x40，断言收到 `[46]=25`。

6. **D-35（P2）0x03 限速的载体、表与剩余秒。**
   触发条件：`req[0x34]==1` 的重连轰炸。
   现象：主侧键在 TCP 连接、单一阈值且默认 0；`[68..71]` 剩余秒从不写。
   修法：把窗口起点/次数移到 `AccountSession.RateWindowStart/RateCount`（字段已存在但 `CommitMove` 传死值 0，`JoinServerHost.cs:1310-1311`），
   按 `req+0x35` 建 3×256 表；55 路径写 `BinaryPrimitives.WriteUInt32LE(packet.AsSpan(68,4), remainingSeconds)`。
   验证：连续两次 0x03（间隔小于表值），断言第二次 `[43]=55` 且 `[68..71]` 非 0。

7. **D-32（P2）0x02 的 `req+0x30 == 1` 直通门缺失。**
   现象：原版该字节为 1 时只回 `result=1`，不写库、不删记录；主侧一律走完整清理。
   修法：`HandleDisconnectAsync` 开头加 `if (disconnect.ForceFlag == 1) { 回 1; return; }`（需先在 `TryParseDisconnect` 暴露 `[0x30]`）。
   验证：置 `req[0x30]=1` 发 0x02，断言无 `WZ_DISCONNECT_MEMB`、记录仍在。

8. **D-27 / D-39（P2）0x02 的 30 秒门换载体 + 重复帧。**
   现象：原版读记录 `+0xBA/+0xBC`，主侧读 `_lastDisconnectUtc`；且主侧额外向属主推一帧 `C1 28 02`（`[24..31]` 传 0 而非 AccountIndex）。
   修法：门改判 `record.MoveFlag && now-record.MovedUtc < 30s`；`CleanupSessionsAsync` 增加 `notifyOwner` 参数，0x02 路径传 false，清扫路径传 true 并把 `AccountIndex` 填进 `[24..31]`。
   验证：主动下线只收到 1 帧；刚换服 30 秒内下线收到 `[32]=0`。

9. **D-06（P2）HWID 形状不合被当成封禁。**
   现象：`JoinServerHost.cs:522-526` 返回 97；原版（`C:7919-7931`）此时**跳过** BanMac 查询继续验口令。
   修法：把形状检查降级为"跳过 BanMac 查询"，不再置 97。
   验证：发小写 hex 的 HWID，断言 `[46]` 为 1/0/2 而不是 97。

10. **D-15 / D-19 / D-21（P3）** 摘要求和改按 `sbyte` 取字节；归一化方向待证（见剩余缺口）；非法字符第一道门不打日志。

## 对既有文档的订正

1. **`JoinServer.ini:31-33` 的自述与代码不符。**
   原文："parse/log everything, run in-memory state machines, but perform NO database writes"。
   实际（`JoinServerHost.cs:236-243`）：`CaptureOnly=1` 时连状态机与回帧都不跑（除 head 0x00）。
   ⇒ 应改写为"仅观察：除注册帧外不派发、不回帧、不读写库"，并在 `docs/JoinServer_修复契约_2026-11.md` 里把
   凡引用"CaptureOnly 下仍跑内存状态机"的条目降级为"整链不可达"。
2. **`AccountRegistry.cs:6-32` 的记录字段表缺 `+0x48`（口令副本）与 `+0xB4`（memb_guid）。**
   该注释自称"Field map recovered from the writer `sub_1400029C0`"，但两处偏移在 `C:9226-9234`/`C:9297` 有明确写者，
   结构体亦无对应字段 ⇒ 属注释与模型双双漏列，不是"码值差异"。
3. **`JoinServerHost.cs:784` 的注释"native tail (recovered.c:8790-8827)"范围外多了一次 DB 查询。**
   `SELECT AccountIndex FROM AccountCharacter` 在全篇只有 `C:9284`（head 0x40）一个调用点；0x04 路径是
   `local_118 = local_f8`（`C:8722`）直接沿用记录里的 AccountIndex。⇒ 主侧 0x04 那次 `GetAccountIndexAsync`
   是自造读库（默认离线仓储下把 AccountIndex 冲成 `-1`），`SqlAccountRepository.cs:164-173` 的"只在 0x40 用"表述应补上此告诫。
4. **`JoinServerHost.cs:489-497` 的 A/B 注释把 `[0x76]` 归为"every frame shape"**，本域取证仅能坐实 head 0x01 读该位（`C:7791`），
   其余 head 未见同类读点，建议限定为 0x01。
5. 未复刻项与已定案规格不冲突：Q3（0x01 逐函数）/Q7（会话清扫）/Q8（0x03）本轮复核**仍成立**
   （清扫见 `AccountRegistry.cs:447-468` + `C:636-638`；0x03 见 `JoinServerHost.cs:1193-1227` + `C:8388-8404`）。

## 剩余证据缺口

1. **`C:17549` 的 `EXEC WZ_DISCONNECT_MEMB` 站点未归因**（属于哪个函数、由什么事件触发）。
   需要：该函数首行地址 + `JS-fn-index.tsv` 反查调用者；很可能是 socket 关闭路径，若成立则主侧
   `JoinServerHost.cs:260-261` 的"连接关闭即删记录"才有对位判据（本轮未据此下判）。
2. **账号大小写归一化方向**（D-19）：静态不可判——`std::ctype::is` 的掩码由 `FUN_140003bc0` 返回，
   伪码把布尔结果按字节写回字符串（`C:7609`）已失真。需要：`FUN_140003bc0` 返回的掩码常量，
   或线上 `WZ_CONNECT_MEMB` 的 `@memb___id` 实参大小写抓包。
3. **`FUN_14000e620`（`C:9936-10439`）只做了用途判定，未逐行取证**：
   登录路径 `C:7725` 以它的返回值决定是否查 BanMacInfo，主侧对位是 `IsCanonicalHardwareId`。
   需要：确认它确为 HWID 正则门（而非"连接缓存命中"），否则 D-06 的加严判定要改成一致。
4. **`FUN_1400029c0` 的 `+0xC8..0xD7` 与 `+0xD8/+0xDC` 写回完整字段清单**只读到 `C:946`（预算截断，未读 `C:947-1043`）。
   主侧 `CommitMove` 是否漏写 `+0xD8/+0xDC` 之外的字节，无法逐字节确认。
5. **`DAT_1402f7e68/7e70/7e78` 三张限速表的现场数值**（0x03 限速的间隔秒/最大次数/窗口），
   需要配置文件段或内存转储；未取到 ⇒ D-35 只能判"有差"，不能给出等价常量。
6. **head 0x01 `result=1` 与 `result=3` 的控制流**：`C:7798/7903` 被 Ghidra 拆断，本域沿用 `JS_FIX_SPEC` Q3 的裁定
   （写点集合以静态为准、语义以线上 A/B 真值表为准），因此 D-29 的"触发条件＝口令命中且记录已存在"
   属**结构推断**，需要一次"同账号双登"的实测定案。
