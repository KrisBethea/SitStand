using CommunityToolkit.Mvvm.ComponentModel;

namespace SitStand.App.ViewModels;

/// <summary>
/// One length of time in the Settings window: a number of minutes, and for the optional reminders a switch.
/// A hand-written value the minutes box can't show exactly (20 seconds, say) is kept as it was unless it's changed.
/// </summary>
public sealed partial class DurationField : ViewModelBase
{
    private readonly int _min;
    private readonly int _max;
    private readonly TimeSpan _whenSwitchedOn;
    private TimeSpan _loaded;

    public string Label { get; }
    public string Hint { get; }
    public int Step { get; }
    public bool IsOptional { get; }
    public bool IsRequired => !IsOptional;
    public string MinutesName => $"{Label}, in minutes";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Reading), nameof(Error), nameof(HasError))]
    private decimal? _minutes;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Reading), nameof(Error), nameof(HasError))]
    private bool _isOn = true;

    /// <param name="fallback">The default, also used when a reminder that was off is switched on.</param>
    public DurationField(string label, string hint, TimeSpan fallback, int min, int max, int step, bool optional = false)
    {
        (Label, Hint, Step, IsOptional) = (label, hint, step, optional);
        (_min, _max, _whenSwitchedOn) = (min, max, fallback);
        Set(fallback);
    }

    public void Set(TimeSpan? value)
    {
        IsOn = value is not null;
        _loaded = value ?? _whenSwitchedOn;
        Minutes = InMinutes(_loaded);
        // The minutes can be equal while the exact value behind them differs.
        OnPropertyChanged(nameof(Reading));
    }

    /// <summary>The chosen time, or null when switched off. Only meaningful without an <see cref="Error"/>.</summary>
    public TimeSpan? Value =>
        !IsOn ? null
        : IsAsLoaded ? _loaded
        : TimeSpan.FromMinutes((double)(Minutes ?? 0));

    public string? Error =>
        !IsOn || IsAsLoaded ? null
        : Minutes is not { } m ? "Enter a number of minutes."
        : m < _min || m > _max ? $"Choose between {_min} and {_max} minutes."
        : null;

    public bool HasError => Error is not null;

    /// <summary>Something worth knowing about this choice. Unlike an <see cref="Error"/>, it never stops a save.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    private string? _notice;
    public bool HasNotice => Notice is not null;

    /// <summary>The same time in words where that helps: 135 minutes, or a hand-written 20 seconds. Not "30 minutes" twice.</summary>
    public string Reading =>
        !IsOn ? "Off"
        : HasError ? ""
        : Value is { TotalMinutes: >= 1 and < 60, Seconds: 0 } ? ""
        : Spoken(Value!.Value);

    private bool IsAsLoaded => Minutes == InMinutes(_loaded);

    private static decimal InMinutes(TimeSpan t) => Math.Round((decimal)t.TotalMinutes, 2);

    private static string Spoken(TimeSpan t)
    {
        var parts = new List<string>();
        void Add(int n, string unit)
        {
            if (n > 0) parts.Add(n == 1 ? $"1 {unit}" : $"{n} {unit}s");
        }
        Add((int)t.TotalHours, "hour");
        Add(t.Minutes, "minute");
        Add(t.Seconds, "second");
        return parts.Count == 0 ? "Less than a second" : string.Join(" ", parts);
    }
}
