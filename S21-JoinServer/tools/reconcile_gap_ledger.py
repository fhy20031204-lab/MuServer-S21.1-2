#!/usr/bin/env python3
"""Reconcile the JoinServer defect and function indexes against the 2026-10-26 ledger.

The script deliberately changes only:
  * fix_state / fix_evidence in the 38 JS-gap defect objects;
  * fix_state on S21-JoinServer verdict objects that already have a non-empty todo.

It leaves discovery text, all non-JoinServer verdicts, and source/docs untouched.
Run without arguments to write the two indexes; use --check to
validate the persisted result without modifying any file.
"""

from __future__ import annotations

import argparse
import collections
import json
from pathlib import Path
import sys


ROOT = Path(__file__).resolve().parents[2]
GAP_DIR = ROOT / "S21-JoinServer" / "docs" / "缺口台账"
VERDICTS_PATH = ROOT / "_三季逐函数对比" / "build" / "verdicts.json"
OVERVIEW = "JoinServer_总览_2026-10-27.md"


# Ordinals are the current defects-array order in each domain file. Findings
# remain intact in JSON; this table records only the reconciliation decision.
# `open_evidence` means the current record cannot be closed from supplied
# source/implementation evidence. `open` means the recorded divergence remains.
# `documented_difference` is an explicitly documented intentional limitation.
EXPECTED_TITLES = {
    "JS-A": [
        "DB 异常未被 repository 调用点吸收，导致整条对端连接被拆",
        "名单文件不存在时零日志（静默降级为空表）",
        "日志不跨天滚动",
        "加载失败分类不足，未知异常可抛穿 Host 构造",
        "JoinServerODBC 键无消费者（配置误导）",
        "ServerLog 构造失败即进程崩，且不写 status.json",
        "两个 ServerLog 实例并发追加同一 LOG 文件，锁不互斥",
        "无 end 的 legacy 分支把段号当成一条数据条目"
    ],
    "JS-B": [
        "服务器槽位下线群发整体缺失（断连时不通知其余服）",
        "出站无排队上限、无超时、超限不拆链",
        "发送失败不关闭连接、不跑断连副作用",
        "监听期瞬时 accept 失败导致整服退出",
        "缺全局连接容量门（400 槽门只在注册时生效）",
        "非法头/前导垃圾处置与原生分叉（skipLeadingGarbage 与 0x38 额外接纳）",
        "断连清理链顺序倒置且 DelServer 日志缺字段",
        "_lastDisconnectUtc 只增不删"
    ],
    "JS-C": [
        "重复登录踢人整链缺失（C1 20 30 无调用点、无结果码 3）",
        "head 0x02 的 30 秒窗口换了判据来源",
        "head 0x02 帧 [0x30]==1 短路支未实装",
        "C1 5D 50 受众/布局/缓存三项合成导致服务清单不可用",
        "head 0x03 限流未按 帧[0x35] 索引三表、响应 [68..72) 剩余秒恒 0",
        "人数广播排除上报者（原版自回声）",
        "C1 28 02 缺少 [24..31] 身份段（回显/AccountIndex）",
        "0x50 转发前未把头部改写为 C1 5D 50",
        "注册帧长度门要求 packet[1] 恰为 0x3A（原生只按定偏移取字段）",
        "RegistrationRequest.Id 语义未标注（申报值 vs 判定输入）",
        "四处 server?.ServerCode ?? <SessionIndex> 兜底混用两个命名空间",
        "AccountLevel 列缺失时未给 0xFFFF 哨兵",
        "登录响应遗留填充位与额外汇查询（FIX_SPEC Q3）",
        "head 0x11 的 WZ_SetAccountLevel 用 UInt16 传参，真库路径抛 InvalidCast"
    ],
    "JS-D": [
        "CaptureOnly=1 出厂默认下整条账号链不派发",
        "head 0x01 result=3 重复登录 + C1 20 30 推送未复刻",
        "明文登录支比对基准错源（现查库 vs 记录 +0x48 副本）",
        "head 0x03 的 WZ_CONNECT_MEMB.ServerName 传目标服名",
        "head 0x40 在 AccountCharacter 无行时仍发成功帧",
        "0x03 限速载体/表/剩余秒三项不符",
        "0x02 缺 req+0x30==1 直通门",
        "0x02 的 30 秒门换载体 + 对属主重复推一帧 C1 28 02",
        "HWID 形状不合被当成 97 封禁",
        "摘要求和使用无符号 char；非法字符第一道门日志多打"
    ],
    "JS-E": [
        "AllowableIpList 门为死代码，服侧连接不受任何 IP 准入约束",
        "人数广播排除了上报者，原版会自回声",
        "清扫先摘表后写库，DB 失败不重试",
        "0x02 断线抑制状态存在独立账号字典（大小写不敏感、不随记录重置）",
        "ConnectShort 限流退化为每连接单一毫秒窗、默认关闭、无档位无计数"
    ]
}

