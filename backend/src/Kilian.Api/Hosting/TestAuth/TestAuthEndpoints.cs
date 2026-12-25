using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.Fiscal;
using Kilian.Api.Labels;
using Kilian.Api.Printers;
using Kilian.Api.Receipts;
using Kilian.Api.SumUp;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Kilian.Api.Hosting.TestAuth;

/// <summary>Throw-away signing key generated in memory at startup; registered only in the fenced E2E mode.</summary>
public sealed class TestAuthSigningKey : IDisposable
{
    private readonly RSA _rsa = RSA.Create(2048);

    public TestAuthSigningKey()
    {
        Key = new RsaSecurityKey(_rsa) { KeyId = "kilian-test-auth" };
    }

    public SecurityKey Key { get; }

    public void Dispose() => _rsa.Dispose();
}

public sealed class TestTokenIssuer(TestAuthSigningKey signingKey)
{
    private static readonly Dictionary<string, (string Oid, string Name, string[] Roles)> Personas =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["admin"] = ("aaaaaaaa-0000-0000-0000-000000000001", "Test Admin", ["Admin"]),
            ["user"] = ("aaaaaaaa-0000-0000-0000-000000000002", "Test User", ["User"]),
            ["norole"] = ("aaaaaaaa-0000-0000-0000-000000000003", "Test NoRole", []),
        };

    public static bool IsKnown(string? persona) => persona is not null && Personas.ContainsKey(persona);

    public string Issue(string persona, string tenantId, string clientId)
    {
        if (!Personas.TryGetValue(persona, out var p))
        {
            throw new ArgumentException("Unknown test persona.", nameof(persona));
        }

        var claims = new List<Claim>
        {
            new("oid", p.Oid),
            new("name", p.Name),
            new("preferred_username", $"{persona.ToLowerInvariant()}@test.invalid"),
            new("scp", AuthOptions.ScopeName),
        };
        if (p.Roles.Length > 0)
        {
            // Entra emits app roles as a JSON array, even for a single role.
            claims.Add(new Claim("roles", System.Text.Json.JsonSerializer.Serialize(p.Roles), JsonClaimValueTypes.JsonArray));
        }

        var now = DateTime.UtcNow;
        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Issuer = $"https://login.microsoftonline.com/{tenantId}/v2.0",
            Audience = clientId,
            NotBefore = now.AddMinutes(-1),
            Expires = now.AddHours(1),
            SigningCredentials = new SigningCredentials(signingKey.Key, SecurityAlgorithms.RsaSha256),
        };
        var handler = new JwtSecurityTokenHandler();
        handler.OutboundClaimTypeMap.Clear();
        return handler.WriteToken(handler.CreateJwtSecurityToken(descriptor));
    }
}

public static class TestAuthExtensions
{
    private static object FiscalCloudState(FakeFiscalCloud cloud) => new
    {
        mode = cloud.Mode switch
        {
            FakeFiscalCloudMode.Ok => "ok",
            FakeFiscalCloudMode.DeviceFailed => "deviceFailed",
            FakeFiscalCloudMode.Unreachable => "unreachable",
            FakeFiscalCloudMode.CredentialsRejected => "credentialsRejected",
            _ => "rateLimited",
        },
    };

