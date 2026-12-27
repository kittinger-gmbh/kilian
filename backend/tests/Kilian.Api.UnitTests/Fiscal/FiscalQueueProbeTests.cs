using Kilian.Api.Fiscal;

namespace Kilian.Api.UnitTests.Fiscal;

/// <summary>Reading the Kassen-ID from the status journal of the cloud cashbox (feature 012, research R8), against the answer recorded in spike S1.</summary>
public sealed class FiscalQueueProbeTests
{
    private static readonly Guid Queue = Guid.Parse("00000000-0000-0000-0000-0000000000a2");

    [Fact]
    public void TheRecordedStatusJournal_GivesTheKassenIdOfItsQueue()
    {
        Assert.Equal("fiskaltrust2", FiscalQueueProbe.CashBoxOf(FiscalFixtures.Response("journal-status"), Queue, out var problem));
        Assert.Null(problem);
    }

    [Fact]
    public void TheRecordedStatusJournal_DoesNotAnswerForAnotherQueue()
    {
        Assert.Null(FiscalQueueProbe.CashBoxOf(FiscalFixtures.Response("journal-status"), Guid.NewGuid(), out var problem));
        Assert.Equal("queueNotListed", problem);
    }

    [Fact]
    public void WithSeveralQueues_TheEntryOfTheAskedQueueCounts()
    {
        const string body = """
            {"QueueATList":[
              {"ftQueueATId":"00000000-0000-0000-0000-0000000000a1","CashBoxIdentification":"KASSE1"},
              {"ftQueueATId":"00000000-0000-0000-0000-0000000000A2","CashBoxIdentification":"KASSE2"}]}
            """;

        Assert.Equal("KASSE2", FiscalQueueProbe.CashBoxOf(body, Queue, out _));
    }

    [Theory]
    [InlineData("""{"QueueATList":[]}""", "queueNotListed")]
    [InlineData("""{"QueueATList":[null,1,{}]}""", "queueNotListed")]
    [InlineData("""{"QueueATList":[{"ftQueueATId":"00000000-0000-0000-0000-0000000000a2"}]}""", "kassenIdMissingOrUnusable")]
    [InlineData("""{"QueueATList":[{"ftQueueATId":"00000000-0000-0000-0000-0000000000a2","CashBoxIdentification":null}]}""", "kassenIdMissingOrUnusable")]
    [InlineData("""{"QueueATList":[{"ftQueueATId":"00000000-0000-0000-0000-0000000000a2","CashBoxIdentification":"KILIAN_1"}]}""", "kassenIdMissingOrUnusable")]
    [InlineData("""{"QueueATList":null}""", "unexpectedAnswer")]
    [InlineData("""{"ftCashBoxIdentification":"fiskaltrust2"}""", "unexpectedAnswer")]
    [InlineData("[]", "unexpectedAnswer")]
    [InlineData("<html>nope</html>", "unexpectedAnswer")]
    public void AnAnswerWithoutAUsableKassenId_IsRefusedWithItsReason(string body, string expected)
    {
        Assert.Null(FiscalQueueProbe.CashBoxOf(body, Queue, out var problem));
        Assert.Equal(expected, problem);
    }
}
