# -*- coding: utf-8 -*-
"""数据面逐条取证：我们侧每个 存储过程 / 表，在 S9.5·S12·S13 源码与 S21 原版二进制伪码里有没有出现。

用途：区分
  (a) 旧季有、我们也有 —— 同血缘承载；
  (b) 旧季没有、原版二进制有 —— S21 代际新增，重写属忠实还原；
  (c) 旧季没有、原版也没有 —— 需要单独裁定是不是我们自己加的。
不看码值，只看数据面标识符。
"""
import io, os, re, json, collections

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = r"E:\MU单机\S20S21服务端逆向"
IGCN = r"E:\IGCN S21"
IDX = os.path.join(HERE, "index")

SP_RE = re.compile(r"\bWZ_[A-Za-z0-9_]{3,}", re.I)
SQL_KW_RE = re.compile(r'["\']((?:EXEC(?:UTE)?|CALL|SELECT|INSERT|UPDATE|DELETE)\b[^"\']{0,320})["\']', re.I)
TABLE_RE = re.compile(r"\b(?:FROM|INTO|UPDATE|JOIN)\s+\[?(?:dbo\.)?([A-Za-z_][A-Za-z0-9_]{2,40})\]?", re.I)
PREPARE_RE = re.compile(r'PrepareStatement\(\s*(QUERY_[A-Z0-9_]+|[A-Z][A-Z0-9_]{4,})\s*,\s*((?:"[^"]*"\s*\+?\s*)+)')
STR_RE = re.compile(r'"([^"]*)"')
STOP = {"set", "where", "values", "the", "null", "top", "and", "or", "select", "count", "convert",
        "isnull", "getdate", "max", "min", "from", "into", "join", "on", "as", "not", "exists", "dbo",
        "ignore", "left", "right", "inner", "outer", "group", "order", "limit", "case", "when", "then"}

SIDE_ROOTS = {
    "s95": os.path.join(IGCN, "IGCN-S9.5-完整版", "zSources", "DataServer"),
    "s12": os.path.join(IGCN, "Sources S12", "DataServer", "DataServer"),
    "s13": os.path.join(IGCN, "emulador-muemu-s13", "source-files", "DataServer", "DataServer"),
}
S16_ROOT = os.path.join(IGCN, "参考-S16-Legend", "Server_Link")
S16_SQL = os.path.join(IGCN, "参考-S16-Legend", "Common", "MuDatabase.cpp")
NATIVE = os.path.join(ROOT, "reverse-artifacts", "analysis_outputs", "ds_all_functions.c")
OUR_ROOT = os.path.join(ROOT, "S21-DataServer", "src")


def read(p):
    for enc in ("utf-8-sig", "utf-8", "cp1252", "gbk", "latin-1"):
        try:
            return io.open(p, "r", encoding=enc, errors="strict").read()
        except Exception:
            continue
    return io.open(p, "r", encoding="utf-8", errors="replace").read()


def walk(root, exts=(".cpp", ".c", ".h")):
    out = {}
    for dirpath, _d, files in os.walk(root):
        if any(x in dirpath for x in ("Release", "Debug", "obj", "bin", "ipch")):
            continue
        for fn in files:
            if fn.endswith(exts):
                p = os.path.join(dirpath, fn)
                out[os.path.relpath(p, root).replace("\\", "/")] = read(p)
    return out


def faces(txt):
    sp = set(x.upper() for x in SP_RE.findall(txt))
    tb = set()
    for m in SQL_KW_RE.finditer(txt):
        for t in TABLE_RE.finditer(m.group(1)):
            n = t.group(1).lower()
            if n not in STOP and len(n) > 2:
                tb.add(n)
    return sp, tb


