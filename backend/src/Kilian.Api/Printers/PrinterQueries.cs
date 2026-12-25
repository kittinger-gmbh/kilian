using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Printers;

/// <summary>The read models of printer master data: the list, the details with their ETag, and the status shown for a printer (feature 011, US1).</summary>
internal static class PrinterQueries
{
    public static Task<bool> ExistsAsync(KilianDbContext db, Guid id, CancellationToken cancellationToken) =>
        db.Printers.AsNoTracking().AnyAsync(p => p.Id == id, cancellationToken);

    /// <summary>The effective status (feature 011) of a printer as its contract string, or <c>null</c> when the printer does not exist.</summary>
    public static async Task<string?> EffectiveStatusNameAsync(KilianDbContext db, PrinterPresence presence, Guid printerId, CancellationToken cancellationToken)
    {
        var printer = await db.Printers.AsNoTracking().FirstOrDefaultAsync(p => p.Id == printerId, cancellationToken);
        if (printer is null)
        {
            return null;
        }

        var state = await db.PrinterStates.AsNoTracking().FirstOrDefaultAsync(s => s.PrinterId == printerId, cancellationToken);
        var connected = await presence.IsConnectedAsync(printerId, cancellationToken);
        return PrinterView.Of(printer, state, connected).Status;
    }

    public static async Task<List<PrinterResponse>> ListAsync(KilianDbContext db, PrinterPresence presence, bool admin, CancellationToken cancellationToken)
    {
        var printers = await db.Printers.AsNoTracking().OrderBy(p => p.Name).ToListAsync(cancellationToken);
        var states = await db.PrinterStates.AsNoTracking().ToDictionaryAsync(s => s.PrinterId, cancellationToken);
        var items = new List<PrinterResponse>(printers.Count);
        foreach (var printer in printers)
        {
            var connected = await presence.IsConnectedAsync(printer.Id, cancellationToken);
            items.Add(ToListItem(printer, states.GetValueOrDefault(printer.Id), connected, admin));
        }

        return items;
    }

    /// <summary>
    /// The details with their ETag; reads after the transaction, so the rowversion is the committed one. <paramref name="requestBaseUrl"/> is
    /// the scheme and host of the request, used for the install command when no public base URL is configured.
    /// </summary>
    public static async Task<(PrinterDetailsResponse Body, string ETag)> DetailsAsync(
        Guid id,
        KilianDbContext db,
        PrinterPresence presence,
        PrintersOptions options,
        string requestBaseUrl,
        bool admin,
        CancellationToken cancellationToken)
    {
        var printer = await db.Printers.AsNoTracking().SingleAsync(p => p.Id == id, cancellationToken);
        var state = await db.PrinterStates.AsNoTracking().SingleOrDefaultAsync(s => s.PrinterId == id, cancellationToken);
        var connected = await presence.IsConnectedAsync(id, cancellationToken);
        var view = PrinterView.Of(printer, state, connected);
        var usedBy = await db.Registers.AsNoTracking()
            .Where(r => r.ReceiptPrinterId == id)
            .OrderBy(r => r.Name)
            .Select(r => new PrinterUsage(r.Id, r.Name))
            .ToListAsync(cancellationToken);

        var body = new PrinterDetailsResponse(
            printer.Id,
            printer.Name,
            printer.Model.ToString(),
            PrinterResponseValues.TypeName(PrinterModels.TypeOf(printer.Model)),
            printer.IsDefault,
            view.Status,
            view.Message,
            view.ReportedAt,
            view.Available,
            admin ? printer.CertificateNotAfter : null,
            connected && state is not null ? PrinterQueueJson.Read(state.Queue) : Array.Empty<PrinterQueueEntry>(),
            connected && state is not null ? state.QueueMore : 0,
            admin ? PrinterSetupOf(printer, options, requestBaseUrl) : null,
            admin ? CertificateOf(printer) : null,
            admin ? state?.RefusedAttemptAt : null,
            usedBy);
        return (body, ETags.Format(printer.RowVersion));
    }

    private static PrinterResponse ToListItem(Printer printer, PrinterState? state, bool connected, bool admin)
    {
        var view = PrinterView.Of(printer, state, connected);
        return new PrinterResponse(
            printer.Id,
            printer.Name,
            printer.Model.ToString(),
            PrinterResponseValues.TypeName(PrinterModels.TypeOf(printer.Model)),
            printer.IsDefault,
            view.Status,
            view.Message,
            view.ReportedAt,
            view.Available,
            admin ? printer.CertificateNotAfter : null);
    }

    /// <summary>The install command of a printer (contracts/openapi.yaml, <c>PrinterSetup</c>); the queue name stays a placeholder.</summary>
    private static PrinterSetup PrinterSetupOf(Printer printer, PrintersOptions options, string requestBaseUrl)
    {
        var baseUrl = string.IsNullOrWhiteSpace(options.PublicBaseUrl)
            ? requestBaseUrl
            : options.PublicBaseUrl.Trim().TrimEnd('/');
        var tenant = options.TenantId ?? string.Empty;
        var kilianClient = options.KilianClientId ?? string.Empty;
        var connectorClient = options.ConnectorClientId ?? string.Empty;
        var command = ".\\install.ps1"
            + $" -PrinterId {printer.Id:D}"
            + $" -KilianBaseUrl {baseUrl}"
            + $" -TenantId {tenant}"
            + $" -KilianClientId {kilianClient}"
            + $" -ConnectorClientId {connectorClient}"
            + (printer.Model == PrinterModel.LW450 ? string.Empty : $" -Model {printer.Model}")
            + " -PrinterName \"<Druckerwarteschlange>\"";
        return new PrinterSetup(
            printer.Id,
            tenant,
            connectorClient,
            kilianClient.Length == 0 ? string.Empty : $"api://{kilianClient}/.default",
            baseUrl,
            command);
    }

    private static PrinterCertificateResponse? CertificateOf(Printer printer) =>
        printer.CertificateThumbprint is { } thumbprint && printer.CertificateNotAfter is { } notAfter && printer.CertificateUploadedAt is { } uploadedAt
            ? new PrinterCertificateResponse(thumbprint, notAfter, uploadedAt)
            : null;

    /// <summary>What the list and details show for a printer's status, computed on every read (data-model.md, effective status).</summary>
    private sealed record PrinterView(string Status, string? Message, DateTimeOffset? ReportedAt, bool Available)
    {
        public static PrinterView Of(Printer printer, PrinterState? state, bool connected)
        {
            // Without a first report the printer is connected but "not connected" for the status (data-model.md).
            var reported = state?.ReportedAt is null ? null : state.Status;
            var effective = PrinterStatus.Effective(printer.CertificateDer is not null, connected, reported);
            var shown = effective is not EffectivePrinterStatus.NotSetUp and not EffectivePrinterStatus.NotConnected;
            return new PrinterView(
                PrinterResponseValues.StatusName(effective),
                effective == EffectivePrinterStatus.Error ? state?.Message : null,
                shown ? state?.ReportedAt : null,
                PrinterStatus.IsAvailable(effective));
        }
    }
}
