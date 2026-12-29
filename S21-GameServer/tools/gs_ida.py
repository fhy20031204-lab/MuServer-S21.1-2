#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""gs_ida.py —— IDA 调用的**唯一入口**（固化版，2026-10-17 立）

为什么有这个文件
================
此前每次取证都是「临时拼一条 `idat -A -Sxxx.py` + 一个只活一轮的脚本」，落点散在
`.ida-mcp/`、`_diff_s20_s21/`、临时目录里 —— 属于本仓自己骂过的「调完就忘的临时会话是负债不是资产」。
本文件把 IDA 的调用**固化成四个子命令 + 一组随包 IDAPython 载荷**，
并把「解释器 / venv / 安装目录 / 输出目录 / 超时 / 日志」全部收口到一处。

它不做什么
==========
· 不替代交互式 GUI，也不替代官方 MCP（`uvx ida-mcp`，见
  `.ida-mcp/IDA_MCP三条通道分类_2026-10-17.md`）—— 本文件只负责**可复跑的批处理**。
· 不写业务判断：只吐原始数据（字符串/函数/伪码），语义判读留在各自的取证档。

子命令
======
    python S21-GameServer/tools/gs_ida.py check
        环境自检：IDADIR / idat.exe / venv / 版本。

    python S21-GameServer/tools/gs_ida.py strings <input> [--idb X.i64] [--out strings.json]
        全量字符串字面量 + 引用函数（≤4 个/串）+ 函数数 + imagebase。

    python S21-GameServer/tools/gs_ida.py funcs <input|idb> [--out funcs.json]
        函数清单（地址/名字/大小/所属段）。

    python S21-GameServer/tools/gs_ida.py decompile <input|idb> --addr 0x140395E60 [--addr ...] [--out decomp.json]
        指定地址反编译（Hex-Rays），返回 {addr: 伪码}。

    python S21-GameServer/tools/gs_ida.py script <input|idb> --py my_ida.py [--out out.json]
        跑任意 IDAPython 载荷；载荷里可用 `PARAMS`（含 out 等）且已 `auto_wait()`。

约定
====
· `<input>` 是**二进制**时：默认 IDB = `ida_db/<s20|s21>/<basename>.i64`（2026-10-17 统一目录）；不存在则先建（`-o`），存在则直接复用。
· `<input>` 是 **.i64** 时：直接当数据库打开，不再建。
· 所有载荷都先 `idaapi.auto_wait()`（等全量分析结束）—— 不 auto_wait 拿到的是半成品，
  这是本仓 2026-10-17 实测踩过的坑（函数数 8,179 vs 19,531）。
· 运行产物（临时载荷/日志）落在 `--workdir`（缺省 `<repo>/S21-GameServer/.ida-runs/<时间戳>/`），
  已被 `.gitignore` 排除；结果 JSON 默认落同目录。
· IDA 版本要**一致才可比**：函数数/串数一律带版本口径（见代码地图 §二 的登记）。

