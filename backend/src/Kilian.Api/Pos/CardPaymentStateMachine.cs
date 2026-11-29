namespace Kilian.Api.Pos;

/// <summary>The pure transition table of a card payment (data-model.md "State machine"). Implemented with T042.</summary>
public static class CardPaymentStateMachine
{
    /// <summary>The status after <paramref name="e"/>; <paramref name="current"/> when the event does not apply.</summary>
    public static CardPaymentStatus Next(CardPaymentStatus current, CardPaymentEvent e, bool abortRequested) =>
        throw new NotImplementedException("T042");
}
