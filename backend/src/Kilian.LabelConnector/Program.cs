using Kilian.LabelConnector;
using Microsoft.Extensions.Options;

// Run from a service, the content root is the folder of the exe (AddWindowsService); from a console it is set here so that
// appsettings.json next to the exe is found regardless of the working directory.
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory,
});

// --config <path>: the installation's own appsettings.json (C:\ProgramData\KILIAN\Printers\<id>\appsettings.json), on top of the defaults.
ConnectorConfiguration.Apply(builder.Configuration, args);

var fileIndex = Array.IndexOf(args, "--file");
if (fileIndex >= 0)
{
    return RunFileMode(builder, args, fileIndex);
}

builder.Services.AddOptions<ConnectorOptions>().BindConfiguration(ConnectorOptions.SectionName).ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<ConnectorOptions>, ConnectorOptionsValidator>();
builder.Services.AddOptions<PrinterProfile>().BindConfiguration("Printer").ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<PrinterProfile>, PrinterProfileValidator>();

if (!OperatingSystem.IsWindows())
{
    Console.Error.WriteLine("The KILIAN Label Connector runs on Windows only. Use --file on Windows to print a saved document.");
    return 1;
}

WindowsHost.Configure(builder);

builder.Build().Run();
return 0;

static int RunFileMode(HostApplicationBuilder builder, string[] args, int fileIndex)
{
    if (fileIndex + 1 >= args.Length)
    {
        Console.Error.WriteLine("Usage: Kilian.LabelConnector --file <document.json>");
        return 2;
    }

    if (!OperatingSystem.IsWindows())
    {
        Console.Error.WriteLine("--file writes to a Windows print queue and runs on Windows only.");
        return 1;
    }

    var profile = builder.Configuration.GetSection("Printer").Get<PrinterProfile>() ?? new PrinterProfile();
    var printerName = builder.Configuration[$"{ConnectorOptions.SectionName}:PrinterName"];
    var failures = new PrinterProfileValidator().Validate(null, profile).Failures?.ToList() ?? [];
    if (string.IsNullOrWhiteSpace(printerName))
    {
        failures.Add("Connector:PrinterName must name the print queue.");
    }

    if (failures.Count > 0)
    {
        failures.ForEach(Console.Error.WriteLine);
        return 1;
    }

    return ConsoleFileMode.Run(args[fileIndex + 1], profile, WindowsHost.CreatePrinter(printerName!), Console.Out);
}