    /// <summary>Registers the test key and trusts it in the JWT bearer handler. No-op unless the fence is fully open.</summary>
    /// <returns><c>true</c> when test auth is enabled.</returns>
    public static bool AddTestAuth(IServiceCollection services, IConfiguration configuration, string environmentName)
    {
        if (!TestAuthGuard.Validate(configuration, environmentName))
        {
            return false;
        }

        var key = new TestAuthSigningKey();
        services.AddSingleton(key);
        services.AddSingleton<TestTokenIssuer>();
        services.AddSingleton<FakeLabelConnector>();
        services.AddHostedService(provider => provider.GetRequiredService<FakeLabelConnector>());
        services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
        {
            var parameters = options.TokenValidationParameters;
            parameters.IssuerSigningKeys = (parameters.IssuerSigningKeys ?? []).Append(key.Key).ToArray();

            // Registered after AddJwtBearer's own post-configure, so the OIDC ConfigurationManager already exists here. Drop it:
            // the test key is the only signer, and the handler must not fetch Entra metadata (it can stall requests for seconds).
            options.ConfigurationManager = null;
            options.Authority = null;
            options.MetadataAddress = null!;
        });
        return true;
    }

    public static IEndpointRouteBuilder MapTestAuth(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/test-auth/token", (string? @as, TestTokenIssuer issuer, IOptions<AuthOptions> options, HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            if (!TestTokenIssuer.IsKnown(@as))
            {
                return Results.BadRequest(new { error = "Query parameter 'as' must be admin, user or norole." });
            }

            var auth = options.Value;
            if (!auth.TryValidate(out _))
            {
                return Results.Problem("Auth configuration is invalid.");
            }

            return Results.Json(new
            {
                accessToken = issuer.Issue(@as!, auth.TenantId!, auth.ClientId!),
                expiresIn = 3600,
            });
        }).AllowAnonymous();

        // Probe of the printer connector guard (T023): answers the id of the printer the guard authenticated.
        PrinterConnectorAuth.MapPrinterConnectorGroup(endpoints)
            .MapGet("/ping", (HttpContext context) => Results.Ok(new { printerId = PrinterConnectorAuth.GetPrinter(context).Id }));

        // The E2E fake label connector (research R12): what it recorded, and what the printer answers next.
        // The single-printer endpoints of the 006 E2E specs act on the default printer (none: no jobs, 404 for the state).
        endpoints.MapGet("/api/test/label-jobs", async (FakeLabelConnector connector, KilianDbContext db, CancellationToken cancellationToken) =>
            {
                var id = await db.Printers.Where(printer => printer.IsDefault).Select(printer => (Guid?)printer.Id).FirstOrDefaultAsync(cancellationToken);
                return Results.Ok(new { jobs = TestPrinterFakeEndpoints.JobsJson(id is { } printerId ? connector.JobsOf(printerId) : Array.Empty<FakeRecordedJob>()) });
            })
            .AllowAnonymous();

        endpoints.MapGet("/api/test/printers/{id:guid}/jobs", (Guid id, FakeLabelConnector connector) =>
                Results.Ok(new { jobs = TestPrinterFakeEndpoints.JobsJson(connector.JobsOf(id)) }))
            .AllowAnonymous();

        // The fake's local queue (feature 011, US5): its KILIAN entries and the count of foreign jobs, which "clear queue" must leave alone.
        endpoints.MapGet("/api/test/printers/{id:guid}/queue", (Guid id, FakeLabelConnector connector) =>
            {
                var report = connector.GetReport(id);
                return Results.Ok(new
                {
                    queue = (report?.Queue ?? []).Select(entry => new { labelCount = entry.LabelCount, state = entry.State }),
                    foreignJobs = report?.ForeignJobs ?? 0,
                });
            })
            .AllowAnonymous();

        // The receipts a receipt printer's fake recorded (feature 012, T019), newest first, the pages as PNG data URLs.
        endpoints.MapGet("/api/test/printers/{id:guid}/prints", (Guid id, FakeLabelConnector connector) =>
                Results.Ok(new
                {
                    prints = connector.ReceiptsOf(id).Select(receipt => new
                    {
                        jobId = receipt.JobId,
                        documentName = receipt.DocumentName,
                        time = receipt.Time,
                        pages = receipt.Pages.Select(PbmPng.ToDataUrl).ToArray(),
                    }),
                }))
            .AllowAnonymous();

        // The fake fiskaltrust cloud cashbox (feature 012, T137): how it answers, readable and switchable. Switching drops the worker's back-off and signs what piled up.
        endpoints.MapGet("/api/test/fiscal-cloud", (FakeFiscalCloud cloud) => Results.Ok(FiscalCloudState(cloud))).AllowAnonymous();
        endpoints.MapPut("/api/test/fiscal-cloud", (FakeFiscalCloudRequest? request, FakeFiscalCloud cloud, FiscalSigningWorker worker) =>
        {
            if (request?.Mode is { } name)
            {
                switch (name)
                {
                    case "ok":
                        cloud.Mode = FakeFiscalCloudMode.Ok;
                        break;
                    case "deviceFailed":
                        cloud.Mode = FakeFiscalCloudMode.DeviceFailed;
                        break;
                    case "unreachable":
                        cloud.Mode = FakeFiscalCloudMode.Unreachable;
                        break;
                    case "credentialsRejected":
                        cloud.Mode = FakeFiscalCloudMode.CredentialsRejected;
                        break;
                    default:
                        return Results.BadRequest(new { error = "Field 'mode' must be ok, deviceFailed, unreachable or credentialsRejected." });
                }
            }

            worker.RetryNow();
            return Results.Ok(FiscalCloudState(cloud));
        }).AllowAnonymous();

        endpoints.MapPost("/api/test/printers/{id:guid}/fake", TestPrinterFakeEndpoints.SetPrinterFake).AllowAnonymous();

        // The certificate of a printer for the upload (feature 011, T048): the DER file; the private key stays with the fake connector.
        endpoints.MapPost("/api/test/printers/{id:guid}/certificate", TestPrinterFakeEndpoints.CreateCertificate).AllowAnonymous();

        endpoints.MapPost("/api/test/label-printer", async (FakeLabelPrinterRequest? request, FakeLabelConnector connector, KilianDbContext db, CancellationToken cancellationToken) =>
        {
            if (!FakeLabelConnector.TryParseState(request?.State, out var state))
            {
                return Results.BadRequest(new { error = "Field 'state' must be ok, offline, paused or noResult." });
            }

            var id = await db.Printers.Where(printer => printer.IsDefault).Select(printer => (Guid?)printer.Id).FirstOrDefaultAsync(cancellationToken);
            if (id is not { } printerId)
            {
                return Results.NotFound(new { error = "There is no default printer." });
            }

            connector.SetState(printerId, state);
            return Results.Ok(new { state = request!.State });
        }).AllowAnonymous();

        // The fake SumUp client (feature 013, T020): what a reader reports and how its pending checkout ends.
        TestSumUpEndpoints.Map(endpoints);
        return endpoints;
    }
}

