using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SitStand.Core;

/// <summary>User-tunable behaviour. Persisted as settings.json; everything has a sensible default.</summary>
public sealed record TrackerSettings
{
    /// <summary>How long you may sit before a reminder fires.</summary>
    public TimeSpan SittingReminderInterval { get; init; } = TimeSpan.FromMinutes(50);

    /// <summary>
    /// How long you may stand still before a reminder fires. Static standing is also sedentary, so
    /// standing does not switch reminders off — it just gets a longer leash. Null disables it.
    /// </summary>
    public TimeSpan? StandingReminderInterval { get; init; } = TimeSpan.FromMinutes(90);

    /// <summary>
    /// How long you can be in I'm Moving before a check-in asks whether you're still moving, and how long
    /// Still Moving (or an unanswered check-in) waits before asking again. Null disables it.
    /// </summary>
    public TimeSpan? MovingReminderInterval { get; init; } = TimeSpan.FromMinutes(90);

    /// <summary>
    /// How often, while standing, a reminder suggests some movement or gentle exercise. Repeats for as long as you
    /// keep standing. Runs alongside <see cref="StandingReminderInterval"/>; when both are due together only the
    /// standing reminder is shown. Null disables it.
    /// </summary>
    public TimeSpan? StandingExerciseReminderInterval { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>
    /// The exercise suggestions, shown one per standing exercise reminder in shuffled order (see
    /// <see cref="ExerciseRotation"/>). Empty (or null) shows none.
    /// </summary>
    public TextList ExerciseSuggestions { get; init; } = DefaultExerciseSuggestions;

    /// <summary>
    /// Which of <see cref="ExerciseSuggestions"/> are switched off. They stay in that list, so they keep their place,
    /// and so a version of the app from before this setting still reads the file.
    /// </summary>
    public TextList DisabledExerciseSuggestions { get; init; } = TextList.Empty;

    /// <summary>The suggestions a reminder can show: no blanks, no repeats, nothing that is switched off.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> EnabledExerciseSuggestions =>
        ExerciseRotation.Usable(ExerciseSuggestions)
            .Except(ExerciseRotation.Usable(DisabledExerciseSuggestions), ExerciseRotation.SameExercise)
            .ToArray();

    public static TextList DefaultExerciseSuggestions { get; } = new(
    [
        "March in place.",
        "Gently stretch your legs.",
        "Touch or reach toward your toes, as comfortable.",
        "Do some calf raises.",
        "Alternate lifting your knees.",
        "Shift your weight from side to side.",
        "Take a short walk.",
        "Do some gentle squats.",
    ]);

    /// <summary>How long a snooze pushes the next reminder out. Also used as the re-nag delay after an ignored reminder.</summary>
    public TimeSpan SnoozeDuration { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>How long a reminder waits for a response before it is recorded as Ignored.</summary>
    public TimeSpan ReminderTimeout { get; init; } = TimeSpan.FromMinutes(3);

    /// <summary>
    /// A silence between ticks longer than this means the machine slept, was suspended, or the app was
    /// not running. The open segment is closed at the last tick and the gap is recorded as Away.
    /// </summary>
    public TimeSpan GapThreshold { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Default length for "Pause reminders" from the menu.</summary>
    public TimeSpan PauseDuration { get; init; } = TimeSpan.FromHours(1);

    /// <summary>
    /// Where one day ends and the next begins, in local time. 04:00 means a session at 1 a.m. belongs to
    /// the previous day, which is usually what late-night work means.
    /// </summary>
    public TimeOnly DayStartsAt { get; init; } = new(4, 0);

    /// <summary>When reminders are allowed to fire. Tracking always runs; only reminders are gated. Null means always.</summary>
    public ActiveHours? ActiveHours { get; init; }

    public static TrackerSettings Default { get; } = new();

    public void Validate()
    {
        if (SittingReminderInterval <= TimeSpan.Zero) throw Invalid(nameof(SittingReminderInterval), "must be positive");
        if (StandingReminderInterval is { } s && s <= TimeSpan.Zero) throw Invalid(nameof(StandingReminderInterval), "must be positive or null");
        if (MovingReminderInterval is { } m && m <= TimeSpan.Zero) throw Invalid(nameof(MovingReminderInterval), "must be positive or null");
        if (StandingExerciseReminderInterval is { } e && e <= TimeSpan.Zero) throw Invalid(nameof(StandingExerciseReminderInterval), "must be positive or null");
        if (SnoozeDuration <= TimeSpan.Zero) throw Invalid(nameof(SnoozeDuration), "must be positive");
        if (ReminderTimeout <= TimeSpan.Zero) throw Invalid(nameof(ReminderTimeout), "must be positive");
        if (GapThreshold < TimeSpan.FromSeconds(30)) throw Invalid(nameof(GapThreshold), "must be at least 30 seconds");
        if (PauseDuration <= TimeSpan.Zero) throw Invalid(nameof(PauseDuration), "must be positive");
        ActiveHours?.Validate();

        static ArgumentException Invalid(string name, string why) => new($"{name} {why}.", name);
    }

    // Nulls are written on purpose: "standingReminderInterval": null is how you turn standing reminders off,
    // and omitting it would silently fall back to the default on the next load.
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        // A local file that people read and edit: keep apostrophes and accents as typed rather than as escape codes.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };
}

[Flags]
public enum ActiveDays
{
    None = 0,
    Sunday = 1 << 0,
    Monday = 1 << 1,
    Tuesday = 1 << 2,
    Wednesday = 1 << 3,
    Thursday = 1 << 4,
    Friday = 1 << 5,
    Saturday = 1 << 6,
    Weekdays = Monday | Tuesday | Wednesday | Thursday | Friday,
    Weekend = Saturday | Sunday,
    EveryDay = Weekdays | Weekend,
}

/// <summary>A daily time range on selected days. Supports ranges that cross midnight (Start > End).</summary>
public sealed record ActiveHours(TimeOnly Start, TimeOnly End, ActiveDays Days = ActiveDays.Weekdays)
{
    public bool Contains(DateTime local)
    {
        var today = (ActiveDays)(1 << (int)local.DayOfWeek);
        if (!Days.HasFlag(today)) return false;

        var t = TimeOnly.FromDateTime(local);
        return Start <= End
            ? t >= Start && t < End
            : t >= Start || t < End;
    }

    public void Validate()
    {
        if (Start == End) throw new ArgumentException("ActiveHours.Start and End must differ.", nameof(ActiveHours));
        if (Days == ActiveDays.None) throw new ArgumentException("ActiveHours.Days must include at least one day.", nameof(ActiveHours));
    }
}
