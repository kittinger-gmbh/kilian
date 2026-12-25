namespace Kilian.Api.Printers;

/// <summary>The printer models KILIAN supports (data-model.md). <c>0 = LW450</c>; stored as <c>tinyint</c>, fixed after creation.</summary>
public enum PrinterModel : byte
{
    /// <summary>DYMO LabelWriter 450.</summary>
    LW450 = 0,

    /// <summary>Star TSP143 receipt printer (feature 012).</summary>
    TSP143 = 1,
}

/// <summary>The kind of printer, derived from the model (never stored).</summary>
public enum PrinterType
{
    /// <summary>Etikettendrucker.</summary>
    Label,

    /// <summary>Bondrucker.</summary>
    Receipt,
}

/// <summary>The status a printer reports to KILIAN (data-model.md, <c>PrinterStates.Status</c>): <c>0 ready</c> to <c>4 switchedOff</c>.</summary>
public enum PrinterReportedStatus : byte
{
    Ready = 0,
    Paused = 1,
    NoLabels = 2,
    Error = 3,
    SwitchedOff = 4,
}

/// <summary>Model helpers (data-model.md).</summary>
public static class PrinterModels
{
    /// <summary>The type of a model. <c>LW450</c> is a label printer.</summary>
    public static PrinterType TypeOf(PrinterModel model) => model switch
    {
        PrinterModel.LW450 => PrinterType.Label,
        PrinterModel.TSP143 => PrinterType.Receipt,
        _ => throw new ArgumentOutOfRangeException(nameof(model), model, "Unknown printer model."),
    };
}

/// <summary>The body of <c>PUT /api/printers/{id}/certificate</c> (contract <c>CertificateUpload</c>): the <c>.cer</c> file, DER or PEM, as base64.</summary>
public sealed record CertificateUpload(string Certificate);
