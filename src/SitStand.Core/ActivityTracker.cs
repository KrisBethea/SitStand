using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SitStand.Core.Journal;
using SitStand.Core.Model;

namespace SitStand.Core;

/// <summary>
/// The one object allowed to change the timeline. Every command is a pure function of
/// (current state, command, now) that appends journal entries and updates <see cref="History"/>.
///
/// Time comes only from the injected <see cref="TimeProvider"/>. Nothing here counts ticks:
/// elapsed time is always <c>now - StretchStartedAt</c>, and reminders are due when
/// <c>now >= NextReminderAt</c>. That is what makes sleep, suspend and missed timers harmless.
///
/// Thread-safe. Events are raised outside the lock and may arrive on the timer thread;
/// UI callers must marshal to their dispatcher.
/// </summary>
public sealed class ActivityTracker
{
    private readonly object _gate = new();
    private readonly TimeProvider _time;
    private readonly IJournalWriter _journal;
    private readonly ILogger<ActivityTracker> _log;
    private readonly Random _random;

    private TrackerSettings _settings;
    private bool _initialized;

    // Per-process state. Deliberately not persisted: a restart clears snoozes and pauses.
    private DateTimeOffset _lastTickAt;
    private DateTimeOffset _reminderAnchor;
    // The check-in clock (moving check-in, standing exercise). Restarts when the stretch changes, when any reminder
    // fires, and on Still Moving / Still Standing. Rebuilt from history at startup so a restart can't re-ask early.
    private DateTimeOffset _checkInAnchor;
    private DateTimeOffset? _snoozedUntil;
    private DateTimeOffset? _pausedUntil;
    private int _snoozeCount;

    public ActivityHistory History { get; }

    public TrackerSettings Settings
    {
        get { lock (_gate) return _settings; }
    }

    /// <summary>Raised after any state change. Payload is the snapshot as of the change.</summary>
    public event EventHandler<TrackerSnapshot>? StateChanged;

    /// <summary>Raised when a reminder becomes due. The UI should show the alert and call one of the response commands.</summary>
    public event EventHandler<Reminder>? ReminderDue;

    public ActivityTracker(
        TrackerSettings settings,
        ActivityHistory history,
        IJournalWriter journal,
        TimeProvider time,
        ILogger<ActivityTracker>? log = null,
        Random? random = null)
    {
        settings.Validate();
        _settings = settings;
        History = history;
        _journal = journal;
        _time = time;
        _log = log ?? NullLogger<ActivityTracker>.Instance;
        _random = random ?? Random.Shared;
    }

    /// <summary>The open segment. Always present once <see cref="Initialize"/> has run.</summary>
    public Segment Current => History.OpenSegment
        ?? throw new InvalidOperationException("Tracker has no open segment. Call Initialize() first.");

    public TrackerSnapshot Snapshot
    {
        get
        {
            lock (_gate)
            {
                EnsureInitialized();
                return BuildSnapshot(Now);
            }
        }
    }

    /// <summary>
    /// Reconcile persisted history with reality and start tracking. If the previous process left a
    /// segment open, the heartbeat tells us when it was last alive: a short gap means we simply continue;
    /// a long gap means the user was away and we say so.
    /// </summary>
    public void Initialize(DateTimeOffset? lastHeartbeat)
    {
        lock (_gate)
        {
            if (_initialized) throw new InvalidOperationException("Tracker is already initialized.");

            var now = Now;
            var open = History.OpenSegment;

            if (open is null)
            {
                Open(Activity.Sitting, now, SegmentSource.Startup);
            }
            else
            {
                var lastKnown = lastHeartbeat ?? open.StartedAt;
                if (lastKnown < open.StartedAt) lastKnown = open.StartedAt;

                if (now - lastKnown > _settings.GapThreshold)
                {
                    RecordAway(lastKnown, now);
                }
                else if (History.PendingReminder is { } stale)
                {
                    // Quick restart with an alert that never got answered: nobody saw it.
                    Respond(stale, ReminderResponse.Ignored, lastKnown);
                }
            }

            ResetStretch(Current.StartedAt);
            _checkInAnchor = CheckInAnchorFromHistory(Current);
            _lastTickAt = now;
            _initialized = true;
            _log.LogInformation("Tracker initialized: {Activity} since {Since:t}", Current.Activity, Current.StartedAt);
        }

        RaiseStateChanged();
    }

