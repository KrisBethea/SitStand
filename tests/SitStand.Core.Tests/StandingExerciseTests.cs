using SitStand.Core.Journal;
using SitStand.Core.Model;
using static SitStand.Core.Tests.TrackerHarness;

namespace SitStand.Core.Tests;

/// <summary>Feature 2: the "Standing Movement Reminder" with a rotating exercise suggestion, and how it shares the stage with the standing reminder.</summary>
public class StandingExerciseTests
{
    private static readonly TrackerSettings ExerciseOnly = new() { StandingReminderInterval = null };

    [Fact]
    public void Exercise_reminder_fires_after_30_minutes_of_standing_and_not_before()
    {
        var h = new TrackerHarness();
        h.Tracker.StartStanding();

        h.Advance(Minutes(29));
        Assert.Empty(h.Fired);

        h.Advance(Minutes(1));
        var reminder = Assert.Single(h.Fired);
        Assert.Equal(ReminderKind.StandingExercise, reminder.Kind);
        Assert.Equal(Activity.Standing, reminder.ActivityAtFire);
        Assert.Equal(h.Start + Minutes(30), reminder.FiredAt);
    }

    [Fact]
    public void Exercise_reminder_repeats_every_30_minutes_while_standing()
    {
        var h = new TrackerHarness(ExerciseOnly);
        h.Tracker.StartStanding();

        h.Advance(Minutes(30));
        h.Tracker.ContinueActivity();
        h.Advance(Minutes(30));
        h.Tracker.ContinueActivity();
        h.Advance(Minutes(30));

        Assert.Equal(new[] { 30.0, 60.0, 90.0 }, h.Fired.Select(r => (r.FiredAt - h.Start).TotalMinutes));
        Assert.All(h.Fired, r => Assert.Equal(ReminderKind.StandingExercise, r.Kind));
        Assert.Single(h.Segments, s => s.Activity == Activity.Standing);
        Assert.Equal(Minutes(90), h.Tracker.Snapshot.Elapsed);
    }

    [Fact]
    public void Exercise_interval_comes_from_settings_and_can_be_switched_off()
    {
        var custom = new TrackerHarness(new TrackerSettings { StandingExerciseReminderInterval = Minutes(20) });
        custom.Tracker.StartStanding();
        custom.Advance(Minutes(20));
        Assert.Equal(ReminderKind.StandingExercise, Assert.Single(custom.Fired).Kind);

        var off = new TrackerHarness(new TrackerSettings { StandingExerciseReminderInterval = null });
        off.Tracker.StartStanding();
        off.Advance(Minutes(89));
        Assert.Empty(off.Fired);
        Assert.Null(off.Tracker.Snapshot.NextCheckInAt);
        off.Advance(Minutes(1));
        Assert.Equal(ReminderKind.Break, Assert.Single(off.Fired).Kind); // the standing reminder is unaffected
    }

    [Fact]
    public void Still_standing_restarts_only_the_exercise_clock()
    {
        var h = new TrackerHarness();
        h.Tracker.StartStanding();
        h.Advance(Minutes(32)); // fired at 30, answered at 32
        h.Tracker.ContinueActivity();

        Assert.Equal(ReminderResponse.Continued, Assert.Single(h.Reminders).Response);
        var s = h.Tracker.Snapshot;
        Assert.Equal(Activity.Standing, s.Activity);
        Assert.Equal(Minutes(32), s.Elapsed);                 // standing time is not reset
        Assert.Equal(h.Now + Minutes(30), s.NextCheckInAt);   // the exercise clock is
        Assert.Equal(h.Start + Minutes(90), s.NextReminderAt); // the standing reminder keeps its time
        Assert.Equal(0, s.SnoozeCount);
        Assert.Single(h.Segments, x => x.Activity == Activity.Standing);
    }

    [Fact]
    public void Exercise_reminders_never_record_a_movement_break_on_their_own()
    {
        var h = new TrackerHarness(ExerciseOnly);
        h.Tracker.StartStanding();
        h.Advance(Minutes(30));
        h.Tracker.ContinueActivity(); // Still Standing
        h.Advance(Minutes(33));       // the next one is ignored

        var today = h.Today;
        Assert.Equal(0, today.MovementBreaks);
        Assert.Equal(TimeSpan.Zero, today.Moving);
        Assert.DoesNotContain(h.Segments, s => s.Activity == Activity.Moving);
        Assert.Equal(Activity.Standing, h.Tracker.Snapshot.Activity);
    }

