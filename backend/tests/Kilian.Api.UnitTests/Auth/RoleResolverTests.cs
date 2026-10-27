using Kilian.Api.Auth;
using Microsoft.Extensions.Logging;

namespace Kilian.Api.UnitTests.Auth;

public sealed class RoleResolverTests
{
    [Fact]
    public void BothRoles_ResolvesAdminAndLogsWarning()
    {
        var logger = new CapturingLogger();

        var role = RoleResolver.Resolve(["User", "Admin"], logger);

        Assert.Equal(Roles.Admin, role);
        Assert.Contains(LogLevel.Warning, logger.Levels);
    }

    [Fact]
    public void SingleRole_IsReturnedWithoutWarning()
    {
        var logger = new CapturingLogger();

        Assert.Equal(Roles.User, RoleResolver.Resolve(["User"], logger));
        Assert.Equal(Roles.Admin, RoleResolver.Resolve(["Admin"], logger));
        Assert.Empty(logger.Levels);
    }

    [Fact]
    public void UnknownValues_AreIgnored()
    {
        Assert.Null(RoleResolver.Resolve(["Superuser", "admin"], new CapturingLogger()));
        Assert.Equal(Roles.User, RoleResolver.Resolve(["Superuser", "User"], new CapturingLogger()));
    }

    [Fact]
    public void EmptyRoles_ResolveToNull() =>
        Assert.Null(RoleResolver.Resolve([], new CapturingLogger()));

    private sealed class CapturingLogger : ILogger
    {
        public List<LogLevel> Levels { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Levels.Add(logLevel);
    }
}
