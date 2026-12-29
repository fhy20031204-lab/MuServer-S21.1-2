#!/usr/bin/env python3
"""GameServer 覆盖对账 —— 以 CG 分发器为权威主档，量出「136 个码各自到哪一档」。

设计口径（与 DataServer 的 gap_reconcile.py 对齐，但主档换成 CG 码表）：

  主档（唯一权威）= ida_pseudo/GameServer_pseudo/ 里 sub_1404162C0 的
                    `case N LL:` 列表 —— 恰好 136 条，这就是「136 个一级码」的出处。
                    **不从文档抄数字**，每次跑都从伪码库重提取。

  实现侧（机器判定）= S21-GameServer/src/*.cs 里出现的 CG 码常量 + 金标向量。
  取证侧（人工维护）= docs/gs_code_status_overlay.tsv（**每行必须指一份存在的文档**，
                    工具会校验；文档不在 ⇒ 报错，防止口头声称进度）。

状态阶梯（逐级累加，取达到的最高档）—— ★ 以本文件 `STAGES` 常量为唯一口径：
  L0 无名      —— 名字与专属 handler 都没有
  L1 有名      —— 有确定名字（二进制自带 / 模块聚类补充）
  L2 有handler —— 有专属 handler（已聚进某个功能模块）
  L3 帧取证    —— overlay 声明且证据文档存在
  L4 注册      —— 源码里**有该码的常量**（只是登记了，handler 可能什么都不做）
  L5 实装      —— 该码的常量**出现在集成测试里**（有端到端用例 = 可达性被证明）
  L6 真机      —— 金标向量里有 live-original 级证据

  ⚠ 本段曾长期停在 **6 级旧版**（`L4 实装` / `L5 真机`，无 L6），与下方 `STAGES` **自相矛盾**：
    2026-09-18 因一次「假实装」把 L4/L5 的含义整个换过，常量改了、本段没跟着改。
    后果已经发生过一次：`docs/覆盖对账与Lua资源_2026-09-18.md` §2.2 照抄本段 ⇒
    那份「现行权威」档的阶梯口径也跟着错（2026-09-21 梳理轮同批订正）。
    ⇒ 引用阶梯一律以 `STAGES` 为准，不要引用任何一段文字描述。

用法：python S21-GameServer/tools/gs_gap_reconcile.py [--tsv <输出路径>]
      ★ `--tsv` 的相对路径按 **S21-GameServer/** 解析（不是 cwd），回显按仓库根显示。
"""
import csv
import json
import os
import re
import sys
from collections import Counter, OrderedDict, defaultdict

# ── 输出编码兜底（2026-09-20 第十五轮）─────────────────────────────────
# 本脚本会打印 ⚠/✅/❌/ℹ 等**非 GBK 字形**。Windows 中文控制台下 sys.stdout.encoding
# 就是 gbk ⇒ 打印这些字形会抛 UnicodeEncodeError 并**中断整个对账**
# （实测崩在 :371 那行 ⚠，而它还是「模块表自洽性」的结论行 ⇒ 崩了就等于没对账）。
# 这里只把 errors 改成 replace：控制台是 GBK 时这些**装饰性字形**退化成 '?'，
# 中文与全部数字照常 ⇒ 对账结果不再依赖 PYTHONIOENCODING。
# （历史口径「复跑必须带 PYTHONIOENCODING=utf-8」即由此而来，本修复后该前提取消。）
for _stream in (sys.stdout, sys.stderr):
    try:
        _stream.reconfigure(errors="replace")
    except (AttributeError, ValueError):
        pass

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
GS = os.path.join(ROOT, "S21-GameServer")
SRC = os.path.join(GS, "src")
DOCS = os.path.join(GS, "docs")
IDA = os.path.join(ROOT, ".ida-mcp")
PSEUDO = os.path.join(ROOT, "ida_pseudo", "GameServer_pseudo")
GOLDEN = os.path.join(GS, "tests", "golden", "frames.json")
OVERLAY = os.path.join(DOCS, "gs_code_status_overlay.tsv")
# ★ 2026-10-18 刀2：名字的**证据分级**表（生成器 = `.ida-mcp/_l0_gen_names.py`）
NAME_SRC = os.path.join(DOCS, "gs_name_src.tsv")

DISPATCHER = "0x1404162c0"   # CG 一级分发器（帧[2] switch）

STAGES = ["L0 无名", "L1 有名", "L2 有handler", "L3 帧取证", "L4 注册", "L5 实装", "L6 真机"]
STAGE_INDEX = {stage: i for i, stage in enumerate(STAGES)}
STAGE_INDEX.update({stage.split()[0]: i for i, stage in enumerate(STAGES)})


def apply_stage_cap(stage, cap):
    """Apply an explicit partial-family ceiling; blank caps preserve legacy scoring."""
    if stage not in STAGE_INDEX or cap not in STAGE_INDEX:
        return stage
    return STAGES[min(STAGE_INDEX[stage], STAGE_INDEX[cap])]

# ★ 2026-10-18 刀1 新增的三个"体检用"全局（只报不改）：
HANDLER_OVERRIDE = []   # [(code, 分发器提取值, 主档值)] —— ④ 单一源改写的逐条明细
CONTAINERS = {}         # {code: 子码数} —— ① 无共同前缀、不给假名的"容器码"
NOOP_CODES = set()      # ⑤ 原版空实现（空 case 链 → 裸 return），不进待办
DROPPED_CONSTANTS = {}  # {code: [Class.Name]} —— ② 白名单丢弃但值在 136 内的候选（只报不改）
DISP_TEXT = ""          # 分发器伪码全文（detect_noop_codes 要用；load_dispatcher_codes 里填）

