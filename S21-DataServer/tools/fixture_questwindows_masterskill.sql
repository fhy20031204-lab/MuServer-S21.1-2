-- fixture_questwindows_masterskill.sql
-- 用途：为 ab_tool.py live --fixture 的两个"有行"用例准备夹具表。
--
-- 重要：QuestWindows 与 MasterSkillTreeBack **在原版发行版里并不存在** ——
--   既不在 MuOnline.BAK 里（125 张表），也不在 MuOnline Create Script.sql 里（129 个 CREATE TABLE）。
--   二进制里却有引用它们的 SQL，属于死路径。因此这里的 DDL 是从二进制里的 SQL 反推的【测试夹具】，
--   不是对原版 schema 的陈述。验证完请用文件末尾的 DROP 清理。

IF OBJECT_ID('dbo.QuestWindows','U') IS NULL
CREATE TABLE dbo.QuestWindows (
  CharacterIndex BIGINT   NOT NULL PRIMARY KEY,
  QuestStart_0 TINYINT NULL, QuestStart_1 TINYINT NULL, QuestStart_2 TINYINT NULL,
  QuestNum_0   SMALLINT NULL, QuestNum_1  SMALLINT NULL, QuestNum_2  SMALLINT NULL,
  QuestDaily_0 TINYINT NULL, QuestDaily_1 TINYINT NULL, QuestDaily_2 TINYINT NULL,
  QuestCnt_0_0 SMALLINT NULL, QuestCnt_0_1 SMALLINT NULL, QuestCnt_0_2 SMALLINT NULL,
  QuestCnt_0_3 SMALLINT NULL, QuestCnt_0_4 SMALLINT NULL,
  QuestCnt_1_0 SMALLINT NULL, QuestCnt_1_1 SMALLINT NULL, QuestCnt_1_2 SMALLINT NULL,
  QuestCnt_1_3 SMALLINT NULL, QuestCnt_1_4 SMALLINT NULL,
  QuestCnt_2_0 SMALLINT NULL, QuestCnt_2_1 SMALLINT NULL, QuestCnt_2_2 SMALLINT NULL,
  QuestCnt_2_3 SMALLINT NULL, QuestCnt_2_4 SMALLINT NULL
);

IF OBJECT_ID('dbo.MasterSkillTreeBack','U') IS NULL
CREATE TABLE dbo.MasterSkillTreeBack (
  Name             VARCHAR(10)   NOT NULL PRIMARY KEY,
  MasterLevel      INT           NULL,
  MasterPoint      INT           NULL,
  MasterExperience BIGINT        NULL,
  MasterSkill      VARCHAR(8000) NULL   -- 十六进制串，由 sub_1400621D0 解码成 360 字节
);

-- 夹具行 1：QuestWindows ci=60001（ab_tool 的 fd/59 has-row 用例）
DELETE FROM dbo.QuestWindows WHERE CharacterIndex = 60001;
INSERT INTO dbo.QuestWindows
  (CharacterIndex,QuestStart_0,QuestStart_1,QuestStart_2,QuestNum_0,QuestNum_1,QuestNum_2,
   QuestDaily_0,QuestDaily_1,QuestDaily_2,
   QuestCnt_0_0,QuestCnt_0_1,QuestCnt_0_2,QuestCnt_0_3,QuestCnt_0_4,
   QuestCnt_1_0,QuestCnt_1_1,QuestCnt_1_2,QuestCnt_1_3,QuestCnt_1_4,
   QuestCnt_2_0,QuestCnt_2_1,QuestCnt_2_2,QuestCnt_2_3,QuestCnt_2_4)
VALUES (60001, 11,22,33, 1111,1222,1333, 1,0,1,
        101,102,103,104,105, 201,202,203,204,205, 301,302,303,304,305);

-- 夹具行 2：MasterSkillTreeBack testms（0f/08 has-row 用例）
--   MasterSkill 需为 720 个 hex 字符（解码后 360 字节）。不便内联，
--   推荐直接用 ab_tool.py live --fixture（Python 侧生成并注入）。

-- 清理（验证完执行）：
-- DROP TABLE dbo.QuestWindows;
-- DROP TABLE dbo.MasterSkillTreeBack;
