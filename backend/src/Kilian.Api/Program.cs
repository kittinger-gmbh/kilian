using Kilian.Api.Auth;
using Kilian.Api.Hosting;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.Telemetry;
using Kilian.Api.Users;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptions<AuthOptions>().BindConfiguration(AuthOptions.SectionName);
builder.AddKilianTelemetry();
builder.Services.AddKilianAuth();
builder.Services.AddKilianHealth();
builder.Services.AddKilianOpenApi();
builder.Services.AddClientErrorReporting();
var testAuthEnabled = TestAuthExtensions.AddTestAuth(builder.Services, builder.Configuration, builder.Environment.EnvironmentName);

var app = builder.Build();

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
app.MapClientErrors();
if (testAuthEnabled)
{
    app.MapTestAuth();
}

app.MapSpaFallback();

app.Run();

public partial class Program;
