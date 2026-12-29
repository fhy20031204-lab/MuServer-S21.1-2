# -*- coding: utf-8 -*-
"""跨侧差异登记单（2026-11-05）：校验 / 汇报 / 导出给主项目。

三件事，各一条命令：
    validate  结构校验（id 唯一、必填字段、证据文件存在、severity/status 枚举）
    list      打表（按严重度排序）
    emit      导出成 golden-vectors 兼容形状（`{vectors:[{id, source, tier, ...}]}`）

⚠ **导出时 tier 固定写 `live-bot`，绝不写 `live-original`**：
   `S21-GameServer/tools/gs_gap_reconcile.py` 的 L6 判据是「向量 id/source 里出现 `0x<code>` 且
   tier=live-original」；机器人产的向量若写成 live-original，会让 L6 假涨（README §与 L6 对拍的关系）。
   本工具的存在就是为了让这一步**不可能被误操作**。

用法（仓库根执行）:
    python "Test Bot/parity_gaps.py" validate
    python "Test Bot/parity_gaps.py" list
    python "Test Bot/parity_gaps.py" emit --out "Test Bot/evidence/bot_vectors_20261105.json"
"""
import argparse
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
DEFAULT_GAPS = os.path.join(HERE, "gaps", "bot_parity_gaps_20261105.json")

REQUIRED = ("id", "severity", "side", "heads", "title", "original", "rewrite", "symptom", "evidence", "status")
SEVERITY = ("high", "medium", "low")
STATUS = ("open", "needs-confirm", "closed")
SIDE = ("original", "rewrite", "both")


def load(path=None):
    p = path or DEFAULT_GAPS
    with open(p, encoding="utf-8") as fh:
        doc = json.load(fh)
    return doc


def validate(doc, gaps_dir=None):
    """返回 (errors, warnings)。证据路径按 **Test Bot 根**（gaps/ 的上一级）解析。"""
    errors, warnings = [], []
    gaps_path = os.path.abspath(gaps_dir or DEFAULT_GAPS)
    root = os.path.dirname(os.path.dirname(gaps_path))      # Test Bot/（gaps 的上一级）
    gaps = doc.get("gaps") or []
    if not gaps:
        errors.append("gaps 为空")
    ids = set()
    for i, g in enumerate(gaps):
        tag = g.get("id") or f"#{i}"
        for k in REQUIRED:
            if k not in g:
                errors.append(f"{tag}: 缺字段 {k}")
        if g.get("id") in ids:
            errors.append(f"{tag}: id 重复")
        ids.add(g.get("id"))
        if g.get("severity") not in SEVERITY:
            errors.append(f"{tag}: severity={g.get('severity')!r} 不在 {SEVERITY}")
        if g.get("status") not in STATUS:
            errors.append(f"{tag}: status={g.get('status')!r} 不在 {STATUS}")
        if g.get("side") not in SIDE:
            errors.append(f"{tag}: side={g.get('side')!r} 不在 {SIDE}")
        for h in g.get("heads") or []:
            if not re.fullmatch(r"0x[0-9A-F]{2}", str(h)):
                errors.append(f"{tag}: head {h!r} 不是 0xNN（大写十六进制）")
        for ev in g.get("evidence") or []:
            if not os.path.exists(os.path.join(root, ev)):
                warnings.append(f"{tag}: 证据文件不存在 {ev}")
        if not (g.get("verify") or "").strip():
            warnings.append(f"{tag}: 没有 verify 命令（别人无法复现）")
    return errors, warnings


def emit(doc, out_path):
    """导出 golden-vectors 兼容形状。tier 恒 live-bot ⇒ 不会被 reconcile 当成 L6 证据。"""
    vectors = []
    for g in doc.get("gaps", []):
        vectors.append({
            "id": f"{g['id']} bot {','.join(g.get('heads', []))}",
            "source": f"Test Bot {doc.get('producer', 'bot')} · {g['title']}",
            "tier": "live-bot",              # ★ 绝不能是 live-original
            "side": g.get("side"),
            "head": g.get("heads", []),
            "status": g.get("status"),
            "evidence": g.get("evidence", []),
        })
    os.makedirs(os.path.dirname(os.path.abspath(out_path)), exist_ok=True)
    with open(out_path, "w", encoding="utf-8") as fh:
        json.dump({"producer": "Test Bot/parity_gaps.py", "tier_policy": "live-bot only",
                   "vectors": vectors}, fh, ensure_ascii=False, indent=1)
    return vectors


def main():
    ap = argparse.ArgumentParser(description="跨侧差异登记单：validate / list / emit")
    ap.add_argument("cmd", choices=["validate", "list", "emit"])
    ap.add_argument("--gaps", default=None)
    ap.add_argument("--out", default=None)
    a = ap.parse_args()

    doc = load(a.gaps)
    if a.cmd == "validate":
        errors, warnings = validate(doc, a.gaps)
        for w in warnings:
            print("[warn]", w)
        for e in errors:
            print("[err ]", e)
        print(f"[i] {len(doc.get('gaps', []))} 条差异；errors={len(errors)} warnings={len(warnings)}")
        return 0 if not errors else 1

    if a.cmd == "list":
        order = {"high": 0, "medium": 1, "low": 2}
        rows = sorted(doc.get("gaps", []), key=lambda g: (order.get(g["severity"], 9), g["id"]))
        print(f"{'id':8s} {'sev':6s} {'status':13s} {'heads':14s} title")
        for g in rows:
            print(f"{g['id']:8s} {g['severity']:6s} {g['status']:13s} "
                  f"{','.join(g['heads']):14s} {g['title']}")
        print(f"[i] 共 {len(rows)} 条；high={sum(1 for g in rows if g['severity'] == 'high')}")
        return 0

    out = a.out or os.path.join(HERE, "evidence", "bot_vectors_20261105.json")
    vs = emit(doc, out)
    print(f"[i] 导出 {len(vs)} 条向量 → {out}")
    print("[i] tier 全部为 live-bot（reconcile 的 L6 判据只认 live-original => 不会假涨）")
    return 0


if __name__ == "__main__":
    sys.exit(main())