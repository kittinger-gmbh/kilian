using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.MovementReasons;
using Kilian.Api.Stock;

namespace Kilian.Api.UnitTests.Stock;

/// <summary>Reading, validating and diffing the document of a delivery draft (research R4, data-model "Validation codes").</summary>
public sealed class MovementDocumentTests
{
    private static readonly Guid Vendor = Guid.Parse("0195f6a0-0000-7000-8000-00000000b001");
    private static readonly Guid Shelf = Guid.Parse("0195f6a0-0000-7000-8000-00000000e001");
    private static readonly Guid Cellar = Guid.Parse("0195f6a0-0000-7000-8000-00000000e002");
    private static readonly Guid Candle = Guid.Parse("0195f6a0-0000-7000-8000-00000000a001");
    private static readonly Guid Paper = Guid.Parse("0195f6a0-0000-7000-8000-00000000a002");
    private static readonly Guid LineA = Guid.Parse("0195f6a0-0000-7000-8000-0000000c0001");
    private static readonly Guid LineB = Guid.Parse("0195f6a0-0000-7000-8000-0000000c0002");

    private static JsonObject Line(Guid id, Guid article, params (Guid Location, string Quantity)[] counts)
    {
        var line = new JsonObject { ["id"] = id.ToString(), ["articleId"] = article.ToString() };
        if (counts.Length > 0)
        {
            line["counts"] = new JsonArray(counts.Select(c => (JsonNode)new JsonObject
            {
                ["locationId"] = c.Location.ToString(),
                ["quantity"] = JsonNode.Parse(c.Quantity),
            }).ToArray());
        }

        return line;
    }

    private static JsonObject Body(Guid? vendor, Guid[] locations, params JsonObject[] lines) => new()
    {
        ["vendorId"] = vendor?.ToString(),
        ["locationIds"] = new JsonArray(locations.Select(l => (JsonNode)JsonValue.Create(l.ToString())!).ToArray()),
        ["lines"] = new JsonArray(lines.Select(l => (JsonNode)l).ToArray()),
    };

    private static ParsedDocument Parse(JsonObject body) =>
        MovementDocument.Parse(JsonDocument.Parse(body.ToJsonString()).RootElement, MovementType.Delivery);

    private static MovementDocument Valid(JsonObject body)
    {
        var parsed = Parse(body);
        Assert.True(parsed.IsValid, string.Join(", ", parsed.Errors.Select(e => $"{e.Key}:{e.Value[0]}")));
        return parsed.Document;
    }

    private static string[] Errors(ParsedDocument parsed, string field) => parsed.Errors[field];

    [Fact]
    public void Parse_ReadsHeaderLinesAndCounts()
    {
        var document = Valid(Body(Vendor, [Shelf, Cellar], Line(LineA, Candle, (Shelf, "2.5"), (Cellar, "0")), Line(LineB, Paper)));

        Assert.Equal(Vendor, document.VendorId);
        Assert.Equal([Shelf, Cellar], document.LocationIds);
        Assert.Equal([LineA, LineB], document.Lines.Select(l => l.Id));
        Assert.Equal(Candle, document.Lines[0].ArticleId);
        Assert.Equal([(Shelf, 2.5m), (Cellar, 0m)], document.Lines[0].Counts.Select(c => (c.LocationId, c.Quantity)));
        Assert.Empty(document.Lines[1].Counts);
    }

    [Fact]
    public void Parse_IgnoresFieldsOfOtherTypes()
    {
        var body = Body(Vendor, [Shelf]);
        body["reasonId"] = Guid.NewGuid().ToString();
        body["sourceLocationId"] = Guid.NewGuid().ToString();

        var document = Valid(body);

        Assert.Null(document.ReasonId);
        Assert.Null(document.SourceLocationId);
    }

    [Fact]
    public void Parse_MissingVendorAndLocations_AreEmpty()
    {
        var document = Valid(new JsonObject { ["lines"] = new JsonArray() });

        Assert.Null(document.VendorId);
        Assert.Empty(document.LocationIds);
    }

