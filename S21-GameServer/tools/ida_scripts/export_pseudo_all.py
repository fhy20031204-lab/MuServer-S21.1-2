# -*- coding: utf-8 -*-
"""IDA 侧载荷：一次性导出全库伪码（分片 + 可续跑）。

由 gs_pseudo_export.py 通过 `idat -A -S_run.py <work_copy.i64>` 调用；
参数经 wrapper 注入的全局 `PARAMS` 传入：

    PARAMS = {
        "out_dir":       r"...\\ida_pseudo\\GameServer_pseudo",
        "shard_size":    500,
        "resume":        True,
        "limit":         None,      # 调试用：只跑前 N 个函数
        "log_path":      r"...\\_progress.log",
    }

产物（与仓内既有 ida_pseudo 快照同 schema）：
    shard_000.json ...   {"0x140001000": "<伪码文本或空串>", ...}
    manifest.json        库身份 / 函数数 / 成功失败数 / 耗时
    _progress.json       已完成的 EA 列表（续跑用）
    _progress.log        逐批进度（跑挂了看这个）
"""
import json
import os
import time
import traceback

import idaapi
import idautils
import ida_hexrays


P = globals().get("PARAMS", {}) or {}
OUT = P.get("out_dir") or os.path.join(os.environ.get("TEMP", "."), "pseudo_out")
SHARD = int(P.get("shard_size") or 500)
RESUME = bool(P.get("resume", True))
LIMIT = P.get("limit")
LOG = P.get("log_path") or os.path.join(OUT, "_progress.log")
PROG = os.path.join(OUT, "_progress.json")
MANIFEST = os.path.join(OUT, "manifest.json")


def log(msg):
    try:
        with open(LOG, "a", encoding="utf-8") as f:
            f.write("[%s] %s\n" % (time.strftime("%H:%M:%S"), msg))
            f.flush()
    except OSError:
        pass


def atomic_write_json(path, obj):
    tmp = path + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        json.dump(obj, f, ensure_ascii=False)
    os.replace(tmp, path)


def existing_shard_index():
    idx = -1
    if os.path.isdir(OUT):
        for fn in os.listdir(OUT):
            if fn.startswith("shard_") and fn.endswith(".json"):
                try:
                    idx = max(idx, int(fn[6:-5]))
                except ValueError:
                    pass
    return idx


def load_progress():
    if RESUME and os.path.isfile(PROG):
        try:
            d = json.load(open(PROG, encoding="utf-8"))
            return set(d.get("done", [])), int(d.get("next_shard", existing_shard_index() + 1))
        except Exception:
            pass
    return set(), 0


def main():
    t0 = time.time()
    os.makedirs(OUT, exist_ok=True)
    log("=== export_pseudo_all start · out=%s · shard=%d · resume=%s ===" % (OUT, SHARD, RESUME))

    idaapi.auto_wait()
    if not ida_hexrays.init_hexrays_plugin():
        log("FATAL: Hex-Rays 初始化失败（无反编译许可或插件未加载）")
        return 3

    funcs = list(idautils.Functions())
    if LIMIT:
        funcs = funcs[: int(LIMIT)]
    done, shard_no = load_progress()
    done_hex = set(done)
    log("函数总数 %d（待跑 %d，续跑跳过 %d）" % (len(funcs), len(funcs) - len(done_hex), len(done_hex)))

    buf = {}
    n_ok = n_fail = n_skip = 0
    n_proc = 0

    def flush(carry_over=False):
        nonlocal buf, shard_no, n_ok, n_fail
        if not buf:
            return
        path = os.path.join(OUT, "shard_%03d.json" % shard_no)
        atomic_write_json(path, buf)
        log("写出 %s（%d 个函数，成功 %d / 空 %d）" % (os.path.basename(path), len(buf), n_ok, n_fail))
        shard_no += 1
        atomic_write_json(PROG, {"done": sorted(done_hex), "next_shard": shard_no,
                                 "ok": n_ok, "empty": n_fail, "total": len(funcs)})
        buf = {}

    for i, ea in enumerate(funcs, 1):
        key = hex(ea)
        if key in done_hex:
            n_skip += 1
            continue
        text = ""
        try:
            cf = ida_hexrays.decompile(ea)
            text = str(cf) if cf else ""
            if text:
                n_ok += 1
            else:
                n_fail += 1
        except Exception:
            n_fail += 1
            if n_fail <= 5:
                log("反编译异常 @%s: %s" % (key, traceback.format_exc().splitlines()[-1][:160]))
        buf[key] = text
        done_hex.add(key)
        n_proc += 1
        if len(buf) >= SHARD:
            flush()
        if n_proc % SHARD == 0:
            dt = time.time() - t0
            rate = n_proc / dt if dt > 0 else 0
            eta = (len(funcs) - n_skip - n_proc) / rate if rate > 0 else 0
            log("进度 %d/%d · %.1f 函数/秒 · 已用 %.0fs · 预计还需 %.0fs" % (i, len(funcs), rate, dt, eta))

    flush()
    idb = idaapi.get_input_file_path()
    atomic_write_json(MANIFEST, {
        "idb": idb,
        "binary": idaapi.get_root_filename(),
        "ida_version": idaapi.get_kernel_version(),
        "image_base": hex(idaapi.get_imagebase()),
        "nfunctions": len(funcs),
        "ok": n_ok, "empty": n_fail, "skipped": n_skip,
        "shards": shard_no,
        "shard_size": SHARD,
        "seconds": round(time.time() - t0, 1),
        "generated_at": time.strftime("%Y-%m-%d %H:%M:%S"),
    })
    log("=== done · ok=%d empty=%d skipped=%d shards=%d · %.0fs ===" % (n_ok, n_fail, n_skip, shard_no, time.time() - t0))
    print("EXPORT_OK ok=%d empty=%d shards=%d" % (n_ok, n_fail, shard_no))
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except SystemExit:
        raise
    except Exception:
        log("FATAL:\n" + traceback.format_exc())
        raise
