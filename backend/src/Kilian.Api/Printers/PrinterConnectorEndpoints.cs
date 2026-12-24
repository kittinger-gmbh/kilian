using System.Text.Json;
using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Kilian.Api.Labels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Printers;

/// <summary>The body of <c>POST /api/printer-connector/commands/{id}/result</c> (contract <c>ConnectorCommandResult</c>); read by hand.</summary>
public sealed record ConnectorCommandResult(string? Outcome, int? RemovedJobs, int? RemovedLabels);

/// <summary>The contract's <c>ConnectorNegotiation</c>: the Web PubSub client URL of the asserted printer.</summary>
public sealed record ConnectorNegotiation(string Url);

/// <summary>
/// The connector endpoints of one printer's installation (<c>/api/printer-connector</c>; feature 011, US1; contracts/connector.md). Every
/// endpoint sits behind <see cref="PrinterConnectorAuth"/>: the connector app token and a valid printer assertion. The printer is the one
/// the assertion names, never one from the body or the URL.
/// </summary>
public static class PrinterConnectorEndpoints
{
    private const string ProblemJson = "application/problem+json";

    /// <summary>Request size limit of the job result body.</summary>
    public const int MaxResultBytes = 1024;

    private static readonly string[] FailureReasons = ["printerOffline", "printerPaused", "paperOut", "printerError"];

