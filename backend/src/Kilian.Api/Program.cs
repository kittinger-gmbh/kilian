using Kilian.Api.Articles;
using Kilian.Api.Auth;
using Kilian.Api.Categories;
using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.Labels;
using Kilian.Api.MovementReasons;
using Kilian.Api.ProceedsAccounts;
using Kilian.Api.Stock;
using Kilian.Api.StockLocations;
using Kilian.Api.TaxRates;
using Kilian.Api.Telemetry;
using Kilian.Api.Users;
using Kilian.Api.Vendors;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptions<AuthOptions>().BindConfiguration(AuthOptions.SectionName);
builder.AddKilianTelemetry();
builder.Services.AddKilianAuth();
builder.Services.AddKilianHealth();
builder.Services.AddKilianData();
builder.Services.AddKilianOpenApi();
builder.Services.AddClientErrorReporting();
var testAuthEnabled = TestAuthExtensions.AddTestAuth(builder.Services, builder.Configuration, builder.Environment.EnvironmentName);
builder.Services.AddLabelPrintingOptions(testAuthEnabled);
builder.Services.AddLabelPrinting();

var app = builder.Build();

// Fail fast: if migration throws, the process exits and the previous revision keeps serving.
await app.Services.MigrateKilianDataAsync();

if (!app.Services.GetRequiredService<IOptions<AuthOptions>>().Value.TryValidate(out var authError))
{
    // Not fatal: /health/ready reports 503 so the platform keeps traffic away.
    app.Logger.LogError("Invalid auth configuration: {Error}", authError);
}

app.UseSecurityHeaders();
app.UseSpaStaticFiles();
app.UseReservedPathNotFound();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseRequestBodyLimit();
app.UseUserLogScope();

app.MapAppConfig(testAuthEnabled);
app.MapKilianHealth();
app.MapMe();
app.MapVendors();
app.MapTaxRates();
app.MapProceedsAccounts();
app.MapCategories();
app.MapArticles();
app.MapStockLocations();
app.MapMovementReasons();
app.MapStockMovements();
app.MapLabelPrinting();
app.MapLabelConnector();
app.MapClientErrors();
if (testAuthEnabled)
{
    app.MapTestAuth();
}

app.MapSpaFallback();

app.Run();

public partial class Program;
