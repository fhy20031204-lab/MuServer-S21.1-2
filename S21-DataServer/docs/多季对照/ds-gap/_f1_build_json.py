# -*- coding: utf-8 -*-
"""Build DS-F1-结果.json from the F1 audit verdict table (2026-10-24)."""
import json

I = []
def a(h, s, f, c, fl, d, v, g, e, o, e2=None):
    if e2:
        e = e + " | " + e2
    I.append(dict(head=h, sub=s, original_func=f, our_class=c, frame_len=fl,
                  direction=d, verdict=v, gap=g, evidence=e, observed=o, seasons=""))

# ---------------- 0x80 攻城 ----------------
a("0x80","0x00","sub_140017250+case内联","CSiegeCastleTotalInfoHandler","64B 恒回(0x00800000)","读(EXEC)+回帧","一致","",
  "IDA case L3998-4022: [12..15]=result,[16..17]回显,[18..63]=13列结构(46B 拷贝,[37..39]栈残留);sub_140017250 13列 SYEAR..OWNER_GUILD/FIRST_CREATE(截16位);主侧 CSiege80Handlers.cs:345-468 逐列对","False")
a("0x80","0x01","sub_140024BA0","CSiegeOwnerGuildMasterHandler","44B(0x00800001)","写(EXEC)+回帧","一致","",
  "原 44B:[12..15]=result,[16..17]/[20..23]回显,辅助 140017A80 写[24..31]=OwnerGuild 8B/[32..41]=Master 10B;主侧 CSiege80Handlers2.cs:56-137","False")
a("0x80","0x03","sub_140024C20","CSiegeNpcBuyHandler","36B(0x00800003)","写(EXEC 10参)+回帧","一致","",
  "原 36B [12..15]=result,[20..23]=req0C,[24..27]=req10,[28..31]=req14,[32..35]=req2C;10参 u16@10,i32@10/14/18/1C/20/24,u8@28/29/2A;主侧 CSiege80Handlers.cs:15-45 逐字对","False")
a("0x80","0x04","sub_140024E50","CSiegeNpcRepairHandler","44B(0x00800004)","写(EXEC)+回帧","一致","",
  "原 [12..15]=result,回显20..31,40..43=req18,[32..35]=NPC_MAXHP,[36..39]=NPC_HP(sub_140017D10 实证);主侧 CSiege80Handlers2.cs:144-183","False")
a("0x80","0x05","sub_140024F00","CSiegeNpcUpgradeHandler","44B(0x00800005)","写(EXEC 5参)+回帧","一致","",
  "原 [12..15]=result(0/1 特殊语义),回显[20..43]六 dword;5参 u16@10+i32@10..20;主侧 CSiege80Handlers.cs:54-88 ResolveResult 同构","False")
a("0x80","0x06","sub_140025120","CSiegeCastleTaxInfoHandler","48B(0x00800006)","读(EXEC)+回帧","一致","",
  "原 [12..15]=result(成功即1),sub_140017FA0 写[24..31]=MONEY i64,[32..35]=TAX_RATE_CHAOS,[36..39]=STORE,[40..43]=HUNT;主侧 CSiege80Handlers2.cs:191-227","False")
a("0x80","0x07","sub_140018280+case内联","CSiegeTaxRateHandler","32B(0x00800007)","写(EXEC 3参)+回帧","一致","",
  "IDA case L4038-4060: [16..17]回显,[20..23]=req0C,辅助写[24..27]=TaxKind/[28..31]=TaxRate;S13 CastleDBSet.cpp:222 同名 SP 3参序同;主侧 CSiege80Handlers.cs:104-153","False")
a("0x80","0x08","sub_1400251A0","CSiegeModifyMoney2Handler","40B(0x00800008)","写(EXEC)+回帧","一致","",
  "原 [12..15]=0 恒,回显[20..27],[32..39]=MONEY(sub_140018510);主侧 CSiege80Handlers2.cs:233-262([32..39]失败清0=原版栈残留→合规漂移)","False")
a("0x80","0x09","sub_140025260","CSiegeScheduleHandler","32B(0x00800009)","写(EXEC 日期串)+回帧","一致","",
  "原 32B:[12..15]=result(SP列/无行-1/失败栈残留→0),[16..31]=日程回显逐字节;主侧 CSiege80Handlers.cs:164-190","False")
a("0x80","0x0a","sub_1400254B0","CSiegeGuildMarkRegInfoHandler","40B(0x0080000A)","读(EXEC)+回帧","一致","",
  "原 sub_140018700: 名字[24..31]先写(无行也写),[32..35]=REG_MARKS,[36]=IS_GIVEUP(bool),[37]=SEQ_NUM;result 0/1/2;主侧 CSiege80Handlers2.cs:271-332 全对","False")
a("0x80","0x0b","sub_140025560","CSiegeModifySiegeEndHandler","24B(0x0080000B)","写(EXEC 2参)+回帧","一致","",
  "原 24B [12..15]=result,[16..17]回显;EXEC WZ_CS_ModifySiegeEnd(u16@10,i32@0C);主侧 CSiege80Handlers.cs:197-211","False")
a("0x80","0x0c","sub_140025710","CSiegeModifyOwnerHandler","32B(0x0080000C)","写(EXEC)+回帧","一致","",
  "原 [20..23]=req0C,[24..31]=名字(1400189D0);名字黑名单门(0x8500000000 掩码)主侧复刻;CSiege80Handlers2.cs:339-364","False")
a("0x80","0x0d","sub_1400257A0","CSiegeRegAttackGuildHandler","32B(0x0080000D)","写(EXEC)+回帧","一致","",
  "原 32B [12..15]=result,[20..23]=req0C;主侧 CSiege80Handlers2.cs:371-392","False")
