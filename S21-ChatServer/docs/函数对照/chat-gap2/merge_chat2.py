"""合并 ChatServer 第二轮对照产物（只读 JSON，不改源码）。

用法：python _功能面对照/chat/chat-gap2/merge_chat2.py
输出：_功能面对照/chat/chat-gap2/merged-chat2.tsv  + 控制台计数
"""

import json
import pathlib
import sys

BASE = pathlib.Path(__file__).resolve().parent
EXPECTED = ["F", "G", "H", "I", "J", "K", "K2", "K3", "L", "M", "N"]
STATUSES = ["一致", "有差", "缺失", "加严", "未复刻", "证据不足"]

# 主 agent 终裁（05-主agent裁决.md）：把子 agent 与反证组的结论收敛成一份口径。
# value = (status, severity)；severity 空串表示沿用；status="REJECT" 表示撤销该条不计入。
OVERRIDES = {
    "CHAT2-J-06": ("一致", ""),      # 断线广播 0x01：0x140016EC0 先抹槽再查名，广播支不可达
    "CHAT2-J-07": ("一致", ""),      # 未鉴权 30s 回收：0x1400171C0 要求 state==2，原版同样不回收
    "CHAT2-F-17": ("一致", ""),      # 容量 10000 vs 9999：准入门是 n9999>=9999，两侧同设计值
    "CHAT2-H-04": ("有差", "中"),    # C4 认证腿：降级（主侧不断线、触发需非约定客户端）
    "CHAT2-H-05": ("加严", "低"),    # C4 聊天腿：原版自身把 headcode 覆写且发 0 字节 ⇒ 不复刻
    "CHAT2-H-19": ("加严", "低"),    # C3 重建 >255 腰斩：原版 1 字节 size 字段缺陷
    "CHAT2-H-11": ("有差", "低"),    # 接收缓冲上限：降为低（H-10 的派生后果）
    "CHAT2-F-12": ("有差", "低"),    # 运维 clear 全表：可被登录时 0x50 自愈
    "CHAT2-F-04": ("加严", "低"),    # 票据 30s：原版只在 10s 清扫 enforce，实际 (30,40]
    "CHAT2-K3-10": ("有差", "低"),   # ID 回绕：影响面仅 0x02 self-index（L-01），与 G-09 同题
}


def load():
    rows, missing, meta = [], [], []
    for tag in EXPECTED:
        p = BASE / f"CHAT2-{tag}.json"
        if not p.exists():
            missing.append(tag)
            continue
        d = json.loads(p.read_text(encoding="utf-8"))
        dom = d.get("domain", tag)
        for f in d.get("findings", []):
            row = {
                "domain": dom,
                "id": f.get("id", ""),
                "feature": f.get("feature", ""),
                "status": f.get("status", ""),
                "severity": f.get("severity", ""),
                "orig": (f.get("original", {}) or {}).get("evidence", ""),
                "ours": (f.get("ours", {}) or {}).get("evidence", ""),
                "impact": f.get("impact", ""),
                "todo": f.get("todo", ""),
                "confidence": f.get("confidence", ""),
            }
            if dom == "M":                     # 反证组是元判定，不进缺口计数
                meta.append(row)
                continue
            ov = OVERRIDES.get(row["id"])
            if ov:
                row["status"], sev = ov
                if sev:
                    row["severity"] = sev
                row["feature"] = "[终裁] " + row["feature"]
            rows.append(row)
    return rows, missing, meta


def main():
    rows, missing, meta = load()
    if missing:
        print("尚缺域:", " ".join(missing), file=sys.stderr)
    bad = [r for r in rows if r["status"] not in STATUSES]
    for r in bad:
        print(f"非法状态 {r['id']}: {r['status']!r}", file=sys.stderr)

    counts = {s: sum(1 for r in rows if r["status"] == s) for s in STATUSES}
    sev = {s: sum(1 for r in rows if r["status"] in ("有差", "缺失") and r["severity"] == s)
           for s in ("高", "中", "低", "")}

    out = BASE / "merged-chat2.tsv"
    cols = ["domain", "id", "status", "severity", "feature", "orig", "ours", "impact", "todo", "confidence"]
    order = {s: i for i, s in enumerate(["有差", "缺失", "证据不足", "加严", "未复刻", "一致"])}
    sev_order = {"高": 0, "中": 1, "低": 2, "": 3}
    rows.sort(key=lambda r: (order.get(r["status"], 9), sev_order.get(r["severity"], 9), r["id"]))
    with out.open("w", encoding="utf-8", newline="") as fh:
        fh.write("\t".join(cols) + "\n")
        for r in rows:
            fh.write("\t".join(str(r[c]).replace("\t", " ").replace("\n", " ") for c in cols) + "\n")

    print(f"findings={len(rows)} " + " ".join(f"{k}={v}" for k, v in counts.items()))
    print("严重度(有差+缺失): " + " ".join(f"{k or '未填'}={v}" for k, v in sev.items()))
    print(f"merged -> {out.relative_to(BASE.parent.parent.parent)}")

    for r in rows:
        if r["status"] in ("有差", "缺失") and r["severity"] in ("高", "中"):
            print(f"[{r['severity']}] {r['id']} {r['status']} :: {r['feature']}")


if __name__ == "__main__":
    main()
