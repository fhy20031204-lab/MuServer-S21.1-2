# -*- coding: utf-8 -*-
"""多赛季 DataServer 结构清点（只读语料，产出 index/inventory.json）。

口径：
  * 结构 = 文件/类/函数分布 + 分发入口形态 + 数据面（存储过程、表）；
  * 码值（head/sub/常量）只作旁证登记，**不作为跨季对应依据**；
  * 跨季对应优先按 同一存储过程/同一表/同一业务动作/同名函数 建立。
"""
import io, os, re, json, collections

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = r"E:\MU单机\S20S21服务端逆向"
IGCN = r"E:\IGCN S21"

SEASONS = {
    "s95": {"root": os.path.join(IGCN, "IGCN-S9.5-完整版", "zSources"),
            "funcs": os.path.join(HERE, "index", "s95_functions.json"),
            "dirs": ["DataServer"],
            "label": "S9.5 (IGCN 血缘)"},
    "s12": {"root": os.path.join(IGCN, "Sources S12"),
            "funcs": os.path.join(IGCN, "Sources S12", "_函数对照表", "build", "functions.json"),
            "dirs": ["DataServer"],
            "label": "S12 (IGCN 血缘)"},
    "s13": {"root": os.path.join(IGCN, "emulador-muemu-s13", "source-files"),
            "funcs": os.path.join(IGCN, "emulador-muemu-s13", "_函数对照表", "build", "functions.json"),
            "dirs": ["DataServer"],
            "label": "S13 (MuEmu 独立血缘)"},
    "s16": {"root": os.path.join(IGCN, "参考-S16-Legend"),
            "funcs": os.path.join(IGCN, "参考-S16-Legend", "_函数对照表", "build", "functions.json"),
            "dirs": ["Server_Link"],
            "label": "S16 (Legend 独立血缘)"},
}

SP_RE = re.compile(r"\bWZ_[A-Za-z0-9_]+", re.I)
SQL_KW_RE = re.compile(r'["\']((?:EXEC(?:UTE)?|CALL|SELECT|INSERT|UPDATE|DELETE)\b[^"\']{0,300})["\']', re.I)
TABLE_RE = re.compile(r"\b(?:FROM|INTO|UPDATE|JOIN)\s+\[?(?:dbo\.)?([A-Za-z_][A-Za-z0-9_]{2,40})\]?", re.I)
CASE_RE = re.compile(r"case\s+0x([0-9A-Fa-f]{2})\s*:")
STOP_TABLE = {"set", "where", "values", "the", "null", "top", "and", "or", "select", "count", "convert",
              "isnull", "getdate", "max", "min", "from", "into", "join", "on", "as", "not", "exists", "dbo"}


def read_text(p):
    for enc in ("utf-8-sig", "utf-8", "cp1252", "gbk", "latin-1"):
        try:
            with io.open(p, "r", encoding=enc, errors="strict") as f:
                return f.read()
        except Exception:
            continue
    return ""


def tables_of(text):
    out = set()
    for m in SQL_KW_RE.finditer(text or ""):
        for t in TABLE_RE.finditer(m.group(1)):
            n = t.group(1).lower()
            if n not in STOP_TABLE and not n.startswith("@") and len(n) > 2:
                out.add(n)
    return out


def side_inventory(key, cfg):
    d = json.load(io.open(cfg["funcs"], encoding="utf-8-sig"))
    fs = d["functions"] if isinstance(d, dict) else d
    keep = [x for x in fs if (x.get("path") or "").split("/")[0] in cfg["dirs"]]
    by_file = collections.defaultdict(list)
    for x in keep:
        by_file[x["path"]].append(x)
    files = {}
    all_sp, all_tbl, all_case = set(), set(), set()
    for p, fns in by_file.items():
        full = os.path.join(cfg["root"], p.replace("/", os.sep))
        txt = read_text(full)
        sp = set(x.upper() for x in SP_RE.findall(txt))
        tb = tables_of(txt)
        cs = set(x.upper() for x in CASE_RE.findall(txt))
        all_sp |= sp
        all_tbl |= tb
        all_case |= cs
        defs = [x for x in fns if x.get("kind") == "def"]
        files[p] = {
            "path": p,
            "exists": os.path.exists(full),
            "total_lines": len(txt.splitlines()),
            "entries": len(fns),
            "defs": len(defs),
            "decls": len(fns) - len(defs),
            "owners": sorted(set(x.get("owner") or "" for x in fns if x.get("owner"))),
            "sp": sorted(sp),
            "tables": sorted(tb),
            "head_cases": sorted(cs),
        }
    owners = collections.Counter(x.get("owner") or "-" for x in keep if x.get("kind") == "def")
    return {
        "season": key,
        "label": cfg["label"],
        "root": cfg["root"],
        "dirs": cfg["dirs"],
        "files": files,
        "functions": [{
            "key": "%s::%s::%s%s" % (x["path"], x.get("owner", ""), x.get("func", ""),
                                     ("@" + str(x.get("line"))) if key == "s13" else ""),
            "path": x["path"], "owner": x.get("owner", ""), "func": x.get("func", ""),
            "kind": x.get("kind"), "line": x.get("line"), "end_line": x.get("end_line"),
            "body_lines": x.get("body_lines"),
            "signature": (x.get("signature") or "")[:200],
        } for x in keep],
        "totals": {
            "files": len(files),
            "entries": len(keep),
            "defs": sum(1 for x in keep if x.get("kind") == "def"),
            "cpp_lines": sum(v["total_lines"] for v in files.values() if v["path"].endswith(".cpp")),
            "owners": len(owners),
            "sp": len(all_sp),
            "tables": len(all_tbl),
            "head_cases": len(all_case),
        },
        "sp": sorted(all_sp),
        "tables": sorted(all_tbl),
        "head_cases": sorted(all_case),
    }