# 状态阶梯口径（2026-09-18 修订 —— 起因是一次「假实装」）：
#   L4 注册 = 源码里**有该码的常量**（只是登记了，handler 可能什么都不做）
#   L5 实装 = 该码的常量**出现在集成测试里**（有端到端用例 = 可达性被证明）
#   L6 真机 = 有 live-original 金标向量
# ⚠ 旧口径把「有常量」直接算作「实装」，导致 0x24/0x32/0x33/0x34 这类
#   **只打日志不回帧**的桩被计成实装；洗点（0x0F）更是挂在错方向上也算实装。
#   ⇒ **「已实装」必须包含「可达」**。
INTEGRATION_FILE = os.path.join(SRC, "IntegrationSelfTest.cs")


def die(msg):
    print("GS-GAP-RECONCILE FAILED: " + msg, file=sys.stderr)
    sys.exit(1)


# ---------- 主档：从分发器提取 136 个 case ----------
MASTER_REBUILT = os.path.join(DOCS, "gs_cg_master_rebuilt.tsv")


def load_master_rebuilt():
    """重建后的权威主档（`.ida-mcp/_gs_master_rebuild.py` 产出）：
    136 个外层一级码 + 哪些是**码族**（二级判别字节在 帧[3]）+ 各族的子码表。

    返回 (codes:set, families:dict[code]->subs:set)。
    """
    if not os.path.exists(MASTER_REBUILT):
        return set(), {}
    codes, fams = set(), {}
    for r in read_tsv(MASTER_REBUILT):
        if len(r) < 5:
            continue
        m = re.match(r"0[xX]([0-9A-Fa-f]{1,2})$", r[0].strip())
        if not m:
            continue
        c = int(m.group(1), 16)
        codes.add(c)
        if r[1].strip() == "码族":
            fams[c] = {int(x, 16) for x in r[3].split() if x.strip()}
    return codes, fams


# ---------- 客户端码（wire）↔ 内码 逆表 ----------
# ★ **唯一实现 = `.ida-mcp/_clientcode.py`**（从实装件 `src/ClientCodeRemap.cs` 反解）——
#   台账 `client_code` 列 · 主档 `gs_cg_master_rebuilt.tsv` · `.ida-mcp/_gs_cg_table_v2.tsv` 三处共用，
#   避免「同一逻辑多处承载」（本仓 2026-10-02 台账重基线拍板）。
#   口径见该模块 docstring：列的是**原版**语义（真客户端会发的码），不套用我方 Normalize 的 0xF3 特判。
sys.path.insert(0, IDA)
try:
    from _clientcode import cell as client_code_cell
    from _clientcode import load as load_client_code_map
except Exception as _exc:  # 缺件时降级：client_code 列全填 '-'，不阻断对账
    print(f"⚠ 未能加载 .ida-mcp/_clientcode.py（{_exc}）—— client_code 列将全为 '-'")

    def load_client_code_map():
        return {}, set(), set()

    def client_code_cell(c, inv, cond_only):
        return "-"


def load_dispatcher_codes():
    funcs = {}
    for name in sorted(os.listdir(PSEUDO)):
        if not name.endswith(".json"):
            continue
        with open(os.path.join(PSEUDO, name), encoding="utf-8", errors="replace") as fh:
            funcs.update({k.lower(): v for k, v in json.load(fh).items() if isinstance(v, str)})
    code = funcs.get(DISPATCHER)
    if code is None:
        die(f"伪码库里找不到分发器 {DISPATCHER}（是否换过分片？）")
    global DISP_TEXT
    DISP_TEXT = code
    # case 34LL:  →  34 ；紧随其后的第一个 sub_XXXX 即 handler。
    # ⚠ **只认大写 `LL` 后缀** —— 实测（2026-09-18）：
    #   · 外层 64 位 switch 的 case 写成 `case 34LL:`
    #   · 嵌套 uint switch 的 case 写成 `case 5u:`（小写 u）
    #   ⇒ `LL` 后缀天然把嵌套 case 排除在外，**不会混入**（新旧集合实测零差异）。
    #   注意：**不能**顺手把小写 u 也加进来 —— 那会把 28 个码族的子码全混成一级码。
    marks = list(re.finditer(r"case\s+(\d+)LL\s*:", code))
    pairs = {}
    for i, m in enumerate(marks):
        end = marks[i + 1].start() if i + 1 < len(marks) else len(code)
        body = code[m.end():end]
        hm = re.search(r"\b(sub_[0-9A-Fa-f]{6,})\s*\(", body)
        pairs[int(m.group(1))] = hm.group(1).lower() if hm else ""
    if len(pairs) != 136:
        die(f"分发器 case 数 = {len(pairs)}，与权威值 136 不符 —— 主档口径变了，先查清楚再跑")

    # ★ 2026-10-18 刀1④：handler 列改由**主档**承载（单一源）。
    #   起因：同一事实两处承载且不一致 —— 本函数按「case 体里第一个 sub_」提取，
    #   对 9 个码取到的是全仓通用日志器 sub_1404B48B0（0x3F 0x96 0x98 0xB1 0xB2 0xBC 0xBD 0xD1 0xEB）；
    #   而主档 `gs_cg_master_rebuilt.tsv` 已被 G11（九码定性轮）逐个改正。
    #   规则：主档有该码 → 一律用主档值（`-` 归零）；主档缺该码 → 退回本函数的提取值。
    global HANDLER_OVERRIDE
    HANDLER_OVERRIDE = []
    master_handler = {}
    if os.path.exists(MASTER_REBUILT):
        for r in read_tsv(MASTER_REBUILT):
            if len(r) < 5:
                continue
            m = re.match(r"0[xX]([0-9A-Fa-f]{1,2})$", r[0].strip())
            if m:
                v = r[4].strip()
                master_handler[int(m.group(1), 16)] = "" if v in ("-", "") else v.lower()
    for c in sorted(pairs):
        if c in master_handler and master_handler[c] != pairs[c]:
            HANDLER_OVERRIDE.append((c, pairs[c], master_handler[c]))
    pairs.update(master_handler)
    return pairs