a("0x80","0x0e","sub_140025840","CSiegeResetCastleSiegeHandler","20B(0x0080000E)","写(EXEC)+回帧","一致","",
  "原 20B [12..15]=result(QueryResult);主侧 CSiege80Handlers.cs:219-228","False")
a("0x80","0x0f","sub_1400259F0","CSiegeBroadcastHandler","140B(0x0080000F)","纯中继广播","一致(低危备注)",
  "原版广播含槽位状态过滤(DAT_142E71C08[slot]<0x14 且 …!=0)不可辨识,主侧广播全部已注册 GS",
  "原 140B [10..139]=req[10..139] 原样回显广播;主侧 CSiege80Handlers.cs:614-651 同构(偏差已在类注释申报)","False")
a("0x80","0x10","sub_140025AD0","CSiegeNpcMarkHandler","40B(0x00800010)","写(EXEC)+回帧","一致","",
  "原 [12..15]=result,回显[20..23]/[32..35]=req18,sub_140018D60: 名字[24..31](取行才写)+[36..39]=REG_MARKS;主侧 CSiege80Handlers.cs:490-562","False")
a("0x80","0x11","sub_140025B80","CSiegeGuildMarkResetHandler","36B(0x00800011)","写(EXEC)+回帧","一致","",
  "原 [24..31]=名字(恒写),[32..35]=DEL_MARKS(140018F90);主侧 CSiege80Handlers2.cs:399-427","False")
a("0x80","0x12","sub_140025C10","CSiegeGuildGiveUpHandler","40B(0x00800012)","写(EXEC 3参)+回帧","有差","P2-1",
  "主侧缺 [36..39]=DEL_MARKS:原版辅助 sub_1400191c0 写 [0x18..0x1F]=名字,[0x20..0x23]=req[24..27],[0x24..0x27]=DEL_MARKS 三段,主侧 FillFromRow 只写前两段(CSiege80Handlers2.cs:460-470)",
  "CSiege80Handlers2.cs:437-471 vs ds_all_functions.c FUN_1400191c0(cols DEL_MARKS, 写+0x24)","False")
a("0x80","0x16","sub_140025CB0","CSiegeNpcRemoveHandler","28B(0x00800016)","写(EXEC 3参)+回帧","一致","",
  "原 28B [12..15]=result,[20..27]回显;主侧 CSiege80Handlers.cs:235-256","False")
a("0x80","0x17","case内联(L4097-4118)","CSiegeBroadcast17Handler","36B(0x00800017)","纯中继广播","一致(低危备注)",
  "同 0x0F:原版槽位过滤不臆造,主侧广播全部 GS",
  "原 36B [10..35]=req[10..35] 原样广播(n36=36 恒);主侧 CSiege80Handlers.cs:477-514","False")
a("0x80","0x18","sub_140025E70","CSiegeModifyMoneyHandler","20B(0x00800018)","写(EXEC)+回帧","一致","",
  "原 20B;前置守卫 req[0x0C]<0→result=0 不触库;主侧 CSiege80Handlers.cs:572-599 TryAccept 同构","False")
a("0x80","0x19","sub_140025F20","CSiegeResetCastleTaxHandler","20B(0x00800019)","写(EXEC)+回帧","一致","",
  "原 20B [12..15]=result;主侧 CSiege80Handlers.cs:263-272","False")
a("0x80","0x1a","sub_1400260D0","CSiegeResetSiegeGuildHandler","20B(0x0080001A)","写(EXEC)+回帧","一致","",
  "同上 CSiege80Handlers.cs:279-288","False")
a("0x80","0x1b","sub_140026280","CSiegeResetRegSiegeHandler","20B(0x0080001B)","写(EXEC)+回帧","一致","",
  "同上 CSiege80Handlers.cs:295-304","False")
a("0x80","0x1c","case内联(L4132-4177)","CSiegeMulticastHandler","20+len 变长(0x0080001C)","纯中继多播","有差","P1-1",
  "原版按 ServerCode 定向多播:HIWORD(qword_142E71C30[slot+7])==req[10..11] 才发(=MapSvrGroup 匹配的 GS 组);主侧经 BroadcastDevsFrameAsync 发给全部 GS(CSiege80Handlers.cs:579)→非同组 GS 也收到",
  "IDA case L4163-4173 循环过滤 vs CSiegeMulticastHandler.cs:524-582;帧构造本身(20+len,[10..19]头+req体)逐字对","False")

# ---------------- 0x0F 商城 ----------------
a("0x0F","0x00","sub_14001C000","CResetInfoHandler(0x00)","56B(0x000F0000)","写(EXEC)+回帧","一致","",
  "原 [10..22]/[24..42]回显,[44..47]=ResetDay,[48..51]=ResetWek,[52..55]=ResetMon(缺列-1);主侧 CFamily0FHandlers.cs:150-224","False")
a("0x0F","0x01","sub_14001C260","CResetInfoHandler(0x01)","56B(0x000F0001)","写(EXEC)+回帧","一致","",
  "同构 WZ_GetMasterResetInfo;同上","False")
a("0x0F","0x02","case内联(L1063-1101)","CCharCtlCodeHandler","32B(0x000F0002)","写(UPDATE)+回帧","一致","",
  "原 32B [10..20]回显,[24..27]=req24..27,[28]=mode,[29]=SQL成功1;主侧 CBTierMiscHandlers.cs:16-52","False")
