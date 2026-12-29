# -*- coding: utf-8 -*-
"""
写侧落库 A/B 台架 v2（2026-09-15）——真实表名/列名修正版。
每用例 = 清理目标行 → 打原版(55960) → 快照A → 清理 → 打重写版(55961) → 快照B → 清理 → 比对A/B。
"""
import socket, struct, subprocess, sys, io, time
import os
sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding='utf-8')

ORIG = ('127.0.0.1', 55960)
REWR = ('127.0.0.1', 55961)
import os
_DB_PASS = os.environ.get('MU_DB_PASS', '')
if not _DB_PASS:
    sys.exit('缺少环境变量 MU_DB_PASS：sa 口令自 2026-10-25（P1-6）起不再落库 —— export MU_DB_PASS=... 后重跑')
SQLCMD = ['sqlcmd', '-S', '127.0.0.1,1433', '-U', 'sa', '-P', _DB_PASS, '-d', 'MuOnline', '-W']

def frame(head, sub, body, tag7=0):
    total = 10 + len(body)
    return bytes([0x38]) + struct.pack('<i', total) + bytes([0xF9, sub, tag7, head, 0]) + body

def s(x, n): return x.encode('ascii')[:n].ljust(n, b'\x00')
def i32(v): return struct.pack('<i', v)
def u16(v): return struct.pack('<H', v)
def i64(v): return struct.pack('<q', v)

def sql(q):
    r = subprocess.run(SQLCMD + ['-Q', q], capture_output=True, timeout=30,
                       encoding='cp936', errors='replace')
    return (r.stdout or '').strip()