DEFECTS: dict[str, list[tuple[str, str]]] = {
    "JS-A": [
        ("verified_fixed", "Source: Program.Main installs SafeAccountRepository; SafeAccountRepository.OnFailure maps supported SQL failures to failure results. Implementation §一 F-6 / §五 documents the session-preserving failure path."),
        ("verified_fixed", "Source: AccessListScript.Load returns Absent/Unreadable plus a reason; JoinServerHost.LogListState logs path, existence, entry count, and error. Implementation §三 F-3 records startup list-state logging."),
        ("verified_fixed", "Source: ServerLog.Write compares the date for each write and reopens sinks at midnight. ServerLog's class summary identifies the former A-domain finding."),
        ("verified_fixed", "Source: AccessListScript.Load catches IOException, UnauthorizedAccessException, ArgumentException, and NotSupportedException and returns Unreadable; JoinServerHost.LogListState emits the reason."),
        ("documented_difference", "Source: JoinServerOptions.OdbcDsn is read and echoed only. JoinServer.ini documents JoinServerODBC as zero-consumer and identifies DbServer/DbDatabase/DbUser/DbPassword as the actual connection inputs."),
        ("verified_fixed", "Source: ServerLog construction degrades to console-only and stores OpenError; Program.Main surfaces it, and Program.WriteFatalStatus writes best-effort startup status."),
        ("verified_fixed", "Source: Program.Main creates configLog inside the ConfigLoadError block and constructs the main ServerLog after that block; the append handles do not overlap."),
        ("verified_fixed", "Source: AccessListScript.ParseFlatNative keeps a leading block-header token out of the data section; AccessListSelfTest.VerifyLegacyFileWithoutEnd asserts numeric and word headers without an end token. The class summary and test document D-8."),
    ],
    "JS-B": [
        ("verified_fixed", "Source: JoinServerHost.TearDownConnectionAsync logs/removes the slot, cleans owned accounts, clears HWID state, then calls JoinProtocol.BuildOfflineBroadcast for registered survivors; the method summary documents native DelServer order."),
        ("verified_fixed", "Source: ServerConnection.SendAsync enforces a bounded queue and send timeout; GapRegressionSelfTest.VerifySendTimeout exercises timeout/fault behavior. Implementation §四 and §五 records the queue bound."),
        ("verified_fixed", "Source: JoinServerHost.RunConnectionAsync always enters TearDownConnectionAsync from its finally block; SendToAllAsync reports failures through RecordSendFailure, which faults the connection. Implementation §五 documents timeout/fault verification."),
        ("verified_fixed", "Source: JoinServerHost.RunAsync catches transient SocketException, logs, delays, and continues the accept loop."),
        ("verified_fixed", "Source: JoinServerHost.TryReserveSlot enforces MaxConnections, attempts only stale silent-slot reclamation, then refuses; IntegrationSelfTest.RunAdmissionHostAsync exercises the capacity path, documented in implementation §四."),
        ("verified_fixed", "Source: ServerConnection.Decoder is constructed with skipLeadingGarbage=false and allowDevsFrame=false; MuPacketStreamDecoder.TryRead rejects an illegal prefix and excludes 0x38 for JoinServer."),
        ("verified_fixed", "Source: JoinServerHost.TearDownConnectionAsync logs DelServer with slot/name/IP/port/code, removes the slot, cleans owned accounts, clears HWID state, then sends the offline broadcast."),
        ("verified_fixed", "Source: AccountRegistry.IsMoveWindowOpen uses the AccountSession move-window fields; the standalone _lastDisconnectUtc field is absent from the registry."),
    ],
    "JS-C": [
        ("verified_fixed", "Source: JoinServerHost.ProcessLoginAsync returns LoginDuplicate for a password-verified existing record and calls PushForceLogoutAsync; IntegrationSelfTest.RunAsync exercises status 3 and the C1 20 30 owner kick including record identity."),
        ("verified_fixed", "Source: JoinServerHost.HandleDisconnectAsync calls AccountRegistry.IsMoveWindowOpen on the record; that method uses MoveFlag/MovedUtc. SelfTest.VerifyMoveWindowBoundary checks the window boundary."),
        ("verified_fixed", "Source: JoinServerHost.HandleDisconnectAsync checks request flag [0x30]==1 before record lookup or SQL and returns one success frame; IntegrationSelfTest.RunAsync covers the short-circuit."),
        ("verified_fixed", "Evidence: 21-JoinServer-缺口修复实施-2026-10-24.md §二 closes the three C1 5D 50 facets; JoinServerHost.ReplayServerListAsync and JoinProtocol.BuildServerInfoBroadcast implement replay/frame construction."),
        ("verified_fixed", "Source: JoinServerHost.TryEnterSwitchWindow selects the indexed three-table row and updates AccountSession.RateWindowStart/RateCount; IntegrationSelfTest.RunAsync asserts status 55, remaining seconds at [68..72), and 0x10 preservation."),
        ("verified_fixed", "Source: JoinServerHost.HandleUserCountAsync calls SendToAllAsync with exceptSlot -1 and requireRegisteredCode true, so the reporting server receives its own C1 0C 40; IntegrationSelfTest.RunAsync asserts the native self-echo."),
        ("verified_fixed", "Source: JoinProtocol.BuildDisconnectResponse carries the ulong echoOrIdentity tail; JoinServerHost passes the request echo on head 0x02 and AccountSession.AccountIndex on the sweep path; IntegrationSelfTest.RunAsync checks both frames."),
        ("verified_fixed", "Source: JoinProtocol.BuildServerInfoBroadcast rewrites the header to C1 5D 50 and lays out the dotted IP at [3..0x13) and the 74-byte block at [0x13..0x5D); JoinServerHost.ReplayServerListAsync replays it to each new registrant."),
        ("verified_fixed", "Source: JoinProtocol.TryParseRegistration now requires packet[1] >= 0x3A instead of exact equality, matching the native fixed-offset field reads; SelfTest.ParseVectors asserts a 0x3C frame still parses and a 0x30 frame is still refused."),
        ("verified_fixed", "Source: JoinProtocol.RegistrationRequest and ServerRegistry.RegisteredServer.Id are documented as declared-only values with zero readers; every routing decision keys on ServerCode."),
        ("verified_fixed", "Source: JoinServerHost.cs pins all four fallbacks to UnregisteredSlotServerCode (0xFFFF, the slot-table residual written only by registration recovered.c:7111 and reset to 0xFFFF by DelServer recovered.c:17510-17511); heads 0x04/0x40 write the sender slot's code unconditionally (recovered.c:8791/9298) and the +4 word lands only in UserIndex (recovered.c:8790/9296). IntegrationSelfTest asserts an unregistered sender's restore creates a record with ServerCode 0xFFFF, not the request session index. Forensics: build/d-c7-3-verdict/D-C7-3_核清_2026-10-30.md (also covers the dead 0x02/0x03 fallbacks). The real-GS L6 chain run remains pending and is tracked in the overview."),
        ("verified_fixed", "Source: SqlAccountRepository.GetAccountLevelAsync maps an IsDBNull level column to 0xFFFF, matching the native absent-level sentinel at recovered.c:9257-9263."),
        ("verified_fixed", "Source: JoinServerOptions.LoginResponseLegacyFill defaults to false and JoinServerHost only fills [24]/[32..42]/[48]/[54..73) plus the extra WZ_GetAccountLevel when it is on; IntegrationSelfTest.RunAsync asserts the default branch leaves those bytes zero and issues no account-level query."),
        ("verified_fixed", "Source: SqlAccountRepository.SetAccountLevelAsync casts the level to int before AddWithValue, so Microsoft.Data.SqlClient can infer the parameter type; the 2026-10-28 real-database probe wrote AccountLevel 7 and the expiry seconds successfully."),
    ],
    "JS-D": [
        ("verified_fixed", "Source: JoinServerOptions.Load defaults CaptureOnly to false and JoinServerHost.RunAsync reports the active mode. Current ledger §〇 documents normal dispatch as the default."),
        ("verified_fixed", "Source: JoinServerHost.ProcessLoginAsync handles an existing record with status 3 and PushForceLogoutAsync; IntegrationSelfTest.RunAsync checks the response and owner kick."),
        ("verified_fixed", "Source: JoinServerHost.ProcessLoginAsync uses record.Password when a state record exists and calls GetPasswordHashAsync only without a record; IntegrationSelfTest.RunStrictGateHostAsync asserts the record-backed path makes no password-column query."),
        ("verified_fixed", "Source: JoinServerHost.HandleConnectShortAsync passes the owning registered server's name to WZ_CONNECT_MEMB; IntegrationSelfTest.RunAsync asserts the logged server name. Implementation §二 JS26-12 records skipping writes when no owner name resolves."),
        ("verified_fixed", "Source: AccountIndexLookup distinguishes Row/NoRow/QueryFailed; SqlAccountRepository.GetAccountIndexAsync and JoinServerHost.HandleRestoreAsync reject NoRow before success. IntegrationSelfTest.RunAsync covers missing-row and NULL-column branches (implementation §一 JS26-04)."),
        ("verified_fixed", "Source: JoinServerHost.TryEnterSwitchWindow selects the indexed three-table rule and persists count/window on AccountSession; IntegrationSelfTest.RunAsync checks status 55, remaining seconds, and 0x10 carry-forward."),
        ("verified_fixed", "Source: JoinServerHost.HandleDisconnectAsync branches on request flag [0x30]==1 before normal disconnect gates and side effects; IntegrationSelfTest.RunAsync covers this path."),
        ("verified_fixed", "Source: JoinServerHost.HandleDisconnectAsync implements the record move-window gate and one response frame; IntegrationSelfTest.RunAsync checks the path and the implementation §二 documents the corrected carrier."),
        ("verified_fixed", "REVERSED AND RE-FIXED on 2026-11-05. The earlier reading (shape only skips the BanMacInfo lookup, never 97) is contradicted by the live native: against the fully wired MUPAK JoinServer, holding account and password constant and varying only the reported id, the canonical 8x8-hex form answers 0 (the password branch) while both 'bad-hwid-shape' and a six-group id answer 97 — and BanMacInfo is empty in that database, so no ban row explains it. JoinServerHost.HardwareIdRefusesLoginAsync now returns 97 for a non-canonical id (still issuing no BanMacInfo query), and IntegrationSelfTest exercises the refusal plus the shape-clean fixture (BuildHardwareId emits hex groups because a letter group is itself non-canonical). Stable paths: JoinServerHost.cs; IntegrationSelfTest.cs."),
        ("documented_difference", "Source: JoinProtocol.IsValidAccountCharacters rejects non-ASCII before WzMd5.AccountKey is called; ProcessLoginAsync logs that rejection as AntiDup. The extra diagnostic line is intentional and the signedness difference is unreachable for accepted account characters."),
    ],
    "JS-E": [
        ("verified_fixed", "Source: JoinServerHost.RunAsync applies the IP allow-list gate unconditionally; IntegrationSelfTest.RunAdmissionHostAsync tests empty-list rejection and allow-list reload (implementation §一 JS26-05)."),
        ("verified_fixed", "Source: JoinServerHost.HandleUserCountAsync calls SendToAllAsync with exceptSlot=-1 and requireRegisteredCode=true; IntegrationSelfTest.RunAsync asserts the reporting server receives its own C1 0C 40 echo."),
        ("verified_fixed", "Source: JoinServerHost.TrySweepSessionAsync keeps the candidate in the registry through database work and removes it only after success; IntegrationSelfTest.RunLoopSurvivalHostAsync exercises per-item retry and loop survival (implementation §一 JS26-02)."),
        ("verified_fixed", "Source: AccountRegistry.IsMoveWindowOpen stores 30-second suppression on AccountSession.MoveFlag/MovedUtc; HandleDisconnectAsync and cleanup use these fields instead of an independent account timestamp dictionary."),
        ("verified_fixed", "Source: JoinServerHost.TryEnterSwitchWindow implements the three parallel configured limiter tables and AccountSession counter/window; IntegrationSelfTest.RunAsync checks the non-default compatibility switch and the three-table limiter path."),
    ],
}

