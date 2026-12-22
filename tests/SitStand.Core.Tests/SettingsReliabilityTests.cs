using Microsoft.Extensions.Logging;
using SitStand.Storage;

namespace SitStand.Core.Tests;

/// <summary>What happens to settings.json and the heartbeat when the disk, or the person editing the file, gets it wrong.</summary>
public sealed class SettingsReliabilityTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "SitStand.Tests", Guid.NewGuid().ToString("N"));
    private readonly string _path;
    private readonly List<TimeSpan> _waits = [];

    private static readonly TrackerSettings Mine = TrackerSettings.Default with { SittingReminderInterval = TimeSpan.FromMinutes(35) };
    // The mistake that really happened: a doubled comma.
    private const string Broken = "{\n  \"sittingReminderInterval\": \"00:20:00\",,\n  \"snoozeDuration\": \"00:10:00\"\n}";

    public SettingsReliabilityTests()
    {
        Directory.CreateDirectory(_dir);
        _path = Path.Combine(_dir, "settings.json");
    }

    public void Dispose()
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(_dir)) File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(_dir, recursive: true);
        }
        catch { /* best effort */ }
    }

    /// <summary>File replacement that is refused the first <paramref name="times"/> times, the way Windows refuses it.</summary>
    private AtomicFile Refusing(int times, Exception? with = null)
    {
        var left = times;
        return new AtomicFile(
            (from, to) =>
            {
                if (left-- > 0) throw with ?? new UnauthorizedAccessException("Access to the path is denied.");
                File.Move(from, to, overwrite: true);
            },
            _waits.Add,
            retry: true);
    }

    private string[] InvalidCopies => Directory.GetFiles(_dir, "settings.invalid-*.json");

    // ---- retries ----

    [Fact]
    public void A_file_that_is_briefly_in_use_is_retried_and_saved()
    {
        new JsonSettingsStore(_path, files: Refusing(3)).Save(Mine);

        Assert.Equal(Mine, new JsonSettingsStore(_path).Load());
        Assert.Equal(AtomicFile.RetryDelays.Take(3), _waits);
    }

    [Fact]
    public void Retries_are_bounded_and_the_real_error_comes_out()
    {
        new JsonSettingsStore(_path).Save(Mine);
        new JsonSettingsStore(_path).Load(); // backed up already, so the save itself is what fails
        var original = File.ReadAllText(_path);

        var store = new JsonSettingsStore(_path, files: Refusing(int.MaxValue));
        Assert.Throws<UnauthorizedAccessException>(() => store.Save(TrackerSettings.Default));

        Assert.Equal(AtomicFile.RetryDelays, _waits);
        Assert.True(AtomicFile.RetryDelays.Sum(d => d.TotalSeconds) < 1);
        Assert.Equal(original, File.ReadAllText(_path));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    [Fact]
    public void Errors_that_waiting_cannot_fix_are_not_retried()
    {
        var full = new IOException("There is not enough space on the disk.", unchecked((int)0x80070070));
        Assert.Throws<IOException>(() => Refusing(1, full).Replace(_path, "x"u8));
        Assert.Empty(_waits);
    }

    [Fact]
    public void A_read_only_file_fails_at_once_on_windows_and_is_left_alone()
    {
        if (!OperatingSystem.IsWindows()) return; // elsewhere, replacing a read-only file is allowed
        new JsonSettingsStore(_path).Save(Mine);
        File.SetAttributes(_path, FileAttributes.ReadOnly);

        var files = new AtomicFile(wait: _waits.Add);
        Assert.Throws<UnauthorizedAccessException>(() => files.Replace(_path, "x"u8));

        Assert.Empty(_waits);
        Assert.Equal(Mine, new JsonSettingsStore(_path).Load());
    }

    [Fact]
    public void A_real_file_held_open_by_another_program_is_waited_for_on_windows()
    {
        if (!OperatingSystem.IsWindows()) return; // elsewhere, an open file can be replaced
        new JsonSettingsStore(_path).Save(TrackerSettings.Default);
        var scanner = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

        // Lets go at the third wait, the way a scanner does when it finishes.
        var files = new AtomicFile(wait: d => { _waits.Add(d); if (_waits.Count == 3) scanner.Dispose(); });
        new JsonSettingsStore(_path, files: files).Save(Mine);

        Assert.Equal(3, _waits.Count);
        Assert.Equal(Mine, new JsonSettingsStore(_path).Load());
    }

    // ---- loading ----

    [Fact]
    public void First_start_survives_not_being_able_to_create_the_file()
    {
        var load = new JsonSettingsStore(_path, files: Refusing(int.MaxValue)).TryLoad();

        Assert.Equal(TrackerSettings.Default, load.Settings);
        Assert.Equal(SettingsProblemKind.CannotCreate, load.Problem?.Kind);
    }

    [Fact]
    public void An_invalid_file_gives_defaults_says_which_line_and_is_not_touched()
    {
        File.WriteAllText(_path, Broken);
        var store = new JsonSettingsStore(_path);

        var load = store.TryLoad();

        Assert.Equal(TrackerSettings.Default, load.Settings);
        Assert.Equal(SettingsProblemKind.InvalidFile, load.Problem?.Kind);
        Assert.Equal("There's a mistake in settings.json on line 2.", load.Problem?.Message);
        Assert.Equal(Broken, File.ReadAllText(_path));
        Assert.Null(store.LoadLastValid());
    }

    [Theory]
    [InlineData("""{ "snoozeDuration": "soon" }""", "near \"snoozeDuration\"")]
    [InlineData("""{ "snoozeDuration": "00:00:00" }""", "SnoozeDuration must be positive.")]
    [InlineData("""{ "activeHours": { "start": "09:00", "end": "09:00" } }""", "Start and End must differ")]
    [InlineData("", "line 1")]
    public void The_problem_says_what_to_look_for(string json, string expected)
    {
        File.WriteAllText(_path, json);
        var message = new JsonSettingsStore(_path).TryLoad().Problem?.Message;
        Assert.Contains(expected, message);
        Assert.DoesNotContain("Parameter", message);
    }

    [Fact]
    public void The_last_valid_settings_survive_a_bad_edit()
    {
        new JsonSettingsStore(_path).Save(Mine);
        new JsonSettingsStore(_path).Load();  // the app runs with them...
        File.WriteAllText(_path, Broken);     // ...then someone edits the file

        var store = new JsonSettingsStore(_path);
        Assert.NotNull(store.TryLoad().Problem);
        Assert.Equal(Mine, store.LoadLastValid());
    }

    // ---- saving ----

    [Fact]
    public void Saving_keeps_the_previous_valid_file_with_its_comments()
    {
        const string commented = "{\n  // my own note\n  \"sittingReminderInterval\": \"00:45:00\"\n}";
        File.WriteAllText(_path, commented);
        var store = new JsonSettingsStore(_path);

        store.Save(Mine);

        Assert.Equal(commented, File.ReadAllText(store.BackupPath));
        Assert.Equal(TimeSpan.FromMinutes(45), store.LoadLastValid()!.SittingReminderInterval);
    }

    [Fact]
    public void Saving_over_an_invalid_file_keeps_a_copy_and_leaves_the_last_valid_one_alone()
    {
        var store = new JsonSettingsStore(_path);
        store.Save(Mine);
        store.Load();
        File.WriteAllText(_path, Broken);

        store.Save(TrackerSettings.Default);

        Assert.Equal(Broken, File.ReadAllText(Assert.Single(InvalidCopies)));
        Assert.Equal(Mine, store.LoadLastValid());
        Assert.Equal(TrackerSettings.Default, store.Load());
    }

    /// <summary>Refuses to write the backup, and nothing else.</summary>
    private static readonly AtomicFile NoBackups = new((from, to) =>
    {
        if (to.EndsWith(".bak", StringComparison.Ordinal)) throw new UnauthorizedAccessException("Access to the path is denied.");
        File.Move(from, to, overwrite: true);
    }, wait: _ => { });

    [Fact]
    public void A_valid_file_is_not_replaced_when_it_cannot_be_backed_up()
    {
        const string mine = "{\n  // my own note\n  \"sittingReminderInterval\": \"00:45:00\"\n}";
        File.WriteAllText(_path, mine);
        var store = new JsonSettingsStore(_path, files: NoBackups);

        var ex = Assert.Throws<SettingsBackupException>(() => store.Save(Mine));

        Assert.Equal(mine, File.ReadAllText(_path));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
        Assert.IsType<UnauthorizedAccessException>(ex.InnerException); // the real cause is not hidden
        Assert.Contains("settings.json.bak", SettingsProblem.SaveFailed(ex));
        Assert.Contains("Access to the file was denied", SettingsProblem.SaveFailed(ex));

        new JsonSettingsStore(_path).Save(Mine); // once the backup can be written again, so can the settings
        Assert.Equal(Mine, new JsonSettingsStore(_path).Load());
    }

    [Fact]
    public void Reading_settings_does_not_depend_on_backing_them_up()
    {
        new JsonSettingsStore(_path).Save(Mine);
        var load = new JsonSettingsStore(_path, files: NoBackups).TryLoad();
        Assert.Equal(new SettingsLoad(Mine), load);
    }

    [Fact]
    public void An_invalid_file_is_not_replaced_when_no_copy_of_it_can_be_kept()
    {
        File.WriteAllText(_path, Broken);

        Assert.Throws<SettingsBackupException>(() => new JsonSettingsStore(_path, files: Refusing(int.MaxValue)).Save(Mine));

        Assert.Equal(Broken, File.ReadAllText(_path));
    }

    [Fact]
    public void Trying_a_failed_save_again_does_not_pile_up_copies()
    {
        File.WriteAllText(_path, Broken);
        var moves = 0;
        var files = new AtomicFile((from, to) =>
        {
            if (++moves == 2) throw new IOException("disk full"); // the copy is kept, then the save fails
            File.Move(from, to, overwrite: true);
        });
        var store = new JsonSettingsStore(_path, files: files);

        Assert.Throws<IOException>(() => store.Save(Mine));
        store.Save(Mine);

        Assert.Single(InvalidCopies);
        Assert.Equal(Mine, store.Load());
    }

    [Fact]
    public void Invalid_settings_never_reach_the_file()
    {
        var store = new JsonSettingsStore(_path);
        store.Save(Mine);
        Assert.Throws<ArgumentException>(() => store.Save(Mine with { SnoozeDuration = TimeSpan.Zero }));
        Assert.Equal(Mine, store.Load());
    }

    [Fact]
    public void Apostrophes_and_accents_are_written_as_typed()
    {
        new JsonSettingsStore(_path).Save(Mine with { ExerciseSuggestions = new TextList(["Don't slouch.", "Étirez-vous."]) });
        var text = File.ReadAllText(_path);
        Assert.Contains("Don't slouch.", text);
        Assert.Contains("Étirez-vous.", text);
    }

    [Fact]
    public void A_v0_3_0_file_loads_with_every_exercise_on()
    {
        File.WriteAllText(_path, """{ "sittingReminderInterval": "00:35:00", "exerciseSuggestions": ["March in place.", "Stretch."] }""");
        var settings = new JsonSettingsStore(_path).Load();
        Assert.Equal(["March in place.", "Stretch."], settings.EnabledExerciseSuggestions);
        Assert.Empty(settings.DisabledExerciseSuggestions);
    }

    // ---- heartbeat ----

    [Fact]
    public void A_heartbeat_that_cannot_be_written_is_logged_once_and_recovers()
    {
        var path = Path.Combine(_dir, "heartbeat");
        var log = new CountingLogger<HeartbeatFile>();
        var attempts = AtomicFile.RetryDelays.Count + 1;
        var heartbeat = new HeartbeatFile(path, log, Refusing(attempts * 3));
        var at = TrackerHarness.DefaultStart;

        for (var i = 0; i < 3; i++) heartbeat.Write(at); // three whole ticks fail
        Assert.Equal(1, log.Warnings);
        Assert.Null(heartbeat.Read());

        heartbeat.Write(at.AddMinutes(1));
        Assert.Equal(at.AddMinutes(1), heartbeat.Read());
    }

    [Fact]
    public void A_heartbeat_that_cannot_be_read_counts_as_missing()
    {
        var path = Path.Combine(_dir, "heartbeat");
        Assert.Null(new HeartbeatFile(path).Read());
        File.WriteAllText(path, "yesterday, probably");
        Assert.Null(new HeartbeatFile(path).Read());

        if (!OperatingSystem.IsWindows()) return;
        using var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Null(new HeartbeatFile(path, files: new AtomicFile(wait: _ => { })).Read());
    }

    private sealed class CountingLogger<T> : ILogger<T>
    {
        public int Warnings { get; private set; }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> format)
        {
            if (level == LogLevel.Warning) Warnings++;
        }
    }
}
