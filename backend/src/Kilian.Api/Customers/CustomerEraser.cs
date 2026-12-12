using System.Text.Json;
using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.DiscountLevels;
using Kilian.Api.History;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Customers;

/// <summary>How an erase or card replacement ended.</summary>
public enum EraseStatus
{
    /// <summary>Done and committed.</summary>
    Done,

    /// <summary>The customer does not exist (any more).</summary>
    NotFound,

    /// <summary>The given row version is no longer the current one; <see cref="EraseResult.Customer"/> holds the current state.</summary>
    Stale,

    /// <summary>Refused for the business reason in <see cref="EraseResult.Code"/>.</summary>
    Refused,

    /// <summary>A pre-printed card number collided with another one in the same moment; the caller retries a generated number only.</summary>
    Retry,
}

/// <summary>The outcome of <see cref="CustomerEraser"/>; <see cref="Customer"/> is set for <see cref="EraseStatus.Done"/> and <see cref="EraseStatus.Stale"/>.</summary>
public sealed record EraseResult(EraseStatus Status, string? Code = null, Customer? Customer = null, DiscountLevel? Level = null);

/// <summary>
/// Anonymises and deletes customers (feature 015 US5, FR-043–FR-045; research R6, R7) and replaces a card. The one place for these rules: the
/// endpoints call it with the user's <c>If-Match</c>; the retention sweep (T101) calls <see cref="AnonymiseAsync"/> and
/// <see cref="DeleteAsync"/> with <see cref="SystemActor"/> and no row version. Every method runs in the execution strategy under the
/// customer row lock (<c>UPDLOCK, ROWLOCK</c>), the same lock a sale takes after the register state (lock order register, register state,
/// customer, articles, location), so a sale and an erase are strictly ordered. Nothing here logs; callers log ids only.
/// </summary>
public static class CustomerEraser
{
    /// <summary>The actor of jobs: shown in the history as "automatisch".</summary>
    public static readonly CurrentUser SystemActor = new("system", "automatisch", null, []);

    /// <summary>
    /// Anonymises the customer: personal columns and the card number are removed (the card row stays, detached and blocked), the personal
    /// changes of the history are scrubbed (R7), one <c>Anonymised</c> entry is added. Refused with <c>customerAnonymised</c> or
    /// <c>customerHasNoSales</c>. <paramref name="expectedRowVersion"/> is the <c>If-Match</c> value, or <c>null</c> for a job.
    /// </summary>
    public static Task<EraseResult> AnonymiseAsync(
        KilianDbContext db,
        TimeProvider time,
        Guid customerId,
        CurrentUser actor,
        byte[]? expectedRowVersion = null,
        CancellationToken cancellationToken = default) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var customer = await db.LockAsync<Customer>(customerId, cancellationToken);
            if (Check(customer, expectedRowVersion) is { } early)
            {
                return early;
            }

            if (customer!.Status == CustomerStatus.Anonymised)
            {
                return Refused("customerAnonymised");
            }

            if (!await HasSalesAsync(db, customerId, cancellationToken))
            {
                return Refused("customerHasNoSales");
            }

            var entries = await db.HistoryEntries
                .Where(e => e.EntityType == HistoryEntityType.Customer && e.EntityId == customerId)
                .ToListAsync(cancellationToken);
            foreach (var entry in entries)
            {
                var scrubbed = CustomerHistory.Scrub(entry).Changes;
                if (scrubbed != entry.Changes)
                {
                    entry.Changes = scrubbed;
                }
            }

