using SitStand.App.ViewModels;
using SitStand.Core;
using SitStand.Core.Model;

namespace SitStand.App.Tests;

public sealed class AlertViewModelTests : SettingsFixture
{
    private AlertViewModel NextAlert(TimeSpan after)
    {
        Reminder? due = null;
        Tracker.ReminderDue += (_, r) => due = r;
        for (var t = TimeSpan.Zero; t < after; t += TimeSpan.FromMinutes(1))
        {
            Time.Advance(TimeSpan.FromMinutes(1));
            Tracker.Tick();
        }
        return new AlertViewModel(Tracker, Assert.IsType<Reminder>(due));
    }

    [Fact]
    public void Im_standing_is_offered_even_with_standing_reminders_off()
    {
        Tracker.UpdateSettings(TrackerSettings.Default with { StandingReminderInterval = null });
        Assert.Contains("I'm Standing", NextAlert(TimeSpan.FromMinutes(50)).Actions.Select(a => a.Label));
    }

    [Fact]
    public void Snooze_does_what_its_button_says_even_if_settings_change_meanwhile()
    {
        var alert = NextAlert(TimeSpan.FromMinutes(50));
        Tracker.UpdateSettings(TrackerSettings.Default with { SnoozeDuration = TimeSpan.FromMinutes(30) });
        alert.Actions.Single(a => a.Label == "Snooze 10 min").Command.Execute(null);
        Assert.Equal(TimeSpan.FromMinutes(10), Tracker.Snapshot.SnoozedUntil - Tracker.Snapshot.Now);
    }

    [Fact]
    public void An_exercise_reminder_shows_the_suggestion_that_was_recorded()
    {
        Tracker.StartStanding();
        var alert = NextAlert(TimeSpan.FromMinutes(30));
        Assert.True(alert.HasSuggestion);
        Assert.Equal($"Try this: {Tracker.History.Reminders.Last().Suggestion}", alert.Suggestion);
    }
}
