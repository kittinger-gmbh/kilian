using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.History;
using Kilian.Api.Stock;

namespace Kilian.Api.UnitTests.Stock;

/// <summary>The history changes of a delivery draft and the merging of saves within 60 seconds (data-model "History", research R8).</summary>
public sealed class MovementHistoryTests
{
    private static readonly Guid Vendor = Guid.Parse("0195f6a0-0000-7000-8000-00000000b001");
    private static readonly Guid OtherVendor = Guid.Parse("0195f6a0-0000-7000-8000-00000000b002");
    private static readonly Guid Shelf = Guid.Parse("0195f6a0-0000-7000-8000-00000000e001");
    private static readonly Guid Cellar = Guid.Parse("0195f6a0-0000-7000-8000-00000000e002");
    private static readonly Guid Candle = Guid.Parse("0195f6a0-0000-7000-8000-00000000a001");
    private static readonly Guid Paper = Guid.Parse("0195f6a0-0000-7000-8000-00000000a002");
    private static readonly Guid Ribbon = Guid.Parse("0195f6a0-0000-7000-8000-00000000a003");
    private static readonly Guid LineA = Guid.Parse("0195f6a0-0000-7000-8000-0000000c0001");
    private static readonly Guid LineB = Guid.Parse("0195f6a0-0000-7000-8000-0000000c0002");
    private static readonly Guid Purchase = Guid.Parse("00000000-0000-7000-8000-000000000001");
    private static readonly DateTimeOffset Now = new(2026, 11, 1, 10, 0, 0, TimeSpan.Zero);

    private static MovementNames Names()
    {
        var names = new MovementNames();
        names.Vendors[Vendor] = "Kerzen AG";
        names.Vendors[OtherVendor] = "Papier GmbH";
        names.Locations[Shelf] = "Regal";
        names.Locations[Cellar] = "Keller";
        names.Articles[Candle] = "Stumpenkerze";
        names.Articles[Paper] = "Geschenkpapier";
        names.Reasons[Purchase] = "Einkauf";
        return names;
    }

    private static StockMovement Stored()
    {
        var movement = new StockMovement
        {
            Id = Guid.NewGuid(),
            Type = MovementType.Delivery,
            ReasonId = Purchase,
            VendorId = Vendor,
            Locations =
            [
                new StockMovementLocation { LocationId = Shelf, Position = 0 },
                new StockMovementLocation { LocationId = Cellar, Position = 1 },
            ],
        };
        movement.Lines =
        [
            StoredLine(movement, LineA, 0, Candle, "Stumpenkerze", (Shelf, 2.500m), (Cellar, 1m)),
            StoredLine(movement, LineB, 1, Paper, "Geschenkpapier", (Cellar, 4m)),
        ];
        return movement;
    }

    private static StockMovementLine StoredLine(StockMovement movement, Guid id, short position, Guid article, string name, params (Guid Location, decimal Quantity)[] counts) => new()
    {
        Id = id,
        MovementId = movement.Id,
        Position = position,
        ArticleId = article,
        ArticleName = name,
        Counts = counts.Select(c => new StockMovementLineCount { LineId = id, LocationId = c.Location, Quantity = c.Quantity }).ToList(),
    };

    private static DocumentLine Doc(Guid id, Guid article, params (Guid Location, decimal Quantity)[] counts) =>
        new(id, article, null, null, null, null, counts.Select(c => new DocumentCount(c.Location, c.Quantity)).ToList());

    private static MovementDocument Document(Guid? vendor, Guid[] locations, params DocumentLine[] lines) =>
        new() { Type = MovementType.Delivery, VendorId = vendor, LocationIds = locations, Lines = lines };

    private static IReadOnlyList<HistoryChange> Changes(MovementDocument document)
    {
        var names = Names();
        var stored = Stored();
        var before = MovementHistory.HeaderOf(stored, names);
        var after = MovementHistory.HeaderAfter(stored, document, names);
        return MovementHistory.Changed(MovementType.Delivery, before, after, document.Diff(stored), names);
    }

