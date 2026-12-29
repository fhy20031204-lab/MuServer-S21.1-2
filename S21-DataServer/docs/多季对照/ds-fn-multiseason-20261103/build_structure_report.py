# -*- coding: utf-8 -*-
"""S21 DataServer × 四赛季 结构对照计算（产出 index/structure.json + 控制台摘要）。

结构面按四个层次对照，全部**不依赖内码与寄存器值**：
  L1 进程与分发形态（人工裁定，这里只登记机器可证的规模）
  L2 文件/类规模与模块划分
  L3 数据面：存储过程 / 表 / 查询宏 的集合关系
  L4 函数面：同名/同主函数名的覆盖率，以及"我们独有"清单
"""
import io, os, re, json, collections

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = r"E:\MU单机\S20S21服务端逆向"
IDX = os.path.join(HERE, "index")

SEASON_LABEL = {"s95": "S9.5", "s12": "S12", "s13": "S13", "s16": "S16"}


def norm(s):
    return re.sub(r"[^a-z0-9]", "", (s or "").lower())


def strip_c(n):
    for pre in ("csp", "ctbl", "cmu", "ct", "c"):
        if n.startswith(pre) and len(n) > len(pre) + 2:
            return n[len(pre):]
    return n


def main():
    inv = json.load(io.open(os.path.join(IDX, "inventory.json"), encoding="utf-8"))
    out = {"scale": {}, "dataface": {}, "fnface": {}, "module_map": {}}

    # ---------- L2 规模 ----------
    for k in ("s95", "s12", "s13", "s16"):
        t = inv[k]["totals"]
        out["scale"][k] = {"label": SEASON_LABEL[k], "root": inv[k]["root"], "dirs": inv[k]["dirs"],
                           "files": t["files"], "entries": t["entries"], "defs": t["defs"],
                           "cpp_lines": t["cpp_lines"], "owners": t["owners"],
                           "sp": t["sp"], "tables": t["tables"], "head_cases": t["head_cases"]}
    o = inv["ours"]["totals"]
    out["scale"]["ours"] = {"label": "S21 重写", "files": o["files"], "entries": o["entries"],
                            "lines": o["cpp_lines"], "owners": o["owners"], "sp": o["sp"],
                            "tables": o["tables"], "heads": o["heads"]}

    # ---------- L3 数据面集合关系 ----------
    osp = set(inv["ours"]["sp"])
    otb = set(inv["ours"]["tables"])
    for k in ("s95", "s12", "s13", "s16"):
        sp = set(inv[k]["sp"])
        tb = set(inv[k]["tables"])
        out["dataface"][k] = {
            "label": SEASON_LABEL[k], "season_sp": len(sp), "season_tables": len(tb),
            "sp_shared": len(osp & sp), "sp_only_season": sorted(sp - osp), "sp_only_ours": sorted(osp - sp),
            "table_shared": len(otb & tb), "table_only_season": sorted(tb - otb),
        }
    out["dataface"]["ours_sp"] = len(osp)
    out["dataface"]["ours_tables"] = len(otb)
    lineage = set(inv["s95"]["sp"]) | set(inv["s12"]["sp"]) | set(inv["s13"]["sp"])
    out["dataface"]["sp_in_no_igcn_lineage"] = sorted(osp - lineage)

    # ---------- L4 函数面 ----------
    our_fn = collections.defaultdict(set)
    our_owner = set()
    for f in inv["ours"]["functions"]:
        our_fn["fn"].add(norm(f.get("func")))
        our_fn["owner"].add(strip_c(norm(f.get("owner"))))
    for k in ("s95", "s12", "s13", "s16"):
        sf = set(norm(x.get("func")) for x in inv[k]["functions"] if x.get("kind") == "def")
        so = set(strip_c(norm(x.get("owner"))) for x in inv[k]["functions"] if x.get("owner"))
        out["fnface"][k] = {"label": SEASON_LABEL[k], "defs": len(sf),
                            "our_fn_named_there": len(our_fn["fn"] & sf),
                            "our_fn_total": len(our_fn["fn"]),
                            "owner_shared": len(our_fn["owner"] & so),
                            "owner_only_ours": len(our_fn["owner"] - so)}

    # ---------- L1 模块映射：我们侧每个目录/前缀 vs 各季命中文件数 ----------
    mm = {}
    for k in ("s95", "s12", "s13", "s16"):
        sd = inv[k]
        conc = collections.defaultdict(set)
        for f in sd["functions"]:
            if f.get("kind") != "def":
                continue
            for t in re.split(r"[^A-Za-z0-9]+", (f.get("owner") or "") + "_" + (f.get("func") or "")):
                w = t.lower()
                if len(w) > 4:
                    conc[w].add(f["path"])
        mm[k] = conc
    group = collections.defaultdict(lambda: collections.Counter())
    for p, meta in inv["ours"]["files"].items():
        g = p.split("/")[2] if p.count("/") >= 2 else "src"
        for w in re.split(r"[^A-Za-z0-9]+", os.path.basename(p)):
            lw = w.lower()
            if len(lw) > 4:
                for k in mm:
                    for f in mm[k].get(lw, ()):
                        group[g][k] += 1
        group[g]["files"] += 1
    out["module_map"] = {g: {"files": c["files"], "s95": c["s95"], "s12": c["s12"],
                             "s13": c["s13"], "s16": c["s16"]} for g, c in group.items()}

    with io.open(os.path.join(IDX, "structure.json"), "w", encoding="utf-8") as f:
        json.dump(out, f, ensure_ascii=False, indent=1)

    print("=== L2 规模 ===")
    for k, v in out["scale"].items():
        print("%-6s %-12s files=%-4d defs/ent=%-6d lines=%-7d owners=%-4d sp=%-4d tables=%-4d" % (
            k, v["label"], v["files"], v.get("defs", v.get("entries")), v.get("cpp_lines", v.get("lines")),
            v["owners"], v["sp"], v["tables"]))
    print("\n=== L3 数据面（我们 SP=%d 表=%d）===" % (len(osp), len(otb)))
    for k in ("s95", "s12", "s13", "s16"):
        d = out["dataface"][k]
        print("%-4s SP共享%-4d 季独有多%-4d 我们独有SP%-4d | 表共享%-4d" % (
            k, d["sp_shared"], len(d["sp_only_season"]), len(d["sp_only_ours"]), d["table_shared"]))
    print("我们 SP 在 IGCN/S13 三系血缘里一个都没出现的：%d 个" % len(out["dataface"]["sp_in_no_igcn_lineage"]))
    print("  ", ", ".join(out["dataface"]["sp_in_no_igcn_lineage"][:24]))
    print("\n=== L4 函数面（我们主函数名 %d 个）===" % len(our_fn["fn"]))
    for k in ("s95", "s12", "s13", "s16"):
        v = out["fnface"][k]
        print("%-4s 主函数名命中 %-5d 类名命中 %-5d 仅我们有的类 %-5d" % (
            k, v["our_fn_named_there"], v["owner_shared"], v["owner_only_ours"]))


if __name__ == "__main__":
    main()
