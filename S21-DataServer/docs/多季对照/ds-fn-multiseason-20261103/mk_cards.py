# -*- coding: utf-8 -*-
"""S21 DataServer × 多赛季 逐函数对照任务卡生成器。

覆盖对象：现树中 **零判定** 的生产函数（index/missing_split.json 的 prod_keys）。
对手侧：S9.5 / S12 / S13 / S16 四套真实源码 + 本仓 S21 原版二进制伪码。

配对打分只用**跨季可对应的语义锚**：同一存储过程、同一表、同一数据访问宏、
同类名/同函数名、同文件词干。head/sub 码只作为**定位提示**写进卡片，
明确标注非判据（内码与寄存器值不得作为对应依据）。
"""
import io, os, re, json, difflib, collections

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = r"E:\MU单机\S20S21服务端逆向"
IGCN = r"E:\IGCN S21"

SP_RE = re.compile(r"\bWZ_[A-Za-z0-9_]+", re.I)
SQL_KW_RE = re.compile(r'["\']((?:EXEC(?:UTE)?|CALL|SELECT|INSERT|UPDATE|DELETE)\b[^"\']{0,300})["\']', re.I)
TABLE_RE = re.compile(r"\b(?:FROM|INTO|UPDATE|JOIN)\s+\[?(?:dbo\.)?([A-Za-z_][A-Za-z0-9_]{2,40})\]?", re.I)
MACRO_RE = re.compile(r"\bQUERY_[A-Z0-9_]+")
CASE_RE = re.compile(r"case\s+0x([0-9A-Fa-f]{2})\s*:")
HEAD_PROP = re.compile(r"\bHead\s*=>\s*0x([0-9A-Fa-f]{1,2})")
SUB_PROP = re.compile(r"\bSubHead\s*=>\s*0x([0-9A-Fa-f]{1,2})")
STOP_TABLE = {"set", "where", "values", "the", "null", "top", "and", "or", "select", "count", "convert",
              "isnull", "getdate", "max", "min", "from", "into", "join", "on", "as", "not", "exists", "dbo"}

SEASONS = {
    "s95": (os.path.join(IGCN, "IGCN-S9.5-完整版", "zSources"),
            os.path.join(HERE, "index", "s95_functions.json"), ("DataServer",)),
    "s12": (os.path.join(IGCN, "Sources S12"),
            os.path.join(IGCN, "Sources S12", "_函数对照表", "build", "functions.json"), ("DataServer",)),
    "s13": (os.path.join(IGCN, "emulador-muemu-s13", "source-files"),
            os.path.join(IGCN, "emulador-muemu-s13", "_函数对照表", "build", "functions.json"), ("DataServer",)),
    "s16": (os.path.join(IGCN, "参考-S16-Legend"),
            os.path.join(IGCN, "参考-S16-Legend", "_函数对照表", "build", "functions.json"), ("Server_Link",)),
}


def read_text(p):
    for enc in ("utf-8-sig", "utf-8", "cp1252", "gbk", "latin-1"):
        try:
            with io.open(p, "r", encoding=enc, errors="strict") as f:
                return f.read()
        except Exception:
            continue
    with io.open(p, "r", encoding="utf-8", errors="replace") as f:
        return f.read()


def norm(s):
    return re.sub(r"[^a-z0-9]", "", (s or "").lower())


def stem(p):
    return norm(os.path.splitext(os.path.basename(p or ""))[0])


def owner_key(s):
    n = norm(s)
    for pre in ("csp", "ctbl", "cmu", "ct", "c"):
        if n.startswith(pre) and len(n) > len(pre) + 2:
            return n[len(pre):]
    return n


def dataface(txt):
    sp = set(x.upper() for x in SP_RE.findall(txt))
    tb = set()
    for m in SQL_KW_RE.finditer(txt):
        for t in TABLE_RE.finditer(m.group(1)):
            n = t.group(1).lower()
            if n not in STOP_TABLE and len(n) > 2:
                tb.add(n)
    mac = set(x.upper() for x in MACRO_RE.findall(txt))
    return sp, tb, mac


PREPARE_RE = re.compile(r'PrepareStatement\(\s*(QUERY_[A-Z0-9_]+|[A-Z][A-Z0-9_]{4,})\s*,\s*((?:"[^"]*"\s*\+?\s*)+)')
STR_RE = re.compile(r'"([^"]*)"')
S16_SQL_PATH = os.path.join(IGCN, "参考-S16-Legend", "Common", "MuDatabase.cpp")


def s16_macro_sql():
    """S16 的 SQL 全部集中在 PrepareStatement(宏, "语句")：解析成 宏 → 语句 表。"""
    out = {}
    if not os.path.exists(S16_SQL_PATH):
        return out
    txt = read_text(S16_SQL_PATH)
    for m in PREPARE_RE.finditer(txt):
        name = m.group(1).upper()
        sql = " ".join(STR_RE.findall(m.group(2)))
        out[name] = sql
    return out


MACRO_SQL = s16_macro_sql()

