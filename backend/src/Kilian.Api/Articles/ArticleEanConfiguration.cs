using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Articles;

public sealed class ArticleEanConfiguration : IEntityTypeConfiguration<ArticleEan>
{
    public void Configure(EntityTypeBuilder<ArticleEan> ean)
    {
        ean.ToTable("ArticleEans", table => table.HasCheckConstraint("CK_ArticleEans_Ean", "[Ean] NOT LIKE '%[^0-9]%' AND LEN([Ean]) IN (8, 13)"));
        ean.HasKey(e => e.Ean);
        ean.Property(e => e.Ean).HasMaxLength(ArticleEan.EanMaxLength).IsUnicode(false).ValueGeneratedNever();
        ean.Property(e => e.IsCustom).HasComputedColumnSql("CASE WHEN LEN([Ean]) = 13 AND LEFT([Ean], 7) = '2100000' THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END", stored: true);
        ean.HasIndex(e => e.ArticleId, "IX_ArticleEans_ArticleId");
        // A filtered index cannot use a computed column, so the "one custom EAN per article" rule is a unique index over
        // (ArticleId, CustomSlot): custom EANs all have the empty slot, every other EAN is already unique by itself.
        ean.Property(e => e.CustomSlot).HasMaxLength(ArticleEan.EanMaxLength).IsUnicode(false)
            .HasComputedColumnSql("CASE WHEN LEN([Ean]) = 13 AND LEFT([Ean], 7) = '2100000' THEN CAST('' AS varchar(13)) ELSE [Ean] END", stored: true);
        ean.HasIndex(e => new { e.ArticleId, e.CustomSlot }).IsUnique().HasDatabaseName("UX_ArticleEans_OneCustom");
        // Main EAN and insertion order (feature 006, data-model.md): IsMain is unique per article (filtered index); AddedOrder comes from the
        // sequence in insertion order and is never changed afterwards.
        ean.Property(e => e.IsMain).HasDefaultValue(false);
        ean.HasIndex(e => e.ArticleId, "UX_ArticleEans_OneMain").IsUnique().HasFilter("[IsMain] = 1");
        ean.Property(e => e.AddedOrder).HasDefaultValueSql("NEXT VALUE FOR ArticleEanOrder")
            .Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
        ean.HasIndex(e => new { e.ArticleId, e.AddedOrder }, "IX_ArticleEans_ArticleId_AddedOrder");
        ean.HasOne(e => e.Article).WithMany(a => a.Eans).HasForeignKey(e => e.ArticleId).OnDelete(DeleteBehavior.Cascade);
    }
}
