"""生成 GS 数据面缺口机读登记：S21-GameServer/docs/gs_data_plane_gap.tsv

输入：
  .tmp_data_gap/master_table.tsv            —— 原版侧（键面/串命中/装载器/原版是否有件）
  S21-GameServer/Data/GameServerInfo - Path.dat —— 231 键的键面原文
  本脚本里的 OUR_* 三张表                   —— 我们侧（配置键 / 加载器 / 消费态），逐条现证

口径：our_state 只认「谁真的 File.* 打开 → 表建到哪 → 哪个协议/数值点读它」三段链。
"""
import csv
import os

ROOT = r"E:/MU单机/S20S21服务端逆向"
MASTER = os.path.join(ROOT, ".tmp_data_gap", "master_table.tsv")
OUR_DATA = os.path.join(ROOT, "S21-GameServer", "Data")
OUT = os.path.join(ROOT, "S21-GameServer", "docs", "gs_data_plane_gap.tsv")

# 走原版 Path.dat 键面解析的四支（ResolvePathInfo 调用点：GameServerHost.cs:473/475/480、Monsters.cs:26）
PATH_KEY_USED = {"Quest", "QuestObjective", "QuestReward", "MapManager"}
PATH_KEY_USED.update({"EventItemBagManager", "EventItemBag"})

# 2026-10-28 execution update: keep P0 open for Ex/Set/Socket/SpecialValue.
PARTIALLY_WIRED = {
    key: ("PathInfo:" + key, "EventItemBagTable.Load / EventItemBagXmlLoader.Load",
          "GameServerHost.TrySettleEventBagByMonsterClass -> EventItemBagRoll.RollOne -> ItemSerialRequests.TryBeginBatch")
    for key in ("EventItemBagManager", "EventItemBag")
}
EVENT_BAG_NOTE = "2026-10-28: classic MonsterClass袋消费已接; DropType15/多件串行取号/地面Zen; Ex/Set/Socket/特殊物品构造与SpecialValue/Gremory仍缺; P0保留"

# ①已接：Path.dat 键 → (我们的配置键, 加载器, 消费点)
WIRED = {
    "Effect": ("EffectDataPath", "EffectTable.cs:92", "GameServerHost.cs:3450 CG BF20 开关"),
    "MapManager": ("Path.dat 键 MapManager", "MonsterRewardMapRates.cs:30", "ItemSerial.cs:66 / RewardPlan.cs:42 / MonsterRewards.cs:125"),
    "Quest": ("Path.dat 键 Quest", "QuestTable.cs:106", "GameServerHost.cs:1730 CG 0xA2/wire 0xB3"),
    "QuestObjective": ("Path.dat 键 QuestObjective", "QuestObjectiveTable.cs:118", "GameServerHost.cs:1747/1772 + MonsterRewards.cs:89"),
    "QuestReward": ("Path.dat 键 QuestReward", "QuestRewardTable.cs:131", "GameServerHost.cs:1783 -> QuestProtocol.cs:684"),
    "CustomJewel": ("CustomJewelPath", "CustomJewelTable.cs:100", "GameServerHost.cs:3921 CG 0x26 兜底链"),
    "CharacterCreationLimit": ("CharacterCreationLimitPath", "CharacterCreationLimitTable.cs:47", "CharacterListProtocol.cs:187 列表回帧[11]"),
    "Item": ("ItemDataPath", "ItemTable.cs:405", "GameServerHost.cs:3921/4233 + LuaCalcHostApi.cs:412"),
    "ItemValue": ("ItemValueDataPath", "ItemValueTable.cs:94", "GameServerHost.cs:4233/4257 0x34 修理计价"),
    "ItemOptionRate": ("ItemOptionRateDataPath", "ItemDropTables.cs:77", "GameServerHost.ItemSerial.cs:78 掉落掷点"),
    "SetItemType": ("SetItemTypeDataPath", "ItemSetTypeTable.cs:71", "ItemDurability.cs:605 <- InventoryLedger.cs:96"),
    "MuunInfo": ("MuunInfoDataPath", "MuunInfoTable.cs:218", "CharacterSaveProtocol.cs:265/319 rec[260]"),
    "Skill": ("SkillDataPath", "SkillTableXmlLoader.cs:506", "CharacterRecalc.cs:346 / GameObject.cs:236"),
    "MasterSkillTree": ("MasterSkillTreeDataPath", "SkillTableXmlLoader.cs:506", "大师技能树面"),
    "Formula": ("FormulaDataPath", "FormulaTable.cs:124", "LuaCalcHostApi 公式族 + Enhance 两支"),
    "EnhanceSkillTree": ("EnhanceSkillTreeDataPath", "EnhanceSkillTreeXmlLoader.cs:82", "EnhanceSkillPassiveProtocol.cs:343"),
    "EnhanceSkillTreePassive": ("EnhanceSkillTreePassiveDataPath", "EnhanceSkillTreePassiveXmlLoader.cs:79", "同协议 SubPassiveLevelUp/StatsConfirm"),
    "Gate": ("GateDataPath", "TeleportTables.cs:425", "TeleportProtocol.cs:238/560 / MapMoveEngine.cs:355"),
    "Move": ("MoveDataPath", "TeleportTables.cs:301", "TeleportProtocol.cs:227 / LuaCalcHostApi.cs:1574"),
    "MapAttribute": ("MapAttributeDataPath", "MapCollisionTables.cs:381", "GameServerHost.cs:1516/5793 / MapMoveEngine.cs:311"),
    "Monster": ("MonsterDataPath", "MonsterSpawnData.cs:31", "MonsterWorld Tick/TickAi"),
    "MonsterSetBaseParce": ("MonsterSetBaseDataDirectory", "MonsterSpawnDirectory.cs:58", "MonsterWorld 刷点（仅 4 图）"),
    "GameMaster": ("GameMasterDataPath", "ChatProtocol.cs:63", "GameServerHost.Chat.cs:123 GM 命令派发"),
    "LangManagerParce": ("LanguageDataPath", "ChatProtocol.cs:68", "只取 <Command> 段（<Message> 未取）"),
    "LuaCharacter": ("（根=BaseDir/Data/Scripts）", "LuaInterpreter.cs:970", "LuaBridgeHost.cs:496 等"),
    "LuaScript": ("（根=BaseDir/Data/Scripts）", "LuaInterpreter.cs:970", "只喂 Define+ScriptMain 链（19/69 件）"),
}

