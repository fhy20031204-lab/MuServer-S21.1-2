-- EXDS baseline: 13 directly used tables + 3 procedure dependency tables; 24 procedures.
-- Extracted from build/ds_livedb_20261027/s21_muonline_create.sql
-- Source SHA256: afb2b3e562bde86dc12f2423da100fce33af1995905dad326e50bd845d0d339d
-- For a selected MuOnline-compatible database. No USE, player data, DROP, or ALTER PROCEDURE.
-- Existing objects are preserved. Apply 001_wait_party_matching_s21.sql next, then 002.
-- Character is a shared GS table; its complete supplied definition is preserved.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF OBJECT_ID(N'dbo.CashShopData', N'U') IS NULL
BEGIN
CREATE TABLE [dbo].[CashShopData](
	[AccountID] [varchar](10) NOT NULL,
	[WCoinC] [int] NULL,
	[WCoinP] [int] NULL,
	[GoblinPoint] [int] NULL,
 CONSTRAINT [PK_TempCashShop] PRIMARY KEY CLUSTERED 
(
	[AccountID] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON) ON [PRIMARY]
) ON [PRIMARY]
END;
GO

IF OBJECT_ID(N'dbo.Character', N'U') IS NULL
BEGIN
CREATE TABLE [dbo].[Character](
	[AccountID] [varchar](10) NOT NULL,
	[Name] [varchar](10) NOT NULL,
	[cLevel] [int] NULL,
	[LevelUpPoint] [int] NULL,
	[Class] [tinyint] NULL,
	[Experience] [int] NULL,
	[Strength] [int] NULL,
	[Dexterity] [int] NULL,
	[Vitality] [int] NULL,
	[Energy] [int] NULL,
	[Leadership] [int] NULL,
	[Inventory] [varbinary](5975) NULL,
	[MagicList] [varbinary](246) NULL,
	[Money] [int] NULL,
	[Life] [real] NULL,
	[MaxLife] [real] NULL,
	[Mana] [real] NULL,
	[MaxMana] [real] NULL,
	[BP] [real] NULL,
	[MaxBP] [real] NULL,
	[Shield] [real] NULL,
	[MaxShield] [real] NULL,
	[MapNumber] [int] NULL,
	[MapPosX] [smallint] NULL,
	[MapPosY] [smallint] NULL,
	[MapDir] [tinyint] NULL,
	[PkCount] [int] NULL,
	[PkLevel] [int] NULL,
	[PkTime] [int] NULL,
	[MDate] [smalldatetime] NULL,
	[LDate] [smalldatetime] NULL,
	[CtlCode] [tinyint] NULL,
	[DbVersion] [tinyint] NULL,
	[Quest] [varbinary](50) NULL,
	[ChatLimitTime] [smallint] NULL,
	[FruitPoint] [int] NULL,
	[EffectList] [varbinary](1008) NULL,
	[FruitAddPoint] [int] NOT NULL,
	[FruitSubPoint] [int] NOT NULL,
	[ResetCount] [int] NOT NULL,
	[MasterResetCount] [int] NOT NULL,
	[ExtInventory] [int] NOT NULL,
	[TotalPKCount] [int] NULL,
	[RuudMoney] [int] NULL,
	[GiftNewbiesStatus] [int] NULL,
	[EnhanceResetCount] [int] NULL,
	[LastGateIndex] [int] NOT NULL,
	[GiantMountType] [int] NOT NULL,
	[GiantMountStatus] [int] NOT NULL,
	[CharacterIndex] [bigint] IDENTITY(1,1) NOT NULL,
PRIMARY KEY CLUSTERED 
(
	[Name] ASC,
	[CharacterIndex] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON) ON [PRIMARY]
) ON [PRIMARY]
END;
GO

IF OBJECT_ID(N'dbo.GremoryCase', N'U') IS NULL
BEGIN
CREATE TABLE [dbo].[GremoryCase](
	[Account] [varchar](10) NOT NULL,
	[Name] [varchar](10) NOT NULL,
	[StorageType] [int] NULL,
	[RewardSource] [smallint] NULL,
	[AuthCode] [int] NOT NULL,
	[ItemGUID] [int] NULL,
	[ItemID] [int] NULL,
	[ItemInfo] [varbinary](25) NULL,
	[ReceiveDate] [bigint] NULL,
	[ExpireDate] [bigint] NULL,
	[AccountIndex] [bigint] NOT NULL,
	[CharacterIndex] [bigint] NOT NULL,
	[ItemPeriodicTime] [int] NOT NULL,
PRIMARY KEY CLUSTERED 
(
	[AccountIndex] ASC,
	[CharacterIndex] ASC,
	[AuthCode] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON) ON [PRIMARY]
) ON [PRIMARY]
END;
GO

IF OBJECT_ID(N'dbo.PartyRenewaInfo', N'U') IS NULL
BEGIN
CREATE TABLE [dbo].[PartyRenewaInfo](
	[Id] [int] IDENTITY(1,1) NOT NULL,
	[LeaderName] [varchar](10) NULL,
	[CreateDate] [smalldatetime] NULL,
	[LastUseDate] [smalldatetime] NULL,
	[LastUseDateTime] [bigint] NULL
) ON [PRIMARY]
END;
GO

IF OBJECT_ID(N'dbo.PartyRenewalMemberList', N'U') IS NULL
BEGIN
CREATE TABLE [dbo].[PartyRenewalMemberList](
	[Name] [varchar](10) NULL,
	[cLevel] [int] NULL,
	[Class] [int] NULL,
	[LeaderName] [varchar](10) NULL
) ON [PRIMARY]
END;
GO

IF OBJECT_ID(N'dbo.PentagramJewel', N'U') IS NULL
BEGIN
CREATE TABLE [dbo].[PentagramJewel](
	[Account] [varchar](10) NOT NULL,
	[Name] [varchar](10) NOT NULL,
	[Type] [tinyint] NOT NULL,
	[Index] [tinyint] NOT NULL,
	[Attribute] [tinyint] NOT NULL,
	[ItemSection] [tinyint] NOT NULL,
	[ItemType] [smallint] NOT NULL,
	[ItemLevel] [tinyint] NOT NULL,
	[OptionIndexRank1] [tinyint] NOT NULL,
	[OptionLevelRank1] [tinyint] NULL,
	[OptionIndexRank2] [tinyint] NOT NULL,
	[OptionLevelRank2] [tinyint] NULL,
	[OptionIndexRank3] [tinyint] NOT NULL,
	[OptionLevelRank3] [tinyint] NULL,
	[OptionIndexRank4] [tinyint] NOT NULL,
	[OptionLevelRank4] [tinyint] NULL,
	[OptionIndexRank5] [tinyint] NOT NULL,
	[OptionLevelRank5] [tinyint] NULL,
	[MasteryOptionIndex] [tinyint] NULL,
 CONSTRAINT [PK_PentagramJewel] PRIMARY KEY CLUSTERED 
(
	[Name] ASC,
	[Type] ASC,
	[Index] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON) ON [PRIMARY]
) ON [PRIMARY]
END;
GO

IF OBJECT_ID(N'dbo.PersonalShopRenewalList', N'U') IS NULL
BEGIN
CREATE TABLE [dbo].[PersonalShopRenewalList](
	[Account] [varchar](10) NULL,
	[Name] [varchar](10) NULL,
	[ShopName] [varchar](45) NULL,
	[Status] [int] NULL,
	[Items] [varbinary](2880) NULL,
	[SellType] [int] NULL,
	[CharacterIndex] [bigint] NOT NULL,
	[AccountIndex] [bigint] NOT NULL,
PRIMARY KEY CLUSTERED 
(
	[CharacterIndex] ASC,
	[AccountIndex] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON) ON [PRIMARY]
) ON [PRIMARY]
END;
GO

IF OBJECT_ID(N'dbo.T_CGuid', N'U') IS NULL
BEGIN
CREATE TABLE [dbo].[T_CGuid](
	[GUID] [int] IDENTITY(1,1) NOT NULL,
	[Name] [varchar](10) NOT NULL,
 CONSTRAINT [PK_T_CGuid] PRIMARY KEY CLUSTERED 
(
	[GUID] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON) ON [PRIMARY]
) ON [PRIMARY]
END;
GO