/// <summary>The body of <c>PUT /api/test/fiscal-cloud</c>: <c>mode</c> is <c>ok</c>, <c>deviceFailed</c>, <c>unreachable</c> or <c>credentialsRejected</c>; a field left out keeps what the fake has.</summary>
public sealed record FakeFiscalCloudRequest(string? Mode);

/// <summary>The body of <c>POST /api/test/label-printer</c>.</summary>
public sealed record FakeLabelPrinterRequest(string? State);

/// <summary>The body of <c>PUT /api/test/sumup/readers/{readerId}</c>; a field left out keeps what the fake has.</summary>
public sealed record FakeSumUpReaderRequest(string? Status, string? State, bool? MenuLockSupport, string? FailNext);

/// <summary>
/// The body of <c>PUT /api/test/sumup/pairing/{pairingCode}</c>: what the reader gets that is paired with that code (<c>menuLockSupport</c>,
/// default true; <c>failNext</c>: <c>READER_OFFLINE</c> or <c>READER_ACTION_FAILED</c> for its first menu lock request).
/// </summary>
public sealed record FakeSumUpPairingRequest(bool? MenuLockSupport, string? FailNext);

/// <summary>The endpoints that drive <see cref="FakeSumUpClient"/> from the E2E specs. Mapped only with test auth.</summary>
public static class TestSumUpEndpoints
{
    /// <summary>Maps the reader and checkout endpoints under <c>/api/test/sumup</c>.</summary>
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPut("/api/test/sumup/readers/{readerId}", (string readerId, FakeSumUpReaderRequest? request, FakeSumUpClient sumUp) =>
            {
                if (request?.Status is not (null or "ONLINE" or "OFFLINE"))
                {
                    return Results.BadRequest(new { error = "Field 'status' must be ONLINE or OFFLINE." });
                }

                if (!FakeSumUpClient.IsLockFailureCode(request?.FailNext))
                {
                    return Results.BadRequest(new { error = "Field 'failNext' must be READER_OFFLINE or READER_ACTION_FAILED." });
                }

                return sumUp.UpdateReader(readerId, request?.Status, request?.State, request?.MenuLockSupport, request?.FailNext)
                    ? Results.NoContent()
                    : Results.NotFound();
            })
            .AllowAnonymous();

        // Sets what the reader gets that is paired with this code (E2E: menuLockSupport=false refuses the menu lock on pairing).
        endpoints.MapPut("/api/test/sumup/pairing/{pairingCode}", (string pairingCode, FakeSumUpPairingRequest? request, FakeSumUpClient sumUp) =>
            {
                if (!FakeSumUpClient.IsLockFailureCode(request?.FailNext))
                {
                    return Results.BadRequest(new { error = "Field 'failNext' must be READER_OFFLINE or READER_ACTION_FAILED." });
                }

                sumUp.SetPairingOptions(pairingCode, request?.MenuLockSupport, request?.FailNext);
                return Results.NoContent();
            })
            .AllowAnonymous();