a("0x0F","0x03","sub_14001CA50","CRenameCharacterPointsHandler","56B(0x000F0003)","读写(改名+扣币)+回帧","一致","",
  "原 [10..22]/[24..53]回显,[54]=status(3/2/SP值,扣币仅当!=1);主侧 CFamily0FHandlers2.cs:24-149 全对","False")
a("0x0F","0x04","sub_14004F1A0","CCashShopPointHandler","40B(0x000F0004)","读写(扣 WCoinP)+回帧","一致","",
  "原 [10..31]回显,[32]=status(0/1/2),[36..39]=req44..47;主侧 CFamily0FHandlers.cs:246-328","False")
a("0x0F","0x05","case内联(L1108-1115)","SqlSubTemplateHandler(0x0F/05)","无回帧","写(UPDATE)","一致","",
  "原 UPDATE Character SET ThirdQuest=i32@24 WHERE Name@12;主侧 SqlTemplateRegistry.ThirdQuestSet 偏移同","False")
a("0x0F","0x06","case内联(L1116-1153)","CThirdQuestHandler","16B(0x00FD0031 换头)","读+回帧","一致","",
  "原 16B [10..11]回显,[12..15]=ThirdQuest列(-1缺列/0失败),回包头 0xFD/0x31;主侧 CBTierMiscHandlers.cs:74-127","False")
a("0x0F","0x07","sub_14005DC50","CMasterSkillTreeHandler","无回帧","写(upsert;headmap 误标只读)","一致","",
  "原 SELECT探针→UPDATE/INSERT MasterSkillTreeBack(Name@23,ML@36,MP@40,EXP@48,blob360@56);主侧 CMasterSkillTreeHandler.cs 同构无回帧","False")
a("0x0F","0x08","sub_14005DE00","CMasterSkillTreeBackHandler","424B(0x00FD0033 换头)","读+回帧","一致","",
  "原 0x1A8=424B,[10..42]回显,[44]=ML,[48]=MP,[56..63]=EXP,[64..423]=MasterSkill hex解码360B(无行全FF);主侧 CFamily0FHandlers2.cs:152-262","False")
a("0x0F","0x10","sub_14001C4C0","CResetInfoHandler(0x10)","56B(0x000F0010)","写(EXEC)+回帧","一致","",
  "同 0x00 构,WZ_GetEnhanceResetInfo;同上","False")
a("0x0F","0x11","sub_14001CD80","CMembPwdCheckHandler","72B(0x000F0011)","读(密码校验)+回帧","一致","",
  "原 72B [10]=status(0/1/2),[12..26]=req10..24,[32..50]=req32..50;主侧 CFamily0FHandlers2.cs:264-343","False")
a("0x0F","0x12","case内联(L1166-1176)","SqlSubTemplateHandler(0x0F/12)","无回帧","写(SP)","一致","",
  "原 WZ_MonsterKillCount str@10,str@21,u16@54,str@32,u16@52;主侧 MonsterKillCount 模板偏移逐字对","False")
a("0x0F","0x13","sub_14001C720","CCashShopMultiPointHandler","40B(0x000F0012 回帧sub=0x12)","读写(三币扣)+回帧","一致","",
  "原 40B [10..31]回显,[32]=status(3/1);主侧 CFamily0FHandlers2.cs:345-433","False")

# ---------------- 0x75 神器/翅膀核心 ----------------
a("0x75","0x00","sub_14000C8A0","CArtifactSystemHandler","40+29n(0x00750000)","读+回帧","一致","",
  "原 2MB 缓冲 40 头+[32..35]=行数,行 29B(GroupIndex/Slot/Level/Color+ItemInfo25 hex解码);SQL失败 send(0)=noop;主侧 CArtifactSystemHandler.cs:13-103","True")
a("0x75","0x01","case内联(L3774-3808)","CArtifactSaveHandler","无回帧","写(DELETE+循环INSERT)","一致","",
  "原 DELETE by i64@40 + count=u32@36 循环 29B 行(u8@48..51+ItemInfo25@52);主侧 CBTierMiscHandlers.cs:351-430","False")
a("0x75","0x02","case内联(L3809-3817)","SqlSubTemplateHandler(75/02)","无回帧","写(DELETE)","一致","",
  "原 DELETE WHERE Slot=i32@52 AND GroupIndex=i32@48 AND CI=i64@40;主侧 ArtifactDelete2 偏移同","False")
a("0x75","0x03","case内联(L3818-3843)","SqlSubTemplateHandler(75/03)","无回帧","写(INSERT)","一致","",
  "原 INSERT Account@12,Name@23,u8@48..51,ItemInfo25@52,CI@40;主侧 ArtifactInsert 偏移同","False")
a("0x75","0x04","case内联(L3844-3860)","SqlSubTemplateHandler(75/04)","无回帧","写(UPDATE)","一致","",
  "原 UPDATE SET Slot=i32@52 WHERE Slot=i32@56 AND GroupIndex=i32@48 AND CI=i64@40;主侧 ArtifactSlotMove 同","False")
a("0x75","0x05","sub_1400679A0","CWingCoreHandler(0x05)","48+64n(0x00750005)","读+回帧","一致(低危备注)",
  "主侧把 [43] 当 SQL 成功旗标(失败置1);原版该字节为新建 2MB 零页残留(实际 0)——失败帧 1 字节差,GS 消费面未知",
  "原 48B 头+[44..47]=行数,行 64B(coreSerial i64,5×i32,itemInfo25);主侧 CWingCoreHandler.cs:15-118","True")