# 跨方言「业务动作」锚：把过程名/表名/查询宏名拆成概念词，只留业务词。
CONCEPT_STOP = {"select", "insert", "update", "delete", "get", "set", "req", "recv", "save", "all",
                "data", "info", "list", "new", "by", "for", "and", "or", "the", "wz", "query",
                "mudatabase", "execute", "exec", "call", "from", "into", "where", "count", "value",
                "values", "null", "top", "dbo", "mu", "online", "server", "user", "char"}


def concepts(sp, tb, mac):
    out = set()
    src = list(sp) + list(tb) + list(mac)
    for s in src:
        for tok in re.split(r"[^A-Za-z0-9]+", s):
            t = tok.lower()
            if len(t) > 3 and t not in CONCEPT_STOP:
                out.add(t)
    return out



def load_side(key, root, path, dirs):
    d = json.load(io.open(path, encoding="utf-8-sig"))
    fs = d["functions"] if isinstance(d, dict) else d
    keep = [x for x in fs if (x.get("path") or "").split("/")[0] in dirs]
    by_path = collections.defaultdict(list)
    for x in keep:
        by_path[x["path"]].append(x)
    meta = {}
    for p in by_path:
        txt = read_text(os.path.join(root, p.replace("/", os.sep)))
        sp, tb, mac = dataface(txt)
        if key == "s16" and MACRO_SQL:
            for mk in list(mac):
                sql = MACRO_SQL.get(mk)
                if sql:
                    for t in TABLE_RE.finditer(sql):
                        n = t.group(1).lower()
                        if n not in STOP_TABLE and len(n) > 2:
                            tb.add(n)
        meta[p] = {"sp": sp, "tb": tb, "mac": mac, "cp": concepts(sp, tb, mac),
                   "cases": set(x.upper() for x in CASE_RE.findall(txt)),
                   "lines": txt.splitlines()}
    return {"root": root, "funcs": keep, "by_path": by_path, "meta": meta}


def fn_key(x, key):
    return "%s::%s::%s%s" % (x["path"], x.get("owner", ""), x.get("func", ""),
                             ("@" + str(x.get("line"))) if key == "s13" else "")


def our_head_map():
    """我们侧 head/sub 归属：只用于给 agent 定位原版二进制，不参与判分。"""
    hm = {}
    for rel in io.open(os.path.join(HERE, "index", "ds_tracked.txt"), encoding="utf-8").read().splitlines():
        rel = rel.strip()
        if not rel:
            continue
        txt = read_text(os.path.join(ROOT, rel.replace("/", os.sep)))
        hm[rel] = {"heads": sorted(set(h.upper() for h in HEAD_PROP.findall(txt))),
                   "subs": sorted(set(h.upper() for h in SUB_PROP.findall(txt))),
                   "txt": txt}
    return hm


