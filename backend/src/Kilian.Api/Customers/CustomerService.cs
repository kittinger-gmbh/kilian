using System.Linq.Expressions;
using System.Security.Claims;
using System.Text.Json;
using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.DiscountLevels;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.Labels;
using Kilian.Api.Pos;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Kilian.Api.Customers;

/// <summary>
/// The rules and transactions of customer master data (feature 015; research R4, R6). Lock order: register, register state, then discount
/// level, then customer, then articles and location. The level is locked before the customer, see <see cref="CustomerEndpoints"/>. Returns data
/// and refusals; <see cref="CustomerEndpoints"/> builds the HTTP answers. Personal data never reaches a log line (FR-046).
/// </summary>
internal static partial class CustomerService
{
    private const string LogCategory = "Kilian.Api.Customers";
    private const int MaxCardAttempts = 5;

    public static async Task<CustomerOutcome> CreateAsync(
        CustomerRequest request,
        ClaimsPrincipal user,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        if (!request.JsonContentType)
        {
            return new CustomerOutcome(DomainRefusal.UnsupportedMediaType(), null, null);
        }

        if (await request.ReadObject(cancellationToken) is not { } root)
        {
            return new CustomerOutcome(DomainRefusal.InvalidBody(), null, null);
        }

        var input = CustomerInput.From(root);
        var errors = input.ValidateCreate();
        if (errors.Count > 0)
        {
            return new CustomerOutcome(DomainRefusal.Validation(errors), null, null);
        }

        var normalised = input.Normalised();
        var supplied = normalised.CardNumber is { } typed ? CustomerCards.Validate(typed).Ean : null;
        var actor = CurrentUser.From(user, loggers.CreateLogger<CurrentUser>());

        // A generated number can (very rarely) collide with a pre-printed one entered at the same moment: take the next counter then.
        for (var attempt = 1; ; attempt++)
        {
            var outcome = await db.InTransactionAsync(
                transaction => TryCreateAsync(transaction, db, time, actor, normalised, supplied, cancellationToken),
                cancellationToken);
            if (outcome.Retry && attempt < MaxCardAttempts)
            {
                continue;
            }

            if (outcome.Refusal is not null)
            {
                return outcome;
            }

            var customer = outcome.Customer!;
            loggers.CreateLogger(LogCategory).LogInformation("Customer {CustomerId} {Event}", customer.Id, HistoryEvent.Created);
            return outcome;
        }
    }

