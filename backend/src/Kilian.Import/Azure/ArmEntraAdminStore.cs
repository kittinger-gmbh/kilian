using Azure;
using Azure.Core;
using Azure.ResourceManager.Sql;
using Azure.ResourceManager.Sql.Models;

namespace Kilian.Import.Azure;

/// <summary>
/// The Entra administrator of an Azure SQL server through Azure Resource Manager (<c>Microsoft.Sql/servers/administrators</c>, name
/// <c>ActiveDirectory</c>). Refused calls surface as <see cref="RequestFailedException"/> (403).
/// </summary>
public sealed class ArmEntraAdminStore : IEntraAdminStore
{
    private readonly SqlServerResource _server;

    /// <summary>Creates the store for one server.</summary>
    /// <param name="credential">The signed-in credential (see <see cref="AzureSignIn.CreateCredential"/>).</param>
    /// <param name="serverResourceId">The ARM id of the server (<c>--azure-sql-server</c>).</param>
    public ArmEntraAdminStore(TokenCredential credential, string serverResourceId)
    {
        var client = AzureSignIn.CreateArmClient(credential);
        _server = client.GetSqlServerResource(new ResourceIdentifier(serverResourceId));
    }

    /// <inheritdoc />
    public async Task<EntraAdmin?> GetAsync(CancellationToken cancellationToken)
    {
        try
        {
            var response = await _server.GetSqlServerAzureADAdministratorAsync(SqlAdministratorName.ActiveDirectory, cancellationToken);
            var data = response.Value.Data;
            if (string.IsNullOrEmpty(data.Login) || data.Sid is null)
            {
                return null;
            }

            return new EntraAdmin(data.Login, data.Sid.Value, data.TenantId ?? Guid.Empty);
        }
        catch (RequestFailedException exception) when (exception.Status == 404)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public async Task SetAsync(EntraAdmin admin, CancellationToken cancellationToken)
    {
        var data = new SqlServerAzureADAdministratorData
        {
            AdministratorType = SqlAdministratorType.ActiveDirectory,
            Login = admin.Login,
            Sid = admin.Sid,
            TenantId = admin.TenantId,
        };
        await _server.GetSqlServerAzureADAdministrators()
            .CreateOrUpdateAsync(WaitUntil.Completed, SqlAdministratorName.ActiveDirectory, data, cancellationToken);
    }

    /// <inheritdoc />
    public async Task DeleteAsync(CancellationToken cancellationToken)
    {
        try
        {
            var administrator = await _server.GetSqlServerAzureADAdministratorAsync(SqlAdministratorName.ActiveDirectory, cancellationToken);
            await administrator.Value.DeleteAsync(WaitUntil.Completed, cancellationToken);
        }
        catch (RequestFailedException exception) when (exception.Status == 404)
        {
            // Already gone.
        }
    }
}
