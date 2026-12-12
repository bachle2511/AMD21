using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using PollSurvey.Api.Data.Configurations;
using PollSurvey.Api.Domain;

namespace PollSurvey.Api.Data;

public sealed class PollSurveyDbContext(DbContextOptions<PollSurveyDbContext> options) : DbContext(options)
{
    public const string PollCodeIndexName = "UX_Polls_Code";

    public DbSet<Poll> Polls => Set<Poll>();
    public DbSet<PollOption> PollOptions => Set<PollOption>();
    public DbSet<Vote> Votes => Set<Vote>();
    public DbSet<OpenTextResponse> OpenTextResponses => Set<OpenTextResponse>();
    public DbSet<UploadedImage> UploadedImages => Set<UploadedImage>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>()
            .HavePrecision(3)
            .HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("dbo");
        modelBuilder.ApplyConfiguration(new PollConfiguration());
        modelBuilder.ApplyConfiguration(new PollOptionConfiguration());
        modelBuilder.ApplyConfiguration(new VoteConfiguration());
        modelBuilder.ApplyConfiguration(new OpenTextResponseConfiguration());
        modelBuilder.ApplyConfiguration(new UploadedImageConfiguration());
    }

    // SQL Server datetime2 stores the value but discards DateTime.Kind.
    private sealed class UtcDateTimeConverter : ValueConverter<DateTime, DateTime>
    {
        public UtcDateTimeConverter()
            : base(
                value => value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : value,
                value => DateTime.SpecifyKind(value, DateTimeKind.Utc))
        {
        }
    }
}
