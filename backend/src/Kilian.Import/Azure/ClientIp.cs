using System.Net;
using System.Text.RegularExpressions;

namespace Kilian.Import.Azure;

/// <summary>The client IP for the temporary firewall rule (contracts/cli.md, <c>--client-ip</c>).</summary>
public static partial class ClientIp
{
    /// <summary>The German exit-code 2 message when no address is known.</summary>
    public const string MissingMessage =
        "Die IP-Adresse dieses Rechners ist unbekannt. Geben Sie sie mit --client-ip an (Firewall-Regel für den Zugriff).";

    /// <summary>
    /// The option wins. Otherwise the address is parsed from the message of SQL error 40615 ("Client with IP address '…' is not allowed …").
    /// Null when neither gives an address; the caller then ends the run with exit code 2 and <see cref="MissingMessage"/>.
    /// </summary>
    /// <param name="option">The value of <c>--client-ip</c>, if given.</param>
    /// <param name="sqlErrorMessage">The message of the SQL error 40615, if one occurred.</param>
    public static IPAddress? Resolve(string? option, string? sqlErrorMessage)
    {
        if (!string.IsNullOrWhiteSpace(option))
        {
            return IPAddress.TryParse(option.Trim(), out var given) ? given : null;
        }

        var match = sqlErrorMessage is null ? null : AddressInMessage().Match(sqlErrorMessage);
        return match is { Success: true } && IPAddress.TryParse(match.Groups[1].Value, out var detected) ? detected : null;
    }

    [GeneratedRegex(@"Client with IP address '([^']+)'", RegexOptions.IgnoreCase)]
    private static partial Regex AddressInMessage();
}
