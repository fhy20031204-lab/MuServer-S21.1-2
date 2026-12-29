-- Apply to the MuOnline database. Preserves all existing waiting applicants.
-- S21 11620/12F40 supply seven parameters; S20.2's procedure accepts only six.
SET XACT_ABORT ON;
GO
IF OBJECT_ID(N'dbo.T_WaitPartyMatching', N'U') IS NULL
    THROW 51000, 'Install the MuOnline base schema before the S21 EXDS upgrade.', 1;
GO
IF COL_LENGTH(N'dbo.T_WaitPartyMatching', N'UseAssingHelper') IS NULL
    ALTER TABLE dbo.T_WaitPartyMatching ADD UseAssingHelper smallint NULL;
GO
-- SQL Server 2014 (the bundled MUPAK engine) does not support CREATE OR ALTER.
IF OBJECT_ID(N'dbo.WZ_InsertWaitPartyMatching', N'P') IS NULL
    EXEC(N'CREATE PROCEDURE dbo.WZ_InsertWaitPartyMatching AS BEGIN SET NOCOUNT ON; END;');
GO
ALTER PROCEDURE dbo.WZ_InsertWaitPartyMatching
    @PartyLeaderName varchar(10),
    @MemberName varchar(10),
    @Class tinyint,
    @MemberLevel smallint,
    @MemberDBNumber int,
    @JoinType int,
    @UseAssingHelper smallint = 0
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    IF EXISTS (SELECT 1 FROM dbo.T_WaitPartyMatching WITH (UPDLOCK, HOLDLOCK)
               WHERE MemberName = @MemberName)
    BEGIN
        COMMIT;
        SELECT -1 AS result;
        RETURN;
    END;
    INSERT dbo.T_WaitPartyMatching
        (LeaderName,MemberName,Class,MemberLevel,MemberDBNumber,JoinType,UseAssingHelper,RegDate)
    VALUES
        (@PartyLeaderName,@MemberName,@Class,@MemberLevel,@MemberDBNumber,@JoinType,@UseAssingHelper,GETDATE());
    COMMIT;
    SELECT 0 AS result;
END;
GO
IF OBJECT_ID(N'dbo.WZ_GetPartyMatchingWaitMemberInfo', N'P') IS NULL
    EXEC(N'CREATE PROCEDURE dbo.WZ_GetPartyMatchingWaitMemberInfo AS BEGIN SET NOCOUNT ON; END;');
GO
ALTER PROCEDURE dbo.WZ_GetPartyMatchingWaitMemberInfo
    @Name varchar(10)
AS
BEGIN
    SET NOCOUNT ON;
    SELECT Class, MemberLevel, UseAssingHelper
    FROM dbo.T_WaitPartyMatching WHERE MemberName = @Name;
END;
GO
IF (SELECT COUNT(*) FROM sys.parameters
    WHERE object_id = OBJECT_ID(N'dbo.WZ_InsertWaitPartyMatching') AND parameter_id > 0) <> 7
    THROW 51001, 'S21 WZ_InsertWaitPartyMatching requires seven parameters.', 1;
GO
