using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SitStand.Core.Journal;

namespace SitStand.Storage;

/// <summary>
/// A single ISO-8601 timestamp in a file, replaced atomically on every tick. A heartbeat is only a hint for the next
/// start, so failing to write or read one is logged and never thrown.
/// </summary>
public sealed class HeartbeatFile : IHeartbeatStore
{
    private readonly string _path;
    private readonly AtomicFile _files;
    private readonly ILogger<HeartbeatFile> _log;
    private bool _failing;

    public HeartbeatFile(string path, ILogger<HeartbeatFile>? log = null, AtomicFile? files = null)
    {
        _path = path;
        _files = files ?? AtomicFile.Default;
        _log = log ?? NullLogger<HeartbeatFile>.Instance;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    }

    public void Write(DateTimeOffset at)
    {
        try
        {
            // Every few seconds, and stale by the next one: not worth forcing to disk.
            _files.Replace(_path, Encoding.UTF8.GetBytes(at.ToString("O", CultureInfo.InvariantCulture)), flushToDisk: false);
            if (_failing) _log.LogInformation("Heartbeat is being written again");
            _failing = false;
        }
        catch (Exception ex)
        {
            // Once per outage, not once per tick.
            if (!_failing) _log.LogWarning(ex, "Could not write the heartbeat to {Path}; will keep trying", _path);
            _failing = true;
        }
    }

    public DateTimeOffset? Read()
    {
        try
        {
            if (!File.Exists(_path)) return null;
            var text = Encoding.UTF8.GetString(_files.Read(_path)).Trim('\uFEFF', ' ', '\r', '\n', '\t');
            return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at)
                ? at
                : null;
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Could not read the heartbeat from {Path}", _path);
            return null;
        }
    }
}
