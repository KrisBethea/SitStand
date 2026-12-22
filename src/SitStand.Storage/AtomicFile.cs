namespace SitStand.Storage;

/// <summary>
/// Reads a file, or replaces it whole: the new contents go to a temporary file which is then moved over the old one,
/// so a write that fails at any point leaves the old file as it was.
///
/// On Windows the move is refused while any other program has the old file open, which virus scanners and the search
/// indexer do for a few milliseconds after a file is written. Those refusals are retried briefly. Windows reports the
/// same "access denied" for a real permission problem, so retries are bounded and the original exception is thrown
/// when they run out; a read-only file or a folder in the way is never going to clear, and fails at once.
/// </summary>
public sealed class AtomicFile
{
    private const int SharingViolation = unchecked((int)0x80070020);
    private const int LockViolation = unchecked((int)0x80070021);

    /// <summary>Waits between attempts: 620 ms in total, long enough for a scanner and short enough not to feel stuck.</summary>
    public static IReadOnlyList<TimeSpan> RetryDelays { get; } =
        [.. new[] { 20, 40, 80, 160, 320 }.Select(ms => TimeSpan.FromMilliseconds(ms))];

    public static AtomicFile Default { get; } = new();

    private readonly Action<string, string> _move;
    private readonly Action<TimeSpan> _wait;
    private readonly bool _retry;

    /// <param name="move">Moves the first path over the second. Replaceable so tests can make it fail on demand.</param>
    /// <param name="wait">Waits between attempts.</param>
    /// <param name="retry">Whether refusals can be transient. Defaults to true on Windows only; elsewhere they never are.</param>
    public AtomicFile(Action<string, string>? move = null, Action<TimeSpan>? wait = null, bool? retry = null)
    {
        _move = move ?? ((from, to) => File.Move(from, to, overwrite: true));
        _wait = wait ?? Thread.Sleep;
        _retry = retry ?? OperatingSystem.IsWindows();
    }

    public byte[] Read(string path) => WithRetries(path, () => File.ReadAllBytes(path));

    /// <param name="flushToDisk">Wait for the contents to reach the disk first, so a power cut can't leave an empty file.</param>
    public void Replace(string path, ReadOnlySpan<byte> contents, bool flushToDisk = true)
    {
        var bytes = contents.ToArray();
        var temp = path + ".tmp";
        try
        {
            WithRetries(path, () =>
            {
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes);
                    stream.Flush(flushToDisk);
                }
                _move(temp, path);
                return true;
            });
        }
        catch
        {
            try { File.Delete(temp); } catch { /* the original failure is the one worth reporting */ }
            throw;
        }
    }

    private T WithRetries<T>(string path, Func<T> attempt)
    {
        for (var tries = 0; ; tries++)
        {
            try
            {
                return attempt();
            }
            catch (Exception ex) when (_retry && tries < RetryDelays.Count && MayBeTransient(ex, path))
            {
                _wait(RetryDelays[tries]);
            }
        }
    }

    private static bool MayBeTransient(Exception ex, string path) => ex switch
    {
        UnauthorizedAccessException => !IsPermanentlyBlocked(path),
        IOException io => io.HResult is SharingViolation or LockViolation,
        _ => false,
    };

    private static bool IsPermanentlyBlocked(string path)
    {
        try
        {
            return (File.GetAttributes(path) & (FileAttributes.ReadOnly | FileAttributes.Directory)) != 0;
        }
        catch
        {
            return false; // missing, or no answer: let the bounded retries decide
        }
    }
}
