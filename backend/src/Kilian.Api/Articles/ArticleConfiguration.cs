using Kilian.Api.Categories;
using Kilian.Api.Data;
using Kilian.Api.Inventory;
using Kilian.Api.Vendors;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Articles;

public sealed class ArticleConfiguration : IEntityTypeConfiguration<Article>
{
    public void Configure(EntityTypeBuilder<Article> article)
    {
        article.ToTable("Articles", table =>
        {
            table.HasCheckConstraint("CK_Articles_BuyingPrice", "[BuyingPrice] > 0 AND [BuyingPrice] <= 99999.99");
            table.HasCheckConstraint("CK_Articles_SellingPrice", "[SellingPrice] > 0 AND [SellingPrice] <= 99999.99");
        });
        article.HasKey(a => a.Id);
        article.Property(a => a.Id).ValueGeneratedNever();
        // The article number is gone from the application. The column stays for the previous release (rollback) and is a shadow
        // property that no code reads or writes; the database still assigns it on insert (identity). A follow-up drops it.
        article.Property<int>("ArticleNumber").UseIdentityColumn().ValueGeneratedOnAdd().Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Ignore);
        article.Property(a => a.Name).HasMaxLength(Article.NameMaxLength).UseCollation(KilianDbContext.NameCollation).IsRequired();
        article.Property(a => a.BuyingPrice).HasPrecision(7, 2);
        article.Property(a => a.SellingPrice).HasPrecision(7, 2);
        article.Property(a => a.Valuation).HasPrecision(7, 2);
        article.Property(a => a.RowVersion).IsRowVersion();
        article.Property(a => a.ManufacturerNumber).HasMaxLength(Article.ManufacturerNumberMaxLength).UseCollation(KilianDbContext.NameCollation);
        article.HasIndex("ArticleNumber").IsUnique();
        article.HasIndex("Name", "ArticleNumber").IncludeProperties(a => new { a.VendorId, a.CategoryId, a.BuyingPrice, a.SellingPrice, a.IsActive });
        article.HasIndex(a => new { a.VendorId, a.ManufacturerNumber }).IsUnique().HasFilter("[ManufacturerNumber] IS NOT NULL");
        article.HasIndex(a => new { a.VendorId, a.IsActive });
        article.HasIndex(a => new { a.CategoryId, a.IsActive });
        article.HasOne(a => a.Vendor).WithMany().HasForeignKey(a => a.VendorId).OnDelete(DeleteBehavior.NoAction);
        article.HasOne(a => a.Category).WithMany().HasForeignKey(a => a.CategoryId).OnDelete(DeleteBehavior.NoAction);
    }
}
