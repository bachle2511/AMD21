using Microsoft.EntityFrameworkCore.Migrations;

namespace PollSurvey.Api.Data.Migrations;

public partial class InitialCreate : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            CREATE TABLE [dbo].[Polls] (
                [Id] bigint IDENTITY NOT NULL,
                [Code] varchar(8) COLLATE Latin1_General_100_BIN2 NOT NULL,
                [Question] nvarchar(300) NOT NULL,
                [QuestionType] tinyint NOT NULL,
                [OwnerHash] binary(32) NOT NULL,
                [CreatedAtUtc] datetime2(3) NOT NULL,
                [ExpiresAtUtc] datetime2(3) NULL,
                [ClosedAtUtc] datetime2(3) NULL,
                [Revision] bigint NOT NULL DEFAULT 0,
                CONSTRAINT [PK_Polls] PRIMARY KEY ([Id]),
                CONSTRAINT [CK_Polls_Code] CHECK (LEN([Code]) = 8 AND [Code] NOT LIKE '%[^0123456789ABCDEFGHJKMNPQRSTVWXYZ]%'),
                CONSTRAINT [CK_Polls_Question] CHECK (LEN([Question]) > 0),
                CONSTRAINT [CK_Polls_QuestionType] CHECK ([QuestionType] IN (1, 2, 3, 4)),
                CONSTRAINT [CK_Polls_ExpiresAtUtc] CHECK ([ExpiresAtUtc] IS NULL OR [ExpiresAtUtc] > [CreatedAtUtc]),
                CONSTRAINT [CK_Polls_ClosedAtUtc] CHECK ([ClosedAtUtc] IS NULL OR [ClosedAtUtc] >= [CreatedAtUtc]),
                CONSTRAINT [CK_Polls_Revision] CHECK ([Revision] >= 0)
            );

            CREATE TABLE [dbo].[PollOptions] (
                [PollId] bigint NOT NULL,
                [OptionNumber] tinyint NOT NULL,
                [Label] nvarchar(100) NOT NULL,
                CONSTRAINT [PK_PollOptions] PRIMARY KEY ([PollId], [OptionNumber]),
                CONSTRAINT [FK_PollOptions_Polls_PollId] FOREIGN KEY ([PollId]) REFERENCES [dbo].[Polls] ([Id]),
                CONSTRAINT [CK_PollOptions_OptionNumber] CHECK ([OptionNumber] BETWEEN 1 AND 6),
                CONSTRAINT [CK_PollOptions_Label] CHECK (LEN([Label]) > 0)
            );

            CREATE TABLE [dbo].[Votes] (
                [Id] bigint IDENTITY NOT NULL,
                [PollId] bigint NOT NULL,
                [OptionNumber] tinyint NOT NULL,
                [VoterHash] binary(32) NOT NULL,
                [VotedAtUtc] datetime2(3) NOT NULL,
                CONSTRAINT [PK_Votes] PRIMARY KEY ([Id]),
                CONSTRAINT [FK_Votes_PollOptions_PollId_OptionNumber] FOREIGN KEY ([PollId], [OptionNumber])
                    REFERENCES [dbo].[PollOptions] ([PollId], [OptionNumber])
            );

            CREATE TABLE [dbo].[OpenTextResponses] (
                [Id] bigint IDENTITY NOT NULL,
                [PollId] bigint NOT NULL,
                [VoterHash] binary(32) NOT NULL,
                [Answer] nvarchar(1000) NOT NULL,
                [SubmittedAtUtc] datetime2(3) NOT NULL,
                CONSTRAINT [PK_OpenTextResponses] PRIMARY KEY ([Id]),
                CONSTRAINT [FK_OpenTextResponses_Polls_PollId] FOREIGN KEY ([PollId]) REFERENCES [dbo].[Polls] ([Id]),
                CONSTRAINT [CK_OpenTextResponses_Answer] CHECK (LEN([Answer]) > 0)
            );

            CREATE UNIQUE INDEX [UX_Polls_Code] ON [dbo].[Polls] ([Code]);
            CREATE INDEX [IX_Votes_PollId_OptionNumber] ON [dbo].[Votes] ([PollId], [OptionNumber]);
            CREATE UNIQUE INDEX [UX_Votes_PollId_VoterHash] ON [dbo].[Votes] ([PollId], [VoterHash]);
            CREATE INDEX [IX_Votes_PollId_VotedAtUtc] ON [dbo].[Votes] ([PollId], [VotedAtUtc]) INCLUDE ([OptionNumber]);
            CREATE UNIQUE INDEX [UX_OpenTextResponses_PollId_VoterHash] ON [dbo].[OpenTextResponses] ([PollId], [VoterHash]);
            CREATE INDEX [IX_OpenTextResponses_PollId_Id] ON [dbo].[OpenTextResponses] ([PollId], [Id]);
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "OpenTextResponses", schema: "dbo");
        migrationBuilder.DropTable(name: "Votes", schema: "dbo");
        migrationBuilder.DropTable(name: "PollOptions", schema: "dbo");
        migrationBuilder.DropTable(name: "Polls", schema: "dbo");
    }
}
