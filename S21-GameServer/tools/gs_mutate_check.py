#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""GS 变异检查作业器（第一百零三轮临时件 → 第一百零四轮正式入库）。

★ 为什么需要它（本仓既有判决的直接落地）
    · 第七十六轮：「**断言过了 ≠ 断言咬得住**，只有变异检查能区分」；
    · 第七十九轮：「**变异本身也要能编译，否则它证明不了任何事**」（那次 BUILD-FAIL 留档）；
    · 第一百零三轮：一次变异要改**三处**才构成「回退形态」（换并发容器时必须连 `GetOrCreate`
      /`Release` 一起换，只改字段签名直接编译失败）⇒ 作业器必须支持**多靶点成组替换**。

★ 判据（写在代码里，不写在文档里）
    1) 每一组 old 在 `S21-GameServer/src/*.cs` 里必须**恰好命中一处**；
       命中 0 处 ⇒ 多因**行尾不匹配**（入库 .cs 有相当比例是 CRLF）⇒ 自动按 CRLF 归一再试一次，
       仍不唯一即**拒跑**（多处命中说明变异没打到点上，跑了也是假结论）；
    2) 打完全部补丁才 build；build 失败 ⇒ 判 **BUILD-FAIL**（退出码 4）并说明「它证明不了任何事」；
    3) build 成功才跑 rig；rig 非零退出 = **RED（门在干活）**，零退出 = **GREEN**
       ⇒ ⚠ GREEN 不是通过，是「断言没咬住」，**必须**给机理解释并登记成账（第一百零三轮 §四-52）；
    4) `finally` **无条件还原**，并逐文件读回比对原文自证（== 原文才算干净）。

用法：
    python S21-GameServer/tools/gs_mutate_check.py <名> <rig> old1 new1 [old2 new2 ...]
    python S21-GameServer/tools/gs_mutate_check.py <名> --self-test pairs.json
    rig ∈ {--self-test, --integration-test, --golden-test}
