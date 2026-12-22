using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SitStand.Core;
using SitStand.Core.Journal;

namespace SitStand.App.ViewModels;

/// <summary>
/// The Settings window: a draft of the settings that touches nothing until Save. Save checks it, writes the file, and
/// only then applies it to the tracker, so a failed save changes neither and leaves the draft in the window.
/// </summary>
public sealed partial class SettingsViewModel : ViewModelBase
{
    public const int MaxExerciseLength = 200;
    public const int RemindersTab = 0, ScheduleTab = 1, ExercisesTab = 2;

    private readonly ActivityTracker _tracker;
    private readonly ISettingsStore _store;
    private readonly Action _openFile;
    private readonly ILogger _log;
    private string? _fileText;       // settings.json as it was when the draft was made from it
    private bool _warnedFileChanged; // the user has been told it changed since, and may save over it
    private bool _filling;

    public event Action? RequestClose;
    /// <summary>Raised when the state of the settings file is found out: null once it is good again.</summary>
    public event Action<SettingsProblem?>? ProblemChanged;

    public DurationField Sitting { get; } = new("Remind me after sitting for", "Time to stand up or move.",
        TrackerSettings.Default.SittingReminderInterval, 1, 1440, 5);
    public DurationField Standing { get; } = new("Remind me to change activity after standing for", "Standing still for a long time isn't a break either.",
        TrackerSettings.Default.StandingReminderInterval!.Value, 1, 1440, 5, optional: true);
    public DurationField Moving { get; } = new("Check in while I'm moving every", "Asks whether you're still moving.",
        TrackerSettings.Default.MovingReminderInterval!.Value, 1, 1440, 5, optional: true);
    public DurationField Exercise { get; } = new("Suggest an exercise while I'm standing every",
        "Suggests a short exercise while you continue standing. If both standing reminders are due at the same time, the change-activity reminder takes priority. Uses your list on the Exercises tab.",
        TrackerSettings.Default.StandingExerciseReminderInterval!.Value, 1, 1440, 5, optional: true);
    public DurationField Snooze { get; } = new("Snooze for", "Also how soon an unanswered reminder to move comes back.",
        TrackerSettings.Default.SnoozeDuration, 1, 240, 1);
    public DurationField Timeout { get; } = new("Close an unanswered reminder after", "It's recorded as ignored.",
        TrackerSettings.Default.ReminderTimeout, 1, 60, 1);
    public DurationField Pause { get; } = new("Pause reminders for", "How long \"Pause reminders\" in the menu lasts.",
        TrackerSettings.Default.PauseDuration, 1, 1440, 5);
    public DurationField Gap { get; } = new("Count me as away after a gap of", "How long the computer must be asleep, or SitStand closed.",
        TrackerSettings.Default.GapThreshold, 1, 240, 1);

