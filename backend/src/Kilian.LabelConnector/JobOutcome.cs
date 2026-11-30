namespace Kilian.LabelConnector;

/// <summary>The outcome reported to KILIAN (<c>ConnectorJobResult.outcome</c>, serialized in camelCase).</summary>
public enum JobOutcome
{
    Sent,
    Failed,
}

/// <summary>The reason for <see cref="JobOutcome.Failed"/> (<c>ConnectorJobResult.reason</c>, serialized in camelCase).</summary>
public enum JobFailureReason
{
    PrinterOffline,
    PrinterPaused,
    PaperOut,
    PrinterError,
}
