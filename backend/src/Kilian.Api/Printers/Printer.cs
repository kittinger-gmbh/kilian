namespace Kilian.Api.Printers;

/// <summary>
/// A printer (Drucker): master data of one connected label printer. Table <c>Printers</c> (data-model.md). Reports (status, queue) live in
/// <see cref="PrinterState"/> so they never change the row the Admin's ETag is taken from.
/// </summary>
public sealed class Printer
{
    public const int NameMaxLength = 60;

    /// <summary>The printer id; also the id in the certificate subject, the Web PubSub user and the assertion <c>sub</c>.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>Trimmed, 1 to 60 characters; unique ignoring case (computed <c>NameKey</c> in the database).</summary>
    public string Name { get; set; } = "";

    /// <summary>The model; fixed after creation.</summary>
    public PrinterModel Model { get; set; } = PrinterModel.LW450;

    /// <summary>The default printer of its type; at most one (filtered unique index).</summary>
    public bool IsDefault { get; set; }

    /// <summary>The public certificate (DER); <c>null</c> means "Noch nicht eingerichtet".</summary>
    public byte[]? CertificateDer { get; set; }

    /// <summary>SHA-1 thumbprint, 40 upper-case hex characters; the <c>x5t</c> of the assertion and the Entra <c>customKeyIdentifier</c>.</summary>
    public string? CertificateThumbprint { get; set; }

    /// <summary>End of the certificate's validity, for the expiry warning.</summary>
    public DateTimeOffset? CertificateNotAfter { get; set; }

    /// <summary>When the certificate was uploaded.</summary>
    public DateTimeOffset? CertificateUploadedAt { get; set; }

    /// <summary>SQL Server <c>rowversion</c>; concurrency token and source of the ETag.</summary>
    public byte[] RowVersion { get; set; } = [];
}
