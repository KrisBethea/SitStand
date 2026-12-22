using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Microsoft.Extensions.Logging;
using SitStand.App.Services;
using SitStand.App.Tray;
using SitStand.App.ViewModels;
using SitStand.App.Views;
using SitStand.Core;
using SitStand.Core.Model;

namespace SitStand.App;

/// <summary>
/// UI composition root: owns the tray icon, the alert window, the dashboard, the Settings window and the About
/// window, and wires tracker events (which arrive on the timer thread) onto the UI thread. Everything below this is
/// either plain Core/Storage or a dumb view.
/// </summary>
public sealed class AppShell : IDisposable
{
    private readonly IClassicDesktopStyleApplicationLifetime _desktop;
    private readonly AppHost _host;
    private readonly ILogger<AppShell> _log;
    private readonly SingleInstanceGuard _instance;
    private TrayController? _tray;
    private AlertWindow? _alert;
    private Guid _alertFor;
    private DashboardWindow? _dashboard;
    private AboutWindow? _about;
    private SettingsWindow? _settings;
    private SettingsProblem? _settingsProblem;

    private AppShell(IClassicDesktopStyleApplicationLifetime desktop, AppHost host, SingleInstanceGuard instance)
    {
        _desktop = desktop;
        _host = host;
        _instance = instance;
        _log = host.LoggerFactory.CreateLogger<AppShell>();
    }

    public static AppShell Start(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var host = AppHost.Create();

        var instance = SingleInstanceGuard.TryAcquire(host.Paths.LockFile);
        if (instance is null)
        {
            host.LoggerFactory.CreateLogger<AppShell>().LogWarning("Another instance is already running; exiting.");
            Dispatcher.UIThread.Post(() => desktop.Shutdown(1));
            return new AppShell(desktop, host, SingleInstanceGuard.None);
        }

        host.StartTracking();

        var shell = new AppShell(desktop, host, instance);
        shell.WireUp();
        return shell;
    }

    private void WireUp()
    {
        var tracker = _host.Tracker;

        _tray = new TrayController(tracker, _host.Time, new TrayActions(
            OpenDashboard: ShowDashboard,
            OpenSettings: ShowSettings,
            OpenDataFolder: () => Shell.Open(_host.Paths.DataDirectory, _log),
            ShowAbout: ShowAbout,
            Quit: Quit));

        tracker.ReminderDue += (_, reminder) => Dispatcher.UIThread.Post(() => ShowAlert(reminder));
        tracker.StateChanged += (_, snapshot) => Dispatcher.UIThread.Post(() =>
        {
            // Alert answered, timed out, or made moot by a time gap: take it down.
            if (!snapshot.HasPendingReminder) _alert?.Close();
        });

        _log.LogInformation("SitStand ready. Data in {Dir}", _host.Paths.DataDirectory);

        // A tray icon can be hidden, so a settings file that is being ignored gets a window, not just a menu item.
        if (_host.StartupSettingsProblem is { } problem)
        {
            SettingsProblemChanged(problem);
            ShowSettings();
        }
    }

    private void ShowAlert(Reminder reminder)
    {
        if (_alert is not null)
        {
            if (_alertFor == reminder.Id)
            {
                _alert.Activate();
                return;
            }
            // The reminder on screen timed out and a different one fired on the same tick (possible now that
            // there is more than one kind). Never two windows, and never old wording on the new reminder's buttons.
            _alert.Close();
        }

        var vm = new AlertViewModel(_host.Tracker, reminder);
        var window = new AlertWindow { DataContext = vm };
        vm.RequestClose += () => window.Close();
        window.Closed += (_, _) =>
        {
            if (_alert == window) _alert = null;
        };
        _alert = window;
        _alertFor = reminder.Id;
        window.Show();
        window.Activate();
    }

    private void ShowDashboard()
    {
        if (_dashboard is not null)
        {
            _dashboard.Activate();
            return;
        }

        var vm = new DashboardViewModel(_host.Tracker, _host.Time);
        var window = new DashboardWindow { DataContext = vm };
        window.Closed += (_, _) =>
        {
            vm.Dispose();
            _dashboard = null;
        };
        _dashboard = window;
        window.Show();
        window.Activate();
    }

    private void ShowAbout()
    {
        if (_about is not null)
        {
            _about.Activate();
            return;
        }

        var window = new AboutWindow { DataContext = new AboutViewModel() };
        window.Closed += (_, _) => _about = null;
        _about = window;
        window.Show();
        window.Activate();
    }

    private void ShowSettings()
    {
        if (_settings is not null)
        {
            _settings.Activate();
            return;
        }

        var vm = new SettingsViewModel(
            _host.Tracker,
            _host.SettingsStore,
            () => Shell.Open(_host.SettingsStore.FilePath, _log),
            _settingsProblem,
            _host.LoggerFactory.CreateLogger<SettingsViewModel>());
        // Opening the window reads the file again, which can find a new problem or that an old one is gone.
        SettingsProblemChanged(vm.Problem);

        var window = new SettingsWindow { DataContext = vm };
        vm.ProblemChanged += SettingsProblemChanged;
        vm.RequestClose += window.Close;
        window.Closed += (_, _) => _settings = null;
        _settings = window;
        window.Show();
        window.Activate();
    }

    private void SettingsProblemChanged(SettingsProblem? problem)
    {
        _settingsProblem = problem;
        if (_tray is not null) _tray.HasSettingsProblem = problem is not null;
    }

    private void Quit()
    {
        _log.LogInformation("Quit requested");
        _desktop.Shutdown();
    }

    public void Dispose()
    {
        _tray?.Dispose();
        _host.Dispose();
        _instance.Dispose();
    }
}
