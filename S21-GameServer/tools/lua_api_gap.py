#!/usr/bin/env python3
"""GS 宿主 Lua API 面账 —— 用**二进制的注册器**做分母，替掉 §四十二.4 那笔启发式 51/27。

为什么有这个工具（代码地图 §十 / 总账 §45.4 的挂账，已挂两轮）：

  第二十九轮用「内联脚本扫大写 + 带括号 + 脚本内无定义」估出「S21 脚本调用的大写宿主 API **51** 个候选，
  其中 **27** 个在本仓 `src` 从未出现」。那笔账有**两个硬伤**，本轮用机器账取代它：

    ① **分母是错的（且混淆了两类东西）**。二进制的注册面其实是**两条完全不同的路径**：
       · `lua_setglobal(...)` —— **真·全局**（宿主 API 面）。全库 19,496 个函数里恰好 **268** 个名字走这条。
       · 字段注册（helper 收一个 `unsigned int *p_offset`，即**结构偏移**）—— **对象属性**，
         经 GameObject 代理暴露（`m_PShopValue` / `MoveSpeed` / `AbsorbHP` …），约 **1,08x** 个。
       ⇒ 那个被反复引用的「1,332 个注册名」= 268 全局 + 1,064 对象属性。
         把两者混成一个数，就会把「对象属性没实现」也算成「宿主 API 缺失」。
       ⚠ **上面这段是第三十三轮的判决原文，其中 268 与 1,08x 两个数已于 2026-10-13 作废**
         （「分两条路径、别混成一个数」这个**判决仍然成立**）⇒ 现值见下方口径块。
    ② **分子含假阳性**。旧清单里的 `QuestExpLuaBind` / `DebugPrint` / `LogAddTD` /
       `AcceptQuestEp1` / `Ep13_Progress` / `HOOK` / `Print` **在二进制注册表里根本不存在**
       （TSV 里也没有）—— 它们是脚本侧的东西，不是宿主该提供的。启发式把它们算成了缺口。

  ⇒ 本工具的口径（全部写在这里，不写进文档）：

     分母 = **注册点直出** —— 调 `gs_sol2_globals.py` 解析注册器 `sub_14002E120`，取
            `kind=global` 的 **290** 个名字，再并入「本注册器之外别处注册」的 **4** 个
            （`GetConnection` `QueryManager` `murequire` `require`）⇒ **294 个真·全局函数面**。
     分子 = `S21-GameServer/src/*.cs` 里 `Globals["NAME"]` ⇒ 本仓提供的全局
     缺口 = 分母 − 分子，再按「S21 **运行**脚本里是否真出现 `NAME(`」分两档：
              · **脚本真调用** ⇒ 真缺口（可执行的下一刀清单，**逐名带实现地址**）
              · 脚本从不调用 ⇒ 「面」的余量，**不是缺口**

  ★★ **2026-10-13 口径变更（本工具的第二次自我订正，别照抄旧数）**：

     原分母是「伪码库全量扫 `lua_setglobal(<...>);  // "NAME"`」⇒ **268**。那个判据要求
     `lua_setglobal` 那一行**带 `// "NAME"` 注释**，而注册器 290 个全局里有 **31 个**，
     其蹦床体内写作 `lua_setglobal(v3, gObjBackSpring);` —— IDA 只在**注册器调用点**标了字符串、
     蹦床里没标 ⇒ 这 31 个被整个漏掉（`gObjBackSpring` `gObjCheckWarStatus` `gObjClearViewport`
     `gObjIsChangeSkin` …）。**268 = 290−31 + 5 类名 + 4 别处**。

     ⚠★★ **那不是「只影响完整度」，它会漏掉真缺口**（实测，别照抄我上一版的乐观话）：
     漏项里的 **`gObjCheckWarStatus`** 活脚本真调用 **4 次**、我方未提供、实现 `sub_1404A96E0`
     ⇒ **旧口径打印的「真缺口 = 0」是假的**。已登 `GameServer_代码地图` §四-55（🟡 潜伏）。

     ★ 同轮一并订正的第二个数：原「**1,084 个对象属性**」是用「注册器全部名字 − 268 全局」
      heuristic 算的，把 **31 个漏掉的全局**和 **5 个类名**都算成了属性。
     按注册点直出的真值是 **871 属性 + 189 方法**（另有 290 全局 + 5 类注册 = 1,355 条注册项）。
     ⇒ 那句「1,332 个注册名 = 268 全局 + 1,064 属性」的两个加数**都已作废**，
       现口径见本脚本输出的分解行。

     ⚠ 历史件里仍在引用 268 / 1,084 的地方（代码地图 §十 第三十三轮条 · 流水归档卷宗 ·
       `宿主API缺口取证_2026-09-21.md` 文首）按本仓「**历史件不回填**」规矩**保留原样**，
       引用时以本脚本现跑值为准。

  ★ 本工具是**「面」不是门**（与 `gs_zeroref_census.py` 同族）：退出码恒 0。
    给它编一个「不得增长」的阈值等于凭空发明判据 —— 不硬编。

用法：
  python S21-GameServer/tools/lua_api_gap.py
  python S21-GameServer/tools/lua_api_gap.py --script-root "<S21 主线包>/Data/Scripts"
  python S21-GameServer/tools/lua_api_gap.py --json out.json
  python S21-GameServer/tools/lua_api_gap.py --list-all     # 连「脚本从不调用」的余量也列出来

★ 脚本根**不在 git 里**（厂商 Lua 脚本树入库口径未拍板，见代码地图 §十）⇒ 找不到时本工具
  仍出「二进制 ↔ 本仓」那段（不依赖脚本），只跳过第二档分类，并**显式说明**跳过。
退出码：0 恒（面）；2 = 伪码库缺失 **或注册器不在库里**（连分母都取不到，此时结果无意义）。
"""
import glob
import json
import os
import re
import sys

