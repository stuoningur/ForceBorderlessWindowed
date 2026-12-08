using System.IO;
using System.Text.Json;

using Microsoft.Extensions.Logging;

namespace ForceBorderlessWindowed.Services;

/// <summary>
/// One game window we changed, with what is needed to put it back. A window handle and a process ID alone can
/// belong to a different window after a restart of the game; the process start time makes it this exact run.
/// </summary>
/// <param name="ProcessStartTime">
/// null if Windows wouldn't tell (an anti-cheat that blocks opening the game's process): the window is still
/// recorded, and recognized by handle, process ID and exe name alone.
/// </param>
/// <param name="Area">
/// The window's size before our first change, for choosing the game's main window (see WindowTracker).
/// 0 in files of older versions: the normal size from Left/Top/Right/Bottom is used then.
/// </param>
/// <param name="MenuHidden">
/// We took the window's menu bar off. False in files of older versions: the menu is not put back after a recovery then.
/// </param>
/// <param name="Menu">
/// The handle of that menu, which the game keeps while it runs: it is what goes back with <see cref="MenuHidden"/>.
/// 0 in files of older versions.
/// </param>
/// <param name="TopmostForced">
/// We put the window above all others (the option "always on top"). False in files of older versions: the topmost
/// state is not taken back after a recovery then.
/// </param>
/// <param name="Look">
/// How the window looked after our last change, to notice that the game switched to its own mode while the app
/// wasn't running. null in files of older versions, or if the change didn't go through.
/// </param>
public sealed record ChangedWindowRecord(
    long Handle,
    uint ProcessId,
    long? ProcessStartTime,
    string ExecutableName,
    uint Style,
    uint ExStyle,
    int Left,
    int Top,
    int Right,
    int Bottom,
    bool WasMaximized,
    long Area = 0,
    ChangedWindowLook? Look = null,
    bool PopupForced = false,
    bool MenuHidden = false,
    long Menu = 0,
    bool TopmostForced = false);

/// <summary>See <see cref="WindowLook"/>: the style and the rectangle we put the window in (screen coordinates).</summary>
public sealed record ChangedWindowLook(uint Style, int Left, int Top, int Right, int Bottom);

/// <summary>Where the changed windows are kept between runs (see <see cref="ChangedWindowsStore"/>). An interface for tests.</summary>
internal interface IChangedWindowsStore
{
    /// <inheritdoc cref="ChangedWindowsStore.Load"/>
    IReadOnlyList<ChangedWindowRecord>? Load();

    /// <inheritdoc cref="ChangedWindowsStore.Save"/>
    bool Save(IReadOnlyList<ChangedWindowRecord> records);
}

/// <summary>
/// The original state of every game window the watcher has changed and not put back yet, kept on disk next to the
/// logs. Without it that state exists only in memory: after a crash, a forced exit, or a restore that failed on
/// exit (game not responding), a game that still runs would stay frameless, and the next start would take it for
/// a game in its own borderless mode and never put it back. Written whenever any of the records changes, so it is
/// also right after a crash; read once at startup.
/// </summary>
internal sealed partial class ChangedWindowsStore : IChangedWindowsStore
{
    private readonly ILogger<ChangedWindowsStore> _logger;
    private readonly string _filePath;

    public ChangedWindowsStore(ILogger<ChangedWindowsStore> logger)
        : this(logger, Path.Combine(AppInfo.LocalDataFolder, "changed-windows.json"))
    {
    }

    /// <summary>With another file: for tests. Not public, so the DI container never picks it.</summary>
    internal ChangedWindowsStore(ILogger<ChangedWindowsStore> logger, string filePath)
    {
        _logger = logger;
        _filePath = filePath;
    }

    private bool _readFailureLogged;
    private bool _writeFailureLogged;

    /// <summary>
    /// The records of the last run. null if the file exists but can't be read right now (locked by a virus scanner
    /// or backup tool, access denied): the caller must not write the file then, or the records in it would be lost,
    /// and tries again later. A file with broken content can never be read; it counts as empty.
    /// </summary>
    public IReadOnlyList<ChangedWindowRecord>? Load()
    {
        try
        {
            using var stream = ElevatedWriteGuard.OpenForRead(_filePath);
            var records = JsonSerializer.Deserialize(stream, SettingsJsonContext.Default.ListChangedWindowRecord) ?? [];

            // Hand-edited or broken entries are simply dropped
            return [.. records.Where(r => r is not null && !string.IsNullOrWhiteSpace(r.ExecutableName))];
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // Opened directly instead of File.Exists, which says false for a file access is denied to: only a really
            // missing file means there is nothing to recover
            return [];
        }
        catch (JsonException ex)
        {
            LogContentBroken(ex, _filePath);
            return [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Once per run of failures: the watcher tries again on every check
            if (!_readFailureLogged)
            {
                _readFailureLogged = true;
                LogLoadFailed(ex, _filePath);
            }

            return null;
        }
    }

    /// <summary>
    /// Replaces the file's content. An empty list is written as such (not deleted: as administrator nothing is deleted by path, see ElevatedWriteGuard).
    /// Returns false if it couldn't be written, so the caller tries again next time.
    /// </summary>
    public bool Save(IReadOnlyList<ChangedWindowRecord> records)
    {
        // Built in memory first, so SafeFileWriter has the complete content to write in one go
        var content = JsonSerializer.SerializeToUtf8Bytes(records.ToList(), SettingsJsonContext.Default.ListChangedWindowRecord);

        try
        {
            SafeFileWriter.Write(_filePath, content);

            _writeFailureLogged = false;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Once per run of failures: this is written often
            if (!_writeFailureLogged)
            {
                _writeFailureLogged = true;
                LogSaveFailed(ex, _filePath);
            }

            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read the changed game windows from {Path}; trying again, the file is left as it is until then")]
    private partial void LogLoadFailed(Exception ex, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The changed game windows in {Path} are unreadable (broken content); starting without them")]
    private partial void LogContentBroken(Exception ex, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not save the changed game windows to {Path}; after a crash they can't be put back")]
    private partial void LogSaveFailed(Exception ex, string path);
}
