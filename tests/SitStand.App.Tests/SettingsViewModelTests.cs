using SitStand.App.ViewModels;
using SitStand.Core;

namespace SitStand.App.Tests;

public sealed class SettingsViewModelTests : SettingsFixture
{
    private static readonly TrackerSettings Everything = new()
    {
        SittingReminderInterval = TimeSpan.FromMinutes(35),
        StandingReminderInterval = null,
        MovingReminderInterval = TimeSpan.FromMinutes(75),
        StandingExerciseReminderInterval = TimeSpan.FromMinutes(20),
        SnoozeDuration = TimeSpan.FromMinutes(7),
        ReminderTimeout = TimeSpan.FromSeconds(20),
        PauseDuration = TimeSpan.FromMinutes(45),
        GapThreshold = TimeSpan.FromSeconds(90),
        DayStartsAt = new TimeOnly(5, 30),
        ActiveHours = new ActiveHours(new TimeOnly(8, 15), new TimeOnly(18, 0), ActiveDays.Weekdays | ActiveDays.Saturday),
        ExerciseSuggestions = new TextList(["Don't slouch.", "March in place.", "Stretch."]),
        DisabledExerciseSuggestions = new TextList(["March in place."]),
    };

    // ---- save, cancel ----

    [Fact]
    public async Task Saving_without_changes_keeps_every_setting_exactly()
    {
        InUse(Everything);
        await Save(Open());

        Assert.True(Closed);
        Assert.Equal(Everything, Store.Load());
        Assert.Equal(Everything, Tracker.Settings);
    }

    [Fact]
    public async Task Save_writes_the_file_and_applies_at_once()
    {
        InUse(TrackerSettings.Default);
        var vm = Open();
        vm.Sitting.Minutes = 25;
        vm.Moving.IsOn = false;
        await Save(vm);

        Assert.True(Closed);
        Assert.Equal(TimeSpan.FromMinutes(25), Tracker.Settings.SittingReminderInterval);
        Assert.Null(Tracker.Settings.MovingReminderInterval);
        Assert.Equal(Tracker.Settings, Store.Load());
        Assert.Equal(TimeSpan.FromMinutes(25), Tracker.Snapshot.ReminderInterval); // the running reminder uses it too
    }

    [Fact]
    public void Cancel_changes_nothing()
    {
        InUse(Everything);
        var before = File.ReadAllText(FilePath);
        var vm = Open();
        vm.Sitting.Minutes = 5;
        vm.Exercises.Clear();
        vm.RestoreDefaultsCommand.Execute(null);
        vm.CancelCommand.Execute(null);

        Assert.True(Closed);
        Assert.Equal(before, File.ReadAllText(FilePath));
        Assert.Equal(Everything, Tracker.Settings);
    }

    [Fact]
    public async Task A_failed_save_keeps_the_edits_changes_nothing_and_can_be_tried_again()
    {
        InUse(Everything);
        var vm = Open();
        vm.Sitting.Minutes = 25;
        RefuseSaves = true;
        await Save(vm);

        Assert.False(Closed);
        Assert.False(vm.IsSaving);
        Assert.True(vm.IsStatusError);
        Assert.Contains("couldn't save your settings", vm.Status);
        Assert.Contains("still in this window", vm.Status);
        Assert.Equal(25, vm.Sitting.Minutes);
        Assert.Equal(Everything, Tracker.Settings);
        Assert.Equal(Everything, Store.Load());

        RefuseSaves = false;
        await Save(vm);
        Assert.True(Closed);
        Assert.Equal(TimeSpan.FromMinutes(25), Store.Load().SittingReminderInterval);
    }

    [Fact]
    public async Task A_backup_that_fails_stops_the_save_and_keeps_the_edits()
    {
        InUse(TrackerSettings.Default);
        File.WriteAllText(FilePath, """{ "sittingReminderInterval": "00:20:00" }""");
        var before = File.ReadAllText(FilePath);
        RefuseBackups = true;
        var vm = Open();
        vm.Sitting.Minutes = 25;
        vm.Exercises[0].Text = "March on the spot.";
        await Save(vm);

        Assert.False(Closed);
        Assert.True(vm.IsStatusError);
        Assert.Contains("settings.json.bak", vm.Status);
        Assert.Contains("still in this window", vm.Status);
        Assert.Equal(25, vm.Sitting.Minutes);
        Assert.Equal("March on the spot.", vm.Exercises[0].Text);
        Assert.Equal(before, File.ReadAllText(FilePath));
        Assert.Equal(TrackerSettings.Default, Tracker.Settings);

        RefuseBackups = false;
        await Save(vm);
        Assert.True(Closed);
        Assert.Equal(TimeSpan.FromMinutes(25), Tracker.Settings.SittingReminderInterval);
    }

