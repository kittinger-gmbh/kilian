using Kilian.Api.Articles;
using Kilian.Api.Auth;
using Kilian.Api.CardTerminals;
using Kilian.Api.Categories;
using Kilian.Api.Company;
using Kilian.Api.Customers;
using Kilian.Api.Data;
using Kilian.Api.DiscountLevels;
using Kilian.Api.Fiscal;
using Kilian.Api.Hosting;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.Inventory;
using Kilian.Api.Labels;
using Kilian.Api.Maintenance;
using Kilian.Api.MovementReasons;
using Kilian.Api.Pos;
using Kilian.Api.Printers;
using Kilian.Api.ProceedsAccounts;
using Kilian.Api.Registers;
using Kilian.Api.Stock;
using Kilian.Api.StockLocations;
using Kilian.Api.SumUp;
using Kilian.Api.TaxRates;
using Kilian.Api.Telemetry;
using Kilian.Api.Users;
using Kilian.Api.Vendors;
using Microsoft.Extensions.Options;

// A scheduled job (Container Apps Job, feature 015 R1) runs on a plain host: no web host, no migrations.
if (MaintenanceJob.IsRequested(args))
{
    return await MaintenanceJob.RunAsync(args);
}

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptions<AuthOptions>().BindConfiguration(AuthOptions.SectionName);
builder.AddKilianTelemetry();
builder.Services.AddKilianAuth();
builder.Services.AddKilianHealth();
builder.Services.AddKilianData();
builder.Services.AddOptions<ShopOptions>().BindConfiguration(ShopOptions.SectionName);
builder.Services.AddSingleton<ShopClock>();
builder.Services.AddKilianOpenApi();
builder.Services.AddClientErrorReporting();
var testAuthEnabled = TestAuthExtensions.AddTestAuth(builder.Services, builder.Configuration, builder.Environment.EnvironmentName);
builder.Services.AddLabelPrintingOptions(testAuthEnabled);
builder.Services.AddLabelPrinting();
builder.Services.AddPrinters(testAuthEnabled);
builder.Services.AddCardPayments(testAuthEnabled);
builder.Services.AddFiscal(fakeCloud: testAuthEnabled);

var app = builder.Build();

// Fail fast: an unknown Shop:TimeZone stops the application at start.
_ = app.Services.GetRequiredService<ShopClock>();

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
app.MapDiscountLevels();
app.MapCustomers();
app.MapCompanyProfile();
app.MapTaxRates();
app.MapProceedsAccounts();
app.MapCategories();
app.MapArticles();
app.MapStockLocations();
app.MapRegisters();
app.MapPos();
app.MapMovementReasons();
app.MapStockMovements();
app.MapLabelPrinting();
app.MapPrinters();
app.MapCardTerminals();
app.MapPrinterConnector();
app.MapFiscal();
app.MapInventoryRuns();
app.MapInventoryEntries();
app.MapClientErrors();
if (testAuthEnabled)
{
    app.MapTestAuth();
}

app.MapSpaFallback();

app.Run();
return 0;

public partial class Program;
