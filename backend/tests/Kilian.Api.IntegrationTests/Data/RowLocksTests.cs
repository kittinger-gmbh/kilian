using Kilian.Api.Data;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.TaxRates;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Data;

public sealed class RowLocksTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;

    public RowLocksTests(KilianFactory factory)
    {
        _factory = factory;
        _ = factory.CreateClient();
    }

    [Fact]
    public async Task Lock_WithoutTransaction_Throws()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.LockAsync<TaxRate>(Guid.NewGuid(), CancellationToken.None));
    }

    [Fact]
    public async Task Lock_InsideTransaction_ReadsTheRowOrNull()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        var rate = new TaxRate { Percentage = 20m };
        db.TaxRates.Add(rate);
        await db.SaveChangesAsync();

        // The context uses a retrying execution strategy, so a user transaction runs inside strategy.ExecuteAsync.
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var found = await db.LockAsync<TaxRate>(rate.Id, CancellationToken.None);
            var missing = await db.LockAsync<TaxRate>(Guid.NewGuid(), CancellationToken.None);

            Assert.Equal(20m, found!.Percentage);
            Assert.Null(missing);
        });
    }
}