# Stable paths are deliberately separate from citations so regenerated evidence
# does not inherit line-number drift from older gap records.
SOURCE_PATHS: dict[str, list[str]] = {
    "JS-A": [
        "Program.cs; SafeAccountRepository.cs", "AccessListScript.cs; JoinServerHost.cs",
        "ServerLog.cs", "AccessListScript.cs; JoinServerHost.cs", "JoinServerOptions.cs; JoinServer.ini",
        "ServerLog.cs; Program.cs", "Program.cs; ServerLog.cs", "AccessListScript.cs; AccessListSelfTest.cs",
    ],
    "JS-B": [
        "JoinServerHost.cs; JoinProtocol.cs", "ServerConnection.cs; GapRegressionSelfTest.cs",
        "JoinServerHost.cs; ServerConnection.cs", "JoinServerHost.cs", "JoinServerHost.cs; IntegrationSelfTest.cs",
        "ServerConnection.cs; MuPacketStreamDecoder.cs", "JoinServerHost.cs", "AccountRegistry.cs",
    ],
    "JS-C": [
        "JoinServerHost.cs; IntegrationSelfTest.cs", "JoinServerHost.cs; AccountRegistry.cs; SelfTest.cs",
        "JoinServerHost.cs; IntegrationSelfTest.cs", "JoinServerHost.cs; JoinProtocol.cs",
        "JoinServerHost.cs; AccountSession.cs; IntegrationSelfTest.cs",
        "JoinServerHost.cs; IntegrationSelfTest.cs",
        "JoinProtocol.cs; JoinServerHost.cs; IntegrationSelfTest.cs",
        "JoinProtocol.cs; JoinServerHost.cs",
        "JoinProtocol.cs; SelfTest.cs",
        "JoinProtocol.cs; ServerRegistry.cs",
        "JoinServerHost.cs; JoinServer_总览_2026-10-27.md",
        "SqlAccountRepository.cs; JoinProtocol.cs",
        "JoinServerOptions.cs; JoinServerHost.cs; JoinServer.ini",
        "SqlAccountRepository.cs; IntegrationSelfTest.cs",
    ],
    "JS-D": [
        "JoinServerOptions.cs; JoinServerHost.cs", "JoinServerHost.cs; IntegrationSelfTest.cs",
        "JoinServerHost.cs; SqlAccountRepository.cs; IntegrationSelfTest.cs",
        "JoinServerHost.cs; IntegrationSelfTest.cs", "AccountIndexLookup.cs; SqlAccountRepository.cs; JoinServerHost.cs; IntegrationSelfTest.cs",
        "JoinServerHost.cs; AccountSession.cs; IntegrationSelfTest.cs", "JoinServerHost.cs; IntegrationSelfTest.cs",
        "JoinServerHost.cs; AccountRegistry.cs; IntegrationSelfTest.cs", "JoinServerHost.cs; IntegrationSelfTest.cs",
        "JoinProtocol.cs; WzMd5.cs; JoinServerHost.cs",
    ],
    "JS-E": [
        "JoinServerHost.cs; IntegrationSelfTest.cs", "JoinServerHost.cs; IntegrationSelfTest.cs",
        "JoinServerHost.cs; IntegrationSelfTest.cs", "AccountRegistry.cs; JoinServerHost.cs",
        "JoinServerHost.cs; AccountSession.cs; IntegrationSelfTest.cs",
    ],
}