    [Fact]
    public void Parse_WithoutLines_IsRequired() =>
        Assert.Equal(["required"], Errors(MovementDocument.Parse(JsonDocument.Parse("{}").RootElement, MovementType.Delivery), "lines"));

    [Fact]
    public void Parse_VendorThatIsNotAGuid_IsNotFound()
    {
        var body = Body(null, [Shelf]);
        body["vendorId"] = "nope";

        Assert.Equal(["notFound"], Errors(Parse(body), "vendorId"));
    }

    [Fact]
    public void Parse_ElevenLocations_AreTooMany() =>
        Assert.Equal(["tooMany"], Errors(Parse(Body(Vendor, Enumerable.Range(0, 11).Select(_ => Guid.NewGuid()).ToArray())), "locationIds"));

    [Fact]
    public void Parse_TenLocations_AreFine() =>
        Valid(Body(Vendor, Enumerable.Range(0, 10).Select(_ => Guid.NewGuid()).ToArray()));

    [Fact]
    public void Parse_LocationTwice_IsDuplicate() =>
        Assert.Equal(["duplicate"], Errors(Parse(Body(Vendor, [Shelf, Shelf])), "locationIds"));

    [Fact]
    public void Parse_501Lines_AreTooManyAndNothingElseIsReported()
    {
        var lines = Enumerable.Range(0, 501).Select(_ => Line(Guid.NewGuid(), Guid.NewGuid())).ToArray();

        var parsed = Parse(Body(Vendor, [Shelf], lines));

        Assert.Equal(["lines"], parsed.Errors.Keys);
        Assert.Equal(["tooMany"], parsed.Errors["lines"]);
    }

    [Fact]
    public void Parse_500Lines_AreFine() =>
        Valid(Body(Vendor, [Shelf], Enumerable.Range(0, 500).Select(_ => Line(Guid.NewGuid(), Guid.NewGuid())).ToArray()));

    [Fact]
    public void Parse_SameArticleTwice_IsDuplicateOnTheSecondLine()
    {
        var parsed = Parse(Body(Vendor, [Shelf], Line(LineA, Candle), Line(LineB, Candle)));

        Assert.Equal(["lines[1].articleId"], parsed.Errors.Keys);
        Assert.Equal(["duplicate"], parsed.Errors["lines[1].articleId"]);
    }

    [Fact]
    public void Parse_LineIdTwiceOrEmpty_IsInvalidLine()
    {
        var twice = Parse(Body(Vendor, [Shelf], Line(LineA, Candle), Line(LineA, Paper)));
        var empty = Parse(Body(Vendor, [Shelf], Line(Guid.Empty, Candle)));

        Assert.Equal(["invalidLine"], Errors(twice, "lines[1].id"));
        Assert.Equal(["invalidLine"], Errors(empty, "lines[0].id"));
    }

    [Fact]
    public void Parse_LineWithoutArticle_IsRequired()
    {
        var line = Line(LineA, Candle);
        line.Remove("articleId");

        Assert.Equal(["required"], Errors(Parse(Body(Vendor, [Shelf], line)), "lines[0].articleId"));
    }

    [Theory]
    [InlineData("0", null)]
    [InlineData("2.5", null)]
    [InlineData("99999.999", null)]
    [InlineData("-1", "notPositive")]
    [InlineData("1.2345", "tooManyDecimals")]
    [InlineData("100000", "outOfRange")]
    [InlineData("\"3\"", "invalidNumber")]
    public void Parse_CountRules(string quantity, string? code)
    {
        var parsed = Parse(Body(Vendor, [Shelf], Line(LineA, Candle, (Shelf, quantity))));

        if (code is null)
        {
            Assert.True(parsed.IsValid);
        }
        else
        {
            Assert.Equal([code], Errors(parsed, "lines[0].counts[0].quantity"));
        }
    }

    [Fact]
    public void Parse_NullCount_IsNoRow()
    {
        var document = Valid(Body(Vendor, [Shelf], Line(LineA, Candle, (Shelf, "null"))));

        Assert.Empty(document.Lines[0].Counts);
    }

