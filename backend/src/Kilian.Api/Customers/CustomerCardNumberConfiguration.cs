using Kilian.Api.Articles;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Customers;

public sealed class CustomerCardNumberConfiguration : IEntityTypeConfiguration<CustomerCardNumber>
{
    public void Configure(EntityTypeBuilder<CustomerCardNumber> card)
    {
        // Every card number ever issued; deliberately no foreign key to Customers: the row outlives the customer and keeps the number blocked.
        card.ToTable("CustomerCardNumbers", table =>
        {
            table.HasCheckConstraint("CK_CustomerCardNumbers_Ean", "[Ean] LIKE '2147391[0-9][0-9][0-9][0-9][0-9][0-9]'");
            table.HasCheckConstraint("CK_CustomerCardNumbers_Origin", "[Origin] BETWEEN 1 AND 2");
        });
        card.HasKey(c => c.Ean);
        card.Property(c => c.Ean).HasColumnType("char(13)").ValueGeneratedNever();
        card.Property(c => c.Origin).HasConversion<byte>();
        card.HasIndex(c => c.CustomerId);
    }
}