# Existing TODOs are retained verbatim. These keys have direct current-source
# and test evidence for a completed behavior.
VERDICT_FIXED_KEYS = {
    "S21-JoinServer/src/AccountRegistry.cs::AccountRegistry::Touch@84":
        "verified_fixed",
    "S21-JoinServer/src/AccountRegistry.cs::AccountRegistry::Touch@87":
        "verified_fixed",
    "S21-JoinServer/src/ServerRegistry.cs::ServerRegistry::Register@37":
        "verified_fixed",
    "S21-JoinServer/src/AccessListScript.cs::AccessListScript::Load@35": "verified_fixed",
    "S21-JoinServer/src/AccessListScript.cs::AccessListScript::TokenIsEnd@137": "verified_fixed",
    "S21-JoinServer/src/AccessListScript.cs::AccessListScript::IsCommentStart@139": "verified_fixed",
    "S21-JoinServer/src/AccessListScript.cs::AccessListScript::Tokenize@150": "verified_fixed",
    "S21-JoinServer/src/WzMd5.cs::WzMd5::ComputeDigest@360": "verified_fixed",
    "S21-JoinServer/src/WzMd5.cs::WzMd5::ComputeHex@390": "verified_fixed",
    "S21-JoinServer/src/AccountRegistry.cs::AccountRegistry::ValidateTicket@71": "verified_fixed",
    "S21-JoinServer/src/AccountRegistry.cs::AccountRegistry::ValidateTicket@74": "verified_fixed",
    "S21-JoinServer/src/AccountRegistry.cs::AccountRegistry::CleanupExpiredSessions@160": "verified_fixed",
    "S21-JoinServer/src/AccountRegistry.cs::AccountRegistry::CleanupExpired@175": "verified_fixed",
    "S21-JoinServer/src/AccountRepository.cs::IAccountRepository::SetAccountLevelAsync@37": "verified_fixed",
    "S21-JoinServer/src/JoinProtocol.cs::JoinProtocol.UserCountUpdate::UserCountUpdate@95": "verified_fixed",
    "S21-JoinServer/src/JoinProtocol.cs::JoinProtocol::TryParseJoinFrame@174": "verified_fixed",
    "S21-JoinServer/src/JoinProtocol.cs::JoinProtocol::BuildConnectResponse@368": "verified_fixed",
    "S21-JoinServer/src/JoinProtocol.cs::JoinProtocol.ConnectShortRequest::ConnectShortRequest@441": "verified_fixed",
    "S21-JoinServer/src/JoinProtocol.cs::JoinProtocol::TryParseSetAccountLevel@579": "verified_fixed",
    "S21-JoinServer/src/JoinProtocol.cs::JoinProtocol::TryParseUserCount@593": "verified_fixed",
    "S21-JoinServer/src/JoinProtocol.cs::JoinProtocol::BuildUserCountPacket@614": "verified_fixed",
    "S21-JoinServer/src/JoinProtocol.cs::JoinProtocol::BuildAccountNotification@667": "verified_fixed",
    "S21-JoinServer/src/JoinProtocol.cs::JoinProtocol::IsValidAccountCharacters@743": "verified_fixed",
    "S21-JoinServer/src/JoinServerHost.cs::JoinServerHost::HandleAccountLevelAsync@666": "verified_fixed",
    "S21-JoinServer/src/JoinServerHost.cs::JoinServerHost::CleanupLoopAsync@1073": "verified_fixed",
    "S21-JoinServer/src/JoinServerOptions.cs::JoinServerOptions::MaxServers@25": "verified_fixed",
    # 2026-10-31 IDA 轮：UDP 心跳四个未解项全部一手钉死（dword_144315710 = 收包环
    # 待派发计数 0x1443155e0+0x130、CS=0x1443156a0、8B sendto、WM_TIMER(100)；
    # [3] = HIBYTE(Rect.left) GUI 残留字节）。重写 _pendingDispatch 语义即原生语义。
    "S21-JoinServer/src/JoinProtocol.cs::JoinProtocol::BuildUdpStatusPacket@652": "verified_fixed",
}

