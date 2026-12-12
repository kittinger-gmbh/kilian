using System.Text;
using System.Text.Json.Nodes;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.Vendors;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kilian.Api.UnitTests.Hosting;

/// <summary>
/// The pipeline is tested without a database: the context is built on a connection string that is never opened, and the
/// save step is replaced through <see cref="ResourceSpec{TEntity}.Save"/>. SQL Server errors (unique and foreign key violations)
/// and the transaction envelope are covered by the Vendor integration tests against the real database.
/// </summary>
public sealed class ResourceUpdatePipelineTests
{
    private static Vendor NewVendor(string name = "old", bool isActive = true) =>
        new() { Name = name, IsActive = isActive, RowVersion = [0, 0, 0, 0, 0, 0, 0, 1] };

    private sealed record NameInput(string? Name);

    private sealed class Probe
    {
        public Vendor? Stored { get; set; }
        public int Saves { get; set; }
        public Exception? SaveThrows { get; set; }
        public bool StillExists { get; set; }
        public List<string> Logged { get; } = [];
    }

    private static KilianDbContext NewContext() =>
        new(new DbContextOptionsBuilder<KilianDbContext>().UseSqlServer("Server=unused;Database=unused").Options);

    private static ResourceSpec<Vendor> Spec(Probe probe) => new()
    {
        EntityType = HistoryEntityType.Vendor,
        LogCategory = "Test",
        Load = (_, _, _) => Task.FromResult(probe.Stored),
        Exists = (_, _, _) => Task.FromResult(probe.StillExists),
        RowVersion = item => item.RowVersion,
        Respond = (item, _) => Task.FromResult(Results.Ok(new { item.Name, item.IsActive })),
        Log = (_, id, historyEvent) => probe.Logged.Add($"{id} {historyEvent}"),
        Save = (_, _) =>
        {
            probe.Saves++;
            return probe.SaveThrows is null ? Task.CompletedTask : Task.FromException(probe.SaveThrows);
        },
    };

    private static UpdateSteps<Vendor, NameInput> UpdateSteps(List<string>? conflictCalls = null, IResult? conflict = null) => new()
    {
        Read = async (request, ct) => await JsonBody.ReadObjectAsync(request, ct) is { } root ? new NameInput(JsonBody.GetString(root, "name")) : null,
        Validate = input => string.IsNullOrEmpty(input.Name)
            ? new Dictionary<string, string[]> { ["name"] = ["required"] }
            : new Dictionary<string, string[]>(),
        Apply = (item, input) =>
        {
            IReadOnlyList<HistoryChange> changes = item.Name == input.Name
                ? []
                : [new HistoryChange("name", JsonValue.Create(item.Name), JsonValue.Create(input.Name))];
            item.Name = input.Name!;
            return changes;
        },
        Conflict = (_, _, _, _) =>
        {
            conflictCalls?.Add("conflict");
            return Task.FromResult(conflict);
        },
        OnUniqueViolation = () => Results.Conflict("duplicate"),
    };

    private static ActiveSteps<Vendor> ActiveSteps() => new()
    {
        IsActive = item => item.IsActive,
        Apply = (item, isActive) =>
        {
            item.IsActive = isActive;
            return [new HistoryChange("isActive", JsonValue.Create(!isActive), JsonValue.Create(isActive))];
        },
    };

    private static DeleteSteps<Vendor> DeleteSteps(IResult? refusal = null, IResult? onForeignKey = null) => new()
    {
        Refuse = (_, _, _, _) => Task.FromResult(refusal),
        Deleted = item => [new HistoryChange("name", JsonValue.Create(item.Name), null)],
        OnForeignKey = (_, _, _) => Task.FromResult(onForeignKey),
    };

    private static DefaultHttpContext Request(string? ifMatch, string? body = null, string contentType = "application/json")
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        if (ifMatch is not null)
        {
            context.Request.Headers.IfMatch = ifMatch;
        }

        if (body is not null)
        {
            context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
            context.Request.ContentType = contentType;
        }

