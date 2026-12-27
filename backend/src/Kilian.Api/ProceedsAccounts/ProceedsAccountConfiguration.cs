using Kilian.Api.Data;
using Kilian.Api.TaxRates;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.ProceedsAccounts;

public sealed class ProceedsAccountConfiguration : IEntityTypeConfiguration<ProceedsAccount>
{
    public void Configure(EntityTypeBuilder<ProceedsAccount> account)
    {
        account.ToTable("ProceedsAccounts", table => table.HasCheckConstraint(
            "CK_ProceedsAccounts_AccountNumber",
            "([AccountNumber] BETWEEN 2000 AND 2999 AND [TaxRateId] IS NULL) OR ([AccountNumber] BETWEEN 3000 AND 3999 AND [TaxRateId] IS NULL) OR ([AccountNumber] BETWEEN 4000 AND 4999 AND [TaxRateId] IS NOT NULL)"));
        account.HasKey(a => a.Id);
        account.Property(a => a.Id).ValueGeneratedNever();
        account.Property(a => a.AccountNumber).HasColumnType("smallint");
        account.Property(a => a.Name).HasMaxLength(ProceedsAccount.NameMaxLength).UseCollation(KilianDbContext.NameCollation).IsRequired();
        account.Property(a => a.RowVersion).IsRowVersion();
        account.HasIndex(a => a.AccountNumber).IsUnique();
        account.HasIndex(a => a.Name).IsUnique();
        account.HasIndex(a => a.TaxRateId);
        account.HasOne(a => a.TaxRate).WithMany().HasForeignKey(a => a.TaxRateId).OnDelete(DeleteBehavior.NoAction);
    }
}