        endpoints.MapPost("/api/test/sumup/readers/{readerId}/complete", (string readerId, FakeSumUpClient sumUp) =>
                CheckoutAction(sumUp, readerId, () => sumUp.CompleteCheckout(readerId, SumUpCheckoutStatus.Successful)))
            .AllowAnonymous();

        endpoints.MapPost("/api/test/sumup/readers/{readerId}/fail", (string readerId, FakeSumUpClient sumUp) =>
                CheckoutAction(sumUp, readerId, () => sumUp.CompleteCheckout(readerId, SumUpCheckoutStatus.Failed)))
            .AllowAnonymous();

        endpoints.MapPost("/api/test/sumup/readers/{readerId}/processing", (string readerId, FakeSumUpClient sumUp) =>
                CheckoutAction(sumUp, readerId, () => sumUp.MarkProcessing(readerId)))
            .AllowAnonymous();
    }

    private static IResult CheckoutAction(FakeSumUpClient sumUp, string readerId, Func<bool> action)
    {
        if (!sumUp.HasReader(readerId))
        {
            return Results.NotFound();
        }

        return action()
            ? Results.NoContent()
            : Results.Conflict(new { error = "The reader has no pending checkout." });
    }
}

/// <summary>
/// The body of <c>POST /api/test/printers/{id}/fake</c>. Every field is optional; a field left out keeps what the fake has. <c>Connected</c>
/// sets the presence on the test relay, <c>State</c> the job behaviour, the others what the printer reports (written to <c>PrinterStates</c>
/// as a state report would). <c>Queue</c> lists the KILIAN jobs of the local queue, <c>ForeignJobs</c> counts the jobs of other programs.
/// </summary>
public sealed record FakePrinterRequest(
    bool? Connected,
    string? State,
    string? Status,
    string? Message,
    IReadOnlyList<FakeQueueRequest>? Queue,
    int? ForeignJobs);

/// <summary>One queue entry of <see cref="FakePrinterRequest"/>: the label count and the queue state (<c>waiting</c>, <c>printing</c>, <c>error</c>).</summary>
public sealed record FakeQueueRequest(int LabelCount, string? State);

/// <summary>The per-printer endpoints of the fake connector.</summary>
public static class TestPrinterFakeEndpoints
{
    private const int MaxQueueEntries = 50;

    /// <summary>The printer status names of the state report, as the fake accepts them.</summary>
    public static bool TryParseStatus(string? value, out PrinterReportedStatus status)
    {
        switch (value)
        {
            case "ready":
                status = PrinterReportedStatus.Ready;
                return true;
            case "paused":
                status = PrinterReportedStatus.Paused;
                return true;
            case "noLabels":
                status = PrinterReportedStatus.NoLabels;
                return true;
            case "error":
                status = PrinterReportedStatus.Error;
                return true;
            case "switchedOff":
                status = PrinterReportedStatus.SwitchedOff;
                return true;
            default:
                status = PrinterReportedStatus.Ready;
                return false;
        }
    }

    private static bool IsQueueState(string? value) => value is "waiting" or "printing" or "error";

    /// <summary>The validity of a test printer certificate: one year from now.</summary>
    private static readonly TimeSpan CertificateValidity = TimeSpan.FromDays(365);

