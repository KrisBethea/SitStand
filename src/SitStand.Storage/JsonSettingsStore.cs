using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SitStand.Core;
using SitStand.Core.Journal;

namespace SitStand.Storage;

/// <summary>
/// settings.json. Missing file → defaults are written so the user has something to edit.
/// Unreadable or invalid file → defaults are returned along with the problem, never thrown at startup, and the file
/// is left alone.
///
/// Two kinds of copy sit next to it. settings.json.bak is the last valid version that was read or replaced.
/// settings.invalid-(time).json is a file with mistakes in it that the user chose to save over.
/// </summary>
public sealed class JsonSettingsStore : ISettingsStore
{
    private readonly ILogger<JsonSettingsStore> _log;
    private readonly AtomicFile _files;
    private readonly object _gate = new();

    public string FilePath { get; }
    public string BackupPath => FilePath + ".bak";

    public JsonSettingsStore(string filePath, ILogger<JsonSettingsStore>? log = null, AtomicFile? files = null)
    {
        FilePath = filePath;
        _log = log ?? NullLogger<JsonSettingsStore>.Instance;
        _files = files ?? AtomicFile.Default;
    }

    public TrackerSettings Load() => TryLoad().Settings;

    public SettingsLoad TryLoad()
    {
        lock (_gate)
        {
            if (!File.Exists(FilePath))
            {
                try
                {
                    Save(TrackerSettings.Default);
                    return new SettingsLoad(TrackerSettings.Default);
                }
                catch (Exception ex)
                {
                    _log.LogError(ex, "Could not create {Path}; using defaults", FilePath);
                    return new SettingsLoad(TrackerSettings.Default, SettingsProblem.CannotCreate(ex));
                }
            }

            byte[] contents;
            try
            {
                contents = _files.Read(FilePath);
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Could not open {Path}", FilePath);
                return new SettingsLoad(TrackerSettings.Default, SettingsProblem.CannotRead(ex));
            }

            try
            {
                var settings = Parse(contents);
                TryKeepAsLastValid(contents);
                return new SettingsLoad(settings);
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "settings.json is invalid. Fix or delete {Path}", FilePath);
                return new SettingsLoad(TrackerSettings.Default, SettingsProblem.Invalid(ex));
            }
        }
    }

    public TrackerSettings? LoadLastValid()
    {
        lock (_gate)
        {
            try
            {
                return File.Exists(BackupPath) ? Parse(_files.Read(BackupPath)) : null;
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Could not read {Path}", BackupPath);
                return null;
            }
        }
    }

    public string? ReadText()
    {
        lock (_gate)
        {
            try
            {
                return File.Exists(FilePath) ? Decode(_files.Read(FilePath)) : null;
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Could not read {Path}", FilePath);
                return null;
            }
        }
    }

    public void Save(TrackerSettings settings)
    {
        settings.Validate();
        var contents = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(settings, TrackerSettings.JsonOptions));

        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            if (File.Exists(FilePath))
            {
                // Nothing is replaced until a copy of it is safe, so failing to read it or to keep the copy stops the save.
                var existing = _files.Read(FilePath);
                if (existing.AsSpan().SequenceEqual(contents)) return;

                if (IsValid(existing)) BackUp(Path.GetFileName(BackupPath), () => KeepAsLastValid(existing));
                else BackUp("settings.invalid-….json", () => KeepInvalidCopy(existing));
            }
            _files.Replace(FilePath, contents);
        }
    }

    private static TrackerSettings Parse(byte[] contents)
    {
        var settings = JsonSerializer.Deserialize<TrackerSettings>(Decode(contents), TrackerSettings.JsonOptions) ?? TrackerSettings.Default;
        settings.Validate();
        return settings;
    }

    private static bool IsValid(byte[] contents)
    {
        try
        {
            Parse(contents);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Hand-edited files can carry any byte order mark an editor likes; StreamReader understands them.</summary>
    private static string Decode(byte[] contents)
    {
        using var reader = new StreamReader(new MemoryStream(contents), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static void BackUp(string name, Action keep)
    {
        try
        {
            keep();
        }
        catch (Exception ex)
        {
            throw new SettingsBackupException(name, ex);
        }
    }

    private void KeepAsLastValid(byte[] contents)
    {
        if (File.Exists(BackupPath) && _files.Read(BackupPath).AsSpan().SequenceEqual(contents)) return;
        _files.Replace(BackupPath, contents);
    }

    /// <summary>Best effort, for reading: nothing is being replaced, so valid settings are used whether or not they can be backed up.</summary>
    private void TryKeepAsLastValid(byte[] contents)
    {
        try
        {
            KeepAsLastValid(contents);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Could not update {Path}", BackupPath);
        }
    }

    /// <summary>Someone typed this file, so it is kept as it is, next to the one that replaces it.</summary>
    private void KeepInvalidCopy(byte[] contents)
    {
        var folder = Path.GetDirectoryName(FilePath)!;
        // A save that failed after this point and is tried again doesn't need a second copy.
        if (Directory.EnumerateFiles(folder, "settings.invalid-*.json").Any(f => _files.Read(f).AsSpan().SequenceEqual(contents))) return;

        var name = $"settings.invalid-{DateTime.Now:yyyyMMdd-HHmmss}";
        var path = Path.Combine(folder, name + ".json");
        for (var n = 2; File.Exists(path); n++) path = Path.Combine(folder, $"{name}-{n}.json");
        _files.Replace(path, contents);
        _log.LogInformation("Kept the invalid settings file as {Path}", path);
    }
}
