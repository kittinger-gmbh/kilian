using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.History;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.UnitTests.History;

public sealed class HistoryWriterTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 12, 8, 30, 0, TimeSpan.Zero);
    private static readonly CurrentUser Actor = new("oid-1", "Erika Muster", "Admin", []);

    private static KilianDbContext NewContext() =>
        new(new DbContextOptionsBuilder<KilianDbContext>().UseSqlServer("Server=unused").Options);

    private static IReadOnlyList<HistoryChange> SomeChanges() =>
        [new("name", JsonValue.Create("A"), JsonValue.Create("B")), new("factor", null, JsonValue.Create(1.5m))];

    [Fact]
    public void Add_TracksOneEntryWithAllFieldsAndTheSerialisedChanges()
    {
        using var db = NewContext();
        var id = Guid.NewGuid();
        var changes = SomeChanges();

        var entry = HistoryWriter.Add(db, HistoryEntityType.Vendor, id, HistoryEvent.Changed, Actor, At, changes);

        Assert.Same(entry, Assert.Single(db.ChangeTracker.Entries<HistoryEntry>()).Entity);
        Assert.Equal(EntityState.Added, db.Entry(entry).State);
        Assert.Equal(HistoryEntityType.Vendor, entry.EntityType);
        Assert.Equal(id, entry.EntityId);
        Assert.Equal(HistoryEvent.Changed, entry.Event);
        Assert.Equal(At, entry.OccurredAt);
        Assert.Equal("oid-1", entry.ActorId);
        Assert.Equal("Erika Muster", entry.ActorName);
        Assert.Null(entry.CausedById);
        Assert.Null(entry.CausedByName);
        Assert.Equal(JsonSerializer.Serialize(changes, HistoryEndpoints.Json), entry.Changes);
        Assert.Equal("""[{"field":"name","old":"A","new":"B"},{"field":"factor","old":null,"new":1.5}]""", entry.Changes);
    }

    [Fact]
    public void Add_WithEmptyChanges_StoresAnEmptyArray()
    {
        using var db = NewContext();

        var entry = HistoryWriter.Add(db, HistoryEntityType.InventoryRun, Guid.NewGuid(), HistoryEvent.Closed, Actor, At, []);

        Assert.Equal("[]", entry.Changes);
    }

    [Fact]
    public void Add_WithNullChanges_StoresAnEmptyArray()
    {
        using var db = NewContext();

        var entry = HistoryWriter.Add(db, HistoryEntityType.CardTerminal, Guid.NewGuid(), HistoryEvent.PinViewed, Actor, At, null);

        Assert.Equal("[]", entry.Changes);
    }

    [Fact]
    public void Add_WithActorIdAndName_UsesThem()
    {
        using var db = NewContext();

        var entry = HistoryWriter.Add(
            db, HistoryEntityType.Category, Guid.NewGuid(), HistoryEvent.Deactivated, "legacy-import", "Datenübernahme", At, SomeChanges());

        Assert.Equal("legacy-import", entry.ActorId);
        Assert.Equal("Datenübernahme", entry.ActorName);
        Assert.Single(db.ChangeTracker.Entries<HistoryEntry>());
    }

    [Fact]
    public void Add_WithCause_SetsCausedByFields()
    {
        using var db = NewContext();
        var cause = Guid.NewGuid();

        var entry = HistoryWriter.Add(
            db, HistoryEntityType.Category, Guid.NewGuid(), HistoryEvent.Deactivated, Actor, At, SomeChanges(), cause, "Obst > Äpfel");

        Assert.Equal(cause, entry.CausedById);
        Assert.Equal("Obst > Äpfel", entry.CausedByName);
    }

    [Fact]
    public void Create_BuildsTheEntryWithoutTrackingIt()
    {
        using var db = NewContext();

        var entry = HistoryWriter.Create(HistoryEntityType.Vendor, Guid.NewGuid(), HistoryEvent.Created, Actor, At, SomeChanges());

        Assert.Empty(db.ChangeTracker.Entries());
        Assert.Equal("oid-1", entry.ActorId);
        Assert.Equal(At, entry.OccurredAt);
    }

    [Fact]
    public void Add_CalledTwice_TracksTwoEntries()
    {
        using var db = NewContext();
        var id = Guid.NewGuid();

        HistoryWriter.Add(db, HistoryEntityType.StockMovement, id, HistoryEvent.Created, Actor, At, SomeChanges());
        HistoryWriter.Add(db, HistoryEntityType.StockMovement, id, HistoryEvent.Finalized, Actor, At, SomeChanges());

        Assert.Equal(2, db.ChangeTracker.Entries<HistoryEntry>().Count());
    }
}
