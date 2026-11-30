namespace Kilian.Import.Azure;

/// <summary>
/// A firewall rule of an Azure SQL server: an IPv4 or IPv6 range identified by its name (FR-020b).
/// </summary>
/// <param name="Name">The rule name, unique per server.</param>
/// <param name="StartIp">The first address of the range.</param>
/// <param name="EndIp">The last address of the range (equal to <paramref name="StartIp"/> for one address).</param>
public sealed record FirewallRule(string Name, string StartIp, string EndIp);

/// <summary>
/// The firewall rules of one Azure SQL server. Implemented by <see cref="ArmFirewallRuleStore"/> for Azure Resource Manager and by
/// in-memory fakes in tests. A refused call surfaces as an exception (for example <c>Azure.RequestFailedException</c> with status 403).
/// </summary>
public interface IFirewallRuleStore
{
    /// <summary>Lists every firewall rule of the server.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    Task<IReadOnlyList<FirewallRule>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Creates the rule, or replaces the range of the rule with the same name.</summary>
    /// <param name="rule">The rule to create or reset.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    Task CreateOrUpdateAsync(FirewallRule rule, CancellationToken cancellationToken);

    /// <summary>Deletes the rule with the given name.</summary>
    /// <param name="name">The rule name.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    Task DeleteAsync(string name, CancellationToken cancellationToken);
}