# ②接而未消费：装载成功、表建好，但没有生产消费点
LOADED_NOT_CONSUMED = {
    "EnhanceSkillTreeMagicField": ("MagicFieldDataPath", "MagicFieldXmlLoader.cs:150", "GameObjectSkillTables.cs:612/618 零生产调用（仅 SelfTest.cs:3808）"),
    "LuaSkill": ("（根=BaseDir/Data/Scripts）", "件在位", "SkillDamageCalc.lua 从未进解释器"),
}

# 原版包缺件 / 键面不读 / 槽无消费者以外的「我们其实读了但键名不同」修正
PRIORITY = [
    ("EventItemBag", "P0", "活动发奖统一出口（卡 7 个活动 roll/领奖；原版按目录扫描+Manager 登记下标）"),
    ("MonsterAI", "P0", "怪物索敌/追击/放技/编队整面"),
    ("MonsterSkill", "P0", "怪物技能面"),
    ("EliteMonster", "P0", "精英怪"),
    ("BackSpining", "P0", "怪物反击"),
    ("MonsterManager", "P0", "怪物总表"),
    ("Event", "P1", "活动时刻表与状态机常量（现恒 Closed / 纯日志）"),

    ("HackPacketCheck", "P1", "反外挂配置件（原版 sub_14043D6A0 硬编码读）"),
    ("MagicSystem", "P1", "反外挂魔法系统配置"),
    ("ShopManager", "P1", "NPC 商店列表/购买 0x2B"),
    ("RuudShop", "P1", "鲁德商店"),
    ("ExperienceTable", "P1", "升级经验曲线（无替代实现）"),
    ("ResetTable", "P1", "转生/重置曲线"),
    ("DefaultClassInfo", "P1", "建角初始属性"),
    ("CharacterSkillInit", "P1", "建角初始技能"),
    ("StatsSpecialize", "P1", "属性专精"),
    ("PkSystem", "P1", "PK 惩罚与仓库减免"),
    ("MuHelperPlus", "P1", "协议已接、数据未接的典型"),
    ("CashShop", "P2", "GS 商城面为零（DS 已实装无生产者）"),
    ("Socket", "P2", "物品镶嵌面"),
    ("Pentagram", "P2", "五芒星面"),
    ("Harmony", "P2", "和谐面"),
    ("Mastery", "P2", "掌握面"),
    ("380", "P2", "380 物品面"),
    ("SetItemOption", "P2", "套装选项面"),
    ("Wing", "P2", "翅膀属性/核心/兑换面"),
    ("Guardian", "P2", "守护者面"),
    ("Artifact", "P2", "神器面"),
    ("QuestGuide", "P2", "任务指引族"),
    ("MUQuest", "P2", "MU 任务族"),
    ("Quest4", "P2", "第四任务族"),
    ("QuestWorld", "P2", "世界任务族"),
    ("Custom", "P2", "Custom 运营面（除 CustomJewel）"),
    ("Notice", "P3", "公告文本"),
    ("Filter", "P3", "脏词过滤"),
    ("MapServerInfo", "P3", "已被 ini MapServerRoutes 替代（语义不等价）"),
    ("MiniMap", "P3", "小地图"),
    ("InstanceSystem", "P3", "副本实例"),
    ("ScoreBoard", "P3", "排行榜"),
    ("Mining", "P3", "挖矿"),
    ("HuntingRecord", "P3", "战绩"),
    ("FreeChannelSwitch", "P3", "自由频道切换（代码自陈本轮不部署）"),
    ("MoveSummon", "P3", "召唤移动（代码自陈本轮不部署）"),
    ("SkillRequire", "P3", "技能需求门"),
    ("SkillDamageReduction", "P3", "减伤族（MitigationEnabled=false）"),
    ("AbilityEnhancementCore", "P3", "能力核心族"),
    ("Muun", "P2", "Muun 选项/兑换面（MuunInfo 已接）"),
    ("MonsterSoul", "P2", "怪物魂转换（GS 侧）"),
]

