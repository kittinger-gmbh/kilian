using Kilian.Import.Azure;

namespace Kilian.Import.Tests.Support;

/// <summary>
/// An in-memory firewall rule store for the guard tests. Failures are injected per operation; <see cref="OnWrite"/> runs before every
/// create, reset or delete, so a test can check the state of the world at that moment (for example that the snapshot exists).
/// </summary>
public sealed class FakeFirewallRuleStore : IFirewallRuleStore
{
    private readonly Dictionary<string, FirewallRule> _rules = new(StringComparer.Ordinal);

    /// <summary>The rules currently on the server.</summary>
    public IReadOnlyList<FirewallRule> Rules => _rules.Values.OrderBy(rule => rule.Name, StringComparer.Ordinal).ToList();

    /// <summary>When set, <see cref="ListAsync"/> throws it.</summary>
    public Exception? ListFailure { get; set; }

    /// <summary>When set, <see cref="CreateOrUpdateAsync"/> throws it.</summary>
    public Exception? CreateFailure { get; set; }

    /// <summary>When set, <see cref="DeleteAsync"/> and <see cref="CreateOrUpdateAsync"/> of an existing rule throw it.</summary>
    public Exception? WriteFailure { get; set; }

    /// <summary>Called before every write (create, reset, delete).</summary>
    public Action<string>? OnWrite { get; set; }

    /// <summary>Adds a rule to the server without going through the guard.</summary>
    public FakeFirewallRuleStore With(string name, string startIp, string endIp)
    {
        _rules[name] = new FirewallRule(name, startIp, endIp);
        return this;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<FirewallRule>> ListAsync(CancellationToken cancellationToken)
    {
        if (ListFailure is not null)
        {
            throw ListFailure;
        }

        return Task.FromResult<IReadOnlyList<FirewallRule>>(Rules);
    }

    /// <inheritdoc />
    public Task CreateOrUpdateAsync(FirewallRule rule, CancellationToken cancellationToken)
    {
        OnWrite?.Invoke(rule.Name);
        if (_rules.ContainsKey(rule.Name) && WriteFailure is not null)
        {
            throw WriteFailure;
        }

        if (!_rules.ContainsKey(rule.Name) && CreateFailure is not null)
        {
            throw CreateFailure;
        }

        _rules[rule.Name] = rule;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task DeleteAsync(string name, CancellationToken cancellationToken)
    {
        OnWrite?.Invoke(name);
        if (WriteFailure is not null)
        {
            throw WriteFailure;
        }

        _rules.Remove(name);
        return Task.CompletedTask;
    }
}