    /// <summary>
    /// Periodic evaluation. Detects time gaps, times out unanswered reminders, and fires due reminders.
    /// Safe to call as often as you like; nothing accumulates.
    /// </summary>
    public void Tick()
    {
        Reminder? fired = null;
        var changed = false;

        lock (_gate)
        {
            EnsureInitialized();
            var now = Now;

            if (now - _lastTickAt > _settings.GapThreshold)
            {
                _log.LogInformation("Time gap of {Gap} detected; recording Away", now - _lastTickAt);
                RecordAway(_lastTickAt, now);
                changed = true;
            }
            _lastTickAt = now;

            if (History.PendingReminder is { } pending && now - pending.FiredAt >= _settings.ReminderTimeout)
            {
                Respond(pending, ReminderResponse.Ignored, now);
                // A missed break reminder comes back after the snooze duration rather than never. A missed check-in
                // changes nothing: the next one is already scheduled one interval after this one fired.
                if (!pending.IsCheckIn) _snoozedUntil = now + _settings.SnoozeDuration;
                changed = true;
            }

            if (History.PendingReminder is null
                && DueReminderKind(now) is { } kind
                && IsWithinActiveHours(now))
            {
                var suggestion = kind == ReminderKind.StandingExercise
                    ? ExerciseRotation.Next(History.Reminders, _settings.EnabledExerciseSuggestions, _random)
                    : null;
                fired = new Reminder(Guid.NewGuid(), now, Current.Activity, null, null, kind, suggestion);
                Apply(new ReminderFired(fired.Id, now, fired.ActivityAtFire, kind, suggestion));
                // Any reminder restarts the check-in clock, so a check-in that came due at the same moment is
                // absorbed rather than queued up behind this one.
                _checkInAnchor = now;
                changed = true;
            }
        }

        if (changed) RaiseStateChanged();
        if (fired is not null) ReminderDue?.Invoke(this, fired);
    }

    public void StartMoving()
    {
        lock (_gate)
        {
            EnsureInitialized();
            if (Current.Activity == Activity.Moving) return;
            var now = Now;
            RespondToPending(ReminderResponse.Moving, now);
            Transition(Activity.Moving, now, SegmentSource.UserAction);
        }
        RaiseStateChanged();
    }

    public void StartStanding()
    {
        lock (_gate)
        {
            EnsureInitialized();
            if (Current.Activity == Activity.Standing) return;
            var now = Now;
            RespondToPending(ReminderResponse.Standing, now);
            Transition(Activity.Standing, now, SegmentSource.UserAction);
        }
        RaiseStateChanged();
    }

    public void BackToSitting()
    {
        lock (_gate)
        {
            EnsureInitialized();
            if (Current.Activity == Activity.Sitting) return;
            var now = Now;
            // Sitting down in answer to a break reminder isn't moving; treat it as a skip. A check-in only asked
            // what you're doing, so "sitting" is a complete answer and is recorded as such.
            RespondToPending(History.PendingReminder is { IsCheckIn: true } ? ReminderResponse.Sitting : ReminderResponse.Skipped, now);
            Transition(Activity.Sitting, now, SegmentSource.UserAction);
        }
        RaiseStateChanged();
    }

    /// <summary>
    /// Still Moving / Still Standing: answer a check-in by carrying on. The stretch, its recorded duration and
    /// the movement-break count are untouched; only the check-in clock restarts from now.
    /// </summary>
    public void ContinueActivity()
    {
        lock (_gate)
        {
            EnsureInitialized();
            var now = Now;
            var pending = History.PendingReminder;
            RespondToPending(ReminderResponse.Continued, now);
            _checkInAnchor = now;
            // The UI offers this only on check-ins. Should it answer a break reminder, restart that clock too, as Skip
            // does, so the reminder can't come straight back on the next tick.
            if (pending is { IsCheckIn: false })
            {
                _reminderAnchor = now;
                _snoozedUntil = null;
            }
        }
        RaiseStateChanged();
    }