    [Fact]
    public void Im_moving_from_an_exercise_reminder_is_a_movement_break()
    {
        var h = new TrackerHarness();
        h.Tracker.StartStanding();
        h.Advance(Minutes(30));
        h.Tracker.StartMoving();
        h.Advance(Minutes(5));

        Assert.Equal(ReminderResponse.Moving, Assert.Single(h.Reminders).Response);
        Assert.Equal(Activity.Moving, h.Tracker.Snapshot.Activity);
        Assert.Equal(1, h.Today.MovementBreaks);
    }

    [Fact]
    public void Back_to_sitting_from_an_exercise_reminder_is_recorded_as_sitting()
    {
        var h = new TrackerHarness();
        h.Tracker.StartStanding();
        h.Advance(Minutes(30));
        h.Tracker.BackToSitting();

        Assert.Equal(ReminderResponse.Sitting, Assert.Single(h.Reminders).Response);
        Assert.Equal(Activity.Sitting, h.Tracker.Snapshot.Activity);
        Assert.Equal(0, h.Today.MovementBreaks);
        Assert.Equal(0, h.Today.Skipped);
    }

    [Fact]
    public void Ignored_exercise_reminder_changes_nothing_and_comes_back_30_minutes_after_it_fired()
    {
        var h = new TrackerHarness();
        h.Tracker.StartStanding();
        h.Advance(Minutes(33)); // fired at 30, ignored at 33

        Assert.Equal(ReminderResponse.Ignored, Assert.Single(h.Reminders).Response);
        var s = h.Tracker.Snapshot;
        Assert.Equal(Activity.Standing, s.Activity);
        Assert.Null(s.SnoozedUntil);                           // no 10-minute re-nag
        Assert.Equal(h.Start + Minutes(90), s.NextReminderAt); // standing reminder untouched

        h.Advance(Minutes(26)); // 59
        Assert.Single(h.Fired);
        h.Advance(Minutes(1));  // 60
        Assert.Equal(2, h.Fired.Count);
        Assert.Equal(ReminderKind.StandingExercise, h.Fired[1].Kind);
    }

    [Fact]
    public void When_both_are_due_together_only_the_standing_reminder_fires()
    {
        var h = new TrackerHarness();
        h.Tracker.StartStanding();
        h.Advance(Minutes(30));
        h.Tracker.ContinueActivity();
        h.Advance(Minutes(30));
        h.Tracker.ContinueActivity();
        h.Advance(Minutes(30)); // 90: the standing reminder and the third exercise reminder are both due

        Assert.Equal(3, h.Fired.Count);
        Assert.Equal(ReminderKind.Break, h.Fired[2].Kind);
        Assert.Equal(h.Start + Minutes(90), h.Fired[2].FiredAt);
        Assert.Equal(h.Fired[2].Id, h.Tracker.Snapshot.PendingReminder?.Id);

        h.Tracker.Skip();
        h.Advance(Minutes(1));
        Assert.Equal(3, h.Fired.Count); // the exercise reminder was absorbed, not queued behind the other one
        Assert.Equal(h.Start + Minutes(120), h.Tracker.Snapshot.NextCheckInAt);
    }

    /// <summary>What the notice in the Settings window is about.</summary>
    [Theory]
    [InlineData(30)]
    [InlineData(45)]
    public void An_exercise_interval_no_shorter_than_the_standing_one_never_gets_its_turn(int exerciseMinutes)
    {
        var h = new TrackerHarness(new TrackerSettings
        {
            StandingReminderInterval = Minutes(30),
            StandingExerciseReminderInterval = Minutes(exerciseMinutes),
        });
        h.Tracker.StartStanding();
        for (var i = 0; i < 6; i++)
        {
            h.Advance(Minutes(30));
            h.Tracker.Skip();
        }

        Assert.Equal(6, h.Fired.Count);
        Assert.All(h.Fired, r => Assert.Equal(ReminderKind.Break, r.Kind));
    }

    [Fact]
    public void Continue_on_a_standing_reminder_restarts_its_clock_like_skip()
    {
        // The window never offers Still Standing on the standing reminder, but the tracker must not re-fire at once if it gets it.
        var h = new TrackerHarness();
        h.Tracker.StartStanding();
        h.Advance(Minutes(30)); h.Tracker.ContinueActivity();
        h.Advance(Minutes(30)); h.Tracker.ContinueActivity();
        h.Advance(Minutes(30)); // the standing reminder
        h.Tracker.ContinueActivity();
        h.Advance(Minutes(1));

        Assert.Equal(3, h.Fired.Count);
        Assert.Equal(h.Start + Minutes(180), h.Tracker.Snapshot.NextReminderAt);
    }