# ---------- 码表 ----------
def detect_noop_codes(code):
    """★ 2026-10-18 刀1⑤：检出「原版空实现」的码 —— 空 case 标签链落到裸 `return;`。

    C 语义：`case 75LL: case 137LL: ... case 181LL: return;` 里的前 6 个是**空标签**，
    与终点共享同一句 `return;` ⇒ 原版对这些码**不做任何事**（无 handler、无回帧、无状态改动）。
    它们不是缺口、不是 L0，而是**终态**；不进待办、不进分母讨论。
    """
    marks = list(re.finditer(r"case\s+(\d+)LL\s*:", code))
    chain, out, groups = [], set(), []
    for i, m in enumerate(marks):
        end = marks[i + 1].start() if i + 1 < len(marks) else len(code)
        body = code[m.end():end].strip()
        c = int(m.group(1))
        if not body:
            chain.append(c)
            continue
        if chain and body.split(";")[0].strip() == "return":
            out.update(chain + [c])
            groups.append((list(chain), c))
        chain = []
    NOOP_CODES.update(out)
    return out, groups


def _case_body(code):
    """从 DISP_TEXT 里取某一级码的 case 体（到下一个 `case NLL:` 标签为止）。"""
    if not DISP_TEXT:
        return ""
    m = re.search(r"case\s+%dLL\s*:" % code, DISP_TEXT)
    if not m:
        return ""
    tail = DISP_TEXT[m.end():]
    nxt = re.search(r"case\s+\d+LL\s*:", tail)
    return tail[:nxt.start()] if nxt else tail


def read_tsv(path):
    if not os.path.exists(path):
        return []
    # ⚠ 必须用 utf-8-sig：首行的 BOM 会让 `0x22` 变成 `\ufeff0x22`，正则静默失配
    # （本工具踩过：0x22 因此没被算作「有集成用例」）。
    with open(path, encoding="utf-8-sig", errors="replace") as fh:
        rows = [r for r in csv.reader(fh, delimiter="\t") if r and r[0].strip() and not r[0].startswith("#")]
    return rows


def load_names():
    """_gs_cg_table_v2.tsv 的一级码名 + _gs_cg_domains.tsv 补充 + level-2 族名。"""
    names = {}
    for r in read_tsv(os.path.join(IDA, "_gs_cg_table_v2.tsv")):
        if len(r) >= 4 and r[0].strip() == "1":
            m = re.match(r"0[xX]([0-9A-Fa-f]+)", r[1].strip())
            if m and r[3].strip():
                names[int(m.group(1), 16)] = r[3].strip()
    domains = {}
    for r in read_tsv(os.path.join(IDA, "_gs_cg_domains.tsv")):
        if len(r) >= 4:
            m = re.match(r"([0-9A-Fa-f]{2})$", r[0].strip())
            if m:
                c = int(m.group(1), 16)
                domains.setdefault(c, r[2].strip())
                if r[1].strip():
                    names.setdefault(c, r[1].strip().split("/")[0].strip())

    # ★ 2026-10-18 刀1①：`level == 2` 的**族名**也要读 —— 但**不硬给一级码安一个子码名**。
    #   起因：0x7C 长期挂 L0，名字一直在表里；同病还有 0x3E / 0x7E。
    #   规则（三级收敛，宁可无名也不伪造）：
    #     ① 族里有 **sub 0** → 用 sub 0 的名（口径同 0x00 CGChatRecv）
    #     ② 否则若全部子码名有 **≥8 字符共同前缀** → 记作 `前缀*`（星号 = 族，不是单体协议）
    #     ③ 否则 = **容器**（多个不相干子系统混装在一个码里，如 0x3E）→ **不命名**，
    #        登记进 CONTAINERS 供汇总段列名。给容器硬安一个子码名，就是 0xF3 那类错
    #        （`CGHardwareIdRecv` 只是 0xF3/0xFF 的名字，不是 0xF3 的）。
    global CONTAINERS
    CONTAINERS = {}
    subs_by_code = {}
    for r in read_tsv(os.path.join(IDA, "_gs_cg_table_v2.tsv")):
        if len(r) < 5 or r[0].strip() != "2":
            continue
        m = re.match(r"0[xX]([0-9A-Fa-f]+)", r[1].strip())
        if not m:
            continue
        c = int(m.group(1), 16)
        mm = re.search(r"==\s*(0[xX][0-9A-Fa-f]+|\d+)", r[2])
        if not mm:
            continue
        subs_by_code.setdefault(c, {})[int(mm.group(1), 0)] = r[3].strip()
    for c, subs in sorted(subs_by_code.items()):
        if names.get(c):
            continue
        if subs.get(0):
            names[c] = subs[0]
            continue
        vals = [v for v in subs.values() if v and not v.endswith("- Unk")]
        if not vals:
            continue
        pre = os.path.commonprefix(vals)
        if len(pre) >= 8:
            names[c] = pre + "*"
        else:
            CONTAINERS[c] = len(subs)
    return names, domains


def load_modules():
    """code(int) -> module_id；并返回模块名表（用 names 列前 3 个名拼）。"""
    mod_of = {}
    mod_names = {}
    for r in read_tsv(os.path.join(IDA, "_gs_cg_modules.tsv")):
        if len(r) < 6 or not r[0].strip().isdigit():
            continue
        mid = int(r[0])
        for tok in r[5].split():
            m = re.fullmatch(r"([0-9A-Fa-f]{1,2})", tok.strip())
            if m:
                mod_of[int(m.group(1), 16)] = mid
        if len(r) > 6 and r[6].strip():
            nm = [x.strip() for x in re.split(r"[|/]", r[6]) if x.strip()]
            mod_names[mid] = " · ".join(nm[:2])
    return mod_of, mod_names