IF OBJECT_ID(N'dbo.T_FriendList', N'U') IS NULL
BEGIN
CREATE TABLE [dbo].[T_FriendList](
	[GUID] [int] NOT NULL,
	[FriendGuid] [int] NULL,
	[FriendName] [varchar](10) NULL,
	[Del] [tinyint] NULL
) ON [PRIMARY]
END;
GO

IF OBJECT_ID(N'dbo.T_FriendMail', N'U') IS NULL
BEGIN
CREATE TABLE [dbo].[T_FriendMail](
	[MemoIndex] [int] NOT NULL,
	[GUID] [int] NOT NULL,
	[FriendName] [varchar](10) NULL,
	[wDate] [smalldatetime] NOT NULL,
	[Subject] [varchar](50) NULL,
	[bRead] [bit] NOT NULL,
	[Memo] [varbinary](1000) NULL,
	[Photo] [binary](20) NULL,
	[Dir] [tinyint] NULL,
	[Act] [tinyint] NULL,
 CONSTRAINT [PK_T_FriendMemo] PRIMARY KEY CLUSTERED 
(
	[GUID] ASC,
	[MemoIndex] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON) ON [PRIMARY]
) ON [PRIMARY]
END;
GO

IF OBJECT_ID(N'dbo.T_FriendMain', N'U') IS NULL
BEGIN
CREATE TABLE [dbo].[T_FriendMain](
	[GUID] [int] NOT NULL,
	[Name] [varchar](10) NOT NULL,
	[FriendCount] [tinyint] NULL,
	[MemoCount] [int] NULL,
	[MemoTotal] [int] NULL,
 CONSTRAINT [PK_T_FriendMain] PRIMARY KEY CLUSTERED 
(
	[GUID] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON) ON [PRIMARY]
) ON [PRIMARY]
END;
GO

IF OBJECT_ID(N'dbo.T_PartyMatching', N'U') IS NULL
BEGIN
CREATE TABLE [dbo].[T_PartyMatching](
	[IdentNo] [bigint] IDENTITY(1,1) NOT NULL,
	[PartyLeaderName] [varchar](10) NULL,
	[Title] [varchar](40) NULL,
	[MinLevel] [smallint] NULL,
	[MaxLevel] [smallint] NULL,
	[CurMemberCount] [tinyint] NULL,
	[AcceptType] [tinyint] NULL,
	[nEnergyFaryEssentials] [smallint] NULL,
	[UsePassWord] [tinyint] NULL,
	[PassWord] [varchar](4) NULL,
	[LeaderChannel] [tinyint] NULL,
	[GensType] [tinyint] NULL,
	[LeaderLevel] [smallint] NULL,
	[LeaderClass] [tinyint] NULL,
	[RegDate] [datetime] NULL,
 CONSTRAINT [PK_T_PartyMatching] PRIMARY KEY CLUSTERED 
(
	[IdentNo] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, FILLFACTOR = 90) ON [PRIMARY]
) ON [PRIMARY]
END;
GO

IF OBJECT_ID(N'dbo.T_PartyMatchingRecruitInfo', N'U') IS NULL
BEGIN
CREATE TABLE [dbo].[T_PartyMatchingRecruitInfo](
	[Name] [varchar](10) NULL,
	[Title] [varchar](40) NULL,
	[MinLevel] [smallint] NULL,
	[MaxLevel] [smallint] NULL,
	[nEnergyFaryEssentials] [smallint] NULL,
	[AcceptType] [tinyint] NULL,
	[UsePassWord] [tinyint] NULL,
	[PassWord] [varchar](4) NULL
) ON [PRIMARY]
END;
GO

IF OBJECT_ID(N'dbo.T_WaitFriend', N'U') IS NULL
BEGIN
CREATE TABLE [dbo].[T_WaitFriend](
	[GUID] [int] NOT NULL,
	[FriendGuid] [int] NOT NULL,
	[FriendName] [varchar](10) NOT NULL
) ON [PRIMARY]
END;
GO

IF OBJECT_ID(N'dbo.T_WaitPartyMatching', N'U') IS NULL
BEGIN
CREATE TABLE [dbo].[T_WaitPartyMatching](
	[IdentNo] [bigint] IDENTITY(1,1) NOT NULL,
	[LeaderName] [varchar](10) NULL,
	[MemberName] [varchar](10) NULL,
	[Class] [tinyint] NULL,
	[MemberLevel] [smallint] NULL,
	[Energy] [smallint] NULL,
	[MemberDBNumber] [int] NULL,
	[JoinType] [smallint] NULL,
	[RegDate] [datetime] NULL,
 CONSTRAINT [PK_T_WaitPartyMatching] PRIMARY KEY CLUSTERED 
(
	[IdentNo] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, FILLFACTOR = 90) ON [PRIMARY]
) ON [PRIMARY]
END;
GO

