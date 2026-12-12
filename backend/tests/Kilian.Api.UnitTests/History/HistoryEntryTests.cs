using Kilian.Api.History;

namespace Kilian.Api.UnitTests.History;

// Feature 015 additions (data-model "History"). The enum values are stored as tinyint and are append only.
public sealed class HistoryEntryTests
{
    [Fact]
    public void CustomerKinds_HaveTheDocumentedValues()
    {
        Assert.Equal(12, (int)HistoryEntityType.Customer);
        Assert.Equal(13, (int)HistoryEntityType.DiscountLevel);
    }

    [Fact]
    public void CustomerEvents_HaveTheDocumentedValues()
    {
        Assert.Equal(13, (int)HistoryEvent.Anonymised);
        Assert.Equal(14, (int)HistoryEvent.CardReplaced);
    }

    [Fact]
    public void SystemActor_FitsTheActorColumns()
    {
        var entry = new HistoryEntry { ActorId = "system", ActorName = "automatisch" };

        Assert.True(entry.ActorId.Length <= HistoryEntry.ActorIdMaxLength);
        Assert.True(entry.ActorName.Length <= HistoryEntry.ActorNameMaxLength);
    }
}
