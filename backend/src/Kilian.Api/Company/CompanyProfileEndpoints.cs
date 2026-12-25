using System.Text.Json;
using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.Receipts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Company;

/// <summary>
/// The company profile (feature 012, US4; data-model "CompanyProfile", research R10, R15): <c>GET</c> and <c>PUT /api/company-profile</c>
/// and <c>POST /api/company-profile/receipt-preview</c>. Needs the permission <c>companyProfile.manage</c>.
/// </summary>
public static class CompanyProfileEndpoints
{
    /// <summary>The largest request body: a logo of 16.000 bytes is about 21.400 characters of base64.</summary>
    public const int MaxBodyBytes = 32 * 1024;

    private const string ProblemJson = "application/problem+json";

    public static IEndpointRouteBuilder MapCompanyProfile(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/company-profile");

        group.MapGet("/", GetProfile)
            .WithName("getCompanyProfile")
            .WithSummary("The company data; before the first save all fields are empty and no ETag is sent")
            .Produces<CompanyProfileResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.CompanyProfileManage);

        group.MapPut("/", SaveProfile)
            .WithName("saveCompanyProfile")
            .WithSummary("Save the company data: the first save with `If-None-Match: *`, later saves with `If-Match`")
            .Produces<CompanyProfileResponse>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes), new JsonRequestBodyDocumentation(typeof(CompanyProfileInput)))
            .RequireAuthorization(Permissions.CompanyProfileManage);

        group.MapPost("/receipt-preview", PreviewReceipt)
            .WithName("previewCompanyReceipt")
            .WithSummary("Render a sample receipt (header, a sample line, footer) from unsaved company data; nothing is stored")
            .Produces(StatusCodes.Status200OK, contentType: "image/png")
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes), new JsonRequestBodyDocumentation(typeof(CompanyProfileInput)))
            .RequireAuthorization(Permissions.CompanyProfileManage);

        return endpoints;
    }

    private static async Task<IResult> GetProfile(HttpContext context, KilianDbContext db, CancellationToken cancellationToken)
    {
        var profile = await db.CompanyProfile.AsNoTracking().FirstOrDefaultAsync(p => p.Id == CompanyProfile.SingleId, cancellationToken);
        if (profile is null)
        {
            return Results.Ok(CompanyProfileResponse.Empty);
        }

        context.Response.Headers.ETag = ETags.Format(profile.RowVersion);
        return Results.Ok(CompanyProfileResponse.From(profile, await LastChanged(db, profile.CurrentVersionId, cancellationToken)));
    }

    private static async Task<IResult> SaveProfile(
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var request = context.Request;
        var profile = await db.CompanyProfile.FirstOrDefaultAsync(p => p.Id == CompanyProfile.SingleId, cancellationToken);

        // Order: precondition (428, 412), media type, body, validation.
        if (profile is null)
        {
            if (request.Headers.IfNoneMatch.ToString().Trim() != "*")
            {
                return Results.Problem(statusCode: StatusCodes.Status428PreconditionRequired);
            }
        }
        else
        {
            if (request.Headers.IfNoneMatch.ToString().Trim() == "*")
            {
                return Preconditions.PreconditionFailed();
            }

            if (Preconditions.Check(request, profile.RowVersion) is { } refusal)
            {
                return refusal;
            }
        }

        if (!request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await CompanyProfileValidator.ReadAsync(request, cancellationToken) is not { } read)
        {
            return JsonBody.InvalidBody();
        }

        if (CompanyProfileValidator.Validate(read.Input, read.LogoSent, out var errors) is not { } valid)
        {
            return Results.ValidationProblem(errors);
        }

        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var now = time.GetUtcNow();
        var before = profile is null ? null : CompanyProfileHistory.Of(profile);
        var isNew = profile is null;
        profile ??= new CompanyProfile();
        Apply(profile, valid);

        var version = new CompanyProfileVersion
        {
            Name = profile.Name,
            Street = profile.Street,
            PostalCode = profile.PostalCode,
            Town = profile.Town,
            Country = profile.Country,
            VatId = profile.VatId,
            Phone = profile.Phone,
            Email = profile.Email,
            Website = profile.Website,
            HeaderText = profile.HeaderText,
            FooterText = profile.FooterText,
            LogoPbm = profile.LogoPbm,
            LogoWidth = profile.LogoWidth,
            LogoHeight = profile.LogoHeight,
            CreatedAt = now,
            CreatedById = Guid.TryParse(actor.Id, out var actorId) ? actorId : Guid.Empty,
            CreatedByName = actor.DisplayName,
        };
        profile.CurrentVersionId = version.Id;

        var changes = before is null ? CompanyProfileHistory.Created(profile) : CompanyProfileHistory.Changed(before, profile);
        var profileEvent = isNew ? HistoryEvent.Created : HistoryEvent.Changed;
        db.CompanyProfileVersions.Add(version);
        if (isNew)
        {
            db.CompanyProfile.Add(profile);
        }

        db.HistoryEntries.Add(new HistoryEntry
        {
            EntityType = HistoryEntityType.CompanyProfile,
            EntityId = CompanyProfileHistory.EntityId,
            Event = profileEvent,
            OccurredAt = now,
            ActorId = actor.Id,
            ActorName = actor.DisplayName,
            Changes = JsonSerializer.Serialize(changes, HistoryEndpoints.Json),
        });

        try
        {
            // One SaveChanges is one transaction: the profile row, the new version and the history entry, guarded by the rowversion.
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return Preconditions.PreconditionFailed();
        }
        catch (DbUpdateException exception) when (isNew && SqlErrors.IsUniqueViolation(exception))
        {
            // Another first save won the race.
            db.ChangeTracker.Clear();
            return Preconditions.PreconditionFailed();
        }

        loggers.CreateLogger("Kilian.Api.Company").LogInformation("Company profile {Event}", profileEvent);

        context.Response.Headers.ETag = ETags.Format(profile.RowVersion);
        return Results.Ok(CompanyProfileResponse.From(profile, new ChangeStamp(now, actor.DisplayName)));
    }

    private static async Task<IResult> PreviewReceipt(HttpContext context, TimeProvider time, CancellationToken cancellationToken)
    {
        var request = context.Request;
        if (!request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await CompanyProfileValidator.ReadAsync(request, cancellationToken) is not { } read)
        {
            return JsonBody.InvalidBody();
        }

        if (CompanyProfileValidator.Validate(read.Input, read.LogoSent, out var errors) is not { } valid)
        {
            return Results.ValidationProblem(errors);
        }

        // An omitted logo has nothing to show here (nothing is read from the database); the form sends the logo it displays.
        var model = SampleReceipt(valid, time.GetLocalNow());
        var png = PbmPng.ToPng(ReceiptRenderer.Render(model).ToPbm());
        return Results.File(png, "image/png");
    }

    /// <summary>A sale receipt with one sample line and a sample QR code, carrying the company data of the input.</summary>
    private static ReceiptModel SampleReceipt(ValidCompanyProfile company, DateTimeOffset moment)
    {
        var address = new List<string> { company.Street, $"{company.PostalCode} {company.Town}" };
        if (!string.Equals(company.Country, CompanyProfileValidator.Austria, StringComparison.OrdinalIgnoreCase))
        {
            address.Add(company.Country);
        }

        return new ReceiptModel
        {
            Kind = ReceiptKind.Sale,
            Company = new ReceiptCompany
            {
                Name = company.Name,
                AddressLines = address,
                Uid = company.VatId,
                Phone = company.Phone,
                Email = company.Email,
                Website = company.Website,
                HeaderText = company.HeaderText,
                FooterText = company.FooterText,
                LogoPbm = company.LogoPbm,
            },
            RegisterName = "Kassa 1",
            KassenId = "KASSA-1",
            ReceiptNumber = "1",
            Moment = moment,
            Lines =
            [
                new ReceiptLine { Name = "Beispielartikel", Quantity = 1, UnitPrice = 12.00m, DiscountedTotal = 12.00m, TaxRate = 20, TaxMarker = "A" },
            ],
            Total = 12.00m,
            Given = 20.00m,
            Signature = new ReceiptSignature
            {
                QrData = "_R1-AT1_KASSA-1_1_2026-01-01T12:00:00_0,00_0,00_0,00_0,00_0,00_Beispiel_0_Beispiel",
                Caption = "Vorschau",
            },
        };
    }

    private static void Apply(CompanyProfile profile, ValidCompanyProfile valid)
    {
        profile.Name = valid.Name;
        profile.Street = valid.Street;
        profile.PostalCode = valid.PostalCode;
        profile.Town = valid.Town;
        profile.Country = valid.Country;
        profile.VatId = valid.VatId;
        profile.Phone = valid.Phone;
        profile.Email = valid.Email;
        profile.Website = valid.Website;
        profile.HeaderText = valid.HeaderText;
        profile.FooterText = valid.FooterText;

        // Omitted keeps the saved logo, null removes it, a file replaces it.
        if (valid.LogoSent)
        {
            profile.LogoPbm = valid.LogoPbm;
            profile.LogoWidth = (short?)valid.Logo?.Width;
            profile.LogoHeight = (short?)valid.Logo?.Height;
        }
    }

    private static async Task<ChangeStamp?> LastChanged(KilianDbContext db, Guid versionId, CancellationToken cancellationToken)
    {
        var version = await db.CompanyProfileVersions.AsNoTracking()
            .Where(v => v.Id == versionId)
            .Select(v => new { v.CreatedAt, v.CreatedByName })
            .FirstOrDefaultAsync(cancellationToken);
        return version is null ? null : new ChangeStamp(version.CreatedAt, version.CreatedByName);
    }
}
