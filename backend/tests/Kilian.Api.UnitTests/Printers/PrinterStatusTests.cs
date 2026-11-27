using Kilian.Api.Printers;

namespace Kilian.Api.UnitTests.Printers;

/// <summary>The effective status table of data-model.md and the model/type mapping (T010).</summary>
public sealed class PrinterStatusTests
{
    [Fact]
    public void WithoutCertificate_TheStatusIsNotSetUp()
    {
        Assert.Equal(EffectivePrinterStatus.NotSetUp, PrinterStatus.Effective(hasCertificate: false, connected: false, reported: null));
        Assert.Equal(EffectivePrinterStatus.NotSetUp, PrinterStatus.Effective(hasCertificate: false, connected: true, reported: PrinterReportedStatus.Ready));
    }

    [Fact]
    public void NotConnected_IsNotConnected_whatever_it_reported_before()
    {
        Assert.Equal(EffectivePrinterStatus.NotConnected, PrinterStatus.Effective(hasCertificate: true, connected: false, reported: PrinterReportedStatus.Ready));
        Assert.Equal(EffectivePrinterStatus.NotConnected, PrinterStatus.Effective(hasCertificate: true, connected: false, reported: null));
    }

    [Fact]
    public void ConnectedWithoutAReport_IsNotConnected()
    {
        Assert.Equal(EffectivePrinterStatus.NotConnected, PrinterStatus.Effective(hasCertificate: true, connected: true, reported: null));
    }

    [Theory]
    [InlineData(PrinterReportedStatus.Ready, EffectivePrinterStatus.Ready)]
    [InlineData(PrinterReportedStatus.Paused, EffectivePrinterStatus.Paused)]
    [InlineData(PrinterReportedStatus.NoLabels, EffectivePrinterStatus.NoLabels)]
    [InlineData(PrinterReportedStatus.Error, EffectivePrinterStatus.Error)]
    [InlineData(PrinterReportedStatus.SwitchedOff, EffectivePrinterStatus.SwitchedOff)]
    public void ConnectedWithAReport_IsTheReportedStatus(PrinterReportedStatus reported, EffectivePrinterStatus expected) =>
        Assert.Equal(expected, PrinterStatus.Effective(hasCertificate: true, connected: true, reported: reported));

    [Theory]
    [InlineData(EffectivePrinterStatus.Ready)]
    [InlineData(EffectivePrinterStatus.Paused)]
    [InlineData(EffectivePrinterStatus.NoLabels)]
    [InlineData(EffectivePrinterStatus.Error)]
    public void ReadyPausedNoLabelsAndError_AreAvailable(EffectivePrinterStatus status) =>
        Assert.True(PrinterStatus.IsAvailable(status));

    [Theory]
    [InlineData(EffectivePrinterStatus.NotSetUp)]
    [InlineData(EffectivePrinterStatus.NotConnected)]
    [InlineData(EffectivePrinterStatus.SwitchedOff)]
    public void NotSetUpNotConnectedAndSwitchedOff_AreUnavailable(EffectivePrinterStatus status) =>
        Assert.False(PrinterStatus.IsAvailable(status));

    [Fact]
    public void TheLW450_IsALabelPrinter()
    {
        Assert.Equal(PrinterType.Label, PrinterModels.TypeOf(PrinterModel.LW450));
    }
}