            await db.CustomerCardNumbers.Where(c => c.CustomerId == customerId).ExecuteUpdateAsync(set => set.SetProperty(c => c.CustomerId, (Guid?)null), cancellationToken);
            customer.Status = CustomerStatus.Anonymised;
            customer.FirstName = null;
            customer.LastName = null;
            customer.Street = null;
            customer.HouseNumber = null;
            customer.Plz = null;
            customer.Place = null;
            customer.Email = null;
            customer.Phone = null;
            customer.CardEan = null;
            customer.DiscountLevelId = null;
            db.HistoryEntries.Add(NewEntry(time, customerId, HistoryEvent.Anonymised, actor, []));
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new EraseResult(EraseStatus.Done, Customer: customer);
        });

    /// <summary>
    /// Deletes the customer and its history; the card row stays, detached and blocked. Refused with <c>customerHasSales</c> when any sale or
    /// cancellation links the customer (checked under the lock, so a sale cannot slip in).
    /// </summary>
    public static Task<EraseResult> DeleteAsync(
        KilianDbContext db,
        Guid customerId,
        byte[]? expectedRowVersion = null,
        CancellationToken cancellationToken = default) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var customer = await db.LockAsync<Customer>(customerId, cancellationToken);
            if (Check(customer, expectedRowVersion) is { } early)
            {
                return early;
            }

            if (await HasSalesAsync(db, customerId, cancellationToken))
            {
                return Refused("customerHasSales");
            }

            await db.HistoryEntries
                .Where(e => e.EntityType == HistoryEntityType.Customer && e.EntityId == customerId)
                .ExecuteDeleteAsync(cancellationToken);
            await db.CustomerCardNumbers.Where(c => c.CustomerId == customerId).ExecuteUpdateAsync(set => set.SetProperty(c => c.CustomerId, (Guid?)null), cancellationToken);
            db.Customers.Remove(customer!);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new EraseResult(EraseStatus.Done);
        });

    /// <summary>
    /// Deactivates or reactivates (FR-042). Refused with <c>customerAnonymised</c>. Setting the state a customer already has changes nothing.
    /// </summary>
    public static Task<EraseResult> SetActiveAsync(
        KilianDbContext db,
        TimeProvider time,
        Guid customerId,
        bool active,
        CurrentUser actor,
        byte[]? expectedRowVersion,
        CancellationToken cancellationToken = default) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var customer = await db.LockAsync<Customer>(customerId, cancellationToken);
            if (Check(customer, expectedRowVersion) is { } early)
            {
                return early;
            }

            if (customer!.Status == CustomerStatus.Anonymised)
            {
                return Refused("customerAnonymised");
            }

            var target = active ? CustomerStatus.Active : CustomerStatus.Deactivated;
            var level = await ReadLevelAsync(db, customer.DiscountLevelId, cancellationToken);
            if (customer.Status != target)
            {
                var changes = new[] { new HistoryChange("status", CustomerStatusJson(customer.Status), CustomerStatusJson(target)) };
                customer.Status = target;
                db.HistoryEntries.Add(NewEntry(time, customerId, active ? HistoryEvent.Reactivated : HistoryEvent.Deactivated, actor, changes));
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }

            return new EraseResult(EraseStatus.Done, Customer: customer, Level: level);
        });

    /// <summary>
    /// Replaces the card (FR-015): a supplied number (already validated) or, when <paramref name="suppliedCard"/> is <c>null</c>, the next
    /// generated one. The old row is kept, detached and blocked. Refused with <c>customerInactive</c>, <c>customerAnonymised</c>,
    /// <c>cardNumberTaken</c> or <c>customerRangeExhausted</c>.
    /// </summary>
    public static async Task<EraseResult> ReplaceCardAsync(
        KilianDbContext db,
        TimeProvider time,
        Guid customerId,
        string? suppliedCard,
        CurrentUser actor,
        byte[]? expectedRowVersion,
        CancellationToken cancellationToken = default)
    {
        const int maxAttempts = 5;
        for (var attempt = 1; ; attempt++)
        {
            var result = await db.Database.CreateExecutionStrategy().ExecuteAsync(
                () => TryReplaceCardAsync(db, time, customerId, suppliedCard, actor, expectedRowVersion, cancellationToken));
            if (result.Status != EraseStatus.Retry || attempt >= maxAttempts)
            {
                return result.Status == EraseStatus.Retry ? Refused("cardNumberTaken") : result;
            }
        }
    }

    private static async Task<EraseResult> TryReplaceCardAsync(
        KilianDbContext db,
        TimeProvider time,
        Guid customerId,
        string? suppliedCard,
        CurrentUser actor,
        byte[]? expectedRowVersion,
        CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var customer = await db.LockAsync<Customer>(customerId, cancellationToken);
        if (Check(customer, expectedRowVersion) is { } early)
        {
            return early;
        }

        switch (customer!.Status)
        {
            case CustomerStatus.Anonymised:
                return Refused("customerAnonymised");
            case CustomerStatus.Deactivated:
                return Refused("customerInactive");
        }

        string ean;
        var origin = CardNumberOrigin.Supplied;
        if (suppliedCard is not null)
        {
            if (await db.CustomerCardNumbers.AsNoTracking().AnyAsync(c => c.Ean == suppliedCard, cancellationToken))
            {
                return Refused("cardNumberTaken");
            }

            ean = suppliedCard;
        }
        else
        {
            if (await CustomerCards.NextAsync(db, cancellationToken) is not { } generated)
            {
                return Refused("customerRangeExhausted");
            }

            ean = generated;
            origin = CardNumberOrigin.Generated;
        }

        var oldEan = customer.CardEan;
        var level = await ReadLevelAsync(db, customer.DiscountLevelId, cancellationToken);
        await db.CustomerCardNumbers.Where(c => c.CustomerId == customerId).ExecuteUpdateAsync(set => set.SetProperty(c => c.CustomerId, (Guid?)null), cancellationToken);
        customer.CardEan = ean;
        db.CustomerCardNumbers.Add(new CustomerCardNumber { Ean = ean, CustomerId = customerId, Origin = origin, IssuedAt = time.GetUtcNow() });
        var changes = new[] { new HistoryChange("cardNumber", oldEan is null ? null : System.Text.Json.Nodes.JsonValue.Create(oldEan), System.Text.Json.Nodes.JsonValue.Create(ean)) };
        db.HistoryEntries.Add(NewEntry(time, customerId, HistoryEvent.CardReplaced, actor, changes));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
        {
            await transaction.RollbackAsync(cancellationToken);
            db.ChangeTracker.Clear();
            return suppliedCard is not null ? Refused("cardNumberTaken") : new EraseResult(EraseStatus.Retry);
        }

        return new EraseResult(EraseStatus.Done, Customer: customer, Level: level);
    }

    private static EraseResult? Check(Customer? customer, byte[]? expectedRowVersion)
    {
        if (customer is null)
        {
            return new EraseResult(EraseStatus.NotFound);
        }

        return expectedRowVersion is not null && !customer.RowVersion.AsSpan().SequenceEqual(expectedRowVersion)
            ? new EraseResult(EraseStatus.Stale, Customer: customer)
            : null;
    }

    private static EraseResult Refused(string code) => new(EraseStatus.Refused, code);

    /// <summary>Any sale or cancellation linking the customer; only those two kinds can carry a customer (CK_RegisterTransactions_CustomerKind).</summary>
    private static Task<bool> HasSalesAsync(KilianDbContext db, Guid customerId, CancellationToken cancellationToken) =>
        db.RegisterTransactions.AsNoTracking().AnyAsync(t => t.CustomerId == customerId, cancellationToken);

    private static async Task<DiscountLevel?> ReadLevelAsync(KilianDbContext db, Guid? levelId, CancellationToken cancellationToken) =>
        levelId is { } id ? await db.DiscountLevels.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id, cancellationToken) : null;

    private static System.Text.Json.Nodes.JsonNode CustomerStatusJson(CustomerStatus status) =>
        System.Text.Json.Nodes.JsonValue.Create(CustomerHistory.StatusName(status))!;

    private static HistoryEntry NewEntry(TimeProvider time, Guid id, HistoryEvent historyEvent, CurrentUser actor, IReadOnlyList<HistoryChange> changes) =>
        new()
        {
            EntityType = HistoryEntityType.Customer,
            EntityId = id,
            Event = historyEvent,
            OccurredAt = time.GetUtcNow(),
            ActorId = actor.Id,
            ActorName = actor.DisplayName,
            Changes = JsonSerializer.Serialize(changes, HistoryEndpoints.Json),
        };
}
