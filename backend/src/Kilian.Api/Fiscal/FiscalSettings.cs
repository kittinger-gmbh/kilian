namespace Kilian.Api.Fiscal;

/// <summary>The single settings row (<c>Id = 1</c>, table <c>FiscalSettings</c>): the shared FinanzOnline step "Signaturerstellungseinheit registriert".</summary>
public sealed class FiscalSettings
{
    public const byte SingleId = 1;

    public byte Id { get; set; } = SingleId;

    public DateTimeOffset? ScuRegisteredAt { get; set; }

    public Guid? ScuRegisteredById { get; set; }

    public string? ScuRegisteredByName { get; set; }

    /// <summary>SQL Server <c>rowversion</c>; the ETag of the stamp action.</summary>
    public byte[] RowVersion { get; set; } = [];
}
