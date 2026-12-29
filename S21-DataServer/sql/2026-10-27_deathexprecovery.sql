-- 2026-10-27 DS27-04 migration: the only table present in the original S21 distribution
-- but missing from the local MuOnline database.
--
-- Source: E:\MU单机\S21\奇迹s21\MUDevs Emulator FULL_BASE_S21.1-2_13.03.2026\DB\
--         MuOnline Create Script.sql (UTF-16 LE), CREATE TABLE [dbo].[DeathExpRecovery]
-- Verbatim DDL, wrapped in an existence guard so the script is idempotent.
-- The SQL Server 2019+ index option OPTIMIZE_FOR_SEQUENTIAL_KEY is omitted because the
-- local MuOnline instance is pre-2019 (LiveSqlSchemaClone reports the same capability gap).
--
-- Consumer: registered DataServer handler CMonsterSoulConverterHandler (head 0xF2,
--   sub 0x05 read / 0x06 write). CDeathPenaltyEXPRecoveryHandler is NOT registered:
--   its keys (0xF1,0xF2)/(0xF1,0xF9) are dead keys absent from the original headmap.
--
-- Do NOT add the other 15 tables / 14 procedures referenced by pseudo-code: the original
-- S21 distribution does not contain them either (dead paths). See
-- S21-DataServer/docs/2026-10-27-DataServer修复补全与验收.md, "真库取证补记".

IF OBJECT_ID('dbo.DeathExpRecovery', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[DeathExpRecovery](
        [Account] [varchar](10) NULL,
        [Name] [varchar](10) NULL,
        [CharacterIndex] [bigint] NOT NULL,
        [FreeRecoveryUseCnt] [int] NULL,
        [FreeRecoveryUseLastTime] [bigint] NULL,
        [RecoveryList] [varbinary](160) NULL,
        CONSTRAINT [PK_DeathExpRecovery] PRIMARY KEY CLUSTERED
        (
            [CharacterIndex] ASC
        ) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF,
                ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON) ON [PRIMARY]
    ) ON [PRIMARY]
END