def main():
    side = {k: collections.Counter() for k in SIDE_ROOTS}
    side_lines = {}
    for k, root in SIDE_ROOTS.items():
        files = walk(root)
        n = 0
        for p, txt in files.items():
            sp, tb = faces(txt)
            for x in sp:
                side[k]["sp:" + x] += 1
            for x in tb:
                side[k]["tb:" + x] += 1
            if p.endswith(".cpp"):
                n += len(txt.splitlines())
        side_lines[k] = (len(files), n)

    # S16：Server_Link 引用的 QUERY_* 宏 → MuDatabase.cpp 里的真实语句 → 表
    s16_sp, s16_tb = set(), set()
    if os.path.exists(S16_SQL):
        sql_map = {}
        for name, body in PREPARE_RE.findall(read(S16_SQL)):
            sql_map[name.upper()] = " ".join(STR_RE.findall(body))
        sl = walk(S16_ROOT)
        used = set()
        for p, txt in sl.items():
            for m in re.findall(r"\b(QUERY_[A-Z0-9_]+)", txt):
                used.add(m.upper())
        for u in used:
            q = sql_map.get(u)
            if not q:
                continue
            _s, tb = faces('"%s"' % q)
            s16_tb |= tb
        side_lines["s16"] = (len(sl), sum(len(t.splitlines()) for p, t in sl.items() if p.endswith(".cpp")), len(used))
    side.setdefault("s16", collections.Counter())
    for x in s16_tb:
        side["s16"]["tb:" + x] += 1

    native_txt = read(NATIVE)
    native_sp = set(x.upper() for x in SP_RE.findall(native_txt))
    _ns, native_tb = faces(native_txt)

    # 我们侧（现树全量重扫）
    our_files = walk(OUR_ROOT, exts=(".cs",))
    our_sp, our_tb = set(), set()
    sp_hit_files = collections.defaultdict(set)
    tb_hit_files = collections.defaultdict(set)
    for p, txt in our_files.items():
        sp, tb = faces(txt)
        our_sp |= sp
        our_tb |= tb
        for x in sp:
            sp_hit_files[x].add(p)
        for x in tb:
            tb_hit_files[x].add(p)

    rows = []
    for x in sorted(our_sp):
        in_native = x in native_sp or x.lower() in native_txt.lower()
        rows.append({"kind": "sp", "name": x,
                     "s95": ("sp:" + x) in side["s95"], "s12": ("sp:" + x) in side["s12"],
                     "s13": ("sp:" + x) in side["s13"],
                     "s16_table_hint": False,
                     "native": bool(in_native),
                     "our_files": sorted(sp_hit_files[x])[:6]})
    trows = []
    for x in sorted(our_tb):
        trows.append({"kind": "table", "name": x,
                      "s95": ("tb:" + x) in side["s95"], "s12": ("tb:" + x) in side["s12"],
                      "s13": ("tb:" + x) in side["s13"], "s16": ("tb:" + x) in side["s16"],
                      "native": x in native_tb or x.lower() in native_txt.lower(),
                      "our_files": sorted(tb_hit_files[x])[:6]})

    def cls(r):
        if r.get("s95") or r.get("s12") or r.get("s13") or r.get("s16"):
            return "旧季同承载"
        return "原版新增" if r["native"] else "四源皆无"

    stat = collections.Counter(cls(r) for r in rows)
    statt = collections.Counter(cls(r) for r in trows)

    out = {"scale": {"ours": {"files": len(our_files), "lines": sum(len(t.splitlines()) for t in our_files.values())},
                     "s95": {"files": side_lines["s95"][0], "cpp_lines": side_lines["s95"][1]},
                     "s12": {"files": side_lines["s12"][0], "cpp_lines": side_lines["s12"][1]},
                     "s13": {"files": side_lines["s13"][0], "cpp_lines": side_lines["s13"][1]},
                     "s16": {"files": side_lines["s16"][0], "cpp_lines": side_lines["s16"][1],
                             "query_macros_used": side_lines["s16"][2]}},
           "our_sp_total": len(our_sp), "our_table_total": len(our_tb),
           "sp_class_counts": dict(stat), "table_class_counts": dict(statt),
           "sp_rows": rows, "table_rows": trows,
           "s16_tables_resolved": sorted(s16_tb),
           "native_sp_total": len(native_sp)}
    with io.open(os.path.join(IDX, "dataface_evidence.json"), "w", encoding="utf-8") as f:
        json.dump(out, f, ensure_ascii=False, indent=1)

    print("scale:", json.dumps(out["scale"], ensure_ascii=False))
    print("our sp=%d table=%d  native sp=%d" % (len(our_sp), len(our_tb), len(native_sp)))
    print("SP 分类:", dict(stat))
    print("表 分类:", dict(statt))
    print("\n--- 四源皆无的 SP（需单独裁定）---")
    print(", ".join(r["name"] for r in rows if cls(r) == "四源皆无")[:800])
    print("\n--- 原版新增的 SP 前 30 ---")
    print(", ".join(r["name"] for r in rows if cls(r) == "原版新增")[:600])
    print("\nS16 解析出的表(%d): %s" % (len(s16_tb), ", ".join(sorted(s16_tb))[:400]))
    print("\n旧季有但我们没有的 SP:")
    for k in ("s95", "s12", "s13"):
        miss = sorted(x[3:] for x in side[k] if x.startswith("sp:") and x[3:] not in our_sp)
        print("  %s(%d): %s" % (k, len(miss), ", ".join(miss)[:400]))


if __name__ == "__main__":
    main()
