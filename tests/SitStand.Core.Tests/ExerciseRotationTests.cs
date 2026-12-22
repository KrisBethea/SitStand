using SitStand.Core.Journal;
using SitStand.Core.Model;

namespace SitStand.Core.Tests;

public class ExerciseRotationTests
{
    private static readonly DateTimeOffset Start = TrackerHarness.DefaultStart;

    private static List<Reminder> Shown(params string?[] suggestions) => suggestions
        .Select((s, i) => new Reminder(Guid.NewGuid(), Start.AddMinutes(30 * i), Activity.Standing, ReminderResponse.Continued, Start, ReminderKind.StandingExercise, s))
        .ToList();

    /// <summary>Everything that could come next, found by asking many times: the choice is random.</summary>
    private static string?[] Possible(IEnumerable<Reminder> history, params string[] enabled) =>
        Enumerable.Range(0, 200).Select(seed => ExerciseRotation.Next(history, enabled, new Random(seed))).Distinct().Order().ToArray();

    private static List<string> Run(List<Reminder> history, string[] enabled, int count, Random random)
    {
        var shown = new List<string>();
        for (var i = 0; i < count; i++)
        {
            var next = ExerciseRotation.Next(history, enabled, random)!;
            shown.Add(next);
            history.AddRange(Shown(next));
        }
        return shown;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(8)]
    public void Every_round_shows_everything_once_and_nothing_repeats_back_to_back(int size)
    {
        var enabled = Enumerable.Range(1, size).Select(i => $"Exercise {i}").ToArray();
        for (var seed = 0; seed < 50; seed++)
        {
            var shown = Run([], enabled, size * 6, new Random(seed));

            Assert.All(shown.Chunk(size), round => Assert.Equal(size, round.Distinct().Count()));
            Assert.All(shown.Zip(shown.Skip(1)), pair => Assert.NotEqual(pair.First, pair.Second));
        }
    }

    [Fact]
    public void The_order_is_not_the_list_order_every_time()
    {
        string[] enabled = ["a", "b", "c", "d"];
        var orders = Enumerable.Range(0, 50).Select(seed => string.Concat(Run([], enabled, 4, new Random(seed)))).Distinct();
        Assert.True(orders.Count() > 5);
    }

    [Fact]
    public void One_exercise_repeats_and_none_gives_nothing()
    {
        Assert.Equal("a", ExerciseRotation.Next(Shown("a", "a"), ["a"], new Random(1)));
        Assert.Null(ExerciseRotation.Next(Shown("a"), [], new Random(1)));
        Assert.Null(ExerciseRotation.Next([], null, new Random(1)));
        Assert.Null(ExerciseRotation.Next([], [" ", null, ""], new Random(1)));
    }

    [Fact]
    public void Adding_an_exercise_does_not_bring_back_the_last_one_shown()
    {
        // A round had just finished with c. Everything has been shown but the new one.
        Assert.Equal(new[] { "d" }, Possible(Shown("a", "b", "c"), "a", "b", "c", "d"));
    }

    [Fact]
    public void Removing_an_exercise_mid_round_carries_the_round_on()
    {
        Assert.Equal(new[] { "c", "d" }, Possible(Shown("a", "b"), "a", "c", "d"));
        // Removing the rest of the round ends it: a new round starts, without the one just shown.
        Assert.Equal(new[] { "a" }, Possible(Shown("a", "b"), "a", "b"));
    }

    [Fact]
    public void Replacing_the_whole_list_starts_afresh() =>
        Assert.Equal(new[] { "x", "y" }, Possible(Shown("a", "b"), "x", "y"));

    [Fact]
    public void No_edit_to_the_list_ever_causes_a_back_to_back_repeat()
    {
        var random = new Random(7);
        string[] all = ["a", "b", "c", "d", "e", "f"];
        var history = new List<Reminder>();
        string? last = null;
        for (var i = 0; i < 2000; i++)
        {
            // A different list every single time, as if it were edited (and the app restarted) between all reminders.
            var enabled = all.Where(_ => random.Next(2) == 0).ToArray();
            if (enabled.Length < 2) continue;
            var next = Run(history, enabled, 1, random).Single();
            Assert.Contains(next, enabled);
            Assert.NotEqual(last, next);
            last = next;
        }
    }

    [Fact]
    public void Blanks_and_duplicates_are_never_shown_or_counted_twice()
    {
        string[] messy = ["March.", " march. ", "", "  ", "Stretch."];
        Assert.Equal(["March.", "Stretch."], ExerciseRotation.Usable(messy));

        var shown = Run([], messy, 4, new Random(3));
        Assert.All(shown.Chunk(2), round => Assert.Equal(2, round.Distinct().Count()));
    }

    [Fact]
    public void History_from_before_suggestions_were_recorded_is_ignored() =>
        Assert.Equal(new[] { "a", "b" }, Possible(Shown(null, null, null), "a", "b"));

    [Fact]
    public void Switched_off_exercises_stay_in_the_list_but_are_not_suggested()
    {
        var settings = new TrackerSettings
        {
            ExerciseSuggestions = new TextList(["a", "b", "c"]),
            DisabledExerciseSuggestions = new TextList(["B ", "not in the list"]),
        };
        Assert.Equal(["a", "c"], settings.EnabledExerciseSuggestions);
        Assert.Equal(TrackerSettings.DefaultExerciseSuggestions, TrackerSettings.Default.EnabledExerciseSuggestions);
        Assert.Empty((settings with { ExerciseSuggestions = null! }).EnabledExerciseSuggestions);
        Assert.Equal(3, (settings with { DisabledExerciseSuggestions = null! }).EnabledExerciseSuggestions.Count);
    }

    [Fact]
    public void What_was_shown_is_recorded_and_lines_without_it_are_unchanged()
    {
        var with = new ReminderFired(Guid.Empty, Start, Activity.Standing, ReminderKind.StandingExercise, "March in place.");
        var line = JournalJson.Serialize(with);
        Assert.Contains("\"suggestion\":\"March in place.\"", line);
        Assert.Equal(with, JournalJson.Deserialize(line));

        // Captured from v0.3.0.
        Assert.Equal("""{"type":"reminder-fired","reminderId":"00000000-0000-0000-0000-000000000000","activity":"Standing","kind":"StandingExercise","at":"2026-09-28T09:00:00-04:00"}""",
            JournalJson.Serialize(with with { Suggestion = null }));
    }
}