a("0x75","0x06","sub_140067D70","CWingCoreHandler(0x06) 注册但 no-op","无回帧","写(upsert WingCoreItem)","有差","P1-2",
  "原版 sub_140067D70 = SELECT 探针→INSERT/UPDATE WingCoreItem 全列落库(14KB 函数);主侧 CWingCoreHandler.cs:46 对 sub≠0x05 直接 return → 0x75/06 整支被吞,翅膀核心保存永不落库",
  "ds_all_functions.c FUN_140067d70 vs CWingCoreHandler.cs:44-49","False")
a("0x75","0x07","case内联(L3867-3927)","SqlSubTemplateHandler(75/07)","无回帧","写(DELETE)","一致","",
  "原 经 DEVSDatabaseObject 执行 DELETE FROM WingCoreItem WHERE coreSerial=?(i64@40);主侧 WingCoreDelete 模板同参","False")
a("0x75","0x08","sub_1400686E0","CWingCoreHandler(0x08) 注册但 no-op","无回帧","写(upsert WingCoreItem)","有差","P1-2",
  "同 0x75/06:原版 sub_1400686E0 为 upsert(另一入口),主侧 no-op 吞帧",
  "ds_all_functions.c FUN_1400686e0 vs CWingCoreHandler.cs:44-49","False")
a("0x75","0x10","sub_140005A10","CAbilityEnhancementCoreHandler(0x10)","无回帧","写(INSERT/UPDATE Inventory 3710B)","一致","",
  "原 SELECT探针→INSERT(account@12,name@23,ci@40)/UPDATE Inventory@48;主侧 CAbilityEnhancementCoreHandler.cs:46-81;golden_live3","True")
a("0x75","0x11","sub_140005780","CAbilityEnhancementCoreHandler(0x11)","3768B(0x00750011)","读+回帧","一致","",
  "原 0xEB8=3768B [12..42]回显,[56]=行标志,[57..3766]=Inventory 3710B(无行FF);主侧 CAbilityEnhancementCoreHandler.cs:83-122","True")

# ---------------- 0xFB 幻影寺联赛 ----------------
a("0xFB","0xa1","case内联(L5556-5608)","CITLGuildPointSaveHandler","无回帧","写(SP)","一致","",
  "原 WZ_ITL_UpdateGuildPoint str@10,i32@20,u8@24..27;主侧 CITLHandlers.cs:53-97 同参","False")
a("0xFB","0xa2","sub_14004D9E0","CITLUserPointSaveHandler","无回帧","写(SP 8参)","一致","",
  "原 WZ_ITL_UpdateUserPoint str@10,str@21,i32@44/32/36/40/48/52;主侧 CITLHandlers.cs:99-144 参数序逐字对","False")
a("0xFB","0xa4","case内联(L5612-5646)","CITLGuildEnterCountHandler","无回帧","写(SP)","一致","",
  "原 WZ_ITL_UpdateGuildEnterCount str@10,u8@19;主侧 CITLHandlers.cs:146-184","False")
a("0xFB","0xa5","case内联(L5647-5655)","CITLRenewGuildRankHandler","无回帧","写(SP)","一致","",
  "原 WZ_ITL_RenewGuildRank u8@10;主侧 CITLHandlers.cs:186-226","False")
a("0xFB","0xa6","case内联(L5656-5664)+sub_14004DB90","CITLGuildRankHandler","11+13n(0x007D0001 换头)","读+回帧","一致","",
  "原 11B头+[10]=行数,行13B(名8B@[0..7],mRank@9,mWin@11,mLose@12;[10]未写),上限56(0x37<bVar9);主侧 CITLHandlers.cs:228-286(cap 56 同)","False")
a("0xFB","0xa7","case内联(L5665-5684)+sub_14004DF00","CITLTournamentHandler","11+13n(0x007D0002)","读+回帧","一致","",
  "原 行13B 多 mITLType@10;EXEC WZ_ITL_GetTournament u8@10;主侧 CITLHandlers.cs:288-347(cap 6)","False")
a("0xFB","0xa8","case内联(L5686-5693)","CITLRewardRenewHandler","无回帧","写(SP)","一致","",
  "原 WZ_ITL_UserRewardRenew 无参;主侧 CITLHandlers.cs:349-385","False")
a("0xFB","0xa9","case内联(L5694-5737)+sub_14004E380","CITLGetRewardListHandler","11+24n(0x007D0009)","读+回帧","一致","",
  "原 11B头+[10]=行数,行24B(mRank@0,mUserName10B@1,mGuildName8B@12,mEnter@21,mPoint@22,mGot@23);主侧 CITLHandlers.cs:387-449(cap 6)","False")
a("0xFB","0xaa","case内联(L5739-5772)","CITLGiveRewardHandler","无回帧","写(SP)","一致","",
  "原 WZ_ITL_GiveReward str@10(UpdateITL_RewardReceived 仅日志位);主侧 CITLHandlers.cs:451-501","False")
a("0xFB","0xab","sub_14004E850","CITLGuildCntHandler","20B(0x007D0004)","读+回帧(恒发)","一致","",
  "原 20B [12..15]=req20..23,[16]=mEnterCount(u8,失败0照发);主侧 CITLHandlers.cs:503-558","False")
a("0xFB","0xac","case内联(L5776-5811)","CITLUserEnterCntHandler","20B(0x007D0005)","读+回帧(恒发)","一致","",
  "原 20B [12..15]=req24..27,[16]=首列atoi;主侧 CITLHandlers.cs:560-609","False")