    [Fact]
    public void Parse_CountForAnotherLocation_IsNotInMovement() =>
        Assert.Equal(["notInMovement"], Errors(Parse(Body(Vendor, [Shelf], Line(LineA, Candle, (Cellar, "1")))), "lines[0].counts[0].locationId"));

    [Fact]
    public void Parse_TwoCountsForOneLocation_AreDuplicate() =>
        Assert.Equal(["duplicate"], Errors(Parse(Body(Vendor, [Shelf], Line(LineA, Candle, (Shelf, "1"), (Shelf, "2")))), "lines[0].counts[1].locationId"));

    [Fact]
    public void IsSupported_CoversEveryType()
    {
        Assert.True(MovementDocument.IsSupported(MovementType.Delivery));
        Assert.True(MovementDocument.IsSupported(MovementType.Transfer));
        Assert.True(MovementDocument.IsSupported(MovementType.Correction));
    }

    [Theory]
    [InlineData("delivery", MovementType.Delivery)]
    [InlineData("transfer", MovementType.Transfer)]
    [InlineData("correction", MovementType.Correction)]
    [InlineData("other", null)]
    public void ParseType_ReadsTheNames(string name, MovementType? expected) =>
        Assert.Equal(expected, MovementDocument.ParseType(JsonDocument.Parse($$"""{"type":"{{name}}"}""").RootElement));

    // ---- diff

    private static StockMovement Stored()
    {
        var movement = new StockMovement
        {
            Id = Guid.NewGuid(),
            Type = MovementType.Delivery,
            VendorId = Vendor,
            Locations =
            [
                new StockMovementLocation { LocationId = Shelf, Position = 0 },
                new StockMovementLocation { LocationId = Cellar, Position = 1 },
            ],
        };
        movement.Lines =
        [
            StoredLine(movement, LineA, 0, Candle, (Shelf, 2.5m), (Cellar, 1m)),
            StoredLine(movement, LineB, 1, Paper, (Cellar, 4m)),
        ];
        return movement;
    }

    private static StockMovementLine StoredLine(StockMovement movement, Guid id, short position, Guid article, params (Guid Location, decimal Quantity)[] counts)
    {
        var line = new StockMovementLine { Id = id, MovementId = movement.Id, Position = position, ArticleId = article, ArticleName = "x" };
        line.Counts = counts.Select(c => new StockMovementLineCount { LineId = id, LocationId = c.Location, Quantity = c.Quantity }).ToList();
        return line;
    }

    private static JsonObject Same() => Body(
        Vendor,
        [Shelf, Cellar],
        Line(LineA, Candle, (Shelf, "2.5"), (Cellar, "1")),
        Line(LineB, Paper, (Cellar, "4")));

    [Fact]
    public void Diff_OfTheSameDocument_ChangesNothing()
    {
        var diff = Valid(Same()).Diff(Stored());

        Assert.False(diff.HasChanges);
        Assert.False(diff.HasHistoryChanges);
    }

    [Fact]
    public void Diff_Vendor_IsAHeaderChange()
    {
        var body = Same();
        body["vendorId"] = Guid.NewGuid().ToString();

        var diff = Valid(body).Diff(Stored());

        Assert.True(diff.Header.Vendor);
        Assert.False(diff.Header.Locations);
        Assert.Empty(diff.Added);
        Assert.Empty(diff.Changed);
    }

    [Fact]
    public void Diff_LocationsInAnotherOrderOrRemoved_AreAHeaderChange()
    {
        var reordered = Body(Vendor, [Cellar, Shelf], Line(LineA, Candle, (Shelf, "2.5"), (Cellar, "1")), Line(LineB, Paper, (Cellar, "4")));
        var removed = Body(Vendor, [Cellar], Line(LineA, Candle, (Cellar, "1")), Line(LineB, Paper, (Cellar, "4")));

        Assert.True(Valid(reordered).Diff(Stored()).Header.Locations);
        var diff = Valid(removed).Diff(Stored());
        Assert.True(diff.Header.Locations);
        Assert.Equal([LineA], diff.Changed.Select(c => c.Stored.Id));
    }