    /// <summary>Delay the next reminder. The current stretch keeps accumulating — snoozing is not a break.</summary>
    public void Snooze(TimeSpan? duration = null)
    {
        lock (_gate)
        {
            EnsureInitialized();
            var now = Now;
            RespondToPending(ReminderResponse.Snoozed, now);
            _snoozedUntil = now + (duration ?? _settings.SnoozeDuration);
            _snoozeCount++;
        }
        RaiseStateChanged();
    }

    /// <summary>Dismiss this cycle: restart the reminder clock from now, but keep the current stretch running.</summary>
    public void Skip()
    {
        lock (_gate)
        {
            EnsureInitialized();
            var now = Now;
            RespondToPending(ReminderResponse.Skipped, now);
            _reminderAnchor = now;
            _snoozedUntil = null;
        }
        RaiseStateChanged();
    }

    /// <summary>Suppress reminders for a while (meeting, call, focus block). Tracking continues; a pause outlives stretch changes.</summary>
    public void Pause(TimeSpan? duration = null)
    {
        lock (_gate)
        {
            EnsureInitialized();
            var now = Now;
            RespondToPending(ReminderResponse.Skipped, now);
            _pausedUntil = now + (duration ?? _settings.PauseDuration);
        }
        RaiseStateChanged();
    }

    public void Resume()
    {
        lock (_gate)
        {
            EnsureInitialized();
            _pausedUntil = null;
        }
        RaiseStateChanged();
    }

    /// <summary>
    /// Record that the user was not at the computer between two instants. Used internally for time gaps
    /// and available to future idle detection. Closes the open segment at <paramref name="from"/>,
    /// records Away, and starts a fresh Sitting stretch at <paramref name="to"/>.
    /// </summary>
    public void MarkAway(DateTimeOffset from, DateTimeOffset to)
    {
        if (to < from) throw new ArgumentException("'to' must not be before 'from'.", nameof(to));
        lock (_gate)
        {
            EnsureInitialized();
            RecordAway(from, to);
        }
        RaiseStateChanged();
    }

    public void UpdateSettings(TrackerSettings settings)
    {
        settings.Validate();
        lock (_gate) _settings = settings;
        RaiseStateChanged();
    }

    // ---- internals (all called under _gate) ----

    private DateTimeOffset Now => _time.GetLocalNow();

    private void EnsureInitialized()
    {
        if (!_initialized) throw new InvalidOperationException("Tracker is not initialized. Call Initialize() first.");
    }

    private void Transition(Activity next, DateTimeOffset at, SegmentSource source)
    {
        Close(Current, at, source);
        Open(next, at, source);
        ResetStretch(at);
    }

    private void RecordAway(DateTimeOffset from, DateTimeOffset to)
    {
        var current = Current;
        if (from < current.StartedAt) from = current.StartedAt;
        if (to < from) to = from;

        if (History.PendingReminder is { } pending)
            Respond(pending, ReminderResponse.Ignored, from);

        Close(current, from, SegmentSource.AutoClosed);
        Open(Activity.Away, from, SegmentSource.GapInferred);
        Close(Current, to, SegmentSource.GapInferred);
        Open(Activity.Sitting, to, SegmentSource.GapInferred);
        ResetStretch(to);
    }

    private void ResetStretch(DateTimeOffset at)
    {
        _reminderAnchor = at;
        _checkInAnchor = at;
        _snoozedUntil = null;
        _snoozeCount = 0;
    }

    private void Open(Activity activity, DateTimeOffset at, SegmentSource source) =>
        Apply(new SegmentOpened(Guid.NewGuid(), activity, at, source));

    private void Close(Segment segment, DateTimeOffset at, SegmentSource source) =>
        Apply(new SegmentClosed(segment.Id, at, source));

    private void RespondToPending(ReminderResponse response, DateTimeOffset at)
    {
        if (History.PendingReminder is { } pending) Respond(pending, response, at);
    }

    private void Respond(Reminder reminder, ReminderResponse response, DateTimeOffset at) =>
        Apply(new ReminderResponded(reminder.Id, at, response));

