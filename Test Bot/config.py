# -*- coding: utf-8 -*-
"""Test Bot 集中配置（P0-1，2026-11-05）。

以前 11 个脚本各抄一份 `HWID` / `PID` / `GOBJ_BASE` / 端口 —— 换机器要改 11 处。
现在只改这里，或在环境变量里覆盖（环境变量优先，兼容旧脚本的 `MU_GS_PID` / `MU_GS_HOST`）。

⚠ 这里只有**常量与路径**，不做 IO、不连网 —— 任何脚本 import 它都不会有副作用。
"""
import os

HERE = os.path.dirname(os.path.abspath(__file__))
LOGS = os.path.join(HERE, "logs")
EVIDENCE = os.path.join(HERE, "evidence")
DOCS = os.path.join(HERE, "docs")
TESTS = os.path.join(HERE, "tests")

# ---------- 网络 ----------
GS_HOST = os.environ.get("MU_GS_HOST", "127.0.0.1")
GS_PORT_ORIGINAL = int(os.environ.get("MU_GS_PORT_ORIGINAL", "55901"))   # 原版 MUPAK 21.1.2
GS_PORT_REWRITE = int(os.environ.get("MU_GS_PORT_REWRITE", "55911"))     # S21-GameServer 重写
CS_HOST = os.environ.get("MU_CS_HOST", "192.168.200.100")
CS_PORT = int(os.environ.get("MU_CS_PORT", "44405"))
SERVER_ID = int(os.environ.get("MU_SERVER_ID", "20"))

# ---------- 账号（数据库实测，明文密码；见总册 §1.3） ----------
#: 账号 → (密码, 角色名)。角色名 8B 定长（选角帧 `C1 0C 01 26 <name 8B>`）。
ACCOUNTS = {
    "robot": ("1111", "bot1"),        # 1 级
    "1111": ("1111", "amon"),         # 19 级，有武器
    "2222": ("2222", "Knight500"),    # 500 级
}
DEFAULT_ACCOUNT = os.environ.get("MU_ACCOUNT", "robot")

#: HWID 帧固定值（78B：`C1 4E 01 FF` + 74B XOR[FD,48,FF]）
HWID = os.environ.get(
    "MU_HWID",
    "0123ABCD-4567EF01-23456789-ABCDEF01-23456789-ABCDEF01-23456789-ABCDEF01",
)

# ---------- 原版 GS 内存（标定器，不是主证据；见 ROADMAP §4） ----------
#: 全局对象槽表基址（静态地址；随版本变，装载/换版后必须重定位）
GOBJ_BASE = int(os.environ.get("MU_GOBJ_BASE", "0x14A0FAE38"), 0)
GS_PID = int(os.environ.get("MU_GS_PID", "30572"))

#: 对象偏移（原版，2026-11-04 实测；`+0x138` 的 HP 语义**未证**，勿当定论）
OBJ = {
    "state": 0x18,        # u32 == 3 才是「游戏内」
    "name": 142,          # 16B 明文，NUL 截断
    "kind": 128,          # u16：1 = 角色（玩家），2 = 怪物
    "x_src": 352,         # u16 起点 X
    "y_src": 354,         # u16 起点 Y
    "dir": 356,           # u8  首方向
    "x": 386,             # u16 终点 X ★ 位移判据
    "y": 388,             # u16 终点 Y
    "viewport": 1120,     # u64 视口表（75 槽 × 6B）
    "hp_unverified": 0x138,
    "skill_table": 1000,  # u64 技能记录表（32B/项，技能号在 +12）
}
#: 对象槽扫描区间（角色列表 / 怪物列表都在这两段里；`find_obj` 只扫角色段）
SLOT_RANGE_CHAR = (23000, 26000)
SLOT_RANGE_ALL = (0, 20000)

# ---------- 节奏（原版 accept 按源 IP 有时间窗，20–30s 自恢复） ----------
ACCEPT_COOLDOWN = float(os.environ.get("MU_ACCEPT_COOLDOWN", "25"))
HEARTBEAT_SECS = float(os.environ.get("MU_HEARTBEAT_SECS", "20"))
FRAME_TIMEOUT = float(os.environ.get("MU_FRAME_TIMEOUT", "0.5"))

# ---------- 善后 ----------
#: 异常退出会留下 `ConnectStat=1`，下次登录卡超时（README 坑 #4）
CLEANUP_SQL = "UPDATE MEMB_STAT SET ConnectStat=0 WHERE memb___id='{account}';"
SQLCMD = os.environ.get("MU_SQLCMD", "sqlcmd")

#: 重写侧 / 原版侧不能共用同一个账号做 A/B（两侧 DS 同库 ⇒ 状态互相污染）
SIDE_SWITCH_ACCOUNT = {"original": "robot", "rewrite": "robot"}


def log_path(name):
    """取一个 logs/ 下的路径并确保目录存在。"""
    os.makedirs(LOGS, exist_ok=True)
    return os.path.join(LOGS, name)


def evidence_path(name):
    os.makedirs(EVIDENCE, exist_ok=True)
    return os.path.join(EVIDENCE, name)
