namespace SitStand.Core.Model;

/// <summary>What the user is doing during a stretch of time. Exactly one is true at any instant.</summary>
public enum Activity
{
    Sitting,
    Standing,
    Moving,
    /// <summary>Not at the computer. Inferred from a time gap (sleep, suspend, crash), never chosen by the user.</summary>
    Away,
}

/// <summary>Why a segment boundary exists. Lets statistics and future history edits tell user intent from system inference.</summary>
public enum SegmentSource
{
    /// <summary>The user clicked a button.</summary>
    UserAction,
    /// <summary>The app started and there was no open segment to continue.</summary>
    Startup,
    /// <summary>Derived from a detected time gap (machine slept, app was suspended or died).</summary>
    GapInferred,
    /// <summary>Closed by the system rather than the user (e.g. the segment that was open when a gap began).</summary>
    AutoClosed,
    /// <summary>Reserved for later: manual or AI-assisted history corrections.</summary>
    Backfilled,
}

public enum ReminderResponse
{
    Moving,
    Standing,
    Snoozed,
    Skipped,
    /// <summary>No response before the timeout, or the machine went away while the reminder was up.</summary>
    Ignored,
    /// <summary>A check-in answered with Back to Sitting. (On a break reminder, Back to Sitting is recorded as <see cref="Skipped"/>.)</summary>
    Sitting,
    /// <summary>A check-in answered with Still Moving or Still Standing: the activity carries on unchanged.</summary>
    Continued,
}

/// <summary>Which reminder fired. Each kind has its own clock; only one reminder is ever pending at a time.</summary>
public enum ReminderKind
{
    /// <summary>
    /// The sit/stand reminder: you've been sitting (or standing) for the configured interval, time to move.
    /// Answered with I'm Moving, I'm Standing, Snooze or Skip. Ignoring it brings it back after the snooze duration.
    /// </summary>
    Break,
    /// <summary>
    /// "Movement Reminder": a check-in after a long stretch in Moving. Answered with Back to Sitting,
    /// I'm Standing or Still Moving. Ignoring it changes nothing.
    /// </summary>
    MovingCheckIn,
    /// <summary>
    /// "Standing Movement Reminder": an exercise suggestion that repeats while you stand. Answered with
    /// I'm Moving, Still Standing or Back to Sitting. Ignoring it changes nothing.
    /// </summary>
    StandingExercise,
}