# 未逐件判级时按域兜底（物品/角色/任务面本身是既有玩法的扩展位，不是地基）
DOMAIN_FALLBACK = {
    "物品 Item": "P2", "活动 Event": "P1", "Custom 扩展": "P2", "技能 Skill": "P3",
    "怪物 Monster": "P0", "角色 Character": "P2", "任务 Quest": "P2", "地图移动 Move": "P3",
    "杂项 Util": "P1", "商店 Shop": "P1", "Lua 脚本": "P2", "文本 Lang": "P3",
    "根目录 Common": "P3", "反外挂": "P1",
}

DIR_KEYS = {'LangManagerParce', 'MonsterSetBaseParce', 'ShopManagerParce',
            'LuaDefine', 'LuaDefineQuest', 'LuaScriptParce', 'EventItemBag',
            'AbilityEnhancementCore', 'ArtifactSystemFiles', 'MonsterDropManager'}
NEVER_READ = {'Player', 'CustomMount', 'Crywolf', 'MuCastleData',
              'MonsterSetBase', 'MonsterSetBaseCS', 'PcPoint'}

# 本轮 slot 指纹：原 READER-ONLY 键里，哪些其实有消费者（与 domain_stats.py 同源）
HAS_CONSUMER = set()
for line in open(os.path.join(ROOT, ".tmp_data_gap", "reader_only_consumers.txt"), encoding="utf8"):
    parts = line.split("slot=")
    if len(parts) < 2 or "NO-CONSUMER" in parts[1]:
        continue
    if "consumers=" in parts[1]:
        HAS_CONSUMER.add(parts[0].strip())


def orig_state(loader, key):
    """返回原版侧判决：装载 / 目录句柄 / 槽无消费者 / GS不读 / 原版无件。"""
    if loader.startswith("ORPH:") and "0x140440320" in loader and "0x14043" not in loader.replace("0x140440320", ""):
        loader = "READER-ONLY"
    real_loader = loader != "READER-ONLY" or key in HAS_CONSUMER
    if key in NEVER_READ:
        return "GS不读(客户端/CS件)"
    if real_loader:
        return "原版有装载"
    if key in DIR_KEYS:
        return "原版目录句柄(扫描)"
    return "原版槽无消费者"


def domain_of(key, rel):
    top = rel.replace("\\", "/").split("/")[0]
    m = {"Character": "角色 Character", "Custom": "Custom 扩展", "Event": "活动 Event",
         "Item": "物品 Item", "Monster": "怪物 Monster", "Move": "地图移动 Move",
         "Quest": "任务 Quest", "QuestWorld": "任务 Quest", "MuQuest": "任务 Quest",
         "QuestGuide": "任务 Quest", "Shop": "商店 Shop", "ShopRuud": "商店 Shop",
         "Skill": "技能 Skill", "Util": "杂项 Util", "Scripts": "Lua 脚本",
         "Lang": "文本 Lang", "CashShop": "商店 Shop", "EventItemBag": "活动 Event",
         "Hack": "反外挂", "Terrain": "地图碰撞", "Muun - Settings": "物品 Item",
         "MonsterSoulConverter": "怪物 Monster", "MuQuest ": "任务 Quest"}
    if top in m:
        return m[top]
    if key == "EventItemBagManager":
        return "活动 Event"
    if key in ("LuaSkill", "LuaCharacter", "LuaScript", "LuaDefine", "LuaScriptParce", "LuaDefineQuest"):
        return "Lua 脚本"
    return "根目录 Common"


def norm(rel):
    r = rel.replace("\\", "/")
    while "//" in r:
        r = r.replace("//", "/")
    while r.startswith("./"):
        r = r[2:]
    return r.strip('"')


rows = []
import io
_raw = open(MASTER, "rb").read()
if _raw[:3] == b"\xef\xbb\xbf":
    _raw = _raw[3:]