    [Fact]
    public void Diff_NewLine_IsAdded()
    {
        var newLine = Guid.NewGuid();
        var body = Same();
        ((JsonArray)body["lines"]!).Add(Line(newLine, Guid.NewGuid(), (Shelf, "1")));

        var diff = Valid(body).Diff(Stored());

        Assert.Equal([newLine], diff.Added.Select(l => l.Id));
        Assert.Empty(diff.Removed);
        Assert.Empty(diff.Changed);
        Assert.Equal(2, diff.Positions[newLine]);
    }

    [Fact]
    public void Diff_MissingLine_IsRemoved()
    {
        var body = Body(Vendor, [Shelf, Cellar], Line(LineA, Candle, (Shelf, "2.5"), (Cellar, "1")));

        var diff = Valid(body).Diff(Stored());

        Assert.Equal([LineB], diff.Removed.Select(l => l.Id));
        Assert.Empty(diff.Added);
        Assert.Empty(diff.Changed);
    }

    [Fact]
    public void Diff_ChangedAddedAndRemovedCounts_ChangeTheLine()
    {
        var changedCount = Body(Vendor, [Shelf, Cellar], Line(LineA, Candle, (Shelf, "3"), (Cellar, "1")), Line(LineB, Paper, (Cellar, "4")));
        var addedCount = Body(Vendor, [Shelf, Cellar], Line(LineA, Candle, (Shelf, "2.5"), (Cellar, "1")), Line(LineB, Paper, (Shelf, "1"), (Cellar, "4")));
        var removedCount = Body(Vendor, [Shelf, Cellar], Line(LineA, Candle, (Shelf, "2.5")), Line(LineB, Paper, (Cellar, "4")));

        Assert.Equal([LineA], Valid(changedCount).Diff(Stored()).Changed.Select(c => c.Stored.Id));
        Assert.Equal([LineB], Valid(addedCount).Diff(Stored()).Changed.Select(c => c.Stored.Id));
        Assert.Equal([LineA], Valid(removedCount).Diff(Stored()).Changed.Select(c => c.Stored.Id));
    }

    [Fact]
    public void Diff_OnlyChangedLinesAreListed()
    {
        var body = Body(Vendor, [Shelf, Cellar], Line(LineA, Candle, (Shelf, "9"), (Cellar, "1")), Line(LineB, Paper, (Cellar, "4")));

        var diff = Valid(body).Diff(Stored());

        Assert.Single(diff.Changed);
        Assert.Empty(diff.Added);
        Assert.Empty(diff.Removed);
        Assert.Empty(diff.Moved);
    }

    [Fact]
    public void Diff_SameLineWithAnotherArticle_IsRemovedAndAdded()
    {
        var other = Guid.NewGuid();
        var body = Body(Vendor, [Shelf, Cellar], Line(LineA, other, (Shelf, "2.5"), (Cellar, "1")), Line(LineB, Paper, (Cellar, "4")));

        var diff = Valid(body).Diff(Stored());

        Assert.Equal([LineA], diff.Removed.Select(l => l.Id));
        Assert.Equal([LineA], diff.Added.Select(l => l.Id));
        Assert.Empty(diff.Changed);
    }

    [Fact]
    public void Diff_ReorderedLines_AreMovedButNotAHistoryChange()
    {
        var body = Body(Vendor, [Shelf, Cellar], Line(LineB, Paper, (Cellar, "4")), Line(LineA, Candle, (Shelf, "2.5"), (Cellar, "1")));

        var diff = Valid(body).Diff(Stored());

        Assert.True(diff.HasChanges);
        Assert.False(diff.HasHistoryChanges);
        Assert.Equal([LineA, LineB], diff.Moved.Select(l => l.Id).Order());
        Assert.Equal(0, diff.Positions[LineB]);
    }

    // ---- transfer (User story 5)

    private static readonly Guid Umlagerung = MovementReason.TransferId;

    private static ParsedDocument ParseAs(JsonObject body, MovementType type) =>
        MovementDocument.Parse(JsonDocument.Parse(body.ToJsonString()).RootElement, type);

