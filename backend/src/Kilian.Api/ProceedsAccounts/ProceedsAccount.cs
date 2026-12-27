using Kilian.Api.TaxRates;

namespace Kilian.Api.ProceedsAccounts;

/// <summary>The kind of an account, derived from its number (research R2 of 010): never stored.</summary>
public enum AccountKind
{
    /// <summary>Asset account (2000 to 2999), for example a cash register; has no tax rate.</summary>
    Asset,

    /// <summary>Proceeds account (4000 to 4999); has a tax rate.</summary>
    Proceeds,

    /// <summary>Verrechnungskonto (3000 to 3999, feature 017) for commission goods; has no tax rate.</summary>
    Clearing,
}

/// <summary>
/// An account of the chart of accounts. Table <c>ProceedsAccounts</c>; the name is historic: since feature 010 it holds proceeds accounts
/// (4000 to 4999, with tax rate), asset accounts (2000 to 2999, without) and, since feature 017, clearing accounts (3000 to 3999,
/// without). Number and tax rate never change.
/// </summary>
public sealed class ProceedsAccount
{
    public const int NameMaxLength = 100;

    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>2000 to 2999 (asset), 3000 to 3999 (clearing) or 4000 to 4999 (proceeds); unique among all accounts.</summary>
    public short AccountNumber { get; set; }

    public string Name { get; set; } = "";

    /// <summary>Required for proceeds accounts, <c>null</c> for asset and clearing accounts (database <c>CHECK</c>).</summary>
    public Guid? TaxRateId { get; set; }

    public TaxRate? TaxRate { get; set; }

    /// <summary>Asset for 2000 to 2999, clearing for 3000 to 3999, proceeds otherwise; derived from <see cref="AccountNumber"/>.</summary>
    public AccountKind Kind => AccountNumber switch
    {
        >= 2000 and <= 2999 => AccountKind.Asset,
        >= 3000 and <= 3999 => AccountKind.Clearing,
        _ => AccountKind.Proceeds,
    };

    public bool IsActive { get; set; } = true;

    /// <summary>SQL Server <c>rowversion</c>; concurrency token and source of the ETag.</summary>
    public byte[] RowVersion { get; set; } = [];
}