with io.StringIO(_raw.decode("utf8", "ignore"), newline="") as fh:
    for m in csv.DictReader(fh, delimiter="\t"):
        key, rel = m["key"], norm(m["file"])
        loader = m["loader"] or "-"
        in_keyface, strhit, origfile = m["in_keyface"], m["strhit"], m["origfile"]
        dom = domain_of(key, rel)
        ostate = orig_state(loader, key)
        our_deployed = "Y" if os.path.exists(os.path.join(OUR_DATA, rel.replace("/", os.sep))) else "-"
        if key in PARTIALLY_WIRED:
            cfg, ldr, cons = PARTIALLY_WIRED[key]
            state = "部分接线"
        elif key in WIRED:
            cfg, ldr, cons = WIRED[key]
            state = "①已接"
        elif key in LOADED_NOT_CONSUMED:
            cfg, ldr, cons = LOADED_NOT_CONSUMED[key]
            state = "②接而未消费"
        elif m["origfile"] != "Y":
            cfg, ldr, cons, state = "-", "-", "-", "原版亦无件(静默)"
        elif ostate == "GS不读(客户端/CS件)":
            cfg, ldr, cons, state = "-", "-", "-", "GS不读(客户端/CS件)"
        elif ostate == "原版槽无消费者":
            cfg, ldr, cons, state = "-", "-", "-", "原版槽无消费者"
        else:
            cfg, ldr, cons, state = "-", "-", "-", "未接"
        prio, note = "", ""
        low = (key + " " + rel).lower()
        for token, p, n in PRIORITY:
            if token.lower() in low:
                prio, note = p, n
                break
        if key in PARTIALLY_WIRED:
            prio, note = "P0", EVENT_BAG_NOTE
        if not prio and state in ("未接", "②接而未消费"):
            prio = DOMAIN_FALLBACK.get(dom, "P3")
            note = "按域兜底判级（未逐件复核）"
        if state in ("①已接", "②接而未消费"):
            prio = prio or "-"
        rows.append({
            "key": key, "rel_path": rel, "domain": dom,
            "orig_loader": loader, "orig_state": ostate,
            "orig_in_keyface": in_keyface, "orig_str_hit": strhit,
            "orig_file_present": origfile, "our_file_deployed": our_deployed,
            "our_state": state, "our_config_key": cfg, "our_loader": ldr,
            "our_consumer": cons, "gap_priority": prio, "gap_note": note,
        })

cols = ["key", "rel_path", "domain", "orig_loader", "orig_state", "orig_in_keyface",
        "orig_str_hit", "orig_file_present", "our_file_deployed", "our_state",
        "our_config_key", "our_loader", "our_consumer", "gap_priority", "gap_note"]
with open(OUT, "w", encoding="utf8", newline="") as fh:
    w = csv.DictWriter(fh, fieldnames=cols, delimiter="\t", lineterminator="\n")
    w.writeheader()
    w.writerows(rows)

# 统计（同时写 UTF-8 文件，避免控制台码页打飞）
from collections import Counter

LOADED = ("原版有装载", "原版目录句柄(扫描)")
lines = [f"写出 {OUT} 行数={len(rows)}", ""]
c = Counter(r["our_state"] for r in rows)
lines.append("── 我们侧状态分布 ──")
for k, v in sorted(c.items(), key=lambda x: -x[1]):
    lines.append(f"  {k:<24} {v}")
lines.append("")
lines.append(f"{'域':<18}{'键数':>6}{'原版装载':>10}{'装载且有件':>12}{'我们①':>7}{'我们②':>7}{'缺口':>7}")
doms = {}
for r in rows:
    o = doms.setdefault(r["domain"], [0, 0, 0, 0, 0])
    o[0] += 1
    if r["orig_state"] in LOADED:
        o[1] += 1
        if r["orig_file_present"] == "Y":
            o[2] += 1
    if r["our_state"] == "①已接":
        o[3] += 1
    if r["our_state"] == "②接而未消费":
        o[4] += 1
tot = [0, 0, 0, 0, 0]
for k, v in sorted(doms.items(), key=lambda x: -x[1][2]):
    lines.append(f"{k:<18}{v[0]:>6}{v[1]:>10}{v[2]:>12}{v[3]:>7}{v[4]:>7}{v[2]-v[3]-v[4]:>7}")
    tot = [tot[i] + v[i] for i in range(5)]
lines.append(f"{'TOTAL':<18}{tot[0]:>6}{tot[1]:>10}{tot[2]:>12}{tot[3]:>7}{tot[4]:>7}{tot[2]-tot[3]-tot[4]:>7}")
text = "\n".join(lines) + "\n"
with open(os.path.join(ROOT, ".tmp_data_gap", "register_stats.txt"), "w", encoding="utf8") as fh:
    fh.write(text)
print(text.encode("utf8", "replace").decode("utf8", "replace"))