def our_side():
    """S21 重写侧：复用 _函数对照表/build/functions.json，只取 S21-DataServer。"""
    fx = json.load(io.open(os.path.join(ROOT, "_函数对照表", "build", "functions.json"), encoding="utf-8-sig"))
    fs = fx["functions"]
    keep = [x for x in fs if (x.get("File") or "").startswith("S21-DataServer/")]
    by_file = collections.defaultdict(list)
    for x in keep:
        by_file[x["File"]].append(x)
    files = {}
    all_sp, all_tbl = set(), set()
    HEADPROP = re.compile(r"\bHead\s*=>\s*0x([0-9A-Fa-f]{1,2})")
    SUBPROP = re.compile(r"\bSubHead\s*=>\s*0x([0-9A-Fa-f]{1,2})")
    for p, fns in by_file.items():
        txt = read_text(os.path.join(ROOT, p.replace("/", os.sep)))
        sp = set(x.upper() for x in SP_RE.findall(txt))
        tb = tables_of(txt)
        all_sp |= sp
        all_tbl |= tb
        files[p] = {
            "path": p,
            "total_lines": len(txt.splitlines()),
            "entries": len(fns),
            "defs": sum(1 for x in fns if x.get("Kind") == "method") + sum(1 for x in fns if x.get("Kind") == "ctor"),
            "owners": sorted(set(x.get("Owner") or "" for x in fns if x.get("Owner"))),
            "sp": sorted(sp),
            "tables": sorted(tb),
            "heads": sorted(set(HEADPROP.findall(txt))),
            "subs": sorted(set(SUBPROP.findall(txt))),
        }
    return {
        "season": "s21_ours",
        "label": "S21 重写 (.NET 8)",
        "root": ROOT,
        "files": files,
        "functions": [{
            "key": x["Key"], "path": x["File"], "owner": x.get("Owner", ""), "func": x.get("Name", ""),
            "kind": x.get("Kind"), "line": x.get("Line"), "end_line": x.get("EndLine"),
            "body_lines": x.get("BodyLines"),
            "signature": (x.get("Signature") or "")[:200],
        } for x in keep],
        "totals": {
            "files": len(files),
            "entries": len(keep),
            "cpp_lines": sum(v["total_lines"] for v in files.values()),
            "owners": len(set(x.get("Owner") or "-" for x in keep if x.get("Owner"))),
            "sp": len(all_sp),
            "tables": len(all_tbl),
            "heads": len(set(h for v in files.values() for h in v["heads"])),
        },
        "sp": sorted(all_sp),
        "tables": sorted(all_tbl),
        "heads": sorted(set(h for v in files.values() for h in v["heads"])),
    }


def main():
    inv = {"ours": our_side()}
    for k, cfg in SEASONS.items():
        inv[k] = side_inventory(k, cfg)
        print("%-5s files=%-4d defs=%-5d owners=%-4d sp=%-4d tables=%-4d" % (
            k, inv[k]["totals"]["files"], inv[k]["totals"]["defs"], inv[k]["totals"]["owners"],
            inv[k]["totals"]["sp"], inv[k]["totals"]["tables"]))
    print("ours  files=%d entries=%d owners=%d sp=%d tables=%d heads=%d" % (
        inv["ours"]["totals"]["files"], inv["ours"]["totals"]["entries"],
        inv["ours"]["totals"]["owners"], inv["ours"]["totals"]["sp"],
        inv["ours"]["totals"]["tables"], inv["ours"]["totals"]["heads"]))
    out = os.path.join(HERE, "index", "inventory.json")
    with io.open(out, "w", encoding="utf-8") as f:
        json.dump(inv, f, ensure_ascii=False, indent=1)
    print("wrote", out, os.path.getsize(out), "bytes")


if __name__ == "__main__":
    main()