# ---------------- 0x28 QueryManager 名字注册表 ----------------
a("0x28","0x00","case内联(L2831-2875)+sub_14004B7F0","CQueryManagerHandler.RegisterSearch","变长 64+228n(0x00280000)","内存注册表搜索+回帧","有差","P1-3",
  "原版 2MB 缓冲:回显[10..43],[44..47]=0,[48..51]=req44..47,[52..55]=1,[56..59]=B7F0结果码,行区=命中记录×0xE4(228B)自[64],总长=n10(遍历输出);主侧固定 64B 纯回显并把注册表计数写 [46..49](原版无此域)——命中时 GS 收到截断帧",
  "IDA case L2831-2875+FUN_14004b7f0(param_4 缓冲 *param_5+=0xE4) vs CQueryManagerHandler.cs:76-91","False")
a("0x28","0x01","case内联(L2876-2917)+sub_14004BB30","CQueryManagerHandler.RegisterSearch","变长(0x00280001)","内存注册表+回帧","有差","P1-3",
  "同构 0x00:BB30 亦向 param_5 缓冲写记录(*param_5 前进),主侧固定 64B",
  "IDA case L2876-2917+FUN_14004bb30 vs CQueryManagerHandler.cs:76-91(00/01 共用)","False")
a("0x28","0x02","case内联(L2918-2987)+sub_14004A7C0/AA20","CQueryManagerHandler.FindAndReply","48B(0x00280002)","内存查找+更新+回帧","有差","P2-2",
  "结果域错位:原版 [44..47]=dword 0/-1(命中另把 224B 记录回填注册表 AA20);主侧 byte 0/1 写 frame[size-8]=[40](CQueryManagerHandler.cs:99)",
  "IDA case L2918-2987 vs CQueryManagerHandler.cs:93-102","False")
a("0x28","0x03","case内联(L2988-3056)+A7C0/AEB0/B710","CQueryManagerHandler.FindEraseReply","56B(0x00280003)","内存查找+删+回帧","有差","P2-2",
  "原版 [44..47]=0/-1 且 [48]=req[52] 回显;主侧 [46]=0/1 byte、[48] 不回显(只回显到[47])",
  "IDA case L2988-3056 vs CQueryManagerHandler.cs:104-113","False")
a("0x28","0x04","sub_14004BE90","CQueryManagerHandler.EraseOnly","48B×2 支(0x00280004 / 0x0028000A)","内存擦除+回帧","有差","P1-4",
  "原版擦除后回 48B:成功支 [6..9]=0x00280004,另一支 0x0028000A(跨sub应答);主侧 EraseOnly 只删内存不发任何帧",
  "FUN_14004be90(两次 send 0x30,local_192=0x280004/0x28000a) vs CQueryManagerHandler.cs:115-120","False")
a("0x28","0x05","case内联(L3039-3062)+sub_14004B090/B530","CQueryManagerHandler.InsertReply","56B(0x00280005)","内存查找+更新+回帧","有差","P2-2",
  "原版 56B:B090 查找→命中把 36B 拷 _80 调 B530 更新,[44..47]=0/-1,[48]=req[43];主侧 InsertReply 语义=插入+回显 req[10..55]([48]=req[48]),无结果域",
  "IDA case L3039-3062 vs CQueryManagerHandler.cs:122-135","False")
a("0x28","0x06","case内联(L3063-3114)+A7C0/B090/1B2C0/C0D0","CQueryManagerHandler.FindInsertReply","72B(0x00280006)+定向64B","内存查找+插+回帧+定向通知","有差","P1-5",
  "原版 72B [44..47]∈{0,1,-1};成功(=0)时另经 sub_14004C0D0 向目标 GS(按槽记录 ServerCode 定向)发 64B 通知;主侧无定向通知且结果域为 byte@43",
  "IDA case L3063-3114+FUN_14004c0d0(0x40 定向 send) vs CQueryManagerHandler.cs:137-152","False")
a("0x28","0x07","case内联(L3115-3179)","CQueryManagerHandler.EchoOnly","变长 56+16n(0x00280007)","内存遍历+回帧","有差","P1-6",
  "原版 CriticalSection 下按 stricmp(req[43]) 遍历注册表树,命中各回 16B(qword/dword/byte/dword)挂 [56..],count@48..51,总长=56+16n;主侧固定 64B 纯回显",
  "IDA case L3115-3179 vs CQueryManagerHandler.cs:154-160","False")
a("0x28","0x08","case内联(L3179-3198)+sub_14004B090","CQueryManagerHandler.FindReply72","72B(0x00280008)","内存查找+回帧","有差","P0-1",
  "主侧 frame[54+18]=frame[72] 越界写(byte[72])→每次请求抛 IndexOutOfRangeException 被外层 catch 吞→0x28/08 永不回帧(CQueryManagerHandler.cs:170-172);原版恒回 72B:[44..47]=0/-2,命中再回填注册表记录字段[48..68]",
  "IDA case L3179-3198 vs CQueryManagerHandler.cs:162-175","False")
a("0x28","0x30","case内联(L3199-3222)+A7C0/AA20","CQueryManagerHandler.FindAndReply(30)","无回帧","内存查找+字段补丁+更新","有差","P2-3",
  "原版命中→把 req 三字段补进记录(AA20 更新注册表),不回帧;主侧按 48B FindAndReply 回帧(多发)且不更新记录",
  "IDA case L3199-3222(无 772F0) vs CQueryManagerHandler.cs:62(30→FindAndReply 48B)","False")

# ---------------- 0xE7 BattleCore ----------------
a("0xE7","0x00","sub_14000D0D0","CBattleCoreHandler(0x00)","24B(0x00E70000)","读+回帧","有差","P2-4",
  "结果域错位:原版 [12..15]=req[12..15]回显,[16]=Result(byte,列Result),[17..19]=RegisterState/RegisterMonth/RegisterDay 三byte,[20]=req[48];主侧把 Result 写 dword@[10..13]、field2 写 1B@14、无回显",
  "FUN_14000d0d0(local_4c@12/local_48@16/local_47@17..20/local_44@20) vs CBattleCoreHandler.cs:40-68","True")
