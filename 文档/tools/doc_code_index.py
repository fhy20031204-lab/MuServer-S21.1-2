#!/usr/bin/env python3
"""文档 ↔ 代码 双向索引生成器（2026-10-17 立）。

为什么需要它：

  本仓文档是按**轮次**长出来的（总账/代码地图/卷宗），不是按**代码**长出来的。
  于是「我要改 ItemRepairFlow.cs，该读哪几份文档的哪几节」这个问题，
  目前只能靠人记 —— 而 GS 源码 84 个文件、DS 133 个、全仓 338 个。

  本工具产出两张正交的表：

    A 文档 → 代码   每份文档提到了哪些源码文件 / 哪些伪码地址
    B 代码 → 文档   每个源文件被哪些文档提到（含出现次数）

  B 才是改代码时的入口。A 用来判「这份文档还算不算代码文档」。

判据与口径（写死在这里，文档不复制）：

  文档范围 = 已跟踪 ∪ 未忽略未跟踪的现存 md，剔 `reference/`、剔 `.ida-mcp/`
             （★ 与 `doc_index_diff.py` 同口径 —— 那两道尺子不能各走各的）
  代码锚点 = 文档正文里出现的 `\\w+\\.cs`，且**必须命中磁盘上真实存在的源文件名**
             （不命中即忽略：`GameServerHost.cs` 这种真名才算，正文里的示例写法不算）
  伪码锚点 = `sub_[0-9A-Fa-f]{6,}` 与 `0x140[0-9A-Fa-f]{5,}`（只计数，不进 B 表）

用法：
  python 文档/tools/doc_code_index.py                 # 人读摘要 + 写两张 tsv
  python 文档/tools/doc_code_index.py --no-write      # 只看摘要
  python 文档/tools/doc_code_index.py --code ItemRepairFlow.cs   # 单文件反查

退出码：0 = 正常（本工具是**面**不是门：没有阈值可判，覆盖率由人判）。
"""
import os
import re
import subprocess
import sys

for _stream in (sys.stdout, sys.stderr):
    try:
        _stream.reconfigure(errors="replace")
    except Exception:
        pass

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
DOCS_DIR = os.path.join(ROOT, "文档")
CS_ANCHOR_RE = re.compile(r"\b([A-Za-z_][A-Za-z0-9_]*\.cs)\b")
ADDR_RE = re.compile(r"(sub_[0-9A-Fa-f]{6,}|0x140[0-9A-Fa-f]{5,})")

# 服务目录 = 参与「覆盖率」统计的顶层目录（与 G10 的 TOPS 一致）
TOPS = ("S20-", "S21-", "Common")


def git_ls(pattern):
    out = subprocess.run(["git", "ls-files", pattern], cwd=ROOT,
                         capture_output=True, text=True, encoding="utf-8", errors="replace")
    return [p.strip().replace("\\", "/") for p in out.stdout.splitlines() if p.strip()]


def in_scope_docs():
    # 文档合并时旧稿可能尚未暂存删除，新手册也尚未入索引。
    # 两边都以当前磁盘为准，避免生成已删除旧稿的空行或漏掉新入口。
    docs = set()
    for args in (["*.md"], ["--others", "--exclude-standard", "*.md"]):
        result = subprocess.run(["git", "ls-files", "-z"] + args, cwd=ROOT,
                                capture_output=True, text=True, encoding="utf-8", errors="replace")
        docs.update(p for p in result.stdout.split("\0") if p)
    clone_roots = [p[:-len("文档/README.md")] for p in docs
                   if p.startswith("build/") and p.endswith("/文档/README.md")]
    return sorted(p for p in docs if not p.startswith(("reference/", ".ida-mcp/"))
                  and os.path.isfile(os.path.join(ROOT, p))
                  and not any(p.startswith(base) for base in clone_roots))


def source_files():
    """磁盘上的源文件（剔 obj/bin），返回 basename -> [relpath, ...]。"""
    by_name = {}
    for top in os.listdir(ROOT):
        if not (top.startswith(TOPS) and os.path.isdir(os.path.join(ROOT, top))):
            continue
        for dirpath, dirnames, filenames in os.walk(os.path.join(ROOT, top)):
            dirnames[:] = [d for d in dirnames if d not in ("obj", "bin")]
            for name in filenames:
                if name.endswith(".cs"):
                    rel = os.path.relpath(os.path.join(dirpath, name), ROOT).replace("\\", "/")
                    by_name.setdefault(name, []).append(rel)
    return by_name