退出码：0 成功 · 2 环境问题 · 3 IDA 运行失败 · 4 载荷报错（看 JSON 的 `err`）
"""

from __future__ import annotations

import argparse
import glob
import json
import os
import shutil
import subprocess
import sys
import time
from datetime import datetime

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
SCRIPTS = os.path.join(HERE, "ida_scripts")
DEFAULT_WORKROOT = os.path.join(REPO, "S21-GameServer", ".ida-runs")

EXIT_ENV, EXIT_RUN, EXIT_PAYLOAD = 2, 3, 4


# --------------------------------------------------------------------------- 环境

def find_ida_dir() -> str | None:
    """IDADIR 优先；否则扫 `C:\Program Files\IDA Professional *` 取版本最高者。"""
    env = os.environ.get("IDADIR", "").strip()
    if env and os.path.isfile(os.path.join(env, "idat.exe")):
        return env
    cands = [d for d in glob.glob(r"C:\Program Files\IDA Professional *") if os.path.isdir(d)]
    cands = [d for d in cands if os.path.isfile(os.path.join(d, "idat.exe"))]
    if not cands:
        return None
    def ver(d):
        tail = os.path.basename(d).split()[-1]
        try:
            return tuple(int(x) for x in tail.split("."))
        except ValueError:
            return (0,)
    return sorted(cands, key=ver)[-1]


def find_venv_python() -> str | None:
    """IDAPYTHON_VENV_EXECUTABLE 优先；否则用 hcli 建的 IDA 专用 venv。"""
    env = os.environ.get("IDAPYTHON_VENV_EXECUTABLE", "").strip()
    if env and os.path.isfile(env):
        return env
    guess = os.path.join(os.environ.get("APPDATA", ""), "Hex-Rays", "IDA Pro", "venv", "Scripts", "python.exe")
    return guess if os.path.isfile(guess) else None


def child_env(ida_dir: str, venv: str | None) -> dict:
    env = dict(os.environ)
    env["IDADIR"] = ida_dir
    if venv:
        env["IDAPYTHON_VENV_EXECUTABLE"] = venv
    return env


def ida_version(ida_dir: str) -> str:
    exe = os.path.join(ida_dir, "ida.exe")
    if not os.path.isfile(exe):
        return "?"
    try:
        out = subprocess.run(
            ["powershell", "-NoProfile", "-Command",
             f"(Get-Item '{exe}').VersionInfo.FileVersion"],
            capture_output=True, text=True, timeout=30)
        return (out.stdout or "").strip() or "?"
    except Exception:
        return "?"


# --------------------------------------------------------------------------- 运行

def make_workdir(base: str | None) -> str:
    root = base or DEFAULT_WORKROOT
    stamp = datetime.now().strftime("%Y%m%d_%H%M%S")
    d = os.path.join(root, stamp)
    os.makedirs(d, exist_ok=True)
    return d


def run_payload(input_path: str, payload: str, params: dict, *,
                idb: str | None, workdir: str | None, timeout: int, keep: bool) -> tuple[int, str]:
    """把载荷 + 参数拼成一个临时脚本，交给 `idat -A -S` 跑。返回 (退出码, 结果JSON路径或错误)。"""
    ida_dir = find_ida_dir()
    if not ida_dir:
        return EXIT_ENV, "未找到 IDA（IDADIR 无效且 C:\\Program Files\\IDA Professional * 下无 idat.exe）"
    idat = os.path.join(ida_dir, "idat.exe")
    venv = find_venv_python()

    wd = make_workdir(workdir)
    out_json = params.setdefault("out", os.path.join(wd, "out.json"))
    os.makedirs(os.path.dirname(out_json) or wd, exist_ok=True)

    payload_path = payload if os.path.isabs(payload) else os.path.join(SCRIPTS, payload)
    if not os.path.isfile(payload_path):
        return EXIT_ENV, f"载荷不存在: {payload_path}"

    wrapper = os.path.join(wd, "_run.py")
    with open(wrapper, "w", encoding="utf-8") as f:
        f.write("import json\n")
        f.write("PARAMS = %s\n" % json.dumps(params, ensure_ascii=False))
        f.write("_payload = %r\n" % payload_path)
        f.write("exec(compile(open(_payload, encoding='utf-8').read(), _payload, 'exec'), globals())\n")

    log = os.path.join(wd, "idat.log")
    target = idb if (idb and os.path.isfile(idb)) else input_path
    cmd = [idat, "-A", f"-S{wrapper}", f"-L{log}"]
    if not (idb and os.path.isfile(idb)):
        if idb:
            os.makedirs(os.path.dirname(os.path.abspath(idb)), exist_ok=True)
            cmd.append(f"-o{idb}")
        target = input_path
    cmd.append(target)

    print(f"[gs_ida] {' '.join(cmd)}", flush=True)
    t0 = time.time()
    try:
        proc = subprocess.run(cmd, capture_output=True, text=True,
                              env=child_env(ida_dir, venv), timeout=timeout)
    except subprocess.TimeoutExpired:
        return EXIT_RUN, f"IDA 超时（{timeout}s）· 日志 {log}"
    dt = time.time() - t0
    print(f"[gs_ida] idat exit={proc.returncode} · {dt:.0f}s · log={log}", flush=True)

    if not os.path.isfile(out_json):
        tail = "\n".join((open(log, encoding="utf-8", errors="replace").read().splitlines()[-8:])) if os.path.isfile(log) else ""
        return EXIT_RUN, f"未产出 {out_json}\n{tail}"
    try:
        data = json.load(open(out_json, encoding="utf-8"))
    except Exception as e:
        return EXIT_RUN, f"结果不是合法 JSON: {e}"
    if not data.get("ok"):
        return EXIT_PAYLOAD, f"载荷报错: {str(data.get('err'))[:800]}"
    if not keep:
        try:
            os.remove(wrapper)
        except OSError:
            pass
    return 0, out_json


def summarize(path: str) -> None:
    d = json.load(open(path, encoding="utf-8"))
    keys = [k for k in ("image_base", "nfuncs", "nstrings", "n") if k in d]
    print("  结果:", ", ".join(f"{k}={d[k]}" for k in keys) or "(无摘要字段)")
    print("  文件:", path)


# --------------------------------------------------------------------------- 子命令

def cmd_check(_args) -> int:
    ida = find_ida_dir()
    venv = find_venv_python()
    print("=== gs_ida 环境自检 ===")
    print(f"  IDADIR           : {ida or '(未找到)'}")
    if ida:
        print(f"  idat.exe         : {'在' if os.path.isfile(os.path.join(ida, 'idat.exe')) else '缺'}")
        print(f"  ida.exe 版本     : {ida_version(ida)}")
        print(f"  idalib           : {'在' if os.path.isdir(os.path.join(ida, 'idalib')) else '缺'}")
    print(f"  IDA Python venv  : {venv or '(未配置，将用 IDA 自带解释器)'}")
    print(f"  载荷目录         : {SCRIPTS} · {len(os.listdir(SCRIPTS)) if os.path.isdir(SCRIPTS) else 0} 个")
    print(f"  运行根目录       : {DEFAULT_WORKROOT}")
    return 0 if ida else EXIT_ENV


def _default_idb(input_path: str) -> str:
    """IDB 落点统一到 ida_db/<s20|s21>/（2026-10-17 规范）：任何非 .i64 输入都映射进去。

    · 输入在 `dump/s20_unpacked/` 或路径含 `/s20/` ⇒ `ida_db/s20/<basename>.i64`
    · 其余 ⇒ `ida_db/s21/<basename>.i64`
    显式 `--idb X.i64` 仍然优先（逃生口）。
    """
    if input_path.lower().endswith(".i64"):
        return input_path
    p = os.path.abspath(input_path)
    low = p.replace("\\", "/").lower()
    ver = "s20" if ("/dump/s20_unpacked/" in low or "/s20/" in low) else "s21"
    return os.path.join(REPO, "ida_db", ver, os.path.basename(p) + ".i64")


def cmd_strings(args) -> int:
    idb = args.idb or (None if args.input.lower().endswith(".i64") else _default_idb(args.input))
    params = {"out": args.out or ""}
    if not params["out"]:
        params.pop("out")
    rc, msg = run_payload(args.input, "export_strings.py", params,
                          idb=idb, workdir=args.workdir, timeout=args.timeout, keep=args.keep)
    if rc == 0:
        summarize(msg)
    else:
        print("[gs_ida] FAIL:", msg)
    return rc


def cmd_funcs(args) -> int:
    idb = args.idb or (None if args.input.lower().endswith(".i64") else _default_idb(args.input))
    params = {"out": args.out} if args.out else {}
    rc, msg = run_payload(args.input, "export_funcs.py", params,
                          idb=idb, workdir=args.workdir, timeout=args.timeout, keep=args.keep)
    if rc == 0:
        summarize(msg)
    else:
        print("[gs_ida] FAIL:", msg)
    return rc


def cmd_decompile(args) -> int:
    if not args.addr:
        print("[gs_ida] decompile 需要至少一个 --addr")
        return EXIT_ENV
    addrs = [a if a.lower().startswith("0x") else "0x" + a for a in args.addr]
    idb = args.idb or (None if args.input.lower().endswith(".i64") else _default_idb(args.input))
    params = {"addrs": addrs}
    if args.out:
        params["out"] = args.out
    rc, msg = run_payload(args.input, "decompile_addrs.py", params,
                          idb=idb, workdir=args.workdir, timeout=args.timeout, keep=args.keep)
    if rc == 0:
        d = json.load(open(msg, encoding="utf-8"))
        got = [a for a, t in d.get("code", {}).items() if t.strip()]
        print(f"  反编译成功 {len(got)}/{len(addrs)} 个地址")
        print("  文件:", msg)
    else:
        print("[gs_ida] FAIL:", msg)
    return rc


def cmd_script(args) -> int:
    if not os.path.isfile(args.py):
        print(f"[gs_ida] 载荷不存在: {args.py}")
        return EXIT_ENV
    idb = args.idb or (None if args.input.lower().endswith(".i64") else _default_idb(args.input))
    wd = make_workdir(args.workdir)
    target_payload = os.path.join(wd, "_user_payload.py")
    shutil.copyfile(args.py, target_payload)
    params = {"out": args.out} if args.out else {}
    # ★ 修：target_payload 是绝对路径，必须原样传（此前传裸名 ⇒ run_payload 会去
    #   tools/ida_scripts/ 下找、报「载荷不存在」，script 子命令因此从未跑通过）
    rc, msg = run_payload(args.input, target_payload, params,
                          idb=idb, workdir=wd, timeout=args.timeout, keep=args.keep)
    if rc == 0:
        print("  载荷执行完成 · 输出:", msg)
    else:
        print("[gs_ida] FAIL:", msg)
    return rc


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(prog="gs_ida.py", description="IDA 调用唯一入口（固化版）")
    sub = ap.add_subparsers(dest="cmd", required=True)

    common = dict(help="超时秒")
    wk = dict(help="运行目录（缺省 S21-GameServer/.ida-runs/<时间戳>）")

    p = sub.add_parser("check", help="环境自检")
    p.set_defaults(func=cmd_check)

    p = sub.add_parser("strings", help="导出字符串 + 引用函数")
    p.add_argument("input", help="二进制或 .i64")
    p.add_argument("--idb", default=None)
    p.add_argument("--out", default=None)
    p.add_argument("--workdir", default=None, **wk)
    p.add_argument("--timeout", default=1800, type=int, **common)
    p.add_argument("--keep", action="store_true")
    p.set_defaults(func=cmd_strings)

    p = sub.add_parser("funcs", help="导出函数清单")
    p.add_argument("input")
    p.add_argument("--idb", default=None)
    p.add_argument("--out", default=None)
    p.add_argument("--workdir", default=None, **wk)
    p.add_argument("--timeout", default=1800, type=int, **common)
    p.add_argument("--keep", action="store_true")
    p.set_defaults(func=cmd_funcs)

    p = sub.add_parser("decompile", help="按地址反编译")
    p.add_argument("input")
    p.add_argument("--addr", action="append", default=[], help="可多次给（0x...）")
    p.add_argument("--idb", default=None)
    p.add_argument("--out", default=None)
    p.add_argument("--workdir", default=None, **wk)
    p.add_argument("--timeout", default=1800, type=int, **common)
    p.add_argument("--keep", action="store_true")
    p.set_defaults(func=cmd_decompile)

    p = sub.add_parser("script", help="跑任意 IDAPython 载荷")
    p.add_argument("input")
    p.add_argument("--py", required=True)
    p.add_argument("--idb", default=None)
    p.add_argument("--out", default=None)
    p.add_argument("--workdir", default=None, **wk)
    p.add_argument("--timeout", default=1800, type=int, **common)
    p.add_argument("--keep", action="store_true")
    p.set_defaults(func=cmd_script)

    args = ap.parse_args(argv)
    return args.func(args)


if __name__ == "__main__":
    sys.exit(main())