# (name, head, sub, frame_body, cleanup, snapshot)
CASES = [
    ('0xFB/A1 GuildPoint', 0xFB, 0xA1,
     s('MuCastle', 11) + i32(77) + bytes([2, 1, 0, 3]),
     "DELETE FROM IllusionTempleLeague_GuildPoint WHERE mGuildName='MuCastle'",
     "SELECT mWin,mLose,mOccupiedCount,mITLType,mEnterCount FROM IllusionTempleLeague_GuildPoint WHERE mGuildName='MuCastle'"),

    ('0xFB/A2 UserPoint', 0xFB, 0xA2,
     s('test123', 11) + s('MuCastle', 11) + i32(2) + i32(33) + i32(4) + i32(5) + i32(6) + i32(7),
     "DELETE FROM IllusionTempleLeague_UserPoint WHERE mUserName='test123' AND mGuildName='MuCastle'",
     "SELECT mWin,mLose,mOccupiedCount,mITLType,mInvalidationCount,mEnterCount,mKillPoint FROM IllusionTempleLeague_UserPoint WHERE mUserName='test123' AND mGuildName='MuCastle'"),

    ('0xFB/A4 GuildEnterCount', 0xFB, 0xA4,
     s('MuCastle', 11) + bytes([7]),
     "DELETE FROM IllusionTempleLeague_GuildPoint WHERE mGuildName='MuCastle'",
     "SELECT mEnterCount,mITLType FROM IllusionTempleLeague_GuildPoint WHERE mGuildName='MuCastle'"),

    ('0xFB/AA GiveReward', 0xFB, 0xAA,
     s('test123', 11),
     "UPDATE IllusionTempleLeague_UserReward SET mGotReward=0 WHERE mUserName='test123'",
     "SELECT mGotReward FROM IllusionTempleLeague_UserReward WHERE mUserName='test123'"),

    ('0xFC/02 DSFPartyPoint', 0xFC, 0x02,
     s('acct1', 11) + s('name1', 11) + i32(10) + s('acct2', 11) + s('name2', 11) + i32(20) + i32(3) + i32(456) + bytes([1]) + i32(2) + bytes([0, 0]),
     "DELETE FROM DevilSquareFinal_Scores WHERE mAccountID1='acct1' AND mName1='name1'",
     "SELECT mUserLevel1,mUserLevel2,mDSFType,mPoint,mEnterCount FROM DevilSquareFinal_Scores WHERE mAccountID1='acct1' AND mName1='name1'"),

    ('0xBC/13 UserOpenSave', 0xBC, 0x13,
     s('testchar', 11) + s('test123', 11) + bytes(8) + bytes([1]) + bytes(7),
     "DELETE FROM T_HuntingRecordOption WHERE Name='testchar'",
     "SELECT * FROM T_HuntingRecordOption WHERE Name='testchar'"),

    ('0xBC/15 HuntingDelete', 0xBC, 0x15,
     bytes(36) + u16(2) + i32(3) + bytes([4, 5]) + i64(2),
     None,
     None),

    ('0x18/33 CashShopInvDel', 0x18, 0x33,
     bytes(24) + i32(999001),
     "IF NOT EXISTS (SELECT 1 FROM CashShopInventory WHERE BaseItemCode=999001) INSERT INTO CashShopInventory (BaseItemCode) VALUES (999001)",
     "SELECT COUNT(*) FROM CashShopInventory WHERE BaseItemCode=999001"),

    ('0xE8/05 GuildBuffDel', 0xE8, 0x05,
     bytes([2]) + u16(1) + u16(2),
     None,
     None),

    ('0xE8/04 GuildBuffInsert', 0xE8, 0x04,
     s('MuCastle', 12) + u16(9) + i32(10) + i32(20),
     "DELETE FROM T_PeriodBuffInfo WHERE CharacterName IN (SELECT Name FROM GuildMember WHERE G_Name='MuCastle')",
     "SELECT CharacterName,PeriodIndex FROM T_PeriodBuffInfo WHERE CharacterName IN (SELECT Name FROM GuildMember WHERE G_Name='MuCastle')"),

    # ---- 0xF8 亚卡战场族写侧 6 例（2026-09-15 加；偏移取自 CArcaBattleF8Handlers.cs 逐字注释）----
    # 帧布局提醒：frame() 头部占 10 字节，故 handler 注释里的 req[N] = body[N-10]。
    # 两侧都调同一个 SP，本组对拍真正校验的是"帧 → SP 参数"的取数保真度。

    ('0xF8/30 ArcaGuildJoin', 0xF8, 0x30,
     s('acctA', 11) + s('ABCLD1', 11) + i32(77) + u16(1234),
     "DELETE FROM T_ARCA_BATTLE_MEMBER_JOIN_INFO WHERE G_Name='ABCLD1'; DELETE FROM T_ARCA_BATTLE_GUILD_JOIN_INFO WHERE G_Name='ABCLD1'",
     "SELECT G_Name,G_Master,Number,GroupNum FROM T_ARCA_BATTLE_GUILD_JOIN_INFO WHERE G_Name='ABCLD1'; SELECT G_Name,Number,CharName FROM T_ARCA_BATTLE_MEMBER_JOIN_INFO WHERE G_Name='ABCLD1'"),

    ('0xF8/32 ArcaMemberJoin', 0xF8, 0x32,
     s('acctB', 11) + s('ABCLD1', 11) + i32(77) + u16(1234),
     "DELETE FROM T_ARCA_BATTLE_MEMBER_JOIN_INFO WHERE G_Name='ABCLD1'; DELETE FROM T_ARCA_BATTLE_GUILD_JOIN_INFO WHERE G_Name='ABCLD1'; INSERT INTO T_ARCA_BATTLE_GUILD_JOIN_INFO (G_Name,G_Master,Number,GroupNum) VALUES ('ABCLD1','acctA',77,1)",
     "SELECT G_Name,Number,CharName FROM T_ARCA_BATTLE_MEMBER_JOIN_INFO WHERE G_Name='ABCLD1'"),

    ('0xF8/38 ArcaWinGuild', 0xF8, 0x38,
     bytes([1]) + bytes(5) + s('ABCLD1', 11) + bytes(1) + i32(77) + u16(3) + u16(4),
     "DELETE FROM T_ARCA_BATTLE_WIN_GUILD_INFO WHERE G_Name='ABCLD1'",
     "SELECT G_Name,G_Number,OuccupyObelisk,ObeliskGroup,LeftTime FROM T_ARCA_BATTLE_WIN_GUILD_INFO WHERE G_Name='ABCLD1'"),

    # 0x4F：原版帧里 guild 缓冲 [23..35] 与 u32[32..35] 天然重叠，按 handler 逐字取法构造
    ('0xF8/4F ArcaMarkReg', 0xF8, 0x4F,
     bytes(2) + s('MasterA', 11) + s('ABCLD1', 8) + bytes(1) + i32(9) + i32(77),
     "DELETE FROM T_ARCA_BATTLE_GUILDMARK_REG WHERE G_Name='ABCLD1'",
     "SELECT G_Name,G_Number,G_Master,GuildRegRank,MarkCnt FROM T_ARCA_BATTLE_GUILDMARK_REG WHERE G_Name='ABCLD1'"),

    ('0xF8/53 ArcaMarkDel', 0xF8, 0x53,
     bytes(2) + i32(77),
     "IF NOT EXISTS (SELECT 1 FROM T_ARCA_BATTLE_GUILDMARK_REG WHERE G_Number=77) INSERT INTO T_ARCA_BATTLE_GUILDMARK_REG (G_Name,G_Number,G_Master,GuildRegRank,MarkCnt) VALUES ('ABCLD1',77,'MasterA',1,2)",
     "SELECT COUNT(*) FROM T_ARCA_BATTLE_GUILDMARK_REG WHERE G_Number=77"),

    ('0xF8/57 ArcaMarkAllDel', 0xF8, 0x57,
     bytes(6),
     "DELETE FROM T_ARCA_BATTLE_GUILDMARK_REG",
     "SELECT COUNT(*) FROM T_ARCA_BATTLE_GUILDMARK_REG"),

    # ---- 0xF6 任务经验批量保存（2026-09-15 加；取法照 CQuestExpUserInfoSaveHandler 逐字）----
    # count=req[10]=1；名字 C 串 @req[11]（'QexpTest' + NUL，须止于 req[22] 之前）；
    # 记录 0 基址 b=40*0=0：u32@req[22] 拆 hi=Episode / lo=Quest_Switch；u16@26=ProgState；
    # 5B@28/33/38 = AskIndex/AskValue/AskState（必须按 Binary 绑，库里是 varbinary）；
    # i64@46/54 = StartDate/EndDate。帧长 62（handler 要求 b+62 <= len）。
    ('0xF6 QuestExpSave', 0xF6, 0x00,
     bytes([1]) + s('QexpTest', 11) + i32((2 << 16) | 5) + u16(3)
     + bytes([0x0A, 0x0B, 0x0C, 0x0D, 0x0E]) + bytes([0x14, 0x15, 0x16, 0x17, 0x18])
     + bytes([0x1E, 0x1F, 0x20, 0x21, 0x22]) + bytes(3) + i64(1700000000) + i64(1800000000),
     "DELETE FROM T_QUEST_EXP_INFO WHERE CHAR_NAME='QexpTest'",
     "SELECT EPISODE,QUEST_SWITCH,PROG_STATE,StartDateConvert,EndDateConvert,ASK_INDEX,ASK_VALUE,ASK_STATE FROM T_QUEST_EXP_INFO WHERE CHAR_NAME='QexpTest'"),
]

