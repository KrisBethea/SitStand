using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using SitStand.App.Services;
using SitStand.Core;
using SitStand.Core.Model;
using SitStand.Core.Stats;

namespace SitStand.App.Tray;

public sealed record TrayActions(
    Action OpenDashboard,
    Action OpenSettings,
    Action OpenDataFolder,
    Action ShowAbout,
    Action Quit);

/// <summary>
/// The tray icon and its menu. Built in code rather than XAML because half the items change their
/// text or visibility with state, and a NativeMenu is a plain object graph either way.
///
/// The icon is checked once a second and only pushed to the platform when its shape or colour changes.
/// Menu items differ by platform:
/// - Windows builds the menu from these properties on each right-click and never raises
///   <see cref="NativeMenu.NeedsUpdate"/>, so they are refreshed every second. While the menu is closed
///   that is a managed property set with no native call.
/// - macOS raises NeedsUpdate synchronously before AppKit draws the menu, so items are refreshed then
///   and every second while the menu is open, and left alone while it's closed.
/// </summary>
public sealed class TrayController : IDisposable
{
    private static readonly bool IsMacOS = OperatingSystem.IsMacOS();

    private readonly ActivityTracker _tracker;
    private readonly TimeProvider _time;
    private readonly TrayActions _actions;
    private readonly TrayIconRenderer _renderer = new();

    private readonly TrayIcon _icon;
    private readonly NativeMenuItem _status;
    private readonly NativeMenuItem _today;
    private readonly NativeMenuItem _settingsProblem;
    private readonly NativeMenuItem _moving;
    private readonly NativeMenuItem _standing;
    private readonly NativeMenuItem _sitting;
    private readonly NativeMenuItem _snooze;
    private readonly NativeMenuItem _pause;
    private readonly NativeMenuItem _resume;
    private readonly DispatcherTimer _timer;

    private (TrayIconRenderer.Shape, Avalonia.Media.Color)? _iconKey;
    private DailyStats? _todayStats;
    private bool _statsDirty = true;
    private bool _menuOpen;

