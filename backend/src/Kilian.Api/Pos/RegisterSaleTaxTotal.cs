namespace Kilian.Api.Pos;

/// <summary>
/// Gross, net and tax of one transaction per tax rate (FR-032). Table <c>RegisterSaleTaxTotals</c>; the sum of <see cref="Gross"/> over
/// all rates equals the transaction total.
/// </summary>
public sealed class RegisterSaleTaxTotal
{
    public Guid TransactionId { get; set; }

    public Guid TaxRateId { get; set; }

    public decimal TaxRate { get; set; }

    public decimal Gross { get; set; }

    public decimal Net { get; set; }

    public decimal Tax { get; set; }
}
