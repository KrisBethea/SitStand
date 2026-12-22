using SitStand.Core.Model;

namespace SitStand.Core;

/// <summary>
/// Picks the exercise suggestion for a standing exercise reminder: a shuffle that shows every enabled exercise once
/// before any comes round again, and never the same one twice running (unless it is the only one).
///
/// There is no saved shuffle. Each reminder records what it showed, so the exercises already used in this round are
/// worked out from history. That is what lets the round survive a restart, and an edit to the list between reminders.
/// </summary>
public static class ExerciseRotation
{
    public static readonly StringComparer SameExercise = StringComparer.OrdinalIgnoreCase;

    /// <summary>The list as it can be shown: trimmed, without blanks, and without repeats (which would show up twice as often).</summary>
    public static IEnumerable<string> Usable(IEnumerable<string?>? suggestions) =>
        (suggestions ?? []).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()).Distinct(SameExercise);

    /// <summary>The next suggestion, or null when there are none.</summary>
    public static string? Next(IEnumerable<Reminder> history, IEnumerable<string?>? suggestions, Random random)
    {
        var available = Usable(suggestions).ToList();
        if (available.Count == 0) return null;

        var known = new HashSet<string>(available, SameExercise);
        var shownThisRound = new HashSet<string>(SameExercise);
        string? last = null;
        foreach (var reminder in history)
        {
            if (reminder.Suggestion is not { } shown) continue;
            last = shown;
            if (!known.Contains(shown)) continue; // since removed or switched off
            if (shownThisRound.Count == known.Count || shownThisRound.Contains(shown)) shownThisRound.Clear();
            shownThisRound.Add(shown);
        }

        var candidates = available.Where(s => !shownThisRound.Contains(s)).ToList();
        if (candidates.Count == 0) candidates = available.Where(s => !SameExercise.Equals(s, last)).ToList();
        if (candidates.Count == 0) candidates = available; // only one exercise, and it was the last one shown
        return candidates[random.Next(candidates.Count)];
    }
}
