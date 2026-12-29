#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""一次性导出全库伪码 —— 带"单写者租约 + 只读工作副本"的防损坏入口。

为什么要有它（2026-11-04 复盘）：
    · 仓里 4 份 `.i64` 曾变成空库，根因是**多个 idat 同时持同一份仓库 IDB 各自回写**
      （bridge 每 30~60 s 重启 idat，旧实例未杀净 ⇒ 回写被打断 ⇒ 库头还是 `IDA2`、内容为 0）。
    · 所以：**仓库原件只当只读母本**，任何分析都在 `%TEMP%` 的工作副本上做；
      同一份 IDB 同时只允许一个写者（租约文件 `*.owner.json`），跑完自动释放。

用法：
    python S21-GameServer/tools/gs_pseudo_export.py --idb ida_db/s21/GameServerU.exe.i64 \
        --out-dir ida_pseudo/GameServer_pseudo
    # 试跑 300 个函数：
    ... --limit 300 --out-dir %TEMP%\\pseudo_try
    # 跑挂后续跑（跳过已完成）：
    ... --resume
"""
import argparse
import ctypes
import hashlib
import json
import os
import shutil
import subprocess
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
SCRIPTS = os.path.join(HERE, "ida_scripts")
PAYLOAD = os.path.join(SCRIPTS, "export_pseudo_all.py")
DEFAULT_WORK = os.path.join(os.environ.get("TEMP", "."), "ida_work")

try:  # Windows 控制台默认 GBK，打 emoji / 全角符号会 UnicodeEncodeError
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")
except Exception:
    pass

STILL_ACTIVE = 259


# --------------------------------------------------------------------- 环境
def find_ida_dir():
    env = os.environ.get("IDADIR")
    if env and os.path.isfile(os.path.join(env, "idat.exe")):
        return env
    for base in (r"C:\Program Files", r"C:\Program Files (x86)"):
        if not os.path.isdir(base):
            continue
        for name in sorted(os.listdir(base), reverse=True):
            if name.startswith("IDA") and os.path.isfile(os.path.join(base, name, "idat.exe")):
                return os.path.join(base, name)
    return None


def find_venv_python():
    p = os.path.join(os.environ.get("APPDATA", ""), r"Hex-Rays\IDA Pro\venv\Scripts\python.exe")
    return p if os.path.isfile(p) else None


def child_env(ida_dir, venv):
    env = dict(os.environ)
    env["IDADIR"] = ida_dir
    if venv:
        env["IDAPYTHON_VENV_EXECUTABLE"] = venv
    return env


# --------------------------------------------------------------------- 租约
def pid_alive(pid):
    try:
        k = ctypes.windll.kernel32
        h = k.OpenProcess(0x1000, False, int(pid))  # QUERY_LIMITED_INFORMATION
        if not h:
            return False
        code = ctypes.c_ulong()
        ok = k.GetExitCodeProcess(h, ctypes.byref(code))
        k.CloseHandle(h)
        return bool(ok) and code.value == STILL_ACTIVE
    except Exception:
        return False


class Lease:
    """同一 IDB 只允许一个写者；属主进程死了则自动接管。"""

    def __init__(self, idb, force=False):
        self.path = idb + ".owner.json"
        self.mine = False
        self.force = force
        self.info = None

    def acquire(self):
        payload = json.dumps({
            "pid": os.getpid(),
            "host": os.environ.get("COMPUTERNAME", "?"),
            "started": time.strftime("%Y-%m-%d %H:%M:%S"),
            "cwd": os.getcwd(),
            "argv": sys.argv[:6],
        }, ensure_ascii=False)
        for attempt in (0, 1):
            try:
                fd = os.open(self.path, os.O_CREAT | os.O_EXCL | os.O_WRONLY)
                with os.fdopen(fd, "w", encoding="utf-8") as f:
                    f.write(payload)
                self.mine = True
                self.info = json.loads(payload)
                return True, None
            except FileExistsError:
                try:
                    cur = json.load(open(self.path, encoding="utf-8"))
                except Exception:
                    cur = {}
                owner = cur.get("pid")
                alive = pid_alive(owner) if owner else False
                if alive and not self.force:
                    return False, "已被 pid=%s（%s）持有，起始 %s" % (
                        owner, cur.get("host", "?"), cur.get("started", "?"))
                stale = "%s.stale.%s" % (self.path, time.strftime("%Y%m%d_%H%M%S"))
                try:
                    os.replace(self.path, stale)
                    print("[lease] 接管陈旧租约：%s（owner pid=%s alive=%s → %s）" % (
                        self.path, owner, alive, os.path.basename(stale)))
                except OSError as e:
                    return False, "陈旧租约无法接管：%s" % e
        return False, "租约获取失败"

    def release(self):
        if self.mine:
            try:
                os.remove(self.path)
            except OSError:
                pass
            self.mine = False


# --------------------------------------------------------------------- 副本
def sidecars(idb):
    stem, ext = os.path.splitext(idb)
    out = []
    if ext.lower() == ".i64":
        for e in (".id0", ".id1", ".id2", ".nam", ".til"):
            p = stem + e
            if os.path.isfile(p):
                out.append(p)
    return out


def sha256(path, chunk=8 << 20):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        while True:
            b = f.read(chunk)
            if not b:
                break
            h.update(b)
    return h.hexdigest()


def prepare_copy(idb, workdir):
    os.makedirs(workdir, exist_ok=True)
    stem = os.path.splitext(os.path.basename(idb))[0]
    dst = os.path.join(workdir, stem + "_work.i64")
    print("[copy] 母本（只读）%s  →  工作副本 %s" % (idb, dst))
    shutil.copy2(idb, dst)
    for sc in sidecars(idb):
        ext = os.path.splitext(sc)[1]
        shutil.copy2(sc, os.path.splitext(dst)[0] + ext)
        print("[copy] 分体件 %s" % ext)
    return dst


def run_export(idb_copy, out_dir, shard_size, limit, resume, timeout, ida_dir, venv, workdir):
    params = {
        "out_dir": out_dir,
        "shard_size": shard_size,
        "resume": resume,
        "limit": limit,
        "log_path": os.path.join(out_dir, "_progress.log"),
    }
    os.makedirs(out_dir, exist_ok=True)
    wrapper = os.path.join(workdir, "_run_export.py")
    with open(wrapper, "w", encoding="utf-8") as f:
        f.write("PARAMS = %r\n" % (params,))  # ★ 必须用 repr：json.dumps 会写出 true/false/null（Python 不认识）
        f.write("_p = %r\n" % PAYLOAD)
        f.write("exec(compile(open(_p, encoding='utf-8').read(), _p, 'exec'), globals())\n")

    log = os.path.join(workdir, "idat_export.log")
    cmd = [os.path.join(ida_dir, "idat.exe"), "-A", "-S" + wrapper, "-L" + log, idb_copy]
    print("[run] %s" % " ".join(cmd))
    t0 = time.time()
    try:
        proc = subprocess.run(cmd, capture_output=True, text=True, env=child_env(ida_dir, venv),
                              timeout=timeout, errors="replace")
        rc = proc.returncode
    except subprocess.TimeoutExpired:
        print("[run] 超时（%ss）· 日志 %s" % (timeout, log))
        rc = -9
    print("[run] idat exit=%s · %.0fs · log=%s" % (rc, time.time() - t0, log))
    return rc, log


def main(argv=None):
    ap = argparse.ArgumentParser(description="一次性导出伪码（单写者租约 + 只读副本）")
    ap.add_argument("--idb", required=True, help="仓库 IDB（只读母本，不会被写）")
    ap.add_argument("--out-dir", required=True, help="分片输出目录，如 ida_pseudo/GameServer_pseudo")
    ap.add_argument("--shard-size", type=int, default=500, help="每片函数数（默认 500，与旧快照一致）")
    ap.add_argument("--limit", type=int, default=None, help="只跑前 N 个函数（调试用）")
    ap.add_argument("--timeout", type=int, default=3600, help="idat 超时秒数（默认 3600）")
    ap.add_argument("--work-dir", default=DEFAULT_WORK, help="工作副本目录（默认 %%TEMP%%\\ida_work）")
    ap.add_argument("--keep-copy", action="store_true", help="保留工作副本（默认跑完删除）")
    ap.add_argument("--no-resume", action="store_true", help="忽略 _progress.json，从头跑")
    ap.add_argument("--force", action="store_true", help="强行接管仍存活的租约（慎用）")
    args = ap.parse_args(argv)

    idb = os.path.abspath(args.idb)
    out_dir = os.path.abspath(args.out_dir)
    if not os.path.isfile(idb):
        print("❌ IDB 不存在：%s" % idb)
        return 3
    ida_dir = find_ida_dir()
    if not ida_dir:
        print("❌ 找不到 idat.exe（IDADIR 无效且 Program Files 下无 IDA）")
        return 3
    venv = find_venv_python()
    print("[env] IDA=%s" % ida_dir)
    print("[env] venv=%s" % (venv or "(未配置)"))

    lease = Lease(idb, force=args.force)
    ok, why = lease.acquire()
    if not ok:
        print("⛔ 拒绝并行：%s\n   另一路正在跑同一份 IDB。等它结束，或 --force 接管。" % why)
        return 2
    print("[lease] 已获取 %s（pid=%s）" % (lease.path, os.getpid()))

    copy_path = None
    try:
        src_hash = sha256(idb)
        print("[hash] 母本 sha256=%s" % src_hash[:16])
        copy_path = prepare_copy(idb, args.work_dir)
        if not sidecars(idb):
            if sha256(copy_path) != src_hash:
                print("⛔ 副本校验失败，中止（母本未动）")
                return 4
            print("[hash] 副本校验通过")

        rc, log = run_export(copy_path, out_dir, args.shard_size, args.limit,
                             not args.no_resume, args.timeout, ida_dir, venv, args.work_dir)
        manifest = os.path.join(out_dir, "manifest.json")
        # ★ 判据是产物，不是 idat 退出码：-S 载荷正常跑完，idat 仍可能返回 1（IDA 的既有行为）
        if os.path.isfile(manifest):
            m = json.load(open(manifest, encoding="utf-8"))
            print("\n✅ 导出完成：%s" % manifest)
            for k in ("binary", "ida_version", "image_base", "nfunctions", "ok", "empty", "shards", "seconds"):
                if k in m:
                    print("   %-12s %s" % (k, m[k]))
            print("   落盘 %s" % out_dir)
        else:
            print("\n❌ 未产出 manifest（exit=%s）· 看日志尾部：" % rc)
            if os.path.isfile(log):
                print("\n".join(open(log, encoding="utf-8", errors="replace").read().splitlines()[-15:]))
            return 4
        print("[verify] 母本 sha256 复核=%s（应与上面一致 ⇒ 母本未被写）" % sha256(idb)[:16])
        return 0
    finally:
        lease.release()
        print("[lease] 已释放")
        if copy_path and not args.keep_copy:
            for p in [copy_path] + [os.path.splitext(copy_path)[0] + e for e in (".id0", ".id1", ".id2", ".nam", ".til")]:
                try:
                    if os.path.isfile(p):
                        os.remove(p)
                except OSError:
                    pass
            print("[copy] 工作副本已删除")


if __name__ == "__main__":
    raise SystemExit(main())