a("0xE7","0x01","sub_14000D3A0","CBattleCoreHandler(0x01)","20B(0x00E70001)","写(EXEC 7参)+回帧","有差","P1-7",
  "①SQL 参数错位:原版 7参(account@10,name@21,name2@32,u16@48,u8@50/51/52),主侧只传 2 参且取 @16/@27;②回帧缺 [12..15]=req[44..47] 回显、[16]=Result byte、[17..18](Result==3 时 u16)",
  "FUN_14000d3a0 vs CBattleCoreHandler.cs:70-84","False")
a("0xE7","0x02","sub_14000D580","CEventInventoryHandler","20B(0x00E70002)","写(跨库迁移)+回帧","有差","P1-8",
  "①新旧名读反:原版源行=Name@27(旧名)、改名=全局缓冲(来自@16 新名,FUN_14000e8e0),主侧 oldName@16/newName@27→迁移方向颠倒;②原版迁移完回 20B([12..15]回显,[16]=结果码 0/6/…),主侧不发帧;③AccountCharacter 原版按占用槽 GameID1/2 二选一(DAT_1401b63eb),主侧两槽无条件都 UPDATE",
  "FUN_14000d580(INSERT SELECT lVar1=p+0x1b;UPDATE SET=DAT_1401b63e0) vs CEventInventoryHandler.cs:30-74","False")
a("0xE7","0x03","sub_14000DAE0","CBattleCoreE7Handler(0x03)","无回帧","写(宠物跨库迁移)","一致","",
  "原 SELECT/DELETE/INSERT T_PetItem_Info 跨库;主侧 CBattleCoreE7Handler.cs:50+ 照抄(含原版不 Fetch 直读的清零怪癖)","False")
a("0xE7","0x04","sub_14000DDA0","CBattleCoreE7Handler(0x04)","28B(0x00E70004) 恒发","读+回帧","一致","",
  "原 28B [12..15]回显,[16]=type,[17..25]载荷三态;主侧 docstring 对齐;长度/回帧sub/方向三证(FUN_14000dda0 local_57=0x1C)","False")
a("0xE7","0x05","sub_14000E140","CBattleCoreE7Handler(0x05)","20B(0x00E70005) 恒发","写(EXEC 三向)+回帧","一致","",
  "原 20B [12..15]回显,[16]=Result;type=req[41] 三向 SP;主侧 CBattleCoreE7Handler.cs docstring 逐字对","True")
a("0xE7","0x06","sub_14000E2C0","CBattleCoreE7Handler(0x06)","20B(0x00E70006) 恒发","写(取消+清槽)+回帧","一致","",
  "原 [12..15]=req[32..35] 特殊回显,[16]/[17]双Result;主侧同","True")
a("0xE7","0x07","sub_14000E700","CBattleCoreE7Handler(0x07)","48B(0x00E70007) 恒发","读+回帧","一致","",
  "原 48B [12..15]回显,[16..26]=Account,[27..37]=RealName,[40..43]=ServerCode;主侧同","False")
a("0xE7","0x08","case内联(L4834-4840)","CBattleCoreE7BroadcastHandler","28B(0x00E70008)","无SQL+回帧(定向请求方)","一致","",
  "原 28B [12..15]=req12..15,[16]=0,[17..18]=req42..43,[20..23]=req44..47,[24]=req48,发请求方槽;主侧 CHuntingEtcHandlers.cs:298-330 全对(类名 Broadcast 但实为定向,与原版一致)","False")

# ---------------- 0x12 MuRummy/BombHunt ----------------
a("0x12","0x00","sub_14005B060","CMuRummyMngHandler","152B(0x00120000)","读+回帧","有差","P1-9",
  "①卡行结构:原版 5B×27 槽@[17..151](Color/Number/Slot/Sequence/Status 各1B,FF预填);主侧 10B×n@[16..](5列各i16),容量13行;②[12..13]=TotalScore u16(原版),主侧写 i32@[12..15] 覆盖 [14..15](原版=GameType列+常量1);S13 MuRummy.h _tagMuRummyCardInfoDS 5B/卡×27 同构旁证",
  "FUN_14005b060(&local_d7+row*5;local_dc u16;local_da/local_d8) vs CMuRummyMngHandler.cs:12-96;S13 MuRummy.cpp:47","True")
a("0x12","0x20","sub_140013AA0","CBombHuntSetSelectHandler","66B(0x00120020)","读+回帧","有差","P0-2",
  "①回帧 sub 发 0x00:原版常量 0x00120020→[6]=0x20,主侧 SendFrameAsDevsAsync(resp,0x12,0x00)(CLoginChainHandlers.cs:713);②result/Score/GameState 写在 resp[2]/[4..5]/[6]——帧头区 [1..9],被 SendFrameAsDevsAsync 重写吞掉;原版应在 [12]/[14..15]/[16];仅 TileState@resp[17..64] 因绝对偏移≥10 而幸存",
  "FUN_140013aa0(local_5c@12,local_5a@14..15,local_58@16,local_57@17..64) vs CLoginChainHandlers.cs:654-715","True")
a("0x12","0x21","case内联(L1630-1640)","CBombHuntSetSaveHandler","无回帧","写(SP 5参)","一致","",
  "原 WZ_BombHuntSetSave str@10,str@21,u8@36,u16@34,str@37;主侧 CBombHuntSetSaveHandler.cs 偏移同(真机帧回读验证)","True")
a("0x12","0x22","case内联(L1641-1645)","SqlSubTemplateHandler(0x12/22)","无回帧","写(SP)","一致","",
  "原 WZ_BombHuntSetDelete str@10,str@21;主侧模板同","False")
