using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Kilian.Api.Labels;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Printers;

/// <summary>The helpers of <see cref="PrinterService"/>: preconditions, the credential sync with Entra and the cut-off after a commit.</summary>
internal static partial class PrinterService
{
    /// <summary>
    /// The checks of <see cref="Preconditions.Check"/> on the values of the request: the printer exists (404), <c>If-Match</c> is present
    /// and not <c>*</c> (428), it is one well-formed ETag that matches the current <c>rowversion</c> (412).
    /// </summary>
    private static DomainRefusal? CheckPreconditions(PrinterRequest request, byte[]? currentRowVersion)
    {
        if (currentRowVersion is null)
        {
            return DomainRefusal.NotFound();
        }

        switch (ETags.ParseIfMatch(request.IfMatch, out var expected))
        {
            case IfMatchResult.Missing:
                return DomainRefusal.PreconditionRequired();
            case IfMatchResult.Malformed:
                return DomainRefusal.PreconditionFailed();
        }

        if (currentRowVersion.AsSpan().SequenceEqual(expected))
        {
            return null;
        }

        return DomainRefusal.PreconditionFailed();
    }

    /// <summary>The old installation's report no longer counts: resets the state row with the certificate (adds it when missing).</summary>
    private static async Task ResetStateAsync(KilianDbContext db, Guid id, CancellationToken cancellationToken)
    {
        var state = await db.PrinterStates.FirstOrDefaultAsync(s => s.PrinterId == id, cancellationToken);
        if (state is null)
        {
            db.PrinterStates.Add(new PrinterState { PrinterId = id });
        }
        else
        {
            state.Status = null;
            state.Message = null;
            state.ReportedAt = null;
            state.Queue = "[]";
            state.QueueMore = 0;
        }
    }

    /// <summary>
    /// Desired state (research R3): the complete <c>keyCredentials</c> list from ALL printers, written inside the transaction before the commit.
    /// Returns the 503 refusal when the identity provider refuses, so the caller rolls back.
    /// </summary>
    private static async Task<DomainRefusal?> SyncCredentialsAsync(KilianDbContext db, IPrinterCredentialStore credentials, ILogger logger, CancellationToken cancellationToken)
    {
        var desired = PrinterKeyCredentials.Build(
            (await db.Printers.AsNoTracking().Where(p => p.CertificateDer != null).ToListAsync(cancellationToken))
            .Select(p => (p.Id, p.CertificateDer!, NotBeforeOf(p.CertificateDer!), p.CertificateNotAfter!.Value, p.CertificateThumbprint!)));
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            await credentials.ReplaceAllAsync(desired, cancellationToken);
        }
        catch (PrinterCredentialStoreException exception)
        {
            logger.LogWarning(exception, "PrinterCertificateSync {Count} {DurationMs} {Outcome}", desired.Count, stopwatch.ElapsedMilliseconds, "failed");
            return DomainRefusal.Problem(StatusCodes.Status503ServiceUnavailable, "Microsoft Entra ist derzeit nicht erreichbar. Es wurde nichts geändert.", "identityProviderUnavailable");
        }

        logger.LogInformation("PrinterCertificateSync {Count} {DurationMs} {Outcome}", desired.Count, stopwatch.ElapsedMilliseconds, "ok");
        return null;
    }

    /// <summary>After a commit: closes the printer's Web PubSub connections and drops its cached presence. A failure must not undo the commit.</summary>
    private static async Task CutOffAsync(Guid id, ILabelRelay relay, PrinterPresence presence, ILogger logger, CancellationToken cancellationToken)
    {
        try
        {
            await relay.CloseConnectionsAsync(id, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Printer {PrinterId} connections could not be closed", id);
        }

        presence.Invalidate(id);
    }

    /// <summary>The start of validity of a stored certificate (Graph's <c>startDateTime</c>); only the public DER is read.</summary>
    private static DateTimeOffset NotBeforeOf(byte[] der)
    {
        using var certificate = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadCertificate(der);
        return new DateTimeOffset(certificate.NotBefore.ToUniversalTime(), TimeSpan.Zero);
    }
}