    private static MovementDocument ValidAs(JsonObject body, MovementType type)
    {
        var parsed = ParseAs(body, type);
        Assert.True(parsed.IsValid, string.Join(", ", parsed.Errors.Select(e => $"{e.Key}:{e.Value[0]}")));
        return parsed.Document;
    }

    /// <summary>A transfer line with a count as JSON text (null: no count yet).</summary>
    private static JsonObject TransferLine(Guid id, Guid article, string? quantity = null)
    {
        var line = new JsonObject { ["id"] = id.ToString(), ["articleId"] = article.ToString() };
        if (quantity is not null)
        {
            line["quantity"] = JsonNode.Parse(quantity);
        }

        return line;
    }

    private static JsonObject Transfer(Guid? source, Guid? destination, params JsonObject[] lines) => new()
    {
        ["sourceLocationId"] = source?.ToString(),
        ["destinationLocationId"] = destination?.ToString(),
        ["lines"] = new JsonArray(lines.Select(l => (JsonNode)l).ToArray()),
    };

    [Fact]
    public void Transfer_ReadsSourceDestinationAndLines()
    {
        var document = ValidAs(Transfer(Cellar, Shelf, TransferLine(LineA, Candle, "5"), TransferLine(LineB, Paper, "2.5")), MovementType.Transfer);

        Assert.Equal(Cellar, document.SourceLocationId);
        Assert.Equal(Shelf, document.DestinationLocationId);
        Assert.Equal<decimal?>([5m, 2.5m], document.Lines.Select(l => l.Quantity));
        Assert.All(document.Lines, l => Assert.Null(l.LocationId));
    }

    [Fact]
    public void Transfer_ReasonVendorLocationsAndCountsAreIgnored()
    {
        var body = Transfer(Cellar, Shelf, TransferLine(LineA, Candle, "1"));
        body["reasonId"] = Guid.NewGuid().ToString();
        body["vendorId"] = Vendor.ToString();
        body["locationIds"] = new JsonArray(JsonValue.Create(Shelf.ToString()));
        ((JsonObject)((JsonArray)body["lines"]!)[0]!)["counts"] = new JsonArray(new JsonObject { ["locationId"] = Shelf.ToString(), ["quantity"] = JsonValue.Create(1) });

        var document = ValidAs(body, MovementType.Transfer);

        Assert.Null(document.ReasonId);
        Assert.Null(document.VendorId);
        Assert.Empty(document.LocationIds);
        Assert.Empty(document.Lines[0].Counts);
    }

    [Fact]
    public void Transfer_WithoutSourceAndDestination_IsFineInADraft()
    {
        var document = ValidAs(Transfer(null, null, TransferLine(LineA, Candle)), MovementType.Transfer);

        Assert.Null(document.SourceLocationId);
        Assert.Null(document.DestinationLocationId);
    }

    [Fact]
    public void Transfer_SameSourceAndDestination_IsSameAsSource()
    {
        var parsed = ParseAs(Transfer(Cellar, Cellar, TransferLine(LineA, Candle, "1")), MovementType.Transfer);

        Assert.Equal(["sameAsSource"], parsed.Errors["destinationLocationId"]);
    }

    [Fact]
    public void Transfer_LocationThatIsNotAGuid_IsNotFound()
    {
        var body = Transfer(Cellar, Shelf, TransferLine(LineA, Candle, "1"));
        body["sourceLocationId"] = "nope";

        Assert.Equal(["notFound"], ParseAs(body, MovementType.Transfer).Errors["sourceLocationId"]);
    }

    [Fact]
    public void Transfer_EmptyCount_IsNoQuantityYet()
    {
        var document = ValidAs(Transfer(Cellar, Shelf, TransferLine(LineA, Candle)), MovementType.Transfer);

        Assert.Null(document.Lines[0].Quantity);
    }

    [Theory]
    [InlineData("0", "notPositive")]
    [InlineData("-1", "notPositive")]
    [InlineData("1.2345", "tooManyDecimals")]
    [InlineData("100000", "outOfRange")]
    [InlineData("\"3\"", "invalidNumber")]
    [InlineData("2.5", null)]
    public void Transfer_CountRules(string quantity, string? code)
    {
        var parsed = ParseAs(Transfer(Cellar, Shelf, TransferLine(LineA, Candle, quantity)), MovementType.Transfer);

        if (code is null)
        {
            Assert.True(parsed.IsValid);
        }
        else
        {
            Assert.Equal([code], parsed.Errors["lines[0].quantity"]);
        }
    }