def main():
    split = json.load(io.open(os.path.join(HERE, "index", "missing_split.json"), encoding="utf-8"))
    prod_keys = set(split["prod_keys"])
    nf = json.load(io.open(os.path.join(HERE, "index", "our_functions.json"), encoding="utf-8-sig"))["functions"]
    ann_path = os.path.join(ROOT, "_函数对照表", "build", "annotations.json")
    ann = {}
    if os.path.exists(ann_path):
        try:
            ad = json.load(io.open(ann_path, encoding="utf-8-sig"))
            ann = ad.get("annotations", ad) if isinstance(ad, dict) else {}
        except Exception:
            ann = {}
    sides = {k: load_side(k, *SEASONS[k]) for k in SEASONS}
    heads = our_head_map()

    # S21 原版二进制：head 族 → helper 函数 + 登记 SQL（旧季无对手时的第三对照物）
    native = collections.defaultdict(list)
    hm_path = os.path.join(ROOT, "reverse-artifacts", "analysis_outputs", "ds_headmap_full.json")
    if os.path.exists(hm_path):
        for it in json.load(io.open(hm_path, encoding="utf-8-sig")):
            h = (it.get("head") or "").replace("0x", "").upper()
            native[h].append({"head": it.get("head"), "sub": it.get("sub"),
                              "calls": it.get("calls", [])[:6],
                              "sql": [s.get("sql", "")[:220] for s in it.get("sql", [])][:6]})

    by_file = collections.defaultdict(list)
    for f in nf:
        if f["Key"] in prod_keys:
            by_file[f["File"]].append(f)

    # 按业务体量排序后组卡：每张卡 22~30 个函数，且尽量同域（同目录+同前缀）
    ordered = sorted(by_file.items(), key=lambda z: (-len(z[1]), z[0]))
    cards, cur, cur_n = [], [], 0
    for path, fns in ordered:
        if cur and (cur_n + len(fns) > 24 or len(cur) >= 4):
            cards.append(cur); cur, cur_n = [], 0
        cur.append((path, fns)); cur_n += len(fns)
    if cur:
        cards.append(cur)

    out = []
    for i, grp in enumerate(cards, 1):
        cid = "DSM%02d" % i
        entry = {"batch": cid, "our_files": [], "rule": "判据=功能与结构；内码/寄存器值不作对应依据（head 仅为定位提示）"}
        for path, fns in grp:
            txt = heads.get(path, {}).get("txt", "")
            osp, otb, omac = dataface(txt)
            ocp = concepts(osp, otb, omac)
            oown = set(owner_key(x.get("Owner")) for x in fns if x.get("Owner"))
            ofn = set(norm(x.get("Name")) for x in fns)
            cand = {}
            for k in SEASONS:
                sd = sides[k]
                scored = []
                for p, ofns in sd["by_path"].items():
                    if not p.endswith((".cpp", ".c")):
                        continue   # 头文件只有声明，作对手只会稀释证据
                    m = sd["meta"][p]
                    cp_i = ocp & m["cp"]
                    s = (20.0 * len(osp & m["sp"]) + 12.0 * len(otb & m["tb"])
                         + 8.0 * len(set(owner_key(x.get("owner")) for x in ofns if x.get("owner")) & oown)
                         + 2.0 * len(set(norm(x.get("func")) for x in ofns) & ofn)
                         + 6.0 * (difflib.SequenceMatcher(None, stem(path), stem(p)).ratio() if stem(p) else 0)
                         + 4.0 * len(omac & m["mac"])
                         + 1.8 * min(len(cp_i), 8))
                    # 跨方言（尤其 S16 用 MySQL 表名）时同表会零命中，
                    # 只要共享业务词就保留，避免假阴性。
                    if s < 6 and len(cp_i) < 1:
                        continue
                    why = []
                    if osp & m["sp"]:
                        why.append("同过程 " + ",".join(sorted(osp & m["sp"])[:4]))
                    if otb & m["tb"]:
                        why.append("同表 " + ",".join(sorted(otb & m["tb"])[:4]))
                    ow = set(owner_key(x.get("owner")) for x in ofns if x.get("owner")) & oown
                    if ow:
                        why.append("同类 " + ",".join(sorted(ow)[:3]))
                    fn = set(norm(x.get("func")) for x in ofns) & ofn
                    if fn:
                        why.append("同名函数 " + ",".join(sorted(fn)[:3]))
                    if cp_i and not (osp & m["sp"] or otb & m["tb"]):
                        why.append("同业务词 " + ",".join(sorted(cp_i)[:5]))
                    scored.append((s, p, "; ".join(why), len(cp_i)))
                scored.sort(key=lambda z: (-z[0], -z[3]))
                top = scored[:6 if k == "s16" else 3]
                fl = []
                for s, p, why, _n in top:
                    rel = [x for x in sd["by_path"][p]]
                    picks = sorted(rel, key=lambda x: -(2.0 * (norm(x.get("func")) in ofn) + (x.get("body_lines") or 0)))
                    fl.append({"path": p, "abs": os.path.join(sd["root"], p.replace("/", os.sep)),
                               "score": round(s, 1), "why": why,
                               "head_cases_hint": sorted(sd["meta"][p]["cases"])[:16],
                               "sp": sorted(sd["meta"][p]["sp"])[:30],
                               "functions": [{"key": fn_key(x, k), "line": x.get("line"),
                                              "end_line": x.get("end_line"), "owner": x.get("owner", ""),
                                              "func": x.get("func", ""),
                                              "sig": (x.get("signature") or "")[:120],
                                              "body_lines": x.get("body_lines")}
                                             for x in picks[:6]]})
                cand[k] = fl
            entry["our_files"].append({
                "path": path,
                "abs": os.path.join(ROOT, path.replace("/", os.sep)),
                "lines": len(txt.splitlines()),
                "heads_locate_only": heads.get(path, {}).get("heads", []),
                "sp": sorted(osp), "tables": sorted(otb)[:40],
                "candidates": cand,
                "native_refs": [x for h in heads.get(path, {}).get("heads", []) for x in native.get(h, [])][:14],
                "functions": [{
                    "key": x["Key"], "line": x.get("Line"), "end_line": x.get("EndLine"),
                    "owner": x.get("Owner", ""), "func": x.get("Name", ""), "kind": x.get("Kind"),
                    "sig": (x.get("Signature") or "")[:200], "body_lines": x.get("BodyLines"),
                    "note": (ann.get(x["Key"]) or {}).get("note", "") if isinstance(ann.get(x["Key"]), dict) else "",
                } for x in fns],
            })
        n = sum(len(of["functions"]) for of in entry["our_files"])
        entry["function_count"] = n
        with io.open(os.path.join(HERE, "cards", cid + ".json"), "w", encoding="utf-8") as f:
            json.dump(entry, f, ensure_ascii=False, indent=1)
        out.append({"batch": cid, "functions": n,
                    "files": [of["path"] for of in entry["our_files"]]})
    with io.open(os.path.join(HERE, "cards", "_manifest.json"), "w", encoding="utf-8") as f:
        json.dump(out, f, ensure_ascii=False, indent=1)
    print("cards:", len(out), " functions:", sum(x["functions"] for x in out))
    for x in out:
        print("  %s n=%-3d %s" % (x["batch"], x["functions"], ", ".join(os.path.basename(y) for y in x["files"])[:110]))


if __name__ == "__main__":
    main()