    [Fact]
    public void Overdue_reminders_after_a_pause_come_back_as_one()
    {
        var h = new TrackerHarness();
        h.Tracker.StartStanding();
        h.Tracker.Pause(Hours(2));
        h.Advance(Hours(2)); // the standing reminder (90) and the exercise reminder (30) are both overdue

        Assert.Equal(ReminderKind.Break, Assert.Single(h.Fired).Kind);

        h.Tracker.Skip();
        h.Advance(Minutes(29));
        Assert.Single(h.Fired);
        h.Advance(Minutes(1));
        Assert.Equal(ReminderKind.StandingExercise, h.Fired[^1].Kind);
    }

    [Fact]
    public void A_reminder_on_screen_holds_back_the_other_kind_until_it_is_answered()
    {
        // A 31-minute standing reminder comes due while the 30-minute exercise reminder is still up.
        var h = new TrackerHarness(new TrackerSettings { StandingReminderInterval = Minutes(31) });
        h.Tracker.StartStanding();
        h.Advance(Minutes(32));

        var first = Assert.Single(h.Fired);
        Assert.Equal(ReminderKind.StandingExercise, first.Kind);
        Assert.Equal(first.Id, h.Tracker.Snapshot.PendingReminder?.Id);

        h.Tracker.ContinueActivity();
        h.Advance(TickPeriod);
        Assert.Equal(2, h.Fired.Count);
        Assert.Equal(ReminderKind.Break, h.Fired[1].Kind);
    }

    [Fact]
    public void When_the_reminder_on_screen_times_out_the_waiting_one_takes_its_place()
    {
        var h = new TrackerHarness(new TrackerSettings { StandingReminderInterval = Minutes(31) });
        h.Tracker.StartStanding();
        h.Advance(Minutes(33)); // exercise reminder fired at 30 and is ignored at 33; the standing reminder fires on that tick

        Assert.Equal(2, h.Fired.Count);
        Assert.Equal(ReminderResponse.Ignored, h.Reminders[0].Response);
        Assert.Equal(ReminderKind.Break, h.Tracker.Snapshot.PendingReminder?.Kind);
        Assert.Equal(h.Start + Minutes(33), h.Fired[1].FiredAt);
    }

    [Fact]
    public void Snooze_holds_back_the_exercise_reminder_too()
    {
        var h = new TrackerHarness();
        h.Tracker.StartStanding();
        h.Advance(Minutes(25));
        h.Tracker.Snooze(); // from the tray menu, 10 minutes

        h.Advance(Minutes(9)); // 34
        Assert.Empty(h.Fired);
        h.Advance(Minutes(1)); // 35
        Assert.Equal(ReminderKind.StandingExercise, Assert.Single(h.Fired).Kind);
    }

    [Fact]
    public void Exercise_reminder_waits_for_active_hours()
    {
        var settings = new TrackerSettings { ActiveHours = new ActiveHours(new TimeOnly(9, 0), new TimeOnly(17, 0)) };
        var start = new DateTimeOffset(2026, 9, 28, 8, 0, 0, TimeSpan.FromHours(-4)); // Monday 08:00
        var h = new TrackerHarness(settings, start: start);
        h.Tracker.StartStanding();

        h.Advance(Minutes(59)); // 08:59, due since 08:30
        Assert.Empty(h.Fired);
        h.Advance(Minutes(1));  // 09:00
        Assert.Equal(ReminderKind.StandingExercise, Assert.Single(h.Fired).Kind);
    }

    [Fact]
    public void Sleeping_while_standing_records_away_and_fires_nothing()
    {
        var h = new TrackerHarness();
        h.Tracker.StartStanding();
        h.Advance(Minutes(20));
        h.Sleep(Hours(2));

        Assert.Empty(h.Fired);
        Assert.Equal(Activity.Away, h.Segments[^2].Activity);
        Assert.Equal(Activity.Sitting, h.Tracker.Snapshot.Activity);
    }

    [Fact]
    public void Restart_keeps_the_exercise_clock()
    {
        // The previous run: standing for 40 minutes; the exercise reminder at 30 was answered Still Standing at 31.
        var stoodAt = DefaultStart - Minutes(40);
        var reminderId = Guid.NewGuid();
        var existing = new JournalEntry[]
        {
            new SegmentOpened(Guid.NewGuid(), Activity.Standing, stoodAt, SegmentSource.UserAction),
            new ReminderFired(reminderId, stoodAt + Minutes(30), Activity.Standing, ReminderKind.StandingExercise),
            new ReminderResponded(reminderId, stoodAt + Minutes(31), ReminderResponse.Continued),
        };

        var h = new TrackerHarness(existing: existing, heartbeat: DefaultStart - TimeSpan.FromSeconds(8));

        Assert.Equal(stoodAt + Minutes(61), h.Tracker.Snapshot.NextCheckInAt);
        Assert.Equal(stoodAt + Minutes(90), h.Tracker.Snapshot.NextReminderAt);
        h.Advance(Minutes(20)); // 60 minutes of standing
        Assert.Empty(h.Fired);
        h.Advance(Minutes(1));
        Assert.Equal(ReminderKind.StandingExercise, Assert.Single(h.Fired).Kind);
    }

