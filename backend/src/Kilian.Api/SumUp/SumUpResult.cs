namespace Kilian.Api.SumUp;

/// <summary>The outcome of one SumUp call: the value, or the KILIAN failure mapped by <see cref="SumUpError"/>.</summary>
public sealed record SumUpResult<T>(T? Value, SumUpFailure? Failure)
{
    /// <summary>True when the call succeeded.</summary>
    public bool IsSuccess => Failure is null;

    /// <summary>A successful result.</summary>
    public static SumUpResult<T> Ok(T value) => new(value, null);

    /// <summary>A failed result.</summary>
    public static SumUpResult<T> Fail(SumUpFailure failure) => new(default, failure);
}
