#!/usr/bin/env python3
"""G10 跟踪口径闭合门 —— 「磁盘上有」与「git 认得」必须是同一个集合。

为什么有这道门（2026-10-17 UDP 心跳刀立）：

  G1（`gs_size_census.py`）的口径是「**已跟踪 + 未跟踪未忽略**」，
  G6（`carrier_sync.py`）的口径是「`git ls-files` 直出」。
  两把尺子在同一棵树上**同时成立**过整整若干轮：

      磁盘 84 个 .cs   vs   已跟踪 83 个

  差的那一个是 `S21-GameServer/src/TransportCipher.cs`（330 行，**GS 线路密码层唯一实现**：
  外层仿射 + C3/C4 DESX 信封 + 上行 XOR32 链，刀 1A/1A-2/1B 全在这一个文件里）。
  它从落盘起就没进过任何一次 `git add`，而**九个门全绿** —— 因为没有任何一道门去比这两个数。
  `git clean -fdx` 一次就能把那条链连根删掉。

  ⇒ 本门只判一件事：**每个服务目录下的 .cs，磁盘集合 == git 集合**。
     差额非空即红，逐名列出并带行数（行数只用于判断严重性，不是判据）。

口径（写死在这里，文档不复制）：
  磁盘集合   = 各顶层目录（S20-*/S21-*/Common）递归 *.cs，**剔除 obj/ 与 bin/**
  git 集合   = `git ls-files "*.cs"`，同样按顶层目录过滤
  只统计**目录里存在 .cs 的**顶层目录（空目录不计）

两类差额都判红：
  ① 磁盘有、git 无  ⇒ 未跟踪的源码（本门的立项理由）
  ② git 有、磁盘无  ⇒ 已删但没 `git rm` 的僵尸条目

用法：
  python S21-GameServer/tools/gs_track_parity.py      # 人读
  python S21-GameServer/tools/gs_track_parity.py -q   # 只出结论（preflight 用）

退出码：0 = 闭合；1 = 有差额；2 = 环境异常（git 不可用 / 不在仓库里）
"""
import os
import subprocess
import sys

for _stream in (sys.stdout, sys.stderr):
    try:
        _stream.reconfigure(errors="replace")
    except Exception:
        pass

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SKIP_DIRS = {"obj", "bin"}
TOPS = ("S20-", "S21-", "Common")


def disk_set(top):
    """该顶层目录下的 .cs 集合（相对仓库根、正斜杠）。"""
    found = set()
    base = os.path.join(ROOT, top)
    if not os.path.isdir(base):
        return found
    for dirpath, dirnames, filenames in os.walk(base):
        dirnames[:] = [d for d in dirnames if d not in SKIP_DIRS]
        for name in filenames:
            if not name.endswith(".cs"):
                continue
            rel = os.path.relpath(os.path.join(dirpath, name), ROOT).replace("\\", "/")
            found.add(rel)
    return found


def git_set():
    result = subprocess.run(
        ["git", "ls-files", "*.cs"], cwd=ROOT,
        capture_output=True, text=True, encoding="utf-8", errors="replace",
    )
    if result.returncode != 0:
        print("⛔ git ls-files 失败（退出码 %d）—— 本门无法判定" % result.returncode)
        print((result.stderr or "").strip()[:400])
        raise SystemExit(2)
    return {line.strip().replace("\\", "/") for line in result.stdout.splitlines() if line.strip()}


def _case_twin(rel, pool):
    """在另一个差额集合里找**只差大小写**的同名条目（Windows 上不可见的那种改名）。"""
    lowered = rel.lower()
    for candidate in pool:
        if candidate.lower() == lowered:
            return candidate
    return None


def line_count(rel):
    path = os.path.join(ROOT, rel.replace("/", os.sep))
    try:
        with open(path, "r", encoding="utf-8", errors="replace") as handle:
            return sum(1 for _ in handle)
    except OSError:
        return -1


def main(argv):
    quiet = "-q" in argv or "--quiet" in argv

    tracked = git_set()
    tops = [
        entry for entry in sorted(os.listdir(ROOT))
        if entry.startswith(TOPS) and os.path.isdir(os.path.join(ROOT, entry))
    ]

    if not quiet:
        print("跟踪口径闭合门（G10）—— 口径 A = git ls-files · 口径 B = 磁盘（剔 obj/bin）")
        print()

    rows = []
    untracked = []
    zombie = []
    for top in tops:
        disk = disk_set(top)
        if not disk:
            continue
        tracked_here = {p for p in tracked if p.startswith(top + "/")}
        rows.append((top, len(tracked_here), len(disk)))
        untracked.extend(sorted(disk - tracked_here))
        zombie.extend(sorted(tracked_here - disk))

    if not quiet:
        width = max(len(top) for top, _, _ in rows) if rows else 8
        for top, ntrack, ndisk in rows:
            mark = "✓" if ntrack == ndisk else "⛔"
            print("  %s %-*s 跟踪 %3d / 磁盘 %3d" % (mark, width, top, ntrack, ndisk))
        print()

    if untracked:
        print("  ⛔ 磁盘有、git 无 —— %d 个（未跟踪的源码）" % len(untracked))
        twins = 0
        for rel in untracked:
            twin = _case_twin(rel, zombie)
            if twin is not None:
                twins += 1
                print("      %s （%d 行） ← 大小写改名：git 索引里还叫 %s"
                      % (rel, line_count(rel), twin.rsplit("/", 1)[-1]))
                continue
            print("      %s （%d 行）" % (rel, line_count(rel)))
        print("      ⇒ 修法：`git add <路径>`，并同轮同步 README.md:17 的承载行（四个分项 + 总数）")
        if twins:
            print("        ⚠ 大小写改名在 Windows 上不可见（FS 大小写不敏感）⇒ git 索引停在旧写法；")
            print("          修法 = `git rm --cached <旧名>` + `git add <新名>`（只 `git add` 不会消掉旧名）")
        print()

    if zombie:
        print("  ⛔ git 有、磁盘无 —— %d 个（僵尸条目）" % len(zombie))
        for rel in zombie:
            twin = _case_twin(rel, untracked)
            suffix = "（大小写改名的旧写法，见上）" if twin is not None else ""
            print("      %s%s" % (rel, suffix))
        print("      ⇒ 修法：`git rm --cached <路径>`（文件已不在本地）")
        print()

    if untracked or zombie:
        print("TRACK-PARITY FAIL —— 差额 %d 个（未跟踪 %d · 僵尸 %d）"
              % (len(untracked) + len(zombie), len(untracked), len(zombie)))
        return 1

    total_tracked = sum(r[1] for r in rows)
    total_disk = sum(r[2] for r in rows)
    print("TRACK-PARITY OK —— %d 个目录逐个闭合（跟踪 %d = 磁盘 %d）"
          % (len(rows), total_tracked, total_disk))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
