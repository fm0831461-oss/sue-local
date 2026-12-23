IF OBJECT_ID(N'[__EFMigrationsHistory]') IS NULL
BEGIN
    CREATE TABLE [__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221144338_InitialSUE'
)
BEGIN
    IF SCHEMA_ID(N'SUE') IS NULL EXEC(N'CREATE SCHEMA [SUE];');
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221144338_InitialSUE'
)
BEGIN
    CREATE TABLE [SUE].[Candidate] (
        [Id] bigint NOT NULL IDENTITY,
        [AccountId] bigint NULL,
        [PhaseId] bigint NULL,
        [Status] nvarchar(15) NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [IsWinner] bit NOT NULL,
        CONSTRAINT [PK_Candidate] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221144338_InitialSUE'
)
BEGIN
    CREATE TABLE [SUE].[Election] (
        [Id] bigint NOT NULL IDENTITY,
        [Name] nvarchar(100) NOT NULL,
        [IsActive] bit NULL,
        [CreatedAt] datetime2 NULL,
        [ArchivedAt] datetime2 NULL,
        [SchoolStage] nvarchar(30) NULL,
        [SchoolRound] int NULL,
        [SchoolDeadline] datetime2 NULL,
        [SchoolStageUpdatedAt] datetime2 NULL,
        [SchoolAnnounced] bit NULL,
        [SchoolAnnouncedAt] datetime2 NULL,
        CONSTRAINT [PK_Election] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221144338_InitialSUE'
)
BEGIN
    CREATE TABLE [SUE].[Phase] (
        [Id] bigint NOT NULL IDENTITY,
        [ElectionId] bigint NULL,
        [ClassId] bigint NULL,
        [CommitteeId] bigint NULL,
        [StatusId] bigint NULL,
        [RoundNo] int NULL,
        [NominationDeadline] datetime2 NULL,
        [VotingDeadline] datetime2 NULL,
        [VotingEndedAt] datetime2 NULL,
        CONSTRAINT [PK_Phase] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221144338_InitialSUE'
)
BEGIN
    CREATE TABLE [SUE].[Vote] (
        [Id] bigint NOT NULL IDENTITY,
        [VoterId] bigint NULL,
        [CandidateId] bigint NULL,
        [PhaseId] bigint NULL,
        [ClassId] bigint NULL,
        [CreatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_Vote] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221144338_InitialSUE'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261221144338_InitialSUE', N'8.0.11');
END;
GO

COMMIT;
GO

