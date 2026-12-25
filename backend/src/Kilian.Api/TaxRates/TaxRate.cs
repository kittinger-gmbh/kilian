using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kilian.Api.TaxRates;

/// <summary>A tax rate (Steuersatz). Table <c>TaxRates</c>. The percentage never changes.</summary>
public sealed class TaxRate
{
    /// <summary>Assigned by the server with <see cref="Guid.CreateVersion7()"/>; never changes, never reused.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>0 to 100 inclusive, at most two decimal places; unique among all tax rates.</summary>
    public decimal Percentage { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>The RKSV tax category (feature 012); <c>null</c> until assigned.</summary>
    public RksvCategory? RksvCategory { get; set; }

    /// <summary>SQL Server <c>rowversion</c>; concurrency token and source of the ETag.</summary>
    public byte[] RowVersion { get; set; } = [];
}

/// <summary>The RKSV tax category of a tax rate (API values <c>normal</c>, <c>reduced1</c>, <c>reduced2</c>, <c>zero</c>, <c>special</c>). Stored as <c>tinyint</c>.</summary>
[JsonConverter(typeof(RksvCategoryConverter))]
public enum RksvCategory : byte
{
    Normal = 1,
    Reduced1 = 2,
    Reduced2 = 3,
    Zero = 4,
    Special = 5,
}

/// <summary>Writes <see cref="RksvCategory"/> as <c>normal</c>, <c>reduced1</c>, <c>reduced2</c>, <c>zero</c>, <c>special</c>.</summary>
public sealed class RksvCategoryConverter() : JsonStringEnumConverter(JsonNamingPolicy.CamelCase);

/// <summary>The API and history spelling of <see cref="RksvCategory"/>, shared by the input, the responses and the history entries.</summary>
public static class RksvCategories
{
    /// <summary>The wire value of a category, or <c>null</c>.</summary>
    public static string? Format(RksvCategory? category) =>
        category is { } value ? JsonNamingPolicy.CamelCase.ConvertName(value.ToString()) : null;

    /// <summary>The category of an exact wire value, or <c>null</c> when the value is not one of the five.</summary>
    public static RksvCategory? Parse(string? value) =>
        Enum.GetValues<RksvCategory>().Cast<RksvCategory?>().FirstOrDefault(category => Format(category) == value);
}