    private static readonly DocumentLine SameA = Doc(LineA, Candle, (Shelf, 2.5m), (Cellar, 1m));
    private static readonly DocumentLine SameB = Doc(LineB, Paper, (Cellar, 4m));

    // ---- Created

    [Fact]
    public void Created_ListsVendorLocationsAndReason_WithOldNull()
    {
        var names = Names();
        var header = MovementHistory.HeaderOf(Stored(), names);

        var changes = MovementHistory.Created(MovementType.Delivery, header, [], names);

        Assert.Equal(["vendor", "locations", "reason"], changes.Select(c => c.Field));
        Assert.All(changes, c => Assert.Null(c.Old));
        Assert.Equal(Vendor.ToString(), changes[0].New!["id"]!.ToString());
        Assert.Equal("Kerzen AG", changes[0].New!["name"]!.ToString());
        Assert.Equal([Shelf.ToString(), Cellar.ToString()], ((JsonArray)changes[1].New!).Select(l => l!["id"]!.ToString()));
    }

    [Fact]
    public void Created_SkipsAnEmptyVendorAndNoLocations()
    {
        var names = Names();
        var header = new MovementHeader(names.Reason(Purchase), null, [], null, null, null);

        var changes = MovementHistory.Created(MovementType.Delivery, header, [], names);

        Assert.Equal(["reason"], changes.Select(c => c.Field));
    }

    // ---- Changed

    [Fact]
    public void Changed_WithoutChanges_IsEmpty() =>
        Assert.Empty(Changes(Document(Vendor, [Shelf, Cellar], SameA, SameB)));

    [Fact]
    public void Changed_Vendor_HasOldAndNewReference()
    {
        var changes = Changes(Document(OtherVendor, [Shelf, Cellar], SameA, SameB));

        var change = Assert.Single(changes);
        Assert.Equal("vendor", change.Field);
        Assert.Equal("Kerzen AG", change.Old!["name"]!.ToString());
        Assert.Equal("Papier GmbH", change.New!["name"]!.ToString());
    }

    [Fact]
    public void Changed_VendorRemoved_HasNewNull()
    {
        var change = Assert.Single(Changes(Document(null, [Shelf, Cellar], SameA, SameB)));

        Assert.Equal("vendor", change.Field);
        Assert.Null(change.New);
    }

    [Fact]
    public void Changed_Locations_ListBothArrays()
    {
        var changes = Changes(Document(Vendor, [Shelf], Doc(LineA, Candle, (Shelf, 2.5m)), Doc(LineB, Paper)));

        var change = changes.Single(c => c.Field == "locations");
        Assert.Equal(2, ((JsonArray)change.Old!).Count);
        Assert.Equal([Shelf.ToString()], ((JsonArray)change.New!).Select(l => l!["id"]!.ToString()));
    }

    [Fact]
    public void Changed_ListsOnlyTheChangedLines()
    {
        var added = Doc(Guid.NewGuid(), Ribbon, (Shelf, 1m));
        var changes = Changes(Document(Vendor, [Shelf, Cellar], Doc(LineA, Candle, (Shelf, 3m), (Cellar, 1m)), added));

        // LineB is removed, LineA changed, one line added; nothing else.
        Assert.Equal(["line", "line", "line"], changes.Select(c => c.Field));
        var removed = changes.Single(c => c.New is null);
        Assert.Equal(Paper.ToString(), removed.Old!["article"]!["id"]!.ToString());
        var changed = changes.Single(c => c.Old is not null && c.New is not null);
        Assert.Equal(2.5m, changed.Old!["counts"]![0]!["quantity"]!.GetValue<decimal>());
        Assert.Equal(3m, changed.New!["counts"]![0]!["quantity"]!.GetValue<decimal>());
        var addition = changes.Single(c => c.Old is null);
        Assert.Equal(added.ArticleId.ToString(), addition.New!["article"]!["id"]!.ToString());
    }

