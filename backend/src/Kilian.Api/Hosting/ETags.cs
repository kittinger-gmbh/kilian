namespace Kilian.Api.Hosting;

public enum IfMatchResult
{
    /// <summary>No header, blank, or <c>*</c> (which would bypass the check): answer 428.</summary>
    Missing,

    /// <summary>Present but not exactly one well-formed strong ETag.</summary>
    Malformed,

    Valid,
}

/// <summary>Strong ETags for SQL Server <c>rowversion</c> values (research R4): the 8 bytes as 16 upper-case hex digits in quotes.</summary>
public static class ETags
{
    private const int RowVersionLength = 8;

    public static string Format(byte[] rowVersion)
    {
        ArgumentNullException.ThrowIfNull(rowVersion);
        if (rowVersion.Length != RowVersionLength)
        {
            throw new ArgumentException("A rowversion is exactly 8 bytes.", nameof(rowVersion));
        }

        return "\"" + Convert.ToHexString(rowVersion) + "\"";
    }

    public static bool TryParse(string? etag, out byte[] rowVersion)
    {
        rowVersion = [];
        if (etag is not { Length: 2 + (RowVersionLength * 2) } || etag[0] != '"' || etag[^1] != '"')
        {
            return false;
        }

        var hex = etag.AsSpan(1, RowVersionLength * 2);
        foreach (var c in hex)
        {
            if (!char.IsAsciiHexDigit(c))
            {
                return false;
            }
        }

        rowVersion = Convert.FromHexString(hex);
        return true;
    }

    public static IfMatchResult ParseIfMatch(string? header, out byte[] rowVersion)
    {
        rowVersion = [];
        if (string.IsNullOrWhiteSpace(header))
        {
            return IfMatchResult.Missing;
        }

        var value = header.Trim();
        if (value == "*")
        {
            return IfMatchResult.Missing;
        }

        return TryParse(value, out rowVersion) ? IfMatchResult.Valid : IfMatchResult.Malformed;
    }
}
