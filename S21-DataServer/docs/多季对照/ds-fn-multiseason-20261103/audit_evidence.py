# -*- coding: utf-8 -*-
"""证据引用可核性审计：把分片里每条 `evidence` 的 `路径:行号` 真去查文件是否存在、行号是否在范围内。

只验**可核性**（不是行号乱写的、文件确实存在），不验语义正确 —— 语义仍靠人工回读（见报告 §2.4）。
另附三项合同检查：五侧字段是否填齐、一致条是否至少有一条带证据、有差条是否同时有 severity/todo。
"""
import io, os, re, sys, json, glob, collections

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = r"E:\MU单机\S20S21服务端逆向"
IGCN = r"E:\IGCN S21"
SIDES = {"s95": [os.path.join(IGCN, "IGCN-S9.5-完整版", "zSources"),
                       # S9.5 有两套语料：zSources 是改过的项目树，_reference/official-9.5.1.15
                       # 是官服原件。agent 引到后者是合法的，必须两个根都试，否则误报"文件不存在"。
                       os.path.join(IGCN, "IGCN-S9.5-完整版")],
         "s12": [os.path.join(IGCN, "Sources S12")],
         "s13": [os.path.join(IGCN, "emulador-muemu-s13", "source-files")],
         "s16": [os.path.join(IGCN, "参考-S16-Legend")]}
LINE_RE = re.compile(r"^(.+?\.(?:cpp|c|h|hpp)):(\d+)$")
_n_cache = {}


def nlines(path):
    if path in _n_cache:
        return _n_cache[path]
    try:
        with io.open(path, "rb") as f:
            n = f.read().count(b"\n") + 1
    except Exception:
        n = None
    _n_cache[path] = n
    return n


def main(recheck=False):
    """同一套可核性/合同/锚强度门，既扫生产分片，也可 --recheck 扫 B 轮盲复核分片。
    复核分片的引用同样要能回查——§2.7 的改判结论就靠这些行号撑着。"""
    sub, pat = ("shards_recheck", "DSR*.json") if recheck else ("shards", "DSM*.json")
    out = "index/evidence_audit_recheck.json" if recheck else "index/evidence_audit.json"
    src = sorted(glob.glob(os.path.join(HERE, sub, pat)))
    print("扫描目录：%s/%s（%d 个分片）" % (sub, pat, len(src)))
    ok = over = missing = nonurl = empty = 0
    bad = []
    contract = collections.Counter()
    per_side = collections.defaultdict(collections.Counter)
    for f in src:
        b = os.path.basename(f)[:-5]
        if b == "DSMBENCH":
            continue
        d = json.load(io.open(f, encoding="utf-8"))
        for k, r in d.get("verdicts", {}).items():
            if r.get("overall") == "待判":
                continue
            # 合同检查
            for s in ("s95", "s12", "s13", "s16", "native"):
                if not isinstance(r.get(s), dict) or not r[s].get("verdict"):
                    contract["%s 侧字段缺失" % s] += 1
            if r.get("overall") == "有差" and (not r.get("severity") or not (r.get("todo") or "").strip()):
                contract["有差缺 severity/todo"] += 1
            evs = [r[s].get("evidence", "") for s in ("s95", "s12", "s13", "s16", "native")
                   if isinstance(r.get(s), dict)]
            if r.get("overall") == "一致" and not any(evs):
                contract["一致但五侧均无证据"] += 1
            # 行号可核性
            for s in ("s95", "s12", "s13", "s16"):
                x = r.get(s)
                if not isinstance(x, dict):
                    continue
                e = (x.get("evidence") or "").strip()
                if not e:
                    empty += 1
                    continue
                m = LINE_RE.match(e)
                if not m:
                    nonurl += 1
                    continue
                rel = m.group(1).replace("/", os.sep)
                cands = [os.path.join(r, rel) for r in SIDES[s]]
                n = next((nlines(c) for c in cands if nlines(c) is not None), None)
                fp = next((c for c in cands if nlines(c) is not None), cands[0])
                if n is None:
                    missing += 1
                    bad.append((b, s, e, "文件不存在"))
                elif int(m.group(2)) < 1 or int(m.group(2)) > n:
                    over += 1
                    bad.append((b, s, e, "行号越界（该文件 %d 行）" % n))
                else:
                    ok += 1
                    per_side[s]["ok"] += 1
    tot = ok + over + missing
    print("旧季 evidence 行号可核性：通过 %d / 可核 %d (%.1f%%)；行号越界 %d；文件不存在 %d；"
          "空证据 %d；非 path:line 形态 %d" % (ok, tot, 100.0 * ok / max(tot, 1), over, missing, empty, nonurl))
    for s in ("s95", "s12", "s13", "s16"):
        print("   %-4s 可核通过 %d" % (s, per_side[s]["ok"]))
    print("合同检查：", dict(contract) or "全部通过")
    if bad:
        print("\n不可核引用清单（前 20）：")
        for x in bad[:20]:
            print("  ", x)
    with io.open(os.path.join(HERE, out), "w", encoding="utf-8") as fh:
        json.dump({"ok": ok, "over": over, "missing_file": missing, "empty": empty,
                   "non_pathline": nonurl, "contract": dict(contract), "bad": bad[:60]},
                  fh, ensure_ascii=False, indent=1)
    # §2.5·B：native 锚强度分级 —— 可核 ≠ 真读了伪码
    ADDR = re.compile(r"(sub_[0-9A-Fa-f]{6,}|FUN_[0-9A-Fa-f]{6,}|:\d{3,})")
    n_strong = n_weak = n_critical = 0
    critical = []
    for f in src:
        b = os.path.basename(f)[:-5]
        if b == "DSMBENCH":
            continue
        d = json.load(io.open(f, encoding="utf-8"))
        for k, r in d.get("verdicts", {}).items():
            n = r.get("native")
            if not isinstance(n, dict) or r.get("overall") != "一致" or n.get("verdict") != "一致":
                continue
            strong = bool(ADDR.search(n.get("evidence", "") or ""))
            n_strong += strong
            n_weak += not strong
            if not strong and all(
                    (not isinstance(r.get(s), dict)) or r[s].get("verdict") == "旧季无对应"
                    for s in ("s95", "s12", "s13", "s16")):
                n_critical += 1
                critical.append((b, k.split("::")[-1]))
    print("native 锚强度：强 %d · 弱 %d · **承重弱锚（四季皆无对应，一致只靠这条）%d**"
          % (n_strong, n_weak, n_critical))
    for x in critical[:12]:
        print("   承重弱锚:", x, "→ 须补地址/行号，或显式登记为弱锚（§2.5·B）")
    # 已显式登记为弱锚的条目不再算门失败，只算"已知余留"；新出现的仍会失败
    acc = set()
    ap = os.path.join(HERE, "index", "accepted_weak_anchors.json")
    if os.path.exists(ap):
        acc = {(x.get("batch"), x.get("key")) for x in json.load(io.open(ap, encoding="utf-8"))}
    new_critical = [x for x in critical if (x[0], x[1]) not in acc]
    print("  其中已登记为弱锚 %d 条、**新增未登记 %d 条**" % (len(critical) - len(new_critical), len(new_critical)))
    print("wrote " + out)
    return 1 if (bad or new_critical or contract) else 0


if __name__ == "__main__":
    sys.exit(main(recheck="--recheck" in sys.argv))