    [Fact]
    public void Snapshot_HasArticleAndCountsInTheOrderOfTheLocations()
    {
        var changes = Changes(Document(Vendor, [Shelf, Cellar], Doc(LineA, Candle, (Cellar, 1m), (Shelf, 3m)), SameB));

        var snapshot = Assert.Single(changes).New!;
        Assert.Equal("Stumpenkerze", snapshot["article"]!["name"]!.ToString());
        Assert.Equal(["Regal", "Keller"], ((JsonArray)snapshot["counts"]!).Select(c => c!["location"]!["name"]!.ToString()));
        Assert.Null(snapshot["location"]);
        Assert.Null(snapshot["quantity"]);
    }

    [Fact]
    public void Changed_LineWithoutCounts_StillHasAnEmptyCountsList()
    {
        var added = Doc(Guid.NewGuid(), Ribbon);

        var change = Changes(Document(Vendor, [Shelf, Cellar], SameA, SameB, added)).Single();

        Assert.Empty((JsonArray)change.New!["counts"]!);
    }

    [Fact]
    public void Changed_ReorderedLines_AreNotRecorded()
    {
        Assert.Empty(Changes(Document(Vendor, [Shelf, Cellar], SameB, SameA)));
    }

    // ---- Deleted

    [Fact]
    public void Deleted_ListsTheLinesAsOldValues()
    {
        var changes = MovementHistory.Deleted(Stored(), Names());

        Assert.Equal(["line", "line"], changes.Select(c => c.Field));
        Assert.All(changes, c => Assert.Null(c.New));
        Assert.Equal([Candle.ToString(), Paper.ToString()], changes.Select(c => c.Old!["article"]!["id"]!.ToString()));
    }

    // ---- CanMerge

    private static HistoryEntry Entry(HistoryEvent kind, string actor, TimeSpan age) =>
        new() { Event = kind, ActorId = actor, OccurredAt = Now - age };

    [Fact]
    public void CanMerge_OwnChangedEntryUnderSixtySeconds_Merges() =>
        Assert.True(MovementHistory.CanMerge(Entry(HistoryEvent.Changed, "me", TimeSpan.FromSeconds(59)), "me", Now));

    [Fact]
    public void CanMerge_SixtySecondsOrOlder_Appends()
    {
        Assert.False(MovementHistory.CanMerge(Entry(HistoryEvent.Changed, "me", TimeSpan.FromSeconds(60)), "me", Now));
        Assert.False(MovementHistory.CanMerge(Entry(HistoryEvent.Changed, "me", TimeSpan.FromMinutes(5)), "me", Now));
    }

    [Fact]
    public void CanMerge_AnotherPersonsEntry_Appends() =>
        Assert.False(MovementHistory.CanMerge(Entry(HistoryEvent.Changed, "other", TimeSpan.FromSeconds(5)), "me", Now));

    [Theory]
    [InlineData(HistoryEvent.Created)]
    [InlineData(HistoryEvent.Finalized)]
    [InlineData(HistoryEvent.Deleted)]
    public void CanMerge_NewestEntryNotChanged_Appends(HistoryEvent kind) =>
        Assert.False(MovementHistory.CanMerge(Entry(kind, "me", TimeSpan.FromSeconds(5)), "me", Now));

    [Fact]
    public void CanMerge_NoEntry_Appends() =>
        Assert.False(MovementHistory.CanMerge(null, "me", Now));

    // ---- Merge

    private static JsonNode Snapshot(Guid article, string name, decimal? quantity)
    {
        var snapshot = new JsonObject { ["article"] = new JsonObject { ["id"] = article.ToString(), ["name"] = name } };
        snapshot["counts"] = quantity is { } q
            ? new JsonArray(new JsonObject { ["location"] = new JsonObject { ["id"] = Shelf.ToString(), ["name"] = "Regal" }, ["quantity"] = q })
            : new JsonArray();
        return snapshot;
    }

    private static HistoryChange Line(JsonNode? old, JsonNode? now) => new("line", old, now);

    private static HistoryChange Field(string field, string? old, string? now) =>
        new(field, old is null ? null : JsonValue.Create(old), now is null ? null : JsonValue.Create(now));

