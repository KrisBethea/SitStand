using CommunityToolkit.Mvvm.ComponentModel;

namespace SitStand.App.ViewModels;

/// <summary>One exercise suggestion in the Settings window. Edited in place; switched off rather than removed if wanted later.</summary>
public sealed partial class ExerciseItem(string text, bool isEnabled) : ViewModelBase
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EnabledName), nameof(EditName), nameof(RemoveName))]
    private string? _text = text;

    [ObservableProperty] private bool _isEnabled = isEnabled;

    /// <summary>Set by the list, which is the only one that can see duplicates.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => Error is not null;
    public string Trimmed => Text?.Trim() ?? "";

    // What a screen reader says: every row has the same three controls, so each names its exercise.
    public string EnabledName => $"Suggest: {Trimmed}";
    public string EditName => $"Exercise: {Trimmed}";
    public string RemoveName => $"Remove: {Trimmed}";
}