退出码：0 = RED（变异被咬住）· 5 = GREEN（断言没咬住）· 3 = 拒跑（靶点不唯一）· 4 = BUILD-FAIL
"""
import io
import json
import os
import subprocess
import sys

for _stream in (sys.stdout, sys.stderr):
    try:
        _stream.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))      # S21-GameServer/
SRC = os.path.join(ROOT, "src")
DLL = os.path.join(SRC, "bin", "Release", "net8.0", "GameServer.Rewrite.dll")
DOTNET = os.environ.get("DOTNET", r"C:\Users\apple\.dotnet\dotnet.exe")


def read(path):
    return io.open(path, encoding="utf-8-sig", newline="").read()


BOM = b"\xef\xbb\xbf"


def read_raw(path):
    with open(path, "rb") as fh:
        return fh.read()


def write(path, text, bom):
    # ★★★ 第一百三十一轮修：原来这里写死 `io.open(path, "w", encoding="utf-8-sig")`
    #   ⇒ **每次落盘都补一个 BOM**。本仓 `.cs` 的 BOM 是混的（`GameServerHost.cs` 有、
    #   `ItemFamilyProtocol.cs` 没有），于是变异跑完之后**无 BOM 的文件被永久加上 3 个字节**，
    #   而原「还原自证」用同一个 utf-8-sig 读回来比**字符串** ⇒ 看不见那 3 个字节，照报
    #   「OK（== 原文）」—— 实测踩到：`ItemRepairFlow.cs` 留 BOM 残留、`git status` 报脏。
    #   ⇒ 两条一起改：**按原文件的 BOM 有无写回**，自证改成**逐字节**比对（见 finally）。
    raw = text.encode("utf-8")
    with open(path, "wb") as fh:
        fh.write(BOM + raw if bom else raw)


def find_targets(old):
    hits = []
    for entry in sorted(os.listdir(SRC)):
        if not entry.endswith(".cs"):
            continue
        path = os.path.join(SRC, entry)
        text = read(path)
        count = text.count(old)
        if count:
            hits.append((path, text, count))
    return hits


def main():
    if len(sys.argv) < 4:
        print(__doc__)
        return 3
    name, rig = sys.argv[1], sys.argv[2]
    if sys.argv[3].endswith(".json") and len(sys.argv) == 4:
        pairs = [tuple(p) for p in json.load(io.open(sys.argv[3], encoding="utf-8"))]
    else:
        if len(sys.argv) % 2 == 0:
            print("!! old/new 必须成对")
            return 3
        pairs = [(sys.argv[i], sys.argv[i + 1]) for i in range(3, len(sys.argv), 2)]

    plans = []
    for old, new in pairs:
        target, repl = old, new
        hits = find_targets(target)
        total = sum(h[2] for h in hits)
        if total == 0 and "\n" in old:
            target, repl = old.replace("\n", "\r\n"), new.replace("\n", "\r\n")
            hits = find_targets(target)
            total = sum(h[2] for h in hits)
            if total == 1:
                print("###（靶子按 CRLF 归一后命中 —— 入库 .cs 有 CRLF 也有纯 LF）")
        print(f"### 组: 命中 {total} 处 / {len(hits)} 文件   ← {old[:70]}")
        if total != 1:
            print("!! 命中数不是 1 —— 变异没有唯一落点，拒跑（跑了也是假结论）")
            return 3
        path0 = hits[0][0]
        # ★ 第一百三十一轮：落变异**之前**留一份原始字节 + BOM 有无 ——
        #   还原自证要靠它做**逐字节**比对（原来的字符串比对看不见 BOM）。
        plans.append((path0, hits[0][1], target, repl, read_raw(path0), read_raw(path0).startswith(BOM)))

    print(f"### MUT {name}: {len(plans)} 组替换")
    try:
        for path, text, old, new, _, bom in plans:
            write(path, text.replace(old, new), bom)
        build = subprocess.run([DOTNET, "build", SRC, "-c", "Release", "--nologo"],
                               capture_output=True, text=True, encoding="utf-8", errors="replace")
        if build.returncode != 0:
            print(f"### build: FAILED (exit {build.returncode}) —— 变异本身不能编译 ⇒ 它证明不了任何事；"
                  "把靶子改成「整个修复合体的回退形态」再跑")
            for line in [l for l in build.stdout.splitlines() if ": error" in l.lower()][:4]:
                print("   ", line.strip()[:230])
            return 4
        print("### build: OK (exit 0)")

        run = subprocess.run([DOTNET, DLL, rig], capture_output=True, text=True,
                             encoding="utf-8", errors="replace", timeout=1800)
        lines = (run.stdout + run.stderr).splitlines()
        keys = [l for l in lines if any(k in l for k in
                ("Self test failed", "Unhandled", "ASSERTIONS EXECUTED",
                 "INTEGRATION-TEST PASSED:", "GOLDEN-TEST", "FAILED"))]
        print(f"### run {rig}: exit={run.returncode}")
        for line in keys[-5:]:
            print("   ", line.strip()[:240])
        print("### 判定:", "RED（断言咬住了，修复是承重的）" if run.returncode != 0 else
              "GREEN（断言没咬住 ⇒ 必须给机理解释并登记成账，不许当通过算）")
        return 0 if run.returncode != 0 else 5
    finally:
        for path, text, _, _, raw_before, bom in plans:
            write(path, text, bom)
            # ★ 第一百三十一轮：自证改成**逐字节** —— 原来的 `read(path) == text`
            #   两边都过 utf-8-sig，BOM 加没加、加几个字节一律看不见（就是它放走本次残留的）。
            same = read_raw(path) == raw_before
            print(f"### 还原自证 {os.path.basename(path)}:",
                  "OK（逐字节 == 原文）" if same else "!! 还原失败（字节级），手工检查")
        # ★★ 还原后**必须重建**（第一百零七轮续二补）：
        #   上面那句自证只覆盖**源码**，不覆盖**产物** —— 上一次 rig 跑完时 bin/ 里是
        #   **变异版的二进制**，而工具到此就结束了 ⇒ 后续手工跑台架会读到一个
        #   「源码里已不存在」的形态。实测踩到：自检报「任务 0 RequireMinLevel 实得 -1」，
        #   回查源码却是对的（RequireMinLevel/RequireMaxLevel 都在），重建即绿。
        #   ⇒ 这条与第 2 条「变异本身也要能编译」同族：**工具的收尾也必须让工作树自洽**。
        if plans:
            rebuild = subprocess.run([DOTNET, "build", SRC, "-c", "Release", "--nologo"],
                                     capture_output=True, text=True,
                                     encoding="utf-8", errors="replace")
            print("### 还原后重建:",
                  "OK（bin/ 与源码一致）" if rebuild.returncode == 0
                  else "!! 重建失败 —— bin/ 可能仍是变异版，手工跑一次 build")


if __name__ == "__main__":
    sys.exit(main())
