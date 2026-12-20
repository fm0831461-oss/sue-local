using Microsoft.EntityFrameworkCore;

namespace SchoolElections.Services;

public static class SchemaBootstrapper
{
    // Idempotent bootstrap for the SUE schema (the app-owned tables). Safe to re-run.
    // dbo tables are owned by the host system and are NOT created here.
    private const string Sql = @"
IF NOT EXISTS (SELECT 1 FROM sys.schemas WHERE name = 'SUE')
    EXEC('CREATE SCHEMA [SUE]');

IF OBJECT_ID(N'SUE.Election', N'U') IS NULL
BEGIN
    CREATE TABLE [SUE].[Election](
        [Id] BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT [PK_Election] PRIMARY KEY,
        [Name] NVARCHAR(100) NOT NULL,
        [IsActive] BIT NULL,
        [CreatedAt] DATETIME2 NULL,
        [ArchivedAt] DATETIME2 NULL,
        [SchoolStage] NVARCHAR(30) NULL,
        [SchoolRound] INT NULL,
        [SchoolDeadline] DATETIME2 NULL,
        [SchoolStageUpdatedAt] DATETIME2 NULL,
        [SchoolAnnounced] BIT NULL,
        [SchoolAnnouncedAt] DATETIME2 NULL
    );
END

IF OBJECT_ID(N'SUE.Phase', N'U') IS NULL
BEGIN
    CREATE TABLE [SUE].[Phase](
        [Id] BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT [PK_Phase] PRIMARY KEY,
        [ElectionId] BIGINT NULL,
        [ClassId] BIGINT NULL,
        [CommitteeId] BIGINT NULL,
        [StatusId] BIGINT NULL,
        [RoundNo] INT NULL,
        [NominationDeadline] DATETIME2 NULL,
        [VotingDeadline] DATETIME2 NULL,
        [VotingEndedAt] DATETIME2 NULL,
        CONSTRAINT [FK_Phase_Election] FOREIGN KEY ([ElectionId]) REFERENCES [SUE].[Election]([Id])
    );
END

IF OBJECT_ID(N'SUE.Candidate', N'U') IS NULL
BEGIN
    CREATE TABLE [SUE].[Candidate](
        [Id] BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT [PK_Candidate] PRIMARY KEY,
        [AccountId] BIGINT NULL,
        [PhaseId] BIGINT NULL,
        [Status] NVARCHAR(15) NOT NULL CONSTRAINT [DF_Candidate_Status] DEFAULT(N'Active'),
        [CreatedAt] DATETIME2 NOT NULL,
        [IsWinner] BIT NOT NULL CONSTRAINT [DF_Candidate_IsWinner] DEFAULT(0),
        CONSTRAINT [FK_Candidate_Phase] FOREIGN KEY ([PhaseId]) REFERENCES [SUE].[Phase]([Id])
    );
END

IF OBJECT_ID(N'SUE.Vote', N'U') IS NULL
BEGIN
    CREATE TABLE [SUE].[Vote](
        [Id] BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT [PK_Vote] PRIMARY KEY,
        [VoterId] BIGINT NULL,
        [CandidateId] BIGINT NULL,
        [PhaseId] BIGINT NULL,
        [ClassId] BIGINT NULL,
        [CreatedAt] DATETIME2 NOT NULL,
        CONSTRAINT [FK_Vote_Candidate] FOREIGN KEY ([CandidateId]) REFERENCES [SUE].[Candidate]([Id]),
        CONSTRAINT [FK_Vote_Phase] FOREIGN KEY ([PhaseId]) REFERENCES [SUE].[Phase]([Id])
    );
END

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Phase_Election_Class_Committee_Round' AND object_id = OBJECT_ID('SUE.Phase'))
    CREATE INDEX [IX_Phase_Election_Class_Committee_Round] ON [SUE].[Phase]([ElectionId],[ClassId],[CommitteeId],[RoundNo]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Candidate_Phase' AND object_id = OBJECT_ID('SUE.Candidate'))
    CREATE INDEX [IX_Candidate_Phase] ON [SUE].[Candidate]([PhaseId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Vote_Phase' AND object_id = OBJECT_ID('SUE.Vote'))
    CREATE INDEX [IX_Vote_Phase] ON [SUE].[Vote]([PhaseId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Vote_Voter_Phase' AND object_id = OBJECT_ID('SUE.Vote'))
    CREATE INDEX [IX_Vote_Voter_Phase] ON [SUE].[Vote]([VoterId],[PhaseId]);

/* Ensure there is exactly one active election row (the app requires it). */
IF OBJECT_ID(N'SUE.Election', N'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [SUE].[Election] WHERE [IsActive] = 1)
   AND NOT EXISTS (SELECT 1 FROM [SUE].[Election])
BEGIN
    INSERT INTO [SUE].[Election] ([Name], [IsActive], [CreatedAt], [SchoolStage], [SchoolRound], [SchoolAnnounced])
    VALUES (N'Student Union Election', 1, SYSUTCDATETIME(), N'NotStarted', 1, 0);
END
";

    public static async Task EnsureSueSchemaAsync(IServiceProvider services, ILogger logger, CancellationToken ct = default)
    {
        try
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<SchoolElections.Models.AppDbContext>();
            await db.Database.ExecuteSqlRawAsync(Sql, ct);
            logger.LogInformation("SUE schema bootstrap checked/applied.");
        }
        catch (Exception ex)
        {
            // Don't hide the real problem, but make it visible in logs. Rethrow so a broken DB config fails fast.
            logger.LogError(ex, "SUE schema bootstrap failed.");
            throw;
        }
    }
}
