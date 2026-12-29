# -*- coding: utf-8 -*-
import csv, collections
rows = list(csv.DictReader(open('master_table.tsv', encoding='utf-8'), delimiter='\t'))

def domain(k, f):
    p = f.replace('\\\\', '/').replace('\\', '/')
    top = p.split('/')[0]
    m = {'Character': '角色/Character', 'Custom': 'Custom 扩展', 'Event': '活动 Event',
         'Item': '物品 Item', 'Monster': '怪物 Monster', 'Move': '地图移动 Move',
         'Quest': '任务 Quest', 'QuestWorld': '任务 Quest', 'MuQuest': '任务 Quest',
         'QuestGuide': '任务 Quest', 'Shop': '商店 Shop', 'ShopRuud': '商店 Shop',
         'Skill': '技能 Skill', 'Util': '杂项 Util', 'Scripts': 'Lua 脚本',
         'Lang': '文本 Lang', 'CashShop': '商店 Shop', 'EventItemBag': '活动 Event'}
    if top in m:
        return m[top]
    if k == 'EventItemBagManager':
        return '活动 Event'
    if k in ('LuaSkill', 'LuaCharacter', 'LuaScript', 'LuaDefine', 'LuaScriptParce', 'LuaDefineQuest'):
        return 'Lua 脚本'
    return '根目录 Common'

# slot-read-only keys (目录句柄键, traversal uses baked globals instead)
DIR_KEYS = {'LangManagerParce', 'MonsterSetBaseParce', 'ShopManagerParce',
            'LuaDefine', 'LuaDefineQuest', 'LuaScriptParce', 'EventItemBag',
            'AbilityEnhancementCore', 'ArtifactSystemFiles', 'MonsterDropManager'}

# this-session slot-fingerprint results for former READER-ONLY keys
newc = {}
for line in open('reader_only_consumers.txt', encoding='utf-8'):
    mm = line.split('slot=')
    if len(mm) < 2:
        continue
    key = mm[0].strip()
    rest = mm[1]
    if 'NO-CONSUMER' in rest:
        newc[key] = []
    elif 'consumers=' in rest:
        newc[key] = ['x']

dom = collections.defaultdict(collections.Counter)
for r in rows:
    d = domain(r['key'], r['file'])
    dom[d]['total'] += 1
    loader = r['loader']
    if loader.startswith('ORPH:') and '0x140440320' in loader and '0x14043' not in loader.replace('0x140440320', ''):
        loader = 'READER-ONLY'
    real_loader = loader not in ('READER-ONLY',) or newc.get(r['key'])
    if r['origfile'] == '-':
        dom[d]['nofile'] += 1
    elif r['key'] in ('Player', 'CustomMount', 'Crywolf', 'MuCastleData',
                      'MonsterSetBase', 'MonsterSetBaseCS', 'PcPoint'):
        dom[d]['never_read'] += 1
    elif real_loader:
        dom[d]['loaded'] += 1
    elif r['key'] in DIR_KEYS:
        dom[d]['dirhandle'] += 1
    else:
        dom[d]['noconsumer'] += 1

order = sorted(dom.items(), key=lambda x: -x[1]['total'])
tot = collections.Counter()
lines = []
hdr = ('域', '键数', '启动装载', '目录句柄', '槽无消费者', '文件缺失', '键根本没被读')
fmt = '{:<14}{:>6}{:>8}{:>8}{:>10}{:>8}{:>12}'
lines.append(fmt.format(*hdr))
for d, c in order:
    lines.append(fmt.format(d, c['total'], c['loaded'], c['dirhandle'], c['noconsumer'], c['nofile'], c['never_read']))
    for kk in ('total', 'loaded', 'dirhandle', 'noconsumer', 'nofile', 'never_read'):
        tot[kk] += c[kk]
lines.append(fmt.format('TOTAL', tot['total'], tot['loaded'], tot['dirhandle'], tot['noconsumer'], tot['nofile'], tot['never_read']))
out = '\n'.join(lines)
open('domain_stats.txt', 'w', encoding='utf-8').write(out + '\n')
print(out)
