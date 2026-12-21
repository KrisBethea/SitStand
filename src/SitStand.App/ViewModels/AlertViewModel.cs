using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using SitStand.App.Services;
using SitStand.Core;
using SitStand.Core.Model;

namespace SitStand.App.ViewModels;

/// <summary>
/// The reminder interrupt. One window serves every kind of reminder: the kind picks the wording and the buttons.
/// Each button applies to the tracker and asks the window to close.
/// </summary>
public sealed class AlertViewModel : ViewModelBase
{
    public event Action? RequestClose;

    public string Title { get; }
    public string Message { get; }
    /// <summary>The exercise suggestion on a standing exercise reminder; null otherwise.</summary>
    public string? Suggestion { get; }
    public bool HasSuggestion => Suggestion is not null;
    public string Footnote { get; }
    public IReadOnlyList<AlertAction> Actions { get; }

    public AlertViewModel(ActivityTracker tracker, Reminder reminder)
    {
        var snapshot = tracker.Snapshot;
        var settings = tracker.Settings;
        var actions = new List<AlertAction>();

        void Add(string label, Action command, bool primary = false, double minWidth = 100) =>
            actions.Add(new AlertAction(label, new RelayCommand(() =>
            {
                command();
                RequestClose?.Invoke();
            }), primary, minWidth));

        switch (reminder.Kind)
        {
            case ReminderKind.MovingCheckIn:
                Title = CheckInText.MovingTitle;
                Message = CheckInText.MovingMessage(snapshot.Elapsed);
                Footnote = CheckInText.Footnote;
                // No highlighted button: this one only asks.
                Add("Back to Sitting", tracker.BackToSitting);
                Add("I'm Standing", tracker.StartStanding);
                Add("Still Moving", tracker.ContinueActivity);
                break;

            case ReminderKind.StandingExercise:
                Title = CheckInText.StandingTitle;
                Message = CheckInText.StandingMessage(snapshot.Elapsed);
                Suggestion = CheckInText.ExerciseSuggestion(reminder, tracker.History.Reminders, settings.ExerciseSuggestions) is { } idea
                    ? CheckInText.SuggestionLine(idea)
                    : null;
                Footnote = CheckInText.Footnote;
                Add("I'm Moving", tracker.StartMoving, primary: true);
                Add("Still Standing", tracker.ContinueActivity);
                Add("Back to Sitting", tracker.BackToSitting);
                break;

            default:
                var standing = reminder.ActivityAtFire == Activity.Standing;
                Title = standing ? "You've been standing a while" : "Time to move";
                Message = $"You've been {Formatting.Label(reminder.ActivityAtFire).ToLowerInvariant()} for {Formatting.Coarse(snapshot.Elapsed)}."
                          + (snapshot.SnoozeCount > 0 ? $" Snoozed {snapshot.SnoozeCount}× already." : "");
                Footnote = "No answer for a few minutes counts as ignored.";
                Add("I'm Moving", tracker.StartMoving, primary: true);
                if (!standing && settings.StandingReminderInterval is not null) Add("I'm Standing", tracker.StartStanding);
                Add($"Snooze {settings.SnoozeDuration.TotalMinutes:0} min", () => tracker.Snooze());
                Add("Skip", tracker.Skip, minWidth: 70);
                break;
        }

        Actions = actions;
    }
}

public sealed record AlertAction(string Label, ICommand Command, bool IsPrimary, double MinWidth);