# ---------- 实现侧：源码里出现的 CG 一级码 ----------
CONST_RE = re.compile(r"const\s+byte\s+(\w+)\s*=\s*(0[xX][0-9A-Fa-f]{1,2}|\w+\.\w+)\s*;")

# **只认「CG 一级码」命名约定**，否则会大量误判：
#   反例 —— CgCreateSub = 0x34（回帧子码）撞 0x34 = CGItemRepairRecv；
#           CgDeleteSub = 0x23（回帧子码）撞 0x23 = CGItemDropRecv；
#           CgReplyHead = 0xA0 撞一级码 0xA0。
# 本仓的一级码常量命名只有四种形态（已逐个核对；第八十八轮全量扫描 src 补齐漏网）：
#   GameProtocol.CgAccountFamily / CgCharacterFamily  （…Family）
#   CommandResetProtocol.CgFamily
#   JoinAuthProtocol.ClientCode
#   ItemFamilyProtocol.CgItem* / CgOpenBox
#   SwallowedPacketProtocol.CgUnk*   （★ 第八十八轮新增：L0 近免费 12 码 —— 二进制名字映射器
#                                     无名，定名证据 = case 体日志串/空体，
#                                     .ida-mcp/_l0_identity_live_2026-09-25.md）
#   EnhanceSkillPassiveProtocol.CgEnhanceSkillTree（0x7E）· ScriptPacketChannel.CgScriptPacket（0xFE）
#                                     （★ 第八十八轮补漏：第四十五/十九轮早已接线，却因不匹配旧白名单
#                                     从未拿过 L4 信用 —— §三 那条「12 vs 11 口径差」的真身就是 0xFE）
#   QuestProtocol.CgQuestInfo（0xA0）/ CgQuestState（0xA2）
#                                     （★ 第一百零七轮新增：与「第四种形态」同源 —— 常量名按
#                                     `Cg<协议名>` 起，白名单需同步加 `CgQuest\w+`。
#                                     ⚠ 本条**不是**为了给新码开绿灯：加之前已核全仓
#                                     `grep -rn "CgQuest" src/*.cs` 只有这两个常量，**无同名撞车**；
#                                     而 0xA0 恰恰正是白名单要防的那类 —— CharacterListProtocol 的
#                                     `CgReplyHead = 0xA0` 若被认下就是假阳性，故新模式必须**够具体**）
CG_CODE_NAME_RE = re.compile(
    r"^(?:\w*Family|ClientCode|CgItem\w+|CgOpenBox|CgUnk\w+|CgEnhance\w+|CgScript\w+|CgQuest\w+)$")


def load_source_codes():
    """扫描 src/*.cs，解析 `const byte X = 0xNN;` 与一层符号引用 `= A.B;`。

    只认**协议类文件**里的常量（避免把 0x22 这种数值在别处的巧合用法算进来）。
    """
    symbols = {}          # (Class, Name) -> int
    pending = []          # (Class, Name, ref)
    for fn in sorted(os.listdir(SRC)):
        if not fn.endswith(".cs"):
            continue
        text = open(os.path.join(SRC, fn), encoding="utf-8", errors="replace").read()
        for cls in re.split(r"(?:internal|public)\s+(?:static\s+)?(?:sealed\s+)?(?:class|struct)\s+(\w+)", text)[1:]:
            pass
        # 简化：按 class 块切
        parts = re.split(r"(?:internal|public)\s+(?:static\s+)?(?:sealed\s+)?class\s+(\w+)", text)
        for i in range(1, len(parts), 2):
            cname = parts[i]
            body = parts[i + 1] if i + 1 < len(parts) else ""
            for m in CONST_RE.finditer(body):
                nm, val = m.group(1), m.group(2).strip()
                if val.lower().startswith("0x"):
                    symbols[(cname, nm)] = int(val, 16)
                else:
                    pending.append((cname, nm, val))
    # 解一层引用（含 GameProtocol.CgXxx 跨类）
    for _ in range(3):
        rest = []
        for cname, nm, ref in pending:
            cls, _, other = ref.partition(".")
            if (cls, other) in symbols:
                symbols[(cname, nm)] = symbols[(cls, other)]
            else:
                rest.append((cname, nm, ref))
        if len(rest) == len(pending):
            break
        pending = rest

    by_code = defaultdict(list)
    global DROPPED_CONSTANTS
    DROPPED_CONSTANTS = defaultdict(list)
    for (cname, nm), v in symbols.items():
        if not (0 <= v <= 0xFF):
            continue
        if CG_CODE_NAME_RE.match(nm):
            by_code[v].append(f"{cname}.{nm}")
        elif nm.startswith("Cg"):
            # ★ 2026-10-18 刀1②：白名单**故意保守**（防 CgReplyHead=0xA0 这类帧字段撞车），
            #   代价是漏掉真协议常量。这里只登记"被丢且值落在 136 内"的候选，供人工复核；
            #   **不自动认**——放宽白名单会立刻制造一堆假 L4（实测被丢的 62 个码值里混着
            #   CgCreateSub=0x34 / CgDeleteSub=0x23 这类帧字段，正是白名单要挡的）。
            DROPPED_CONSTANTS[v].append(f"{cname}.{nm}")
    return by_code


# ---------- 金标向量 ----------
def load_vectors():
    if not os.path.exists(GOLDEN):
        return []
    doc = json.load(open(GOLDEN, encoding="utf-8"))
    return doc.get("vectors", [])


