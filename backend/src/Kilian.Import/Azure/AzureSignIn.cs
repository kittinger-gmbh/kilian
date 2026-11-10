using Azure.Core;
using Azure.Identity;
using Azure.ResourceManager;
using Microsoft.Data.SqlClient;

namespace Kilian.Import.Azure;

/// <summary>
/// The one sign-in of an Azure run (research R3, FR-020a): a device code credential that works inside the container. The same
/// credential provides the SQL token (<see cref="ConfigureSql"/>) and the Azure Resource Manager client (<see cref="CreateArmClient"/>).
/// </summary>
public static class AzureSignIn
{
    /// <summary>The token scope of Azure SQL Database.</summary>
    public const string SqlScope = "https://database.windows.net/.default";

    /// <summary>The German device code instruction, printed once.</summary>
    /// <param name="url">The verification address.</param>
    /// <param name="code">The one-time code.</param>
    public static string DeviceCodeMessage(string url, string code) => $"Melde dich unter {url} mit dem Code {code} an";

    /// <summary>Creates the device code credential; the instruction is written to <paramref name="console"/> when the code is issued.</summary>
    /// <param name="console">Receives the instruction.</param>
    public static DeviceCodeCredential CreateCredential(TextWriter console) => new(new DeviceCodeCredentialOptions
    {
        DeviceCodeCallback = (information, _) =>
        {
            console.WriteLine(DeviceCodeMessage(information.VerificationUri.ToString(), information.UserCode));
            return Task.CompletedTask;
        },
    });

    /// <summary>
    /// Makes the connection authenticate with the token of <paramref name="credential"/>. The connection string must carry no
    /// credentials (see <see cref="CredentialRefusal"/>).
    /// </summary>
    /// <param name="connection">The connection to the target.</param>
    /// <param name="credential">The signed-in credential.</param>
    public static void ConfigureSql(SqlConnection connection, TokenCredential credential)
    {
        connection.AccessTokenCallback = async (_, cancellationToken) =>
        {
            var token = await credential.GetTokenAsync(new TokenRequestContext([SqlScope]), cancellationToken);
            return new SqlAuthenticationToken(token.Token, token.ExpiresOn);
        };
    }

    /// <summary>
    /// Gives the signed-in user (login, object id, tenant) from the claims of the SQL token, or null when the token carries no usable
    /// identity (for example a service principal without a user principal name).
    /// </summary>
    /// <param name="credential">The signed-in credential.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public static async Task<EntraAdmin?> GetSignedInUserAsync(TokenCredential credential, CancellationToken cancellationToken)
    {
        var token = await credential.GetTokenAsync(new TokenRequestContext([SqlScope]), cancellationToken);
        return EntraIdentity.FromToken(token.Token);
    }

    /// <summary>Creates the Azure Resource Manager client for the firewall rules.</summary>
    /// <param name="credential">The signed-in credential.</param>
    public static ArmClient CreateArmClient(TokenCredential credential) => new(credential);

    /// <summary>
    /// With <c>--azure-sql-server</c> the target connection string must not carry credentials: the token of the sign-in is used
    /// (FR-007). Returns the German refusal, or null when the string is acceptable. The string is never echoed.
    /// </summary>
    /// <param name="connectionString">The target connection string.</param>
    public static string? CredentialRefusal(string connectionString)
    {
        SqlConnectionStringBuilder builder;
        try
        {
            builder = new SqlConnectionStringBuilder(connectionString);
        }
        catch (ArgumentException)
        {
            // The exception text may echo the string; it is dropped on purpose.
            return "Die Verbindungszeichenfolge des Ziels ist nicht lesbar. Mit --azure-sql-server gehört sie ohne Anmeldedaten in KILIAN_IMPORT_TARGET.";
        }

        // ContainsKey is true for every known keyword, so the values are checked.
        return !string.IsNullOrEmpty(builder.Password)
            || !string.IsNullOrEmpty(builder.UserID)
            || builder.Authentication != SqlAuthenticationMethod.NotSpecified
            ? "Die Verbindungszeichenfolge des Ziels enthält Anmeldedaten (Password, User ID oder Authentication). Mit --azure-sql-server meldet sich das Werkzeug an; die Zeichenfolge darf keine Anmeldedaten enthalten."
            : null;
    }
}
