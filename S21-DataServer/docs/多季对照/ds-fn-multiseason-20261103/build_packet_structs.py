# -*- coding: utf-8 -*-
"""结构面对照的最后一层：各季**封包结构体清单** vs 我方**帧构造器规模**。

为什么单列：`_函数对照表` 与 B 矩阵按 head 码族记账，`_三季逐函数对比` 按函数记，
但"结构"还包括**协议数据结构的字段构成**。本脚本按域名（不是码值）把四季的
请求/应答结构体与我方的帧尺寸常量和 handler 数对齐，回答两个问题：

  1. 某域在旧季有没有成形的封包结构体（有 = 该季把该域当协议面看待）；
  2. 我方帧规模常量是否覆盖同一批域（缺 = 该域我方可能没有出帧面）。

产物 index/packet_structs.json。
"""
import io, os, re, json, collections

IGCN = r"E:\IGCN S21"
OURS = r"E:\MU单机\S20S21服务端逆向\S21-DataServer\src"

STRUCT_RE = re.compile(r"^(?:typedef\s+)?struct\s+(\w+)", re.M)
FIELDS_RE = re.compile(r"^\s{2,}(?:unsigned\s+)?(BYTE|WORD|DWORD|__int64|int|short|char|long|u?int\d+_t|float|double)"
                       r"\s+([A-Za-z_]\w*)(?:\[(\d+)\])?\s*;", re.M)
# 域名锚：按业务词归组，不用码值
DOMAINS = {
    "公会": r"GUILD|Guild", "攻城": r"CASTLE|SIEGE|Siege|Castle", "冰风谷": r"CRYWOLF|Crywolf",
    "仓库": r"WAREHOUSE|Warehouse", "角色": r"CHARACTER|Character|CHARLIST|CHARDEL|CHARSAVE",
    "物品": r"ITEM|Item|INVENTORY|Inventory", "宠物": r"PET|Pet", "任务": r"QUEST|Quest",
    "商城": r"SHOP|Shop|CASH|Cash", "活动": r"EVENT|Event|DEVIL|BLOOD|CHIPS|LUCKY|ANNIVERSARY",
    "聊天好友": r"CHAT|Chat|FRIEND|Friend|MEMO|Memo", "技能": r"SKILL|Skill|MAGIC|Magic",
    "阵营": r"GENS|Gens", "匹配": r"MATCHING|Matching", "战场": r"BATTLECORE|BattleCore|ARCA|Arca",
}
SEASON_HDRS = {
    "s95": [os.path.join(IGCN, "IGCN-S9.5-完整版", "zSources", "DataServer")],
    "s12": [os.path.join(IGCN, "Sources S12", "DataServer", "DataServer")],
    "s13": [os.path.join(IGCN, "emulador-muemu-s13", "source-files", "DataServer", "DataServer")],
    "s16": [os.path.join(IGCN, "参考-S16-Legend", "Server_Link")],
}


def read(p):
    for enc in ("utf-8-sig", "utf-8", "cp1252", "gbk", "latin-1"):
        try:
            return io.open(p, "r", encoding=enc, errors="strict").read()
        except Exception:
            continue
    return io.open(p, "r", encoding="utf-8", errors="replace").read()


def season_structs(dirs):
    txt = []
    for d in dirs:
        for dp, _s, fs in os.walk(d):
            if any(x in dp for x in ("Release", "Debug", "ipch")):
                continue
            for fn in fs:
                if fn.endswith((".h", ".hpp")):
                    txt.append(read(os.path.join(dp, fn)))
    blob = "\n".join(txt)
    out = collections.defaultdict(list)
    # 逐个 struct 体切出来数字段
    for m in re.finditer(r"struct\s+(\w+)[^{}]*\{([^}]*)\}", blob, re.S):
        name, body = m.group(1), m.group(2)
        # 字段数只作附注：像 CWP_REQ_CRYWOLFSYNC 这类以 PBMSG_HEAD + 少量非标字段开头，
        # FIELDS_RE 可能一个都不命中；若据此丢弃整体会造成"该季无此域"的假零（本轮第一版即如此）。
        nf = len(FIELDS_RE.findall(body))
        for dom, pat in DOMAINS.items():
            if re.search(pat, name):
                out[dom].append((name, nf))
    return out, blob


def main():
    res = {"seasons": {}, "ours": {}}
    for k, dirs in SEASON_HDRS.items():
        dom, blob = season_structs(dirs)
        res["seasons"][k] = {d: {" structs": len(v), "max_fields": max(x[1] for x in v) if v else 0,
                                 "sample": [x[0] for x in sorted(v, key=lambda z: -z[1])[:3]]}
                             for d, v in dom.items()}
        res["seasons"][k]["_struct_total"] = len(STRUCT_RE.findall(blob))

    # 我方：帧尺寸常量 + handler 类数（按域名归组）
    frames = collections.defaultdict(set)
    handlers = collections.defaultdict(int)
    size_re = re.compile(r"(?:FrameSize|Size|Length|PacketSize|RowSize|HeaderSize)\w*\s*=\s*(0x[0-9A-Fa-f]+|\d+)")
    for dp, _s, fs in os.walk(OURS):
        if any(x in dp for x in ("obj", "bin", "binx")):
            continue
        for fn in fs:
            if not fn.endswith(".cs"):
                continue
            t = read(os.path.join(dp, fn))
            for dom, pat in DOMAINS.items():
                # 我方按**正文**归域：Crywolf/冰风谷等职责散落在 CSiege*/CArca* 等命名里，
                # 按文件名匹配会假零（本轮第一版就踩了）。
                if re.search(pat, t, re.I):
                    handlers[dom] += 1
                    frames[dom] |= set(size_re.findall(t))
    res["ours"] = {d: {"cs_files": n, "size_consts": len(frames.get(d, set()))} for d, n in handlers.items()}

    with io.open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "index", "packet_structs.json"),
                 "w", encoding="utf-8") as f:
        json.dump(res, f, ensure_ascii=False, indent=1)

    hdr = "%-10s %6s %6s %6s %6s | %6s %6s" % ("域", "s95", "s12", "s13", "s16", "我方cs", "我方常量")
    print(hdr); print("-" * len(hdr))
    for d in DOMAINS:
        row = []
        for k in ("s95", "s12", "s13", "s16"):
            row.append(res["seasons"][k].get(d, {}).get(" structs", 0))
        o = res["ours"].get(d, {"cs_files": 0, "size_consts": 0})
        print("%-10s %6d %6d %6d %6d | %6d %6d" % (d, row[0], row[1], row[2], row[3],
                                                   o["cs_files"], o["size_consts"]))
    print("\nstruct 总数：", {k: v["_struct_total"] for k, v in res["seasons"].items()})


if __name__ == "__main__":
    main()
