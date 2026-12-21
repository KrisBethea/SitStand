using SitStand.Core.Journal;
using SitStand.Core.Model;
using static SitStand.Core.Tests.TrackerHarness;

namespace SitStand.Core.Tests;

/// <summary>Feature 1: the "Movement Reminder" check-in after a long stretch in I'm Moving.</summary>
public class MovingCheckInTests
{
    [Fact]
    public void Check_in_fires_after_90_minutes_of_moving_and_not_before()
    {
        var h = new TrackerHarness();
        h.Tracker.StartMoving();

        h.Advance(Minutes(89));
        Assert.Empty(h.Fired);

        h.Advance(Minutes(1));
        var reminder = Assert.Single(h.Fired);
        Assert.Equal(ReminderKind.MovingCheckIn, reminder.Kind);
        Assert.Equal(Activity.Moving, reminder.ActivityAtFire);
        Assert.Equal(h.Start + Minutes(90), reminder.FiredAt);
        Assert.Equal(reminder.Id, h.Tracker.Snapshot.PendingReminder?.Id);
    }

    [Fact]
    public void Check_in_interval_comes_from_settings()
    {
        var h = new TrackerHarness(new TrackerSettings { MovingReminderInterval = Minutes(45) });
        h.Tracker.StartMoving();

        h.Advance(Minutes(44));
        Assert.Empty(h.Fired);

        h.Advance(Minutes(1));
        Assert.Equal(ReminderKind.MovingCheckIn, Assert.Single(h.Fired).Kind);
    }

    [Fact]
    public void Check_in_can_be_switched_off()
    {
        var h = new TrackerHarness(new TrackerSettings { MovingReminderInterval = null });
        h.Tracker.StartMoving();

        h.Advance(Hours(5));

        Assert.Empty(h.Fired);
        Assert.Null(h.Tracker.Snapshot.NextCheckInAt);
    }

    [Fact]
    public void Still_moving_postpones_the_next_check_in_and_keeps_the_movement_stretch()
    {
        var h = new TrackerHarness();
        h.Tracker.StartMoving();
        h.Advance(Minutes(91)); // check-in at 90, answered a minute later
        h.Tracker.ContinueActivity();

        Assert.Equal(ReminderResponse.Continued, Assert.Single(h.Reminders).Response);
        var s = h.Tracker.Snapshot;
        Assert.False(s.HasPendingReminder);
        Assert.Equal(Activity.Moving, s.Activity);
        Assert.Equal(Minutes(91), s.Elapsed);                 // recorded movement is not reset
        Assert.Equal(h.Now + Minutes(90), s.NextCheckInAt);   // the next check-in is a full interval away

        h.Advance(Minutes(89));
        Assert.Single(h.Fired);
        h.Advance(Minutes(1));
        Assert.Equal(2, h.Fired.Count);

        var today = h.Today;
        Assert.Equal(1, today.MovementBreaks); // one break, however many check-ins
        Assert.Equal(Minutes(181), today.Moving);
        Assert.Single(h.Segments, x => x.Activity == Activity.Moving);
    }

    [Fact]
    public void Ignored_check_in_changes_nothing_and_asks_again_one_interval_after_it_fired()
    {
        var h = new TrackerHarness();
        h.Tracker.StartMoving();
        h.Advance(Minutes(93)); // fired at 90, ignored at 93 (ReminderTimeout)

        Assert.Equal(ReminderResponse.Ignored, Assert.Single(h.Reminders).Response);
        var s = h.Tracker.Snapshot;
        Assert.Equal(Activity.Moving, s.Activity);
        Assert.Equal(Minutes(93), s.Elapsed);
        Assert.True(h.Segments[^1].IsOpen);
        Assert.Equal(2, h.Segments.Count); // the zero-length start-up sit and the open moving stretch: nothing new
        Assert.Null(s.SnoozedUntil);       // no 10-minute re-nag as for a break reminder

        h.Advance(Minutes(86)); // 179
        Assert.Single(h.Fired);
        h.Advance(Minutes(1));  // 180
        Assert.Equal(2, h.Fired.Count);
        Assert.Equal(h.Start + Minutes(180), h.Fired[1].FiredAt);
        Assert.Equal(1, h.Today.MovementBreaks);
    }

    [Fact]
    public void Back_to_sitting_from_a_check_in_ends_the_movement_and_is_recorded_as_sitting()
    {
        var h = new TrackerHarness();
        h.Tracker.StartMoving();
        h.Advance(Minutes(90));
        h.Tracker.BackToSitting();

        Assert.Equal(ReminderResponse.Sitting, Assert.Single(h.Reminders).Response);
        Assert.Equal(Activity.Sitting, h.Tracker.Snapshot.Activity);
        var today = h.Today;
        Assert.Equal(1, today.MovementBreaks);
        Assert.Equal(Minutes(90), today.Moving);
        Assert.Equal(0, today.Skipped); // answering a check-in is not skipping it
    }

