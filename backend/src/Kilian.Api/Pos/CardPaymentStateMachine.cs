namespace Kilian.Api.Pos;

/// <summary>
/// The pure transition table of a card payment (data-model.md "State machine"). Every transition is applied as a status-guarded update, so
/// the first writer wins; <c>successful</c> wins from every active status, also after an abort request (FR-027).
/// </summary>
public static class CardPaymentStateMachine
{
    /// <summary>The statuses in which a payment is still in progress (the filtered unique indexes cover exactly these).</summary>
    public static readonly CardPaymentStatus[] ActiveStatuses =
        [CardPaymentStatus.Starting, CardPaymentStatus.Running, CardPaymentStatus.TimingOut, CardPaymentStatus.Unclear];

    /// <summary>True for <c>starting</c>, <c>running</c>, <c>timingOut</c> and <c>unclear</c>.</summary>
    public static bool IsActive(CardPaymentStatus status) =>
        status is CardPaymentStatus.Starting or CardPaymentStatus.Running or CardPaymentStatus.TimingOut or CardPaymentStatus.Unclear;

    /// <summary>The status after <paramref name="e"/>; <paramref name="current"/> when the event does not apply.</summary>
    public static CardPaymentStatus Next(CardPaymentStatus current, CardPaymentEvent e, bool abortRequested)
    {
        if (!IsActive(current))
        {
            return current;
        }

        if (e == CardPaymentEvent.Successful)
        {
            return CardPaymentStatus.Succeeded;
        }

        return current switch
        {
            CardPaymentStatus.Starting => e switch
            {
                CardPaymentEvent.Created => CardPaymentStatus.Running,
                CardPaymentEvent.CreateRefused => CardPaymentStatus.Failed,
                _ => current,
            },
            CardPaymentStatus.Running => e switch
            {
                CardPaymentEvent.Failed or CardPaymentEvent.Cancelled => abortRequested ? CardPaymentStatus.Aborted : CardPaymentStatus.Failed,
                CardPaymentEvent.DeadlinePassed => CardPaymentStatus.TimingOut,
                _ => current,
            },
            CardPaymentStatus.TimingOut => e switch
            {
                CardPaymentEvent.Failed or CardPaymentEvent.Cancelled => abortRequested ? CardPaymentStatus.Aborted : CardPaymentStatus.TimedOut,
                CardPaymentEvent.WindowElapsed => CardPaymentStatus.Unclear,
                _ => current,
            },
            CardPaymentStatus.Unclear => e switch
            {
                CardPaymentEvent.Failed or CardPaymentEvent.Cancelled => CardPaymentStatus.TimedOut,
                CardPaymentEvent.AdminResolve => CardPaymentStatus.ResolvedFailed,
                _ => current,
            },
            _ => current,
        };
    }
}
