# -*- coding: utf-8 -*-
"""从 ds_proxy 日志更新 ds_dispatcher_profile.tsv 的 observed 列。

用法（仓库根）：
  python S21-DataServer/tools/update_observed_from_proxy.py <代理日志> [profile.tsv]

判据口径：
  * 只看 `GS->DS` 方向 —— profile 的 observed = **原生 DS 收到过**该 head 的真流量。
  * 代理按 recv() 记块，帧边界不对齐 ⇒ 按连接号（#cid）重组成字节流再切帧：
      0x38 DEVS：len = LE u32 @[1..4]，head = @[8]，sub = @[6]；
      0xC1：len = @[1]，head = @[2]，sub = @[3]（旧季注册等非 DEVS 帧）；
      0xC2：len = LE u16 @[1..2]。
  * 半帧留在缓冲区等下一块；尾部残帧计入 head（宁多记不漏记，尾部不足 10B 的丢弃并告警）。
  * 合并规则：sub 为 `-` 的行按 head 命中即可；带具体 sub 的行按 (head, sub) 命中。
    observed 只能 False→True，不回写 False（历史观测仍算数）。
"""
import sys, io, collections

def main():
    log_path = sys.argv[1]
    tsv_path = sys.argv[2] if len(sys.argv) > 2 else \
        r"E:\MU单机\S20S21服务端逆向\reverse-artifacts\analysis_outputs\ds_dispatcher_profile.tsv"

    buffers = {}                       # cid -> bytearray（GS->DS 方向）
    counts = collections.Counter()     # (head, sub) -> 帧数（GS->DS）
    head_counts = collections.Counter()
    truncated_tail = 0

    def drain(cid):
        nonlocal truncated_tail
        buf = buffers[cid]
        while buf:
            b0 = buf[0]
            if b0 == 0x38:
                if len(buf) < 5: break
                n = int.from_bytes(buf[1:5], "little")
                if n < 10 or n > 70000:   # 长度不自洽 ⇒ 丢弃 1 字节滑窗（防脏流卡死）
                    buf.pop(0); continue
            elif b0 == 0xC1:
                if len(buf) < 2: break
                n = buf[1]
            elif b0 == 0xC2:
                if len(buf) < 3: break
                n = int.from_bytes(buf[1:3], "little")
            else:
                buf.pop(0); continue     # 未知前缀滑窗
            if len(buf) < n: break
            frame = bytes(buf[:n]); del buf[:n]
            if b0 == 0x38:
                head, sub = frame[8], frame[6]
            else:
                head, sub = frame[2], frame[3] if len(frame) > 3 else None
            counts[(head, sub)] += 1
            head_counts[head] += 1
        if buf and len(buf) < 10:
            truncated_tail += len(buf)   # 半帧尾巴（下一块会续上；仅当流结束时才有意义）

    for raw in io.open(log_path, encoding="utf-8", errors="replace"):
        line = raw.strip()
        if not line.startswith("["):
            continue
        # 形如 [hh:mm:ss] #7 GS->DS len=68 <hex>
        try:
            body = line.split("] ", 1)[1]
            cid_part, dirn, len_part, hex_part = body.split(" ", 3)
            if dirn != "GS->DS":
                continue
            cid = int(cid_part[1:])
            data = bytes.fromhex(hex_part.strip())
        except Exception:
            continue
        buffers.setdefault(cid, bytearray()).extend(data)
        drain(cid)

    rows = []
    with io.open(tsv_path, encoding="utf-8-sig") as f:
        header = f.readline()
        for line in f:
            rows.append(line.rstrip("\n"))

    def cell(row, idx):
        return row.split("\t")[idx].strip().strip('"')

    flipped = 0
    out = [header.rstrip("\n")]
    for row in rows:
        cols = row.split("\t")
        head_s, sub_s = cell(row, 0), cell(row, 1)
        try:
            head = int(head_s, 16)
        except ValueError:
            out.append(row); continue
        observed = head_counts.get(head, 0)
        if sub_s not in ("-", ""):
            try:
                sub = int(sub_s, 16)
                observed = counts.get((head, sub), 0)
            except ValueError:
                pass
        idx = None
        for i, c in enumerate(cols):
            if c.strip().strip('"') == "observed":
                idx = i; break
        if idx is not None and observed > 0 and cell(row, idx) != "True":
            cols[idx] = '"True"'
            flipped += 1
        out.append("\t".join(cols))

    with io.open(tsv_path, "w", encoding="utf-8", newline="") as f:
        f.write("\n".join(out) + "\n")

    total_frames = sum(counts.values())
    heads = sorted(head_counts)
    print("frames=%d heads=%d (%s)" % (total_frames, len(heads),
          " ".join("%02X" % h for h in heads)))
    print("rows flipped False->True:", flipped)
    top = ", ".join("%02X/%s x%d" % (h, ("%02X" % s) if s is not None else "-", n)
                    for (h, s), n in counts.most_common(12))
    print("top:", top)

if __name__ == "__main__":
    main()
