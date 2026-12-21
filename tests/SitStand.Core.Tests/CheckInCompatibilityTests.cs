using System.Text.Json;
using SitStand.Core.Journal;
using SitStand.Core.Model;
using SitStand.Storage;

namespace SitStand.Core.Tests;

/// <summary>The new reminder kinds must read existing journals and settings files, and leave old-style entries unchanged.</summary>
public sealed class CheckInCompatibilityTests : IDisposable
{
    private static readonly DateTimeOffset At = new(2026, 9, 28, 9, 50, 0, TimeSpan.FromHours(-4));
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "SitStand.Tests", Guid.NewGuid().ToString("N"));

    public CheckInCompatibilityTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    [Fact]
    public void Journal_lines_written_before_reminder_kinds_read_back_as_break_reminders()
    {
        var line = """{"type":"reminder-fired","reminderId":"00000000-0000-0000-0000-000000000001","at":"2026-09-28T09:50:00-04:00","activity":"Sitting"}""";

        var entry = Assert.IsType<ReminderFired>(JournalJson.Deserialize(line));
        Assert.Equal(ReminderKind.Break, entry.Kind);

        var history = ActivityHistory.FromEntries([entry]);
        Assert.Equal(ReminderKind.Break, history.PendingReminder?.Kind);
    }

    [Fact]
    public void Break_reminder_lines_are_written_exactly_as_before()
    {
        var line = JournalJson.Serialize(new ReminderFired(Guid.Empty, At, Activity.Sitting));

        // Captured from main before reminder kinds existed.
        Assert.Equal("""{"type":"reminder-fired","reminderId":"00000000-0000-0000-0000-000000000000","activity":"Sitting","at":"2026-09-28T09:50:00-04:00"}""", line);
    }

    [Fact]
    public void Check_in_kinds_and_their_responses_round_trip()
    {
        var (moving, standing) = (Guid.NewGuid(), Guid.NewGuid());
        var entries = new JournalEntry[]
        {
            new ReminderFired(moving, At, Activity.Moving, ReminderKind.MovingCheckIn),
            new ReminderResponded(moving, At.AddMinutes(1), ReminderResponse.Continued),
            new ReminderFired(standing, At.AddMinutes(30), Activity.Standing, ReminderKind.StandingExercise),
            new ReminderResponded(standing, At.AddMinutes(31), ReminderResponse.Sitting),
        };

        var lines = entries.Select(JournalJson.Serialize).ToArray();
        var back = lines.Select(l => JournalJson.Deserialize(l)!).ToArray();

        Assert.Equal(entries, back);
        Assert.Contains("\"kind\":\"MovingCheckIn\"", lines[0]);
        Assert.Contains("\"response\":\"Continued\"", lines[1]);
        Assert.Contains("\"kind\":\"StandingExercise\"", lines[2]);
        Assert.Contains("\"response\":\"Sitting\"", lines[3]);
    }

    [Fact]
    public void A_settings_file_from_before_these_reminders_gets_their_defaults()
    {
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, """
        {
          "sittingReminderInterval": "00:45:00",
          "standingReminderInterval": "01:30:00",
          "snoozeDuration": "00:10:00",
          "reminderTimeout": "00:03:00",
          "gapThreshold": "00:05:00",
          "pauseDuration": "01:00:00",
          "dayStartsAt": "04:00:00",
          "activeHours": null
        }
        """);

        var settings = new JsonSettingsStore(path).Load();

        Assert.Equal(TimeSpan.FromMinutes(45), settings.SittingReminderInterval); // the file was read, not replaced
        Assert.Equal(TimeSpan.FromMinutes(90), settings.MovingReminderInterval);
        Assert.Equal(TimeSpan.FromMinutes(30), settings.StandingExerciseReminderInterval);
        Assert.Equal(TrackerSettings.DefaultExerciseSuggestions, settings.ExerciseSuggestions);
        Assert.Equal(8, settings.ExerciseSuggestions.Count);
    }

    [Fact]
    public void Default_settings_written_to_disk_read_back_equal()
    {
        var path = Path.Combine(_dir, "settings.json");
        new JsonSettingsStore(path).Save(TrackerSettings.Default);

        var json = File.ReadAllText(path);
        Assert.Contains("\"movingReminderInterval\": \"01:30:00\"", json);
        Assert.Contains("\"standingExerciseReminderInterval\": \"00:30:00\"", json);
        Assert.Contains("\"March in place.\"", json);

        Assert.Equal(TrackerSettings.Default, new JsonSettingsStore(path).Load());
    }

    [Fact]
    public void New_settings_round_trip_and_can_be_switched_off()
    {
        var settings = new TrackerSettings
        {
            MovingReminderInterval = null,
            StandingExerciseReminderInterval = TimeSpan.FromMinutes(20),
            ExerciseSuggestions = new TextList(["Roll your shoulders.", "Stretch your arms overhead."]),
        };

        var json = JsonSerializer.Serialize(settings, TrackerSettings.JsonOptions);
        var back = JsonSerializer.Deserialize<TrackerSettings>(json, TrackerSettings.JsonOptions);

        Assert.Equal(settings, back);
        Assert.Contains("\"movingReminderInterval\": null", json);
    }

    [Fact]
    public void Null_or_empty_suggestions_are_allowed()
    {
        var empty = JsonSerializer.Deserialize<TrackerSettings>("""{ "exerciseSuggestions": [] }""", TrackerSettings.JsonOptions)!;
        var nulled = JsonSerializer.Deserialize<TrackerSettings>("""{ "exerciseSuggestions": null }""", TrackerSettings.JsonOptions)!;

        empty.Validate();
        nulled.Validate();
        Assert.Empty(empty.ExerciseSuggestions);
    }

    [Theory]
    [InlineData("movingReminderInterval")]
    [InlineData("standingExerciseReminderInterval")]
    public void Zero_intervals_are_rejected(string key)
    {
        var settings = JsonSerializer.Deserialize<TrackerSettings>($$"""{ "{{key}}": "00:00:00" }""", TrackerSettings.JsonOptions)!;

        Assert.Throws<ArgumentException>(settings.Validate);
    }
}