    [Fact]
    public void Im_standing_from_a_check_in_starts_a_standing_stretch()
    {
        var h = new TrackerHarness();
        h.Tracker.StartMoving();
        h.Advance(Minutes(90));
        h.Tracker.StartStanding();

        Assert.Equal(ReminderResponse.Standing, Assert.Single(h.Reminders).Response);
        Assert.Equal(Activity.Standing, h.Tracker.Snapshot.Activity);
        Assert.Equal(TimeSpan.Zero, h.Tracker.Snapshot.Elapsed);
        Assert.Equal(1, h.Today.MovementBreaks);
    }

    [Fact]
    public void Pause_holds_back_the_check_in()
    {
        var h = new TrackerHarness();
        h.Tracker.StartMoving();
        h.Tracker.Pause(Hours(2));

        h.Advance(Hours(2) - Minutes(1));
        Assert.Empty(h.Fired);

        h.Advance(Minutes(1));
        Assert.Equal(ReminderKind.MovingCheckIn, Assert.Single(h.Fired).Kind);
    }

    [Fact]
    public void Check_in_waits_for_active_hours()
    {
        var settings = new TrackerSettings { ActiveHours = new ActiveHours(new TimeOnly(9, 0), new TimeOnly(17, 0)) };
        var start = new DateTimeOffset(2026, 9, 28, 6, 0, 0, TimeSpan.FromHours(-4)); // Monday 06:00
        var h = new TrackerHarness(settings, start: start);
        h.Tracker.StartMoving();

        h.Advance(Hours(3) - Minutes(1)); // 08:59, due since 07:30
        Assert.Empty(h.Fired);

        h.Advance(Minutes(1)); // 09:00
        Assert.Equal(ReminderKind.MovingCheckIn, Assert.Single(h.Fired).Kind);
    }

    [Fact]
    public void Sleeping_through_the_check_in_records_away_and_never_fires_it()
    {
        var h = new TrackerHarness();
        h.Tracker.StartMoving();
        h.Advance(Minutes(60));
        h.Sleep(Hours(2));

        Assert.Empty(h.Fired);
        Assert.Equal(Activity.Away, h.Segments[^2].Activity);
        Assert.Equal(Activity.Sitting, h.Tracker.Snapshot.Activity);
        Assert.Null(h.Tracker.Snapshot.NextCheckInAt);
    }

    [Fact]
    public void Restart_keeps_the_check_in_clock_instead_of_asking_again_at_once()
    {
        // The previous run: moving for the last 100 minutes; the check-in at 90 was answered Still Moving at 91.
        var movedAt = DefaultStart - Minutes(100);
        var reminderId = Guid.NewGuid();
        var existing = new JournalEntry[]
        {
            new SegmentOpened(Guid.NewGuid(), Activity.Moving, movedAt, SegmentSource.UserAction),
            new ReminderFired(reminderId, movedAt + Minutes(90), Activity.Moving, ReminderKind.MovingCheckIn),
            new ReminderResponded(reminderId, movedAt + Minutes(91), ReminderResponse.Continued),
        };

        var h = new TrackerHarness(existing: existing, heartbeat: DefaultStart - TimeSpan.FromSeconds(8));

        Assert.Equal(Minutes(100), h.Tracker.Snapshot.Elapsed);
        Assert.Equal(movedAt + Minutes(181), h.Tracker.Snapshot.NextCheckInAt);

        h.Advance(Minutes(80)); // 180 minutes of moving
        Assert.Empty(h.Fired);
        h.Advance(Minutes(1));
        Assert.Equal(ReminderKind.MovingCheckIn, Assert.Single(h.Fired).Kind);
    }

    [Fact]
    public void Check_in_left_on_screen_by_a_quick_restart_is_ignored_and_not_asked_again_at_once()
    {
        var movedAt = DefaultStart - Minutes(92);
        var reminderId = Guid.NewGuid();
        var heartbeat = DefaultStart - TimeSpan.FromSeconds(10);
        var existing = new JournalEntry[]
        {
            new SegmentOpened(Guid.NewGuid(), Activity.Moving, movedAt, SegmentSource.UserAction),
            new ReminderFired(reminderId, movedAt + Minutes(90), Activity.Moving, ReminderKind.MovingCheckIn),
        };

        var h = new TrackerHarness(existing: existing, heartbeat: heartbeat);

        Assert.Equal(ReminderResponse.Ignored, Assert.Single(h.Reminders).Response);
        Assert.Equal(Activity.Moving, h.Tracker.Snapshot.Activity);
        Assert.Equal(movedAt + Minutes(180), h.Tracker.Snapshot.NextCheckInAt);

        h.Advance(Minutes(10));
        Assert.Empty(h.Fired);
    }

    [Fact]
    public void Check_ins_are_journaled_and_replay_identically()
    {
        var h = new TrackerHarness();
        h.Tracker.StartMoving();
        h.Advance(Minutes(90));
        h.Tracker.ContinueActivity();
        h.Advance(Minutes(93)); // second check-in ignored
        h.Tracker.BackToSitting();

        var replayed = ActivityHistory.FromEntries(h.Journal.ReadAll());

        Assert.Equal(h.Segments, replayed.Segments);
        Assert.Equal(h.Reminders, replayed.Reminders);
        Assert.All(replayed.Reminders, r => Assert.Equal(ReminderKind.MovingCheckIn, r.Kind));
    }
}