    public static IEndpointRouteBuilder MapPrinterConnector(this IEndpointRouteBuilder endpoints)
    {
        var group = PrinterConnectorAuth.MapPrinterConnectorGroup(endpoints);

        group.MapGet("/negotiate", Negotiate)
            .WithName("negotiatePrinterConnector")
            .WithSummary("Web PubSub client URL for the asserted printer (user printer-<id>)")
            .Produces<ConnectorNegotiation>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        // The body is read by hand (limit 16 KB, see JsonBody.MaxBytes), like the other JSON bodies of the API.
        group.MapPut("/state", ReportState)
            .WithName("reportPrinterState")
            .WithSummary("Report the printer's status and queue; sent on change and after every (re)connect")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(ConnectorStateReport)));

        group.MapGet("/jobs/{id:guid}", FetchJob)
            .WithName("fetchLabelJob")
            .WithSummary("Take a pending job of the asserted printer and get its label images (single use)")
            .Produces(StatusCodes.Status200OK, contentType: "application/json")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status410Gone);

        group.MapPost("/jobs/{id:guid}/result", ReportJobResult)
            .WithName("reportLabelJobResult")
            .WithSummary("Report the outcome of a fetched job of the asserted printer")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .WithMetadata(new RequestSizeLimitAttribute(MaxResultBytes), new JsonRequestBodyDocumentation(typeof(ConnectorJobResult)));

        group.MapPost("/commands/{id:guid}/result", ReportCommandResult)
            .WithName("reportPrinterCommandResult")
            .WithSummary("Report the outcome of a command (clear queue) of the asserted printer")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status409Conflict)
            .WithMetadata(new RequestSizeLimitAttribute(MaxResultBytes), new JsonRequestBodyDocumentation(typeof(ConnectorCommandResult)));

        return endpoints;
    }

    private static async Task<IResult> Negotiate(HttpContext context, ILabelRelay relay, CancellationToken cancellationToken)
    {
        var printer = PrinterConnectorAuth.GetPrinter(context);
        if (await relay.ConnectUrlAsync(printer.Id, cancellationToken) is not { } url)
        {
            return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        return Results.Ok(new ConnectorNegotiation(url.AbsoluteUri));
    }

    private static async Task<IResult> FetchJob(Guid id, HttpContext context, LabelPrintService service, CancellationToken cancellationToken)
    {
        var printer = PrinterConnectorAuth.GetPrinter(context);
        if (await service.FetchAsync(printer.Id, id, cancellationToken) is not { } document)
        {
            return Results.StatusCode(StatusCodes.Status410Gone);
        }

        context.Response.Headers.ContentEncoding = "gzip";
        return Results.Bytes(document, "application/json");
    }

    private static async Task<IResult> ReportJobResult(Guid id, HttpContext context, LabelPrintService service, CancellationToken cancellationToken)
    {
        if (!context.Request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(context.Request, cancellationToken) is not { } root)
        {
            return JsonBody.InvalidBody();
        }

        var outcome = JsonBody.GetString(root, "outcome");
        var reason = JsonBody.GetString(root, "reason");
        var errors = new Dictionary<string, string[]>();
        if (outcome is null)
        {
            errors["outcome"] = ["required"];
        }
        else if (outcome is not ("sent" or "failed"))
        {
            errors["outcome"] = ["invalidValue"];
        }
        else if (outcome == "failed")
        {
            if (reason is null)
            {
                errors["reason"] = ["required"];
            }
            else if (!FailureReasons.Contains(reason))
            {
                errors["reason"] = ["invalidValue"];
            }
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var printer = PrinterConnectorAuth.GetPrinter(context);
        return await service.ReportAsync(printer.Id, id, outcome == "sent", outcome == "sent" ? null : reason, cancellationToken)
            ? Results.NoContent()
            : Results.Problem(statusCode: StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> ReportCommandResult(Guid id, HttpContext context, PrinterCommandService commands, CancellationToken cancellationToken)
    {
        if (!context.Request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(context.Request, cancellationToken) is not { } root)
        {
            return JsonBody.InvalidBody();
        }

        var outcome = JsonBody.GetString(root, "outcome");
        var errors = new Dictionary<string, string[]>();
        var removedJobs = 0;
        var removedLabels = 0;
        if (outcome is null)
        {
            errors["outcome"] = ["required"];
        }
        else if (outcome is not ("done" or "failed"))
        {
            errors["outcome"] = ["invalidValue"];
        }
        else if (outcome == "done")
        {
            if (!TryCount(root, "removedJobs", errors, out removedJobs) | !TryCount(root, "removedLabels", errors, out removedLabels))
            {
                // The errors name the fields.
            }
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var printer = PrinterConnectorAuth.GetPrinter(context);
        return await commands.ReportAsync(printer.Id, id, outcome == "done", removedJobs, removedLabels, cancellationToken)
            ? Results.NoContent()
            : Results.Problem(statusCode: StatusCodes.Status409Conflict);
    }

    /// <summary>A required non-negative whole number; <c>required</c> when missing, <c>invalidValue</c> otherwise.</summary>
    private static bool TryCount(JsonElement root, string name, Dictionary<string, string[]> errors, out int count)
    {
        count = 0;
        if (JsonBody.GetDecimal(root, name) is not { } value)
        {
            errors[name] = ["required"];
            return false;
        }

        if (value < 0 || decimal.Truncate(value) != value || value > int.MaxValue)
        {
            errors[name] = ["invalidValue"];
            return false;
        }

        count = (int)value;
        return true;
    }

    private static async Task<IResult> ReportState(
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var request = context.Request;
        if (!request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(request, cancellationToken) is not { } root)
        {
            return JsonBody.InvalidBody();
        }

        var report = ConnectorStateReport.From(root);
        var errors = report.Validate();
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var printerId = PrinterConnectorAuth.GetPrinter(context).Id;
        var now = time.GetUtcNow();
        var status = report.Status!.Value;
        var queue = JsonSerializer.Serialize(report.Queue, PrinterQueueJson.Options);
        var message = status == PrinterReportedStatus.Error ? report.Message : null;

        // A status report is not an Admin write: no printers lock, a plain upsert (last report wins). It changes only PrinterStates (never
        // Printers), so the printer's ETag stays the same. The row exists from creation; the insert covers a missing row.
        var updated = await db.PrinterStates.Where(s => s.PrinterId == printerId).ExecuteUpdateAsync(
            s => s
                .SetProperty(x => x.Status, status)
                .SetProperty(x => x.Message, message)
                .SetProperty(x => x.ReportedAt, now)
                .SetProperty(x => x.Queue, queue)
                .SetProperty(x => x.QueueMore, report.QueueMore),
            cancellationToken);
        if (updated == 0)
        {
            db.PrinterStates.Add(new PrinterState
            {
                PrinterId = printerId,
                Status = status,
                Message = message,
                ReportedAt = now,
                Queue = queue,
                QueueMore = report.QueueMore,
            });
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
            {
                // A concurrent first report won; the latest one stays (either is a valid report).
            }
        }

        return Results.NoContent();
    }
}

/// <summary>
/// The body of <c>PUT /api/printer-connector/state</c> (contract <c>ConnectorStateReport</c>). Validation codes: <c>required</c> (status,
/// queue), <c>invalidValue</c> (status, queue entries), <c>tooLong</c> (message above 200 characters, queue above 50 entries).
/// </summary>
public sealed record ConnectorStateReport(string? StatusText, string? Message, IReadOnlyList<PrinterQueueEntry> Queue, int QueueMore, string? QueueError)
{
    /// <summary>The most entries a report carries (the rest is counted in <see cref="QueueMore"/>).</summary>
    public const int MaxQueue = 50;

    /// <summary>The longest receipt text of a queue entry.</summary>
    public const int MaxReceiptLength = 120;

    /// <summary>The reported status, or <c>null</c> when the text is missing or unknown.</summary>
    public PrinterReportedStatus? Status => StatusText switch
    {
        "ready" => PrinterReportedStatus.Ready,
        "paused" => PrinterReportedStatus.Paused,
        "noLabels" => PrinterReportedStatus.NoLabels,
        "error" => PrinterReportedStatus.Error,
        "switchedOff" => PrinterReportedStatus.SwitchedOff,
        _ => null,
    };

    /// <summary>Reads the body leniently; the queue is checked as a whole (missing, malformed entries, too many).</summary>
    public static ConnectorStateReport From(JsonElement root)
    {
        var entries = new List<PrinterQueueEntry>();
        string? queueError = null;
        if (!root.TryGetProperty("queue", out var queue) || queue.ValueKind != JsonValueKind.Array)
        {
            queueError = "required";
        }
        else
        {
            foreach (var item in queue.EnumerateArray())
            {
                if (ParseEntry(item) is { } entry)
                {
                    entries.Add(entry);
                }
                else
                {
                    queueError = "invalidValue";
                }
            }

            if (queueError is null && entries.Count > MaxQueue)
            {
                queueError = "tooLong";
            }
        }

        var more = JsonBody.GetDecimal(root, "queueMore");
        var queueMore = more is { } value && value >= 0 && decimal.Truncate(value) == value ? (int)Math.Min(value, int.MaxValue) : 0;
        if (more is { } given && given != queueMore)
        {
            queueError ??= "invalidValue";
        }

        return new ConnectorStateReport(JsonBody.GetString(root, "status"), JsonBody.GetString(root, "message"), entries, queueMore, queueError);
    }

    /// <summary>Field name to error codes; empty when valid.</summary>
    public IReadOnlyDictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();
        if (StatusText is null)
        {
            errors["status"] = ["required"];
        }
        else if (Status is null)
        {
            errors["status"] = ["invalidValue"];
        }

        if (Message is { Length: > PrinterState.MessageMaxLength })
        {
            errors["message"] = ["tooLong"];
        }

        if (QueueError is not null)
        {
            errors["queue"] = [QueueError];
        }

        return errors;
    }

    private static PrinterQueueEntry? ParseEntry(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var handedOver = JsonBody.GetString(item, "handedOverAt");
        var count = JsonBody.GetDecimal(item, "labelCount");
        var receipt = JsonBody.GetString(item, "receipt");
        var state = JsonBody.GetString(item, "state");
        // Exactly one of labelCount and receipt: both or neither is refused.
        if (!DateTimeOffset.TryParse(handedOver, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var at)
            || state is not ("waiting" or "printing" or "error")
            || (count is null) == (receipt is null)
            || receipt is { Length: 0 or > MaxReceiptLength })
        {
            return null;
        }

        if (count is { } given && (given < 1 || decimal.Truncate(given) != given))
        {
            return null;
        }

        var labels = count is { } value ? (int?)Math.Min(value, int.MaxValue) : null;
        return new PrinterQueueEntry(at.ToUniversalTime(), labels, state, receipt);
    }
}
