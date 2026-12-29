# -*- coding: utf-8 -*-
"""报告自洽核：把 §2.2 里写下的数字与 merge/audit 的实跑值对账。

报告是人写的，数字会漂。这个脚本每次收口后跑一遍，任何对不上就退出码非 0，
避免"报告说 100% 通过、实际没重跑"这种自证。
"""
import io, os, re, json, sys, subprocess, collections, glob

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", "..", ".."))


def find_report():
    """报告按六模块归类后被搬进 `_功能面对照/data/`，且以后还可能再搬。
    写死一层目录就会像 2026-11-03 那样静默 FileNotFoundError ⇒ 改为全夹搜索。"""
    pat = os.path.join(ROOT, "_功能面对照", "**", "19-DS多赛季功能与结构对照-2026-11-03.md")
    hits = sorted(glob.glob(pat, recursive=True))
    if not hits:
        raise SystemExit("找不到 19 号报告（`_功能面对照/**` 下无此文件）——先确认它被搬到哪里")
    return hits[0]


REPORT = find_report()
UNIVERSE = 1049


def live():
    mj = json.load(io.open(os.path.join(HERE, "index", "merged.json"), encoding="utf-8"))
    merged = mj["merged"]
    dist = collections.Counter(r.get("overall") for r in merged.values())
    prod = {k: r for k, r in merged.items() if ".//DSMBENCH" not in k and "SelfTest" not in k
            and "CrossServerTest" not in k and "IntegrationSelfTest" not in k
            and "LiveSqlSchemaClone" not in k and "CrossServerSelfTest" not in k}
    sev = collections.Counter(r.get("severity") for r in merged.values() if r.get("overall") == "有差")
    defects = 0
    for f in os.listdir(os.path.join(HERE, "shards")):
        if f.startswith("DSM") and f.endswith(".json"):
            d = json.load(io.open(os.path.join(HERE, "shards", f), encoding="utf-8"))
            defects += len(d.get("defects") or [])
    return {
        "judged": len(merged),
        "prod_judged": len(prod),
        "bench": len(merged) - len(prod),
        "dist": dict(dist),
        "sev": dict(sev),
        "defects": defects,
        "problems": len(mj.get("problems") or []),
        "pending": len(mj.get("pending") or []),
    }


def audit():
    p = os.path.join(HERE, "index", "evidence_audit.json")
    if not os.path.exists(p):
        return None
    a = json.load(io.open(p, encoding="utf-8"))
    tot = a["ok"] + a["over"] + a["missing_file"]
    return {"ok": a["ok"], "total": tot, "over": a["over"], "missing": a["missing_file"]}


def claims(t):
    """从 §2.2 表格里抽已写下的数字。"""
    out = {}
    m = re.search(r"已判 \| \*\*(\d+) / (\d+)\*\*", t)
    if m:
        out["judged"], out["universe"] = int(m.group(1)), int(m.group(2))
    m = re.search(r"`overall` 分布 \| 一致 (\d+) · 旧季无对应 (\d+).*?有差 (\d+) · 我们多实现 (\d+) · 证据不足 (\d+)", t)
    if m:
        out["dist"] = {"一致": int(m.group(1)), "旧季无对应": int(m.group(2)),
                       "有差": int(m.group(3)), "我们多实现": int(m.group(4)), "证据不足": int(m.group(5))}
    m = re.search(r"有差严重度 \| 中 (\d+) · 低 (\d+)", t)
    if m:
        out["sev"] = {"中": int(m.group(1)), "低": int(m.group(2))}
    m = re.search(r"主侧缺陷登记 \| (\d+) 条", t)
    if m:
        out["defects"] = int(m.group(1))
    m = re.search(r"机器门违规 \| \*\*(\d+)\*\*", t)
    if m:
        out["problems"] = int(m.group(1))
    m = re.search(r"\*\*(\d+)/(\d+) = ([\d.]+)%\*\* 通过", t)
    if m:
        out["evid"] = (int(m.group(1)), int(m.group(2)), float(m.group(3)))
    m = re.search(r"生产函数 (\d+) 条", t)
    if m:
        out["prod"] = int(m.group(1))
    return out


def main():
    t = io.open(REPORT, encoding="utf-8").read()
    c, L, A = claims(t), live(), audit()
    bad = []

    def chk(name, got, want):
        if want is None:
            return
        if got != want:
            bad.append("%s: 报告写 %r，实跑 %r" % (name, want, got))

    chk("已判条数", L["judged"], c.get("judged"))
    chk("宇宙", UNIVERSE, c.get("universe"))
    if c.get("prod") is not None:
        chk("生产判读范围", UNIVERSE - L["bench"], c["prod"])
    for k, v in (c.get("dist") or {}).items():
        chk("分布·" + k, L["dist"].get(k), v)
    for k, v in (c.get("sev") or {}).items():
        chk("严重度·" + k, L["sev"].get(k), v)
    chk("缺陷登记", L["defects"], c.get("defects"))
    chk("机器门违规", L["problems"], c.get("problems"))
    if A and c.get("evid"):
        chk("证据可核通过数", A["ok"], c["evid"][0])
        chk("证据可核总数", A["total"], c["evid"][1])
    print("实跑：已判 %d（生产 %d + 台架 %d）/ 宇宙 %d，分布 %s，缺陷 %d，门违规 %d，待判 %d"
          % (L["judged"], L["prod_judged"], L["bench"], UNIVERSE,
             json.dumps(L["dist"], ensure_ascii=False), L["defects"], L["problems"], L["pending"]))
    print("报告抽到字段：", sorted(c.keys()))
    if bad:
        print("\n不一致项：")
        for x in bad:
            print("  !", x)
        return 1
    print("\n报告数字与实跑一致。")
    return 0


if __name__ == "__main__":
    sys.exit(main())
