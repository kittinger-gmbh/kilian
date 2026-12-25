using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.Labels;
using Kilian.Api.Pos;
using Kilian.Api.Printers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Fiscal;

/// <summary>The body of <c>PUT /api/registers/{id}/fiscal/queue</c> (documentation type; the body is read by hand).</summary>
public sealed record QueueConnectionInput(Guid QueueId);

/// <summary>One row of <c>listSpecialReceipts</c> (contract <c>SpecialReceiptRow</c>): a start, null, monthly, yearly or stop receipt with its fiscal and print status.</summary>
public sealed record SpecialReceiptRowResponse(Guid TransactionId, int Number, string Kind, DateTimeOffset RecordedAt, TransactionFiscal Fiscal, Receipts.ReceiptPrintSummary Print);

/// <summary>One page of <c>listSpecialReceipts</c>.</summary>
public sealed record SpecialReceiptPageResponse(IReadOnlyList<SpecialReceiptRowResponse> Items, int Total);

/// <summary>
/// The fiscal endpoints of a register for the Admin (feature 012). T056: connecting the register to its fiskaltrust queue. Lock order of the write:
/// <c>Registers → RegisterFiscalStates</c> (the register row first, as every register write; the state is not needed, because nothing here changes a
/// balance or a number). The queue check (up to 10 s, a direct call to the cloud cashbox, T124) runs before the transaction, never inside it.
/// </summary>
public static class FiscalEndpoints
{
    private const string ProblemJson = "application/problem+json";
    private const string LoggerName = "Kilian.Api.Fiscal";

