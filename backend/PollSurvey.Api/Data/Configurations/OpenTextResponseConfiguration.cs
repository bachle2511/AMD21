using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PollSurvey.Api.Domain;

namespace PollSurvey.Api.Data.Configurations;

internal sealed class OpenTextResponseConfiguration : IEntityTypeConfiguration<OpenTextResponse>
{
    public void Configure(EntityTypeBuilder<OpenTextResponse> builder)
    {
        builder.ToTable("OpenTextResponses", table =>
            table.HasCheckConstraint("CK_OpenTextResponses_Answer", "LEN([Answer]) > 0"));

        builder.HasKey(response => response.Id);
        builder.Property(response => response.Id).UseIdentityColumn();
        builder.Property(response => response.VoterHash).IsRequired().HasColumnType("binary(32)");
        builder.Property(response => response.Answer).IsRequired().HasMaxLength(1000);
        builder.HasOne(response => response.Poll)
            .WithMany()
            .HasForeignKey(response => response.PollId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasIndex(response => new { response.PollId, response.VoterHash })
            .IsUnique()
            .HasDatabaseName("UX_OpenTextResponses_PollId_VoterHash");
        builder.HasIndex(response => new { response.PollId, response.Id });
    }
}
