# -*- coding: utf-8 -*-
"""按 head 码族生成"四赛季职责在位"表。

对应依据**只用数据面与业务动作**：某 head 族在我们侧落到哪些文件 →
那些文件引用哪些 存储过程/表 → 该过程/表在 S9.5/S12/S13/S16 源码里有没有出现。
码族本身只用来**分组**，不用来判定"旧季有没有"。
"""
import io, os, re, json, collections

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = r"E:\MU单机\S20S21服务端逆向"
IDX = os.path.join(HERE, "index")

SP_RE = re.compile(r"\bWZ_[A-Za-z0-9_]{3,}", re.I)
SQL_KW_RE = re.compile(r'["\']((?:EXEC(?:UTE)?|CALL|SELECT|INSERT|UPDATE|DELETE)\b[^"\']{0,320})["\']', re.I)
TABLE_RE = re.compile(r"\b(?:FROM|INTO|UPDATE|JOIN|DELETE)\s+\[?(?:dbo\.)?\[?([A-Za-z_][A-Za-z0-9_]{2,44})\]?", re.I)
MACRO_RE = re.compile(r"\b(QUERY_[A-Z0-9_]+)", re.I)
PREPARE_RE = re.compile(r'PrepareStatement\(\s*(QUERY_[A-Z0-9_]+|[A-Z][A-Z0-9_]{4,})\s*,\s*((?:"[^"]*"\s*\+?\s*)+)')
STR_RE = re.compile(r'"([^"]*)"')
HEAD_PROP = re.compile(r"\bHead\s*=>\s*0x([0-9A-Fa-f]{1,2})")
STOP = {"set", "where", "values", "the", "null", "top", "and", "or", "select", "count", "convert",
        "isnull", "getdate", "max", "min", "from", "into", "join", "on", "as", "not", "exists", "dbo",
        "ignore", "left", "right", "inner", "outer", "group", "order", "limit", "case", "when", "then",
        "information_schema", "sys", "emits", "existence"}

SEASON_DIRS = {
    "s95": os.path.join(r"E:\IGCN S21", "IGCN-S9.5-完整版", "zSources", "DataServer"),
    "s12": os.path.join(r"E:\IGCN S21", "Sources S12", "DataServer", "DataServer"),
    "s13": os.path.join(r"E:\IGCN S21", "emulador-muemu-s13", "source-files", "DataServer", "DataServer"),
    "s16": os.path.join(r"E:\IGCN S21", "参考-S16-Legend", "Server_Link"),
}
S16_SQL = os.path.join(r"E:\IGCN S21", "参考-S16-Legend", "Common", "MuDatabase.cpp")
EXDS_DIRS = {  # 旧季把公会/好友放在别的角色里，单独标注归属而非判"无"
    "s95": os.path.join(r"E:\IGCN S21", "IGCN-S9.5-完整版", "zSources", "DataServer"),
    "s12": os.path.join(r"E:\IGCN S21", "Sources S12", "DataServer", "DataServer"),
    "s13": os.path.join(r"E:\IGCN S21", "emulador-muemu-s13", "source-files", "DataServer", "DataServer"),
}


def read(p):
    for enc in ("utf-8-sig", "utf-8", "cp1252", "gbk", "latin-1"):
        try:
            return io.open(p, "r", encoding=enc, errors="strict").read()
        except Exception:
            continue
    return io.open(p, "r", encoding="utf-8", errors="replace").read()


def walk(root):
    out = {}
    for dirpath, _d, files in os.walk(root):
        if any(x in dirpath for x in ("Release", "Debug", "obj", "bin", "ipch")):
            continue
        for fn in files:
            if fn.endswith((".cpp", ".c", ".h")):
                out[os.path.relpath(os.path.join(dirpath, fn), root).replace("\\", "/")] = \
                    read(os.path.join(dirpath, fn))
    return out