    [Fact]
    public void Transfer_SameArticleTwice_IsDuplicate() =>
        Assert.Equal(["duplicate"], ParseAs(Transfer(Cellar, Shelf, TransferLine(LineA, Candle, "1"), TransferLine(LineB, Candle, "2")), MovementType.Transfer)
            .Errors["lines[1].articleId"]);

    private static StockMovement StoredTransfer()
    {
        var movement = new StockMovement
        {
            Id = Guid.NewGuid(),
            Type = MovementType.Transfer,
            ReasonId = Umlagerung,
            SourceLocationId = Cellar,
            DestinationLocationId = Shelf,
        };
        movement.Lines =
        [
            StoredQuantityLine(movement, LineA, 0, Candle, 5m),
            StoredQuantityLine(movement, LineB, 1, Paper, 2m),
        ];
        return movement;
    }

    private static StockMovementLine StoredQuantityLine(StockMovement movement, Guid id, short position, Guid article, decimal? quantity) => new()
    {
        Id = id,
        MovementId = movement.Id,
        Position = position,
        ArticleId = article,
        ArticleName = "x",
        Quantity = quantity,
    };

    [Fact]
    public void Diff_TransferOfTheSameDocument_ChangesNothing()
    {
        var body = Transfer(Cellar, Shelf, TransferLine(LineA, Candle, "5"), TransferLine(LineB, Paper, "2"));

        var diff = ValidAs(body, MovementType.Transfer).Diff(StoredTransfer());

        Assert.False(diff.HasChanges);
    }

    [Fact]
    public void Diff_TransferSourceOrDestination_AreHeaderChanges()
    {
        var other = Guid.NewGuid();
        var body = Transfer(other, Shelf, TransferLine(LineA, Candle, "5"), TransferLine(LineB, Paper, "2"));

        var diff = ValidAs(body, MovementType.Transfer).Diff(StoredTransfer());

        Assert.True(diff.Header.Source);
        Assert.False(diff.Header.Destination);
        Assert.False(diff.Header.Reason);
        Assert.Empty(diff.Changed);
    }

    [Fact]
    public void Diff_TransferQuantity_ChangesTheLine()
    {
        var body = Transfer(Cellar, Shelf, TransferLine(LineA, Candle, "3"), TransferLine(LineB, Paper, "2"));

        var diff = ValidAs(body, MovementType.Transfer).Diff(StoredTransfer());

        Assert.Equal([LineA], diff.Changed.Select(c => c.Stored.Id));
        Assert.Empty(diff.Added);
        Assert.Empty(diff.Removed);
    }

    // ---- correction (User story 6)

    private static readonly Guid Bewegungsgrund = Guid.Parse("0195f6a0-0000-7000-8000-00000000f001");

    private static JsonObject CorrectionLine(Guid id, Guid article, Guid? location, string? change = null, string? enteredAs = null, string? baseStock = null)
    {
        var line = new JsonObject { ["id"] = id.ToString(), ["articleId"] = article.ToString() };
        if (location is { } loc)
        {
            line["locationId"] = loc.ToString();
        }

        if (change is not null)
        {
            line["quantity"] = JsonNode.Parse(change);
        }

        if (enteredAs is not null)
        {
            line["enteredAs"] = enteredAs;
        }

        if (baseStock is not null)
        {
            line["baseStock"] = JsonNode.Parse(baseStock);
        }

        return line;
    }

    private static JsonObject Correction(Guid? reason, params JsonObject[] lines) => new()
    {
        ["reasonId"] = reason?.ToString(),
        ["lines"] = new JsonArray(lines.Select(l => (JsonNode)l).ToArray()),
    };