IF OBJECT_ID(N'dbo.WingCoreItem', N'U') IS NULL
BEGIN
CREATE TABLE [dbo].[WingCoreItem](
	[coreSerial] [bigint] NOT NULL,
	[coreType] [int] NULL,
	[coreSlot] [int] NULL,
	[coreKey] [int] NULL,
	[coreInterface] [int] NULL,
	[coreItemIndex] [int] NULL,
	[itemInfo] [varbinary](25) NULL,
	[lastCharacterIndex] [bigint] NOT NULL,
	[coreItemLevel] [int] NOT NULL,
PRIMARY KEY CLUSTERED 
(
	[coreSerial] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON) ON [PRIMARY]
) ON [PRIMARY]
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.Character') AND c.name=N'cLevel')
    ALTER TABLE [dbo].[Character] ADD  CONSTRAINT [DF_Character_cLevel]  DEFAULT ((1)) FOR [cLevel];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.Character') AND c.name=N'LevelUpPoint')
    ALTER TABLE [dbo].[Character] ADD  CONSTRAINT [DF_Character_LevelUpPoint]  DEFAULT ((0)) FOR [LevelUpPoint];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.Character') AND c.name=N'Experience')
    ALTER TABLE [dbo].[Character] ADD  CONSTRAINT [DF_Character_Experience]  DEFAULT ((0)) FOR [Experience];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.Character') AND c.name=N'Leadership')
    ALTER TABLE [dbo].[Character] ADD  CONSTRAINT [DF__Character__Leade__7A672E12]  DEFAULT ((0)) FOR [Leadership];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.Character') AND c.name=N'Money')
    ALTER TABLE [dbo].[Character] ADD  CONSTRAINT [DF_Character_Money]  DEFAULT ((0)) FOR [Money];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.Character') AND c.name=N'MapDir')
    ALTER TABLE [dbo].[Character] ADD  CONSTRAINT [DF_Character_MapDir]  DEFAULT ((0)) FOR [MapDir];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.Character') AND c.name=N'PkCount')
    ALTER TABLE [dbo].[Character] ADD  CONSTRAINT [DF_Character_PkCount]  DEFAULT ((0)) FOR [PkCount];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.Character') AND c.name=N'PkLevel')
    ALTER TABLE [dbo].[Character] ADD  CONSTRAINT [DF_Character_PkLevel]  DEFAULT ((3)) FOR [PkLevel];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.Character') AND c.name=N'PkTime')
    ALTER TABLE [dbo].[Character] ADD  CONSTRAINT [DF_Character_PkTime]  DEFAULT ((0)) FOR [PkTime];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.Character') AND c.name=N'CtlCode')
    ALTER TABLE [dbo].[Character] ADD  CONSTRAINT [DF_Character_CtlCode]  DEFAULT ((0)) FOR [CtlCode];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.Character') AND c.name=N'DbVersion')
    ALTER TABLE [dbo].[Character] ADD  CONSTRAINT [DF__Character__DbVer__787EE5A0]  DEFAULT ((0)) FOR [DbVersion];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.Character') AND c.name=N'Quest')
    ALTER TABLE [dbo].[Character] ADD  CONSTRAINT [DF__Character__Quest__797309D9]  DEFAULT ((0)) FOR [Quest];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.Character') AND c.name=N'ChatLimitTime')
    ALTER TABLE [dbo].[Character] ADD  CONSTRAINT [DF__Character__ChatL__7B5B524B]  DEFAULT ((0)) FOR [ChatLimitTime];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.Character') AND c.name=N'FruitPoint')
    ALTER TABLE [dbo].[Character] ADD  CONSTRAINT [DF_Character_FruitPoint]  DEFAULT ((0)) FOR [FruitPoint];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.Character') AND c.name=N'FruitAddPoint')
    ALTER TABLE [dbo].[Character] ADD  CONSTRAINT [DF__Character__Fruit__4F67C174]  DEFAULT ((0)) FOR [FruitAddPoint];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.Character') AND c.name=N'FruitSubPoint')
    ALTER TABLE [dbo].[Character] ADD  CONSTRAINT [DF__Character__Fruit__505BE5AD]  DEFAULT ((0)) FOR [FruitSubPoint];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.Character') AND c.name=N'ResetCount')
    ALTER TABLE [dbo].[Character] ADD  CONSTRAINT [DF__Character__Reset__515009E6]  DEFAULT ((0)) FOR [ResetCount];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.Character') AND c.name=N'MasterResetCount')
    ALTER TABLE [dbo].[Character] ADD  CONSTRAINT [DF__Character__Maste__7CF981FA]  DEFAULT ((0)) FOR [MasterResetCount];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.Character') AND c.name=N'ExtInventory')
    ALTER TABLE [dbo].[Character] ADD  CONSTRAINT [DF__Character__ExtIn__40E497F3]  DEFAULT ((0)) FOR [ExtInventory];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.Character') AND c.name=N'LastGateIndex')
    ALTER TABLE [dbo].[Character] ADD  DEFAULT ((-1)) FOR [LastGateIndex];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.Character') AND c.name=N'GiantMountType')
    ALTER TABLE [dbo].[Character] ADD  DEFAULT ((0)) FOR [GiantMountType];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.Character') AND c.name=N'GiantMountStatus')
    ALTER TABLE [dbo].[Character] ADD  DEFAULT ((0)) FOR [GiantMountStatus];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.GremoryCase') AND c.name=N'AccountIndex')
    ALTER TABLE [dbo].[GremoryCase] ADD  DEFAULT ((-1)) FOR [AccountIndex];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.GremoryCase') AND c.name=N'CharacterIndex')
    ALTER TABLE [dbo].[GremoryCase] ADD  DEFAULT ((-1)) FOR [CharacterIndex];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.GremoryCase') AND c.name=N'ItemPeriodicTime')
    ALTER TABLE [dbo].[GremoryCase] ADD  DEFAULT ((0)) FOR [ItemPeriodicTime];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.PentagramJewel') AND c.name=N'Index')
    ALTER TABLE [dbo].[PentagramJewel] ADD  CONSTRAINT [DF_PentagramJewel_Index]  DEFAULT ((255)) FOR [Index];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.PentagramJewel') AND c.name=N'Attribute')
    ALTER TABLE [dbo].[PentagramJewel] ADD  CONSTRAINT [DF_PentagramJewel_Attribute]  DEFAULT ((255)) FOR [Attribute];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.PentagramJewel') AND c.name=N'ItemSection')
    ALTER TABLE [dbo].[PentagramJewel] ADD  CONSTRAINT [DF_PentagramJewel_ItemSection]  DEFAULT ((255)) FOR [ItemSection];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.PentagramJewel') AND c.name=N'ItemType')
    ALTER TABLE [dbo].[PentagramJewel] ADD  CONSTRAINT [DF_PentagramJewel_ItemType]  DEFAULT ((511)) FOR [ItemType];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.PentagramJewel') AND c.name=N'OptionIndexRank1')
    ALTER TABLE [dbo].[PentagramJewel] ADD  CONSTRAINT [DF_PentagramJewel_OptionIndexRank1]  DEFAULT ((255)) FOR [OptionIndexRank1];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.PentagramJewel') AND c.name=N'OptionIndexRank2')
    ALTER TABLE [dbo].[PentagramJewel] ADD  CONSTRAINT [DF_PentagramJewel_OptionIndexRank2]  DEFAULT ((255)) FOR [OptionIndexRank2];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.PentagramJewel') AND c.name=N'OptionIndexRank3')
    ALTER TABLE [dbo].[PentagramJewel] ADD  CONSTRAINT [DF_PentagramJewel_OptionIndexRank3]  DEFAULT ((255)) FOR [OptionIndexRank3];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.PentagramJewel') AND c.name=N'OptionIndexRank4')
    ALTER TABLE [dbo].[PentagramJewel] ADD  CONSTRAINT [DF_PentagramJewel_OptionIndexRank4]  DEFAULT ((255)) FOR [OptionIndexRank4];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.PentagramJewel') AND c.name=N'OptionIndexRank5')
    ALTER TABLE [dbo].[PentagramJewel] ADD  CONSTRAINT [DF_PentagramJewel_OptionIndexRank5]  DEFAULT ((255)) FOR [OptionIndexRank5];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.PersonalShopRenewalList') AND c.name=N'CharacterIndex')
    ALTER TABLE [dbo].[PersonalShopRenewalList] ADD  DEFAULT ((-1)) FOR [CharacterIndex];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.PersonalShopRenewalList') AND c.name=N'AccountIndex')
    ALTER TABLE [dbo].[PersonalShopRenewalList] ADD  DEFAULT ((-1)) FOR [AccountIndex];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.T_FriendList') AND c.name=N'Del')
    ALTER TABLE [dbo].[T_FriendList] ADD  CONSTRAINT [DF_T_FriendList_Del]  DEFAULT ((0)) FOR [Del];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.T_FriendMail') AND c.name=N'MemoIndex')
    ALTER TABLE [dbo].[T_FriendMail] ADD  CONSTRAINT [DF_T_FriendMemo_MemoIndex]  DEFAULT ((10)) FOR [MemoIndex];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.T_FriendMail') AND c.name=N'wDate')
    ALTER TABLE [dbo].[T_FriendMail] ADD  CONSTRAINT [DF_T_FriendMemo_wDate]  DEFAULT (getdate()) FOR [wDate];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.T_FriendMail') AND c.name=N'bRead')
    ALTER TABLE [dbo].[T_FriendMail] ADD  CONSTRAINT [DF_T_FriendMemo_MemoRead]  DEFAULT ((0)) FOR [bRead];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.T_FriendMail') AND c.name=N'Dir')
    ALTER TABLE [dbo].[T_FriendMail] ADD  CONSTRAINT [DF_T_FriendMemo_Dir]  DEFAULT ((0)) FOR [Dir];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.T_FriendMail') AND c.name=N'Act')
    ALTER TABLE [dbo].[T_FriendMail] ADD  CONSTRAINT [DF_T_FriendMemo_Action]  DEFAULT ((0)) FOR [Act];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.T_FriendMain') AND c.name=N'MemoCount')
    ALTER TABLE [dbo].[T_FriendMain] ADD  CONSTRAINT [DF_T_FriendMain_MemoCount]  DEFAULT ((10)) FOR [MemoCount];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.T_FriendMain') AND c.name=N'MemoTotal')
    ALTER TABLE [dbo].[T_FriendMain] ADD  CONSTRAINT [DF_T_FriendMain_MemoTotal]  DEFAULT ((0)) FOR [MemoTotal];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.WingCoreItem') AND c.name=N'coreSerial')
    ALTER TABLE [dbo].[WingCoreItem] ADD  DEFAULT (CONVERT([bigint],0xFFFFFFFFFFFFFFFF)) FOR [coreSerial];
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.WingCoreItem') AND c.name=N'coreItemLevel')
    ALTER TABLE [dbo].[WingCoreItem] ADD  DEFAULT ((0)) FOR [coreItemLevel];
GO

