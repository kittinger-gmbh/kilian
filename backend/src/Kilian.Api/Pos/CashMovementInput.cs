namespace Kilian.Api.Pos;

/// <summary>
/// Request of <c>recordCashMovement</c> (contract <c>CashMovementInput</c>): a deposit (Einlage) or withdrawal (Entnahme). The client-generated
/// <paramref name="Id"/> makes a repeat idempotent. Nullable members are the ones the contract marks as required, so a missing value reaches
/// the validation as <c>required</c>.
/// </summary>
public sealed record CashMovementInput(Guid Id, string? Kind, decimal? Amount, string? Reason);

/// <summary>Validation of a cash movement request (data-model "Validation codes", FR-035): field → codes, empty when valid.</summary>
public static class CashMovementDocument
{
    /// <summary>Largest amount of one movement (contract <c>maximum</c>).</summary>
    public const decimal MaxAmount = 99999.99m;

    /// <summary>Longest reason in characters, after trimming.</summary>
    public const int MaxReasonLength = 200;

    /// <summary>Validates the request; the reason is checked trimmed.</summary>
    public static Dictionary<string, string[]> Validate(CashMovementInput input)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (input.Id == Guid.Empty)
        {
            errors["id"] = ["required"];
        }

        if (input.Kind is null)
        {
            errors["kind"] = ["required"];
        }
        else if (input.Kind is not ("deposit" or "withdrawal"))
        {
            errors["kind"] = ["invalid"];
        }

        if (input.Amount is not { } amount)
        {
            errors["amount"] = ["required"];
        }
        else if (amount <= 0m)
        {
            errors["amount"] = ["notPositive"];
        }
        else if (decimal.Round(amount, 2) != amount)
        {
            errors["amount"] = ["tooManyDecimals"];
        }
        else if (amount > MaxAmount)
        {
            errors["amount"] = ["tooLarge"];
        }

        var reason = input.Reason?.Trim();
        if (string.IsNullOrEmpty(reason))
        {
            errors["reason"] = ["required"];
        }
        else if (reason.Length > MaxReasonLength)
        {
            errors["reason"] = ["tooLong"];
        }

        return errors;
    }
}