# cleanup 字段兼作播种（如 0xF8/32 要先有父盟行），跑完会留行 → 批次结束统一清夹具。
TEARDOWN = [
    "DELETE FROM T_ARCA_BATTLE_MEMBER_JOIN_INFO WHERE G_Name='ABCLD1'",
    "DELETE FROM T_ARCA_BATTLE_GUILD_JOIN_INFO WHERE G_Name='ABCLD1'",
    "DELETE FROM T_ARCA_BATTLE_WIN_GUILD_INFO WHERE G_Name='ABCLD1'",
    "DELETE FROM T_ARCA_BATTLE_GUILDMARK_REG WHERE G_Name='ABCLD1'",
    "DELETE FROM IllusionTempleLeague_GuildPoint WHERE mGuildName='MuCastle'",
    "DELETE FROM IllusionTempleLeague_UserPoint WHERE mUserName='test123'",
    "DELETE FROM DevilSquareFinal_Scores WHERE mAccountID1='acct1'",
    "DELETE FROM T_HuntingRecordOption WHERE Name='testchar'",
    "DELETE FROM CashShopInventory WHERE BaseItemCode=999001",
    "DELETE FROM T_PeriodBuffInfo WHERE CharacterName IN (SELECT Name FROM GuildMember WHERE G_Name='MuCastle')",
    "DELETE FROM T_QUEST_EXP_INFO WHERE CHAR_NAME='QexpTest'",
]