    public static IEndpointRouteBuilder MapFiscal(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapSpecialReceipts();
        endpoints.MapFiscalExports();
        endpoints.MapFiscalConnection();
        endpoints.MapPut("/api/registers/{id:guid}/fiscal/queue", ConnectQueue)
            .WithName("connectRegisterQueue")
            .WithSummary("Connect the register to its fiskaltrust queue after a check of the fiskaltrust cloud cashbox")
            .Produces<RegisterFiscalResponse>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<FiscalRefusalBody>(StatusCodes.Status409Conflict, ProblemJson)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(QueueConnectionInput)), new IfMatchDocumentation())
            .RequireAuthorization(Permissions.FiscalManage);

        endpoints.MapGet("/api/fiscal/settings", GetSettings)
            .WithName("getFiscalSettings")
            .WithSummary("The shared SCU step and the certificate serial")
            .Produces<FiscalSettingsResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.FiscalManage);

        endpoints.MapPut("/api/fiscal/settings/scu-registered", MarkScuRegistered)
            .WithName("markScuRegistered")
            .WithSummary("Stamp the step \"Signaturerstellungseinheit registriert\" for all registers (idempotent)")
            .Produces<FiscalSettingsResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.FiscalManage);

        endpoints.MapGet("/api/registers/{id:guid}/fiscal", GetRegisterFiscal)
            .WithName("getRegisterFiscal")
            .WithSummary("Everything the \"Fiskalisierung\" tab shows")
            .Produces<RegisterFiscalResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.FiscalManage);

        endpoints.MapPut("/api/registers/{id:guid}/fiscal/steps/{step}", MarkStep)
            .WithName("markRegisterFiscalStep")
            .WithSummary("Stamp a FinanzOnline step of the register (idempotent)")
            .Produces<RegisterFiscalResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<FiscalRefusalBody>(StatusCodes.Status409Conflict, ProblemJson)
            .RequireAuthorization(Permissions.FiscalManage);

        endpoints.MapPut("/api/registers/{id:guid}/fiscal/outages/{outageId:guid}/reported", MarkOutageReported)
            .WithName("markOutageReported")
            .WithSummary("Stamp \"Ausfall an FinanzOnline gemeldet\" on an outage (idempotent)")
            .Produces<RegisterFiscalResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.FiscalManage);

        endpoints.MapPut("/api/registers/{id:guid}/fiscal/yearly-receipts/{transactionId:guid}/checked", MarkYearlyReceiptChecked)
            .WithName("markYearlyReceiptChecked")
            .WithSummary("Stamp \"Jahresbeleg mit der BMF-Belegcheck-App geprüft\" on a yearly receipt (idempotent)")
            .Produces<RegisterFiscalResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.FiscalManage);

        endpoints.MapGet("/api/registers/{id:guid}/fiscal/special-receipts", ListSpecialReceipts)
            .WithName("listSpecialReceipts")
            .WithSummary("The register's special receipts (start, null, monthly, yearly, stop) for the \"Fiskalisierung\" tab")
            .Produces<SpecialReceiptPageResponse>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.FiscalManage);

        return endpoints;
    }

    /// <summary>Special receipts per page (contract <c>listSpecialReceipts</c>).</summary>
    public const int SpecialReceiptsPageSize = 50;

    /// <summary>
    /// <c>listSpecialReceipts</c> (spec FR-004, research R25): the kinds 5 to 9 of the register, newest first, 50 per page, with fiscal and print status. <c>from</c> and <c>to</c> are shop calendar dates (both inclusive,
    /// both optional); a malformed date, <c>to</c> before <c>from</c> or a page below 1 is 400. The sales and cancellations are not listed here (they are the review's "Belege").
    /// </summary>
    private static async Task<IResult> ListSpecialReceipts(
        Guid id,
        [FromQuery(Name = "from")] string? fromText,
        [FromQuery(Name = "to")] string? toText,
        int? page,
        KilianDbContext db,
        ShopClock clock,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        DateOnly? fromDate = null;
        DateOnly? toDate = null;
        if (fromText is not null)
        {
            if (DateOnly.TryParseExact(fromText, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var parsed))
            {
                fromDate = parsed;
            }
            else
            {
                errors["from"] = ["invalid"];
            }
        }

        if (toText is not null)
        {
            if (DateOnly.TryParseExact(toText, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var parsed))
            {
                toDate = parsed;
            }
            else
            {
                errors["to"] = ["invalid"];
            }
        }

        if (fromDate is { } start && toDate is { } end && end < start)
        {
            errors["to"] = ["beforeFrom"];
        }

        if (page is < 1)
        {
            errors["page"] = ["invalid"];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        if (!await db.Registers.AsNoTracking().AnyAsync(r => r.Id == id, cancellationToken))
        {
            return Preconditions.NotFound();
        }

        var query = from t in db.RegisterTransactions.AsNoTracking()
                    join f in db.FiscalReceipts.AsNoTracking() on t.Id equals f.TransactionId
                    where t.RegisterId == id && t.Kind >= TransactionKind.Start && t.Kind <= TransactionKind.Stop
                    select new { Transaction = t, Fiscal = f };
        if (fromDate is { } firstDay)
        {
            var notBefore = clock.CutoffFor(firstDay.AddDays(-1));
            query = query.Where(x => x.Transaction.RecordedAt >= notBefore);
        }

        if (toDate is { } lastDay)
        {
            var before = clock.CutoffFor(lastDay);
            query = query.Where(x => x.Transaction.RecordedAt < before);
        }

        var total = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderByDescending(x => x.Transaction.RecordedAt).ThenByDescending(x => x.Transaction.Number)
            .Skip(((page ?? 1) - 1) * SpecialReceiptsPageSize)
            .Take(SpecialReceiptsPageSize)
            .ToListAsync(cancellationToken);
        var ids = rows.Select(r => r.Transaction.Id).ToList();
        var prints = (await db.ReceiptPrints.AsNoTracking().Where(p => ids.Contains(p.TransactionId)).ToListAsync(cancellationToken))
            .GroupBy(p => p.TransactionId)
            .ToDictionary(g => g.Key, g => Receipts.ReceiptPrintSummary.From(g.ToList()));
        return Results.Ok(new SpecialReceiptPageResponse(
            rows.Select(r => new SpecialReceiptRowResponse(
                r.Transaction.Id,
                r.Transaction.Number,
                SpecialKindName(r.Transaction.Kind),
                r.Transaction.RecordedAt,
                TransactionFiscal.From(r.Fiscal),
                prints.GetValueOrDefault(r.Transaction.Id) ?? Receipts.ReceiptPrintSummary.From([]))).ToList(),
            total));
    }

    private static string SpecialKindName(TransactionKind kind) => kind switch
    {
        TransactionKind.Start => "start",
        TransactionKind.Null => "null",
        TransactionKind.Monthly => "monthly",
        TransactionKind.Yearly => "yearly",
        _ => "stop",
    };

    /// <summary>
    /// The stamp "Jahresbeleg geprüft" (spec FR-037, research R7): an idempotent stamp (the first one stays) on the fiscal receipt of a yearly receipt of the register, with a history entry of the register when it was set.
    /// The stamp is one conditional update (<c>WHERE CheckedAt IS NULL</c>) after the register row is locked. A transaction that is not a yearly receipt of the register is 404.
    /// </summary>
    private static async Task<IResult> MarkYearlyReceiptChecked(
        Guid id,
        Guid transactionId,
        HttpContext context,
        KilianDbContext db,
        ShopClock clock,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var by = Guid.TryParse(actor.Id, out var actorId) ? actorId : Guid.Empty;
        var name = StampName(actor.DisplayName);
        var now = time.GetUtcNow();
        var stamped = false;
        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync<IResult?>(async () =>
        {
            db.ChangeTracker.Clear();
            stamped = false;
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            if (await db.LockRegisterAsync(id, cancellationToken) is null
                || !await db.RegisterTransactions.AsNoTracking().AnyAsync(t => t.Id == transactionId && t.RegisterId == id && t.Kind == TransactionKind.Yearly, cancellationToken))
            {
                return Preconditions.NotFound();
            }

            stamped = await db.FiscalReceipts.Where(f => f.TransactionId == transactionId && f.CheckedAt == null)
                .ExecuteUpdateAsync(
                    f => f.SetProperty(x => x.CheckedAt, (DateTimeOffset?)now).SetProperty(x => x.CheckedById, (Guid?)by).SetProperty(x => x.CheckedByName, name),
                    cancellationToken) == 1;
            if (stamped)
            {
                var text = $"{clock.ToShopTime(now).ToString("dd.MM.yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture)} ({name})";
                db.HistoryEntries.Add(new HistoryEntry
                {
                    EntityType = HistoryEntityType.Register,
                    EntityId = id,
                    Event = HistoryEvent.Changed,
                    OccurredAt = now,
                    ActorId = actor.Id,
                    ActorName = actor.DisplayName,
                    Changes = JsonSerializer.Serialize(HistoryChange.Changed([("yearlyReceiptChecked", Value(null))], [("yearlyReceiptChecked", Value(text))]), HistoryEndpoints.Json),
                });
            }

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return null;
        });

        if (outcome is not null)
        {
            return outcome;
        }

        if (stamped)
        {
            loggers.CreateLogger(LoggerName).LogInformation("FiscalStep {RegisterId} {Step} stamped", id, "yearlyReceiptChecked");
        }

        var rowVersion = await db.Registers.AsNoTracking().Where(r => r.Id == id).Select(r => r.RowVersion).SingleAsync(cancellationToken);
        context.Response.Headers.ETag = ETags.Format(rowVersion);
        return Results.Ok(await RegisterFiscalView.LoadAsync(db, clock, id, time.GetUtcNow(), cancellationToken));
    }

    /// <summary>
    /// The stamp "Ausfall an FinanzOnline gemeldet" (spec FR-020): an idempotent stamp (the first one stays) with a history entry of the register when it was set. Lock order: the register row first;
    /// the stamp itself is one conditional update of the outage row (<c>WHERE ReportedAt IS NULL</c>). 404 for an outage that is not the register's.
    /// </summary>
    private static async Task<IResult> MarkOutageReported(
        Guid id,
        Guid outageId,
        HttpContext context,
        KilianDbContext db,
        OutageService outages,
        ShopClock clock,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var by = Guid.TryParse(actor.Id, out var actorId) ? actorId : Guid.Empty;
        var name = StampName(actor.DisplayName);
        var now = time.GetUtcNow();
        var stamped = false;
        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync<IResult?>(async () =>
        {
            db.ChangeTracker.Clear();
            stamped = false;
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            if (await db.LockRegisterAsync(id, cancellationToken) is null)
            {
                return Preconditions.NotFound();
            }

            if (await outages.ReportAsync(id, outageId, by, name, cancellationToken) is not { } changed)
            {
                return Preconditions.NotFound();
            }

            stamped = changed;
            if (stamped)
            {
                var text = $"{clock.ToShopTime(now).ToString("dd.MM.yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture)} ({name})";
                db.HistoryEntries.Add(new HistoryEntry
                {
                    EntityType = HistoryEntityType.Register,
                    EntityId = id,
                    Event = HistoryEvent.Changed,
                    OccurredAt = now,
                    ActorId = actor.Id,
                    ActorName = actor.DisplayName,
                    Changes = JsonSerializer.Serialize(HistoryChange.Changed([("outageReported", Value(null))], [("outageReported", Value(text))]), HistoryEndpoints.Json),
                });
            }

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return null;
        });

        if (outcome is not null)
        {
            return outcome;
        }

        if (stamped)
        {
            loggers.CreateLogger(LoggerName).LogInformation("FiscalOutage reported {RegisterId} {OutageId}", id, outageId);
        }

        return Results.Ok(await RegisterFiscalView.LoadAsync(db, clock, id, time.GetUtcNow(), cancellationToken));
    }

    private static async Task<IResult> GetSettings(
        KilianDbContext db,
        HttpContext context,
        Microsoft.Extensions.Options.IOptions<FiscalCloudOptions> cloud,
        CancellationToken cancellationToken)
    {
        var (response, rowVersion) = await LoadSettingsAsync(db, cloud.Value, cancellationToken);
        context.Response.Headers.ETag = ETags.Format(rowVersion);
        return Results.Ok(response);
    }

    /// <summary>
    /// Stamps step 1 for all registers. One conditional update (<c>WHERE ScuRegisteredAt IS NULL</c>): a second call, or a second Admin at the same time, keeps the first stamp. The
    /// shared step belongs to no register, so there is no history entry for it.
    /// </summary>
    private static async Task<IResult> MarkScuRegistered(
        KilianDbContext db,
        HttpContext context,
        Microsoft.Extensions.Options.IOptions<FiscalCloudOptions> cloud,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var by = Guid.TryParse(actor.Id, out var actorId) ? actorId : Guid.Empty;
        var name = StampName(actor.DisplayName);
        var now = time.GetUtcNow();
        var changed = await db.FiscalSettings.Where(s => s.Id == FiscalSettings.SingleId && s.ScuRegisteredAt == null)
            .ExecuteUpdateAsync(
                s => s.SetProperty(x => x.ScuRegisteredAt, (DateTimeOffset?)now).SetProperty(x => x.ScuRegisteredById, (Guid?)by).SetProperty(x => x.ScuRegisteredByName, name),
                cancellationToken);
        if (changed == 1)
        {
            loggers.CreateLogger(LoggerName).LogInformation("FiscalStep {Step} stamped", "scuRegistered");
        }

        var (response, rowVersion) = await LoadSettingsAsync(db, cloud.Value, cancellationToken);
        context.Response.Headers.ETag = ETags.Format(rowVersion);
        return Results.Ok(response);
    }

    /// <summary>The shared settings with the stored fiskaltrust status (spec FR-048; the answer of the status itself is <c>GET /api/fiscal/connection</c>).</summary>
    private static async Task<(FiscalSettingsResponse Response, byte[] RowVersion)> LoadSettingsAsync(KilianDbContext db, FiscalCloudOptions cloud, CancellationToken cancellationToken)
    {
        var settings = await db.FiscalSettings.AsNoTracking().SingleAsync(s => s.Id == FiscalSettings.SingleId, cancellationToken);
        var serial = await db.RegisterFiscalStates.AsNoTracking().Where(s => s.CertificateSerial != null).OrderBy(s => s.RegisterId)
            .Select(s => s.CertificateSerial).FirstOrDefaultAsync(cancellationToken);
        var connection = FiscalConnectionView.Of(cloud, await FiscalConnectionView.ReadAsync(db, cancellationToken), refreshed: false);
        return (
            new FiscalSettingsResponse(
                settings.ScuRegisteredAt is { } at ? new FiscalStampResponse(at, settings.ScuRegisteredByName ?? string.Empty) : null,
                serial,
                connection),
            settings.RowVersion);
    }

    private static async Task<IResult> GetRegisterFiscal(Guid id, KilianDbContext db, ShopClock clock, TimeProvider time, CancellationToken cancellationToken) =>
        await db.Registers.AsNoTracking().AnyAsync(r => r.Id == id, cancellationToken)
            ? Results.Ok(await RegisterFiscalView.LoadAsync(db, clock, id, time.GetUtcNow(), cancellationToken))
            : Preconditions.NotFound();

    /// <summary>
    /// <c>fonRegistered</c>, <c>startReceiptChecked</c> and <c>fonDeregistered</c>: an idempotent stamp (the first one stays) with a history entry of the register when it was set.
    /// <c>startReceiptChecked</c> needs the start receipt (<c>startReceiptMissing</c>), <c>fonDeregistered</c> the stop receipt (<c>notStopped</c>). Lock order: the register row first.
    /// </summary>
    private static async Task<IResult> MarkStep(
        Guid id,
        string step,
        HttpContext context,
        KilianDbContext db,
        ShopClock clock,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        if (step is not ("fonRegistered" or "startReceiptChecked" or "fonDeregistered"))
        {
            return Preconditions.NotFound();
        }

        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var by = Guid.TryParse(actor.Id, out var actorId) ? actorId : Guid.Empty;
        var name = StampName(actor.DisplayName);
        var now = time.GetUtcNow();
        var stamped = false;
        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync<IResult?>(async () =>
        {
            db.ChangeTracker.Clear();
            stamped = false;
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            if (await db.LockRegisterAsync(id, cancellationToken) is not { } register)
            {
                return Preconditions.NotFound();
            }

            switch (step)
            {
                case "fonRegistered" when register.FonRegisteredAt is null:
                    (register.FonRegisteredAt, register.FonRegisteredById, register.FonRegisteredByName) = (now, by, name);
                    stamped = true;
                    break;
                case "fonDeregistered":
                    var status = await db.RegisterFiscalStates.AsNoTracking().Where(s => s.RegisterId == id).Select(s => (RegisterFiscalStatus?)s.Status).FirstOrDefaultAsync(cancellationToken);
                    if (status != RegisterFiscalStatus.Stopped)
                    {
                        return FiscalRefusal.Of("notStopped");
                    }

                    if (register.FonDeregisteredAt is null)
                    {
                        (register.FonDeregisteredAt, register.FonDeregisteredById, register.FonDeregisteredByName) = (now, by, name);
                        stamped = true;
                    }

                    break;
                case "startReceiptChecked":
                    var startId = await db.RegisterTransactions.AsNoTracking().Where(t => t.RegisterId == id && t.Kind == TransactionKind.Start)
                        .Select(t => (Guid?)t.Id).FirstOrDefaultAsync(cancellationToken);
                    if (startId is null)
                    {
                        return FiscalRefusal.Of(PosRefusal.StartReceiptMissing);
                    }

                    stamped = await db.FiscalReceipts.Where(f => f.TransactionId == startId && f.CheckedAt == null)
                        .ExecuteUpdateAsync(
                            f => f.SetProperty(x => x.CheckedAt, (DateTimeOffset?)now).SetProperty(x => x.CheckedById, (Guid?)by).SetProperty(x => x.CheckedByName, name),
                            cancellationToken) == 1;
                    break;
            }

            if (stamped)
            {
                var text = $"{clock.ToShopTime(now).ToString("dd.MM.yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture)} ({name})";
                db.HistoryEntries.Add(new HistoryEntry
                {
                    EntityType = HistoryEntityType.Register,
                    EntityId = id,
                    Event = HistoryEvent.Changed,
                    OccurredAt = now,
                    ActorId = actor.Id,
                    ActorName = actor.DisplayName,
                    Changes = JsonSerializer.Serialize(HistoryChange.Changed([(step, Value(null))], [(step, Value(text))]), HistoryEndpoints.Json),
                });
            }

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return null;
        });

        if (outcome is not null)
        {
            return outcome;
        }

        if (stamped)
        {
            loggers.CreateLogger(LoggerName).LogInformation("FiscalStep {RegisterId} {Step} stamped", id, step);
        }

        var rowVersion = await db.Registers.AsNoTracking().Where(r => r.Id == id).Select(r => r.RowVersion).SingleAsync(cancellationToken);
        context.Response.Headers.ETag = ETags.Format(rowVersion);
        return Results.Ok(await RegisterFiscalView.LoadAsync(db, clock, id, time.GetUtcNow(), cancellationToken));
    }

    private static string StampName(string displayName) => displayName.Length > 200 ? displayName[..200] : displayName;

    private static async Task<IResult> ConnectQueue(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        FiscalQueueProbe probes,
        ShopClock clock,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var logger = loggers.CreateLogger(LoggerName);
        var request = context.Request;

        // Order (research R4): existence, If-Match presence, If-Match value, then the body.
        var current = await db.Registers.AsNoTracking().Where(r => r.Id == id).Select(r => new { r.RowVersion }).SingleOrDefaultAsync(cancellationToken);
        if (Preconditions.Check(request, current?.RowVersion) is { } refusal)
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

        if (JsonBody.GetString(root, "queueId") is not { } text || !Guid.TryParse(text, out var queueId))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["queueId"] = ["required"] });
        }

        if (queueId == Guid.Empty)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["queueId"] = ["invalidValue"] });
        }

        if (await CheckAsync(db, id, queueId, cancellationToken) is { } refused)
        {
            logger.LogInformation("Register {RegisterId} fiscalQueue refused, {Code}", id, PosRefusal.CodeOf(refused) ?? FiscalRefusal.QueueInUse);
            return refused;
        }

        var verdict = await probes.RunAsync(queueId, cancellationToken);
        if (!verdict.Ok)
        {
            logger.LogInformation("Register {RegisterId} fiscalQueue refused, {Code}", id, verdict.Code);
            return FiscalRefusal.Of(verdict.Code!);
        }

        var cashBox = verdict.CashBoxIdentification!;
        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync<IResult?>(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            // Lock order: register, then register fiscal state. The state of the register is not touched.
            var register = await db.LockRegisterAsync(id, cancellationToken);
            if (Preconditions.Check(request, register?.RowVersion) is { } stale)
            {
                return stale;
            }

            // Re-check under the lock: things may have happened during the check (a card payment started, another register took the queue).
            if (await CheckAsync(db, id, queueId, cancellationToken) is { } late)
            {
                return late;
            }

            var fiscal = await db.LockAsync<RegisterFiscalState>(id, cancellationToken);
            if (fiscal is null)
            {
                db.RegisterFiscalStates.Add(new RegisterFiscalState { RegisterId = id, Status = RegisterFiscalStatus.Connected });
            }
            else if (fiscal.Status == RegisterFiscalStatus.NotFiscalized)
            {
                fiscal.Status = RegisterFiscalStatus.Connected;
            }

            var changes = HistoryChange.Changed(
                [("fiscalQueue", Value(register!.FiscalQueueId?.ToString("D"))), ("cashBoxIdentification", Value(register.CashBoxIdentification))],
                [("fiscalQueue", Value(queueId.ToString("D"))), ("cashBoxIdentification", Value(cashBox))]);
            if (changes.Count > 0)
            {
                register.FiscalQueueId = queueId;
                register.CashBoxIdentification = cashBox;
                var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
                db.HistoryEntries.Add(new HistoryEntry
                {
                    EntityType = HistoryEntityType.Register,
                    EntityId = id,
                    Event = HistoryEvent.Changed,
                    OccurredAt = time.GetUtcNow(),
                    ActorId = actor.Id,
                    ActorName = actor.DisplayName,
                    Changes = JsonSerializer.Serialize(changes, HistoryEndpoints.Json),
                });
            }

            try
            {
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                return Preconditions.PreconditionFailed();
            }
            catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
            {
                // Another register took the queue between the check and the commit (the filtered unique index decides).
                db.ChangeTracker.Clear();
                return await QueueInUseAsync(db, queueId, cancellationToken);
            }

            return null;
        });

        if (outcome is not null)
        {
            return outcome;
        }

        logger.LogInformation("Register {RegisterId} fiscalQueue connected", id);
        var rowVersion = await db.Registers.AsNoTracking().Where(r => r.Id == id).Select(r => r.RowVersion).SingleAsync(cancellationToken);
        context.Response.Headers.ETag = ETags.Format(rowVersion);
        return Results.Ok(await RegisterFiscalView.LoadAsync(db, clock, id, time.GetUtcNow(), cancellationToken));
    }

    /// <summary>The refusals that need no probe: a start receipt exists, a card payment runs, another register has the queue.</summary>
    private static async Task<IResult?> CheckAsync(KilianDbContext db, Guid registerId, Guid queueId, CancellationToken cancellationToken)
    {
        if (await db.RegisterTransactions.AsNoTracking().AnyAsync(t => t.RegisterId == registerId && t.Kind == TransactionKind.Start, cancellationToken))
        {
            return FiscalRefusal.Of(FiscalRefusal.StartReceiptExists);
        }

        if (await db.CardPayments.AsNoTracking().AnyAsync(p => p.RegisterId == registerId && CardPaymentStateMachine.ActiveStatuses.Contains(p.Status), cancellationToken))
        {
            return PosRefusal.Of(PosRefusal.CardPaymentRunning);
        }

        return await db.Registers.AsNoTracking().AnyAsync(r => r.Id != registerId && r.FiscalQueueId == queueId, cancellationToken)
            ? await QueueInUseAsync(db, queueId, cancellationToken)
            : null;
    }

    private static async Task<IResult> QueueInUseAsync(KilianDbContext db, Guid queueId, CancellationToken cancellationToken)
    {
        var name = await db.Registers.AsNoTracking().Where(r => r.FiscalQueueId == queueId).Select(r => r.Name).FirstOrDefaultAsync(cancellationToken);
        return FiscalRefusal.Of(FiscalRefusal.QueueInUse, new Dictionary<string, object?> { ["register"] = name });
    }

    private static JsonNode? Value(string? value) => value is null ? null : JsonValue.Create(value);
}
