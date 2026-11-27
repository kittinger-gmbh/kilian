using Kilian.Api.Auth;
using Kilian.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Kilian.Api.Printers;

/// <summary>
/// The guard of the connector endpoints <c>/api/printer-connector</c> (research R2, contracts/connector.md): after the <c>LabelConnector</c>
/// policy it reads <c>Kilian-Printer-Assertion</c>, finds the printer by the token's <c>sub</c> (an unvalidated read, only to find the
/// certificate) and validates the token against that printer. On success the <see cref="Printer"/> is in <c>HttpContext.Items</c>; on
/// failure the answer is 403 <c>printerAssertionInvalid</c> and the printer, if it exists, gets <c>RefusedAttemptAt</c>.
/// </summary>
public sealed partial class PrinterConnectorAuth(
    KilianDbContext db,
    IOptions<PrintersOptions> options,
    PrinterAudienceSettings audienceSettings,
    TimeProvider time,
    ILogger<PrinterConnectorAuth> logger) : IEndpointFilter
{
    public const string RoutePrefix = "/api/printer-connector";
    public const string AssertionHeader = "Kilian-Printer-Assertion";
    public const string RefusalCode = "printerAssertionInvalid";

    private const string ItemKey = "Kilian.Printer";

    /// <summary>The printer the guard authenticated for this request.</summary>
    public static Printer GetPrinter(HttpContext context) =>
        context.Items[ItemKey] as Printer ?? throw new InvalidOperationException("The request did not pass PrinterConnectorAuth.");

    /// <summary>Creates the group <c>/api/printer-connector</c> with the connector policy and this guard.</summary>
    public static RouteGroupBuilder MapPrinterConnectorGroup(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(RoutePrefix);
        group.RequireAuthorization(AuthExtensions.LabelConnectorPolicy);
        group.AddEndpointFilter<PrinterConnectorAuth>();
        return group;
    }

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var cancellationToken = http.RequestAborted;
        var now = time.GetUtcNow();
        var jws = http.Request.Headers[AssertionHeader].ToString();

        // Fail closed: without a configured base URL (outside test auth) there is no audience to check against, so nothing is accepted.
        var audience = PrinterAudience.Resolve(options.Value.PublicBaseUrl, audienceSettings.AllowRequestHost, RequestRoot(http));
        if (audience is null)
        {
            LogNoAudience();
            return Refuse();
        }

        Printer? printer = null;
        string reason;
        if (string.IsNullOrWhiteSpace(jws) || !PrinterAssertion.TryReadPrinterId(jws, out var printerId))
        {
            reason = PrinterAssertionReasons.Malformed;
            LogRefused(null, reason);
        }
        else
        {
            printer = await db.Printers.AsNoTracking().FirstOrDefaultAsync(p => p.Id == printerId, cancellationToken);
            if (printer is null)
            {
                reason = PrinterAssertionReasons.WrongSubject;
                LogRefused(printerId, reason);
            }
            else
            {
                var result = PrinterAssertion.Validate(jws, printer, audience, now);
                if (result.Ok)
                {
                    http.Items[ItemKey] = printer;
                    return await next(context);
                }

                reason = result.Reason ?? PrinterAssertionReasons.Malformed;
                LogRefused(printerId, reason);
                await db.PrinterStates.Where(s => s.PrinterId == printerId)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.RefusedAttemptAt, now), cancellationToken);
            }
        }

        return Refuse();
    }

    private static IResult Refuse() =>
        Results.Problem(
            statusCode: StatusCodes.Status403Forbidden,
            extensions: new Dictionary<string, object?> { ["code"] = RefusalCode });

    private static string RequestRoot(HttpContext http) => $"{http.Request.Scheme}://{http.Request.Host}";

    [LoggerMessage(Level = LogLevel.Warning, Message = "PrinterAssertionRefused {PrinterId} {Reason}")]
    private partial void LogRefused(Guid? printerId, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "PrinterAudienceMissing: Printers:PublicBaseUrl is empty, every connector call is refused")]
    private partial void LogNoAudience();
}
