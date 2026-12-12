using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PollSurvey.Api.Domain;

namespace PollSurvey.Api.Data.Configurations;

internal sealed class UploadedImageConfiguration : IEntityTypeConfiguration<UploadedImage>
{
    public void Configure(EntityTypeBuilder<UploadedImage> builder)
    {
        builder.ToTable("UploadedImages", table =>
            table.HasCheckConstraint("CK_UploadedImages_Data",
                $"DATALENGTH([Data]) BETWEEN 1 AND {UploadedImage.MaxBytes}"));

        builder.HasKey(image => image.Id);
        builder.Property(image => image.Id).ValueGeneratedNever();
        builder.Property(image => image.ContentType)
            .IsRequired()
            .IsUnicode(false)
            .HasMaxLength(UploadedImage.ContentTypeMaxLength);
        builder.Property(image => image.Data).IsRequired();
        builder.Ignore(image => image.Path);
    }
}
