using Microsoft.Extensions.Time.Testing;
using SitStand.App.ViewModels;
using SitStand.Core;
using SitStand.Core.Journal;
using SitStand.Storage;

namespace SitStand.App.Tests;

/// <summary>A tracker and a settings file in a folder of their own, and a file system that can be told to refuse saves.</summary>
public abstract class SettingsFixture : IDisposable
{
    protected const string Broken = "{ \"sittingReminderInterval\": \"00:20:00\",, }";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "SitStand.Tests", Guid.NewGuid().ToString("N"));

    protected string FilePath => Path.Combine(_dir, "settings.json");
    protected JsonSettingsStore Store { get; }
    protected FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 9, 28, 13, 0, 0, TimeSpan.Zero));
    protected ActivityTracker Tracker { get; }
    protected bool RefuseSaves { get; set; }
    protected bool RefuseBackups { get; set; }
    protected bool Closed { get; private set; }
    protected List<SettingsProblem?> Problems { get; } = [];

    protected SettingsFixture()
    {
        Directory.CreateDirectory(_dir);
        Store = new JsonSettingsStore(FilePath, files: new AtomicFile((from, to) =>
        {
            if (RefuseSaves || (RefuseBackups && to.EndsWith(".bak", StringComparison.Ordinal))) throw new UnauthorizedAccessException("Access to the path is denied.");
            File.Move(from, to, overwrite: true);
        }, wait: _ => { }));
        Tracker = new ActivityTracker(TrackerSettings.Default, new ActivityHistory(), new InMemoryJournal(), Time);
        Tracker.Initialize(null);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    /// <summary>Settings that are both saved and in use, as in an app that has been running for a while.</summary>
    protected void InUse(TrackerSettings settings)
    {
        Store.Save(settings);
        Tracker.UpdateSettings(Store.Load());
    }

    protected SettingsViewModel Open(SettingsProblem? knownProblem = null)
    {
        Closed = false;
        var vm = new SettingsViewModel(Tracker, Store, () => { }, knownProblem);
        vm.RequestClose += () => Closed = true;
        vm.ProblemChanged += Problems.Add;
        return vm;
    }

    protected static Task Save(SettingsViewModel vm) => vm.SaveCommand.ExecuteAsync(null);
}
