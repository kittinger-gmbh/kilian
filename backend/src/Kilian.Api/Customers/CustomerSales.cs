namespace Kilian.Api.Customers;

/// <summary>The register a linked sale was rung up at (the <c>register</c> of a <c>CustomerSale</c>).</summary>
public sealed record CustomerSaleRegister(Guid Id, string Name);

/// <summary>
/// One sale or cancellation linked to a customer (the items of <c>CustomerSalesPage</c>). <c>Kind</c> is <c>sale</c> or
/// <c>cancellation</c>; <c>Total</c> is negative for a cancellation; <c>Cancelled</c> is set on a sale that a cancellation reverses.
/// </summary>
public sealed record CustomerSale(
    Guid Id,
    string Kind,
    DateTimeOffset RecordedAt,
    CustomerSaleRegister Register,
    int Number,
    decimal Total,
    decimal CustomerDiscount,
    bool Cancelled);

/// <summary>The <c>CustomerSalesPage</c> schema: one page of the customer's sales, newest first, 50 per page.</summary>
public sealed record CustomerSalesPage(IReadOnlyList<CustomerSale> Items, int Page, int PageSize, int Total);
