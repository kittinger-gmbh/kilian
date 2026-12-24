namespace Kilian.Api.Printers;

/// <summary>The reason codes of a refused printer assertion; the same values as <see cref="DeviceAssertionReasons"/>.</summary>
public static class PrinterAssertionReasons
{
    public const string Malformed = DeviceAssertionReasons.Malformed;
    public const string WrongAlgorithm = DeviceAssertionReasons.WrongAlgorithm;
    public const string NoCertificate = DeviceAssertionReasons.NoCertificate;
    public const string CertificateNotValid = DeviceAssertionReasons.CertificateNotValid;
    public const string WrongThumbprint = DeviceAssertionReasons.WrongThumbprint;
    public const string WrongSubject = DeviceAssertionReasons.WrongSubject;
    public const string WrongAudience = DeviceAssertionReasons.WrongAudience;
    public const string Expired = DeviceAssertionReasons.Expired;
    public const string LifetimeTooLong = DeviceAssertionReasons.LifetimeTooLong;
    public const string IssuedInFuture = DeviceAssertionReasons.IssuedInFuture;
    public const string BadSignature = DeviceAssertionReasons.BadSignature;
}

/// <summary>Outcome of <see cref="PrinterAssertion.Validate"/>.</summary>
public readonly record struct PrinterAssertionResult(bool Ok, string? Reason);

/// <summary>Validates the <c>Kilian-Printer-Assertion</c> header (research R2); a wrapper around <see cref="DeviceAssertion"/>.</summary>
public static class PrinterAssertion
{
    /// <summary>Clock skew allowed for <c>iat</c> and <c>exp</c>.</summary>
    public static readonly TimeSpan ClockSkew = DeviceAssertion.ClockSkew;

    /// <summary>The longest allowed time between <c>iat</c> and <c>exp</c>.</summary>
    public static readonly TimeSpan MaxLifetime = DeviceAssertion.MaxLifetime;

    /// <summary>Reads <c>sub</c> as a GUID without verifying anything, to find the printer whose certificate verifies the token.</summary>
    public static bool TryReadPrinterId(string jws, out Guid printerId) => DeviceAssertion.TryReadDeviceId(jws, out printerId);

    /// <summary>Checks the token against the printer's stored certificate. Never throws.</summary>
    public static PrinterAssertionResult Validate(string jws, Printer printer, Uri audience, DateTimeOffset now)
    {
        var result = DeviceAssertion.Validate(jws, new DeviceCertificate(printer.Id, printer.CertificateDer, printer.CertificateThumbprint), audience, now);
        return new PrinterAssertionResult(result.Ok, result.Reason);
    }
}