def objs(txt, macro_sql=None):
    sp = set(x.upper() for x in SP_RE.findall(txt))
    tb = set()
    for m in SQL_KW_RE.finditer(txt):
        for t in TABLE_RE.finditer(m.group(1)):
            n = t.group(1).lower()
            if n not in STOP and len(n) > 2 and not n.startswith("wz_"):
                tb.add(n)
    if macro_sql:
        for mk in MACRO_RE.findall(txt):
            q = macro_sql.get(mk.upper())
            if not q:
                continue
            for t in re.finditer(r'\b(?:FROM|INTO|UPDATE|JOIN|DELETE)\s+\[?([A-Za-z_][A-Za-z0-9_]{2,44})\]?', q, re.I):
                n = t.group(1).lower()
                if n not in STOP and len(n) > 2 and not n.startswith("wz_"):
                    tb.add(n)
    return sp | {x for x in tb if x.upper().startswith("WZ_")}, tb


def main():
    macro_sql = {}
    if os.path.exists(S16_SQL):
        for name, body in PREPARE_RE.findall(read(S16_SQL)):
            macro_sql[name.upper()] = " ".join(STR_RE.findall(body))

    season_objs = {}
    for k, d in SEASON_DIRS.items():
        acc_sp, acc_tb = set(), set()
        for p, txt in walk(d).items():
            sp, tb = objs(txt, macro_sql if k == "s16" else None)
            acc_sp |= sp
            acc_tb |= tb
        season_objs[k] = (acc_sp, acc_tb)

    # 我们侧：head → 文件 → 对象
    our_files = {}
    src = os.path.join(ROOT, "S21-DataServer", "src")
    for dirpath, _d, files in os.walk(src):
        if any(x in dirpath for x in ("obj", "bin", "binx")):
            continue
        for fn in files:
            if fn.endswith(".cs"):
                p = os.path.join(dirpath, fn)
                our_files[os.path.relpath(p, ROOT).replace("\\", "/")] = read(p)

    cur_sp, cur_tb = set(), set()
    for txt in our_files.values():
        sp, tb = objs(txt)
        cur_sp |= sp
        cur_tb |= tb

    head_files = collections.defaultdict(set)
    for p, txt in our_files.items():
        for h in HEAD_PROP.findall(txt):
            head_files["0x" + h.upper()].add(p)

    rows = []
    for head in sorted(head_files):
        fsp, ftb = set(), set()
        for p in head_files[head]:
            sp, tb = objs(our_files[p])
            fsp |= sp
            ftb |= tb
        r = {"head": head, "our_files": len(head_files[head]),
             "sp": len(fsp), "tables": len(ftb), "objs": sorted(fsp)[:3] + sorted(ftb)[:5]}
        for k in ("s95", "s12", "s13", "s16"):
            sp_k, tb_k = season_objs[k]
            hit = len((fsp - sp) & sp_k) + len(ftb & tb_k)
            r[k] = "有" if hit else ("无" if (fsp | ftb) else "纯内存/无SQL")
        r["binary"] = len((fsp - cur_sp) & cur_sp)
        rows.append(r)

    with io.open(os.path.join(IDX, "head_family_multiseason.json"), "w", encoding="utf-8") as f:
        json.dump({"heads": len(rows),
                   "season_object_index": {k: {"sp": len(v[0]), "tables": len(v[1])}
                                           for k, v in season_objs.items()},
                   "ours": {"sp": len(cur_sp), "tables": len(cur_tb),
                            "binary_sp": len(cur_sp), "binary_tables": len(cur_tb)},
                   "rows": rows}, f, ensure_ascii=False, indent=1)

    print("head 族 %d 个" % len(rows))
    cnt = collections.Counter()
    for r in rows:
        for k in ("s95", "s12", "s13", "s16"):
            cnt[(k, r[k])] += 1
    for k in ("s95", "s12", "s13", "s16"):
        print("  %-4s 有=%-3d 无=%-3d 纯内存/无SQL=%-3d" % (k, cnt[(k, "有")], cnt[(k, "无")], cnt[(k, "纯内存/无SQL")]))
    print("季度对象索引：", {k: {"sp": len(v[0]), "tb": len(v[1])} for k, v in season_objs.items()})


if __name__ == "__main__":
    main()
