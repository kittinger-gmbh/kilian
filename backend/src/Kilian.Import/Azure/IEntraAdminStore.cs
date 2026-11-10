namespace Kilian.Import.Azure;

/// <summary>A Microsoft Entra administrator of an Azure SQL server.</summary>
/// <param name="Login">The user principal name (or group name) shown as the administrator.</param>
/// <param name="Sid">The object id of the user or group.</param>
/// <param name="TenantId">The tenant of the administrator.</param>
public sealed record EntraAdmin(string Login, Guid Sid, Guid TenantId);

/// <summary>
/// The Entra administrator of one Azure SQL server. Implemented by <see cref="ArmEntraAdminStore"/> for Azure Resource Manager and by
/// in-memory fakes in tests. A refused call surfaces as an exception (for example <c>Azure.RequestFailedException</c> with status 403).
/// </summary>
public interface IEntraAdminStore
{
    /// <summary>Gives the current administrator, or null when the server has none.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    Task<EntraAdmin?> GetAsync(CancellationToken cancellationToken);

    /// <summary>Sets the administrator, replacing the current one.</summary>
    /// <param name="admin">The new administrator.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    Task SetAsync(EntraAdmin admin, CancellationToken cancellationToken);

    /// <summary>Removes the administrator; no error when there is none.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    Task DeleteAsync(CancellationToken cancellationToken);
}