def load_integration_coverage():
    """从 overlay 的 `test` 列读「该码由哪个集成用例覆盖」，并**校验该方法名确实存在**。

    <para>为什么不自动猜：先试过两个启发式，都有问题 ——
    ① 按常量全名（<c>ItemFamilyProtocol.CgItemGet</c>）→ 漏报（测试里用的是字面量）；
    ② 按码值字面量 <c>0xNN</c> → **误报**（<c>0x34</c> 在测试里是别的用途）。
    故改为**显式声明 + 机器校验方法名**：声明了但方法不存在 ⇒ 报错，防止虚报。</para>
    """
    if not os.path.exists(INTEGRATION_FILE):
        return set(), []
    text = open(INTEGRATION_FILE, encoding="utf-8", errors="replace").read()
    covered = set()
    bad = []
    for r in read_tsv(OVERLAY):
        if len(r) < 5:
            continue
        m = re.match(r"0[xX]([0-9A-Fa-f]{1,2})$", r[0].strip())
        if not m:
            continue
        code = int(m.group(1), 16)
        for method in (x.strip() for x in r[4].split(",") if x.strip() and x.strip() != "-"):
            if re.search(rf"\b{re.escape(method)}\s*\(", text):
                covered.add(code)
            else:
                bad.append((f"0x{code:02X}", method))
    return covered, bad


# ---------- 方向校验：源码里按 CG 注册的码，是否真在 CG 分发器的 case 集里 ----------
# 这是「假实装」的**常设检测项** —— 洗点 0x0F 就是栽在这里
# （按 CG 接线，但 CG 分发器没有它的 case ⇒ 不可达）。
def direction_mismatches(src_codes, cg_cases):
    bad = []
    for code, refs in sorted(src_codes.items()):
        if code not in cg_cases:
            bad.append((code, refs))
    return bad


# ---------- 2026-10-18 刀1③：L5 判据的**只读**体检 ----------
def report_l5_bodies(covered, names):
    """把「L5 声明」逐条验到**方法体**：方法体内是否出现该码的常量或裸 0xNN。

    ⚠ 这是**粗筛**，不是判决：本仓集成用例大量用字节数组直接写字面量（`[0xC1,0x03,0x0E]`），
    也可能把码放在辅助方法里。所以这里**只报不改** —— 命中率为 0 时先由人判断，
    不得据此自动降档（误降档与虚报同样是错）。
    """
    test = os.path.join(SRC, "IntegrationSelfTest.cs")
    if not os.path.exists(test):
        return None, None
    text = open(test, encoding="utf-8", errors="replace").read()

    def body_of(name):
        m = re.search(r"\b%s\s*\(" % re.escape(name), text)
        if not m:
            return None
        i = text.find("{", m.end())
        if i < 0:
            return None
        depth, j = 0, i
        while j < len(text):
            if text[j] == "{":
                depth += 1
            elif text[j] == "}":
                depth -= 1
                if depth == 0:
                    return text[i:j + 1]
            j += 1
        return None

    overlay, _ = load_overlay()
    hit, miss, gone = [], [], []
    for code in sorted(covered):
        methods = []
        for r in read_tsv(OVERLAY):
            mm = re.match(r"0[xX]([0-9A-Fa-f]{1,2})$", r[0].strip())
            if mm and int(mm.group(1), 16) == code and len(r) > 4:
                methods = [x.strip() for x in r[4].split(",") if x.strip() and x.strip() != "-"]
        ok = False
        for name in methods:
            b = body_of(name)
            if b is None:
                gone.append((code, name))
                continue
            if re.search(r"\b0[xX]%02X\b" % code, b, re.I):
                ok = True
        (hit if ok else miss).append(code)
    return (hit, miss), gone


# ---------- 取证侧 overlay（人工维护，必须指向存在的文档）----------
def load_name_src():
    """`gs_name_src.tsv` → {code: (name, src, evidence)}。

    这张表是 `.ida-mcp/_l0_gen_names.py` 的产物（分级定义写在该脚本头注）。
    台账把它当**一列**读出来，使「有名字」不再是一句无可查的话 —— 每个名字都带等级与出处。
    """
    out = {}
    if not os.path.exists(NAME_SRC):
        return out
    for r in read_tsv(NAME_SRC):
        if len(r) < 4:
            continue
        m = re.match(r"0[xX]([0-9A-Fa-f]{1,2})$", r[0].strip())
        if m:
            out[int(m.group(1), 16)] = (r[1].strip(), r[2].strip(), r[3].strip())
    return out


def load_overlay():
    rows = read_tsv(OVERLAY)
    out = {}
    bad = []
    for r in rows:
        if len(r) < 3:
            continue
        m = re.match(r"0[xX]([0-9A-Fa-f]{1,2})$", r[0].strip())
        if not m:
            continue
        code = int(m.group(1), 16)
        stage = r[1].strip()
        ev = r[2].strip()
        note = r[3].strip() if len(r) > 3 else ""
        if ev and not os.path.exists(os.path.join(GS, ev)) and not os.path.exists(os.path.join(ROOT, ev)):
            bad.append((r[0], ev))
            continue
        # Optional sixth TSV column is a hard ceiling for partial-family progress.
        # Ordinary overlays remain lower-bound evidence; only rows that explicitly
        # opt into a ceiling can prevent code-level registration/tests from implying
        # completion of unimplemented sibling subcodes. A cap documents a supported
        # partial implementation; it does not imply the parent code is absent. Each
        # independently evidenced subcode remains in gs_sub_overlay.tsv.
        cap = r[5].strip() if len(r) > 5 else ""
        out[code] = (stage, ev, note, cap)
    return out, bad


