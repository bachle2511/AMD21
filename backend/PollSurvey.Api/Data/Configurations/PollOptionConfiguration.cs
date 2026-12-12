using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PollSurvey.Api.Domain;

namespace PollSurvey.Api.Data.Configurations;

internal sealed class PollOptionConfiguration : IEntityTypeConfiguration<PollOption>
{
    public void Configure(EntityTypeBuilder<PollOption> builder)
    {
        builder.ToTable("PollOptions", table =>
        {
            table.HasCheckConstraint("CK_PollOptions_OptionNumber",
                $"[OptionNumber] BETWEEN 1 AND {PollOption.MaximumCount}");
            table.HasCheckConstraint("CK_PollOptions_Label", "LEN([Label]) > 0");
        });

        builder.HasKey(option => new { option.PollId, option.OptionNumber });
        builder.Property(option => option.Label).IsRequired().HasMaxLength(PollOption.LabelMaxLength);
        builder.Property(option => option.ImageUrl).HasMaxLength(PollOption.ImageUrlMaxLength);
        builder.HasOne(option => option.Poll)
            .WithMany(poll => poll.Options)
            .HasForeignKey(option => option.PollId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