    [Fact]
    public void Suggestions_each_appear_once_before_any_repeats_and_never_twice_running()
    {
        string[] exercises = ["March in place.", "Do some calf raises.", "Take a short walk."];
        var h = new TrackerHarness(ExerciseOnly with { ExerciseSuggestions = new TextList(exercises) });
        h.Tracker.StartStanding();
        for (var i = 0; i < 12; i++)
        {
            h.Advance(Minutes(30));
            h.Tracker.ContinueActivity();
        }

        var shown = h.Fired.Select(r => r.Suggestion).ToArray();

        Assert.Equal(12, shown.Length);
        foreach (var round in shown.Chunk(3)) Assert.Equal(exercises.Order(), round.Order());
        Assert.All(shown.Zip(shown.Skip(1)), pair => Assert.NotEqual(pair.First, pair.Second));
    }

    [Fact]
    public void Rotation_carries_on_across_a_restart()
    {
        // Two exercise reminders in an earlier stretch; then the app was off for a few hours.
        var earlier = DefaultStart - Hours(3);
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        string[] exercises = ["March in place.", "Do some calf raises.", "Take a short walk."];
        var existing = new JournalEntry[]
        {
            new SegmentOpened(Guid.NewGuid(), Activity.Standing, earlier, SegmentSource.UserAction),
            new ReminderFired(first, earlier + Minutes(30), Activity.Standing, ReminderKind.StandingExercise, exercises[2]),
            new ReminderResponded(first, earlier + Minutes(30), ReminderResponse.Continued),
            new ReminderFired(second, earlier + Minutes(60), Activity.Standing, ReminderKind.StandingExercise, exercises[0]),
            new ReminderResponded(second, earlier + Minutes(60), ReminderResponse.Continued),
        };
        // Through the journal's own format, as a real restart would be.
        var reread = existing.Select(e => JournalJson.Deserialize(JournalJson.Serialize(e))!);
        var h = new TrackerHarness(new TrackerSettings { ExerciseSuggestions = new TextList(exercises) }, reread, heartbeat: earlier + Minutes(61));

        h.Tracker.StartStanding();
        h.Advance(Minutes(30));

        Assert.Equal(exercises[1], h.Fired.Single().Suggestion); // the only one not shown yet
    }

    [Fact]
    public void No_suggestions_means_no_suggestion_line()
    {
        Assert.Null(SuggestionWith(TextList.Empty));
        Assert.Null(SuggestionWith(null!));
        Assert.Equal("Do some calf raises.", SuggestionWith(new TextList(["  ", " Do some calf raises. "])));

        static string? SuggestionWith(TextList suggestions)
        {
            var h = new TrackerHarness(ExerciseOnly with { ExerciseSuggestions = suggestions });
            h.Tracker.StartStanding();
            h.Advance(Minutes(30));
            return Assert.Single(h.Fired).Suggestion;
        }
    }

    [Fact]
    public void Wording_matches_the_request()
    {
        Assert.Equal("Movement Reminder", CheckInText.MovingTitle);
        Assert.Equal("You've been moving for 90 minutes. Just checking in to see if you're still moving.",
            CheckInText.MovingMessage(Minutes(90) + TimeSpan.FromSeconds(7)));

        Assert.Equal("Standing Movement Reminder", CheckInText.StandingTitle);
        Assert.Equal("You've been standing for 30 minutes.", CheckInText.StandingMessage(Minutes(30)));
        Assert.Equal("Try this: March in place.", CheckInText.SuggestionLine("March in place."));
    }

    [Fact]
    public void Wording_never_suggests_you_forgot_to_update_your_status()
    {
        var all = string.Join(" ",
            CheckInText.MovingTitle, CheckInText.MovingMessage(Minutes(90)),
            CheckInText.StandingTitle, CheckInText.StandingMessage(Minutes(30)), CheckInText.Footnote);

        Assert.DoesNotContain("forg", all, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("update", all, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("?", all);
    }

    [Theory]
    [InlineData(1, "1 minute")]
    [InlineData(30, "30 minutes")]
    [InlineData(90, "90 minutes")]
    [InlineData(120, "2 hours")]
    [InlineData(135, "2 hours 15 minutes")]
    [InlineData(181, "3 hours 1 minute")]
    public void Durations_read_the_way_people_say_them(int minutes, string expected) =>
        Assert.Equal(expected, CheckInText.Spoken(Minutes(minutes)));
}
