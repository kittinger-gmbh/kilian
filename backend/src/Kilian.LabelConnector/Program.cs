using Kilian.LabelConnector;

var builder = Host.CreateApplicationBuilder(args);

if (OperatingSystem.IsWindows())
{
    builder.Services.AddWindowsService();
}

builder.Services.AddHostedService<Worker>();

var host = builder.Build();
host.Run();
