using Kilian.Api.History;
using Kilian.Api.ProceedsAccounts;

namespace Kilian.Api.TaxRates;

/// <summary>The <c>TaxRate</c> schema of the API contract; <see cref="Etag"/> is what <c>If-Match</c> expects for actions from the list.</summary>
public sealed record TaxRateResponse(Guid Id, decimal Percentage, bool IsActive, int ProceedsAccountCount, string Etag, RksvCategory? RksvCategory)
{
    public static TaxRateResponse From(TaxRate rate, int proceedsAccountCount) =>
        new(rate.Id, rate.Percentage, rate.IsActive, proceedsAccountCount, Hosting.ETags.Format(rate.RowVersion), rate.RksvCategory);
}

/// <summary>The <c>TaxRateDetails</c> schema: a <see cref="TaxRateResponse"/> plus created and last-changed stamps and the accounts using the rate.</summary>
public sealed record TaxRateDetails(
    Guid Id,
    decimal Percentage,
    bool IsActive,
    int ProceedsAccountCount,
    string Etag,
    RksvCategory? RksvCategory,
    ChangeStamp Created,
    ChangeStamp LastChanged,
    IReadOnlyList<ProceedsAccountRef> ProceedsAccounts)
{
    public static TaxRateDetails From(TaxRateResponse rate, ChangeStamp created, ChangeStamp lastChanged, IReadOnlyList<ProceedsAccountRef> accounts) =>
        new(rate.Id, rate.Percentage, rate.IsActive, rate.ProceedsAccountCount, rate.Etag, rate.RksvCategory, created, lastChanged, accounts);
}
