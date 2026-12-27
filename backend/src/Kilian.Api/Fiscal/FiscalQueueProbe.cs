using System.Text.Json;

namespace Kilian.Api.Fiscal;

/// <summary>The result of the queue check: the Kassen-ID of the queue, or the refusal code (<see cref="FiscalRefusal"/>).</summary>
public sealed record FiscalQueueProbeResult(string? CashBoxIdentification, string? Code)
{
    public bool Ok => Code is null;
}

/// <summary>
/// The connection check of a queue (feature 012, T124; research R8, R26, spec FR-007): <c>PUT /api/registers/{id}/fiscal/queue</c> calls the fiskaltrust
/// cloud cashbox directly, first <c>POST /echo</c> (credentials and connection), then <c>POST /journal</c> with the status journal of the queue. The
/// Kassen-ID is read from that answer. Nothing is stored here, and no middleware installation or relay takes part. The echo outcome is noted in
/// <see cref="FiscalConnectionRecorder"/>, as a signing call would note it.
/// </summary>
public sealed class FiscalQueueProbe(FiscalCloudClient cloud, FiscalConnectionRecorder connection, ILogger<FiscalQueueProbe> logger)
{
    /// <summary><c>ftJournalType</c> "Status Information QueueAT" (<c>0x4154_2000_0000_1000</c>).</summary>
    public const long StatusJournalType = 0x4154_2000_0000_1000;

    private const int MaxCashBoxLength = Registers.Register.CashBoxIdentificationMaxLength;

    /// <summary>Runs the check of <paramref name="queueId"/>. Never throws for a cloud failure; a cancelled request propagates.</summary>
    public async Task<FiscalQueueProbeResult> RunAsync(Guid queueId, CancellationToken cancellationToken)
    {
        try
        {
            var echo = await cloud.EchoAsync(cancellationToken);
            await NoteAsync(FiscalConnectionOutcome.Ok, echo.StatusCode, cancellationToken);
        }
        catch (FiscalCloudException exception)
        {
            await NoteAsync(OutcomeOf(exception.Kind), exception.StatusCode, cancellationToken);
            return Refused("echo", exception, FailureCode(exception.Kind));
        }

        var journal = JournalBody(queueId);
        FiscalCloudResponse answer;
        try
        {
            answer = await cloud.JournalAsync(journal, cancellationToken);
            await NoteAsync(FiscalConnectionOutcome.Ok, answer.StatusCode, cancellationToken);
        }
        catch (FiscalCloudException exception)
        {
            await NoteAsync(OutcomeOf(exception.Kind), exception.StatusCode, cancellationToken);

            // A journal the cloud refuses (bad request) means it does not serve this queue of the cashbox.
            return exception.Kind == FiscalCloudErrorKind.BadRequest
                ? Refused("journal", exception, FiscalRefusal.QueueUnknown)
                : Refused("journal", exception, FailureCode(exception.Kind));
        }

        string? problem = "unexpectedStatus";
        if (answer.StatusCode is not (200 or 201) || CashBoxOf(answer.Body, queueId, out problem) is not { } cashBox)
        {
            // The reason only, never the body: the status journal carries the AES key of the queue in clear.
            logger.LogInformation("Fiscal queue check journal answered {StatusCode} without a usable Kassen-ID, {Problem}", answer.StatusCode, problem);
            return new FiscalQueueProbeResult(null, FiscalRefusal.QueueUnknown);
        }

        logger.LogInformation("Fiscal queue check ok");
        return new FiscalQueueProbeResult(cashBox, null);
    }

    private FiscalQueueProbeResult Refused(string call, FiscalCloudException exception, string code)
    {
        logger.LogInformation("Fiscal queue check {Call} failed, {Kind}", call, exception.Kind);
        return new FiscalQueueProbeResult(null, code);
    }

    /// <summary>The refusal of a failed call. A rate limit is not a missing connection, so it counts as unreachable here.</summary>
    private static string FailureCode(FiscalCloudErrorKind kind) => kind switch
    {
        FiscalCloudErrorKind.NotConfigured => FiscalRefusal.FiscalNotConfigured,
        FiscalCloudErrorKind.CredentialsRejected => FiscalRefusal.FiscalCredentialsRejected,
        _ => FiscalRefusal.FiscalUnreachable,
    };

    /// <summary>What the call says about the cloud: no answer, rejected credentials, or an answer (a rate limit or a bad request still answers). Null when nothing was sent.</summary>
    private static FiscalConnectionOutcome? OutcomeOf(FiscalCloudErrorKind kind) => kind switch
    {
        FiscalCloudErrorKind.NotConfigured => null,
        FiscalCloudErrorKind.Unreachable => FiscalConnectionOutcome.Unreachable,
        FiscalCloudErrorKind.CredentialsRejected => FiscalConnectionOutcome.CredentialsRejected,
        _ => FiscalConnectionOutcome.Ok,
    };

    /// <summary>Stores the outcome of a call that was sent (nothing is stored for a call that was not).</summary>
    private async Task NoteAsync(FiscalConnectionOutcome? outcome, int? status, CancellationToken cancellationToken)
    {
        if (outcome is { } known)
        {
            await connection.RecordAsync(known, status, null, cancellationToken);
        }
    }

    /// <summary>The frozen journal request of the queue; the cashbox id placeholder is replaced by the client.</summary>
    internal static string JournalBody(Guid queueId) =>
        $$"""{"ftCashBoxID":"{{FiscalRequestBuilder.CashBoxPlaceholder}}","ftQueueID":"{{queueId:D}}","ftJournalType":{{StatusJournalType}}}""";

    /// <summary>
    /// The Kassen-ID of the status journal (recorded in spike S1): <c>CashBoxIdentification</c> of the <c>QueueATList</c> entry whose <c>ftQueueATId</c> is
    /// <paramref name="queueId"/>. The cloud answers with the queue of the cashbox whichever queue was asked for, so the id must match. <c>null</c> when the body has
    /// another shape, does not list the queue, or carries no usable Kassen-ID (1 to 50 characters, no underscore, slash or backslash, no surrounding spaces);
    /// <paramref name="problem"/> then names the reason for the log.
    /// </summary>
    internal static string? CashBoxOf(string body, Guid queueId, out string? problem)
    {
        problem = "unexpectedAnswer";
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("QueueATList", out var queues) || queues.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            foreach (var queue in queues.EnumerateArray())
            {
                if (queue.ValueKind != JsonValueKind.Object || !Guid.TryParse(Text(queue, "ftQueueATId"), out var listed) || listed != queueId)
                {
                    continue;
                }

                if (Text(queue, "CashBoxIdentification") is { } cashBox && IsUsable(cashBox))
                {
                    problem = null;
                    return cashBox;
                }

                problem = "kassenIdMissingOrUnusable";
                return null;
            }

            problem = "queueNotListed";
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool IsUsable(string cashBox) =>
        cashBox.Length is > 0 and <= MaxCashBoxLength && cashBox.IndexOfAny(['_', '/', '\\']) < 0 && cashBox.Trim() == cashBox;

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
