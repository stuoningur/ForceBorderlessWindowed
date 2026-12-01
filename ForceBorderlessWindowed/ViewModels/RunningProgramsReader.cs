using System.ComponentModel;
using System.Windows.Media;

using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.Services;

namespace ForceBorderlessWindowed.ViewModels;

/// <param name="Programs">The running programs with a window.</param>
/// <param name="Icons">The icon of each program, in the same order.</param>
/// <param name="GameMonitors">For each game that runs: the monitor its window is on.</param>
/// <param name="GameWindows">Every window of the configured games' programs, for choosing a title or class to filter by.</param>
/// <param name="ProgramMonitors">The monitor of each program's window, in the same order; null where not asked or unknown.</param>
internal sealed record RunningSnapshot(
    IReadOnlyList<RunningProgram> Programs,
    IReadOnlyList<ImageSource?> Icons,
    IReadOnlyDictionary<Guid, MonitorBounds> GameMonitors,
    IReadOnlyList<MonitorBounds?> ProgramMonitors,
    IReadOnlyList<RunningProgram> GameWindows);

/// <summary>
/// The slow part of the Games tab's refresh: asks every process for its exe, reads icons from the files and looks up
/// the games' windows. All blocking calls, so it is meant for a background thread; it touches no view model, which the
/// caller reads before and updates afterwards.
/// </summary>
internal sealed class RunningProgramsReader(
    IProcessDiscoveryService discovery,
    IGameIconService icons,
    Func<GameProfile, RunningGameWindow?>? runningGame,
    Func<nint, MonitorBounds>? windowMonitor)
{
    /// <param name="configuredExes">Exe names of the games in the list: a running one keeps its icon for the session.</param>
    /// <param name="gamesToLocate">
    /// The games that may run (the list or the watcher saw them last time), to find the monitor of their window; empty
    /// without a window lookup. <c>WasRunning</c> also asks for untitled windows the watcher already knows.
    /// </param>
    /// <param name="savedPaths">Games that aren't running: their icon from the saved path.</param>
    public RunningSnapshot Read(
        IReadOnlySet<string> configuredExes,
        IReadOnlyList<(Guid Id, GameProfile Settings, bool WasRunning)> gamesToLocate,
        IReadOnlyList<(string Exe, string Path)> savedPaths,
        IReadOnlyList<DisplayInfo> displays)
    {
        // Read once per file (the icon service caches per path), so this costs nothing on the next refreshes.
        // A moved or deleted file has no icon.
        foreach (var (exe, path) in savedPaths)
        {
            icons.Remember(exe, path);
        }

        var found = discovery.GetRunningPrograms();

        // A running configured game: its icon stays available for the rest of the session
        foreach (var program in found.Where(p => configuredExes.Contains(p.ExecutableName)))
        {
            icons.Remember(program.ExecutableName, program.ExecutablePath);
        }

        var runningExes = found.Select(p => p.ExecutableName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var gameMonitors = new Dictionary<Guid, MonitorBounds>();
        foreach (var (id, settings, wasRunning) in gamesToLocate)
        {
            // Only asked for programs that run (or untitled windows the watcher already knows): one window search each
            if (runningGame is null || (!wasRunning && !runningExes.Contains(settings.ExecutableName.Trim())))
            {
                continue;
            }

            try
            {
                if (runningGame(settings) is { } window)
                {
                    gameMonitors[id] = window.Monitor;
                }
            }
            catch (Win32Exception)
            {
                // The window closed in between: no monitor, like a game that isn't running
            }
        }

        // The display of each program's window: only worth asking with more than one display
        var programMonitors = found.Select(p => displays.Count > 1 ? MonitorOf(p.WindowHandle) : null).ToList();

        // All windows of the games that run, only those: the list of the Add dialog needs just one per process
        var runningConfigured = configuredExes.Where(runningExes.Contains).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var gameWindows = runningConfigured.Count == 0 ? [] : discovery.GetWindows(runningConfigured);

        return new RunningSnapshot(found, [.. found.Select(p => icons.GetIconForFile(p.ExecutablePath))], gameMonitors, programMonitors, gameWindows);
    }

    /// <summary>The monitor of a window, or null if it can't be found out (closed in between, no handle).</summary>
    private MonitorBounds? MonitorOf(nint windowHandle)
    {
        if (windowMonitor is null || windowHandle == 0)
        {
            return null;
        }

        try
        {
            return windowMonitor(windowHandle);
        }
        catch (Win32Exception)
        {
            return null;
        }
    }
}
