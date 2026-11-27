using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Kilian.LabelConnector;

/// <summary>Per-printer service naming, the <c>--config</c> file and the printer id in every log entry (T043; research R9).</summary>
public sealed class ConnectorHostTests : IDisposable
{
    private const string PrinterId = "0193a6c2-7e00-7000-8000-00000000abcd";

    private readonly string _folder = Directory.CreateTempSubdirectory("kilian-connector-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string WriteConfig(string name, string json)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, json);
        return path;
    }

    private static ConnectorOptions Bind(IConfiguration configuration) =>
        configuration.GetSection(ConnectorOptions.SectionName).Get<ConnectorOptions>()!;

    [Fact]
    public void The_service_name_carries_the_printer_id_without_dashes()
    {
        var expected = $"KilianPrinter_{Guid.Parse(PrinterId):N}";
        Assert.DoesNotContain('-', expected);
        Assert.Equal(expected, ConnectorNames.ServiceName(PrinterId));
        Assert.Equal(expected, ConnectorNames.ServiceName(PrinterId.ToUpperInvariant()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("<printer id>")]
    public void A_missing_or_invalid_printer_id_gives_a_name_that_never_collides(string? printerId) =>
        Assert.Equal("KilianPrinter_unconfigured", ConnectorNames.ServiceName(printerId));

    [Fact]
    public void The_event_log_source_is_shared_by_all_installations() =>
        Assert.Equal("KILIAN Label Connector", ConnectorNames.EventLogSource);

    [Fact]
    public void Config_path_is_read_from_the_arguments()
    {
        Assert.Equal(@"C:\ProgramData\KILIAN\Printers\x\appsettings.json", ConnectorConfiguration.ConfigPath(["--config", @"C:\ProgramData\KILIAN\Printers\x\appsettings.json"]));
        Assert.Null(ConnectorConfiguration.ConfigPath([]));
        Assert.Null(ConnectorConfiguration.ConfigPath(["--file", "job.json"]));
    }

    [Fact]
    public void A_config_argument_without_a_value_is_refused()
    {
        Assert.Throws<ArgumentException>(() => ConnectorConfiguration.ConfigPath(["--config"]));
    }

    [Fact]
    public void The_config_file_wins_over_the_defaults()
    {
        var defaults = WriteConfig("appsettings.json", """{"Connector":{"KilianBaseUrl":"<base url>","PrinterId":"<printer id>","PrinterName":"<queue>"},"Printer":{"Model":"LW450","Dpi":300}}""");
        var own = WriteConfig("printer.json", $$$"""{"Connector":{"KilianBaseUrl":"https://kilian.example.at","PrinterId":"{{{PrinterId}}}","PrinterName":"DYMO LabelWriter 450"},"Printer":{"DotTab":3}}""");
        var configuration = new ConfigurationBuilder().AddJsonFile(defaults);

        ConnectorConfiguration.Apply(configuration, ["--config", own]);

        var built = configuration.Build();
        var options = Bind(built);
        Assert.Equal(PrinterId, options.PrinterId);
        Assert.Equal("https://kilian.example.at", options.KilianBaseUrl);
        Assert.Equal("DYMO LabelWriter 450", options.PrinterName);

        // A key only the defaults set is kept, a key only the file sets is added.
        Assert.Equal("300", built["Printer:Dpi"]);
        Assert.Equal("3", built["Printer:DotTab"]);
    }

    [Fact]
    public void A_relative_config_path_is_resolved_against_the_working_directory()
    {
        var own = WriteConfig("relative.json", $$$"""{"Connector":{"PrinterId":"{{{PrinterId}}}"}}""");
        var previous = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(_folder);
        try
        {
            var configuration = new ConfigurationBuilder();

            ConnectorConfiguration.Apply(configuration, ["--config", "relative.json"]);

            Assert.Equal(PrinterId, Bind(configuration.Build()).PrinterId);
        }
        finally
        {
            Directory.SetCurrentDirectory(previous);
        }
    }

    [Fact]
    public void Without_config_the_defaults_stay_as_they_are()
    {
        var defaults = WriteConfig("appsettings.json", """{"Connector":{"PrinterName":"DYMO"}}""");
        var configuration = new ConfigurationBuilder().AddJsonFile(defaults);

        ConnectorConfiguration.Apply(configuration, []);

        Assert.Equal("DYMO", Bind(configuration.Build()).PrinterName);
    }

    [Fact]
    public void A_missing_config_file_is_an_error_and_names_the_path()
    {
        var path = Path.Combine(_folder, "nope.json");

        var exception = Assert.Throws<FileNotFoundException>(() => ConnectorConfiguration.Apply(new ConfigurationBuilder(), ["--config", path]));

        Assert.Contains(path, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_log_entry_names_the_printer()
    {
        var inner = new RecordingProvider();
        using var provider = new PrinterScopedLoggerProvider(inner, PrinterId);
        var logger = provider.CreateLogger("Kilian.LabelConnector.Test");

        logger.LogInformation("State report sent: {Status}.", "Ready");
        logger.LogError(new InvalidOperationException("boom"), "Failed");

        Assert.Equal(
            [
                (LogLevel.Information, $"[Drucker {PrinterId}] State report sent: Ready."),
                (LogLevel.Error, $"[Drucker {PrinterId}] Failed"),
            ],
            inner.Entries);
    }

    [Fact]
    public void The_scoped_logger_passes_the_level_filter_through()
    {
        using var provider = new PrinterScopedLoggerProvider(new RecordingProvider { MinimumLevel = LogLevel.Warning }, PrinterId);
        var logger = provider.CreateLogger("x");

        Assert.False(logger.IsEnabled(LogLevel.Information));
        Assert.True(logger.IsEnabled(LogLevel.Warning));
    }

    private sealed class RecordingProvider : ILoggerProvider
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public LogLevel MinimumLevel { get; set; } = LogLevel.Trace;

        public ILogger CreateLogger(string categoryName) => new RecordingLogger(this);

        public void Dispose()
        {
        }

        private sealed class RecordingLogger(RecordingProvider owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel >= owner.MinimumLevel;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                owner.Entries.Add((logLevel, formatter(state, exception)));
        }
    }
}
