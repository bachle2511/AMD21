using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PollSurvey.Api.Domain;

namespace PollSurvey.Api.Data.Configurations;

internal sealed class PollConfiguration : IEntityTypeConfiguration<Poll>
{
    public void Configure(EntityTypeBuilder<Poll> builder)
    {
        builder.ToTable("Polls", table =>
        {
            table.HasCheckConstraint("CK_Polls_Code",
                $"LEN([Code]) = {Poll.CodeLength} AND [Code] NOT LIKE '%[^{Poll.CodeAlphabet}]%'");
            table.HasCheckConstraint("CK_Polls_Question", "LEN([Question]) > 0");
            table.HasCheckConstraint("CK_Polls_QuestionType", "[QuestionType] IN (1, 2, 3, 4)");
            table.HasCheckConstraint("CK_Polls_ExpiresAtUtc",
                "[ExpiresAtUtc] IS NULL OR [ExpiresAtUtc] > [CreatedAtUtc]");
            table.HasCheckConstraint("CK_Polls_ClosedAtUtc",
                "[ClosedAtUtc] IS NULL OR [ClosedAtUtc] >= [CreatedAtUtc]");
            table.HasCheckConstraint("CK_Polls_Revision", "[Revision] >= 0");
        });

        builder.HasKey(poll => poll.Id);
        builder.Property(poll => poll.Id).UseIdentityColumn();
        builder.Property(poll => poll.Code)
            .IsRequired()
            .IsUnicode(false)
            .HasMaxLength(Poll.CodeLength)
            .UseCollation("Latin1_General_100_BIN2");
        builder.Property(poll => poll.Question).IsRequired().HasMaxLength(Poll.QuestionMaxLength);
        builder.Property(poll => poll.QuestionType).HasConversion<byte>();
        builder.Property(poll => poll.OwnerHash).IsRequired().HasColumnType("binary(32)");
        builder.Property(poll => poll.Revision).HasDefaultValue(0L);

        builder.HasIndex(poll => poll.Code).IsUnique().HasDatabaseName(PollSurveyDbContext.PollCodeIndexName);
        builder.HasIndex(poll => new { poll.ExpiresAtUtc, poll.Id })
            .HasDatabaseName("IX_Polls_PendingExpiry")
            .HasFilter("[ExpiresAtUtc] IS NOT NULL AND [ClosedAtUtc] IS NULL")
            .IncludeProperties(poll => poll.ClosedAtUtc);
    }
}
