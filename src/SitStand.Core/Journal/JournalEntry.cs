using System.Text.Json;
using System.Text.Json.Serialization;
using SitStand.Core.Model;

namespace SitStand.Core.Journal;

/// <summary>
/// The persisted form of the timeline: an append-only stream of facts. Segments and reminders are
/// never rewritten on disk; a change is a new entry. <see cref="ActivityHistory"/> folds the stream
/// back into <see cref="Segment"/> and <see cref="Reminder"/> objects.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(SegmentOpened), "segment-opened")]
[JsonDerivedType(typeof(SegmentClosed), "segment-closed")]
[JsonDerivedType(typeof(ReminderFired), "reminder-fired")]
[JsonDerivedType(typeof(ReminderResponded), "reminder-responded")]
public abstract record JournalEntry(DateTimeOffset At);

public sealed record SegmentOpened(Guid SegmentId, Activity Activity, DateTimeOffset At, SegmentSource Source)
    : JournalEntry(At);

public sealed record SegmentClosed(Guid SegmentId, DateTimeOffset At, SegmentSource Source)
    : JournalEntry(At);

/// <remarks>
/// <see cref="Kind"/> is left out of the line when it is <see cref="ReminderKind.Break"/>, so break reminders are
/// written exactly as before, and lines written before kinds existed read back as break reminders.
/// <see cref="Suggestion"/> is the exercise a standing exercise reminder showed. It is left out when there is none, and
/// lines from before it was recorded simply don't say.
/// </remarks>
public sealed record ReminderFired(
    Guid ReminderId,
    DateTimeOffset At,
    Activity Activity,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ReminderKind Kind = ReminderKind.Break,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Suggestion = null)
    : JournalEntry(At);

public sealed record ReminderResponded(Guid ReminderId, DateTimeOffset At, ReminderResponse Response)
    : JournalEntry(At);

public static class JournalJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
        // Hand-edited files shouldn't break because someone moved the "type" property.
        AllowOutOfOrderMetadataProperties = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>One JSON object on one line, suitable for appending to a .jsonl file.</summary>
    public static string Serialize(JournalEntry entry) => JsonSerializer.Serialize(entry, Options);

    public static JournalEntry? Deserialize(string line) =>
        string.IsNullOrWhiteSpace(line) ? null : JsonSerializer.Deserialize<JournalEntry>(line, Options);
}