a("0x12","0x23","case内联(L1646-1654)","SqlSubTemplateHandler(0x12/23)","无回帧","写(SP)","一致","",
  "原 WZ_BombHuntLogSetSave str@10,str@21,u16@32,u8@34;主侧模板同","False")
a("0x12","0x30","case内联(L1655-1680)","CMuRummyCardLoadHandler","无回帧","写(循环INSERT 27槽)","有差","P2-5",
  "步长错:原版 27 槽步进 5B(36+5i,Color/Number/Slot/Sequence/Status,覆盖 req[36..170]),逐槽判 FF 跳过继续;主侧步进 4B(36+4i)且首空槽 break——槽位错读+遇空槽丢后面全部",
  "IDA case L1655-1680(i+v89+36=v3+5i+36) vs CBTierMiscHandlers.cs:150-170(4*i+break);S13 MURUMMY_INSERT 27卡同构","False")
a("0x12","0x32","sub_14005B710","CMuRummySave32Handler","无回帧","写(Upsert+卡更新)","一致","",
  "原 GT=u8@34,SPU=u8@35,TS=u16@32;卡数=req[36]==1?4:1;Slot=req[3i+37],Status=req[3i+39],Sequence=req[3i+38];主侧 CMuRummyHandlers.cs:91-146 全对","False")
a("0x12","0x33","case内联(L1688-1696)","SqlSubTemplateHandler(0x12/33)","无回帧","写(双DELETE)","一致","",
  "原 DELETE MuRummyCard+MuRummyData WHERE Name@21;主侧双模板同","False")
a("0x12","0x35","sub_14005B880","CMuRummySave35Handler","无回帧","写(Upsert+卡更新)","一致","",
  "原 卡数=req[35]+24(==232 跳过防溢),Slot=req[36+3i],Sequence=req[37+3i],Status=req[38+3i];主侧 CMuRummyHandlers.cs:149-214","False")

# ---------------- 0xFC 恶魔广场最终战 ----------------
a("0xFC","0x00","sub_1400275E0","CDSFCanPartyEnterHandler","20B(0x00FC0000) 恒回","读(EXEC 5参)+回帧","一致","",
  "原 [12..15]回显,[16]/[17]=EnterCount/result;5参 acct@16,name@27,acct@38,name@49,u8@60;主侧 CDSFGapHandlers.cs:24-85","False")
a("0xFC","0x01","case内联(L5826-5828)","CDSFDeprecatedStubHandler(0x01)","无回帧","无(仅日志)","一致","",
  "原 GD_DSF_SaveUserPoint DONT USE 仅日志;主侧 stub 同","False")
a("0xFC","0x02","sub_140027820","CDSFUpdatePartyPointHandler","无回帧","写(SP 12参)","一致","",
  "原 WZ_DevilSquareFinal_UpdatePartyPoint 12参;主侧 CDSFGapHandlers.cs:87-138","True")
a("0xFC","0x03","case内联(L5831-5857)","CDevilSquareFinalHandler(0x03)","11B(0x00FC0003) 恒发","写(SP 4参)+回帧","一致","",
  "原 11B [10]=1;WZ_DevilSquareFinal_RenewPartyRank u8@10,i32@12,u8@16,u8@17;主侧 CDevilSquareFinalHandler.cs:44-66","True")
a("0xFC","0x04","case内联(L5858-5860)","CDSFDeprecatedStubHandler(0x04)","无回帧","无(仅日志)","一致","",
  "同 0x01","False")
a("0xFC","0x05","sub_1400279F0","CDevilSquareFinalHandler(0x05)","变长 12+40n(0x00FC0005)","读+回帧","有差","P1-10",
  "原版 [10]=行数,[11]=req[10],行 40B(0x28)@[12..],总长=40n+12(2MB 缓冲,FUN_140028540 按模式 2/3/4 查表填行);主侧恒 12B 且 [10] 恒 0(实测探针均为空表)→有行时 GS 收到截断帧",
  "FUN_1400279f0 尾部(*(u32*)(puVar3+1)=uVar5*0x28+0xC;[10]=count;memcpy rows*0x28) vs CDevilSquareFinalHandler.cs:69-90;observed=True(真机仅见 12B 空表形态)","True")
a("0xFC","0x06","case内联(L5861-5863)","CDSFDeprecatedStubHandler(0x06)","无回帧","无(仅日志)","一致","",
  "同 0x01","False")
a("0xFC","0x07","case内联(L5864-5906)","CDSFGetRewardHandler","20B(0x00FC0007) 恒发","写(EXEC 6参)+回帧","一致","",
  "原 [12..15]=req36..39,[16]=atoi(col0)/-1;WZ_DSF_GetReward str@10,str@21,i32@32,i32@40,u8@44,u8@45;主侧 CDSFGapHandlers.cs:140-197","False")

# ---------------- 0x11 Gens ----------------
a("0x11","0x00","sub_140046610","CGensInfoHandler","56B(0x00110000)","读(缺行自动建)+回帧","一致","",
  "原 56B [10..11]/[12..22]/[24..31]/[32..42]回显,[43]=结果,[44]=Family,[48..51]=Rank,[52..55]=Contribution;INSERT 建行;主侧 CGensSubHandlers.cs:121-246+GensFrames.Build","False")
a("0x11","0x01","case内联(L1556-1583)+sub_140047280","CGensRankDeleteHandler","48B(0x00110001)+24B广播(0x00110070)","写(DELETE)+回帧+广播","一致","",
  "原 48B [10..42]回显,[43]=0/1;随后无条件 24B 广播 [12..15]=req[43],[16..19]=req[44]+1,[20..23]=-1;主侧 CGensSubHandlers.cs:443-517 全对","False")
