namespace SitStand.Core.Journal;

/// <summary>Write side of the journal. The tracker calls this synchronously on every state change.</summary>
public interface IJournalWriter
{
    void Append(JournalEntry entry);
}

/// <summary>Read side of the journal, used once at startup to rebuild history.</summary>
public interface IJournalReader
{
    IReadOnlyList<JournalEntry> ReadAll();
}

/// <summary>
/// A single "last seen alive" timestamp, overwritten on every tick. On restart it tells us when the
/// previous process last knew the user was at the computer, so a dangling open segment can be closed
/// honestly instead of pretending the user sat through the whole outage.
/// </summary>
public interface IHeartbeatStore
{
    void Write(DateTimeOffset at);
    DateTimeOffset? Read();
}

public interface ISettingsStore
{
    /// <summary>The saved settings, or the defaults if there is any problem with them.</summary>
    TrackerSettings Load();

    /// <summary>As <see cref="Load"/>, but says what the problem was. Never throws, and never changes a settings file that exists.</summary>
    SettingsLoad TryLoad();

    /// <summary>Replace the saved settings. Throws if they can't be saved, in which case the previous ones are still there.</summary>
    void Save(TrackerSettings settings);

    /// <summary>The last valid settings that were read or replaced, for recovering from a mistake in the file. Null if there are none.</summary>
    TrackerSettings? LoadLastValid();

    /// <summary>The file exactly as it is now, to notice changes made outside the app. Null if it is missing or can't be read.</summary>
    string? ReadText();

    string FilePath { get; }
}
