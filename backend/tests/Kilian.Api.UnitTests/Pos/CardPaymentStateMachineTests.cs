using Kilian.Api.Pos;

namespace Kilian.Api.UnitTests.Pos;

/// <summary>The pure state machine of a card payment (T010, data-model.md "State machine").</summary>
public sealed class CardPaymentStateMachineTests
{
    private static readonly CardPaymentStatus[] Active =
        [CardPaymentStatus.Starting, CardPaymentStatus.Running, CardPaymentStatus.TimingOut, CardPaymentStatus.Unclear];

    private static readonly CardPaymentStatus[] Final =
    [
        CardPaymentStatus.Succeeded, CardPaymentStatus.Failed, CardPaymentStatus.Aborted,
        CardPaymentStatus.TimedOut, CardPaymentStatus.ResolvedFailed,
    ];

    [Fact]
    public void StatusValuesAreStable()
    {
        Assert.Equal(1, (int)CardPaymentStatus.Starting);
        Assert.Equal(4, (int)CardPaymentStatus.Unclear);
        Assert.Equal(5, (int)CardPaymentStatus.Succeeded);
        Assert.Equal(9, (int)CardPaymentStatus.ResolvedFailed);
    }

    [Theory]
    [InlineData(CardPaymentStatus.Starting, CardPaymentEvent.Created, false, CardPaymentStatus.Running)]
    [InlineData(CardPaymentStatus.Starting, CardPaymentEvent.CreateRefused, false, CardPaymentStatus.Failed)]
    [InlineData(CardPaymentStatus.Running, CardPaymentEvent.Successful, false, CardPaymentStatus.Succeeded)]
    [InlineData(CardPaymentStatus.Running, CardPaymentEvent.Failed, false, CardPaymentStatus.Failed)]
    [InlineData(CardPaymentStatus.Running, CardPaymentEvent.Cancelled, false, CardPaymentStatus.Failed)]
    [InlineData(CardPaymentStatus.Running, CardPaymentEvent.Failed, true, CardPaymentStatus.Aborted)]
    [InlineData(CardPaymentStatus.Running, CardPaymentEvent.Cancelled, true, CardPaymentStatus.Aborted)]
    [InlineData(CardPaymentStatus.Running, CardPaymentEvent.DeadlinePassed, false, CardPaymentStatus.TimingOut)]
    [InlineData(CardPaymentStatus.Running, CardPaymentEvent.DeadlinePassed, true, CardPaymentStatus.TimingOut)]
    [InlineData(CardPaymentStatus.TimingOut, CardPaymentEvent.Successful, false, CardPaymentStatus.Succeeded)]
    [InlineData(CardPaymentStatus.TimingOut, CardPaymentEvent.Failed, false, CardPaymentStatus.TimedOut)]
    [InlineData(CardPaymentStatus.TimingOut, CardPaymentEvent.Cancelled, false, CardPaymentStatus.TimedOut)]
    [InlineData(CardPaymentStatus.TimingOut, CardPaymentEvent.Failed, true, CardPaymentStatus.Aborted)]
    [InlineData(CardPaymentStatus.TimingOut, CardPaymentEvent.Cancelled, true, CardPaymentStatus.Aborted)]
    [InlineData(CardPaymentStatus.TimingOut, CardPaymentEvent.WindowElapsed, false, CardPaymentStatus.Unclear)]
    [InlineData(CardPaymentStatus.Unclear, CardPaymentEvent.Successful, false, CardPaymentStatus.Succeeded)]
    [InlineData(CardPaymentStatus.Unclear, CardPaymentEvent.Failed, false, CardPaymentStatus.TimedOut)]
    [InlineData(CardPaymentStatus.Unclear, CardPaymentEvent.Cancelled, false, CardPaymentStatus.TimedOut)]
    [InlineData(CardPaymentStatus.Unclear, CardPaymentEvent.AdminResolve, false, CardPaymentStatus.ResolvedFailed)]
    public void Next_FollowsTheTransitionTable(CardPaymentStatus from, CardPaymentEvent e, bool abortRequested, CardPaymentStatus expected)
    {
        Assert.Equal(expected, CardPaymentStateMachine.Next(from, e, abortRequested));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Next_SuccessfulWinsFromEveryActiveStatus(bool abortRequested)
    {
        foreach (var status in Active)
        {
            Assert.Equal(CardPaymentStatus.Succeeded, CardPaymentStateMachine.Next(status, CardPaymentEvent.Successful, abortRequested));
        }
    }

    [Fact]
    public void Next_AnyEventOnAFinalStatusChangesNothing()
    {
        foreach (var status in Final)
        {
            foreach (var e in Enum.GetValues<CardPaymentEvent>())
            {
                foreach (var abort in new[] { false, true })
                {
                    Assert.Equal(status, CardPaymentStateMachine.Next(status, e, abort));
                }
            }
        }
    }

    [Theory]
    [InlineData(CardPaymentStatus.Starting, CardPaymentEvent.DeadlinePassed)]
    [InlineData(CardPaymentStatus.Starting, CardPaymentEvent.WindowElapsed)]
    [InlineData(CardPaymentStatus.Running, CardPaymentEvent.Created)]
    [InlineData(CardPaymentStatus.Running, CardPaymentEvent.WindowElapsed)]
    [InlineData(CardPaymentStatus.Running, CardPaymentEvent.AdminResolve)]
    [InlineData(CardPaymentStatus.TimingOut, CardPaymentEvent.AdminResolve)]
    [InlineData(CardPaymentStatus.Unclear, CardPaymentEvent.DeadlinePassed)]
    public void Next_AnEventThatDoesNotApplyChangesNothing(CardPaymentStatus from, CardPaymentEvent e)
    {
        Assert.Equal(from, CardPaymentStateMachine.Next(from, e, false));
    }
}
