# -*- coding: utf-8 -*-
import glob, os, sys

root = sys.argv[1] if len(sys.argv) > 1 else '.'
text = ''
files = []
for f in glob.glob(os.path.join(root, '**', '*.cs'), recursive=True):
    p = os.path.normpath(f)
    if os.sep + 'obj' + os.sep in p or os.sep + 'bin' + os.sep in p:
        continue
    files.append(p)
    text += open(p, encoding='utf-8-sig', errors='ignore').read().lower()

duties = {
'角色列表': ['characterlist', 'accountcharacter'],
'角色创建': ['createcharacter', 'charactercreate'],
'角色删除': ['deletecharacter', 'characterdelete'],
'角色信息存': ['characterinfo', 'charactersave'],
'仓库': ['warehouse'],
'物品序列号': ['itemserial'],
'宠物道具': ['petitem'],
'选项数据': ['optiondata'],
'城堡攻城': ['castlesiege', 'wz_cs_'],
'冰风谷': ['crywolf', 'wz_cw_'],
'阿卡战争': ['wz_arcabattle', 'arcabattle'],
'阿刻戎': ['acheron'],
'混沌城堡': ['chaoscastle'],
'恶魔广场': ['devilsquare'],
'血色城堡': ['bloodcastle'],
'幻影寺院': ['illusiontemple'],
'事件芯片': ['eventchip'],
'事件宝石': ['eventstone'],
'幸运币': ['luckycoin'],
'幸运道具': ['luckyitem'],
'商城': ['cashshop'],
'游戏内商城点': ['ishop', 'wcoin'],
'个人商店': ['personalshop', 'pshop'],
'格雷莫里': ['gremorycase'],
'五角星': ['pentagram'],
'精灵': ['muun'],
'活动仓库': ['eventinventory'],
'迷宫': ['labyrinth'],
'狩猎记录': ['huntingrecord'],
'炸弹狩猎': ['bombhunt'],
'公会匹配': ['guildmatching'],
'组队匹配': ['partymatching'],
'gens': ['gens_rank', 'genssystem'],
'助手': ['helperdata', 'muhelperplus', 'leothehelper'],
'圣诞': ['santaclaus'],
'离线': ['offlinehelper', 'offlinemode', 'offlinedata'],
'改名': ['renamecharacter', 'wz_renamecharacter'],
'重置': ['resetinfo', 'wz_getresetinfo'],
'封号禁言': ['banchat', 'banpost', 'banmac', 'accountlockout'],
'论坛公告': ['multipost', 'globalnotice', 'globalpost'],
'找回': ['restoreitem', 'restoreinven', 'restoreoffline'],
'屏蔽聊天': ['blockchat'],
'sns': ['snsdata'],
'物品追踪': ['itemtracking'],
'创造卡': ['creationcard'],
'大师技能树': ['masterskilltree'],
'4代大师': ['masterskilltree_4th'],
'任务击杀': ['questkillcount'],
'任务世界': ['questworld'],
'期限buff': ['periodbuff'],
'期限道具': ['perioditem'],
'回购': ['rebuy'],
'ubf': ['ubf'],
'采矿': ['minesystem'],
'安全锁': ['seclock'],
'怪物计数': ['monstercount', 'monstercnt'],
'击杀数': ['totalpkcount', 'playerkiller'],
'跨服转移': ['moveotherserver'],
'全局喊话': ['globalwhisper'],
'角色连接': ['connectcharacter'],
'战争日志': ['guildwarlog'],
'公会buff': ['guildperiodbuff', 'guildmemberbuff'],
'战斗通行证': ['battlepass'],
'神器': ['artifact'],
'精灵灵魂': ['monstersoul'],
'翅膀核心': ['wingcore'],
'翅膀交换': ['wingexchange'],
'广告': ['muads'],
'dngpvp': ['dngpvp'],
'wosspvp': ['wosspvp'],
'收藏传送': ['favoritewarp'],
'进化怪': ['evolutionmonster'],
'20周年': ['anniversary'],
'物品补偿': ['itemcompensation'],
'网页银行': ['webbank'],
'穆鲁米': ['murummy'],
'玩时事件': ['playtimeevent'],
'事件入场限制': ['evententrylimit'],
'死亡记录': ['deathrecords'],
'死亡经验恢复': ['deathexprecovery'],
'鲁德': ['ruudmoney'],
'battlecore': ['battlecore'],
'itl联赛': ['illusiontempleleague'],
'自定义奖励': ['customreward'],
}

print('files=', len(files))
zero = [k for k, ws in duties.items() if sum(text.count(w) for w in ws) == 0]
print('ZERO-HIT:', zero)
for k, ws in duties.items():
    hits = sum(text.count(w) for w in ws)
    if 0 < hits < 3:
        print('LOW:', k, hits)