    [Fact]
    public void Merge_Field_KeepsTheOldValueAndTakesTheNewOne()
    {
        var merged = MovementHistory.Merge([Field("vendor", "A", "B")], [Field("vendor", "B", "C")]);

        var change = Assert.Single(merged);
        Assert.Equal("A", change.Old!.ToString());
        Assert.Equal("C", change.New!.ToString());
    }

    [Fact]
    public void Merge_FieldBackAtItsOldValue_IsDropped() =>
        Assert.Empty(MovementHistory.Merge([Field("vendor", "A", "B")], [Field("vendor", "B", "A")]));

    [Fact]
    public void Merge_NewField_IsAppended()
    {
        var merged = MovementHistory.Merge([Field("vendor", "A", "B")], [Field("locations", "x", "y")]);

        Assert.Equal(["vendor", "locations"], merged.Select(c => c.Field));
    }

    [Fact]
    public void Merge_LineAddedThenChanged_IsOneAddition()
    {
        var merged = MovementHistory.Merge(
            [Line(null, Snapshot(Candle, "K", 2m))],
            [Line(Snapshot(Candle, "K", 2m), Snapshot(Candle, "K", 3m))]);

        var change = Assert.Single(merged);
        Assert.Null(change.Old);
        Assert.Equal(3m, change.New!["counts"]![0]!["quantity"]!.GetValue<decimal>());
    }

    [Fact]
    public void Merge_LineChangedTwice_KeepsTheFirstOldAndTheLastNew()
    {
        var merged = MovementHistory.Merge(
            [Line(Snapshot(Candle, "K", 1m), Snapshot(Candle, "K", 2m))],
            [Line(Snapshot(Candle, "K", 2m), Snapshot(Candle, "K", 5m))]);

        var change = Assert.Single(merged);
        Assert.Equal(1m, change.Old!["counts"]![0]!["quantity"]!.GetValue<decimal>());
        Assert.Equal(5m, change.New!["counts"]![0]!["quantity"]!.GetValue<decimal>());
    }

    [Fact]
    public void Merge_LineChangedBackToItsOldValue_IsDropped()
    {
        var merged = MovementHistory.Merge(
            [Line(Snapshot(Candle, "K", 1m), Snapshot(Candle, "K", 2m))],
            [Line(Snapshot(Candle, "K", 2m), Snapshot(Candle, "K", 1.0m))]);

        Assert.Empty(merged);
    }

    [Fact]
    public void Merge_LineAddedThenRemoved_LeavesNoTrace() =>
        Assert.Empty(MovementHistory.Merge([Line(null, Snapshot(Candle, "K", 2m))], [Line(Snapshot(Candle, "K", 2m), null)]));

    [Fact]
    public void Merge_LineRemovedThenAddedAgain_IsAChange()
    {
        var merged = MovementHistory.Merge(
            [Line(Snapshot(Candle, "K", 2m), null)],
            [Line(null, Snapshot(Candle, "K", 7m))]);

        var change = Assert.Single(merged);
        Assert.Equal(2m, change.Old!["counts"]![0]!["quantity"]!.GetValue<decimal>());
        Assert.Equal(7m, change.New!["counts"]![0]!["quantity"]!.GetValue<decimal>());
    }

    [Fact]
    public void Merge_LineOfAnotherArticle_IsAppended()
    {
        var merged = MovementHistory.Merge(
            [Line(null, Snapshot(Candle, "K", 2m))],
            [Line(null, Snapshot(Paper, "P", 1m))]);

        Assert.Equal(2, merged.Count);
    }

    [Fact]
    public void Merge_DoesNotChangeItsInputs()
    {
        var existing = new List<HistoryChange> { Field("vendor", "A", "B") };

        _ = MovementHistory.Merge(existing, [Field("vendor", "B", "C")]);

        Assert.Equal("B", existing[0].New!.ToString());
        Assert.Equal(JsonValueKind.String, existing[0].New!.GetValueKind());
    }
}
