using Kilian.Api.TaxRates;

namespace Kilian.Api.ProceedsAccounts;

/// <summary>A proceeds account (Erlöskonto). Table <c>ProceedsAccounts</c>. Number and tax rate never change.</summary>
public sealed class ProceedsAccount
{
    public const int NameMaxLength = 100;

    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>4000 to 4999; unique among all accounts.</summary>
    public short AccountNumber { get; set; }

    public string Name { get; set; } = "";

    public Guid TaxRateId { get; set; }

    public TaxRate? TaxRate { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>SQL Server <c>rowversion</c>; concurrency token and source of the ETag.</summary>
    public byte[] RowVersion { get; set; } = [];
}
