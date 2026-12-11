using Kilian.Api.DiscountLevels;
using Kilian.Api.History;

namespace Kilian.Api.Customers;

/// <summary>The <c>DiscountLevelRef</c> schema: the level a customer has.</summary>
public sealed record DiscountLevelRef(Guid Id, string Name, decimal Percent)
{
    public static DiscountLevelRef? From(DiscountLevel? level) => level is null ? null : new DiscountLevelRef(level.Id, level.Name, level.Percent);
}

/// <summary>
/// The <c>CustomerSummary</c> schema (list rows). Personal fields are <c>null</c> once the customer is anonymised. The ETag is the
/// <c>ETag</c> header, not a body property.
/// </summary>
public sealed record CustomerSummary(
    Guid Id,
    int Number,
    string Status,
    string DisplayName,
    string? FirstName,
    string? LastName,
    string? Street,
    string? HouseNumber,
    string? Plz,
    string? Place,
    string? Email,
    string? Phone,
    string? CardNumber,
    DiscountLevelRef? DiscountLevel)
{
    public static CustomerSummary From(Customer customer, DiscountLevel? level) =>
        new(
            customer.Id,
            customer.Number,
            CustomerHistory.StatusName(customer.Status),
            DisplayNameOf(customer),
            customer.FirstName,
            customer.LastName,
            customer.Street,
            customer.HouseNumber,
            customer.Plz,
            customer.Place,
            customer.Email,
            customer.Phone,
            customer.CardEan,
            DiscountLevelRef.From(level));

    /// <summary>"{lastName} {firstName}", or "Anonymisierter Kunde Nr. {number}" once anonymised.</summary>
    public static string DisplayNameOf(Customer customer) =>
        customer.Status == CustomerStatus.Anonymised
            ? $"Anonymisierter Kunde Nr. {customer.Number}"
            : $"{customer.LastName} {customer.FirstName}";
}

/// <summary>
/// The <c>TillCustomer</c> schema: what the till receives and shows of a customer (FR-022, FR-024). No email, phone or street; the card
/// number is the one the customer holds now.
/// </summary>
public sealed record TillCustomer(
    Guid Id,
    string DisplayName,
    string? Plz,
    string? Place,
    string CardNumber,
    DiscountLevelRef? DiscountLevel)
{
    public static TillCustomer From(Customer customer, DiscountLevel? level) =>
        new(
            customer.Id,
            CustomerSummary.DisplayNameOf(customer),
            customer.Plz,
            customer.Place,
            customer.CardEan ?? string.Empty,
            DiscountLevelRef.From(level));
}

/// <summary>The <c>CustomerDetails</c> schema: the summary plus revenue, sale counts and the created and last-changed stamps.</summary>
public sealed record CustomerDetails(
    Guid Id,
    int Number,
    string Status,
    string DisplayName,
    string? FirstName,
    string? LastName,
    string? Street,
    string? HouseNumber,
    string? Plz,
    string? Place,
    string? Email,
    string? Phone,
    string? CardNumber,
    DiscountLevelRef? DiscountLevel,
    decimal Revenue,
    int SalesCount,
    bool HasSales,
    DateTimeOffset? LastSaleAt,
    DateOnly? RetentionDueOn,
    ChangeStamp Created,
    ChangeStamp Changed)
{
    /// <summary>The details; <paramref name="retentionDueOn"/> is set only for the holders of <c>customers.manage</c> (null otherwise).</summary>
    public static CustomerDetails From(
        Customer customer,
        DiscountLevel? level,
        decimal revenue,
        int salesCount,
        bool hasSales,
        DateOnly? retentionDueOn,
        ChangeStamp created,
        ChangeStamp changed) =>
        new(
            customer.Id,
            customer.Number,
            CustomerHistory.StatusName(customer.Status),
            CustomerSummary.DisplayNameOf(customer),
            customer.FirstName,
            customer.LastName,
            customer.Street,
            customer.HouseNumber,
            customer.Plz,
            customer.Place,
            customer.Email,
            customer.Phone,
            customer.CardEan,
            DiscountLevelRef.From(level),
            revenue,
            salesCount,
            hasSales,
            customer.LastSaleAt,
            retentionDueOn,
            created,
            changed);
}