def main():
    out_tsv = None
    if "--tsv" in sys.argv:
        out_tsv = sys.argv[sys.argv.index("--tsv") + 1]

    disp = load_dispatcher_codes()
    noop, noop_groups = detect_noop_codes(DISP_TEXT)
    names, domains = load_names()
    mod_of, mod_names = load_modules()
    src_codes = load_source_codes()
    name_src = load_name_src()
    vectors = load_vectors()
    overlay, bad_overlay = load_overlay()
    integration_covered, bad_tests = load_integration_coverage()
    mismatches = direction_mismatches(src_codes, set(disp))
    client_inv, client_cond_only, client_unreachable = load_client_code_map()

    # 向量覆盖（按 id 里的关键词做弱关联：只认明确写了码的向量）
    vec_codes = defaultdict(list)
    for v in vectors:
        blob = (v.get("id", "") + " " + v.get("source", "")).lower()
        for c in disp:
            if re.search(rf"0x{c:02x}\b", blob):
                vec_codes[c].append((v.get("id"), v.get("tier")))

    rows = []
    for c in sorted(disp):
        name = names.get(c, "")
        stage = 0
        if name:
            stage = max(stage, 1)
        if mod_of.get(c):
            stage = max(stage, 2)
        if c in overlay:
            stage = max(stage, 3)
        if c in src_codes:
            stage = max(stage, 4)
        if c in integration_covered:
            stage = max(stage, 5)
        if any(t == "live-original" for _, t in vec_codes.get(c, [])):
            stage = max(stage, 6)
        cap = overlay.get(c, ("", "", "", ""))[3]
        stage = STAGES.index(apply_stage_cap(STAGES[stage], cap))
        rows.append(OrderedDict([
            ("internal_code", f"0x{c:02X}"),
            ("client_code", client_code_cell(c, client_inv, client_cond_only)),
            ("name", name or "-"),
            ("domain", domains.get(c, "-")),
            ("module", f"#{mod_of[c]}" if c in mod_of else "-"),
            ("module_name", mod_names.get(mod_of.get(c, -1), "-")),
            ("handler", disp[c] or "-"),
            ("stage", STAGES[stage]),
            ("src_refs", ",".join(src_codes.get(c, [])) or "-"),
            ("vectors", ",".join(i for i, _ in vec_codes.get(c, [])) or "-"),
            ("evidence", overlay.get(c, ("", "", ""))[1] or "-"),
            ("note", overlay.get(c, ("", "", ""))[2] or "-"),
            # ★ 2026-10-18 刀2：名次来源分级的列**只能追加在末列**。
            #   踩过的坑：一开始把它插在 `name` 后面（索引 3）⇒ 按下标取列的消费者
            #   `.ida-mcp/_r132_aggregate.py`（`f = ln.split("\t")` 后取 f[2]/f[6]/f[7]）
            #   静默错列，采集账的 `our_stage` 列被写成 handler 地址，G9 的 C2 立刻报 12 条。
            #   ⇒ **台账列只追加，不插入**；要用新列的消费者一律改 DictReader。
            ("name_src", (name_src.get(c, ("", "-", ""))[1]
                          if (name and name_src.get(c, ("",))[0] == name) else
                          ("⚠名不符" if name and c in name_src else "-"))),
        ]))

    # ---------- 汇总 ----------
    by_stage = Counter(r["stage"] for r in rows)
    by_module = defaultdict(lambda: Counter())
    for r in rows:
        by_module[r["module"]][r["stage"]] += 1

    print(f"主档：sub_1404162C0 的 case 列表 —— {len(disp)} 个一级码（每次从伪码库重提取）")
    print(f"实现侧：src/*.cs 里出现的码常量 {len(src_codes)} 个 · 金标向量 {len(vectors)} 条")
    print()

    # ---------- 主档自洽性 ----------
    master_codes, families = load_master_rebuilt()
    if master_codes and master_codes != set(disp):
        die(f"重建主档与分发器提取不一致（{len(master_codes)} vs {len(disp)}）—— 先查清再跑")
    print("== 主档自洽性 ==")
    print(f"  一级码 {len(disp)}（两条独立方法一致：伪码 `case NLL:` 提取 · 按花括号深度的外层 switch）")
    if families:
        print(f"  ★ 其中**码族**（二级判别字节在 帧[3]）：{len(families)} 个")
        print("     子码最多的三个：", end="")
        top = sorted(families.items(), key=lambda kv: -len(kv[1]))[:3]
        print(" · ".join(f"0x{c:02X}({len(s)} 子码)" for c, s in top))
    mod_only = sorted(set(mod_of) - set(disp))
    disp_only = sorted(set(disp) - set(mod_of))
    if mod_only:
        # 逐个判：是不是某个码族的二级子码？
        explained, unresolved = [], []
        for c in mod_only:
            owners = [f for f, s in families.items() if c in s]
            (explained if owners else unresolved).append((c, owners))
        print(f"  ⚠ 模块表有、分发器 case 无（{len(mod_only)}）:")
        for c, owners in explained:
            print(f"      0x{c:02X}  ✅ 已解释 = 码族 " +
                  "/".join(f"0x{o:02X}" for o in owners) + " 的**二级子码**（帧[3]）")
        for c, _ in unresolved:
            print(f"      0x{c:02X}  ❌ 仍未解释 —— 非任何码族的子码")
        print("     ⇒ **把二级子码当成一级码**是 v3 提取的系统性缺陷（已知 04-07 另属死码/错位）。")
    print(f"  ℹ 分发器有、模块表无（{len(disp_only)}）: 无专属 handler 聚类（共享 handler 或小函数无线索）")
    print()

    print("== 状态阶梯（累加：显示每个码**达到的最高档**）==")
    for s in STAGES:
        print(f"  {s:<14} {by_stage.get(s, 0):>4}")

    known = sum(by_stage.get(s, 0) for s in STAGES[1:])
    named = sum(1 for r in rows if r["name"] not in ("-", ""))
    print()
    print(f"  有身份（≥L1）: {known}/136 = {known * 100 // 136}%")
    print(f"  ★ 有名字（name 非空）: {named}/136 —— 「有身份」≠「有名字」，"
          f"差 {known - named} 个是**靠模块命中充数**的（L2 门不看名字）")
    print(f"  注册（≥L4）  : {by_stage.get('L4 注册', 0) + by_stage.get('L5 实装', 0) + by_stage.get('L6 真机', 0)}/136")
    print(f"  实装（≥L5，**有端到端用例**）: {by_stage.get('L5 实装', 0) + by_stage.get('L6 真机', 0)}/136")
    print(f"  真机（L6）   : {by_stage.get('L6 真机', 0)}/136")

    # ---------- ★ 2026-10-18 刀1⑤：原版空实现（终态）----------
    print()
    print("== ★ 原版空实现（终态，不进待办）==")
    if noop:
        print(f"  {len(noop)} 个码：" + " ".join(f"0x{c:02X}" for c in sorted(noop)))
        for chain, term in noop_groups:
            print("    判据：case " + "/".join(str(c) for c in chain)
                  + f" … case {term} 连成**空标签链**，终点是裸 `return;`")
        print("    ⇒ 原版对这些码无 handler / 无回帧 / 无状态改动；")
        print("      我方正确行为 = 吞掉不回帧（SwallowedPacketProtocol），不是「未实装」")
    else:
        print("  未检出（分发器里没有空标签链）")

    # ---------- ★ 2026-10-18 刀1：口径体检（只报不改）----------
    print()
    print("== ★ 口径体检（只报不改 —— 改门要人判，别让工具自己拍板）==")

    print(f"  ④ handler 单一源：{len(HANDLER_OVERRIDE)} 个码的 handler 由主档改写"
          f"（分发器「case 体第一个 sub_」→ 主档值）")
    for c, a, b in HANDLER_OVERRIDE:
        print(f"      0x{c:02X}  {a or '(空)'} → {b or '(空 / 无专属 handler)'}")

    if CONTAINERS:
        print(f"  ① 容器码（多个不相干子系统混装，**拒绝给假名**）：{len(CONTAINERS)} 个")
        for c, n in sorted(CONTAINERS.items()):
            real_n = len(families.get(c, ())) or n
            print(f"      0x{c:02X}  子码 {real_n} 个 · 名字无共同前缀 ⇒ 名字留空是**正确**的，"
                  f"该由「按子码记进度」解决")
    # 主档 kind 列只认 `switch(a2[3])`；`switch(a2[4])` 的家族（0x7C）会被记成"单码"。
    miss_fam = []
    for c in sorted(disp):
        if c in families:
            continue
        body = _case_body(c)
        if body and re.search(r"switch \( [^)]*\[\s*[34]\s*\] \)", body):
            miss_fam.append(c)
    if miss_fam:
        print(f"  ① 主档记「单码」但分发器实为码族（帧[3]/[4] 有子 switch）：{len(miss_fam)} 个 → "
              + " ".join(f"0x{c:02X}" for c in miss_fam))
        print("      已知成因：主档重建只认 `a2[3]`；帧[4] 家族（0x7C 11 子码）会漏。本刀只报不改。")
    fam_named = sorted(c for c in (names or {}) if (names or {}).get(c, "").endswith("*"))
    if fam_named:
        print(f"  ① 族名（共同前缀 + `*`）：{len(fam_named)} 个 —— "
              + " ".join(f"0x{c:02X}={names[c]}" for c in fam_named))

    if name_src:
        tally = Counter(name_src[c][1] for c in disp if c in name_src)
        print("  ⑤ 名字分级（刀2 · 口径见 `.ida-mcp/_l0_gen_names.py` 头注）："
              + " · ".join(f"{k} {v}" for k, v in sorted(tally.items())))
        mismatch = [c for c in sorted(disp)
                    if c in name_src and name_src[c][0] not in ("", "-")
                    and name_src[c][0] != (names or {}).get(c)]
        if mismatch:
            print("      ⚠ 分级表与现行名字不一致（重跑 `_l0_gen_names.py`）："
                  + " ".join(f"0x{c:02X}" for c in mismatch))
        else:
            print("      ✓ 分级表与现行名字逐码一致")

    cand = {c: v for c, v in DROPPED_CONSTANTS.items() if c in disp}
    # 被丢的常量里混着**帧字段**（CgReplyHead=0xA0 / CgCreateSub=0x34），那正是白名单要挡的；
    # 这里先把"字段形态"的挑出来单列，剩下的才是值得人工复核的候选。
    FIELDISH = re.compile(r"^(Cg(Sub|Reply|Field)\w*|\w*(Marker|Len|Length|Head|Sub|Code|Count|Size|Flag|Index)$)")
    real, fieldish = {}, {}
    for c, syms in cand.items():
        for s in syms:
            short = s.split(".")[-1]
            (fieldish if FIELDISH.match(short) else real).setdefault(c, []).append(s)
    print(f"  ② 白名单：被丢弃的 `Cg*` 常量中，值落在 136 内的有 {len(cand)} 个码")
    print(f"      其中**帧字段形态** {len(fieldish)} 个码（CgSub*/CgReply*/…Sub/…Head —— 应继续忽略）")
    print(f"      值得人工复核的候选 {len(real)} 个码（确认后才加白名单，工具不自动认）")
    for c in sorted(real)[:24]:
        print(f"      0x{c:02X}  " + "  ".join(sorted(real[c])[:3])
              + ("  …" if len(real[c]) > 3 else ""))
    if len(real) > 24:
        print(f"      … 其余 {len(real) - 24} 个略")

    l5, gone = report_l5_bodies(integration_covered, names)
    if l5:
        hit, miss = l5
        print(f"  ③ L5 体检（粗筛）：{len(hit) + len(miss)} 条覆盖声明里，"
              f"方法体出现该码字面量 {len(hit)} 条 / 未见 {len(miss)} 条")
        if miss:
            print("      未见：" + " ".join(f"0x{c:02X}" for c in miss))
            print("      ⚠ 用例常用字节数组直接搬帧，本项**只报不降档** —— 先人判再改门")
    if gone:
        print(f"  ⚠ ③ 覆盖声明里的方法名在 IntegrationSelfTest.cs 找不到：{gone}")

    # ---------- ★ 客户端可达口径（2026-10-02 台账重基线新增）----------
    # 起因：136 个码是**内码**（原版分发器的 case），而客户端线上发的是 **wire 码**（经 sub_1401A4420 归一化）。
    # 二者不是同一个集合 —— 有内码没有 wire 源 ⇒ 原版那个 case 是死码，客户端永远送不到。
    print()
    print("== ★ 客户端可达口径（wire 域）==")
    if not client_inv:
        print("  ⚠ 未能从 src/ClientCodeRemap.cs 反解逆表 —— 本段跳过")
    else:
        unreach_in_disp = sorted(c for c in disp if c in client_unreachable)
        print(f"  客户端可达内码 : {len(disp) - len(unreach_in_disp)}/{len(disp)}"
              f"  （不可达 {len(unreach_in_disp)}：{' '.join(f'0x{c:02X}' for c in unreach_in_disp)}）")
        print(f"  条件支才可达   : {' '.join(f'0x{c:02X}' for c in sorted(client_cond_only)) or '无'}"
              "  （经 wire 0x6E 按子码分流）")
        rb = Counter(r["stage"] for r in rows
                     if int(r["internal_code"], 16) not in client_unreachable)
        for s in STAGES:
            print(f"    {s:<14} {rb.get(s, 0):>4}")
        # ★ 假可达检测：阶梯 ≥L4（声称已注册/已实装）却无 wire 源 ⇒ 客户端永远到不了
        fake = sorted(int(r["internal_code"], 16) for r in rows
                      if int(r["internal_code"], 16) in client_unreachable
                      and STAGES.index(r["stage"]) >= 4)
        if fake:
            print(f"  ⚠ **客户端不可达却登记 ≥L4（假可达）**：{' '.join(f'0x{c:02X}' for c in fake)}")
            print("     ⇒ 这些 handler 在本构建里是**死码**（原版 case 存在但客户端送不到）；"
                  "阶梯应回退或注明「不可达」。")
        else:
            print("  ✅ 无「客户端不可达却登记 ≥L4」的码")

    # ---------- ★ 假实装检测（常设项）----------
    print()
    print("== ★ 方向校验：源码里按 CG 注册、但 CG 分发器**无该 case** ==")
    if not mismatches:
        print("  ✅ 无 —— 所有已注册的 CG 码都在分发器 case 集里")
    else:
        for code, refs in mismatches:
            print(f"  ⚠ 0x{code:02X}  {'/'.join(refs)}")
        print(f"  ⇒ {len(mismatches)} 个码**从客户端不可达**。")
        print("     参照 2026-09-18 洗点教训：先查它在 **DG 分发器** 里有没有 case，")
        print("     有 ⇒ 方向写错了；没有 ⇒ 名字/码值可能有误。")

    if bad_overlay:
        print()
        print("  ⚠ overlay 里有证据文档不存在的行（已忽略，请修）：")
        for c, ev in bad_overlay:
            print(f"      {c} → {ev}")

    if bad_tests:
        print()
        print("  ⚠ overlay 声明的集成用例**方法不存在**（已忽略，请修 —— 不许虚报覆盖）：")
        for c, method in bad_tests:
            print(f"      {c} → {method}()")

    print()
    print("== 按模块（21 个功能簇）==")
    for mid in sorted(by_module):
        cnt = by_module[mid]
        total = sum(cnt.values())
        done = cnt.get("L5 实装", 0) + cnt.get("L6 真机", 0)
        reg = cnt.get("L4 注册", 0)
        nm = mod_names.get(int(mid[1:]), "-") if mid != "-" else "（未聚类）"
        print(f"  {mid:>4} {total:>3} 码  实装 {done:>2}  注册未实装 {reg:>2}   {nm[:40]}")

    if out_tsv:
        # ★ 路径解析修复（2026-09-21 梳理轮）：`--tsv docs/xxx.tsv` 里的相对路径
        #   此前按 **cwd** 解析，而回显行按 **ROOT** 解析 ⇒ 从仓库根跑时
        #   （根下恰好也有一个 `docs/`）会把台账**静默写到 `docs/` 而不是 `S21-GameServer/docs/`**，
        #   同时打印出「明细已写入：docs\xxx.tsv」这句看起来完全正常的话。
        #   实测踩到过一次。现改为：相对路径一律按 **GS**（S21-GameServer/）解析，
        #   回显统一用相对 ROOT 的路径 ⇒ 文档里那句 `--tsv docs/gs_coverage_ledger.tsv`
        #   在任何 cwd 下都落到同一个文件。
        if not os.path.isabs(out_tsv):
            out_tsv = os.path.join(GS, out_tsv)
        with open(out_tsv, "w", encoding="utf-8", newline="") as fh:
            w = csv.DictWriter(fh, fieldnames=list(rows[0].keys()), delimiter="\t")
            w.writeheader()
            w.writerows(rows)
        print()
        # ⚠ 回显不能用 os.path.relpath(out_tsv, ROOT)：--tsv 可能落在与仓库
        #   不同的盘上（preflight 的 G5 就把临时台账生成在 %TEMP%，通常在 C:），
        #   而 relpath/commonpath 跨盘都会抛 ValueError（2026-09-24 换机到 D:\ 后实测抓到）。
        #   同盘时按 ROOT 取相对路径；跨盘时退化为绝对路径本身。
        try:
            print(f"明细已写入：{os.path.relpath(out_tsv, ROOT)}")
        except ValueError:
            print(f"明细已写入：{os.path.abspath(out_tsv)}")

    print()
    print("GS-GAP-RECONCILE OK")


if __name__ == "__main__":
    main()
