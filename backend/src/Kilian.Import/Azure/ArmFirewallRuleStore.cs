using Azure;
using Azure.Core;
using Azure.ResourceManager;
using Azure.ResourceManager.Sql;

namespace Kilian.Import.Azure;

/// <summary>
/// The firewall rules of an Azure SQL server through Azure Resource Manager (<c>Microsoft.Sql/servers/firewallRules</c>). Refused calls
/// surface as <see cref="RequestFailedException"/> (403).
/// </summary>
public sealed class ArmFirewallRuleStore : IFirewallRuleStore
{
    private readonly SqlServerResource _server;

    /// <summary>Creates the store for one server.</summary>
    /// <param name="credential">The signed-in credential (see <see cref="AzureSignIn.CreateCredential"/>).</param>
    /// <param name="serverResourceId">The ARM id of the server (<c>--azure-sql-server</c>).</param>
    public ArmFirewallRuleStore(TokenCredential credential, string serverResourceId)
    {
        var client = AzureSignIn.CreateArmClient(credential);
        _server = client.GetSqlServerResource(new ResourceIdentifier(serverResourceId));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<FirewallRule>> ListAsync(CancellationToken cancellationToken)
    {
        var rules = new List<FirewallRule>();
        await foreach (var rule in _server.GetSqlFirewallRules().GetAllAsync(cancellationToken))
        {
            rules.Add(new FirewallRule(rule.Data.Name, rule.Data.StartIPAddress, rule.Data.EndIPAddress));
        }

        return rules;
    }

    /// <inheritdoc />
    public async Task CreateOrUpdateAsync(FirewallRule rule, CancellationToken cancellationToken)
    {
        var data = new SqlFirewallRuleData
        {
            StartIPAddress = rule.StartIp,
            EndIPAddress = rule.EndIp,
        };
        await _server.GetSqlFirewallRules().CreateOrUpdateAsync(WaitUntil.Completed, rule.Name, data, cancellationToken);
    }

    /// <inheritdoc />
    public async Task DeleteAsync(string name, CancellationToken cancellationToken)
    {
        var existing = await _server.GetSqlFirewallRules().GetAsync(name, cancellationToken);
        await existing.Value.DeleteAsync(WaitUntil.Completed, cancellationToken);
    }
}