    /// <summary>
    /// <c>POST /api/test/printers/{id}/certificate</c> (feature 011, T048): creates the certificate <c>CN=kilian-printer-&lt;id&gt;</c> (RSA 2048,
    /// self-signed, valid one year from now, not before one day ago so that clock skew does not refuse it) like the unit tests' helper does,
    /// keeps it with its private key in the fake connector for the assertions, and returns the public part as DER
    /// (<c>application/pkix-cert</c>), which the upload dialog accepts as a file.
    /// </summary>
    public static async Task<IResult> CreateCertificate(Guid id, FakeLabelConnector connector, KilianDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        if (!await db.Printers.AnyAsync(printer => printer.Id == id, cancellationToken))
        {
            return Results.NotFound();
        }

        var now = time.GetUtcNow();
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest($"CN=kilian-printer-{id:D}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var created = request.CreateSelfSigned(now.AddDays(-1), now.Add(CertificateValidity));

        // Re-import with the private key, so the fake can sign with it.
        var certificate = X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pfx), password: null, X509KeyStorageFlags.Exportable);
        connector.SetCertificate(id, certificate);
        return Results.Bytes(certificate.RawData, "application/pkix-cert");
    }

    internal static object JobsJson(IEnumerable<FakeRecordedJob> jobs) =>
        jobs.Select(job => new
        {
            jobId = job.JobId,
            labels = job.Labels.Select(label => new { ean = label.Ean, price = label.Price }),
        });

    /// <summary>Sets what the fake printer does and reports; writes <c>PrinterStates</c> when the report changes.</summary>
    public static async Task<IResult> SetPrinterFake(
        Guid id,
        FakePrinterRequest? request,
        FakeLabelConnector connector,
        ILabelRelay relay,
        PrinterPresence presence,
        KilianDbContext db,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return Results.BadRequest(new { error = "The request body is missing." });
        }

        FakePrinterState? state = null;
        if (request.State is not null)
        {
            if (!FakeLabelConnector.TryParseState(request.State, out var parsedState))
            {
                return Results.BadRequest(new { error = "Field 'state' must be ok, offline, paused or noResult." });
            }

            state = parsedState;
        }

        PrinterReportedStatus? status = null;
        if (request.Status is not null)
        {
            if (!TryParseStatus(request.Status, out var parsedStatus))
            {
                return Results.BadRequest(new { error = "Field 'status' must be ready, paused, noLabels, error or switchedOff." });
            }

            status = parsedStatus;
        }

        if (request.Queue is { Count: > MaxQueueEntries } || request.Queue?.FirstOrDefault(entry => !IsQueueState(entry.State) || entry.LabelCount < 1) is not null)
        {
            return Results.BadRequest(new { error = "Queue entries need a label count of at least 1 and the state waiting, printing or error (at most 50)." });
        }

        if (request.ForeignJobs is < 0)
        {
            return Results.BadRequest(new { error = "Field 'foreignJobs' must not be negative." });
        }

        var hasCertificate = await db.Printers.Where(printer => printer.Id == id)
            .Select(printer => (bool?)(printer.CertificateThumbprint != null))
            .FirstOrDefaultAsync(cancellationToken);
        if (hasCertificate is null)
        {
            return Results.NotFound();
        }

        if (request.Connected is { } connected)
        {
            if (relay is not TestLabelRelay testRelay)
            {
                return Results.Conflict(new { error = "The label relay is not the test relay." });
            }

            testRelay.SetConnected(id, connected);
            presence.Invalidate(id);
        }

        if (state is { } jobBehaviour)
        {
            connector.SetState(id, jobBehaviour);
        }

        // The access is withdrawn (no certificate): the installation's call is refused as `PrinterConnectorAuth` does for a real one.
        // Nothing it reports is stored; the attempt is noted for the details page.
        if (hasCertificate is false && (request.Connected == true || request.Status is not null))
        {
            var refusedAt = time.GetUtcNow();
            var refusedRow = await db.PrinterStates.FirstOrDefaultAsync(printerState => printerState.PrinterId == id, cancellationToken);
            if (refusedRow is null)
            {
                refusedRow = new PrinterState { PrinterId = id };
                db.PrinterStates.Add(refusedRow);
            }

            refusedRow.RefusedAttemptAt = refusedAt;
            await db.SaveChangesAsync(cancellationToken);
            return Results.NoContent();
        }

        var current = connector.GetReport(id);
        if (request.Status is null && request.Message is null && request.Queue is null && request.ForeignJobs is null)
        {
            return Results.NoContent();
        }

        var now = time.GetUtcNow();
        var queue = request.Queue is null
            ? current?.Queue ?? []
            : request.Queue.Select(entry => new FakeQueueEntry(now, entry.LabelCount, entry.State!)).ToList();
        var report = new FakeReport(
            status ?? current?.Status ?? PrinterReportedStatus.Ready,
            request.Message ?? current?.Message,
            queue,
            request.ForeignJobs ?? current?.ForeignJobs ?? 0);
        connector.SetReport(id, report);

        var row = await db.PrinterStates.FirstOrDefaultAsync(printerState => printerState.PrinterId == id, cancellationToken);
        if (row is null)
        {
            row = new PrinterState { PrinterId = id };
            db.PrinterStates.Add(row);
        }

        row.Status = report.Status;
        row.Message = report.Message is { Length: > PrinterState.MessageMaxLength } message ? message[..PrinterState.MessageMaxLength] : report.Message;
        row.ReportedAt = now;
        row.Queue = JsonSerializer.Serialize(report.Queue, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        row.QueueMore = 0;
        await db.SaveChangesAsync(cancellationToken);
        return Results.NoContent();
    }
}