# ── 输出编码兜底（沿用 2026-09-20 第十五轮 gs_gap_reconcile.py 的先例）──────────
for _stream in (sys.stdout, sys.stderr):
    try:
        _stream.reconfigure(errors="replace")
    except Exception:
        pass

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
GS = os.path.join(ROOT, "S21-GameServer")
SRC_GLOB = os.path.join(GS, "src", "*.cs")
# Match gs_sol2_globals.load_lib(): only per-shard address→pseudocode files belong here.
# The directory also contains auxiliary reports (for example _d7_gshits.json) whose values
# are lists, not pseudocode bodies; including them makes SETGLOBAL_RE.finditer raise TypeError.
PSEUDO_GLOB = os.path.join(ROOT, "ida_pseudo", "GameServer_pseudo", "shard_*.json")

# `lua_setglobal(v2, aName);            // "NAME"` —— 名字在注释里（IDA 用字符串字面量命名了变量）
SETGLOBAL_RE = re.compile(r'lua_setglobal\([^)]*\)\s*;\s*//\s*"([A-Za-z_][A-Za-z0-9_]*)"')
# 本仓注册形态：`script.Globals["NAME"] = ...` / `_script.Globals["NAME"] = ...`
OURS_RE = re.compile(r'Globals\["([A-Za-z_][A-Za-z0-9_]*)"\]')

# S21 主线脚本树的候选位置（★ 不在 git；按「相对仓库根的兄弟目录」探测，不写死机器路径）
SCRIPT_CANDIDATES = [
    os.path.join(os.path.dirname(ROOT), "S21", "*", "*", "Data", "Scripts"),
    os.path.join(os.path.dirname(ROOT), "S21", "*", "Data", "Scripts"),
]


def load_pseudo():
    d = {}
    for p in sorted(glob.glob(PSEUDO_GLOB)):
        try:
            d.update(json.load(open(p, encoding="utf-8")))
        except Exception:
            continue
    return d


def find_script_root():
    for pat in SCRIPT_CANDIDATES:
        hits = [h for h in glob.glob(pat) if os.path.isdir(h)]
        if hits:
            return sorted(hits)[0]
    return None


