using Kilian.Api.History;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Labels;

public sealed class LabelPrintJobConfiguration : IEntityTypeConfiguration<LabelPrintJob>
{
    public void Configure(EntityTypeBuilder<LabelPrintJob> job)
    {
        job.ToTable("LabelPrintJobs", table =>
        {
            table.HasCheckConstraint("CK_LabelPrintJobs_ArticleCount", "[ArticleCount] BETWEEN 1 AND 500");
            table.HasCheckConstraint("CK_LabelPrintJobs_LabelCount", "[LabelCount] BETWEEN 1 AND 25000");
            table.HasCheckConstraint("CK_LabelPrintJobs_Status", "[Status] BETWEEN 0 AND 4");
        });
        job.HasKey(j => j.Id);
        job.Property(j => j.Id).ValueGeneratedNever();
        job.Property(j => j.ActorId).HasMaxLength(HistoryEntry.ActorIdMaxLength).IsRequired();
        job.Property(j => j.Items).IsRequired();
        job.Property(j => j.ItemsHash).HasColumnType("binary(32)").IsRequired();
        job.Property(j => j.Status).HasConversion<byte>();
        job.Property(j => j.Reason).HasMaxLength(32).IsUnicode(false);
        job.HasIndex(j => j.CreatedAt).HasDatabaseName("IX_LabelPrintJobs_CreatedAt");
    }
}
