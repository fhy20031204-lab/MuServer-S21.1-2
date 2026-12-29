# -*- coding: utf-8 -*-
"""把 648 条台架/自检设施函数落成**卡片 + 分片**，让台账是判读记录而不是文档主张。

归类依据（本轮实测，四季各 grep 五种标识：self-test / SelfTest / integration-test / .NET / dotnet，
四套 DS 源码树均 0 命中）⇒ 该类职责在四季源码与 S21 原版二进制里都不存在。
"""
import io, os, re, json, collections

HERE = os.path.dirname(os.path.abspath(__file__))
IDX = os.path.join(HERE, "index")

CROSS = re.compile(r"(CrossServer|IntegrationSelfTest)")
CLONE = re.compile(r"LiveSqlSchemaClone")

NOTE = {
    "bench": "本仓 .NET 自检台架：脚本 SQL / 断言 / 夹具装配。四季 DS 源码与 S21 原版 DS 二进制均无此类设施"
             "（self-test、SelfTest、integration-test、.NET、dotnet 五种标识在各季 DS 目录 0 命中），"
             "且我方命令行入口 --self-test / --integration-test 本身是重写期产物。职责本体在生产文件里另行判定。",
    "cross": "本仓跨服/回环台架：内存 GS 桩、测试库与对端装配。旧季只有真实 IOCP 服务端，无进程内回环测试面。",
    "clone": "本仓真库 schema 克隆工具（把在线库表结构复刻进夹具库）。四季以 SQL 脚本手工建库，无克隆设施。",
}


def category(path):
    if CLONE.search(path):
        return "clone"
    if CROSS.search(path):
        return "cross"
    return "bench"


def main():
    sp = json.load(io.open(os.path.join(IDX, "missing_split.json"), encoding="utf-8"))
    keys = sorted(sp["bench_keys"])
    by_file = collections.defaultdict(list)
    for k in keys:
        by_file[k.split("::")[0]].append(k)

    card = {"batch": "DSMBENCH",
            "rule": "台架/自检/.NET 设施类批量归类；判据=四季源码与原版二进制均无该职责，非按码值判定",
            "our_files": []}
    for path in sorted(by_file):
        cat = category(path)
        card["our_files"].append({
            "path": path,
            "abs": os.path.join(r"E:\MU单机\S20S21服务端逆向", path.replace("/", os.sep)),
            "candidates": {"s95": [], "s12": [], "s13": [], "s16": []},
            "classification": cat,
            "functions": [{"key": k} for k in by_file[path]],
        })
    card["function_count"] = len(keys)
    with io.open(os.path.join(HERE, "cards", "DSMBENCH.json"), "w", encoding="utf-8") as f:
        json.dump(card, f, ensure_ascii=False, indent=1)

    verdicts = {}
    for path in sorted(by_file):
        cat = category(path)
        for k in by_file[path]:
            verdicts[k] = {
                "s95": {"keys": [], "verdict": "旧季无对应", "diff": "IGCN S9.5 DS 无 .NET 台架设施", "evidence": ""},
                "s12": {"keys": [], "verdict": "旧季无对应", "diff": "IGCN S12 DS 无 .NET 台架设施", "evidence": ""},
                "s13": {"keys": [], "verdict": "旧季无对应", "diff": "MuEmu S13 一功能一类，仍无自检台架", "evidence": ""},
                "s16": {"keys": [], "verdict": "旧季无对应", "diff": "S16 仅 ServerLink，无该设施", "evidence": ""},
                "native": {"verdict": "旧季无对应", "evidence": "dump/unpacked_dataserver.exe",
                           "diff": "原版 DS 二进制无 --self-test / 断言台架入口"},
                "overall": "旧季无对应", "severity": "",
                "note": NOTE[cat][:78], "todo": ""}
    shard = {"batch": "DSMBENCH", "verdicts": verdicts, "defects": [],
             "stats": {"functions": len(keys), "一致": 0, "有差": 0, "我们多实现": 0,
                       "旧季无对应": len(keys), "证据不足": 0},
             "basis": "四季 DS 目录标识命中：s95=0 s12=0 s13=0 s16=0（self-test/SelfTest/integration-test/.NET/dotnet）"}
    with io.open(os.path.join(HERE, "shards", "DSMBENCH.json"), "w", encoding="utf-8") as f:
        json.dump(shard, f, ensure_ascii=False, indent=1)

    print("bench keys=%d files=%d" % (len(keys), len(by_file)))
    print("分类：", dict(collections.Counter(category(p) for p in by_file)))
    print("卡片与分片已写：cards/DSMBENCH.json、shards/DSMBENCH.json")


if __name__ == "__main__":
    main()
