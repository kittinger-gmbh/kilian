using Kilian.Api.Categories;
using Kilian.Api.History;
using Kilian.Api.TaxRates;

namespace Kilian.Api.ProceedsAccounts;

/// <summary>The <c>TaxRateRef</c> schema: a tax rate as shown inside another item.</summary>
public sealed record TaxRateRef(Guid Id, decimal Percentage, bool IsActive)
{
    public static TaxRateRef From(TaxRate rate) => new(rate.Id, rate.Percentage, rate.IsActive);
}

/// <summary>The <c>ProceedsAccountRef</c> schema: a proceeds account as shown inside another item.</summary>
public sealed record ProceedsAccountRef(Guid Id, int AccountNumber, string Name, bool IsActive, string Kind)
{
    public static ProceedsAccountRef From(ProceedsAccount account) =>
        new(account.Id, account.AccountNumber, account.Name, account.IsActive, Wire(account.Kind));

    /// <summary>The <c>AccountKind</c> value of the contract: <c>asset</c>, <c>clearing</c> or <c>proceeds</c>.</summary>
    public static string Wire(AccountKind kind) => kind switch
    {
        AccountKind.Asset => "asset",
        AccountKind.Clearing => "clearing",
        AccountKind.Proceeds => "proceeds",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown account kind."),
    };
}

/// <summary>The <c>ProceedsAccount</c> schema of the API contract; <see cref="Etag"/> is what <c>If-Match</c> expects for actions from the list.</summary>
public sealed record ProceedsAccountResponse(
    Guid Id,
    int AccountNumber,
    string Name,
    string Kind,
    TaxRateRef? TaxRate,
    bool IsActive,
    int CategoryCount,
    string Etag)
{
    /// <summary><paramref name="account"/> must have its <see cref="ProceedsAccount.TaxRate"/> loaded when it has one.</summary>
    public static ProceedsAccountResponse From(ProceedsAccount account, int categoryCount) =>
        new(
            account.Id,
            account.AccountNumber,
            account.Name,
            ProceedsAccountRef.Wire(account.Kind),
            account.TaxRate is { } rate ? TaxRateRef.From(rate) : null,
            account.IsActive,
            categoryCount,
            Hosting.ETags.Format(account.RowVersion));
}

/// <summary>The <c>ProceedsAccountDetails</c> schema: a <see cref="ProceedsAccountResponse"/> plus created and last-changed stamps and the categories using the account.</summary>
public sealed record ProceedsAccountDetails(
    Guid Id,
    int AccountNumber,
    string Name,
    string Kind,
    TaxRateRef? TaxRate,
    bool IsActive,
    int CategoryCount,
    string Etag,
    ChangeStamp Created,
    ChangeStamp LastChanged,
    IReadOnlyList<CategoryRef> Categories)
{
    public static ProceedsAccountDetails From(ProceedsAccountResponse account, ChangeStamp created, ChangeStamp lastChanged, IReadOnlyList<CategoryRef> categories) =>
        new(account.Id, account.AccountNumber, account.Name, account.Kind, account.TaxRate, account.IsActive, account.CategoryCount, account.Etag, created, lastChanged, categories);
}
