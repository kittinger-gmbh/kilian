using Kilian.Api.Categories;
using Kilian.Api.MovementReasons;
using Kilian.Api.ProceedsAccounts;
using Kilian.Api.Vendors;
using Kilian.Import.Target;
using Kilian.Import.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Import.Tests.Integration;

/// <summary>
/// The target checks of research R5 that do not need a restore: pending migrations and an empty target (FR-019a).
/// The permission check is covered by the run frame tests. Needs <c>KILIAN_TEST_SQL</c>.
/// </summary>
public sealed class TargetPreconditionsTests
{
    [Fact]
    public async Task MigratedEmptyTargetHasNoRefusals()
    {
        await using var target = await TargetDatabase.CreateAsync();

        var refusals = await TargetPreconditions.CheckAsync(target.ConnectionString);

        // The four fixed movement reasons seeded by the migrations do not count as content.
        Assert.Empty(refusals);
    }

    [Fact]
    public async Task TargetWithOnlyTheBuiltInCommissionCategoryIsEmpty()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var context = target.CreateContext();
        Assert.Equal(Category.CommissionId, (await context.Categories.SingleAsync()).Id);

        var refusals = await TargetPreconditions.CheckAsync(target.ConnectionString);

        Assert.Empty(refusals);
    }

    [Fact]
    public async Task TargetWithAnotherCategoryIsRefusedNamingTheKind()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using (var context = target.CreateContext())
        {
            var account = new ProceedsAccount { AccountNumber = 3000, Name = "Verrechnung" };
            context.ProceedsAccounts.Add(account);
            context.Categories.Add(new Category { Name = "Mode Muster", ParentId = Category.CommissionId, ProceedsAccountId = account.Id });
            await context.SaveChangesAsync();
        }

        var refusals = await TargetPreconditions.CheckAsync(target.ConnectionString);

        var refusal = Assert.Single(refusals);
        Assert.Contains("Kategorien", refusal, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PendingMigrationsAreRefused()
    {
        await using var target = await TargetDatabase.CreateUnmigratedAsync();

        var refusals = await TargetPreconditions.CheckAsync(target.ConnectionString);

        var refusal = Assert.Single(refusals);
        Assert.Contains("Ausstehende Migrationen", refusal, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TargetWithAVendorIsRefusedNamingTheKind()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using (var context = target.CreateContext())
        {
            context.Vendors.Add(new Vendor { Name = "Schaut", CalculationFactor = 2.5m });
            await context.SaveChangesAsync();
        }

        var refusals = await TargetPreconditions.CheckAsync(target.ConnectionString);

        var refusal = Assert.Single(refusals);
        Assert.Contains("Lieferanten", refusal, StringComparison.Ordinal);
        Assert.DoesNotContain("Bewegungsgründe", refusal, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TargetWithACustomMovementReasonIsRefused()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using (var context = target.CreateContext())
        {
            context.MovementReasons.Add(new MovementReason { Name = "Korrektur (Altsystem)", FixedKind = null });
            await context.SaveChangesAsync();
        }

        var refusals = await TargetPreconditions.CheckAsync(target.ConnectionString);

        var refusal = Assert.Single(refusals);
        Assert.Contains("Bewegungsgründe", refusal, StringComparison.Ordinal);
    }
}
