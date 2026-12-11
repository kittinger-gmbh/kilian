using System.Globalization;
using Kilian.Api.Articles;
using Kilian.Api.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Customers;

/// <summary>
/// Customer card numbers (research R4): EAN-13 = <see cref="Prefix"/> + five-digit scrambled body + GS1 check digit. The body is a keyed
/// Feistel permutation of a counter from the sequence <c>CustomerCardCounter</c> (not <c>CustomerCardNumbers</c>: a sequence and a table share one name space in SQL Server), so consecutive cards look unrelated. The constants are
/// pinned by unit tests and MUST never change once a card is issued.
/// </summary>
public static class CustomerCards
{
    /// <summary>The confirmed card range (maintainer decision, 2026-12-11).</summary>
    public const string Prefix = "2147391";

    /// <summary>The largest counter and body: five digits.</summary>
    public const int MaxCounter = 99_999;

    /// <summary>SQL Server error: the sequence has reached its maximum value and does not cycle.</summary>
    private const int SequenceExhausted = 11728;

    // 17 bits = a 9-bit left half and an 8-bit right half; the rounds update the halves alternately (each round is its own inverse).
    private const int RightBits = 8;
    private const int RightMask = (1 << RightBits) - 1;
    private const int LeftMask = (1 << 9) - 1;

    private static readonly uint[] RoundConstants = [0x3C6EF372, 0xA54FF53A, 0x510E527F, 0x9B05688C];

    /// <summary>Scrambles a counter 0…99 999 into a body 0…99 999 (a bijection by cycle walking over a 17-bit permutation).</summary>
    public static int Scramble(int counter)
    {
        if (counter is < 0 or > MaxCounter)
        {
            throw new ArgumentOutOfRangeException(nameof(counter), counter, "A counter is 0 to 99999.");
        }

        var value = Permute(counter);
        while (value > MaxCounter)
        {
            value = Permute(value);
        }

        return value;
    }

    /// <summary>The EAN-13 card number for a counter 0…99 999: prefix, scrambled body and check digit.</summary>
    public static string Format(int counter)
    {
        var body = Prefix + Scramble(counter).ToString("D5", CultureInfo.InvariantCulture);
        return body + Ean.CheckDigit(body).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Validates a typed card number: spaces and hyphens are removed; the result is the 13-digit EAN, or the error code
    /// (<c>invalidFormat</c>, <c>invalidCheckDigit</c>, <c>outsideCustomerRange</c>).
    /// </summary>
    public static CustomerCardResult Validate(string input)
    {
        var normalised = Ean.Normalise(input);
        if (normalised.Error is not null)
        {
            // A card number is always 13 digits; any other length is just a malformed number.
            return new CustomerCardResult(null, normalised.Error == "invalidLength" ? "invalidFormat" : normalised.Error);
        }

        var ean = normalised.Ean!;
        return IsCustomerNumber(ean)
            ? new CustomerCardResult(ean, null)
            : new CustomerCardResult(null, "outsideCustomerRange");
    }

    /// <summary>True for a normalised 13-digit EAN in the customer range (prefix <see cref="Prefix"/>). Article EANs must never be in it (FR-016).</summary>
    public static bool IsCustomerNumber(string ean) => ean.Length == 13 && ean.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>
    /// The next free generated card number, or <c>null</c> when the sequence is exhausted. A number already in
    /// <c>CustomerCardNumbers</c> (a pre-printed card was entered with it, or it was issued before) is skipped. Runs in the current transaction.
    /// </summary>
    public static async Task<string?> NextAsync(KilianDbContext db, CancellationToken cancellationToken)
    {
        while (true)
        {
            int counter;
            try
            {
                // Enumerated as it is: SingleAsync would wrap the statement in a subquery, where NEXT VALUE FOR is not allowed.
                counter = (await db.Database.SqlQueryRaw<int>("SELECT NEXT VALUE FOR CustomerCardCounter AS [Value]").ToListAsync(cancellationToken)).Single();
            }
            catch (SqlException exception) when (exception.Number == SequenceExhausted)
            {
                return null;
            }

            var ean = Format(counter);
            if (!await db.CustomerCardNumbers.AsNoTracking().AnyAsync(c => c.Ean == ean, cancellationToken))
            {
                return ean;
            }
        }
    }

    private static int Permute(int value)
    {
        var left = value >> RightBits;
        var right = value & RightMask;
        for (var round = 0; round < RoundConstants.Length; round++)
        {
            if (round % 2 == 0)
            {
                left ^= (int)(Hash((uint)right, RoundConstants[round]) & LeftMask);
            }
            else
            {
                right ^= (int)(Hash((uint)left, RoundConstants[round]) & RightMask);
            }
        }

        return (left << RightBits) | right;
    }

    private static uint Hash(uint half, uint constant)
    {
        unchecked
        {
            var x = half * 0x9E3779B1u + constant;
            x ^= x >> 15;
            x *= 0x85EBCA6Bu;
            x ^= x >> 13;
            x *= 0xC2B2AE35u;
            x ^= x >> 16;
            return x;
        }
    }
}

/// <summary>The outcome of <see cref="CustomerCards.Validate"/>: the normalised EAN when valid, otherwise the error code.</summary>
public sealed record CustomerCardResult(string? Ean, string? Error);
