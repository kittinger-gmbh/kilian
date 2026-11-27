namespace Kilian.Api.Printers;

/// <summary>The effective status of a printer, computed on every read and never stored (data-model.md, "Effective status").</summary>
public enum EffectivePrinterStatus
{
    /// <summary>No certificate yet: "Noch nicht eingerichtet".</summary>
    NotSetUp,

    /// <summary>No Web PubSub connection, or connected without a first report: "Nicht verbunden".</summary>
    NotConnected,

    /// <summary>Reported switched off: "Ausgeschaltet".</summary>
    SwitchedOff,

    /// <summary>Reported ready: "Bereit".</summary>
    Ready,

    /// <summary>Reported paused: "Pausiert".</summary>
    Paused,

    /// <summary>Reported without labels: "Keine Etiketten".</summary>
    NoLabels,

    /// <summary>Reported error: "Fehler".</summary>
    Error,
}

/// <summary>Effective status and availability of a printer (data-model.md, FR-020a).</summary>
public static class PrinterStatus
{
    /// <summary>The effective status from the certificate, the live connection and the last report.</summary>
    public static EffectivePrinterStatus Effective(bool hasCertificate, bool connected, PrinterReportedStatus? reported)
    {
        if (!hasCertificate)
        {
            return EffectivePrinterStatus.NotSetUp;
        }

        if (!connected || reported is null)
        {
            return EffectivePrinterStatus.NotConnected;
        }

        return reported.Value switch
        {
            PrinterReportedStatus.Ready => EffectivePrinterStatus.Ready,
            PrinterReportedStatus.Paused => EffectivePrinterStatus.Paused,
            PrinterReportedStatus.NoLabels => EffectivePrinterStatus.NoLabels,
            PrinterReportedStatus.Error => EffectivePrinterStatus.Error,
            PrinterReportedStatus.SwitchedOff => EffectivePrinterStatus.SwitchedOff,
            _ => EffectivePrinterStatus.NotConnected,
        };
    }

    /// <summary>Whether a print or a queue command may be sent to a printer in this status.</summary>
    public static bool IsAvailable(EffectivePrinterStatus status) => status is
        EffectivePrinterStatus.Ready or EffectivePrinterStatus.Paused or EffectivePrinterStatus.NoLabels or EffectivePrinterStatus.Error;
}
