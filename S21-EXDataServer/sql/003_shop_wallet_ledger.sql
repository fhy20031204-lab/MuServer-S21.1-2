-- EX30-01/EX30-02 wallet settlement ledger (rewrite-companion surface).
--
-- The native personal-shop wallet debit travels buyer-GS -> RuudShop/CashShop upstream with
-- no on-server trail; this rewrite debits/credits CashShopData inside the EXDS settlement
-- gate (EXDataServerHost.Wallet.cs) and journals every movement here so that
--   - an EXDS restart refunds debits whose purchase flow died with the process
--     (rows with a Deliver marker are settled to the seller instead - the goods were
--     handed over, so refunding the buyer would pay twice),
--   - a GS-side ShopPurchaseRecovery reconciler can classify its orphan journals,
--   - a stuck reservation (sweeper timeout) leaves an auditable Refund row.
-- The table is append-only: (ReserveKey, Kind) is the idempotency key and is enforced by
-- UX_EXDSShopWalletLedger_ReserveKey_Kind below. EXDataServerHost.Wallet.cs moves funds and
-- appends the row in ONE transaction (IExDataRepository.ApplyShopWalletMovementAsync), so a
-- ledger row can never exist without its funds movement; a Deliver row marks goods handed
-- over at settlement time.
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'dbo.EXDSShopWalletLedger', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.EXDSShopWalletLedger
    (
        Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_EXDSShopWalletLedger PRIMARY KEY CLUSTERED,
        Kind varchar(10) NOT NULL,                  -- Reserve | Settle | Refund | Deliver
        ReserveKey varchar(64) NOT NULL,
        BuyerAccount varchar(10) NOT NULL,
        SellerAccount varchar(10) NOT NULL CONSTRAINT DF_EXDSShopWalletLedger_SellerAccount DEFAULT (''),
        OwnerName varchar(10) NOT NULL CONSTRAINT DF_EXDSShopWalletLedger_OwnerName DEFAULT (''),
        ShopSlot int NOT NULL CONSTRAINT DF_EXDSShopWalletLedger_ShopSlot DEFAULT (-1),
        PayType int NOT NULL CONSTRAINT DF_EXDSShopWalletLedger_PayType DEFAULT (0),
        GrossPrice bigint NOT NULL CONSTRAINT DF_EXDSShopWalletLedger_GrossPrice DEFAULT (0),
        NetPrice bigint NOT NULL CONSTRAINT DF_EXDSShopWalletLedger_NetPrice DEFAULT (0),
        Reason nvarchar(200) NOT NULL CONSTRAINT DF_EXDSShopWalletLedger_Reason DEFAULT (''),
        RecordedUtc datetime2 NOT NULL CONSTRAINT DF_EXDSShopWalletLedger_RecordedUtc DEFAULT (SYSUTCDATETIME())
    );
END;
GO

-- EX30-01: (ReserveKey, Kind) is a real uniqueness contract, not just a lookup index - a
-- retried refund/settle must never append a second row for the same movement. Existing
-- tables may hold duplicates from before the constraint (the pre-unique INSERT ... WHERE
-- NOT EXISTS raced under concurrency), so collapse them to the first row per pair first.
;WITH duplicates AS
(
    SELECT Id, ROW_NUMBER() OVER (PARTITION BY ReserveKey, Kind ORDER BY Id) AS rn
    FROM dbo.EXDSShopWalletLedger
)
DELETE FROM duplicates WHERE rn > 1;
GO

-- The unique index covers the same (ReserveKey, Kind) key the old lookup index served, so
-- the plain index is dropped when present.
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_EXDSShopWalletLedger_ReserveKey' AND object_id = OBJECT_ID(N'dbo.EXDSShopWalletLedger'))
    DROP INDEX IX_EXDSShopWalletLedger_ReserveKey ON dbo.EXDSShopWalletLedger;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_EXDSShopWalletLedger_ReserveKey_Kind' AND object_id = OBJECT_ID(N'dbo.EXDSShopWalletLedger'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_EXDSShopWalletLedger_ReserveKey_Kind ON dbo.EXDSShopWalletLedger (ReserveKey, Kind);
GO
