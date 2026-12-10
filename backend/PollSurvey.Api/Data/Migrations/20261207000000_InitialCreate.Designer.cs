using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace PollSurvey.Api.Data.Migrations;

[DbContext(typeof(PollSurveyDbContext))]
[Migration("20261207000000_InitialCreate")]
partial class InitialCreate
{
    protected override void BuildTargetModel(ModelBuilder modelBuilder) => BuildInitialModel(modelBuilder);

    // Freeze the initial schema independently of the runtime model and its configurations.
    internal static void BuildInitialModel(ModelBuilder modelBuilder)
    {
        modelBuilder
            .HasDefaultSchema("dbo")
            .HasAnnotation("ProductVersion", "10.0.15")
            .HasAnnotation("Relational:MaxIdentifierLength", 128);

        modelBuilder.UseIdentityColumns();

        modelBuilder.Entity("PollSurvey.Api.Domain.OpenTextResponse", entity =>
        {
            entity.Property<long>("Id").ValueGeneratedOnAdd().HasColumnType("bigint").UseIdentityColumn();
            entity.Property<string>("Answer").IsRequired().HasMaxLength(1000).HasColumnType("nvarchar(1000)");
            entity.Property<long>("PollId").HasColumnType("bigint");
            entity.Property<DateTime>("SubmittedAtUtc").HasPrecision(3).HasColumnType("datetime2(3)");
            entity.Property<byte[]>("VoterHash").IsRequired().HasColumnType("binary(32)");

            entity.HasKey("Id");
            entity.HasIndex("PollId", "Id");
            entity.HasIndex("PollId", "VoterHash").IsUnique().HasDatabaseName("UX_OpenTextResponses_PollId_VoterHash");

            entity.ToTable("OpenTextResponses", table =>
                table.HasCheckConstraint("CK_OpenTextResponses_Answer", "LEN([Answer]) > 0"));
        });

        modelBuilder.Entity("PollSurvey.Api.Domain.Poll", entity =>
        {
            entity.Property<long>("Id").ValueGeneratedOnAdd().HasColumnType("bigint").UseIdentityColumn();
            entity.Property<DateTime?>("ClosedAtUtc").HasPrecision(3).HasColumnType("datetime2(3)");
            entity.Property<string>("Code")
                .IsRequired()
                .IsUnicode(false)
                .HasMaxLength(8)
                .HasColumnType("varchar(8)")
                .UseCollation("Latin1_General_100_BIN2");
            entity.Property<DateTime>("CreatedAtUtc").HasPrecision(3).HasColumnType("datetime2(3)");
            entity.Property<DateTime?>("ExpiresAtUtc").HasPrecision(3).HasColumnType("datetime2(3)");
            entity.Property<byte[]>("OwnerHash").IsRequired().HasColumnType("binary(32)");
            entity.Property<string>("Question").IsRequired().HasMaxLength(300).HasColumnType("nvarchar(300)");
            entity.Property<byte>("QuestionType").HasColumnType("tinyint");
            entity.Property<long>("Revision").ValueGeneratedOnAdd().HasColumnType("bigint").HasDefaultValue(0L);

            entity.HasKey("Id");
            entity.HasIndex("Code").IsUnique().HasDatabaseName("UX_Polls_Code");

            entity.ToTable("Polls", table =>
            {
                table.HasCheckConstraint("CK_Polls_ClosedAtUtc", "[ClosedAtUtc] IS NULL OR [ClosedAtUtc] >= [CreatedAtUtc]");
                table.HasCheckConstraint("CK_Polls_Code", "LEN([Code]) = 8 AND [Code] NOT LIKE '%[^0123456789ABCDEFGHJKMNPQRSTVWXYZ]%'");
                table.HasCheckConstraint("CK_Polls_ExpiresAtUtc", "[ExpiresAtUtc] IS NULL OR [ExpiresAtUtc] > [CreatedAtUtc]");
                table.HasCheckConstraint("CK_Polls_Question", "LEN([Question]) > 0");
                table.HasCheckConstraint("CK_Polls_QuestionType", "[QuestionType] IN (1, 2, 3, 4)");
                table.HasCheckConstraint("CK_Polls_Revision", "[Revision] >= 0");
            });
        });

        modelBuilder.Entity("PollSurvey.Api.Domain.PollOption", entity =>
        {
            entity.Property<long>("PollId").HasColumnType("bigint");
            entity.Property<byte>("OptionNumber").HasColumnType("tinyint");
            entity.Property<string>("Label").IsRequired().HasMaxLength(100).HasColumnType("nvarchar(100)");

            entity.HasKey("PollId", "OptionNumber");

            entity.ToTable("PollOptions", table =>
            {
                table.HasCheckConstraint("CK_PollOptions_Label", "LEN([Label]) > 0");
                table.HasCheckConstraint("CK_PollOptions_OptionNumber", "[OptionNumber] BETWEEN 1 AND 6");
            });
        });

        modelBuilder.Entity("PollSurvey.Api.Domain.Vote", entity =>
        {
            entity.Property<long>("Id").ValueGeneratedOnAdd().HasColumnType("bigint").UseIdentityColumn();
            entity.Property<byte>("OptionNumber").HasColumnType("tinyint");
            entity.Property<long>("PollId").HasColumnType("bigint");
            entity.Property<DateTime>("VotedAtUtc").HasPrecision(3).HasColumnType("datetime2(3)");
            entity.Property<byte[]>("VoterHash").IsRequired().HasColumnType("binary(32)");

            entity.HasKey("Id");
            entity.HasIndex("PollId", "OptionNumber");
            entity.HasIndex("PollId", "VotedAtUtc").IncludeProperties("OptionNumber");
            entity.HasIndex("PollId", "VoterHash").IsUnique().HasDatabaseName("UX_Votes_PollId_VoterHash");

            entity.ToTable("Votes");
        });

        modelBuilder.Entity("PollSurvey.Api.Domain.OpenTextResponse", entity =>
        {
            entity.HasOne("PollSurvey.Api.Domain.Poll", "Poll")
                .WithMany()
                .HasForeignKey("PollId")
                .OnDelete(DeleteBehavior.NoAction)
                .IsRequired();

            entity.Navigation("Poll");
        });

        modelBuilder.Entity("PollSurvey.Api.Domain.PollOption", entity =>
        {
            entity.HasOne("PollSurvey.Api.Domain.Poll", "Poll")
                .WithMany("Options")
                .HasForeignKey("PollId")
                .OnDelete(DeleteBehavior.NoAction)
                .IsRequired();

            entity.Navigation("Poll");
        });

        modelBuilder.Entity("PollSurvey.Api.Domain.Vote", entity =>
        {
            entity.HasOne("PollSurvey.Api.Domain.PollOption", "Option")
                .WithMany()
                .HasForeignKey("PollId", "OptionNumber")
                .OnDelete(DeleteBehavior.NoAction)
                .IsRequired();

            entity.Navigation("Option");
        });

        modelBuilder.Entity("PollSurvey.Api.Domain.Poll", entity => entity.Navigation("Options"));
    }
}