        return context;
    }

    private static string Etag(Vendor item) => ETags.Format(item.RowVersion);

    private static int Status(IResult result) => result switch
    {
        IStatusCodeHttpResult { StatusCode: { } code } => code,
        _ => throw new InvalidOperationException($"No status code on {result.GetType().Name}."),
    };

    private static Task<IResult> Update(DefaultHttpContext context, KilianDbContext db, Probe probe, UpdateSteps<Vendor, NameInput>? steps = null) =>
        ResourceUpdatePipeline.UpdateAsync(context, db, TimeProvider.System, NullLoggerFactory.Instance, Guid.NewGuid(), Spec(probe), steps ?? UpdateSteps(), CancellationToken.None);

    private static Task<IResult> SetActive(DefaultHttpContext context, KilianDbContext db, Probe probe, ActiveSteps<Vendor>? steps = null) =>
        ResourceUpdatePipeline.SetActiveAsync(context, db, TimeProvider.System, NullLoggerFactory.Instance, Guid.NewGuid(), Spec(probe), steps ?? ActiveSteps(), CancellationToken.None);

    private static Task<IResult> Delete(DefaultHttpContext context, KilianDbContext db, Probe probe, DeleteSteps<Vendor>? steps = null) =>
        ResourceUpdatePipeline.DeleteAsync(context, db, TimeProvider.System, NullLoggerFactory.Instance, Guid.NewGuid(), Spec(probe), steps ?? DeleteSteps(), CancellationToken.None);

    [Fact]
    public async Task Update_MissingRow_Is404()
    {
        await using var db = NewContext();

        var result = await Update(Request("\"0000000000000001\"", "{}"), db, new Probe());

        Assert.Equal(404, Status(result));
    }

    [Theory]
    [InlineData(null, 428)]
    [InlineData("*", 428)]
    [InlineData("garbage", 412)]
    [InlineData("\"00000000000000FF\"", 412)]
    public async Task Update_IfMatchPrecondition_ComesBeforeTheBody(string? ifMatch, int expected)
    {
        await using var db = NewContext();
        var probe = new Probe { Stored = NewVendor() };

        var result = await Update(Request(ifMatch, "not json"), db, probe);

        Assert.Equal(expected, Status(result));
        Assert.Equal(0, probe.Saves);
    }

    [Fact]
    public async Task Update_NotJsonContentType_Is415()
    {
        await using var db = NewContext();
        var probe = new Probe { Stored = NewVendor() };

        var result = await Update(Request(Etag(probe.Stored), "{}", "text/plain"), db, probe);

        Assert.Equal(415, Status(result));
    }

    [Fact]
    public async Task Update_BodyThatIsNotAnObject_Is400()
    {
        await using var db = NewContext();
        var probe = new Probe { Stored = NewVendor() };

        var result = await Update(Request(Etag(probe.Stored), "[1]"), db, probe);

        Assert.Equal(400, Status(result));
    }

    [Fact]
    public async Task Update_InvalidInput_IsValidationProblemAndDoesNotSave()
    {
        await using var db = NewContext();
        var probe = new Probe { Stored = NewVendor() };

        var result = await Update(Request(Etag(probe.Stored), "{\"name\":\"\"}"), db, probe);

        Assert.Equal(400, Status(result));
        Assert.Equal(0, probe.Saves);
    }

    [Fact]
    public async Task Update_NoChange_SavesNothingWritesNoHistoryAndKeepsTheETag()
    {
        await using var db = NewContext();
        var probe = new Probe { Stored = NewVendor(name: "same") };
        var context = Request(Etag(probe.Stored), "{\"name\":\"same\"}");
        var conflictCalls = new List<string>();

        var result = await Update(context, db, probe, UpdateSteps(conflictCalls));

        Assert.Equal(200, Status(result));
        Assert.Equal(Etag(probe.Stored), context.Response.Headers.ETag.ToString());
        Assert.Equal(0, probe.Saves);
        Assert.Empty(db.ChangeTracker.Entries<HistoryEntry>());
        Assert.Empty(conflictCalls);
        Assert.Empty(probe.Logged);
    }

    [Fact]
    public async Task Update_Conflict_IsReturnedBeforeAnythingIsWritten()
    {
        await using var db = NewContext();
        var probe = new Probe { Stored = NewVendor() };

        var result = await Update(Request(Etag(probe.Stored), "{\"name\":\"new\"}"), db, probe, UpdateSteps(conflict: Results.Conflict("taken")));

        Assert.Equal(409, Status(result));
        Assert.Equal(0, probe.Saves);
        Assert.Empty(db.ChangeTracker.Entries<HistoryEntry>());
    }

    [Fact]
    public async Task Update_Change_AddsOneHistoryEntrySavesOnceLogsAndReturnsTheETag()
    {
        await using var db = NewContext();
        var probe = new Probe { Stored = NewVendor() };
        var context = Request(Etag(probe.Stored), "{\"name\":\"new\"}");

        var result = await Update(context, db, probe);

        Assert.Equal(200, Status(result));
        Assert.Equal("new", probe.Stored.Name);
        Assert.Equal(1, probe.Saves);
        var entry = Assert.Single(db.ChangeTracker.Entries<HistoryEntry>()).Entity;
        Assert.Equal(HistoryEvent.Changed, entry.Event);
        Assert.Equal(HistoryEntityType.Vendor, entry.EntityType);
        Assert.Equal(Etag(probe.Stored), context.Response.Headers.ETag.ToString());
        Assert.Equal([$"{entry.EntityId} {HistoryEvent.Changed}"], probe.Logged);
    }

    [Theory]
    [InlineData(true, 412)]
    [InlineData(false, 404)]
    public async Task Update_ConcurrentChange_Is412WhenTheRowStillExistsElse404(bool stillExists, int expected)
    {
        await using var db = NewContext();
        var probe = new Probe { Stored = NewVendor(), SaveThrows = new DbUpdateConcurrencyException(), StillExists = stillExists };

        var result = await Update(Request(Etag(probe.Stored), "{\"name\":\"new\"}"), db, probe);

        Assert.Equal(expected, Status(result));
        Assert.Empty(probe.Logged);
    }

    [Fact]
    public async Task SetActive_MissingIsActive_Is400WithRequired()
    {
        await using var db = NewContext();
        var probe = new Probe { Stored = NewVendor() };

        var result = await SetActive(Request(Etag(probe.Stored), "{}"), db, probe);

        Assert.Equal(400, Status(result));
        Assert.Equal(0, probe.Saves);
    }

    [Fact]
    public async Task SetActive_SameValue_IsANoOpWithTheSameETag()
    {
        await using var db = NewContext();
        var probe = new Probe { Stored = NewVendor(isActive: true) };
        var context = Request(Etag(probe.Stored), "{\"isActive\":true}");

        var result = await SetActive(context, db, probe);

        Assert.Equal(200, Status(result));
        Assert.Equal(Etag(probe.Stored), context.Response.Headers.ETag.ToString());
        Assert.Equal(0, probe.Saves);
        Assert.Empty(db.ChangeTracker.Entries<HistoryEntry>());
    }

    [Theory]
    [InlineData(false, HistoryEvent.Deactivated)]
    [InlineData(true, HistoryEvent.Reactivated)]
    public async Task SetActive_Change_WritesTheDeactivatedOrReactivatedEvent(bool target, HistoryEvent expected)
    {
        await using var db = NewContext();
        var probe = new Probe { Stored = NewVendor(isActive: !target) };

        var result = await SetActive(Request(Etag(probe.Stored), $"{{\"isActive\":{target.ToString().ToLowerInvariant()}}}"), db, probe);

        Assert.Equal(200, Status(result));
        Assert.Equal(target, probe.Stored.IsActive);
        Assert.Equal(expected, Assert.Single(db.ChangeTracker.Entries<HistoryEntry>()).Entity.Event);
        Assert.Equal(1, probe.Saves);
    }

    [Fact]
    public async Task SetActive_ConcurrentDelete_Is404()
    {
        await using var db = NewContext();
        var probe = new Probe { Stored = NewVendor(), SaveThrows = new DbUpdateConcurrencyException(), StillExists = false };

        var result = await SetActive(Request(Etag(probe.Stored), "{\"isActive\":false}"), db, probe);

        Assert.Equal(404, Status(result));
    }

    [Fact]
    public async Task Delete_NeedsMatchingIfMatch()
    {
        await using var db = NewContext();
        var probe = new Probe { Stored = NewVendor() };

        Assert.Equal(428, Status(await Delete(Request(null), db, probe)));
        Assert.Equal(412, Status(await Delete(Request("\"00000000000000FF\""), db, probe)));
        Assert.Equal(0, probe.Saves);
    }

    [Fact]
    public async Task Delete_Refusal_IsReturnedBeforeAnythingIsWritten()
    {
        await using var db = NewContext();
        var probe = new Probe { Stored = NewVendor() };

        var result = await Delete(Request(Etag(probe.Stored)), db, probe, DeleteSteps(refusal: Results.Conflict("inUse")));

        Assert.Equal(409, Status(result));
        Assert.Equal(0, probe.Saves);
    }

    [Fact]
    public async Task Delete_Success_Is204WithOneHistoryEntryAndALogLine()
    {
        await using var db = NewContext();
        var probe = new Probe { Stored = NewVendor() };

        var result = await Delete(Request(Etag(probe.Stored)), db, probe);

        Assert.Equal(204, Status(result));
        Assert.Equal(1, probe.Saves);
        var entry = Assert.Single(db.ChangeTracker.Entries<HistoryEntry>()).Entity;
        Assert.Equal(HistoryEvent.Deleted, entry.Event);
        Assert.Single(probe.Logged);
        Assert.EndsWith($" {HistoryEvent.Deleted}", probe.Logged[0], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, 412)]
    [InlineData(false, 404)]
    public async Task Delete_ConcurrentChange_Is412WhenTheRowStillExistsElse404(bool stillExists, int expected)
    {
        await using var db = NewContext();
        var probe = new Probe { Stored = NewVendor(), SaveThrows = new DbUpdateConcurrencyException(), StillExists = stillExists };

        var result = await Delete(Request(Etag(probe.Stored)), db, probe);

        Assert.Equal(expected, Status(result));
        Assert.Empty(probe.Logged);
    }

    [Fact]
    public async Task Update_Check_RefusesBeforeTheDiffEvenWhenNothingChanged()
    {
        await using var db = NewContext();
        var probe = new Probe { Stored = NewVendor(name: "same") };
        var calls = new List<string>();
        var steps = UpdateSteps(calls) with { Check = (_, _, _, _) => Task.FromResult<IResult?>(Results.Conflict("locked")) };

        var result = await Update(Request(Etag(probe.Stored), "{\"name\":\"same\"}"), db, probe, steps);

        Assert.Equal(409, Status(result));
        Assert.Empty(calls);
        Assert.Equal(0, probe.Saves);
    }

    [Fact]
    public async Task Update_Check_RunsAfterValidationAndBeforeApply()
    {
        await using var db = NewContext();
        var probe = new Probe { Stored = NewVendor() };
        var order = new List<string>();
        var steps = UpdateSteps() with
        {
            Validate = input => { order.Add("validate"); return new Dictionary<string, string[]>(); },
            Check = (_, _, _, _) => { order.Add("check"); return Task.FromResult<IResult?>(null); },
            Apply = (item, input) => { order.Add("apply"); item.Name = input.Name!; return [new HistoryChange("name", null, JsonValue.Create(input.Name))]; },
        };

        var result = await Update(Request(Etag(probe.Stored), "{\"name\":\"new\"}"), db, probe, steps);

        Assert.Equal(200, Status(result));
        Assert.Equal(["validate", "check", "apply"], order);
    }

    [Fact]
    public async Task Update_InvalidInput_SkipsTheCheck()
    {
        await using var db = NewContext();
        var probe = new Probe { Stored = NewVendor() };
        var checks = 0;
        var steps = UpdateSteps() with { Check = (_, _, _, _) => { checks++; return Task.FromResult<IResult?>(null); } };

        var result = await Update(Request(Etag(probe.Stored), "{\"name\":\"\"}"), db, probe, steps);

        Assert.Equal(400, Status(result));
        Assert.Equal(0, checks);
    }

    [Fact]
    public async Task SetActive_Refuse_IsReturnedAfterTheNoOpCheckAndBeforeAnythingIsWritten()
    {
        await using var db = NewContext();
        var probe = new Probe { Stored = NewVendor(isActive: true) };
        var seen = new List<bool>();
        var steps = ActiveSteps() with
        {
            Refuse = (_, _, isActive, _) =>
            {
                seen.Add(isActive);
                return Task.FromResult<IResult?>(Results.Conflict("blocked"));
            },
        };

        var noOp = await SetActive(Request(Etag(probe.Stored), "{\"isActive\":true}"), db, probe, steps);
        var refused = await SetActive(Request(Etag(probe.Stored), "{\"isActive\":false}"), db, probe, steps);

        Assert.Equal(200, Status(noOp));
        Assert.Equal(409, Status(refused));
        Assert.Equal([false], seen);
        Assert.Equal(0, probe.Saves);
        Assert.True(probe.Stored.IsActive);
    }

    [Fact]
    public async Task AfterSave_RunsOnceAfterTheSaveForUpdateSetActiveAndDelete()
    {
        await using var db = NewContext();
        var probe = new Probe { Stored = NewVendor() };
        var order = new List<string>();
        var spec = Spec(probe) with
        {
            Save = (_, _) => { order.Add("save"); return Task.CompletedTask; },
            AfterSave = (_, _, _) => { order.Add("afterSave"); return Task.CompletedTask; },
        };

        await ResourceUpdatePipeline.UpdateAsync(Request(Etag(probe.Stored), "{\"name\":\"new\"}"), db, TimeProvider.System, NullLoggerFactory.Instance, Guid.NewGuid(), spec, UpdateSteps(), CancellationToken.None);
        await ResourceUpdatePipeline.SetActiveAsync(Request(Etag(probe.Stored), "{\"isActive\":false}"), db, TimeProvider.System, NullLoggerFactory.Instance, Guid.NewGuid(), spec, ActiveSteps(), CancellationToken.None);
        await ResourceUpdatePipeline.DeleteAsync(Request(Etag(probe.Stored)), db, TimeProvider.System, NullLoggerFactory.Instance, Guid.NewGuid(), spec, DeleteSteps(), CancellationToken.None);

        Assert.Equal(["save", "afterSave", "save", "afterSave", "save", "afterSave"], order);
    }

    [Theory]
    [InlineData(true, 412)]
    [InlineData(false, 404)]
    public async Task AfterSave_ConcurrencyException_IsALostRace(bool stillExists, int expected)
    {
        await using var db = NewContext();
        var probe = new Probe { Stored = NewVendor(), StillExists = stillExists };
        var spec = Spec(probe) with { AfterSave = (_, _, _) => Task.FromException(new DbUpdateConcurrencyException()) };

        var result = await ResourceUpdatePipeline.DeleteAsync(Request(Etag(probe.Stored)), db, TimeProvider.System, NullLoggerFactory.Instance, Guid.NewGuid(), spec, DeleteSteps(), CancellationToken.None);

        Assert.Equal(expected, Status(result));
        Assert.Empty(probe.Logged);
    }

    [Fact]
    public async Task Update_WithoutRespond_IsAnError()
    {
        await using var db = NewContext();
        var probe = new Probe { Stored = NewVendor(name: "same") };
        var spec = Spec(probe) with { Respond = null };

        await Assert.ThrowsAsync<InvalidOperationException>(() => ResourceUpdatePipeline.UpdateAsync(
            Request(Etag(probe.Stored), "{\"name\":\"same\"}"), db, TimeProvider.System, NullLoggerFactory.Instance, Guid.NewGuid(), spec, UpdateSteps(), CancellationToken.None));
    }
}
