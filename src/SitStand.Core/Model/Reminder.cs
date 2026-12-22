namespace SitStand.Core.Model;

/// <summary>A reminder that fired, and how (or whether) the user responded to it.</summary>
public sealed record Reminder(
    Guid Id,
    DateTimeOffset FiredAt,
    Activity ActivityAtFire,
    ReminderResponse? Response,
    DateTimeOffset? RespondedAt,
    ReminderKind Kind = ReminderKind.Break,
    string? Suggestion = null)
{
    public bool IsPending => Response is null;

    /// <summary>True for the moving and standing check-ins, which never nag and never change your activity on their own.</summary>
    public bool IsCheckIn => Kind is ReminderKind.MovingCheckIn or ReminderKind.StandingExercise;
}
