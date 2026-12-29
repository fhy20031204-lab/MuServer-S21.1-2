-- Personal shop (EXDS 0x7C) schema surfaces recovered from the bundled S20.2
-- MuOnline DDL. Apply to the MuOnline database after installing the base schema.
-- Existing rows and existing objects are preserved.
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'dbo.GremoryCase', N'U') IS NULL
    THROW 51010, 'Install the MuOnline base schema (GremoryCase) before the EXDS shop upgrade.', 1;
GO

IF OBJECT_ID(N'dbo.PersonalShopRenewalList', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.PersonalShopRenewalList
    (
        Account varchar(10) NULL,
        Name varchar(10) NULL,
        ShopName varchar(45) NULL,
        Status int NULL,
        Items varbinary(2880) NULL,
        SellType int NULL,
        CharacterIndex bigint NOT NULL CONSTRAINT DF_PersonalShopRenewalList_CharacterIndex DEFAULT (-1),
        AccountIndex bigint NOT NULL CONSTRAINT DF_PersonalShopRenewalList_AccountIndex DEFAULT (-1),
        CONSTRAINT PK_PersonalShopRenewalList PRIMARY KEY CLUSTERED (CharacterIndex, AccountIndex)
    );
END;
GO

IF OBJECT_ID(N'dbo.CashShopData', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.CashShopData
    (
        AccountID varchar(10) NOT NULL,
        WCoinC int NULL,
        WCoinP int NULL,
        GoblinPoint int NULL,
        CONSTRAINT PK_CashShopData_EXDS PRIMARY KEY CLUSTERED (AccountID)
    );
END;
GO

IF OBJECT_ID(N'dbo.PentagramJewel', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.PentagramJewel
    (
        Account varchar(10) NOT NULL,
        Name varchar(10) NOT NULL,
        Type tinyint NOT NULL,
        [Index] tinyint NOT NULL CONSTRAINT DF_PentagramJewel_Index DEFAULT (255),
        Attribute tinyint NOT NULL CONSTRAINT DF_PentagramJewel_Attribute DEFAULT (255),
        ItemSection tinyint NOT NULL CONSTRAINT DF_PentagramJewel_ItemSection DEFAULT (255),
        ItemType smallint NOT NULL CONSTRAINT DF_PentagramJewel_ItemType DEFAULT (511),
        ItemLevel tinyint NOT NULL,
        OptionIndexRank1 tinyint NOT NULL CONSTRAINT DF_PentagramJewel_OptionIndexRank1 DEFAULT (255),
        OptionLevelRank1 tinyint NULL,
        OptionIndexRank2 tinyint NOT NULL CONSTRAINT DF_PentagramJewel_OptionIndexRank2 DEFAULT (255),
        OptionLevelRank2 tinyint NULL,
        OptionIndexRank3 tinyint NOT NULL CONSTRAINT DF_PentagramJewel_OptionIndexRank3 DEFAULT (255),
        OptionLevelRank3 tinyint NULL,
        OptionIndexRank4 tinyint NOT NULL CONSTRAINT DF_PentagramJewel_OptionIndexRank4 DEFAULT (255),
        OptionLevelRank4 tinyint NULL,
        OptionIndexRank5 tinyint NOT NULL CONSTRAINT DF_PentagramJewel_OptionIndexRank5 DEFAULT (255),
        OptionLevelRank5 tinyint NULL,
        MasteryOptionIndex tinyint NULL,
        CONSTRAINT PK_PentagramJewel PRIMARY KEY CLUSTERED (Name, Type, [Index])
    );
END;
GO

IF OBJECT_ID(N'dbo.WingCoreItem', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.WingCoreItem
    (
        coreSerial bigint NOT NULL CONSTRAINT DF_WingCoreItem_coreSerial DEFAULT (CONVERT(bigint, 0xFFFFFFFFFFFFFFFF)),
        coreType int NULL,
        coreSlot int NULL,
        coreKey int NULL,
        coreInterface int NULL,
        coreItemIndex int NULL,
        itemInfo varbinary(25) NULL,
        lastCharacterIndex bigint NOT NULL,
        coreItemLevel int NOT NULL CONSTRAINT DF_WingCoreItem_coreItemLevel DEFAULT (0),
        CONSTRAINT PK_WingCoreItem PRIMARY KEY CLUSTERED (coreSerial)
    );
END;
GO

-- The native server invokes this procedure by positional arguments and reads its
-- first result row. Create a stub only on installations where the base schema did
-- not already provide the S20.2 procedure; ALTER below installs the recovered body.
IF OBJECT_ID(N'dbo.GremoryCaseAddItem', N'P') IS NULL
    EXEC(N'CREATE PROCEDURE dbo.GremoryCaseAddItem AS BEGIN SET NOCOUNT ON; END;');
GO

ALTER PROCEDURE dbo.GremoryCaseAddItem
    @szAccount varchar(10),
    @szName varchar(10),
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

    DECLARE @ItemsInStorage int;
    SET @ItemsInStorage =
    (
        SELECT COUNT(*) FROM dbo.GremoryCase
        WHERE AccountIndex = @AccountIndex
          AND ((CharacterIndex = @CharacterIndex AND StorageType = 2 OR StorageType = 3 OR StorageType = 4)
               OR StorageType = 1)
    );

    IF (@ItemsInStorage >= 50 AND @StorageType <> 4 OR @ItemsInStorage >= 150 AND @StorageType = 4)
    BEGIN
        WHILE (@ItemsInStorage >= 50 AND @StorageType <> 4 OR @ItemsInStorage >= 150 AND @StorageType = 4)
        BEGIN
            DELETE dbo.GremoryCase
            WHERE AccountIndex = @AccountIndex
              AND ((CharacterIndex = @CharacterIndex AND StorageType = 2 OR StorageType = 3 OR StorageType = 4)
                   OR StorageType = 1)
              AND ReceiveDate =
              (
                  SELECT MIN(ReceiveDate) FROM dbo.GremoryCase
                  WHERE AccountIndex = @AccountIndex
                    AND ((CharacterIndex = @CharacterIndex AND StorageType = 2 OR StorageType = 3 OR StorageType = 4)
                         OR StorageType = 1)
              );
            SET @ItemsInStorage = @ItemsInStorage - 1;
        END;
    END;

    DECLARE @FreeItemGUID int = 0;
    WHILE EXISTS
    (
        SELECT 1 FROM dbo.GremoryCase
        WHERE AccountIndex = @AccountIndex
          AND ((CharacterIndex = @CharacterIndex AND StorageType = 2 OR StorageType = 3 OR StorageType = 4)
               OR StorageType = 1)
          AND ItemGUID = @FreeItemGUID
    )
        SET @FreeItemGUID = @FreeItemGUID + 1;

    DECLARE @FreeAuthCode int;
    WHILE (1 = 1)
    BEGIN
        SET @FreeAuthCode = ROUND(((2000000000 - 1 - 1) * RAND() + 1), 0);
        IF NOT EXISTS (SELECT 1 FROM dbo.GremoryCase WHERE AuthCode = @FreeAuthCode)
            BREAK;
    END;

    INSERT dbo.GremoryCase
        (Account, Name, StorageType, RewardSource, ItemGUID, AuthCode, ItemID, ItemPeriodicTime,
         ItemInfo, ReceiveDate, ExpireDate, AccountIndex, CharacterIndex)
    VALUES
        (@szAccount, @szName, @StorageType, @RewardSource, @FreeItemGUID, @FreeAuthCode, @ItemID,
         @ItemPeriodicTime, @ItemInfo, @ReceiveDate, @ExpireDate, @AccountIndex, @CharacterIndex);

    SELECT @FreeItemGUID AS ItemGUID, @FreeAuthCode AS AuthCode;
END;
GO

-- Guard the contract consumed by the application after an idempotent upgrade.
IF COL_LENGTH(N'dbo.PersonalShopRenewalList', N'Items') IS NULL
   OR COL_LENGTH(N'dbo.PentagramJewel', N'MasteryOptionIndex') IS NULL
   OR COL_LENGTH(N'dbo.WingCoreItem', N'itemInfo') IS NULL
   OR COL_LENGTH(N'dbo.CashShopData', N'GoblinPoint') IS NULL
    THROW 51011, 'The existing MuOnline shop schema is missing required S21 EXDS columns.', 1;
GO
