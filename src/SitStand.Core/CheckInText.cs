using SitStand.Core.Model;

namespace SitStand.Core;

/// <summary>
/// Wording for the moving check-in and the standing exercise reminder. Kept here, free of UI code, so the exact
/// text is under test. Friendly and matter-of-fact: it says how long, and never suggests you forgot something.
/// </summary>
public static class CheckInText
{
    public const string MovingTitle = "Movement Reminder";
    public const string StandingTitle = "Standing Movement Reminder";
    public const string Footnote = "If you don't answer, your status stays as it is.";

    public static string MovingMessage(TimeSpan elapsed) =>
        $"You've been moving for {Spoken(elapsed)}. Just checking in to see if you're still moving.";

    public static string StandingMessage(TimeSpan elapsed) =>
        $"You've been standing for {Spoken(elapsed)}.";

    public static string SuggestionLine(string suggestion) => $"Try this: {suggestion}";

    /// <summary>
    /// The suggestion for one exercise reminder, rotating through the list in order: the Nth exercise reminder in
    /// history gets item N (wrapping round). Counted from history rather than kept in a counter, so the rotation
    /// carries on across restarts. Null when there are no suggestions.
    /// </summary>
    public static string? ExerciseSuggestion(Reminder reminder, IReadOnlyList<Reminder> history, IReadOnlyList<string>? suggestions)
    {
        var usable = suggestions?.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).ToArray() ?? [];
        if (usable.Length == 0) return null;

        var earlier = history.Count(r => r.Kind == ReminderKind.StandingExercise && r.FiredAt < reminder.FiredAt);
        return usable[earlier % usable.Length];
    }

    /// <summary>"30 minutes", "90 minutes", "2 hours", "2 hours 15 minutes": minutes up to two hours, as people say them.</summary>
    public static string Spoken(TimeSpan t)
    {
        var minutes = Math.Max(0, (int)t.TotalMinutes);
        if (minutes < 120) return Count(minutes, "minute");

        var (hours, rest) = (minutes / 60, minutes % 60);
        return rest == 0 ? Count(hours, "hour") : $"{Count(hours, "hour")} {Count(rest, "minute")}";

        static string Count(int n, string unit) => n == 1 ? $"1 {unit}" : $"{n} {unit}s";
    }
}
