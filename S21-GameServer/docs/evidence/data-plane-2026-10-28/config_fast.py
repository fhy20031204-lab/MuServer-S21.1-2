"""原版 GS 的 GameServerInfo-*.dat 配置面 vs 我们源码的键覆盖。"""
import os

GS = r"E:/MU单机/S21/奇迹 S21-1-2/MUPAK MUDEVS 21.1.2 英文原版一键端 20260813 非正式版/MUPAK/MUS2026/SERVER/GameServer/DATA"
SRC = r"E:/MU单机/S20S21服务端逆向/S21-GameServer/src"
OUT = r"E:/MU单机/S20S21服务端逆向/.tmp_data_gap"

blob_parts = []
for root, dirs, files in os.walk(SRC):
    dirs[:] = [d for d in dirs if d not in ("bin", "bin_l1", "binx", "obj", "build")]
    for f in files:
        if f.rsplit(".", 1)[-1].lower() in ("cs", "ini", "example"):
            try:
                blob_parts.append(open(os.path.join(root, f), "rb").read().decode("utf8", "ignore"))
            except Exception:
                pass
blob = ("\n".join(blob_parts)).lower()
print(f"源码语料 {len(blob)/1e6:.1f} MB")
print()
print(f"{'配置文件':<38}{'键数':>6}{'源码出现':>10}{'覆盖率':>8}")
print("-" * 64)
for fn in sorted(os.listdir(GS)):
    if not fn.lower().endswith(".dat"):
        continue
    txt = open(os.path.join(GS, fn), "rb").read().decode("latin-1")
    keys = sorted({
        ln.split("=", 1)[0].strip()
        for ln in txt.splitlines()
        if ln.strip() and ln.strip()[0] not in ";[" and "=" in ln
    })
    hit = [k for k in keys if k.lower() in blob]
    with open(os.path.join(OUT, fn.replace(" ", "_") + ".keys"), "w", encoding="utf8") as fh:
        fh.write("\n".join(keys) + "\n")
    with open(os.path.join(OUT, fn.replace(" ", "_") + ".missing"), "w", encoding="utf8") as fh:
        fh.write("\n".join(k for k in keys if k.lower() not in blob) + "\n")
    print(f"{fn:<38}{len(keys):>6}{len(hit):>10}{100*len(hit)/max(len(keys),1):>7}%")
