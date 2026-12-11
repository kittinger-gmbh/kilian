namespace Kilian.Api.Customers;

/// <summary>Lifecycle of a customer. Stored as <c>tinyint</c>; append only, never renumber.</summary>
public enum CustomerStatus : byte
{
    Active = 1,
    Deactivated = 2,
    Anonymised = 3,
}

/// <summary>
/// A customer (Kunde) of the shop (feature 015). Table <c>Customers</c>. Personal data: never in URLs, logs or telemetry (FR-046). Once
/// anonymised, the personal columns and <see cref="CardEan"/> are <c>null</c> (database <c>CHECK</c>).
/// </summary>
public sealed class Customer
{
    public const int NameMaxLength = 100;
    public const int StreetMaxLength = 150;
    public const int HouseNumberMaxLength = 30;
    public const int PlaceMaxLength = 100;
    public const int EmailMaxLength = 254;
    public const int PhoneMaxLength = 40;

    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>From sequence <c>CustomerNumbers</c>; internal, shown only for anonymised records.</summary>
    public int Number { get; set; }

    public CustomerStatus Status { get; set; } = CustomerStatus.Active;

    /// <summary>Required while not anonymised; <c>null</c> once anonymised.</summary>
    public string? FirstName { get; set; }

    /// <summary>Required while not anonymised; <c>null</c> once anonymised.</summary>
    public string? LastName { get; set; }

    public string? Street { get; set; }

    /// <summary>Free text, for example "12/3/5".</summary>
    public string? HouseNumber { get; set; }

    /// <summary>The Austrian or German postal code (PLZ), four digits.</summary>
    public string? Plz { get; set; }

    /// <summary>The town (Ort).</summary>
    public string? Place { get; set; }

    public string? Email { get; set; }

    public string? Phone { get; set; }

    public Guid? DiscountLevelId { get; set; }

    /// <summary>The current card number; <c>null</c> once anonymised.</summary>
    public string? CardEan { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Set by the sale recording for every sale of the customer (research R6).</summary>
    public DateTimeOffset? LastSaleAt { get; set; }

    /// <summary>SQL Server <c>rowversion</c>; concurrency token and source of the ETag.</summary>
    public byte[] RowVersion { get; set; } = [];
}
