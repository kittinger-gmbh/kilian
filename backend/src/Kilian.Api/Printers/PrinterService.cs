using System.Security.Claims;
using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.Labels;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Printers;

/// <summary>
/// The rules and transactions of printer master data (feature 011, US1; research R3, R5, R8). Every write runs in
/// <see cref="TransactionExtensions.InTransactionAsync{T}"/> with one transaction that first takes the <c>printers</c>
/// application lock (<see cref="RowLocks.LockPrintersAsync"/>). A status report never changes the printer row, so it never changes the ETag
/// (<see cref="PrinterState"/>). Returns data and refusals; <see cref="PrinterEndpoints"/> builds the HTTP answers.
/// </summary>
internal static partial class PrinterService
{
    private const string LoggerName = "Kilian.Api.Printers";

    public static async Task<PrinterOutcome> CreateAsync(
        PrinterRequest request,
        ClaimsPrincipal user,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        if (!request.JsonContentType)
        {
            return new PrinterOutcome(null, null, DomainRefusal.UnsupportedMediaType());
        }

        if (await request.ReadObject(cancellationToken) is not { } root)
        {
            return new PrinterOutcome(null, null, DomainRefusal.InvalidBody());
        }

        var input = PrinterInput.From(root);
        var errors = input.Validate();
        if (errors.Count > 0)
        {
            return new PrinterOutcome(null, errors.ToDictionary(e => e.Key, e => e.Value), null);
        }

        var name = input.TrimmedName!;
        var model = input.ParsedModel!.Value;
        var logger = loggers.CreateLogger(LoggerName);
        var labelModels = Enum.GetValues<PrinterModel>().Where(m => PrinterModels.TypeOf(m) == PrinterType.Label).ToArray();

        var outcome = await db.InTransactionAsync(async transaction =>
        {
            await db.LockPrintersAsync(cancellationToken);

            if (await db.Printers.AnyAsync(p => p.Name == name, cancellationToken))
            {
                return new PrinterOutcome(null, Duplicate(), null);
            }

            var printer = new Printer
            {
                Name = name,
                Model = model,

                // The first label printer becomes the default (FR-013); a new printer never has a certificate yet.
                IsDefault = PrinterModels.TypeOf(model) == PrinterType.Label
                    && !await db.Printers.AnyAsync(p => labelModels.Contains(p.Model), cancellationToken),
            };
            db.Printers.Add(printer);
            db.PrinterStates.Add(new PrinterState { PrinterId = printer.Id });
            var snapshot = new PrinterSnapshot(name, model.ToString(), printer.IsDefault);
            HistoryWriter.Add(db, HistoryEntityType.Printer, printer.Id, HistoryEvent.Created, CurrentUser.From(user, loggers.CreateLogger<CurrentUser>()), time.GetUtcNow(), PrinterHistory.Created(snapshot));
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
            {
                await transaction.RollbackAsync(cancellationToken);
                return new PrinterOutcome(null, Duplicate(), null);
            }

            return new PrinterOutcome(printer.Id, null, null);
        }, cancellationToken);

        if (outcome.Id is not { } id)
        {
            logger.LogInformation("Printer {Event} refused, {Code}", HistoryEvent.Created, "duplicate");
            return outcome;
        }

        logger.LogInformation("Printer {PrinterId} {Event}", id, HistoryEvent.Created);
        return outcome;
    }

