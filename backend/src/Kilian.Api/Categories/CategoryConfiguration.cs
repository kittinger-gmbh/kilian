using Kilian.Api.Data;
using Kilian.Api.ProceedsAccounts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Categories;

public sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> category)
    {
        category.ToTable("Categories", table => table.HasCheckConstraint(
            "CK_Categories_Account",
            $"([Id] = '{Category.CommissionId}' AND [ProceedsAccountId] IS NULL) OR ([Id] <> '{Category.CommissionId}' AND [ProceedsAccountId] IS NOT NULL)"));
        category.HasKey(c => c.Id);
        category.Property(c => c.Id).ValueGeneratedNever();
        category.Property(c => c.Name).HasMaxLength(Category.NameMaxLength).UseCollation(KilianDbContext.NameCollation).IsRequired();
        category.Property(c => c.RowVersion).IsRowVersion();
        category.Property(c => c.NoCustomerDiscount).HasDefaultValue(false);
        // A unique index treats NULL as a value, so two top-level categories with the same name collide; HasFilter(null)
        // keeps EF from adding the default "[ParentId] IS NOT NULL" filter that would let them through.
        category.HasIndex(c => new { c.ParentId, c.Name }).IsUnique().HasFilter(null);
        category.HasIndex(c => c.ProceedsAccountId);
        category.HasOne(c => c.Parent).WithMany(c => c.Subcategories).HasForeignKey(c => c.ParentId).OnDelete(DeleteBehavior.NoAction);
        category.HasOne(c => c.ProceedsAccount).WithMany().HasForeignKey(c => c.ProceedsAccountId).OnDelete(DeleteBehavior.NoAction);
        category.HasData(new { Id = Category.CommissionId, Name = Category.CommissionName, IsActive = true, NoCustomerDiscount = false });
    }
}
