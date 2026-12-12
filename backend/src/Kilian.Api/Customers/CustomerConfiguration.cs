using Kilian.Api.Data;
using Kilian.Api.DiscountLevels;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Customers;

public sealed class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> customer)
    {
        customer.ToTable("Customers", table =>
        {
            table.HasCheckConstraint("CK_Customers_Status", "[Status] BETWEEN 1 AND 3");
            table.HasCheckConstraint(
                "CK_Customers_Anonymised",
                "([Status] = 3 AND [FirstName] IS NULL AND [LastName] IS NULL AND [CardEan] IS NULL) " +
                "OR ([Status] <> 3 AND [FirstName] IS NOT NULL AND [LastName] IS NOT NULL AND [CardEan] IS NOT NULL)");
            table.HasCheckConstraint("CK_Customers_Plz", "[Plz] IS NULL OR [Plz] LIKE '[1-9][0-9][0-9][0-9]'");
        });
        customer.HasKey(c => c.Id);
        customer.Property(c => c.Id).ValueGeneratedNever();
        customer.Property(c => c.Number).ValueGeneratedNever();
        customer.Property(c => c.Status).HasConversion<byte>();
        customer.Property(c => c.FirstName).HasMaxLength(Customer.NameMaxLength).UseCollation(KilianDbContext.NameCollation);
        customer.Property(c => c.LastName).HasMaxLength(Customer.NameMaxLength).UseCollation(KilianDbContext.NameCollation);
        customer.Property(c => c.Street).HasMaxLength(Customer.StreetMaxLength).UseCollation(KilianDbContext.NameCollation);
        customer.Property(c => c.HouseNumber).HasMaxLength(Customer.HouseNumberMaxLength).UseCollation(KilianDbContext.NameCollation);
        customer.Property(c => c.Plz).HasColumnType("char(4)");
        customer.Property(c => c.Place).HasMaxLength(Customer.PlaceMaxLength).UseCollation(KilianDbContext.NameCollation);
        customer.Property(c => c.Email).HasMaxLength(Customer.EmailMaxLength).UseCollation(KilianDbContext.NameCollation);
        customer.Property(c => c.Phone).HasMaxLength(Customer.PhoneMaxLength);
        customer.Property(c => c.CardEan).HasColumnType("char(13)");
        customer.Property(c => c.RowVersion).IsRowVersion();
        customer.HasIndex(c => c.Number).IsUnique();
        customer.HasIndex(c => new { c.Status, c.LastName, c.FirstName });
        customer.HasIndex(c => new { c.Status, c.LastSaleAt });
        customer.HasIndex(c => new { c.Status, c.CreatedAt });
        customer.HasIndex(c => c.Plz);
        customer.HasIndex(c => c.CardEan).IsUnique().HasFilter("[CardEan] IS NOT NULL").HasDatabaseName("UX_Customers_CardEan");
        customer.HasOne<DiscountLevel>().WithMany().HasForeignKey(c => c.DiscountLevelId).OnDelete(DeleteBehavior.NoAction);
    }
}
