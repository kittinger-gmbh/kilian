using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Kilian.LabelConnector;

/// <summary>Naming of one installation (research R9): one Windows service per printer, one shared Event Log source.</summary>
public static class ConnectorNames
{
    /// <summary>The shared Event Log source of every installation.</summary>
    public const string EventLogSource = "KILIAN Label Connector";

    /// <summary>The service name <c>KilianPrinter_&lt;printerId:N&gt;</c>; a missing or invalid id gives <c>KilianPrinter_unconfigured</c> (the validator then stops the start).</summary>
    public static string ServiceName(string? printerId) =>
        $"KilianPrinter_{(Guid.TryParse(printerId, out var id) ? id.ToString("N") : "unconfigured")}";
}

/// <summary>Where the configuration of an installation comes from (<c>--config &lt;path&gt;</c>, research R9).</summary>
public static class ConnectorConfiguration
{
    /// <summary>The value of <c>--config</c>, <c>null</c> when the argument is absent. Throws <see cref="ArgumentException"/> when it has no value.</summary>
    public static string? ConfigPath(string[] args)
    {
        var index = Array.IndexOf(args, "--config");
        if (index < 0)
        {
            return null;
        }

        return index + 1 < args.Length && !string.IsNullOrWhiteSpace(args[index + 1])
            ? args[index + 1]
            : throw new ArgumentException("Usage: Kilian.LabelConnector --config <path to appsettings.json>");
    }

    /// <summary>
    /// Adds the file of <c>--config</c> on top of the defaults (so its values win). A file that does not exist is an error: the service must not
    /// start with the placeholders of the shared <c>appsettings.json</c>. Without <c>--config</c> nothing changes (console mode as in 006).
    /// </summary>
    public static void Apply(IConfigurationBuilder configuration, string[] args)
    {
        if (ConfigPath(args) is not { } path)
        {
            return;
        }

        var full = Path.GetFullPath(path);
        if (!File.Exists(full))
        {
            throw new FileNotFoundException($"The configuration file given with --config does not exist: {full}", full);
        }

        configuration.AddJsonFile(new Microsoft.Extensions.FileProviders.PhysicalFileProvider(Path.GetDirectoryName(full)!), Path.GetFileName(full), optional: false, reloadOnChange: false);
    }
}

/// <summary>
/// Wraps a logger provider so every entry names the printer (<c>[Drucker &lt;id&gt;] …</c>): several installations write to the same Event Log
/// source (research R9, contracts/connector.md, "Logs").
/// </summary>
public sealed class PrinterScopedLoggerProvider(ILoggerProvider inner, string printerId, string label = "Drucker") : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new PrefixedLogger(inner.CreateLogger(categoryName), $"[{label} {printerId}] ");

    public void Dispose() => inner.Dispose();

    private sealed class PrefixedLogger(ILogger inner, string prefix) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => inner.BeginScope(state);

        public bool IsEnabled(LogLevel logLevel) => inner.IsEnabled(logLevel);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            inner.Log(logLevel, eventId, state, exception, (s, e) => prefix + formatter(s, e));
    }
}