# These TODOs describe intentional compatibility or policy differences. Their
# original text remains in place, while the state records the current intent.
VERDICT_DOCUMENTED_KEYS = {
    "S21-JoinServer/src/AccessListScript.cs::AccessListScript::Parse@45",
    "S21-JoinServer/src/WzMd5.cs::WzMd5::TryParseStoredDigest@406",
    "S21-JoinServer/src/WzMd5.cs::WzMd5::Verify@448",
    "S21-JoinServer/src/AllowConnectionManager.cs::AllowConnectionManager::AllowConnectionManager@55",
    "S21-JoinServer/src/AllowConnectionManager.cs::AllowConnectionManager::ConnectionCount@76",
    "S21-JoinServer/src/AllowConnectionManager.cs::AllowConnectionManager::HasRoomFor@86",
    "S21-JoinServer/src/AllowConnectionManager.cs::AllowConnectionManager::TryAdd@102",
    "S21-JoinServer/src/AllowConnectionManager.cs::AllowConnectionManager::Remove@130",
    "S21-JoinServer/src/AllowConnectionManager.cs::AllowConnectionManager::NormalizeHardwareId@221",
    "S21-JoinServer/src/IniDocument.cs::IniDocument::GetInt32@47",
    "S21-JoinServer/src/JoinServerHost.cs::JoinServerHost::BoundPort@55",
    "S21-JoinServer/src/JoinServerHost.cs::JoinServerHost::HandleLoginAsync@398",
    "S21-JoinServer/src/JoinServerHost.cs::JoinServerHost::HandleAllowConnection@693",
    "S21-JoinServer/src/JoinServerHost.cs::JoinServerHost::HandleAccountQueryAsync@756",
    "S21-JoinServer/src/JoinServerHost.cs::JoinServerHost::HandleRestoreAsync@800",
    "S21-JoinServer/src/JoinServerOptions.cs::JoinServerOptions::AllowConnectionListPath@21",
    "S21-JoinServer/src/JoinServerOptions.cs::JoinServerOptions::DbServer@40",
    "S21-JoinServer/src/JoinServerOptions.cs::JoinServerOptions::Database@42",
}

