# -*- coding: utf-8 -*-
"""§1.8 复核：旧季独有职责在「我方 DS 源码」与「S21 原版 DS 二进制」两侧的同时命中数。

判据：只有 **两侧同时零命中** 才允许下"原版已废 / 非 DS 缺口"；
任一侧有命中就必须回代码看承载在哪，不能靠矩阵的人类结论直接引用。
用表名/域标识而不是过程名，以降低 §1.3 记的"日志标签"假阳性。
"""
import io, os, re, json

ROOT = r"E:\MU单机\S20S21服务端逆向"
BIN = os.path.join(ROOT, "dump", "unpacked_dataserver.exe")
SRC = os.path.join(ROOT, "S21-DataServer", "src")

DUTIES = {
    "采矿 UPT（AccountCharacter 的 UPT 列）": r"\bUPT\b|Mining|WZ_GETUPT",
    "回购 ReBuy（T_ShopReBuy*，4 支）": r"ReBuy|T_ShopReBuy",
    "跨服角色转移": r"CharacterTransfer|CrossServerTransfer|TransferCharacter",
    "MuBot 数据保存（T_MuBot*）": r"MuBot",
    "格雷莫里箱 GremoryCase": r"GremoryCase",
    "事件芯片 T_MU2003_EVENT": r"MU2003_EVENT",
    "幸运币 T_LuckyCoin": r"LuckyCoin",
    "恶魔广场 T_DevilSquare": r"DevilSquare",
    "血色城堡 T_BloodCastle": r"BloodCastle",
}


def our_source_text():
    buf = []
    for dp, _d, fs in os.walk(SRC):
        if any(x in dp for x in ("obj", "bin", "binx")):
            continue
        for fn in fs:
            if fn.endswith(".cs"):
                try:
                    buf.append(io.open(os.path.join(dp, fn), encoding="utf-8", errors="replace").read())
                except Exception:
                    pass
    return "\n".join(buf)


def main():
    raw = io.open(BIN, "rb").read().decode("latin-1", "replace")
    ours = our_source_text()
    rows = []
    print("%-34s %-12s %-14s %s" % ("旧季曾列职责", "我方DS", "S21原版二进制", "裁定"))
    for name, pat in DUTIES.items():
        o = len(re.findall(pat, ours, re.I))
        b = len(re.findall(pat, raw, re.I))
        if o == 0 and b == 0:
            verdict = "两侧皆无 ⇒ 原版已废 / IGCN 独有，非 DS 缺口"
        elif o == 0 and b:
            verdict = "原版有而我方无 ⇒ **须回代码核承载，不得直接下判**"
        elif o and b == 0:
            verdict = "我方有而原版无 ⇒ 查是否我方自造"
        else:
            verdict = "两侧皆有 ⇒ 承载在位"
        rows.append({"duty": name, "pattern": pat, "ours": o, "binary": b, "verdict": verdict})
        print("%-34s %-12s %-14s %s" % (name, "有 %d" % o if o else "无",
                                        "有 %d" % b if b else "无", verdict))
    out = os.path.join(os.path.dirname(os.path.abspath(__file__)), "index", "igcn_only_duties.json")
    with io.open(out, "w", encoding="utf-8") as f:
        json.dump(rows, f, ensure_ascii=False, indent=1)
    print("wrote", out)


if __name__ == "__main__":
    main()