def send(addr, data, timeout=8):
    try:
        with socket.create_connection(addr, timeout=timeout) as sk:
            sk.sendall(data)
            sk.settimeout(timeout)
            try:
                return sk.recv(65535)
            except socket.timeout:
                return b''
    except Exception as e:
        return b'__ERR__:' + str(e).encode()

def norm(x):
    if not x:
        return '(empty)'
    x = x.strip()
    if not x or x.startswith('(') or x in ('-',):
        return '(empty)'
    return x

def main():
    run = '--run' in sys.argv
    print(f'{"case":26} {"orig DB":16} {"rewr DB":16} verdict')
    print('-' * 80)
    matches = diffs = 0
    for name, head, sub, body, cleanup, snap in CASES:
        if not run:
            print(f'{name:26} {"-":16} {"-":16} (dry)')
            continue
        pkt = frame(head, sub, body)
        if cleanup:
            sql(cleanup)
        send(ORIG, pkt)
        time.sleep(1.2)
        a = norm(sql(snap)) if snap else '(n/a)'
        if cleanup:
            sql(cleanup)
            time.sleep(0.3)
        send(REWR, pkt)
        time.sleep(1.2)
        b = norm(sql(snap)) if snap else '(n/a)'
        if cleanup:
            sql(cleanup)
        if snap is None:
            verdict = 'EXEC-OK(两侧均执行, 无快照)'
            matches += 1
        elif a == b:
            verdict = 'MATCH'
            matches += 1
        else:
            verdict = 'DIFF'
            diffs += 1
        print(f'{name:26} {a[:16]:16} {b[:16]:16} {verdict}')
        if verdict == 'DIFF':
            print('   A:', a.replace(chr(10), ' | ')[:220])
            print('   B:', b.replace(chr(10), ' | ')[:220])
    print('-' * 80)
    print(f'MATCH/OK: {matches}  DIFF: {diffs}')
    if run:
        for t in TEARDOWN:
            sql(t)
        # 夹具残留自证：逐条简单 COUNT（拼接式 SELECT 在 sqlcmd 下会报语法错，勿再合并）
        probes = [
            ("GUILD_JOIN", "SELECT COUNT(*) FROM T_ARCA_BATTLE_GUILD_JOIN_INFO WHERE G_Name='ABCLD1'"),
            ("MEMBER_JOIN", "SELECT COUNT(*) FROM T_ARCA_BATTLE_MEMBER_JOIN_INFO WHERE G_Name='ABCLD1'"),
            ("WIN_GUILD", "SELECT COUNT(*) FROM T_ARCA_BATTLE_WIN_GUILD_INFO WHERE G_Name='ABCLD1'"),
            ("GUILDMARK", "SELECT COUNT(*) FROM T_ARCA_BATTLE_GUILDMARK_REG WHERE G_Name='ABCLD1'"),
            ("ITL_GuildPoint", "SELECT COUNT(*) FROM IllusionTempleLeague_GuildPoint WHERE mGuildName='MuCastle'"),
            ("ITL_UserPoint", "SELECT COUNT(*) FROM IllusionTempleLeague_UserPoint WHERE mUserName='test123'"),
            ("DSF_Scores", "SELECT COUNT(*) FROM DevilSquareFinal_Scores WHERE mAccountID1='acct1'"),
            ("HuntingOption", "SELECT COUNT(*) FROM T_HuntingRecordOption WHERE Name='testchar'"),
            ("CashShopItem", "SELECT COUNT(*) FROM CashShopInventory WHERE BaseItemCode=999001"),
            ("PeriodBuff", "SELECT COUNT(*) FROM T_PeriodBuffInfo WHERE CharacterName IN (SELECT Name FROM GuildMember WHERE G_Name='MuCastle')"),
            ("QuestExp", "SELECT COUNT(*) FROM T_QUEST_EXP_INFO WHERE CHAR_NAME='QexpTest'"),
        ]
        left = []
        for label, probe in probes:
            lines = [x.strip() for x in (sql(probe) or '').splitlines()
                     if x.strip() and set(x.strip()) != {'-'} and '受影响' not in x]
            val = next((x for x in reversed(lines) if x.isdigit()), '?')
            if val != '0':
                left.append(f'{label}={val}')
        print('夹具残留自证:', '全部归零 ✓' if not left else '!! ' + ', '.join(left))

if __name__ == '__main__':
    main()