def read_text(rel):
    try:
        with open(os.path.join(ROOT, rel.replace("/", os.sep)), encoding="utf-8", errors="replace") as fh:
            return fh.read()
    except OSError:
        return ""


def main(argv):
    write = "--no-write" not in argv
    by_name = source_files()
    known = set(by_name)

    docs = in_scope_docs()
    doc_rows = []          # (doc, bytes, lines, anchors, addrs)
    code_hits = {}         # cs basename -> {doc: count}
    for rel in docs:
        text = read_text(rel)
        anchors = [a for a in CS_ANCHOR_RE.findall(text) if a in known]
        addrs = ADDR_RE.findall(text)
        doc_rows.append((rel, len(text.encode("utf-8")), text.count("\n") + 1,
                         sorted(set(anchors)), len(addrs)))
        for a in set(anchors):
            code_hits.setdefault(a, {})[rel] = text.count(a)

    # ── 反查单个文件 ────────────────────────────────────────────────────────
    if "--code" in argv:
        target = argv[argv.index("--code") + 1]
        if target not in known:
            print("⛔ 磁盘上没有这个源文件：%s" % target)
            return 0
        hits = code_hits.get(target, {})
        print("%s  →  %d 份文档提到它" % (target, len(hits)))
        print("   磁盘路径：%s" % " · ".join(by_name[target]))
        for doc, n in sorted(hits.items(), key=lambda kv: -kv[1]):
            print("   %3d 次  %s" % (n, doc))
        if not hits:
            print("   ⛔ 没有任何文档提到它")
        return 0

    # ── 摘要 ────────────────────────────────────────────────────────────────
    print("文档 ↔ 代码 双向索引（口径见本脚本 docstring）")
    print()
    print("  范围内文档      %d 份（当前工作树现存 md，含未忽略未跟踪件，剔 reference/、.ida-mcp/ 和 build 全树副本）" % len(docs))
    print("  磁盘源文件      %d 个（剔 obj/bin）" % len(known))
    covered = set(code_hits)
    print("  有文档提及的     %d 个（%.0f%%）" % (len(covered), 100.0 * len(covered) / max(1, len(known))))
    print("  零提及的         %d 个" % (len(known - covered)))
    print()

    zero_docs = [r for r in doc_rows if not r[3]]
    print("  文档侧：提到 0 个源文件的 %d 份 / %d 份（这些是方法论、台账、历史档，不是代码文档）"
          % (len(zero_docs), len(doc_rows)))
    top = sorted(doc_rows, key=lambda r: -len(r[3]))[:6]
    print("  提到源文件最多的 6 份：")
    for rel, size, lines, anchors, addrs in top:
        print("    %3d 个  %s" % (len(anchors), rel))
    print()

    # 按服务算覆盖率
    print("  按服务（磁盘口径）：")
    for top_dir in sorted({p.split("/")[0] for p in known and [r for rows in by_name.values() for r in rows]}):
        files = [r for rows in by_name.values() for r in rows if r.startswith(top_dir + "/")]
        if not files:
            continue
        names = {os.path.basename(f) for f in files}
        cov = names & covered
        print("    %-22s %3d 个文件 · %3d 个有文档（%.0f%%）"
              % (top_dir, len(files), len(cov), 100.0 * len(cov) / max(1, len(files))))

    if write:
        out_a = os.path.join(DOCS_DIR, "doc_code_index.tsv")
        out_b = os.path.join(DOCS_DIR, "code_doc_index.tsv")
        with open(out_a, "w", encoding="utf-8", newline="\n") as fh:
            fh.write("doc\tbytes\tlines\tcs_anchors\taddr_anchors\tcs_list\n")
            for rel, size, lines, anchors, addrs in sorted(doc_rows):
                fh.write("%s\t%d\t%d\t%d\t%d\t%s\n"
                         % (rel, size, lines, len(anchors), addrs, ";".join(anchors)))
        with open(out_b, "w", encoding="utf-8", newline="\n") as fh:
            fh.write("source\tpath\tdoc_count\ttotal_mentions\tdocs\n")
            for name in sorted(known):
                hits = code_hits.get(name, {})
                fh.write("%s\t%s\t%d\t%d\t%s\n"
                         % (name, ";".join(by_name[name]), len(hits), sum(hits.values()),
                            ";".join("%s(%d)" % (d, n) for d, n in sorted(hits.items()))))
        print()
        print("  已写 %s" % os.path.relpath(out_a, ROOT))
        print("  已写 %s" % os.path.relpath(out_b, ROOT))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
