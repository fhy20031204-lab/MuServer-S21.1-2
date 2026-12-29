# JS-D A2: classify S21 native JS data-plane strings (statement-form vs label-form) + ini keys
import json, re

BASE = r"E:\MU单机\S20S21服务端逆向\_功能面对照\build\js-multiseason-20261103"
idx = json.load(open(BASE + r"\jsd_shard_index.json", encoding="utf-8"))

sqlverbs = ("EXEC", "SELECT", "INSERT", "UPDATE", "DELETE", "EXECUTE")
wz_re = re.compile(r"\b(WZ_[A-Za-z0-9_]+)")
tbl_names = ["BanMacInfo", "MEMB_INFO", "MEMB_STAT", "AccountCharacter", "VI_CURR_INFO",
             "MEMB_DETAIL", "T_InBox", "GuildMember", "hospital", "warehouse"]

stmt_form = {}   # name -> set of statements (strings that are actual SQL statements containing it)
label_form = {}  # name -> set of strings (log labels / other non-SQL mentions)
other_strs = []  # interesting non-SQL strings

for addr, rec in idx.items():
    for s in rec["strings"]:
        body = s[1:]  # strip A/W marker
        low = body
        m = wz_re.search(body)
        if m:
            name = m.group(1)
            is_sql = any(v in body for v in sqlverbs)
            if is_sql:
                stmt_form.setdefault(name, set()).add(body)
            else:
                label_form.setdefault(name, set()).add(body)
            continue
        if any(t in body for t in tbl_names):
            is_sql = any(v in body for v in sqlverbs)
            tgt = stmt_form if is_sql else label_form
            tgt.setdefault(body.split()[0][:0] or body, set()).add(body) if False else None
            key = "TABLE:" + next(t for t in tbl_names if t in body)
            tgt.setdefault(key, set()).add(body)
            continue
        if any(v in body for v in sqlverbs):
            other_strs.append((addr, body))

def show(title, d):
    print("### " + title)
    for k in sorted(d):
        for v in sorted(d[k]):
            print(f"  {k} :: {v[:150]}")
    print()

show("WZ_ STATEMENT FORM (SQL verbs present)", stmt_form)
show("WZ_ LABEL-ONLY FORM (no SQL verb)", label_form)
show("TABLE names", {k: v for k, v in {**stmt_form, **label_form}.items() if k.startswith("TABLE:")})
print("### OTHER SQL-ish strings")
for a, s in sorted(set(other_strs)):
    print(f"  {a} :: {s[:150]}")
