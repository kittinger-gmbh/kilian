using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.History;

public sealed class HistoryEntryConfiguration : IEntityTypeConfiguration<HistoryEntry>
{
    public void Configure(EntityTypeBuilder<HistoryEntry> entry)
    {
        entry.ToTable("HistoryEntries");
        entry.HasKey(e => e.Id);
        entry.Property(e => e.Id).UseIdentityColumn();
        entry.Property(e => e.EntityType).HasConversion<byte>();
        entry.Property(e => e.Event).HasConversion<byte>();
        entry.Property(e => e.ActorId).HasMaxLength(HistoryEntry.ActorIdMaxLength).IsRequired();
        entry.Property(e => e.ActorName).HasMaxLength(HistoryEntry.ActorNameMaxLength).IsRequired();
        entry.Property(e => e.CausedByName).HasMaxLength(HistoryEntry.CausedByNameMaxLength);
        entry.Property(e => e.Changes).IsRequired();
        // Deliberately no foreign key: entries survive the item's deletion.
        entry.HasIndex(e => new { e.EntityType, e.EntityId, e.OccurredAt, e.Id });
    }
}