a("0x11","0x02","sub_140046A40","CGensRankHandler","56B(0x00110002)","读+回帧","一致","",
  "原 56B 同构(SELECT Family+EXEC);主侧 CGensRankHandler.cs(2026-09-14 真帧对拍实装)","True")
a("0x11","0x03","sub_140046D50","CGensContributionHandler","56B(0x00110003)/或 24B广播","写(UPDATE)+条件回帧/广播","一致","",
  "原 Rank==req[44]→56B;Rank 变→只广播 24B 0x11/70(min/max 序);主侧 CGensSubHandlers.cs:248-364 分支全对","False")
a("0x11","0x04","sub_140047020","CGensRewardHandler","56B(0x00110004)","读+回帧","一致","",
  "原 SELECT Rank,Status FROM Gens_Reward;[48..51]=Rank,[52..55]=Status;主侧 CGensSubHandlers.cs:367-441","False")
a("0x11","0x30","case内联(L1587-1616)","CGensRewardSaveHandler","无回帧","写(INSERT/UPDATE)","一致","",
  "原 SELECT探针→INSERT(Name@23,Rank@36,Status@40,CI@48)/UPDATE Status@40;主侧 CGensSubHandlers.cs:519-600","False")

# ---------------- 0xE8 PeriodBuff ----------------
a("0xE8","0x01","case内联(L4847-4877)","SqlSubTemplateHandler(0xE8/01)","无回帧","写(SP 4参)","一致","",
  "原 WZ_PeriodBuffInsert str@12,u16@24,i32@28,i32@32;主侧 PeriodBuffInsert 模板偏移同","False")
a("0xE8","0x02","case内联(L4878-4908)","SqlSubTemplateHandler(0xE8/02)","无回帧","写(SP 2参)","一致","",
  "原 WZ_PeriodBuffDelete str@14,u16@12;主侧 PeriodBuffDelete 模板同","False")
a("0xE8","0x03","case内联(L4909-4959)+sub_1400424C0","CPeriodBuffSelectHandler","20B×n(0x00E80003,≤10 帧)","读+多帧回","一致","",
  "原 20B/项 [10]=返回码,[12..13]=req10..11,[14..15]=BuffIndex,[16..19]=ExpireDate;三层条件(≥0,≤10,>0);主侧 CPeriodBuffSelectHandler.cs:23-140","True")
a("0xE8","0x04","case内联(L4960-5019)","CGuildPeriodBuffInsertHandler","无回帧","写(公会全员 SP)","一致","",
  "原 遍历内存公会名册(槽 1736B 步进,≤80 人)逐员 EXEC WZ_PeriodBuffInsert(员名,u16@20,i32@24,i32@28);主侧以 GuildMember 表等价名册替代(已申报),参数同","False")
a("0xE8","0x05","case内联(L5020-5047)","CGuildMemberBuffDeleteHandler","无回帧","写(循环 SP)","一致","",
  "原 count=req[10]≤5 守卫,循环 EXEC WZ_GuildMemberBuffDelete u16@(12+2i);主侧 CFinalGapHandlers.cs:230-273","False")

seasons_map = {
 ("0x80","0x07"): "S13 CastleDBSet.cpp:222 同 SP 3参序同(iMapSvrGroup,iTaxType,iTaxRate);S12 DSprotocol.cpp 同名",
 ("0x80","0x00"): "S9.5/S12/S13 CastleDBSet/DSprotocol 同 SP(老牌攻城面)",
 ("0x12","0x00"): "S13 MuRummy.cpp:47 同 SELECT+MuRummy.h _tagMuRummyCardInfoDS=5B/卡×27 旁证",
 ("0x12","0x30"): "S13 MURUMMY_INSERT(C1:12:30) 27 卡结构同构",
 ("0x12","0x20"): "S13 CBombHuntDBSet.cpp 同 SP(WZ_BombHuntSetSelect)",
 ("0x11","0x04"): "S13 GensSystem.cpp Gens_Reward 表同",
 ("0xFC","0x00"): "S12 DSprotocol.cpp DevilSquareFinal 族已存在",
}
for it in I:
    it["seasons"] = seasons_map.get((it["head"], it["sub"]), "")

fam = {}
for it in I:
    d = fam.setdefault(it["head"], {"一致": 0, "有差": 0})
    d["一致" if it["verdict"].startswith("一致") else "有差"] += 1

out = {
    "lane": "F1-多sub族帧语义续审",
    "scope": "0x80(25) 0x0F(13) 0x75(11) 0xFB(11) 0x28(10) 0xE7(9) 0x12(9) 0xFC(8) 0x11(6) 0xE8(5)",
    "generated": "2026-10-24",
    "verdict_enum": ["一致", "一致(低危备注)", "有差", "未取证", "未审"],
    "items": I,
    "summary": {
        "total": len(I),
        "一致": sum(1 for i in I if i["verdict"].startswith("一致")),
        "有差": sum(1 for i in I if i["verdict"] == "有差"),
        "observed_true": sum(1 for i in I if i["observed"] == "True"),
        "gap_P0": 2, "gap_P1": 12, "gap_P2": 7,
        "families": fam,
    },
}
with open("_功能面对照/data/ds-gap/DS-F1-结果.json", "w", encoding="utf-8") as f:
    json.dump(out, f, ensure_ascii=False, indent=1)
print("written", len(I), "items; 一致", out["summary"]["一致"], "有差", out["summary"]["有差"])
print(json.dumps(fam, ensure_ascii=False))