    private static async Task<CustomerOutcome> TryCreateAsync(
        IDbContextTransaction transaction,
        KilianDbContext db,
        TimeProvider time,
        CurrentUser actor,
        CustomerInput input,
        string? supplied,
        CancellationToken cancellationToken)
    {
        // The level row is locked first (WITH UPDLOCK), so that DELETE /api/discount-levels/{id} cannot interleave.
        DiscountLevel? level = null;
        if (input.DiscountLevelGiven)
        {
            if (input.DiscountLevelGuid is { } levelId)
            {
                level = await db.LockAsync<DiscountLevel>(levelId, cancellationToken);
                if (level is null)
                {
                    return new CustomerOutcome(LevelNotFound(), null, null);
                }
            }
        }
        else if (await db.DiscountLevels.AsNoTracking().Where(l => l.IsDefault).Select(l => (Guid?)l.Id).FirstOrDefaultAsync(cancellationToken) is { } defaultId)
        {
            level = await db.LockAsync<DiscountLevel>(defaultId, cancellationToken);
        }

        string ean;
        var origin = CardNumberOrigin.Supplied;
        if (supplied is not null)
        {
            if (await db.CustomerCardNumbers.AsNoTracking().AnyAsync(c => c.Ean == supplied, cancellationToken))
            {
                return new CustomerOutcome(Refused("cardNumberTaken"), null, null);
            }

            ean = supplied;
        }
        else
        {
            if (await CustomerCards.NextAsync(db, cancellationToken) is not { } generated)
            {
                await transaction.RollbackAsync(cancellationToken);
                return new CustomerOutcome(Refused("customerRangeExhausted"), null, null);
            }

            ean = generated;
            origin = CardNumberOrigin.Generated;
        }

        var number = (await db.Database.SqlQueryRaw<int>("SELECT NEXT VALUE FOR CustomerNumbers AS [Value]").ToListAsync(cancellationToken)).Single();
        var now = time.GetUtcNow();
        var customer = new Customer
        {
            Number = number,
            Status = CustomerStatus.Active,
            FirstName = input.FirstName,
            LastName = input.LastName,
            Street = input.Street,
            HouseNumber = input.HouseNumber,
            Plz = input.Plz,
            Place = input.Place,
            Email = input.Email,
            Phone = input.Phone,
            DiscountLevelId = level?.Id,
            CardEan = ean,
            CreatedAt = now,
        };
        db.Customers.Add(customer);
        db.CustomerCardNumbers.Add(new CustomerCardNumber { Ean = ean, CustomerId = customer.Id, Origin = origin, IssuedAt = now });
        HistoryWriter.Add(db, HistoryEntityType.Customer, customer.Id, HistoryEvent.Created, actor, time.GetUtcNow(), CustomerHistory.Created(customer, level));
        try
        {
            // The customer, its card row and its history entry exist together or not at all.
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
        {
            await transaction.RollbackAsync(cancellationToken);
            db.ChangeTracker.Clear();
            return supplied is not null
                ? new CustomerOutcome(Refused("cardNumberTaken"), null, null)
                : new CustomerOutcome(null, null, null, Retry: true);
        }

        return new CustomerOutcome(null, customer, level);
    }

    public static async Task<CustomerOutcome> UpdateAsync(
        Guid id,
        CustomerRequest request,
        ClaimsPrincipal user,
        bool showActor,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        // Order (research R4): existence, If-Match presence, If-Match value, the state of the customer, then the body.
        var current = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (CheckPreconditions(request.IfMatch, current?.RowVersion) is { } early)
        {
            return await StaleAsync(early, current, request.IfMatch, db, showActor, cancellationToken);
        }

        if (StateRefusal(current!) is { } state)
        {
            return new CustomerOutcome(state, null, null);
        }

        if (!request.JsonContentType)
        {
            return new CustomerOutcome(DomainRefusal.UnsupportedMediaType(), null, null);
        }

        if (await request.ReadObject(cancellationToken) is not { } root)
        {
            return new CustomerOutcome(DomainRefusal.InvalidBody(), null, null);
        }

        var input = CustomerInput.From(root);
        var errors = new Dictionary<string, string[]>(input.Validate());
        if (JsonBody.PresentFixed(root, "cardNumber").Count > 0)
        {
            // FR-015: the card number is replaced by its own endpoint, never by an update.
            errors["cardNumber"] = ["notChangeable"];
        }

        if (errors.Count > 0)
        {
            return new CustomerOutcome(DomainRefusal.Validation(errors), null, null);
        }

        var normalised = input.Normalised();
        var actor = CurrentUser.From(user, loggers.CreateLogger<CurrentUser>());
        var outcome = await db.InTransactionAsync<CustomerOutcome>(async transaction =>
        {

            // Level first, then the customer (see the lock order above).
            DiscountLevel? newLevel = null;
            if (input.DiscountLevelGuid is { } levelId)
            {
                newLevel = await db.LockAsync<DiscountLevel>(levelId, cancellationToken);
                if (newLevel is null)
                {
                    return new CustomerOutcome(LevelNotFound(), null, null);
                }
            }

            var customer = await db.LockAsync<Customer>(id, cancellationToken);
            if (CheckPreconditions(request.IfMatch, customer?.RowVersion) is { } stale)
            {
                return await StaleAsync(stale, customer, request.IfMatch, db, showActor, cancellationToken);
            }

            if (StateRefusal(customer!) is { } refused)
            {
                return new CustomerOutcome(refused, null, null);
            }

            var oldLevel = await CustomerQueries.ReadLevel(db, customer!.DiscountLevelId, cancellationToken);
            var before = new Customer
            {
                Id = customer.Id,
                FirstName = customer.FirstName,
                LastName = customer.LastName,
                Street = customer.Street,
                HouseNumber = customer.HouseNumber,
                Plz = customer.Plz,
                Place = customer.Place,
                Email = customer.Email,
                Phone = customer.Phone,
                CardEan = customer.CardEan,
                Status = customer.Status,
            };
            customer.FirstName = normalised.FirstName;
            customer.LastName = normalised.LastName;
            customer.Street = normalised.Street;
            customer.HouseNumber = normalised.HouseNumber;
            customer.Plz = normalised.Plz;
            customer.Place = normalised.Place;
            customer.Email = normalised.Email;
            customer.Phone = normalised.Phone;
            customer.DiscountLevelId = newLevel?.Id;
            var changes = CustomerHistory.Changed(before, oldLevel, customer, newLevel);
            if (changes.Count == 0)
            {
                // Nothing happened: no write, no history entry, same ETag.
                return new CustomerOutcome(null, customer, newLevel);
            }

            HistoryWriter.Add(db, HistoryEntityType.Customer, id, HistoryEvent.Changed, actor, time.GetUtcNow(), changes);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            loggers.CreateLogger(LogCategory).LogInformation("Customer {CustomerId} {Event}", id, HistoryEvent.Changed);
            return new CustomerOutcome(null, customer, newLevel);
        }, cancellationToken);

        return outcome;
    }

    /// <summary>
    /// A stale <c>If-Match</c> answers 412 with the current state of the customer (the endpoint writes the body and the ETag), so that the user
    /// sees what changed in between; every other refusal is returned as it is.
    /// </summary>
    private static async Task<CustomerOutcome> StaleAsync(
        DomainRefusal refusal,
        Customer? current,
        string? ifMatch,
        KilianDbContext db,
        bool showActor,
        CancellationToken cancellationToken)
    {
        if (current is null || ETags.ParseIfMatch(ifMatch, out _) == IfMatchResult.Missing)
        {
            return new CustomerOutcome(refusal, null, null);
        }

        var level = await CustomerQueries.ReadLevel(db, current.DiscountLevelId, cancellationToken);
        var details = await CustomerQueries.ViewOf(db, current, level, showActor, cancellationToken);
        return new CustomerOutcome(null, current, level, StaleBody: details);
    }

    /// <summary>The checks of the stored row: the customer exists (404), <c>If-Match</c> is present and not <c>*</c> (428), and it matches the <c>rowversion</c> (412).</summary>
    private static DomainRefusal? CheckPreconditions(string? ifMatch, byte[]? currentRowVersion)
    {
        if (currentRowVersion is null)
        {
            return DomainRefusal.NotFound();
        }

        switch (ETags.ParseIfMatch(ifMatch, out var expected))
        {
            case IfMatchResult.Missing:
                return DomainRefusal.PreconditionRequired();
            case IfMatchResult.Malformed:
                return DomainRefusal.PreconditionFailed();
        }

        return currentRowVersion.AsSpan().SequenceEqual(expected) ? null : DomainRefusal.PreconditionFailed();
    }

    /// <summary>409 <c>customerInactive</c> / <c>customerAnonymised</c> (FR-042); <c>null</c> for an active customer.</summary>
    internal static DomainRefusal? StateRefusal(Customer customer) => customer.Status switch
    {
        CustomerStatus.Deactivated => Refused("customerInactive"),
        CustomerStatus.Anonymised => Refused("customerAnonymised"),
        _ => null,
    };

    private static DomainRefusal Refused(string code) => DomainRefusal.Conflict(code);

    private static DomainRefusal LevelNotFound() =>
        DomainRefusal.Validation(new Dictionary<string, string[]> { ["discountLevelId"] = ["notFound"] });
}