_TESTS_BY_VERDICT_KEY = {
    "JoinProtocol.cs::JoinProtocol::BuildUdpStatusPacket": "IntegrationSelfTest.RunUdpHeartbeatHostAsync",
    "AccessListScript.cs::AccessListScript::Load": "AccessListSelfTest.VerifyLoadState",
    "AccessListScript.cs::AccessListScript::TokenIsEnd": "AccessListSelfTest.VerifyEndKeywordCasing",
    "AccessListScript.cs::AccessListScript::IsCommentStart": "AccessListSelfTest.VerifyCommentCharacterSet",
    "AccessListScript.cs::AccessListScript::Tokenize": "AccessListSelfTest.VerifyUnclosedQuote and VerifyNumberTokens",
    "WzMd5.cs::WzMd5::ComputeDigest": "SelfTest.VerifyRawPasswordDigest",
    "WzMd5.cs::WzMd5::ComputeHex": "WzMd5SelfTest.VerifyVerification",
    "AccountRegistry.cs::AccountRegistry::ValidateTicket": "SelfTest.VerifyAccountRegistryLifecycle",
    "AccountRegistry.cs::AccountRegistry::CleanupExpiredSessions": "SelfTest.VerifyMovedRecordCleanup",
    "AccountRegistry.cs::AccountRegistry::CleanupExpired": "SelfTest.VerifyMovedRecordCleanup",
    "AccountRepository.cs::IAccountRepository::SetAccountLevelAsync": "SelfTest.VerifySetAccountLevelExpire",
    "JoinProtocol.cs::JoinProtocol.UserCountUpdate::UserCountUpdate": "SelfTest.VerifyUserCountVector",
    "JoinProtocol.cs::JoinProtocol::TryParseJoinFrame": "SelfTest.VerifyJoinFrameVectors",
    "JoinProtocol.cs::JoinProtocol::BuildConnectResponse": "SelfTest.VerifyConnectResponseStateBlob",
    "JoinProtocol.cs::JoinProtocol.ConnectShortRequest::ConnectShortRequest": "SelfTest.VerifyConnectShortVector",
    "JoinProtocol.cs::JoinProtocol::TryParseSetAccountLevel": "SelfTest.VerifySetAccountLevelExpire",
    "JoinProtocol.cs::JoinProtocol::TryParseUserCount": "SelfTest.VerifyUserCountVector",
    "JoinProtocol.cs::JoinProtocol::BuildUserCountPacket": "SelfTest.VerifyUserCountBroadcastLayout",
    "JoinProtocol.cs::JoinProtocol::BuildAccountNotification": "IntegrationSelfTest.RunAsync account-notification assertions",
    "JoinProtocol.cs::JoinProtocol::IsValidAccountCharacters": "SelfTest.VerifyValidationHelpers",
    "JoinServerHost.cs::JoinServerHost::HandleAccountLevelAsync": "IntegrationSelfTest.RunAsync level-update response assertions",
    "JoinServerHost.cs::JoinServerHost::CleanupLoopAsync": "IntegrationSelfTest.RunLoopSurvivalHostAsync",
    "JoinServerOptions.cs::JoinServerOptions::MaxServers": "SelfTest.VerifyServerRegistryCapacity",
}

