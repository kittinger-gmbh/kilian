using System.Text.Json.Serialization;

namespace Kilian.Api.History;

/// <summary>When, and for Admins by whom, something happened. <see cref="By"/> is omitted for callers without the kind's <c>manage</c> permission.</summary>
public sealed record ChangeStamp(DateTimeOffset At, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? By);

/// <summary>The category an Admin acted on when this entry was cascaded from it.</summary>
public sealed record CausedBy(Guid Id, string DisplayName);

/// <summary>The <c>HistoryEntry</c> schema. Deliberately has no actor id.</summary>
public sealed record HistoryEntryResponse(
    long Id,
    [property: JsonConverter(typeof(JsonStringEnumConverter))] HistoryEvent Event,
    DateTimeOffset OccurredAt,
    string By,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CausedBy? CausedBy,
    IReadOnlyList<HistoryChange> Changes);
