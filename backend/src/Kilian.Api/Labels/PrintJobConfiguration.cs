using Kilian.Api.History;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Labels;

public sealed class PrintJobConfiguration : IEntityTypeConfiguration<PrintJob>
{
    public void Configure(EntityTypeBuilder<PrintJob> job)
    {
        job.ToTable("PrintJobs", table =>
        {
            table.HasCheckConstraint("CK_PrintJobs_Kind", "[Kind] BETWEEN 0 AND 1");
            table.HasCheckConstraint("CK_PrintJobs_ArticleCount", "([Kind] = 0 AND [ArticleCount] BETWEEN 1 AND 500) OR ([Kind] = 1 AND [ArticleCount] = 0)");
            table.HasCheckConstraint("CK_PrintJobs_LabelCount", "([Kind] = 0 AND [LabelCount] BETWEEN 1 AND 25000) OR ([Kind] = 1 AND [LabelCount] = 0)");
            table.HasCheckConstraint("CK_PrintJobs_Status", "[Status] BETWEEN 0 AND 4");
            table.HasCheckConstraint(
                "CK_PrintJobs_KindColumns",
                "([Kind] = 0 AND [Items] IS NOT NULL AND [ItemsHash] IS NOT NULL AND [Document] IS NULL) " +
                "OR ([Kind] = 1 AND [Items] IS NULL AND [ItemsHash] IS NULL AND [Document] IS NOT NULL)");
        });
        job.HasKey(j => j.Id);
        job.Property(j => j.Id).ValueGeneratedNever();
        job.Property(j => j.Kind).HasConversion<byte>().HasColumnType("tinyint").HasDefaultValue(PrintJobKind.Labels);
        job.Property(j => j.Document).HasColumnType("varbinary(max)");
        job.Property(j => j.ActorId).HasMaxLength(HistoryEntry.ActorIdMaxLength).IsRequired();
        job.Property(j => j.ItemsHash).HasColumnType("binary(32)");
        job.Property(j => j.Status).HasConversion<byte>();
        job.Property(j => j.Reason).HasMaxLength(32).IsUnicode(false);
        job.HasIndex(j => j.CreatedAt).HasDatabaseName("IX_PrintJobs_CreatedAt");
    }
}