VERDICT_EVIDENCE = {}
for key in VERDICT_FIXED_KEYS:
    if key.endswith("AccountRegistry.cs::AccountRegistry::Touch@84") or key.endswith("AccountRegistry.cs::AccountRegistry::Touch@87") or key.endswith("ServerRegistry.cs::ServerRegistry::Register@37"):
        VERDICT_EVIDENCE[key] = f"{key.split('::', 1)[0]} is an unused compatibility wrapper confirmed by JS26-11 (see {OVERVIEW} §二.5); the live path uses TryRegister / move-record operations."
        continue
    source_path, class_name, method_version = key.split("::")
    method = method_version.split("@", 1)[0]
    match_key = f"{source_path.split('/')[-1]}::{class_name}::{method}"
    test = _TESTS_BY_VERDICT_KEY.get(match_key)
    if not test:
        raise ValueError(f"missing one-to-one regression evidence mapping for {key}")
    VERDICT_EVIDENCE[key] = (
        f"{class_name}.{method} in {source_path} implements the current behavior; "
        f"{test} in S21-JoinServer/src/{test.split('.', 1)[0]}.cs exercises it."
    )
VERDICT_EVIDENCE.update({
    key: f"Current source at {key.split('::', 1)[0]} retains the documented S12/S13 compatibility or policy choice; original TODO is preserved as historical comparison context."
    for key in VERDICT_DOCUMENTED_KEYS
})
# 2026-10-31 IDA 轮（JS IDB unpacked_JoinServer.exe.i64）把 open_evidence 的四个未解项
# 全部一手闭掉，证据文本单独覆写（默认模板只指测试，不带原生地址）。
UDP_VERDICT_KEY = "S21-JoinServer/src/JoinProtocol.cs::JoinProtocol::BuildUdpStatusPacket@652"
VERDICT_EVIDENCE[UDP_VERDICT_KEY] = (
    "BuildUdpStatusPacket in S21-JoinServer/src/JoinProtocol.cs implements the current behavior; "
    "IntegrationSelfTest.RunUdpHeartbeatHostAsync exercises it. Native closure (2026-10-31, "
    "ida_db/s21/unpacked_JoinServer.exe.i64): WM_TIMER(100) in sub_140009880 reads "
    "dword_144315710 under the CS at 0x1443156a0 and sendto()s 8 bytes "
    "(2241=C1 08, [2]=02, [3]=HIBYTE(Rect.left) — a GUI stack-residue byte, not a protocol "
    "field, [4..7]=u32 QueueSize LE, max-0x80000 bound). dword_144315710 = "
    "0x1443155e0+0x130, the receive ring's pending-dispatch count (push/pop via "
    "FUN_140019960 at +0x130 under +0xc0), i.e. queue backlog — matching the rewrite's "
    "_pendingDispatch; destination/port from the ConnectServer* ini keys (key table at "
    "0x140023b00 neighbourhood). SetTimer call site is outside the analyzed code; the 1 s "
    "period stands on the capture/S12/S13 precedent. Original todo retained as history. "
    "Stable paths: S21-JoinServer/src/JoinProtocol.cs; S21-JoinServer/src/JoinServerHost.cs."
)


def read_json(path: Path):
    raw = path.read_text(encoding="utf-8-sig")
    return json.loads(raw), raw.startswith("\ufeff")


def stable_paths(value: str) -> str:
    paths = []
    for entry in value.split(";"):
        entry = entry.strip()
        aliases = {"ServerConnection.cs": "JoinServerHost.cs", "AccountSession.cs": "AccountRegistry.cs",
                   "AccountIndexLookup.cs": "AccountRepository.cs"}
        entry = aliases.get(entry, entry)
        if entry == "MuPacketStreamDecoder.cs":
            paths.append("Common/Protocol/src/MuPacketStreamDecoder.cs")
            continue
        if entry.endswith(".cs") or entry.endswith(".ini"):
            prefix = "S21-JoinServer/src/"
        elif entry.startswith("JS-"):
            prefix = "S21-JoinServer/docs/缺口台账/"
        elif entry.startswith("JoinServer_"):
            prefix = "S21-JoinServer/docs/"
        else:
            raise ValueError(f"unrecognized stable evidence path: {entry}")
        resolved = prefix + entry
        if not (ROOT / resolved).is_file():
            raise ValueError(f"evidence path does not exist: {resolved}")
        paths.append(resolved)
    return "; ".join(paths)


