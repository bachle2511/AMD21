using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PollSurvey.Api.Domain;

namespace PollSurvey.Api.Data.Configurations;

internal sealed class VoteConfiguration : IEntityTypeConfiguration<Vote>
{
    public void Configure(EntityTypeBuilder<Vote> builder)
    {
        builder.ToTable("Votes");

        builder.HasKey(vote => vote.Id);
        builder.Property(vote => vote.Id).UseIdentityColumn();
        builder.Property(vote => vote.VoterHash).IsRequired().HasColumnType("binary(32)");
        builder.HasOne(vote => vote.Option)
            .WithMany()
            .HasForeignKey(vote => new { vote.PollId, vote.OptionNumber })
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasIndex(vote => new { vote.PollId, vote.VoterHash })
            .IsUnique()
            .HasDatabaseName("UX_Votes_PollId_VoterHash");
        builder.HasIndex(vote => new { vote.PollId, vote.OptionNumber });
        builder.HasIndex(vote => new { vote.PollId, vote.VotedAtUtc })
            .IncludeProperties(vote => vote.OptionNumber);
    }
}
