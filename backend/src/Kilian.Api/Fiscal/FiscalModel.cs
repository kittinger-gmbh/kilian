namespace Kilian.Api.Fiscal;

/// <summary>Shared pieces of the EF model of feature 012 (data-model.md, Conventions).</summary>
internal static class FiscalModel
{
    /// <summary>Length of the <c>…ByName</c> column of the stamps of feature 012.</summary>
    public const int StampNameMaxLength = 200;

    /// <summary>The logo columns are set together; <c>varbinary(16000)</c> does not exist in SQL Server, so the limit is a check on <c>varbinary(max)</c>.</summary>
    public const string LogoCheck =
        "([LogoPbm] IS NULL AND [LogoWidth] IS NULL AND [LogoHeight] IS NULL) " +
        "OR ([LogoPbm] IS NOT NULL AND DATALENGTH([LogoPbm]) <= 16000 AND [LogoWidth] IS NOT NULL AND [LogoHeight] IS NOT NULL)";

    /// <summary>The check that the three columns of a stamp (<c>…At</c>, <c>…ById</c>, <c>…ByName</c>) are set together or not at all.</summary>
    public static string StampCheck(string prefix) =>
        $"([{prefix}At] IS NULL AND [{prefix}ById] IS NULL AND [{prefix}ByName] IS NULL) " +
        $"OR ([{prefix}At] IS NOT NULL AND [{prefix}ById] IS NOT NULL AND [{prefix}ByName] IS NOT NULL)";
}
