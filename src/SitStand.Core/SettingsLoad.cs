using System.Text.Json;

namespace SitStand.Core;

/// <summary>
/// The outcome of reading settings.json. When there is a <see cref="Problem"/>, <see cref="Settings"/> holds the
/// defaults, and the caller decides whether to use them (startup) or keep what it already has (reload).
/// </summary>
public sealed record SettingsLoad(TrackerSettings Settings, SettingsProblem? Problem = null);

public enum SettingsProblemKind
{
    /// <summary>The file was read, but its contents are not valid settings. It is left alone until the user saves over it.</summary>
    InvalidFile,
    /// <summary>The file is there but could not be opened.</summary>
    CannotRead,
    /// <summary>There was no file, and the one with the defaults could not be written.</summary>
    CannotCreate,
}

/// <summary>What went wrong with settings.json, in words meant for the person using the app.</summary>
public sealed record SettingsProblem(SettingsProblemKind Kind, string Message)
{
    public static SettingsProblem Invalid(Exception ex) => new(SettingsProblemKind.InvalidFile, ex switch
    {
        // The reader counts lines from zero; editors count from one.
        JsonException { LineNumber: { } line } json => $"There's a mistake in settings.json on line {line + 1}{Near(json.Path)}.",
        ArgumentException argument => $"settings.json has a value that can't be used: {WithoutParameterName(argument)}",
        _ => "settings.json doesn't contain valid settings.",
    });

    public static SettingsProblem CannotRead(Exception ex) =>
        new(SettingsProblemKind.CannotRead, $"SitStand couldn't open settings.json. {Cause(ex)}");

    public static SettingsProblem CannotCreate(Exception ex) =>
        new(SettingsProblemKind.CannotCreate, $"SitStand couldn't create settings.json. {Cause(ex)}");

    /// <summary>For a save that failed. The caller adds what happened to the user's edits.</summary>
    public static string SaveFailed(Exception ex) => $"SitStand couldn't save your settings. {Cause(ex)}";

    private static string Cause(Exception ex) => ex switch
    {
        SettingsBackupException { InnerException: { } inner } backup =>
            $"Your current settings have to be backed up first, and the backup ({backup.BackupName}) couldn't be written. {Cause(inner)}",
        UnauthorizedAccessException => "Access to the file was denied. It may be read-only, or open in another program.",
        DirectoryNotFoundException => "The settings folder is missing.",
        IOException => $"The file may be in use by another program, or the disk may be full. ({ex.Message})",
        _ => ex.Message,
    };

    private static string Near(string? path) =>
        path is not null && path.StartsWith("$.", StringComparison.Ordinal) ? $", near \"{path[2..]}\"" : "";

    private static string WithoutParameterName(ArgumentException ex)
    {
        var end = ex.Message.IndexOf(" (Parameter", StringComparison.Ordinal);
        return end < 0 ? ex.Message : ex.Message[..end];
    }
}

/// <summary>A save that was stopped because what it would replace could not be backed up first. Nothing was replaced.</summary>
public sealed class SettingsBackupException(string backupName, Exception inner)
    : IOException($"Could not back up the current settings to {backupName}.", inner)
{
    public string BackupName => backupName;
}