    [Fact]
    public void Correction_ReadsReasonAndLines()
    {
        var document = ValidAs(
            Correction(Bewegungsgrund, CorrectionLine(LineA, Candle, Shelf, "-2", "change", "10"), CorrectionLine(LineB, Paper, Cellar, "3", "newCount", "7")),
            MovementType.Correction);

        Assert.Equal(Bewegungsgrund, document.ReasonId);
        Assert.Equal([Shelf, Cellar], document.Lines.Select(l => l.LocationId));
        Assert.Equal<decimal?>([-2m, 3m], document.Lines.Select(l => l.Quantity));
        Assert.Equal<EnteredAs?>([EnteredAs.Change, EnteredAs.NewCount], document.Lines.Select(l => l.EnteredAs));
        Assert.Equal<decimal?>([10m, 7m], document.Lines.Select(l => l.BaseStock));
    }

    [Fact]
    public void Correction_NewCountIsBaseStockPlusChange()
    {
        var document = ValidAs(Correction(Bewegungsgrund, CorrectionLine(LineA, Candle, Shelf, "-12", "newCount", "10")), MovementType.Correction);

        Assert.Equal(-2m, document.Lines[0].NewCount);
    }

    [Fact]
    public void Correction_NullReasonIsFineInADraft() =>
        Assert.Null(ValidAs(Correction(null), MovementType.Correction).ReasonId);

    [Fact]
    public void Correction_ReasonThatIsNotAGuid_IsNotFound()
    {
        var body = Correction(null);
        body["reasonId"] = "nope";

        Assert.Equal(["notFound"], ParseAs(body, MovementType.Correction).Errors["reasonId"]);
    }

    [Fact]
    public void Correction_IgnoresVendorLocationsAndSources()
    {
        var body = Correction(Bewegungsgrund, CorrectionLine(LineA, Candle, Shelf, "1", "change"));
        body["vendorId"] = Vendor.ToString();
        body["locationIds"] = new JsonArray(JsonValue.Create(Shelf.ToString()));
        body["sourceLocationId"] = Cellar.ToString();

        var document = ValidAs(body, MovementType.Correction);

        Assert.Null(document.VendorId);
        Assert.Empty(document.LocationIds);
        Assert.Null(document.SourceLocationId);
    }

    [Fact]
    public void Correction_LineNeedsLocation()
    {
        var parsed = ParseAs(Correction(Bewegungsgrund, CorrectionLine(LineA, Candle, null, "1", "change")), MovementType.Correction);

        Assert.Equal(["required"], parsed.Errors["lines[0].locationId"]);
    }

    [Fact]
    public void Correction_LineWithAChangeNeedsHowItWasEntered()
    {
        var parsed = ParseAs(Correction(Bewegungsgrund, CorrectionLine(LineA, Candle, Shelf, "1")), MovementType.Correction);

        Assert.Equal(["required"], parsed.Errors["lines[0].enteredAs"]);
    }

    [Fact]
    public void Correction_EnteredAsIsChangeOrNewCount()
    {
        var parsed = ParseAs(Correction(Bewegungsgrund, CorrectionLine(LineA, Candle, Shelf, "1", "fixed", "1")), MovementType.Correction);

        Assert.Equal(["invalidValue"], parsed.Errors["lines[0].enteredAs"]);
    }