    public static async Task<PrinterOutcome> UpdateAsync(
        Guid id,
        PrinterRequest request,
        ClaimsPrincipal user,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var logger = loggers.CreateLogger(LoggerName);
        var outcome = await db.InTransactionAsync(async transaction =>
        {
            await db.LockPrintersAsync(cancellationToken);

            var printer = await db.Printers.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

            // Order (research R4): existence, If-Match presence, If-Match value, then the body.
            if (CheckPreconditions(request, printer?.RowVersion) is { } refusal)
            {
                return new PrinterOutcome(null, null, refusal);
            }

            if (!request.JsonContentType)
            {
                return new PrinterOutcome(null, null, DomainRefusal.UnsupportedMediaType());
            }

            if (await request.ReadObject(cancellationToken) is not { } root)
            {
                return new PrinterOutcome(null, null, DomainRefusal.InvalidBody());
            }

            var input = PrinterInput.From(root);
            var errors = input.Validate().ToDictionary(e => e.Key, e => e.Value);

            // The model is fixed: a missing (already reported by Validate) or different value is refused before the rename is considered.
            if (JsonBody.GetString(root, "model") is { } sentModel && sentModel != printer!.Model.ToString())
            {
                errors["model"] = ["notChangeable"];
            }

            var name = input.TrimmedName;
            if (errors.Count == 0 && name != printer!.Name && await db.Printers.AnyAsync(p => p.Id != id && p.Name == name, cancellationToken))
            {
                return new PrinterOutcome(null, Duplicate(), null);
            }

            if (errors.Count > 0)
            {
                return new PrinterOutcome(null, errors, null);
            }

            var before = new PrinterSnapshot(printer!.Name, printer.Model.ToString(), printer.IsDefault);
            var changes = PrinterHistory.Changed(before, before with { Name = name! });
            if (changes.Count == 0)
            {
                // Nothing happened: no write, no history entry, same ETag.
                return new PrinterOutcome(id, null, null);
            }

            printer.Name = name!;
            HistoryWriter.Add(db, HistoryEntityType.Printer, id, HistoryEvent.Changed, CurrentUser.From(user, loggers.CreateLogger<CurrentUser>()), time.GetUtcNow(), changes);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                var gone = await Gone(db, id, cancellationToken);
                await transaction.RollbackAsync(cancellationToken);
                return new PrinterOutcome(null, null, gone);
            }
            catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
            {
                await transaction.RollbackAsync(cancellationToken);
                return new PrinterOutcome(null, Duplicate(), null);
            }

            logger.LogInformation("Printer {PrinterId} {Event}", id, HistoryEvent.Changed);
            return new PrinterOutcome(id, null, null);
        }, cancellationToken);

        if (outcome.Refusal is null && outcome.Errors is { } conflicts)
        {
            logger.LogInformation("Printer {PrinterId} {Event} refused, {Code}", id, HistoryEvent.Changed, string.Join(",", conflicts.Select(e => $"{e.Key}:{e.Value[0]}")));
        }

