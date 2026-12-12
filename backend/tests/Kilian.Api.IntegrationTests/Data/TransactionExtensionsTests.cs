using Kilian.Api.Data;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.TaxRates;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Data;

public sealed class TransactionExtensionsTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;

    public TransactionExtensionsTests(KilianFactory factory)
    {
        _factory = factory;
        _ = factory.CreateClient();
    }

    private static KilianDbContext NewContext(IServiceScope scope) => scope.ServiceProvider.GetRequiredService<KilianDbContext>();

    private KilianDbContext NewRetryingContext(RetryCounter counter)
    {
        var options = new DbContextOptionsBuilder<KilianDbContext>()
            .UseSqlServer(_factory.ConnectionString, sql => sql.ExecutionStrategy(d => new FailingStrategy(d, counter)))
            .Options;
        return new KilianDbContext(options);
    }

    [Fact]
    public async Task ReturnsTheResultAndCommits()
    {
        using var scope = _factory.Services.CreateScope();
        var db = NewContext(scope);
        var rate = new TaxRate { Percentage = 7m };

        var result = await db.InTransactionAsync(async _ =>
        {
            Assert.NotNull(db.Database.CurrentTransaction);
            db.TaxRates.Add(rate);
            await db.SaveChangesAsync();
            return 42;
        }, CancellationToken.None);

        Assert.Equal(42, result);
        Assert.Null(db.Database.CurrentTransaction);
        using var other = _factory.Services.CreateScope();
        Assert.True(await NewContext(other).TaxRates.AnyAsync(r => r.Id == rate.Id));
    }

    [Fact]
    public async Task AnExceptionRollsBackAndIsRethrown()
    {
        using var scope = _factory.Services.CreateScope();
        var db = NewContext(scope);
        var rate = new TaxRate { Percentage = 8m };

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.InTransactionAsync<int>(async _ =>
        {
            db.TaxRates.Add(rate);
            await db.SaveChangesAsync();
            throw new InvalidOperationException("boom");
        }, CancellationToken.None));

        Assert.Null(db.Database.CurrentTransaction);
        using var other = _factory.Services.CreateScope();
        Assert.False(await NewContext(other).TaxRates.AnyAsync(r => r.Id == rate.Id));
    }

    [Fact]
    public async Task ARefusalThatRollsBackItselfWritesNothingAndIsNotCommitted()
    {
        using var scope = _factory.Services.CreateScope();
        var db = NewContext(scope);
        var rate = new TaxRate { Percentage = 9m };

        var result = await db.InTransactionAsync(async transaction =>
        {
            db.TaxRates.Add(rate);
            await db.SaveChangesAsync();
            await transaction.RollbackAsync();
            return "refused";
        }, CancellationToken.None);

        Assert.Equal("refused", result);
        using var other = _factory.Services.CreateScope();
        Assert.False(await NewContext(other).TaxRates.AnyAsync(r => r.Id == rate.Id));
    }

    [Fact]
    public async Task ACallbackThatCommitsItselfIsNotCommittedTwice()
    {
        using var scope = _factory.Services.CreateScope();
        var db = NewContext(scope);
        var rate = new TaxRate { Percentage = 10m };

        await db.InTransactionAsync(async transaction =>
        {
            db.TaxRates.Add(rate);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return 0;
        }, CancellationToken.None);

        using var other = _factory.Services.CreateScope();
        Assert.True(await NewContext(other).TaxRates.AnyAsync(r => r.Id == rate.Id));
    }

    [Fact]
    public async Task ACancelledTokenStopsBeforeTheCallbackAndLeavesNoTransaction()
    {
        using var scope = _factory.Services.CreateScope();
        var db = NewContext(scope);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var called = false;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => db.InTransactionAsync(_ =>
        {
            called = true;
            return Task.FromResult(0);
        }, cts.Token));

        Assert.False(called);
        Assert.Null(db.Database.CurrentTransaction);
    }

    [Fact]
    public async Task ARetryRunsTheCallbackAgainWithAClearedTrackerAndANewTransaction()
    {
        var counter = new RetryCounter();
        using var db = NewRetryingContext(counter);
        var rate = new TaxRate { Percentage = 11m };
        var attempts = 0;
        var trackedAtStart = new List<int>();
        var transactions = new List<Guid>();

        var result = await db.InTransactionAsync(async transaction =>
        {
            attempts++;
            trackedAtStart.Add(db.ChangeTracker.Entries().Count());
            transactions.Add(transaction.TransactionId);
            db.TaxRates.Add(rate);
            if (attempts == 1)
            {
                throw new TransientTestException();
            }

            await db.SaveChangesAsync();
            return attempts;
        }, CancellationToken.None);

        Assert.Equal(2, result);
        Assert.Equal([0, 0], trackedAtStart);
        Assert.Equal(2, transactions.Distinct().Count());
        Assert.Equal(1, counter.Retries);
        using var other = _factory.Services.CreateScope();
        Assert.Equal(1, await NewContext(other).TaxRates.CountAsync(r => r.Id == rate.Id));
    }

    [Fact]
    public async Task WithoutClearingTheTrackerKeepsEarlierEntities()
    {
        using var scope = _factory.Services.CreateScope();
        var db = NewContext(scope);
        db.TaxRates.Add(new TaxRate { Percentage = 12m });
        var tracked = 0;

        await db.InTransactionAsync(_ =>
        {
            tracked = db.ChangeTracker.Entries().Count();
            return Task.FromResult(0);
        }, CancellationToken.None, clearChangeTracker: false);

        Assert.Equal(1, tracked);
    }

    private sealed class RetryCounter
    {
        public int Retries { get; set; }
    }

    private sealed class TransientTestException : Exception;

    private sealed class FailingStrategy(ExecutionStrategyDependencies dependencies, RetryCounter counter)
        : ExecutionStrategy(dependencies, 3, TimeSpan.FromMilliseconds(5))
    {
        protected override bool ShouldRetryOn(Exception exception)
        {
            if (exception is TransientTestException)
            {
                counter.Retries++;
                return true;
            }

            return false;
        }
    }
}