def main():
    if not glob.glob(PSEUDO_GLOB):
        print("伪码库缺失：%s" % PSEUDO_GLOB, file=sys.stderr)
        return 2

    pseudo = load_pseudo()
    origin = {}
    for addr, body in pseudo.items():
        for m in SETGLOBAL_RE.finditer(body):
            origin.setdefault(m.group(1), addr)

    # ★ 分母改走**注册点直出**（2026-10-13）：既不再用「名字注释最多的函数」启发式猜注册器，
    #   也不再拿 lua_setglobal 扫描当分母（那个判据漏 31 个，见 docstring）。
    #   直接复用 gs_sol2_globals 的解析器 ⇒ **无台账陈旧风险**（不读 TSV，现算）。
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    import gs_sol2_globals as G
    res = G.parse(G.load_lib())
    if res is None:
        print("注册器 %s 不在伪码库里 ⇒ 取不到分母" % G.REGISTRAR, file=sys.stderr)
        return 2
    impl_of = {}
    for r in res["rows"]:
        if r["impl"]:
            impl_of.setdefault(r["name"], r["impl"])
    reg_globals = {r["name"] for r in res["rows"] if r["kind"] == "global"}
    reg_classes = {r["name"] for r in res["rows"] if r["kind"] == "class"}
    # ★ 属性/方法按**行数**计，不按不同名计 —— 与权威档（sol2 取证档 §一 表、台账行数）同口径，
    #   否则这里会印 864 而那边印 871，凭空多出一个承载点。差的 7 行已逐名解释：
    #   5 个跨类同名（`AddStrength`/`AddDexterity`/`AddVitality`/`AddEnergy`/`AddLeadership`
    #   在 `GameEffectOption`@80..96 与 `GameObject`@280..296 各注册一次，**偏移不同**）
    #   + 2 个同类重复注册（`DrinkSpeed`@608 · `PShopItemChange`@1398，各两次）。
    #   全局段与类注册段**无重名**（290 行 = 290 名 / 5 行 = 5 名）⇒ 两种口径同值。
    reg_props = [r for r in res["rows"] if r["kind"] == "property"]
    reg_methods = [r for r in res["rows"] if r["kind"] == "method"]
    elsewhere = set(origin) - reg_globals - reg_classes      # 本注册器之外别处注册的全局
    binary_globals = reg_globals | elsewhere

    ours = set()
    for f in glob.glob(SRC_GLOB):
        ours |= set(OURS_RE.findall(open(f, encoding="utf-8", errors="replace").read()))

    missing = sorted(binary_globals - ours)

    script_root = None
    if "--script-root" in sys.argv:
        script_root = sys.argv[sys.argv.index("--script-root") + 1]
    else:
        script_root = find_script_root()

    calls = None
    if script_root and os.path.isdir(script_root):
        blob = []
        for f in glob.glob(os.path.join(script_root, "**", "*.lua"), recursive=True):
            if "Documentation" in f:          # 官方文档目录不是运行脚本
                continue
            blob.append(open(f, encoding="utf-8", errors="replace").read())
        calls = "\n".join(blob)

    print("GS 宿主 Lua API 面账（口径见本脚本 docstring —— 口径在此，不在文档）")
    print()
    print("  伪码库函数            %d 个（%s）" % (len(pseudo), os.path.relpath(PSEUDO_GLOB, ROOT)))
    print("  二进制**全局**（注册点直出）    %d 个   ← 分母" % len(binary_globals))
    print("  本仓提供（Globals[\"…\"]）        %d 个" % len(ours))
    print("  ⇒ **缺 %d 个**" % len(missing))
    print()
    print("  ★ 分母的构成（注册器 %s 直出，非启发式）：" % G.REGISTRAR)
    print("      全局 %d = 注册器 %d + 别处注册 %d（%s）"
          % (len(binary_globals), len(reg_globals), len(elsewhere),
             " ".join(sorted(elsewhere)) or "无"))
    print("      同一注册器里另有：属性 %d · 方法 %d · 类注册 %d（%s）"
          % (len(reg_props), len(reg_methods), len(reg_classes),
             " ".join(sorted(reg_classes))))
    print("    ⚠ **对象属性/方法不是宿主 API** ⇒ 别跟分母混成一个数（第三十三轮那条判决仍成立）。")
    print("    ⚠ 旧口径「268 全局 + 1,064 属性 = 1,332」两个加数**均已作废**，缘由见 docstring。")

    if calls is None:
        print()
        print("  ⚠ 未找到 S21 脚本根（厂商脚本树不在 git，见代码地图 §十）⇒ **跳过**第二档分类。")
        print("     用 --script-root 指定，或用 --list-all 直接列全部缺口。")
        called, uncalled = None, missing
    else:
        called, uncalled = [], []
        for n in missing:
            c = len(re.findall(r"(?<![\w.])" + re.escape(n) + r"\s*\(", calls))
            (called if c else uncalled).append((n, c))
        called.sort(key=lambda x: -x[1])

    if called is not None:
        print()
        print("  ★★ 缺口中 **S21 运行脚本真调用** 的 = **%d 个**（这才是真缺口）：" % len(called))
        for n, c in called:
            print("      %-36s %4d 次   实现=%s"
                  % (n, c, impl_of.get(n) or origin.get(n) or "?（须反汇编）"))
        print()
        print("  「脚本从不调用」的 = %d 个 —— 属**面**的余量，不是缺口（--list-all 可列）。" % len(uncalled))
        if "--list-all" in sys.argv:
            for n in uncalled:
                print("      %s" % n)

    if "--json" in sys.argv:
        out = sys.argv[sys.argv.index("--json") + 1]
        payload = {
            "binary_globals": len(binary_globals),
            "registrar_globals": sorted(reg_globals),
            "elsewhere_globals": sorted(elsewhere),
            "registrar_properties": len(reg_props),
            "registrar_methods": len(reg_methods),
            "registrar_classes": sorted(reg_classes),
            "ours": sorted(ours),
            "missing": missing,
            "script_root": script_root,
            "called_missing": [{"name": n, "calls": c,
                                "impl": impl_of.get(n) or origin.get(n)}
                               for n, c in (called or [])],
        }
        with open(out, "w", encoding="utf-8") as fh:
            json.dump(payload, fh, ensure_ascii=False, indent=2)
        print()
        print("  JSON 已写 %s" % out)

    print()
    print("  ⚠ 本工具是**「面」不是门**：退出码恒 0（阈值需人判，不硬编）。")
    return 0


if __name__ == "__main__":
    sys.exit(main())