    private void Apply(JournalEntry entry)
    {
        History.Apply(entry);
        try
        {
            _journal.Append(entry);
        }
        catch (Exception ex)
        {
            // In-memory state is still correct for this session; losing one line of history is better than losing the tracker.
            _log.LogError(ex, "Failed to persist journal entry {Entry}", entry);
        }
    }

    private TimeSpan? IntervalFor(Activity activity) => activity switch
    {
        Activity.Sitting => _settings.SittingReminderInterval,
        Activity.Standing => _settings.StandingReminderInterval,
        _ => null,
    };

    private DateTimeOffset? ComputeNextReminderAt(DateTimeOffset now) =>
        IntervalFor(Current.Activity) is { } interval ? Defer(_reminderAnchor + interval, now) : null;

    private (ReminderKind Kind, TimeSpan? Interval) CheckInFor(Activity activity) => activity switch
    {
        Activity.Moving => (ReminderKind.MovingCheckIn, _settings.MovingReminderInterval),
        Activity.Standing => (ReminderKind.StandingExercise, _settings.StandingExerciseReminderInterval),
        _ => (default, null),
    };

    private DateTimeOffset? ComputeNextCheckInAt(DateTimeOffset now) =>
        CheckInFor(Current.Activity).Interval is { } interval ? Defer(_checkInAnchor + interval, now) : null;

    /// <summary>Snooze and pause hold back every kind of reminder alike.</summary>
    private DateTimeOffset Defer(DateTimeOffset due, DateTimeOffset now)
    {
        if (_snoozedUntil is { } snoozed && snoozed > due) due = snoozed;
        if (_pausedUntil is { } paused && paused > now && paused > due) due = paused;
        return due;
    }

    /// <summary>
    /// The reminder to fire now, if any. When the break reminder and a check-in are due together (standing for
    /// 90 minutes is also the third 30-minute exercise reminder), only the break reminder fires: it is the
    /// established one and carries Snooze and Skip, and firing it restarts the check-in clock.
    /// </summary>
    private ReminderKind? DueReminderKind(DateTimeOffset now)
    {
        if (ComputeNextReminderAt(now) is { } due && now >= due) return ReminderKind.Break;
        if (ComputeNextCheckInAt(now) is { } checkIn && now >= checkIn) return CheckInFor(Current.Activity).Kind;
        return null;
    }

    /// <summary>
    /// Where the check-in clock stood when the previous run stopped: the last reminder fired in this stretch, or
    /// the last Still Moving / Still Standing, whichever is later. Without this a restart would re-ask at once.
    /// </summary>
    private DateTimeOffset CheckInAnchorFromHistory(Segment stretch)
    {
        var anchor = stretch.StartedAt;
        foreach (var reminder in History.Reminders)
        {
            if (reminder.FiredAt < stretch.StartedAt) continue;
            var at = reminder is { Response: ReminderResponse.Continued, RespondedAt: { } answered } ? answered : reminder.FiredAt;
            if (at > anchor) anchor = at;
        }
        return anchor;
    }

    private bool IsWithinActiveHours(DateTimeOffset now)
    {
        if (_settings.ActiveHours is not { } hours) return true;
        var local = TimeZoneInfo.ConvertTime(now, _time.LocalTimeZone).DateTime;
        return hours.Contains(local);
    }

    private TrackerSnapshot BuildSnapshot(DateTimeOffset now)
    {
        var current = Current;
        return new TrackerSnapshot(
            Now: now,
            Activity: current.Activity,
            StretchStartedAt: current.StartedAt,
            Elapsed: current.Duration(now),
            ReminderInterval: IntervalFor(current.Activity),
            NextReminderAt: ComputeNextReminderAt(now),
            SnoozedUntil: _snoozedUntil is { } s && s > now ? s : null,
            PausedUntil: _pausedUntil is { } p && p > now ? p : null,
            SnoozeCount: _snoozeCount,
            PendingReminder: History.PendingReminder,
            IsWithinActiveHours: IsWithinActiveHours(now),
            NextCheckInAt: ComputeNextCheckInAt(now));
    }

    private void RaiseStateChanged()
    {
        var handlers = StateChanged;
        if (handlers is null) return;
        TrackerSnapshot snapshot;
        lock (_gate) snapshot = BuildSnapshot(Now);
        handlers.Invoke(this, snapshot);
    }
}
