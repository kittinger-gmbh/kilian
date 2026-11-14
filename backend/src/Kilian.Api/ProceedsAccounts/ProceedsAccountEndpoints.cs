using System.Text.Json;
using Kilian.Api.Auth;
using Kilian.Api.Categories;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.TaxRates;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;

namespace Kilian.Api.ProceedsAccounts;

/// <summary>
/// Proceeds-account endpoints (data-model.md, research R3 to R5). Number and tax rate never change, only the name does.
/// Create and reactivate read the tax rate with an update lock inside one transaction (lock order: tax rate, then account).
/// </summary>
public static class ProceedsAccountEndpoints
{
    private const string ProblemJson = "application/problem+json";
    private const string LogCategory = "Kilian.Api.ProceedsAccounts";

    public static IEndpointRouteBuilder MapProceedsAccounts(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/proceeds-accounts");

        group.MapGet("/", ListAccounts)
            .WithName("listProceedsAccounts")
            .WithSummary("All accounts (proceeds and asset), active and deactivated, by account number; `kind` narrows the list")
            .Produces<ProceedsAccountResponse[]>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithMetadata(new QueryDocumentation([new QueryParameter("kind", JsonSchemaType.String, "`asset` (2000 to 2999) or `proceeds` (4000 to 4999); any other value lists both")]))
            .RequireAuthorization(Permissions.ProceedsAccountsView);

        group.MapPost("/", CreateAccount)
            .WithName("createProceedsAccount")
            .WithSummary("Add a proceeds account (4000 to 4999, with an active tax rate) or an asset account (2000 to 2999, without)")
            .Produces<ProceedsAccountResponse>(StatusCodes.Status201Created)
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(ProceedsAccountInput)))
            .RequireAuthorization(Permissions.ProceedsAccountsManage);

        group.MapGet("/{id:guid}", GetAccount)
            .WithName("getProceedsAccount")
            .WithSummary("One proceeds account")
            .Produces<ProceedsAccountDetails>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.ProceedsAccountsView);

        group.MapPut("/{id:guid}", UpdateAccount)
            .WithName("updateProceedsAccount")
            .WithSummary("Rename a proceeds account (number and tax rate are fixed)")
            .Produces<ProceedsAccountResponse>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(ProceedsAccountUpdateInput)), new IfMatchDocumentation())
            .RequireAuthorization(Permissions.ProceedsAccountsManage);

        group.MapPut("/{id:guid}/active", SetAccountActive)
            .WithName("setProceedsAccountActive")
            .WithSummary("Deactivate (`false`) or reactivate (`true`) a proceeds account")
            .Produces<ProceedsAccountResponse>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(ActiveInput)), new IfMatchDocumentation())
            .RequireAuthorization(Permissions.ProceedsAccountsManage);

        group.MapDelete("/{id:guid}", DeleteAccount)
            .WithName("deleteProceedsAccount")
            .WithSummary("Permanently delete an account that no category, register or sale line uses")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new IfMatchDocumentation())
            .RequireAuthorization(Permissions.ProceedsAccountsManage);

        group.MapGet("/{id:guid}/history", (Guid id, KilianDbContext db, CancellationToken cancellationToken) =>
                HistoryEndpoints.GetHistory(HistoryEntityType.ProceedsAccount, id, db, cancellationToken))
            .WithName("getProceedsAccountHistory")
            .WithSummary("All history entries of a proceeds account, newest first")
            .Produces<HistoryEntryResponse[]>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.ProceedsAccountsManage);

        return endpoints;
    }

    private static async Task<IResult> ListAccounts(string? kind, KilianDbContext db, CancellationToken cancellationToken)
    {
        // One query: tax rate by join (none for asset accounts), category count as a correlated subquery; sorted in the database.
        var accounts = db.ProceedsAccounts.AsNoTracking();
        accounts = kind switch
        {
            "asset" => accounts.Where(a => a.AccountNumber >= 2000 && a.AccountNumber <= 2999),
            "proceeds" => accounts.Where(a => a.AccountNumber >= 4000 && a.AccountNumber <= 4999),
            _ => accounts,
        };
        var rows = await accounts
            .OrderBy(a => a.AccountNumber)
            .Select(a => new { Account = a, Rate = a.TaxRate, Count = db.Categories.Count(c => c.ProceedsAccountId == a.Id) })
            .ToListAsync(cancellationToken);
        return Results.Ok(rows.Select(row =>
        {
            row.Account.TaxRate = row.Rate;
            return ProceedsAccountResponse.From(row.Account, row.Count);
        }));
    }

    private static async Task<IResult> GetAccount(Guid id, HttpContext context, KilianDbContext db, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        var account = await db.ProceedsAccounts.AsNoTracking().Include(a => a.TaxRate).FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (account is null)
        {
            return Preconditions.NotFound();
        }

        var showActor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>()).Permissions.Contains(Permissions.ProceedsAccountsManage);
        var (created, lastChanged) = await HistoryEndpoints.ReadStamps(db, HistoryEntityType.ProceedsAccount, id, showActor, cancellationToken);

        // Tree order: top-level by name, each followed by its subcategories by name.
        var categories = await db.Categories.AsNoTracking()
            .Where(c => c.ProceedsAccountId == id)
            .OrderBy(c => c.ParentId == null ? c.Name : c.Parent!.Name)
            .ThenBy(c => c.ParentId == null ? 0 : 1)
            .ThenBy(c => c.Name)
            .Select(c => new { c.Id, c.Name, ParentName = (string?)c.Parent!.Name, c.IsActive })
            .ToListAsync(cancellationToken);
        var refs = categories.Select(c => new CategoryRef(c.Id, CategoryDisplayName.Of(c.Name, c.ParentName), c.IsActive)).ToList();

        var body = ProceedsAccountDetails.From(ProceedsAccountResponse.From(account, refs.Count), created, lastChanged, refs);
        context.Response.Headers.ETag = body.Etag;
        return Results.Ok(body);
    }

    private static async Task<IResult> CreateAccount(
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var request = context.Request;
        if (!request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(request, cancellationToken) is not { } root)
        {
            return JsonBody.InvalidBody();
        }

        var input = ProceedsAccountInput.From(root);
        var errors = input.Validate();
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var number = input.Number;
        var name = input.TrimmedName!;
        var taxRateId = input.TaxRateId;
        var logger = loggers.CreateLogger(LogCategory);

        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            // The tax rate (proceeds accounts only) is read with an update lock, so it cannot be deleted or deactivated before this transaction ends.
            var rate = taxRateId is { } rateId ? await db.LockAsync<TaxRate>(rateId, cancellationToken) : null;
            var conflicts = new Dictionary<string, string[]>();
            if (taxRateId is not null && rate is null)
            {
                conflicts["taxRateId"] = ["notFound"];
            }
            else if (rate is { IsActive: false })
            {
                conflicts["taxRateId"] = ["inactive"];
            }

            await AddDuplicateErrors(db, conflicts, null, number, name, cancellationToken);
            if (conflicts.Count > 0)
            {
                return new CreateOutcome(null, conflicts);
            }

            var account = new ProceedsAccount { AccountNumber = number, Name = name, TaxRateId = taxRateId, TaxRate = rate };
            db.ProceedsAccounts.Add(account);
            db.HistoryEntries.Add(NewEntry(context, loggers, time, account.Id, HistoryEvent.Created, ProceedsAccountHistory.Created(account)));
            try
            {
                // The unique indexes are the backstop for a concurrent create with the same number or name.
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
            {
                return new CreateOutcome(null, null);
            }

            return new CreateOutcome(account, null);
        });

        if (outcome.Account is null)
        {
            var conflicts = outcome.Conflicts;
            if (conflicts is null)
            {
                db.ChangeTracker.Clear();
                conflicts = new Dictionary<string, string[]>();
                await AddDuplicateErrors(db, conflicts, null, number, name, cancellationToken);
                if (conflicts.Count == 0)
                {
                    throw new InvalidOperationException("A unique index refused the proceeds account, but no duplicate was found.");
                }
            }

            return Refused(logger, HistoryEvent.Created, conflicts);
        }

        var account = outcome.Account;
        logger.LogInformation("ProceedsAccount {Id} {Event}", account.Id, HistoryEvent.Created);

        var body = ProceedsAccountResponse.From(account, 0);
        context.Response.Headers.ETag = body.Etag;
        return Results.Created($"/api/proceeds-accounts/{account.Id}", body);
    }

    private static async Task<IResult> UpdateAccount(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        // Order (research R4): existence, If-Match presence, If-Match value, then the body.
        var account = await db.ProceedsAccounts.Include(a => a.TaxRate).FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
        var request = context.Request;
        if (account is null)
        {
            return Preconditions.NotFound();
        }

        if (Preconditions.Check(request, account.RowVersion) is { } refusal)
        {
            return refusal;
        }

        if (!request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(request, cancellationToken) is not { } root)
        {
            return JsonBody.InvalidBody();
        }

        var input = ProceedsAccountUpdateInput.From(root);
        var errors = input.Validate();
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var name = input.TrimmedName!;
        var logger = loggers.CreateLogger(LogCategory);
        var before = Copy(account);
        account.Name = name;
        var changes = ProceedsAccountHistory.Changed(before, account);
        if (changes.Count == 0)
        {
            // Nothing happened: no write, no history entry, same ETag.
            context.Response.Headers.ETag = ETags.Format(account.RowVersion);
            return Results.Ok(ProceedsAccountResponse.From(account, await CountCategories(db, id, cancellationToken)));
        }

        var conflicts = new Dictionary<string, string[]>();
        await AddDuplicateErrors(db, conflicts, id, null, name, cancellationToken);
        if (conflicts.Count > 0)
        {
            return Refused(logger, HistoryEvent.Changed, conflicts);
        }

        db.HistoryEntries.Add(NewEntry(context, loggers, time, id, HistoryEvent.Changed, changes));
        try
        {
            // One SaveChanges is one transaction: the row and its history entry, guarded by the rowversion.
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return await Gone(db, id, cancellationToken);
        }
        catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
        {
            return Refused(logger, HistoryEvent.Changed, new Dictionary<string, string[]> { ["name"] = ["duplicate"] });
        }

        logger.LogInformation("ProceedsAccount {Id} {Event}", id, HistoryEvent.Changed);

        var body = ProceedsAccountResponse.From(account, await CountCategories(db, id, cancellationToken));
        context.Response.Headers.ETag = body.Etag;
        return Results.Ok(body);
    }

    private static async Task<IResult> SetAccountActive(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        // Order (research R4): existence, If-Match presence, If-Match value, then the body.
        var current = await db.ProceedsAccounts.AsNoTracking().Include(a => a.TaxRate).FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
        var request = context.Request;
        if (current is null)
        {
            return Preconditions.NotFound();
        }

        if (Preconditions.Check(request, current.RowVersion) is { } refusal)
        {
            return refusal;
        }

        if (!request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(request, cancellationToken) is not { } root || JsonBody.GetBoolean(root, "isActive") is not { } isActive)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["isActive"] = ["required"] });
        }

        if (current.IsActive == isActive)
        {
            // Nothing happened: no write, no history entry, same ETag.
            context.Response.Headers.ETag = ETags.Format(current.RowVersion);
            return Results.Ok(ProceedsAccountResponse.From(current, await CountCategories(db, id, cancellationToken)));
        }

        var logger = loggers.CreateLogger(LogCategory);
        var accountEvent = isActive ? HistoryEvent.Reactivated : HistoryEvent.Deactivated;
        // Asset accounts (2000 to 2999) have no tax rate: nothing to lock or check for them.
        var taxRateId = current.TaxRateId;

        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            // Lock order: tax rate, then account. Reactivation needs the rate to stay active until this transaction ends.
            TaxRate? rate = null;
            if (taxRateId is { } rateId)
            {
                rate = isActive ? await db.LockAsync<TaxRate>(rateId, cancellationToken) : await db.TaxRates.AsNoTracking().FirstOrDefaultAsync(r => r.Id == rateId, cancellationToken);
            }

            var account = await db.ProceedsAccounts.FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
            if (account is null)
            {
                return new ActiveOutcome(null, Preconditions.NotFound());
            }

            if (Preconditions.Check(request, account.RowVersion) is { } stale)
            {
                return new ActiveOutcome(null, stale);
            }

            if (isActive && rate is { IsActive: false })
            {
                return new ActiveOutcome(null, ReactivationBlocked(logger, id, rate));
            }

            // Detached views carry the tax rate; the tracked account is not linked to it, so EF never tries to insert the rate.
            var before = Copy(account, rate);
            account.IsActive = isActive;
            var after = Copy(account, rate);
            var changes = isActive ? ProceedsAccountHistory.Reactivated(before, after) : ProceedsAccountHistory.Deactivated(before, after);
            db.HistoryEntries.Add(NewEntry(context, loggers, time, id, accountEvent, changes));
            try
            {
                // The row and its history entry, guarded by the rowversion.
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                return new ActiveOutcome(null, await Gone(db, id, cancellationToken));
            }

            return new ActiveOutcome(Copy(account, rate), null);
        });

        if (outcome.Account is null)
        {
            return outcome.Refusal!;
        }

        logger.LogInformation("ProceedsAccount {Id} {Event}", id, accountEvent);

        var body = ProceedsAccountResponse.From(outcome.Account, await CountCategories(db, id, cancellationToken));
        context.Response.Headers.ETag = body.Etag;
        return Results.Ok(body);
    }

    private static async Task<IResult> DeleteAccount(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        // Same order as the other writes (research R4): existence, If-Match presence, If-Match value.
        var account = await db.ProceedsAccounts.Include(a => a.TaxRate).FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (account is null)
        {
            return Preconditions.NotFound();
        }

        if (Preconditions.Check(context.Request, account.RowVersion) is { } refusal)
        {
            return refusal;
        }

        var logger = loggers.CreateLogger(LogCategory);
        var uses = await CountUses(db, id, cancellationToken);
        if (uses > 0)
        {
            return InUse(logger, id, uses);
        }

        db.HistoryEntries.Add(NewEntry(context, loggers, time, id, HistoryEvent.Deleted, ProceedsAccountHistory.Deleted(account)));
        db.ProceedsAccounts.Remove(account);
        try
        {
            // One SaveChanges is one transaction: the delete and its history entry, guarded by the rowversion.
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return await Gone(db, id, cancellationToken);
        }
        catch (DbUpdateException exception) when (SqlErrors.IsForeignKeyViolation(exception))
        {
            // A category or register was created between the count and the delete.
            db.ChangeTracker.Clear();
            var count = await CountUses(db, id, cancellationToken);
            if (count == 0)
            {
                throw;
            }

            return InUse(logger, id, count);
        }

        logger.LogInformation("ProceedsAccount {Id} {Event}", id, HistoryEvent.Deleted);

        return Results.NoContent();
    }

    private sealed record CreateOutcome(ProceedsAccount? Account, Dictionary<string, string[]>? Conflicts);

    private sealed record ActiveOutcome(ProceedsAccount? Account, IResult? Refusal);

    /// <summary>Adds <c>accountNumber</c> and <c>name</c> <c>duplicate</c> errors; the name compares ignoring capitalisation (column collation). <paramref name="ownId"/> is excluded.</summary>
    private static async Task AddDuplicateErrors(
        KilianDbContext db,
        Dictionary<string, string[]> errors,
        Guid? ownId,
        short? number,
        string name,
        CancellationToken cancellationToken)
    {
        if (number is { } n && await db.ProceedsAccounts.AsNoTracking().AnyAsync(a => a.AccountNumber == n, cancellationToken))
        {
            errors["accountNumber"] = ["duplicate"];
        }

        if (await db.ProceedsAccounts.AsNoTracking().AnyAsync(a => a.Name == name && a.Id != ownId, cancellationToken))
        {
            errors["name"] = ["duplicate"];
        }
    }

    /// <summary>Categories, registers and sale lines that refer to the account (contract: <c>inUse</c> counts them all).</summary>
    private static async Task<int> CountUses(KilianDbContext db, Guid accountId, CancellationToken cancellationToken) =>
        await CountCategories(db, accountId, cancellationToken)
        + await db.Registers.AsNoTracking().CountAsync(r => r.AccountId == accountId, cancellationToken)
        + await db.RegisterSaleLines.AsNoTracking().CountAsync(l => l.AccountId == accountId, cancellationToken);

    private static Task<int> CountCategories(KilianDbContext db, Guid accountId, CancellationToken cancellationToken) =>
        db.Categories.AsNoTracking().CountAsync(c => c.ProceedsAccountId == accountId, cancellationToken);

    private static async Task<IResult> Gone(KilianDbContext db, Guid id, CancellationToken cancellationToken) =>
        await db.ProceedsAccounts.AsNoTracking().AnyAsync(a => a.Id == id, cancellationToken) ? Preconditions.PreconditionFailed() : Preconditions.NotFound();

    private static ProceedsAccount Copy(ProceedsAccount account, TaxRate? taxRate = null) => new()
    {
        Id = account.Id,
        AccountNumber = account.AccountNumber,
        Name = account.Name,
        TaxRateId = account.TaxRateId,
        TaxRate = taxRate ?? account.TaxRate,
        IsActive = account.IsActive,
        RowVersion = account.RowVersion,
    };

    private static HistoryEntry NewEntry(
        HttpContext context,
        ILoggerFactory loggers,
        TimeProvider time,
        Guid id,
        HistoryEvent historyEvent,
        IReadOnlyList<HistoryChange> changes)
    {
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        return new HistoryEntry
        {
            EntityType = HistoryEntityType.ProceedsAccount,
            EntityId = id,
            Event = historyEvent,
            OccurredAt = time.GetUtcNow(),
            ActorId = actor.Id,
            ActorName = actor.DisplayName,
            Changes = JsonSerializer.Serialize(changes, HistoryEndpoints.Json),
        };
    }

    private static IResult Refused(ILogger logger, HistoryEvent historyEvent, Dictionary<string, string[]> errors)
    {
        logger.LogInformation("ProceedsAccount {Event} refused, {Code}", historyEvent, string.Join(",", errors.Select(e => $"{e.Key}:{e.Value[0]}")));
        return Results.ValidationProblem(errors, statusCode: StatusCodes.Status409Conflict);
    }

    private static IResult InUse(ILogger logger, Guid id, int count)
    {
        logger.LogInformation("ProceedsAccount {Id} {Event} refused, {Code}", id, HistoryEvent.Deleted, "inUse");
        return Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?> { ["code"] = "inUse", ["count"] = count });
    }

    private static IResult ReactivationBlocked(ILogger logger, Guid id, TaxRate rate)
    {
        logger.LogInformation("ProceedsAccount {Id} {Event} refused, {Code}", id, HistoryEvent.Reactivated, "reactivationBlocked");
        return Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = "reactivationBlocked",
                ["blockedBy"] = new Dictionary<string, object?> { ["type"] = "taxRate", ["id"] = rate.Id, ["percentage"] = rate.Percentage },
            });
    }
}