        return outcome;
    }

    public static async Task<PrinterOutcome> UploadCertificateAsync(
        Guid id,
        PrinterRequest request,
        ClaimsPrincipal user,
        KilianDbContext db,
        PrinterPresence presence,
        ILabelRelay relay,
        IPrinterCredentialStore credentials,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var logger = loggers.CreateLogger(LoggerName);
        var outcome = await db.InTransactionAsync(async transaction =>
        {
            await db.LockPrintersAsync(cancellationToken);

            var printer = await db.Printers.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

            // Order (research R4): existence, If-Match presence, If-Match value, then the body.
            if (CheckPreconditions(request, printer?.RowVersion) is { } refusal)
            {
                return new PrinterOutcome(null, null, refusal);
            }

            if (!request.JsonContentType)
            {
                return new PrinterOutcome(null, null, DomainRefusal.UnsupportedMediaType());
            }

            if (await request.ReadObject(cancellationToken) is not { } root)
            {
                return new PrinterOutcome(null, null, DomainRefusal.InvalidBody());
            }

            if (JsonBody.GetString(root, "certificate") is not { Length: > 0 } encoded)
            {
                return new PrinterOutcome(null, CertificateError("required"), null);
            }

            var file = new byte[encoded.Length];
            if (!Convert.TryFromBase64String(encoded, file, out var length))
            {
                return new PrinterOutcome(null, CertificateError(PrinterCertificateErrors.Invalid), null);
            }

            var now = time.GetUtcNow();
            var parsed = PrinterCertificate.Parse(file.AsSpan(0, length).ToArray(), id, now);
            if (!parsed.Ok)
            {
                return new PrinterOutcome(null, CertificateError(parsed.Error!), null);
            }

            if (await db.Printers.AnyAsync(p => p.Id != id && p.CertificateThumbprint == parsed.Thumbprint, cancellationToken))
            {
                return new PrinterOutcome(null, CertificateError(PrinterCertificateErrors.InUse), null);
            }

            var changes = PrinterHistory.CertificateChanged(printer!.CertificateNotAfter, parsed.NotAfter);
            printer.CertificateDer = parsed.Der;
            printer.CertificateThumbprint = parsed.Thumbprint;
            printer.CertificateNotAfter = parsed.NotAfter;
            printer.CertificateUploadedAt = now;

            // The old installation's report no longer counts (data-model.md): reset the state with the certificate.
            await ResetStateAsync(db, id, cancellationToken);

            HistoryWriter.Add(db, HistoryEntityType.Printer, id, HistoryEvent.Changed, CurrentUser.From(user, loggers.CreateLogger<CurrentUser>()), time.GetUtcNow(), changes);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                var gone = await Gone(db, id, cancellationToken);
                await transaction.RollbackAsync(cancellationToken);
                return new PrinterOutcome(null, null, gone);
            }
            catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
            {
                await transaction.RollbackAsync(cancellationToken);
                return new PrinterOutcome(null, CertificateError(PrinterCertificateErrors.InUse), null);
            }

            if (await SyncCredentialsAsync(db, credentials, logger, cancellationToken) is { } unavailable)
            {
                await transaction.RollbackAsync(cancellationToken);
                return new PrinterOutcome(null, null, unavailable);
            }

            await transaction.CommitAsync(cancellationToken);
            return new PrinterOutcome(id, null, null);
        }, cancellationToken);

        if (outcome.Refusal is not null)
        {
            return outcome;
        }

        if (outcome.Errors is { } errors)
        {
            logger.LogInformation("Printer {PrinterId} certificateUploaded refused, {Code}", id, errors["certificate"][0]);
            return outcome;
        }

        // After the commit: cut off the old installation at once (research R5). A failure here must not undo the stored certificate.
        await CutOffAsync(id, relay, presence, logger, cancellationToken);
        logger.LogInformation("PrinterChanged {PrinterId} certificateUploaded", id);
        return outcome;
    }

    public static async Task<PrinterOutcome> SetDefaultAsync(
        Guid id,
        PrinterRequest request,
        ClaimsPrincipal user,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var logger = loggers.CreateLogger(LoggerName);
        return await db.InTransactionAsync(async transaction =>
        {
            await db.LockPrintersAsync(cancellationToken);

            var printer = await db.Printers.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
            if (CheckPreconditions(request, printer?.RowVersion) is { } refusal)
            {
                return new PrinterOutcome(null, null, refusal);
            }

            if (PrinterModels.TypeOf(printer!.Model) != PrinterType.Label)
            {
                return new PrinterOutcome(null, null, DomainRefusal.Conflict("notLabelPrinter", detail: "Ein Bondrucker kann nicht der Standarddrucker sein."));
            }

            if (printer.IsDefault)
            {
                // Idempotent: nothing happens, no history entry, same ETag.
                return new PrinterOutcome(id, null, null);
            }

            var previous = await db.Printers.FirstOrDefaultAsync(p => p.IsDefault && p.Id != id, cancellationToken);
            try
            {
                if (previous is not null)
                {
                    // Cleared first and saved on its own: the filtered unique index allows only one default row at any statement.
                    var before = new PrinterSnapshot(previous.Name, previous.Model.ToString(), true);
                    previous.IsDefault = false;
                    HistoryWriter.Add(db, HistoryEntityType.Printer, previous.Id, HistoryEvent.Changed, CurrentUser.From(user, loggers.CreateLogger<CurrentUser>()), time.GetUtcNow(), PrinterHistory.Changed(before, before with { IsDefault = false }));
                    await db.SaveChangesAsync(cancellationToken);
                }

                var old = new PrinterSnapshot(printer.Name, printer.Model.ToString(), false);
                printer.IsDefault = true;
                HistoryWriter.Add(db, HistoryEntityType.Printer, id, HistoryEvent.Changed, CurrentUser.From(user, loggers.CreateLogger<CurrentUser>()), time.GetUtcNow(), PrinterHistory.Changed(old, old with { IsDefault = true }));
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                var gone = await Gone(db, id, cancellationToken);
                await transaction.RollbackAsync(cancellationToken);
                return new PrinterOutcome(null, null, gone);
            }

            logger.LogInformation("Printer {PrinterId} {Event} isDefault", id, HistoryEvent.Changed);
            return new PrinterOutcome(id, null, null);
        }, cancellationToken);
    }

    public static async Task<PrinterOutcome> RemoveCertificateAsync(
        Guid id,
        PrinterRequest request,
        ClaimsPrincipal user,
        KilianDbContext db,
        PrinterPresence presence,
        ILabelRelay relay,
        IPrinterCredentialStore credentials,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var logger = loggers.CreateLogger(LoggerName);
        var outcome = await db.InTransactionAsync(async transaction =>
        {
            await db.LockPrintersAsync(cancellationToken);

            var printer = await db.Printers.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
            if (CheckPreconditions(request, printer?.RowVersion) is { } refusal)
            {
                return new PrinterOutcome(null, null, refusal);
            }

            if (printer!.CertificateDer is null)
            {
                // Idempotent: already withdrawn, nothing is written.
                return new PrinterOutcome(id, null, null);
            }

            var changes = PrinterHistory.CertificateChanged(printer.CertificateNotAfter, null);
            printer.CertificateDer = null;
            printer.CertificateThumbprint = null;
            printer.CertificateNotAfter = null;
            printer.CertificateUploadedAt = null;

            await ResetStateAsync(db, id, cancellationToken);

            HistoryWriter.Add(db, HistoryEntityType.Printer, id, HistoryEvent.Changed, CurrentUser.From(user, loggers.CreateLogger<CurrentUser>()), time.GetUtcNow(), changes);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                var gone = await Gone(db, id, cancellationToken);
                await transaction.RollbackAsync(cancellationToken);
                return new PrinterOutcome(null, null, gone);
            }

            if (await SyncCredentialsAsync(db, credentials, logger, cancellationToken) is { } unavailable)
            {
                await transaction.RollbackAsync(cancellationToken);
                return new PrinterOutcome(null, null, unavailable);
            }

            await transaction.CommitAsync(cancellationToken);
            return new PrinterOutcome(id, null, null);
        }, cancellationToken);

        if (outcome.Refusal is not null)
        {
            return outcome;
        }

        await CutOffAsync(id, relay, presence, logger, cancellationToken);
        logger.LogInformation("PrinterChanged {PrinterId} certificateRemoved", id);
        return outcome;
    }

    public static async Task<PrinterOutcome> DeleteAsync(
        Guid id,
        PrinterRequest request,
        KilianDbContext db,
        PrinterPresence presence,
        ILabelRelay relay,
        IPrinterCredentialStore credentials,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var logger = loggers.CreateLogger(LoggerName);
        var labelModels = Enum.GetValues<PrinterModel>().Where(m => PrinterModels.TypeOf(m) == PrinterType.Label).ToArray();
        var outcome = await db.InTransactionAsync(async transaction =>
        {
            await db.LockPrintersAsync(cancellationToken);

            var printer = await db.Printers.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
            if (CheckPreconditions(request, printer?.RowVersion) is { } refusal)
            {
                return new PrinterOutcome(null, null, refusal);
            }

            // A printer a register chose stays (feature 012, FR-045); checked under the printers lock, which the register update holds shared.
            var registerNames = await db.Registers.AsNoTracking()
                .Where(r => r.ReceiptPrinterId == id)
                .OrderBy(r => r.Name)
                .Select(r => r.Name)
                .ToListAsync(cancellationToken);
            if (registerNames.Count > 0)
            {
                return new PrinterOutcome(null, null, DomainRefusal.Conflict(
                    "usedByRegisters",
                    new Dictionary<string, object?> { ["names"] = registerNames },
                    "Der Drucker wird von Kassen verwendet."));
            }

            // The default is deleted only when it is the last label printer (FR-014, data-model.md).
            if (printer!.IsDefault && await db.Printers.AnyAsync(p => p.Id != id && labelModels.Contains(p.Model), cancellationToken))
            {
                return new PrinterOutcome(null, null, DomainRefusal.Conflict("defaultPrinter", detail: "Der Standarddrucker kann nicht gelöscht werden, solange es andere Etikettendrucker gibt."));
            }

            var hadCertificate = printer.CertificateDer is not null;
            db.Printers.Remove(printer);

            // The state row goes with the printer (cascade); the history entries are deleted with it (FR-005a).
            await db.HistoryEntries
                .Where(e => e.EntityType == HistoryEntityType.Printer && e.EntityId == id)
                .ExecuteDeleteAsync(cancellationToken);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                var gone = await Gone(db, id, cancellationToken);
                await transaction.RollbackAsync(cancellationToken);
                return new PrinterOutcome(null, null, gone);
            }

            if (hadCertificate && await SyncCredentialsAsync(db, credentials, logger, cancellationToken) is { } unavailable)
            {
                await transaction.RollbackAsync(cancellationToken);
                return new PrinterOutcome(null, null, unavailable);
            }

            await transaction.CommitAsync(cancellationToken);
            return new PrinterOutcome(id, null, null);
        }, cancellationToken);

        if (outcome.Refusal is { } failure)
        {
            if (failure.Kind == RefusalKind.Conflict)
            {
                logger.LogInformation("Printer {PrinterId} deleted refused", id);
            }

            return outcome;
        }

        // A pending job of this printer is not moved: it expires as notReached (research R7).
        await CutOffAsync(id, relay, presence, logger, cancellationToken);
        logger.LogInformation("PrinterChanged {PrinterId} deleted", id);
        return outcome;
    }

    private static Dictionary<string, string[]> CertificateError(string code) => new() { ["certificate"] = [code] };

    /// <summary>The 409 field error of a duplicate name (ignoring case, the collation of the column).</summary>
    private static Dictionary<string, string[]> Duplicate() => new() { ["name"] = ["duplicate"] };

    private static async Task<DomainRefusal> Gone(KilianDbContext db, Guid id, CancellationToken cancellationToken) =>
        await db.Printers.AsNoTracking().AnyAsync(p => p.Id == id, cancellationToken) ? DomainRefusal.PreconditionFailed() : DomainRefusal.NotFound();
}
