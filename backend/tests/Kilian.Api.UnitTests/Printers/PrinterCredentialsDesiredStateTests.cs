using Kilian.Api.Printers;
using Kilian.TestSupport;

namespace Kilian.Api.UnitTests.Printers;

/// <summary>The desired <c>keyCredentials</c> list KILIAN writes to the connector registration (research R3, T009).</summary>
public sealed class PrinterCredentialsDesiredStateTests
{
    private static readonly Guid FirstPrinter = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid SecondPrinter = Guid.Parse("20000000-0000-0000-0000-000000000002");

    private static (Guid PrinterId, byte[] Der, DateTimeOffset NotBefore, DateTimeOffset NotAfter, string Thumbprint) Entry(Guid printerId, DateTimeOffset notBefore)
    {
        using var certificate = TestCertificates.Create(printerId);
        return (printerId, TestCertificates.Der(certificate), notBefore, notBefore.AddYears(2), TestCertificates.ThumbprintSha1(certificate));
    }

    [Fact]
    public void Build_HasOneEntryPerPrinterWithACertificate()
    {
        var credentials = PrinterKeyCredentials.Build(
        [
            Entry(FirstPrinter, DateTimeOffset.Parse("2026-11-27T10:00:00+01:00")),
            Entry(SecondPrinter, DateTimeOffset.Parse("2026-11-27T10:00:00+01:00")),
        ]);

        Assert.Equal(2, credentials.Count);
    }

    [Fact]
    public void Build_UsesTheDocumentedFieldsOfEachEntry()
    {
        var notBefore = DateTimeOffset.Parse("2026-11-27T10:00:00+01:00");
        var entry = Entry(FirstPrinter, notBefore);

        var credential = Assert.Single(PrinterKeyCredentials.Build([entry]));

        Assert.Equal("kilian-printer-10000000-0000-0000-0000-000000000001", credential.DisplayName);
        Assert.Equal("AsymmetricX509Cert", credential.Type);
        Assert.Equal("Verify", credential.Usage);
        Assert.Equal(Convert.ToBase64String(Convert.FromHexString(entry.Thumbprint)), credential.CustomKeyIdentifier);
        Assert.Equal(Convert.ToBase64String(entry.Der), credential.Key);
    }

    [Fact]
    public void Build_WritesTheDatesAsIso8601Utc()
    {
        var entry = Entry(FirstPrinter, DateTimeOffset.Parse("2026-11-27T10:00:00+01:00"));

        var credential = Assert.Single(PrinterKeyCredentials.Build([entry]));

        Assert.Equal("2026-11-27T09:00:00Z", credential.StartDateTime);
        Assert.Equal("2028-11-27T09:00:00Z", credential.EndDateTime);
    }

    [Fact]
    public void Build_OrdersTheEntriesByPrinterId()
    {
        var credentials = PrinterKeyCredentials.Build(
        [
            Entry(SecondPrinter, DateTimeOffset.Parse("2026-11-27T10:00:00Z")),
            Entry(FirstPrinter, DateTimeOffset.Parse("2026-11-27T10:00:00Z")),
        ]);

        Assert.Equal(
            ["kilian-printer-10000000-0000-0000-0000-000000000001", "kilian-printer-20000000-0000-0000-0000-000000000002"],
            credentials.Select(credential => credential.DisplayName).ToArray());
    }

    [Fact]
    public void Build_WithoutPrinters_IsEmptySoEveryEntryIsRemoved()
    {
        Assert.Empty(PrinterKeyCredentials.Build([]));
    }
}