def serialize_js(data: object, bom: bool) -> str:
    text = json.dumps(data, ensure_ascii=False, separators=(",", ":")) + "\n"
    return ("\ufeff" if bom else "") + text


def serialize_verdicts(data: object, bom: bool) -> str:
    # The generated verdict index uses indent=1 and insertion-ordered keys.
    text = json.dumps(data, ensure_ascii=False, indent=1) + "\n"
    return ("\ufeff" if bom else "") + text


def expected_gap_files() -> dict[Path, str]:
    expected: dict[Path, str] = {}
    for domain, decisions in DEFECTS.items():
        path = GAP_DIR / f"{domain}.json"
        data, bom = read_json(path)
        if data.get("domain") != domain.removeprefix("JS-"):
            raise ValueError(f"{path}: domain mismatch: {data.get('domain')!r}")
        defects = data.get("defects")
        if [item.get("title") for item in defects or []] != EXPECTED_TITLES[domain]:
            raise ValueError(f"{path}: defect identities/order changed; review the decision mapping")
        if not isinstance(defects, list) or len(defects) != len(decisions):
            raise ValueError(f"{path}: expected {len(decisions)} defects, found {len(defects or [])}")
        paths = SOURCE_PATHS[domain]
        for index, (defect, (state, evidence), source_paths) in enumerate(zip(defects, decisions, paths), start=1):
            defect["fix_state"] = state
            defect["fix_evidence"] = f"{evidence} Stable paths: {stable_paths(source_paths)}."
        expected[path] = serialize_js(data, bom)
    return expected


def expected_verdicts() -> tuple[Path, str, int, int, collections.Counter[str]]:
    data, bom = read_json(VERDICTS_PATH)
    total_js = 0
    todo_js = 0
    states: collections.Counter[str] = collections.Counter()
    for key, item in data.items():
        if not key.startswith("S21-JoinServer/"):
            continue
        total_js += 1
        if not item.get("todo"):
            continue
        todo_js += 1
        item["fix_state"] = VERDICT_FIXED_KEYS.get(key, "documented_difference" if key in VERDICT_DOCUMENTED_KEYS else "open_evidence")
        item["fix_evidence"] = VERDICT_EVIDENCE.get(
            key,
            (
                "Open evidence: native F-5 analysis in JoinServer_F4_F5_native_evidence_2026-10-26.md "
                "confirms a C1 08 02 sendto frame but leaves the global dword meaning, destination, length bound, "
                "and send period unresolved; do not infer queue-backlog semantics from it. Original todo is retained. "
                "Stable paths: S21-JoinServer/src/JoinProtocol.cs; S21-JoinServer/docs/JoinServer_总览_2026-10-27.md."
                if key.endswith("JoinProtocol.cs::JoinProtocol::BuildUdpStatusPacket@652")
                else f"Open evidence: no one-to-one implementation/test closure was established; original todo is retained. Stable path: {key.split('::', 1)[0]}."
            ),
        )
        states[item["fix_state"]] += 1
    if todo_js != 45 or sum(states.values()) != todo_js:
        raise ValueError(f"expected 45 non-empty JoinServer TODOs, found {todo_js}")
    return VERDICTS_PATH, serialize_verdicts(data, bom), total_js, todo_js, states


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true", help="verify expected index fields/report without writing")
    args = parser.parse_args()

    gap_expected = expected_gap_files()
    parsed_domains = {
        domain: json.loads(gap_expected[GAP_DIR / f"{domain}.json"].lstrip("\ufeff"))
        for domain in DEFECTS
    }
    verdict_path, verdict_text, total_js, todo_js, verdict_states = expected_verdicts()
    expected = {**gap_expected, verdict_path: verdict_text}

    if args.check:
        mismatches = [str(path.relative_to(ROOT)) for path, text in expected.items()
                      if not path.exists() or path.read_text(encoding="utf-8-sig") != text.lstrip("\ufeff")]
        if mismatches:
            print("索引对账检查失败，需重跑写入：" + ", ".join(mismatches), file=sys.stderr)
            return 1
        total_defects = sum(len(decisions) for decisions in DEFECTS.values())
        print(f"OK: {total_defects} defects; {todo_js}/{total_js} JoinServer TODOs annotated ({dict(verdict_states)}); indexes match.")
        return 0

    for path, text in expected.items():
        path.parent.mkdir(parents=True, exist_ok=True)
        body = text.removeprefix("\ufeff")
        path.write_text(body, encoding="utf-8-sig" if text.startswith("\ufeff") else "utf-8", newline="\n")
    print(f"Wrote 5 JS-gap indexes and S21-JoinServer verdict fields ({todo_js}/{total_js} TODO items: {dict(verdict_states)})")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