    // ---- validation ----

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(1441)]
    public async Task A_time_out_of_range_is_refused(int? minutes)
    {
        InUse(Everything);
        var vm = Open();
        vm.SelectedTab = SettingsViewModel.ExercisesTab;
        vm.Sitting.Minutes = minutes;
        Assert.True(vm.Sitting.HasError);
        Assert.Equal("", vm.Sitting.Reading);
        await Save(vm);

        Assert.False(Closed);
        Assert.Equal(SettingsViewModel.RemindersTab, vm.SelectedTab); // brought into view
        Assert.Equal(Everything, Store.Load());
    }

    [Fact]
    public async Task A_mistake_in_a_switched_off_reminder_does_not_matter()
    {
        InUse(TrackerSettings.Default);
        var vm = Open();
        vm.Standing.Minutes = null;
        vm.Standing.IsOn = false;
        await Save(vm);
        Assert.True(Closed);
        Assert.Null(Tracker.Settings.StandingReminderInterval);
    }

    [Fact]
    public async Task Active_hours_need_two_different_times_and_a_day()
    {
        InUse(TrackerSettings.Default);
        var vm = Open();
        Assert.False(vm.HasHoursError);
        vm.UseActiveHours = true;
        Assert.False(vm.HasHoursError);

        vm.ActiveUntil = vm.ActiveFrom;
        Assert.Contains("different", vm.HoursError);
        vm.ActiveUntil = null;
        Assert.Contains("start and an end", vm.HoursError);
        vm.ActiveUntil = TimeSpan.FromHours(17);
        foreach (var day in vm.Days) day.IsSelected = false;
        Assert.Contains("at least one day", vm.HoursError);
        await Save(vm);
        Assert.False(Closed);
        Assert.Equal(SettingsViewModel.ScheduleTab, vm.SelectedTab);

        vm.Days.Single(d => d.Flag == ActiveDays.Tuesday).IsSelected = true;
        await Save(vm);
        Assert.True(Closed);
        Assert.Equal(new ActiveHours(new TimeOnly(9, 0), new TimeOnly(17, 0), ActiveDays.Tuesday), Store.Load().ActiveHours);
    }

    [Fact]
    public void Overnight_hours_are_allowed_and_explained()
    {
        var vm = Open();
        vm.UseActiveHours = true;
        Assert.False(vm.IsOvernight);
        (vm.ActiveFrom, vm.ActiveUntil) = (TimeSpan.FromHours(22), TimeSpan.FromHours(6));
        Assert.True(vm.IsOvernight);
        Assert.False(vm.HasHoursError);
    }

    [Fact]
    public async Task A_mistake_under_advanced_opens_advanced()
    {
        InUse(TrackerSettings.Default);
        var vm = Open();
        vm.Gap.Minutes = 0;
        await Save(vm);
        Assert.Equal(SettingsViewModel.ScheduleTab, vm.SelectedTab);
        Assert.True(vm.IsAdvancedOpen);
        Assert.False(Closed);

        vm = Open();
        vm.DayStartsAt = null;
        await Save(vm);
        Assert.True(vm.IsAdvancedOpen);
        Assert.False(Closed);
    }

    [Fact]
    public void Times_are_also_shown_in_words()
    {
        var field = new DurationField("", "", TimeSpan.FromMinutes(90), 1, 1440, 5, optional: true);
        Assert.Equal("1 hour 30 minutes", field.Reading);
        field.Minutes = 61;
        Assert.Equal("1 hour 1 minute", field.Reading);
        field.Minutes = 30;
        Assert.Equal("", field.Reading); // the box already says it
        field.Set(TimeSpan.FromSeconds(20));
        Assert.Equal("20 seconds", field.Reading);
        Assert.False(field.HasError); // hand-written, and left alone
        field.IsOn = false;
        Assert.Equal("Off", field.Reading);
        Assert.Null(field.Value);
        field.Set(null);
        field.IsOn = true;
        Assert.Equal(TimeSpan.FromMinutes(90), field.Value); // switched on: starts at the default
    }

    // ---- the two standing reminders ----

    [Theory]
    [InlineData(90, 30, false)]
    [InlineData(90, 89, false)]
    [InlineData(90, 90, true)]
    [InlineData(90, 120, true)]
    public void An_exercise_interval_that_is_not_shorter_than_the_standing_one_is_pointed_out(int standing, int exercise, bool notice)
    {
        InUse(TrackerSettings.Default with
        {
            StandingReminderInterval = TimeSpan.FromMinutes(standing),
            StandingExerciseReminderInterval = TimeSpan.FromMinutes(exercise),
        });
        Assert.Equal(notice, Open().Exercise.HasNotice); // straight away, not only after a change
    }

    [Fact]
    public void The_notice_follows_changes_to_either_reminder()
    {
        var vm = Open();
        Assert.False(vm.Exercise.HasNotice);
        vm.Standing.Minutes = 30;
        Assert.True(vm.Exercise.HasNotice);
        vm.Standing.IsOn = false;
        Assert.False(vm.Exercise.HasNotice);
        vm.Standing.IsOn = true;
        Assert.True(vm.Exercise.HasNotice);
        vm.Exercise.IsOn = false;
        Assert.False(vm.Exercise.HasNotice);
        vm.Exercise.IsOn = true;
        vm.Exercise.Minutes = null; // a real error speaks for itself
        Assert.True(vm.Exercise.HasError);
        Assert.False(vm.Exercise.HasNotice);
        vm.Exercise.Minutes = 40;
        Assert.True(vm.Exercise.HasNotice);
        vm.RestoreDefaultsCommand.Execute(null);
        Assert.False(vm.Exercise.HasNotice);
    }

    [Fact]
    public async Task The_notice_does_not_stop_a_save()
    {
        InUse(TrackerSettings.Default);
        var vm = Open();
        vm.Exercise.Minutes = 120;
        Assert.True(vm.Exercise.HasNotice);
        Assert.False(vm.Exercise.HasError);
        await Save(vm);
        Assert.True(Closed);
        Assert.Equal(TimeSpan.FromMinutes(120), Tracker.Settings.StandingExerciseReminderInterval);
    }

    // ---- exercises ----

    [Fact]
    public async Task Exercises_can_be_added_edited_removed_and_switched_off()
    {
        InUse(TrackerSettings.Default);
        var vm = Open();
        vm.NewExercise = "  Roll your shoulders. ";
        vm.AddExerciseCommand.Execute(null);
        Assert.Null(vm.NewExercise);
        vm.Exercises[0].Text = "March on the spot.";
        vm.RemoveExerciseCommand.Execute(vm.Exercises[1]);
        vm.Exercises[1].IsEnabled = false;
        await Save(vm);

        var saved = Store.Load();
        Assert.Equal(8, saved.ExerciseSuggestions.Count);
        Assert.Equal("March on the spot.", saved.ExerciseSuggestions[0]);
        Assert.Equal("Roll your shoulders.", saved.ExerciseSuggestions[^1]);
        Assert.DoesNotContain("Gently stretch your legs.", saved.ExerciseSuggestions);
        Assert.Equal(["Touch or reach toward your toes, as comfortable."], saved.DisabledExerciseSuggestions);

        Assert.False(Open().Exercises[1].IsEnabled); // and it is still there to switch back on
    }

    [Fact]
    public void Blank_and_duplicate_additions_are_refused_with_a_reason()
    {
        var vm = Open();
        vm.NewExercise = "   ";
        vm.AddExerciseCommand.Execute(null);
        Assert.NotNull(vm.NewExerciseError);
        vm.NewExercise = "MARCH in place. ";
        Assert.Null(vm.NewExerciseError); // typing clears it
        vm.AddExerciseCommand.Execute(null);
        Assert.Contains("already", vm.NewExerciseError);
        Assert.Equal(8, vm.Exercises.Count);
    }

    [Fact]
    public async Task Blank_and_duplicate_edits_block_saving_until_fixed()
    {
        InUse(TrackerSettings.Default);
        var vm = Open();
        vm.Exercises[0].Text = " ";
        vm.Exercises[2].Text = vm.Exercises[1].Text!.ToUpperInvariant();
        Assert.Contains("blank", vm.Exercises[0].Error);
        Assert.Null(vm.Exercises[1].Error);
        Assert.Contains("already", vm.Exercises[2].Error);
        await Save(vm);
        Assert.False(Closed);
        Assert.Equal(SettingsViewModel.ExercisesTab, vm.SelectedTab);

        vm.RemoveExerciseCommand.Execute(vm.Exercises[1]); // removing the original clears its duplicate too
        Assert.Null(vm.Exercises[1].Error);
        vm.Exercises[0].Text = "Stretch.";
        await Save(vm);
        Assert.True(Closed);
    }

    [Fact]
    public async Task An_empty_list_can_be_saved_and_says_what_it_means()
    {
        InUse(TrackerSettings.Default);
        var vm = Open();
        Assert.False(vm.NoExercisesOn);
        foreach (var e in vm.Exercises) e.IsEnabled = false;
        Assert.True(vm.NoExercisesOn);
        vm.Exercises.Clear();
        Assert.True(vm.NoExercisesOn);
        await Save(vm);
        Assert.Empty(Store.Load().ExerciseSuggestions);
    }

    [Fact]
    public void Blanks_and_duplicates_in_the_file_are_tidied_up_in_the_window()
    {
        InUse(TrackerSettings.Default with { ExerciseSuggestions = new TextList(["a", "", "A ", "b"]) });
        var vm = Open();
        Assert.Equal(["a", "b"], vm.Exercises.Select(e => e.Text));
        Assert.All(vm.Exercises, e => Assert.False(e.HasError));
    }

    [Fact]
    public void Restoring_the_built_in_exercises_keeps_custom_ones()
    {
        InUse(TrackerSettings.Default with
        {
            ExerciseSuggestions = new TextList(["Mine first.", "Take a short walk.", "Gently stretch your legs.", "Mine last."]),
            DisabledExerciseSuggestions = new TextList(["Take a short walk.", "Mine last."]),
        });
        var vm = Open();
        vm.RestoreBuiltInExercisesCommand.Execute(null);

        var texts = vm.Exercises.Select(e => e.Text!).ToArray();
        Assert.Equal(10, texts.Length);
        Assert.Equal(10, texts.Distinct().Count());
        Assert.All(TrackerSettings.DefaultExerciseSuggestions, d => Assert.True(vm.Exercises.Single(e => e.Text == d).IsEnabled));
        Assert.Contains("Mine first.", texts);
        Assert.False(vm.Exercises.Single(e => e.Text == "Mine last.").IsEnabled); // custom ones are left just as they were
    }

    [Fact]
    public async Task Restore_defaults_resets_everything_except_exercises_and_says_so()
    {
        InUse(Everything);
        var vm = Open();
        vm.RestoreDefaultsCommand.Execute(null);
        Assert.Contains("Your exercises haven't changed", vm.Status);
        Assert.Contains("Press Save", vm.Status);
        Assert.Equal(Everything, Store.Load()); // not until Save
        await Save(vm);

        Assert.Equal(TrackerSettings.Default with
        {
            ExerciseSuggestions = Everything.ExerciseSuggestions,
            DisabledExerciseSuggestions = Everything.DisabledExerciseSuggestions,
        }, Store.Load());
    }

    // ---- a settings file with a problem ----

    [Fact]
    public async Task Opening_with_an_invalid_file_warns_and_only_replaces_it_on_save()
    {
        InUse(Everything);
        File.WriteAllText(FilePath, Broken);
        var vm = Open();

        Assert.True(vm.HasProblem);
        Assert.Contains("line 1", vm.Problem!.Message);
        Assert.Contains("settings it already had", vm.ProblemDetail);
        Assert.Equal("Replace File and Save", vm.SaveLabel);
        Assert.Equal(35, vm.Sitting.Minutes); // the settings in use, not the defaults
        Assert.Equal(Broken, File.ReadAllText(FilePath));

        await Save(vm);
        Assert.True(Closed);
        Assert.Null(Problems.Last());
        Assert.Equal(Everything, Store.Load());
        var copy = Assert.Single(Directory.GetFiles(Path.GetDirectoryName(FilePath)!, "settings.invalid-*.json"));
        Assert.Equal(Broken, File.ReadAllText(copy));
    }

    [Fact]
    public async Task The_last_valid_settings_can_be_brought_back()
    {
        InUse(Everything);
        File.WriteAllText(FilePath, Broken);
        Tracker.UpdateSettings(TrackerSettings.Default); // as after a restart
        var vm = Open(Store.TryLoad().Problem);
        Assert.Contains("default settings", vm.ProblemDetail);
        Assert.True(vm.CanUseLastValid);

        vm.UseLastValidCommand.Execute(null);
        await Save(vm);
        Assert.Equal(Everything, Tracker.Settings);
        Assert.Equal(Everything, Store.Load());
    }

    [Fact]
    public void A_failed_reload_keeps_the_settings_in_use_and_the_edits()
    {
        InUse(Everything);
        var vm = Open();
        vm.Sitting.Minutes = 25;
        File.WriteAllText(FilePath, Broken);
        vm.ReloadCommand.Execute(null);

        Assert.Equal(Everything, Tracker.Settings);
        Assert.Equal(25, vm.Sitting.Minutes);
        Assert.True(vm.HasProblem);
        Assert.NotNull(Assert.Single(Problems));
    }

    [Fact]
    public void Reload_applies_an_edited_file_at_once()
    {
        InUse(TrackerSettings.Default);
        File.WriteAllText(FilePath, Broken);
        var vm = Open();
        File.WriteAllText(FilePath, """{ "sittingReminderInterval": "00:20:00" }""");
        vm.ReloadCommand.Execute(null);

        Assert.False(vm.HasProblem);
        Assert.Null(Problems.Last());
        Assert.Equal(20, vm.Sitting.Minutes);
        Assert.Equal(TimeSpan.FromMinutes(20), Tracker.Settings.SittingReminderInterval);
    }

    [Fact]
    public void Hand_edits_that_are_not_in_use_yet_are_pointed_out()
    {
        InUse(TrackerSettings.Default);
        File.WriteAllText(FilePath, """{ "sittingReminderInterval": "00:20:00" }""");
        var vm = Open();
        Assert.Equal(20, vm.Sitting.Minutes);
        Assert.Contains("aren't in use yet", vm.Status);
        Assert.Equal(TrackerSettings.Default, Tracker.Settings);
    }

    [Fact]
    public void A_file_that_has_been_fixed_since_startup_is_used_when_the_window_opens()
    {
        File.WriteAllText(FilePath, Broken);
        var problem = Store.TryLoad().Problem;
        File.WriteAllText(FilePath, """{ "sittingReminderInterval": "00:20:00" }""");
        var vm = Open(problem);
        Assert.False(vm.HasProblem);
        Assert.Equal(TimeSpan.FromMinutes(20), Tracker.Settings.SittingReminderInterval);
    }

    [Fact]
    public async Task A_file_edited_while_the_window_is_open_is_not_overwritten_without_warning()
    {
        InUse(TrackerSettings.Default);
        var vm = Open();
        const string edited = """{ "sittingReminderInterval": "00:20:00" }""";
        File.WriteAllText(FilePath, edited);
        vm.Sitting.Minutes = 25;
        await Save(vm);
        Assert.False(Closed);
        Assert.Contains("changed outside this window", vm.Status);
        Assert.Equal(edited, File.ReadAllText(FilePath));

        await Save(vm); // told, and still wants it
        Assert.True(Closed);
        Assert.Equal(TimeSpan.FromMinutes(25), Store.Load().SittingReminderInterval);
    }

    [Fact]
    public async Task A_file_that_could_not_be_created_is_reported_and_created_by_save()
    {
        RefuseSaves = true;
        var problem = Store.TryLoad().Problem;
        var vm = Open(problem);
        Assert.Equal(SettingsProblemKind.CannotCreate, vm.Problem?.Kind);
        Assert.Equal("Save", vm.SaveLabel);

        RefuseSaves = false;
        await Save(vm);
        Assert.True(Closed);
        Assert.True(File.Exists(FilePath));
    }
}