IF OBJECT_ID(N'dbo.GremoryCaseAddItem', N'P') IS NULL
    EXEC(N'CREATE PROCEDURE [dbo].[GremoryCaseAddItem]
	@szAccount varchar(10),
	@szName	varchar(10),
	@AccountIndex bigint,
	@CharacterIndex bigint,
	@StorageType tinyint,
	@RewardSource tinyint,
	@ItemID int,
	@ItemPeriodicTime int,
	@ItemInfo varbinary(25),
	@ReceiveDate bigint,
	@ExpireDate bigint
AS
BEGIN
	SET NOCOUNT ON;

	DECLARE @ItemsInStorage int
	SET @ItemsInStorage = (SELECT COUNT(*) FROM GremoryCase WHERE AccountIndex = @AccountIndex AND ((CharacterIndex = @CharacterIndex AND StorageType = 2 OR StorageType = 3 OR StorageType = 4) OR StorageType = 1))

	IF (@ItemsInStorage >= 50 AND @StorageType <> 4 OR @ItemsInStorage >= 150 AND @StorageType = 4)
	BEGIN
		WHILE (@ItemsInStorage >= 50 AND @StorageType <> 4 OR @ItemsInStorage >= 150 AND @StorageType = 4)
		BEGIN
			DELETE FROM GremoryCase WHERE AccountIndex = @AccountIndex AND ((CharacterIndex = @CharacterIndex AND StorageType = 2 OR StorageType = 3 OR StorageType = 4) OR StorageType = 1) AND ReceiveDate = 
			(SELECT MIN(ReceiveDate) FROM GremoryCase WHERE AccountIndex = @AccountIndex AND ((CharacterIndex = @CharacterIndex AND StorageType = 2 OR StorageType = 3 OR StorageType = 4) OR StorageType = 1))
			SET @ItemsInStorage = @ItemsInStorage - 1
		END
	END
	
	DECLARE @FreeItemGUID int
	SET @FreeItemGUID = 0

	WHILE (1 = 1)
	BEGIN
		IF NOT EXISTS (SELECT * FROM GremoryCase WHERE AccountIndex = @AccountIndex AND ((CharacterIndex = @CharacterIndex AND StorageType = 2 OR StorageType = 3 OR StorageType = 4) OR StorageType = 1) AND ItemGUID = @FreeItemGUID)
		BEGIN
			BREAK
		END
		SET @FreeItemGUID = @FreeItemGUID + 1
	END

	DECLARE @FreeAuthCode int
	SET @FreeAuthCode = 0

	WHILE (1 = 1)
	BEGIN
		SET @FreeAuthCode = ROUND(((2000000000 - 1 -1) * RAND() + 1), 0)
		IF NOT EXISTS (SELECT * FROM GremoryCase WHERE AuthCode = @FreeAuthCode)
		BEGIN
			BREAK
		END
	END

	INSERT INTO GremoryCase (Account, Name, StorageType, RewardSource, ItemGUID, AuthCode, ItemID,ItemPeriodicTime, ItemInfo, ReceiveDate, ExpireDate,AccountIndex,CharacterIndex) VALUES
	(@szAccount, @szName, @StorageType, @RewardSource, @FreeItemGUID, @FreeAuthCode, @ItemID,@ItemPeriodicTime,@ItemInfo, @ReceiveDate, @ExpireDate,@AccountIndex,@CharacterIndex)

	SELECT @FreeItemGUID AS ItemGUID, @FreeAuthCode AS AuthCode
END');
GO

IF OBJECT_ID(N'dbo.WZ_DeletePartyMatchingList', N'P') IS NULL
    EXEC(N'/**dbo.WZ_DeletePartyMatchingList***********************************************************
TITLE	 : 
Project  : 
CALL     : 
DATABASE : 
TABLES   : 
EX       :
INPUT		:
OUTPUT		: 
REVERSION
------------------------------------------------------
    Date            Author          Description
------------------------------------------------------
	2012-10-23	김대원			처음작성
------------------------------------------------------
*****************************************************************************/
CREATE procedure [dbo].[WZ_DeletePartyMatchingList]
   @PartyLeaderName varchar(10)
as 
BEGIN
	SET NOCOUNT ON
	SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED

      	delete dbo.T_PartyMatching where PartyLeaderName = @PartyLeaderName
   
END');
GO

IF OBJECT_ID(N'dbo.WZ_DeleteWaitPartyMatchingList', N'P') IS NULL
    EXEC(N'/**dbo.WZ_DeleteWaitPartyMatchingList***********************************************************
TITLE	 : 
Project  : 
CALL     : 
DATABASE : 
TABLES   : 
EX       :
INPUT		:
OUTPUT		: 
REVERSION
------------------------------------------------------
    Date            Author          Description
------------------------------------------------------
	2012-10-23	김대원			처음작성
------------------------------------------------------
*****************************************************************************/
CREATE procedure [dbo].[WZ_DeleteWaitPartyMatchingList]
   @MemberName varchar(10)
as 
BEGIN
	SET NOCOUNT ON
	SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED

      	delete dbo.T_WaitPartyMatching where MemberName = @MemberName
END');
GO

IF OBJECT_ID(N'dbo.WZ_DelMail', N'P') IS NULL
    EXEC(N'CREATE procedure [dbo].[WZ_DelMail]
	@Name varchar(10),  @MemoIndex int
as 

BEGIN
	DECLARE @ErrorCode int
	DECLARE @UserGuid  int

	SET	XACT_ABORT ON
	Set	nocount on 	

	SET @ErrorCode = 0

	-- Name GUID가 존재하는가?
	if NOT EXISTS ( select GUID FROM T_FriendMain where Name=@Name)
	  BEGIN
		SET @ErrorCode = 2
		GOTO EndProc

	  END
	else
	  BEGIN
		select @UserGuid = GUID FROM T_FriendMain where Name=@Name
	
		IF ( @@Error  <> 0   )
		begin
			SET @ErrorCode = 3
			GOTO EndProc
		end
	
	  END

	if NOT EXISTS ( select MemoIndex FROM T_FriendMail  where MemoIndex=@MemoIndex AND GUID=@UserGuid)
	  BEGIN
		SET @ErrorCode = 4
		GOTO EndProc
	  END

	BEGIN TRAN

	-- 메일을 삭제시킨다.
	DELETE FROM T_FriendMail where MemoIndex=@MemoIndex AND GUID=@UserGuid
	IF ( @@Error  <> 0 )
		SET @ErrorCode	= 5
	else 
	  BEGIN
		update T_FriendMain set MemoTotal=MemoTotal-1 where GUID = @UserGuid
		IF ( @@Error  <> 0 )
		begin
			SET @ErrorCode	= 6
		end
	  END

	IF ( @ErrorCode  <> 0 )
	  BEGIN
		ROLLBACK TRAN
	  END
	ELSE
	  BEGIN
		COMMIT TRAN
		SET @ErrorCode	= 1
	  END
	
EndProc:

	SET	XACT_ABORT OFF
	Set		nocount off
	select @ErrorCode
END');
GO

IF OBJECT_ID(N'dbo.WZ_FriendAdd', N'P') IS NULL
    EXEC(N'-- 친구 목록에 추가한다.
/* 에러 : 
 1 : 성공
 2 : 이미 친구 리스트에 등록되어 있다
 3 : 나의  GUID가 존재하지 않는다.
 4 : 나의 GUID를 얻는데 실패했다.
 5 : 친구의 GUID가 존재하지 않는다.
 6 : 친구의 GUID를 얻는데 실패했다.
*/
CREATE procedure [dbo].[WZ_FriendAdd]
	@Name varchar(10),  @FriendName varchar(10)

as 

BEGIN
	DECLARE @ErrorCode int
	DECLARE @UserGuid  int
	DECLARE @FriendGuid  int

	Set		nocount on 	
	SET	XACT_ABORT ON


	SET @ErrorCode = 0

	-- FriendName GUID가 존재하는가?
	if NOT EXISTS ( select GUID FROM T_FriendMain where Name=@FriendName )
	  BEGIN
		SET @ErrorCode = 5
		GOTO EndProc
	  END
 	ELSE
	  BEGIN
		select @FriendGuid = GUID FROM T_FriendMain where Name=@FriendName

		IF ( @@Error  <> 0 )
		begin
			SET @ErrorCode = 6
			GOTO EndProc
		end

	end


	-- Name GUID가 존재하는가?
	if NOT EXISTS ( select GUID FROM T_FriendMain where Name=@Name)
	  BEGIN
		SET @ErrorCode = 3
		GOTO EndProc

	  END
	else
	  BEGIN
		select @UserGuid = GUID FROM T_FriendMain where Name=@Name
	
		IF ( @@Error  <> 0   )
		begin
			SET @ErrorCode = 4
			GOTO EndProc
		end
	
	  END

	-- 이미 친구리스트에 등록되어 있다면 취소시킨다.
	if EXISTS (SELECT GUID FROM T_FriendList where GUID = @UserGuid AND FriendGuid = @FriendGuid  )
	begin
		SET @ErrorCode = 2
		GOTO EndProc
	end

	/*-- 이미 친구리스트에 등록되어 있다면 취소시킨다.
	if EXISTS (SELECT GUID FROM T_FriendList where GUID = @FriendGuid AND FriendGuid = @UserGuid  )
	begin
		SET @ErrorCode = 2
		GOTO EndProc
	end
	*/
	BEGIN TRAN

	-- 친구를 추가시킨다.
	INSERT INTO T_FriendList (GUID, FriendGuid, FriendName ) 
		VALUES ( @UserGuid, @FriendGuid, @FriendName)
	
	IF ( @@Error  <> 0 )
		SET @ErrorCode	= @@Error
	else 
	  BEGIN
		DELETE FROM T_WaitFriend where GUID = @UserGuid AND FriendGuid = @FriendGuid
		IF ( @@Error  <> 0 )
		begin
			SET @ErrorCode	= @@Error
		end
	  END

	/*-- 다른 친구에 추가시킨다.
	INSERT INTO T_FriendList (GUID, FriendGuid, FriendName ) 
		VALUES ( @FriendGuid, @UserGuid,  @Name)

	IF ( @@Error  <> 0 )
		SET @ErrorCode	= @@Error
	else 
	  BEGIN
		DELETE FROM T_WaitFriend where GUID = @FriendGuid AND FriendGuid = @UserGuid
		IF ( @@Error  <> 0 )
		begin
			SET @ErrorCode	= @@Error
		end
	  END
*/
--EndTranProc:
	IF ( @ErrorCode  <> 0 )
	  BEGIN
		ROLLBACK TRAN
	  END
	ELSE
	  BEGIN
		COMMIT TRAN
		SET @ErrorCode	= 1
	  END
	


EndProc:

	SET	XACT_ABORT OFF
	Set		nocount off
	select @ErrorCode
END');
GO

IF OBJECT_ID(N'dbo.WZ_FriendDel', N'P') IS NULL
    EXEC(N'-- 친구를 목록에서 삭제한다.
CREATE procedure [dbo].[WZ_FriendDel]
	@Name varchar(10),  @FriendName varchar(10)

as 

BEGIN
	DECLARE @ErrorCode int
	DECLARE @UserGuid  int
	DECLARE @FriendGuid  int

	Set		nocount on

	SET @ErrorCode = 0

	-- 나의 GUID를 얻는다.
	if NOT EXISTS ( select GUID FROM T_FriendMain where Name=@Name)
	  BEGIN
		SET @ErrorCode = 3
		GOTO EndProc

	  END
	else
	  BEGIN
		select @UserGuid = GUID FROM T_FriendMain where Name=@Name
	
		IF ( @@Error  <> 0   )
		begin
			SET @ErrorCode = 4
		end

	  END

	-- 친구의 GUID를 얻는다.
	if NOT EXISTS ( select GUID FROM T_FriendMain where Name=@FriendName )
	  BEGIN
		SET @ErrorCode = 5
		GOTO EndProc
	  END
 	ELSE
	  BEGIN
		select @FriendGuid = GUID FROM T_FriendMain where Name=@FriendName

		IF ( @@Error  <> 0 )
		begin
			SET @ErrorCode = 6
		end

	end

	-- 친구리스트에 등록되어 있는지 체크한다.
	if NOT EXISTS (SELECT GUID FROM T_FriendList where GUID = @UserGuid AND FriendGuid = @FriendGuid  )
	begin
		SET @ErrorCode = 2
		GOTO EndProc
	end
	
	-- 삭제한다.
	DELETE FROM T_FriendList where GUID = @UserGuid AND FriendGuid = @FriendGuid  
	
	IF ( @@Error  <> 0 )
		SET @ErrorCode	= @@Error
	else SET @ErrorCode	= 1

	IF( @ErrorCode = 1 )
	BEGIN
		UPDATE T_FriendList SET Del=1 where GUID=@FriendGuid AND FriendGuid=@UserGuid
	END

EndProc:

	Set		nocount off
	select @ErrorCode
END');
GO

IF OBJECT_ID(N'dbo.WZ_GetPartyMatchingList', N'P') IS NULL
    EXEC(N'/**dbo.WZ_GetPartyMatchingList***********************************************************
TITLE	 : 
Project  : 
CALL     : 
DATABASE : 
TABLES   : 
EX       :
INPUT		:
OUTPUT		: 
REVERSION
------------------------------------------------------
    Date            Author          Description
------------------------------------------------------
	2012-10-23	김대원			처음작성
------------------------------------------------------
*****************************************************************************/
create procedure [dbo].[WZ_GetPartyMatchingList]
   @page int,
   @pageSize int
as 
BEGIN

	SET NOCOUNT ON
	SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED

	DECLARE @nTemp int, @nPageSize int
       DECLARE @lastIdentNo int

       set @nTemp = (((@page - 1) * @pageSize) + 1) 
       set @nPageSize = @pageSize

       set ROWCOUNT @nTemp

       select @lastIdentNo = IdentNo from dbo.T_PartyMatching order by IdentNo desc

       set ROWCOUNT @nPageSize
  
       select  
	   IdentNo, PartyLeaderName, Title, MinLevel, MaxLevel,  CurMemberCount, AcceptType,nEnergyFaryEssentials, UsePassWord, 
	   PassWord, LeaderChannel, GensType, LeaderLevel, LeaderClass, RegDate
	   from dbo.T_PartyMatching where IdentNo <= @lastIdentNo 
       order by IdentNo desc  
    
 end');
GO

IF OBJECT_ID(N'dbo.WZ_GetPartyMatchingListCount', N'P') IS NULL
    EXEC(N'/**dbo.WZ_GetPartyMatchingListCount***********************************************************
TITLE	 : 
Project  : 
CALL     : 
DATABASE : 
TABLES   : 
EX       :
INPUT		:
OUTPUT		: 
REVERSION
------------------------------------------------------
    Date            Author          Description
------------------------------------------------------
	2012-10-23	김대원			처음작성
------------------------------------------------------
*****************************************************************************/
CREATE    PROCEDURE [dbo].[WZ_GetPartyMatchingListCount]
AS
	SET NOCOUNT ON
	SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED

       select count(*) as Count  from dbo.T_PartyMatching');
GO

IF OBJECT_ID(N'dbo.WZ_GetPartyMatchingListJoinAble', N'P') IS NULL
    EXEC(N'/**dbo.WZ_GetPartyMatchingListJoinAble***********************************************************
TITLE	 : 
Project  : 
CALL     : 
DATABASE : 
TABLES   : 
EX       :
INPUT		:
OUTPUT		: 
REVERSION
------------------------------------------------------
    Date            Author          Description
------------------------------------------------------
	2012-10-23	김대원			처음작성
------------------------------------------------------
*****************************************************************************/
CREATE procedure [dbo].[WZ_GetPartyMatchingListJoinAble]
   @UserLevel smallint,
   @Class tinyint,
   @Gens tinyint,
   @page int,
   @pageSize int
as 
BEGIN
	SET NOCOUNT ON
	SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED

       DECLARE @nTemp int, @nPageSize int
       DECLARE @lastIdentNo int

      set @nTemp = (((@page - 1) * @pageSize) + 1) 
       set @nPageSize = @pageSize

       set ROWCOUNT @nTemp

       select @lastIdentNo = IdentNo  from dbo.T_PartyMatching  where  MinLevel <= @UserLevel and (MaxLevel >= @UserLevel  or MaxLevel = 0)
       and CurMemberCount < 5 
       and UsePassWord = 0 
       order by IdentNo desc

       set ROWCOUNT @nPageSize
  
       select  
	   IdentNo, PartyLeaderName, Title, MinLevel, MaxLevel, CurMemberCount, AcceptType,nEnergyFaryEssentials, UsePassWord, 
	   PassWord, LeaderChannel, GensType, LeaderLevel, LeaderClass, RegDate
	   from dbo.T_PartyMatching
       where  MinLevel <= @UserLevel and (MaxLevel >= @UserLevel  or MaxLevel = 0)
       and CurMemberCount < 5 and IdentNo <= @lastIdentNo 
       and UsePassWord = 0 
       order by IdentNo desc  
SET NOCOUNT OFF
    
 end');
GO

IF OBJECT_ID(N'dbo.WZ_GetPartyMatchingListJoinAbleTotalCount', N'P') IS NULL
    EXEC(N'CREATE procedure [dbo].[WZ_GetPartyMatchingListJoinAbleTotalCount]
   @UserLevel smallint,
   @Class tinyint,
   @Gens tinyint
as 
  BEGIN
SET NOCOUNT ON
       select count(*) as nCount  from T_PartyMatching where  MinLevel <= @UserLevel and (MaxLevel >= @UserLevel  or MaxLevel = 0)
        and CurMemberCount < 5 and UsePassWord = 0 
SET NOCOUNT OFF
    
 end');
GO

IF OBJECT_ID(N'dbo.WZ_GetPartyMatchingListKeyword', N'P') IS NULL
    EXEC(N'/**dbo.WZ_GetPartyMatchingListKeyword***********************************************************
TITLE	 : 
Project  : 
CALL     : 
DATABASE : 
TABLES   : 
EX       :
INPUT		:
OUTPUT		: 
REVERSION
------------------------------------------------------
    Date            Author          Description
------------------------------------------------------
	2012-10-23	김대원			처음작성
------------------------------------------------------
*****************************************************************************/
CREATE procedure [dbo].[WZ_GetPartyMatchingListKeyword]
   @page int,
   @pageSize int,
   @keyword varchar(10)
as 
BEGIN

	SET NOCOUNT ON
	SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED

	DECLARE @nTemp int, @nPageSize int
       DECLARE @lastIdentNo int


       set @nTemp = (((@page - 1) * @pageSize) + 1) 
       set @nPageSize = @pageSize

       set ROWCOUNT @nTemp

       set @keyword = rtrim(replace(@keyword,'' '',''''))
       set @keyword = ''%'' + @keyword + ''%''

       select @lastIdentNo = IdentNo from dbo.T_PartyMatching  where replace(Title,'' '','''')  like @keyword order by IdentNo desc

       set ROWCOUNT @nPageSize
  
       select  
	   IdentNo, PartyLeaderName, Title, MinLevel, MaxLevel, CurMemberCount, AcceptType,nEnergyFaryEssentials, UsePassWord, 
	   PassWord, LeaderChannel, GensType, LeaderLevel, LeaderClass, RegDate
	   from dbo.T_PartyMatching where IdentNo <= @lastIdentNo and replace(Title,'' '','''') like @keyword
       order by IdentNo desc  
    
 end');
GO

IF OBJECT_ID(N'dbo.WZ_GetPartyMatchingPassWordInfo', N'P') IS NULL
    EXEC(N'CREATE    PROCEDURE [dbo].[WZ_GetPartyMatchingPassWordInfo]
   @Name	 varchar(10)
as 
BEGIN

	SET NOCOUNT ON
	SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED

       select top 1 PassWord,UsePassWord,AcceptType,Title,GensType  from T_PartyMatching where PartyLeaderName = @Name

END');
GO

IF OBJECT_ID(N'dbo.WZ_GetPartyMatchingRandom', N'P') IS NULL
    EXEC(N'CREATE procedure [dbo].[WZ_GetPartyMatchingRandom]
   @UserLevel smallint,
   @Class         tinyint,
   @GensType    tinyint
as 
BEGIN

           SET NOCOUNT ON
           SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED

           select top 1 
           PartyLeaderName
           from dbo.T_PartyMatching where MinLevel <= @UserLevel and (MaxLevel >= @UserLevel  or MaxLevel = 0)
			 and CurMemberCount < 5   and UsePassWord = 0
           order by newid()
  END');
GO

IF OBJECT_ID(N'dbo.WZ_GetPartyMatchingWaitList', N'P') IS NULL
    EXEC(N'/**dbo.WZ_GetPartyMatchingWaitList***********************************************************
TITLE	 : 
Project  : 
CALL     : 
DATABASE : 
TABLES   : 
EX       :
INPUT		:
OUTPUT		: 
REVERSION
------------------------------------------------------
    Date            Author          Description
------------------------------------------------------
	2012-10-23	김대원			처음작성
------------------------------------------------------
*****************************************************************************/
CREATE    PROCEDURE [dbo].[WZ_GetPartyMatchingWaitList]
   @Name	 varchar(10)
as 
BEGIN

	SET NOCOUNT ON
	SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED

	select top 1 LeaderName from dbo.T_WaitPartyMatching where MemberName = @Name
   
END');
GO

IF OBJECT_ID(N'dbo.WZ_GetPartyMatchingWaitListForLeader', N'P') IS NULL
    EXEC(N'/**dbo.WZ_GetPartyMatchingWaitListForLeader***********************************************************
TITLE	 : 
Project  : 
CALL     : 
DATABASE : 
TABLES   : 
EX       :
INPUT		:
OUTPUT		: 
REVERSION
------------------------------------------------------
    Date            Author          Description
------------------------------------------------------
	2012-10-23	김대원			처음작성
------------------------------------------------------
*****************************************************************************/
CREATE    PROCEDURE [dbo].[WZ_GetPartyMatchingWaitListForLeader]
   @Name	 varchar(10)
as 
BEGIN

	SET NOCOUNT ON
	SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED

	select top 80 MemberName, Class, MemberLevel, JoinType from dbo.T_WaitPartyMatching where LeaderName = @Name
   
END');
GO

IF OBJECT_ID(N'dbo.WZ_GetPartyMatchingWaitMemberInfo', N'P') IS NULL
    EXEC(N'/****************************************************************
TITLE    : 

EX       : EXEC [WZ_GetPartyMatchingWaitMemberInfo] 

PROJECT  : MU 

REVERSION:
-------------------------------------------------------------------
DATE		Author		Description		
-------------------------------------------------------------------	
2015-07-30	정래희		최초생성
-------------------------------------------------------------------	
*****************************************************************/
CREATE PROCEDURE [dbo].[WZ_GetPartyMatchingWaitMemberInfo]
	@Name	VARCHAR(10)
AS
SET NOCOUNT ON
SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED

SELECT Class, MemberLevel 
FROM dbo.T_WaitPartyMatching 
WHERE MemberName = @Name');
GO

IF OBJECT_ID(N'dbo.WZ_InsertPartyMatchingList', N'P') IS NULL
    EXEC(N'/**dbo.WZ_InsertPartyMatchingList***********************************************************
TITLE	 : 
Project  : 
CALL     : 
DATABASE : 
TABLES   : 
EX       :
INPUT		:
OUTPUT		: 
REVERSION
------------------------------------------------------
    Date            Author          Description
------------------------------------------------------
	2012-10-23	김대원			처음작성
------------------------------------------------------
*****************************************************************************/
CREATE procedure [dbo].[WZ_InsertPartyMatchingList]
   @PartyLeaderName varchar(10),
   @Title varchar(40),
   @PassWord varchar(4),
   @MinLevel	smallint,
   @MaxLevel smallint,
   @CurMemberCount tinyint,
   @UsePassWord tinyint,
   @AcceptType tinyint,
   @LeaderChannel tinyint,
   @GensType tinyint,
   @LeaderLevel smallint,
   @LeaderClass tinyint,
   @nEnergyFaryEssentials smallint
as 
BEGIN

	SET NOCOUNT ON
	SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED

	--- 변수선언
	DECLARE @aErrNo INT, 
			@aRowCnt INT

	--- 변수초기화
	SELECT @aErrNo = 0, @aRowCnt = 0   -- 한줄에초기화


	IF EXISTS (SELECT TOP 1 * FROM dbo.T_PartyMatching where PartyLeaderName = @PartyLeaderName)
    BEGIN

		BEGIN TRANSACTION
		BEGIN

			-- 재등록이 되는거기때문에 업데이트 대신 삭제후 추가한다.
			delete T_PartyMatching where PartyLeaderName= @PartyLeaderName
			SELECT @aErrNo = @@ERROR,  @aRowCnt = @@ROWCOUNT
			IF  @aErrNo <> 0 OR @aRowCnt = 0
			BEGIN
				ROLLBACK TRAN
				RETURN
			END		

			insert into dbo.T_PartyMatching(PartyLeaderName,Title,MinLevel,MaxLevel,CurMemberCount,PassWord,UsePassWord,AcceptType,nEnergyFaryEssentials
			,LeaderChannel,GensType,  LeaderLevel ,LeaderClass,RegDate)
			values(@PartyLeaderName,@Title,@MinLevel,@MaxLevel,@CurMemberCount,@PassWord,@UsePassWord,@AcceptType,@nEnergyFaryEssentials
				,@LeaderChannel,@GensType, @LeaderLevel ,   @LeaderClass,GetDate())
			SELECT @aErrNo = @@ERROR,  @aRowCnt = @@ROWCOUNT
			IF  @aErrNo <> 0 OR @aRowCnt = 0
			BEGIN
				ROLLBACK TRAN
				RETURN
			END		

		END
		COMMIT TRANSACTION

		select 1 as result

    END
    ELSE
    BEGIN

	insert into dbo.T_PartyMatching(PartyLeaderName,Title,MinLevel,MaxLevel,CurMemberCount,PassWord,UsePassWord,AcceptType,nEnergyFaryEssentials
	,LeaderChannel,GensType,  LeaderLevel ,LeaderClass,RegDate)

	values(@PartyLeaderName,@Title,@MinLevel,@MaxLevel,@CurMemberCount,@PassWord,@UsePassWord,@AcceptType,@nEnergyFaryEssentials
		,@LeaderChannel,@GensType,   @LeaderLevel , @LeaderClass,GetDate())
	select 0 as result

    END
       
   
END');
GO

IF OBJECT_ID(N'dbo.WZ_InsertWaitPartyMatching', N'P') IS NULL
    EXEC(N'/**dbo.WZ_InsertWaitPartyMatching***********************************************************
TITLE	 : 
Project  : 
CALL     : 
DATABASE : 
TABLES   : 
EX       :
INPUT		:
OUTPUT		: 
REVERSION
------------------------------------------------------
    Date            Author          Description
------------------------------------------------------
	2012-10-23	김대원			처음작성
------------------------------------------------------
*****************************************************************************/
CREATE procedure [dbo].[WZ_InsertWaitPartyMatching]
   @PartyLeaderName varchar(10),
   @MemberName varchar(10),
   @Class tinyint,
   @MemberLevel smallint,
   @MemberDBNumber int,
   @JoinType int
as 
BEGIN

	SET NOCOUNT ON
	SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED

	IF EXISTS (SELECT TOP 1 * FROM T_WaitPartyMatching where MemberName = @MemberName)
    BEGIN
            select -1 as result

    END
    ELSE
    BEGIN
	insert into dbo.T_WaitPartyMatching(LeaderName,MemberName,Class,MemberLevel,MemberDBNumber,JoinType,RegDate)
	values(@PartyLeaderName,@MemberName,@Class,@MemberLevel,@MemberDBNumber,@JoinType,GetDate())
        select 0 as result
    END
       
END');
GO

IF OBJECT_ID(N'dbo.WZ_UpdatePartyMatchingList', N'P') IS NULL
    EXEC(N'/****************************************************************
TITLE    : 

EX       : EXEC [WZ_UpdatePartyMatchingList] 

PROJECT  : MU 

REVERSION:
-------------------------------------------------------------------
DATE		Author		Description		
-------------------------------------------------------------------	
2015-07-30	정래희		최초생성
-------------------------------------------------------------------	
*****************************************************************/
CREATE PROCEDURE [dbo].[WZ_UpdatePartyMatchingList]
   @OldLeaderName varchar(10)
   ,@NewLeaderName varchar(10)
   ,@LeaderChannel tinyint
   ,@LeaderLevel smallint
   ,@LeaderClass tinyint
AS 
SET NOCOUNT ON

UPDATE T_PartyMatching 
SET 
	PartyLeaderName = @NewLeaderName
	,UsePassWord = 0
	,PassWord = ''''
	,LeaderChannel = @LeaderChannel
	,LeaderLevel = @LeaderLevel
	,LeaderClass = @LeaderClass
WHERE PartyLeaderName = @OldLeaderName');
GO

IF OBJECT_ID(N'dbo.WZ_UpdatePartyMatchingMemberCount', N'P') IS NULL
    EXEC(N'/**dbo.WZ_UpdatePartyMatchingMemberCount**************************************
TITLE	 : 
Project  : 
CALL     : 
DATABASE : 
TABLES   : 
EX       :
INPUT		:
OUTPUT		: 
REVERSION
------------------------------------------------------
    Date            Author          Description
------------------------------------------------------
	2012-10-23	김대원			처음작성
------------------------------------------------------
*****************************************************************************/
CREATE    PROCEDURE [dbo].[WZ_UpdatePartyMatchingMemberCount]
   @LeaderName	 varchar(10),
   @MemberCount tinyint
as 
BEGIN
	SET NOCOUNT ON
	SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED

     UPDATE dbo.T_PartyMatching SET CurMemberCount = @MemberCount where PartyLeaderName = @LeaderName
   
END');
GO

IF OBJECT_ID(N'dbo.WZ_UserGuidCreate', N'P') IS NULL
    EXEC(N'--
-- Definition for stored procedure WZ_UserGuidCreate : 
--

/*
-- ??? ?? GUID? ???? ???? GUID? ????.

*/
CREATE procedure [dbo].[WZ_UserGuidCreate]
	@Name varchar(10)
as 
BEGIN
	DECLARE @ErrorCode int
	DECLARE @UserGuid  int

	SET @ErrorCode = 1
	SET @UserGuid = -1

	SET	XACT_ABORT ON
	Set		nocount on 		


	-- GUID? ??????
	if EXISTS ( select GUID FROM T_CGuid where Name=@Name ) 
	  BEGIN
		SET @ErrorCode = 0
		goto EndProc
	  END

	BEGIN TRAN

	-- ???? ????? GUID? ????.
	INSERT INTO T_CGuid (Name) VALUES(@Name)

	IF ( @@Error  <> 0 )
	  BEGIN
		SET @ErrorCode	= 2
	  END
	ELSE 
	  BEGIN
		select @UserGuid = GUID FROM T_CGuid where Name=@Name
		IF ( @@Error  <> 0 )
		  BEGIN
			SET @ErrorCode	= 3
		  END
		ELSE 
		  BEGIN
			INSERT INTO T_FriendMain ( GUID, Name, FriendCount, MemoCount) VALUES(@UserGuid, @Name,1,10)
			IF ( @@Error  <> 0 )
				SET @ErrorCode	= 4
		  END
	  END

EndTranProc:
	IF ( @@Error  <> 0 )
		ROLLBACK TRAN
	ELSE COMMIT TRAN

EndProc:
	select @ErrorCode
	SET	XACT_ABORT OFF

	Set		nocount off
END');
GO

IF OBJECT_ID(N'dbo.WZ_WaitFriendAdd', N'P') IS NULL
    EXEC(N'/*  친구 대기 목록에 자신을 추가한다.
-- Name :자기 이름 
-- FriendName : 친구 이름

return : 
	0 : 성공,
 	2 : 유저 GUID 읽기 실패
       	3 : 친구 GUID 읽기 실패
	4 : 친구 추가 실패
	5 : 친구 찾기 실패
	6 : 친구 레벨이 6 이하다

-- ** 중복 추가되는 문제 해결해야 함
*/
CREATE procedure [dbo].[WZ_WaitFriendAdd]
	@Name varchar(10), @FriendName varchar(10)
as 
BEGIN
	DECLARE @ErrorCode int
	DECLARE @UserGuid  int
	DECLARE @FriendGuid  int
	DECLARE @FriendLevel  int

	SET NOCOUNT ON
	SET	XACT_ABORT ON
	

	SET @ErrorCode = 0

	-- GUID를 얻는다.
	if EXISTS (select  GUID FROM T_FriendMain where Name=@Name)
  	  BEGIN
		select @UserGuid = GUID FROM T_FriendMain where Name=@Name
		IF ( @@Error  <> 0 )
		BEGIN
			SET @ErrorCode	= 2
			GOTO EndProc
		END
	  END
	else
	  BEGIN
		SET @ErrorCode	= 3
		GOTO EndProc
	  END

	-- GUID를 얻는다.
	if EXISTS (select  GUID FROM T_FriendMain where Name=@FriendName)
	  BEGIN
		select @FriendGuid = GUID FROM T_FriendMain where Name=@FriendName
		IF ( @@Error  <> 0 )
		BEGIN
			SET @ErrorCode	= 4
			GOTO EndProc
		END
  	  END
	else
	  BEGIN
		SET @ErrorCode	= 5
		GOTO EndProc
  	  END

	-- 친구의 레벨을 얻는다. 
	select  @FriendLevel=cLevel FROM Character where Name=@FriendName
	IF( @@Error <> 0 )
	  begin
		SET @ErrorCode = 5		
		GOTO EndProc
	  end
	ELSE 
	  BEGIN
		-- 레벨이 6보다 작다면 
		if( @FriendLevel < 6 )
		  begin
			SET @ErrorCode = 6
			GOTO EndProc
		  end
	  END

	BEGIN TRAN

	-- 나의 친구 리스트에 추가시킨다.
	INSERT INTO T_FriendList (GUID, FriendGuid, FriendName ) 
		VALUES ( @UserGuid, @FriendGuid, @FriendName)
	
	IF ( @@Error  <> 0 )
	BEGIN
		SET @ErrorCode	= 7
		GOTO EndTranProc
	END

	-- 친구의 목록에 이미 등록되어 있다면..
	if EXISTS (SELECT GUID FROM T_FriendList where GUID = @FriendGuid AND FriendGuid =  @UserGuid )
	begin
		UPDATE T_FriendList SET Del=0 where GUID=@FriendGuid AND FriendGuid=@UserGuid
		SET @ErrorCode = 8
		GOTO EndTranProc
	end	

	-- 친구의 대기 목록에 등록해 놓는다
	INSERT INTO T_WaitFriend (GUID, FriendName, FriendGuid ) 
				VALUES ( @FriendGuid, @Name, @UserGuid)
	
	IF ( @@Error  <> 0 )
	BEGIN
		SET @ErrorCode	= 6
		GOTO EndTranProc
	END


EndTranProc:
	IF ( (@ErrorCode  = 0) OR (@ErrorCode  = 8) )
	  BEGIN
		COMMIT TRAN
	  END
	ELSE
	  BEGIN
		ROLLBACK TRAN
	  END
	
EndProc:

	SET	XACT_ABORT OFF

	SET NOCOUNT OFF

	select @ErrorCode
END');
GO

IF OBJECT_ID(N'dbo.WZ_WaitFriendDel', N'P') IS NULL
    EXEC(N'-- 친구를 목록에서 삭제한다.
CREATE procedure [dbo].[WZ_WaitFriendDel]
	@Name varchar(10),  @FriendName varchar(10)

as 

BEGIN
	DECLARE @ErrorCode int
	DECLARE @UserGuid  int
	DECLARE @FriendGuid  int

	Set		nocount on 	

	SET @ErrorCode = 0

	-- 나의 GUID를 얻는다.
	if NOT EXISTS ( select GUID FROM T_FriendMain where Name=@Name)
	  BEGIN
		SET @ErrorCode = 3
		GOTO EndProc

	  END
	else
	  BEGIN
		select @UserGuid = GUID FROM T_FriendMain where Name=@Name
	
		IF ( @@Error  <> 0   )
		begin
			SET @ErrorCode = 4
		end

	  END

	-- 친구의 GUID를 얻는다.
	if NOT EXISTS ( select GUID FROM T_FriendMain where Name=@FriendName )
	  BEGIN
		SET @ErrorCode = 5
		GOTO EndProc
	  END
 	ELSE
	  BEGIN
		select @FriendGuid = GUID FROM T_FriendMain where Name=@FriendName

		IF ( @@Error  <> 0 )
		begin
			SET @ErrorCode = 6
		end

	end

	-- 친구리스트에 등록되어 있는지 체크한다.
	if NOT EXISTS (SELECT GUID FROM T_WaitFriend where GUID = @UserGuid AND FriendGuid = @FriendGuid  )
	begin
		SET @ErrorCode = 2
		GOTO EndProc
	end
	
	-- 삭제한다.
	DELETE FROM T_WaitFriend where GUID = @UserGuid AND FriendGuid = @FriendGuid  
	
	IF ( @@Error  <> 0 )
		SET @ErrorCode	= @@Error

	-- ■ #BUG_FIX_20040421_03
	IF( @ErrorCode = 0 )
	BEGIN
		UPDATE T_FriendList SET Del=1 where GUID=@FriendGuid AND FriendGuid=@UserGuid
	END
	-- ■ #BUG_FIX_20040421_03	

EndProc:

	Set		nocount off
	select @ErrorCode
END');
GO

IF OBJECT_ID(N'dbo.WZ_WriteMail', N'P') IS NULL
    EXEC(N'/******************************************************************************
**	Name : 
**	Desc : 편지를 저장한다.

			return 
			2 : 받는 사용자의 GUID가 존재하지 않는다.
			3 : 받는 사용자의 편지 카운트를 업데이트 할 수 없다.
			4 : 편지를 추가하는데 실패했다
			5 : 편지의 최대 개수를 초과하였다.
			6 : 상대가 레벨 6 이하다
			10 이상 : 성공

**	Exec : 

**	Auth : 
**	Date : 
*******************************************************************************
**	Change History
*******************************************************************************
Date:		Author:		Description:
--------	--------	---------------------------------------
2016-02-25	전일곤		mailtotal 150개로 증가
*******************************************************************************/
CREATE PROCEDURE [dbo].[WZ_WriteMail]
	@SendName 	VARCHAR(10)
	,@RecvName 	VARCHAR(10)
	,@Subject	VARCHAR(32)
	,@Dir		TINYINT
	,@Act		TINYINT
AS
BEGIN
	SET NOCOUNT ON 	
	SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED
	SET	XACT_ABORT ON

	DECLARE	@userguid		INT
	DECLARE	@memocount		INT
	DECLARE	@return			INT = 0
	DECLARE	@MemoTotal		INT
	DECLARE @FriendLevel  	INT

	-- 받는 사용자의 GUID를 얻는다
	SELECT @userguid = GUID, @MemoTotal = MemoTotal 
	FROM dbo.T_FriendMain
	WHERE Name = @RecvName

	IF(@@ROWCOUNT < 1)
	BEGIN
		SET @return = 2
		GOTO EndProc
	END

	IF( @MemoTotal > 149 )	-- 49에서 149로 변경
	BEGIN
		SET @return = 5
		GOTO EndProc
	END

	-- 친구의 레벨을 얻는다. 
	SELECT  @FriendLevel = cLevel FROM dbo.Character WHERE Name = @RecvName

	IF(@@ERROR <> 0)
	BEGIN
		SET @return = 2		
		GOTO EndProc
	END
	ELSE 
	BEGIN
		-- 레벨이 6보다 작다면 
		IF(@FriendLevel < 6)
		BEGIN
			SET @return = 6
			GOTO EndProc
		END
	END

	BEGIN TRAN
	-- 받는 사용자의 편지 번호를 얻는다.
	UPDATE dbo.T_FriendMain
	SET @memocount = MemoCount = MemoCount+1
		,MemoTotal = MemoTotal+1 
	WHERE Name = @RecvName

	IF(@@ERROR <> 0)
	BEGIN
		SET @return = 3
		GOTO EndProcTran
	END	

	-- 편지를 추가한다.
	INSERT INTO dbo.T_FriendMail (MemoIndex, GUID, FriendName, wDate, Subject, bRead, Dir, Act)
	VALUES (@memocount, @userguid, @SendName, GETDATE(), @Subject, 0, @Dir, @Act)

	IF(@@ERROR <> 0)
	BEGIN
		SET @return = 4
		GOTO EndProcTran
	END

EndProcTran:
	IF (@return <> 0)
	BEGIN	
		ROLLBACK TRAN
	END 
	ELSE
	BEGIN
		COMMIT TRAN
		SET @return = @memocount
	END	
	
EndProc:
	SELECT @return, @userguid
END');
GO