    public IReadOnlyList<DurationField> ReminderFields { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HoursError), nameof(HasHoursError), nameof(IsOvernight))]
    private bool _useActiveHours;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HoursError), nameof(HasHoursError), nameof(IsOvernight))]
    private TimeSpan? _activeFrom;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HoursError), nameof(HasHoursError), nameof(IsOvernight))]
    private TimeSpan? _activeUntil;

    /// <summary>The days of the week, starting on whichever day this computer's region starts on.</summary>
    public IReadOnlyList<DayOption> Days { get; }

    [ObservableProperty] private TimeSpan? _dayStartsAt;

    public ObservableCollection<ExerciseItem> Exercises { get; } = [];
    [ObservableProperty] private string? _newExercise;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNewExerciseError))]
    private string? _newExerciseError;
    public bool HasNewExerciseError => NewExerciseError is not null;
    public bool NoExercisesOn => !Exercises.Any(e => e.IsEnabled);

    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private bool _isAdvancedOpen;

    /// <summary>What just happened: a failed save, or what a button did.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    private string? _status;
    [ObservableProperty] private bool _isStatusError;
    public bool HasStatus => Status is not null;

    /// <summary>What's wrong with the settings file, if anything. Stays up until the file is good again.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem), nameof(ProblemDetail), nameof(SaveLabel))]
    private SettingsProblem? _problem;
    public bool HasProblem => Problem is not null;
    public string ProblemDetail
    {
        get
        {
            if (Problem is null) return "";
            var running = _tracker.Settings.Equals(TrackerSettings.Default) ? "its default settings" : "the settings it already had";
            return $"SitStand is running with {running}." + (Problem.Kind == SettingsProblemKind.InvalidFile
                ? " Your file hasn't been changed. Saving here replaces it, and keeps a copy of it in the same folder."
                : "");
        }
    }
    public string SaveLabel => Problem?.Kind == SettingsProblemKind.InvalidFile ? "Replace File and Save" : "Save";
    [ObservableProperty] private bool _canUseLastValid;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(CancelCommand), nameof(ReloadCommand),
        nameof(RestoreDefaultsCommand), nameof(UseLastValidCommand))]
    private bool _isSaving;

    /// <param name="knownProblem">A problem with the file that was found earlier and has not been dealt with yet.</param>
    public SettingsViewModel(ActivityTracker tracker, ISettingsStore store, Action openFile, SettingsProblem? knownProblem = null, ILogger? log = null)
    {
        (_tracker, _store, _openFile, _log) = (tracker, store, openFile, log ?? NullLogger.Instance);
        ReminderFields = [Sitting, Standing, Moving, Exercise, Snooze, Timeout];
        Standing.PropertyChanged += OnStandingReminderChanged;
        Exercise.PropertyChanged += OnStandingReminderChanged;

        var format = CultureInfo.CurrentCulture.DateTimeFormat;
        Days = Enumerable.Range(0, 7)
            .Select(i => (DayOfWeek)(((int)format.FirstDayOfWeek + i) % 7))
            .Select(day => new DayOption(format.GetAbbreviatedDayName(day), format.GetDayName(day), (ActiveDays)(1 << (int)day)))
            .ToArray();
        foreach (var day in Days) day.PropertyChanged += (_, _) => HoursChanged();

        Exercises.CollectionChanged += OnExercisesChanged;

        // The file rather than the tracker: it may have been edited since it was last read. If it is missing there is
        // nothing to read (and creating it is Save's job), so whatever was already known about it still stands.
        _fileText = store.ReadText();
        if (!File.Exists(store.FilePath))
        {
            Fill(tracker.Settings);
            SetProblem(knownProblem);
            return;
        }

        var (settings, problem) = store.TryLoad();
        SetProblem(problem);
        if (problem is not null)
        {
            Fill(tracker.Settings);
            return;
        }

        Fill(settings);
        if (settings.Equals(tracker.Settings)) return;
        if (knownProblem is not null)
        {
            // Only the problem kept the app from using these, and it has gone.
            tracker.UpdateSettings(settings);
            Say("settings.json can be read again, and its settings are now in use.");
        }
        else
        {
            Say("settings.json has been edited, and these settings from it aren't in use yet. Press Save to use them.");
        }
    }

    private void SetProblem(SettingsProblem? problem)
    {
        Problem = problem;
        CanUseLastValid = problem?.Kind == SettingsProblemKind.InvalidFile && _store.LoadLastValid() is not null;
    }

    // ---- draft <-> settings ----

    private void Fill(TrackerSettings s)
    {
        FillAllButExercises(s);

        _filling = true;
        Exercises.Clear();
        var off = ExerciseRotation.Usable(s.DisabledExerciseSuggestions).ToHashSet(ExerciseRotation.SameExercise);
        foreach (var text in ExerciseRotation.Usable(s.ExerciseSuggestions)) Exercises.Add(new ExerciseItem(text, !off.Contains(text)));
        _filling = false;
        CheckExercises();
        (NewExercise, NewExerciseError) = (null, null);
    }

    private void FillAllButExercises(TrackerSettings s)
    {
        Sitting.Set(s.SittingReminderInterval);
        Standing.Set(s.StandingReminderInterval);
        Moving.Set(s.MovingReminderInterval);
        Exercise.Set(s.StandingExerciseReminderInterval);
        Snooze.Set(s.SnoozeDuration);
        Timeout.Set(s.ReminderTimeout);
        Pause.Set(s.PauseDuration);
        Gap.Set(s.GapThreshold);
        DayStartsAt = s.DayStartsAt.ToTimeSpan();

        // With no active hours, show ordinary office hours ready to be switched on.
        var hours = s.ActiveHours ?? new ActiveHours(new TimeOnly(9, 0), new TimeOnly(17, 0));
        UseActiveHours = s.ActiveHours is not null;
        ActiveFrom = hours.Start.ToTimeSpan();
        ActiveUntil = hours.End.ToTimeSpan();
        foreach (var day in Days) day.IsSelected = hours.Days.HasFlag(day.Flag);
    }

    private TrackerSettings ToSettings() => new()
    {
        SittingReminderInterval = Sitting.Value!.Value,
        StandingReminderInterval = Standing.Value,
        MovingReminderInterval = Moving.Value,
        StandingExerciseReminderInterval = Exercise.Value,
        SnoozeDuration = Snooze.Value!.Value,
        ReminderTimeout = Timeout.Value!.Value,
        PauseDuration = Pause.Value!.Value,
        GapThreshold = Gap.Value!.Value,
        DayStartsAt = TimeOnly.FromTimeSpan(DayStartsAt!.Value),
        ActiveHours = UseActiveHours
            ? new ActiveHours(TimeOnly.FromTimeSpan(ActiveFrom!.Value), TimeOnly.FromTimeSpan(ActiveUntil!.Value), SelectedDays)
            : null,
        ExerciseSuggestions = new TextList(Exercises.Select(e => e.Trimmed)),
        DisabledExerciseSuggestions = new TextList(Exercises.Where(e => !e.IsEnabled).Select(e => e.Trimmed)),
    };

    // ---- the two standing reminders ----

    private void OnStandingReminderChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DurationField.Minutes) or nameof(DurationField.IsOn)) CheckStandingReminders();
    }

    /// <summary>
    /// Every reminder restarts the exercise clock, so with an exercise interval no shorter than the standing one, the
    /// change-activity reminder keeps getting there first. That is a choice someone may want, so it is only pointed out.
    /// </summary>
    private void CheckStandingReminders()
    {
        var suppressed = !Standing.HasError && !Exercise.HasError
                         && Standing.Value is { } standing && Exercise.Value is { } exercise
                         && exercise >= standing;
        Exercise.Notice = suppressed
            ? "Exercise suggestions may not appear. The change-activity reminder is due first, or at the same time, and restarts the exercise timer. To see suggestions, choose a shorter time here."
            : null;
    }

    // ---- active hours ----

    private ActiveDays SelectedDays => Days.Where(d => d.IsSelected).Aggregate(ActiveDays.None, (all, d) => all | d.Flag);

    public string? HoursError =>
        !UseActiveHours ? null
        : ActiveFrom is null || ActiveUntil is null ? "Choose a start and an end time."
        : ActiveFrom == ActiveUntil ? "The start and end times must be different."
        : SelectedDays == ActiveDays.None ? "Choose at least one day."
        : null;
    public bool HasHoursError => HoursError is not null;

    public bool IsOvernight => UseActiveHours && ActiveFrom > ActiveUntil;

    private void HoursChanged()
    {
        OnPropertyChanged(nameof(HoursError));
        OnPropertyChanged(nameof(HasHoursError));
    }

    // ---- exercises ----

    private void OnExercisesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (ExerciseItem item in e.NewItems ?? Array.Empty<ExerciseItem>()) item.PropertyChanged += OnExerciseChanged;
        foreach (ExerciseItem item in e.OldItems ?? Array.Empty<ExerciseItem>()) item.PropertyChanged -= OnExerciseChanged;
        CheckExercises();
    }

    private void OnExerciseChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ExerciseItem.Text) or nameof(ExerciseItem.IsEnabled)) CheckExercises();
    }

    private void CheckExercises()
    {
        if (_filling) return;
        var seen = new HashSet<string>(ExerciseRotation.SameExercise);
        foreach (var item in Exercises)
        {
            item.Error = item.Trimmed.Length == 0 ? "This exercise is blank. Type something, or remove it."
                : !seen.Add(item.Trimmed) ? "This exercise is already in the list."
                : null;
        }
        OnPropertyChanged(nameof(NoExercisesOn));
    }

    partial void OnNewExerciseChanged(string? value) => NewExerciseError = null;

    [RelayCommand]
    private void AddExercise()
    {
        var text = NewExercise?.Trim() ?? "";
        if (text.Length == 0)
        {
            NewExerciseError = "Type an exercise first.";
        }
        else if (Exercises.Any(e => ExerciseRotation.SameExercise.Equals(e.Trimmed, text)))
        {
            NewExerciseError = "This exercise is already in the list.";
        }
        else
        {
            Exercises.Add(new ExerciseItem(text, true));
            NewExercise = null;
        }
    }

    [RelayCommand]
    private void RemoveExercise(ExerciseItem item) => Exercises.Remove(item);

    /// <summary>Put back any built-in exercise that is missing and switch the rest back on. Everything else stays.</summary>
    [RelayCommand]
    private void RestoreBuiltInExercises()
    {
        var position = 0;
        foreach (var text in TrackerSettings.DefaultExerciseSuggestions)
        {
            if (Exercises.FirstOrDefault(e => ExerciseRotation.SameExercise.Equals(e.Trimmed, text)) is { } existing)
            {
                existing.IsEnabled = true;
                position = Exercises.IndexOf(existing) + 1;
            }
            else
            {
                Exercises.Insert(position++, new ExerciseItem(text, true));
            }
        }
        Say("The built-in exercises are back, and your own are still here. Press Save to keep this.");
    }

    // ---- buttons ----

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void RestoreDefaults()
    {
        FillAllButExercises(TrackerSettings.Default);
        Say("Reminder times, schedule and advanced settings are back to their defaults. Your exercises haven't changed. Press Save to keep this.");
    }

    [RelayCommand]
    private void OpenFile() => _openFile();

    /// <summary>Read settings.json again and use it at once. If it can't be used, neither the app nor this window changes.</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void Reload()
    {
        var text = _store.ReadText();
        var load = _store.TryLoad();
        SetProblem(load.Problem);
        ProblemChanged?.Invoke(load.Problem);
        if (load.Problem is not null)
        {
            Say("settings.json couldn't be reloaded, so nothing has changed.", isError: true);
            return;
        }

        _tracker.UpdateSettings(load.Settings);
        (_fileText, _warnedFileChanged) = (text ?? _store.ReadText(), false);
        Fill(load.Settings);
        _log.LogInformation("Settings reloaded from {Path}", _store.FilePath);
        Say("Reloaded from settings.json. These settings are now in use.");
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void UseLastValid()
    {
        if (_store.LoadLastValid() is not { } settings) return;
        Fill(settings);
        Say("These are your last valid settings. Press the save button to use them.");
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void Cancel() => RequestClose?.Invoke();

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task Save()
    {
        if (!ShowFirstError()) return;

        IsSaving = true;
        try
        {
            var settings = ToSettings();
            // Off the UI thread: a file that is briefly in use is retried for up to a second or so.
            var changedOutside = await Task.Run(() =>
            {
                if (!_warnedFileChanged && File.Exists(_store.FilePath) && _store.ReadText() is { } now && now != _fileText) return true;
                _store.Save(settings);
                return false;
            });
            if (changedOutside)
            {
                _warnedFileChanged = true;
                Say("settings.json was changed outside this window. To see those changes, choose Reload Settings under Advanced on the Schedule tab. To replace them with what's here, save again.", isError: true);
                ShowAdvanced();
                return;
            }

            _tracker.UpdateSettings(settings);
            _log.LogInformation("Settings saved to {Path}", _store.FilePath);
            SetProblem(null);
            ProblemChanged?.Invoke(null);
            RequestClose?.Invoke();
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Could not save settings to {Path}", _store.FilePath);
            Say($"{SettingsProblem.SaveFailed(ex)} Your changes are still in this window, and your saved settings are as they were.", isError: true);
        }
        finally
        {
            IsSaving = false;
        }
    }

    private bool IsIdle => !IsSaving;

    /// <summary>True when everything can be saved. Otherwise brings the first mistake into view.</summary>
    private bool ShowFirstError()
    {
        int? tab = ReminderFields.Any(f => f.HasError) ? RemindersTab
            : HasHoursError || Pause.HasError ? ScheduleTab
            : Exercises.Any(e => e.HasError) ? ExercisesTab
            : null;
        var advanced = Gap.HasError || DayStartsAt is null;
        if (tab is null && !advanced) return true;

        if (tab is { } index) SelectedTab = index;
        else ShowAdvanced();
        Say(DayStartsAt is null && tab is null ? "Choose when a new day starts." : "Fix the setting marked in red, then save again.", isError: true);
        return false;
    }

    private void ShowAdvanced() => (SelectedTab, IsAdvancedOpen) = (ScheduleTab, true);

    private void Say(string text, bool isError = false) => (Status, IsStatusError) = (text, isError);
}

public sealed partial class DayOption(string shortName, string name, ActiveDays flag) : ViewModelBase
{
    public string ShortName => shortName;
    public string Name => name;
    public ActiveDays Flag => flag;
    [ObservableProperty] private bool _isSelected;
}