    public TrayController(ActivityTracker tracker, TimeProvider time, TrayActions actions)
    {
        _tracker = tracker;
        _time = time;
        _actions = actions;

        _status = new NativeMenuItem("Starting…") { IsEnabled = false };
        _today = new NativeMenuItem("Today: —") { IsEnabled = false };
        _settingsProblem = Item("⚠ Settings file problem…", actions.OpenSettings);

        _moving = Item("I'm Moving", tracker.StartMoving);
        _standing = Item("I'm Standing", tracker.StartStanding);
        _sitting = Item("Back to Sitting", tracker.BackToSitting);
        _snooze = Item("Snooze", () => tracker.Snooze());
        _pause = Item("Pause reminders", () => tracker.Pause());
        _resume = Item("Resume reminders", tracker.Resume);

        var menu = new NativeMenu();
        menu.Items.Add(_status);
        menu.Items.Add(_today);
        menu.Items.Add(_settingsProblem);
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(_moving);
        menu.Items.Add(_standing);
        menu.Items.Add(_sitting);
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(_snooze);
        menu.Items.Add(_pause);
        menu.Items.Add(_resume);
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(Item("Open Dashboard", actions.OpenDashboard));
        menu.Items.Add(Item("Settings…", actions.OpenSettings));
        menu.Items.Add(Item("Open Data Folder…", actions.OpenDataFolder));
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(Item("About SitStand", actions.ShowAbout));
        menu.Items.Add(Item("Quit SitStand", actions.Quit));
        menu.NeedsUpdate += (_, _) => Refresh(updateMenu: true);
        menu.Opening += (_, _) => _menuOpen = true;
        menu.Closed += (_, _) => _menuOpen = false;

        // No tooltip on macOS. Re-setting NSStatusBarButton.toolTip every second left the tooltip showing up
        // at random screen positions over other apps after the app had run a while. The menu already shows
        // the live status there, so the tooltip added nothing. It must be empty, not null: TrayIcon.Attach()
        // always passes ToolTipText to Avalonia.Native, whose interop throws on null.
        _icon = new TrayIcon { Menu = menu, ToolTipText = IsMacOS ? string.Empty : "SitStand" };
        // Left-click (Windows/Linux only; macOS opens the menu regardless) goes straight to the dashboard.
        _icon.Clicked += (_, _) => actions.OpenDashboard();
        TrayIcon.SetIcons(Application.Current!, new TrayIcons { _icon });

        tracker.StateChanged += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            _statsDirty = true;
            Refresh();
        });

        Refresh(updateMenu: true);
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Refresh());
        _timer.Start();
    }

    /// <summary>Whether settings.json has a problem the user should know about. Shown in the menu until it's dealt with.</summary>
    public bool HasSettingsProblem { get; set; }

    private void Refresh(bool updateMenu = false)
    {
        var s = _tracker.Snapshot;
        var settings = _tracker.Settings;

        // Elapsed time moves the icon from green to amber to red, so the icon is checked on every tick on every platform.
        var key = _renderer.Describe(s);
        if (_iconKey != key)
        {
            _icon.Icon = _renderer.IconFor(s);
            _iconKey = key;
        }

        if (IsMacOS && !updateMenu && !_menuOpen) return;

        _status.Header = StatusText(s);
        _today.Header = TodayText(s);

        _settingsProblem.IsVisible = HasSettingsProblem;

        _moving.IsEnabled = s.Activity != Activity.Moving;
        _standing.IsEnabled = s.Activity != Activity.Standing;
        _sitting.IsEnabled = s.Activity != Activity.Sitting;

        var remindable = s.Activity is Activity.Sitting or Activity.Standing;
        _snooze.IsVisible = remindable;
        _snooze.Header = $"Snooze {CheckInText.Spoken(settings.SnoozeDuration)}";
        _pause.IsVisible = !s.IsPaused;
        _pause.Header = $"Pause reminders for {Formatting.Coarse(settings.PauseDuration)}";
        _resume.IsVisible = s.IsPaused;
        _resume.Header = s.PausedUntil is { } until ? $"Resume reminders (paused until {until.LocalDateTime:t})" : "Resume reminders";

        if (!IsMacOS) _icon.ToolTipText = $"SitStand — {_status.Header}";
    }

    private string StatusText(TrackerSnapshot s)
    {
        var text = $"{Formatting.Label(s.Activity)}: {Formatting.Clock(s.Elapsed)}";
        if (s.IsPaused) text += "  ·  paused";
        else if (s.PendingReminder is { Kind: ReminderKind.MovingCheckIn }) text += "  ·  checking in";
        else if (s.HasPendingReminder) text += "  ·  time to move";
        else if (s.SnoozeCount > 0) text += $"  ·  snoozed ×{s.SnoozeCount}";
        else if (!s.IsWithinActiveHours) text += "  ·  outside active hours";
        return text;
    }

    private string TodayText(TrackerSnapshot s)
    {
        var zone = _time.LocalTimeZone;
        var today = DayWindow.DayOf(s.Now, _tracker.Settings.DayStartsAt, zone);

        if (_statsDirty || _todayStats is null || _todayStats.Day != today)
        {
            _todayStats = DailyStatsCalculator.ForDay(_tracker.History, today, _tracker.Settings, zone, s.Now);
            _statsDirty = false;
        }

        var breaks = Formatting.Plural(_todayStats.MovementBreaks, "movement break");
        return $"Today: {breaks}  ·  longest sit {Formatting.Coarse(_todayStats.LongestSittingStretch)}";
    }

    private static NativeMenuItem Item(string header, Action action)
    {
        var item = new NativeMenuItem(header);
        item.Click += (_, _) => action();
        return item;
    }

    public void Dispose()
    {
        _timer.Stop();
        _icon.Dispose();
    }
}