    [Fact]
    public void Correction_NewCountNeedsTheStockItWasEnteredAgainst()
    {
        var parsed = ParseAs(Correction(Bewegungsgrund, CorrectionLine(LineA, Candle, Shelf, "1", "newCount")), MovementType.Correction);

        Assert.Equal(["required"], parsed.Errors["lines[0].baseStock"]);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-2.5")]
    [InlineData("3")]
    public void Correction_ChangesOfAnySignAndZeroAreHeldInADraft(string change)
    {
        var document = ValidAs(Correction(Bewegungsgrund, CorrectionLine(LineA, Candle, Shelf, change, "change")), MovementType.Correction);

        Assert.Equal(JsonNode.Parse(change)!.GetValue<decimal>(), document.Lines[0].Quantity);
    }

    [Theory]
    [InlineData("1.2345", "tooManyDecimals")]
    [InlineData("100000", "outOfRange")]
    [InlineData("\"3\"", "invalidNumber")]
    public void Correction_QuantityRules(string change, string code)
    {
        var parsed = ParseAs(Correction(Bewegungsgrund, CorrectionLine(LineA, Candle, Shelf, change, "change")), MovementType.Correction);

        Assert.Equal([code], parsed.Errors["lines[0].quantity"]);
    }

    [Fact]
    public void Correction_SameArticleAtTheSameLocationIsDuplicate_AtAnotherLocationIsFine()
    {
        var duplicate = ParseAs(
            Correction(Bewegungsgrund, CorrectionLine(LineA, Candle, Shelf, "1", "change"), CorrectionLine(LineB, Candle, Shelf, "2", "change")),
            MovementType.Correction);
        var otherLocation = ValidAs(
            Correction(Bewegungsgrund, CorrectionLine(LineA, Candle, Shelf, "1", "change"), CorrectionLine(LineB, Candle, Cellar, "2", "change")),
            MovementType.Correction);

        Assert.Equal(["duplicate"], duplicate.Errors["lines[1].articleId"]);
        Assert.Equal(2, otherLocation.Lines.Count);
    }

    private static StockMovement StoredCorrection()
    {
        var movement = new StockMovement
        {
            Id = Guid.NewGuid(),
            Type = MovementType.Correction,
            ReasonId = Bewegungsgrund,
        };
        movement.Lines =
        [
            StoredCorrectionLine(movement, LineA, 0, Candle, Shelf, -2m, EnteredAs.Change, 10m),
            StoredCorrectionLine(movement, LineB, 1, Paper, Cellar, 3m, EnteredAs.NewCount, 7m),
        ];
        return movement;
    }

    private static StockMovementLine StoredCorrectionLine(StockMovement movement, Guid id, short position, Guid article, Guid location, decimal quantity, EnteredAs entered, decimal baseStock) => new()
    {
        Id = id,
        MovementId = movement.Id,
        Position = position,
        ArticleId = article,
        ArticleName = "x",
        LocationId = location,
        Quantity = quantity,
        EnteredAs = entered,
        BaseStock = baseStock,
    };

    private static JsonObject SameCorrection() => Correction(
        Bewegungsgrund,
        CorrectionLine(LineA, Candle, Shelf, "-2", "change", "10"),
        CorrectionLine(LineB, Paper, Cellar, "3", "newCount", "7"));

    [Fact]
    public void Diff_OfTheSameCorrection_ChangesNothing() =>
        Assert.False(ValidAs(SameCorrection(), MovementType.Correction).Diff(StoredCorrection()).HasChanges);

    [Fact]
    public void Diff_CorrectionReason_IsAHeaderChange()
    {
        var body = SameCorrection();
        body["reasonId"] = Guid.NewGuid().ToString();

        var diff = ValidAs(body, MovementType.Correction).Diff(StoredCorrection());

        Assert.True(diff.Header.Reason);
        Assert.False(diff.Header.Source);
    }

    [Fact]
    public void Diff_CorrectionLocationOfALine_IsRemovedAndAdded()
    {
        var body = Correction(
            Bewegungsgrund,
            CorrectionLine(LineA, Candle, Cellar, "-2", "change", "10"),
            CorrectionLine(LineB, Paper, Cellar, "3", "newCount", "7"));

        var diff = ValidAs(body, MovementType.Correction).Diff(StoredCorrection());

        Assert.Equal([LineA], diff.Removed.Select(l => l.Id));
        Assert.Equal([LineA], diff.Added.Select(l => l.Id));
        Assert.Empty(diff.Changed);
    }

    [Fact]
    public void Diff_CorrectionBaseStockOrChange_ChangesTheLine()
    {
        var restocked = Correction(
            Bewegungsgrund,
            CorrectionLine(LineA, Candle, Shelf, "-2", "change", "11"),
            CorrectionLine(LineB, Paper, Cellar, "3", "newCount", "7"));

        var diff = ValidAs(restocked, MovementType.Correction).Diff(StoredCorrection());

        Assert.Equal([LineA], diff.Changed.Select(c => c.Stored.Id));
    }
}
