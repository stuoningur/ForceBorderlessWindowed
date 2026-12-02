using System.IO;

using ForceBorderlessWindowed.Models;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

using static ForceBorderlessWindowed.Services.WindowQueries;

namespace ForceBorderlessWindowed.Services;

/// <summary>A visible top-level window as the Window Inspector shows it.</summary>
/// <param name="Path">The program's exe file; null if Windows doesn't tell us (a program that runs as administrator, or a protected one).</param>
/// <param name="HasFrame">It has a title bar or a sizing border (what this app removes).</param>
/// <param name="IsPopup">It has the popup style, the usual style of fullscreen and "windowed fullscreen" windows.</param>
public sealed record InspectedWindow(
    nint Handle, int ProcessId, string ExecutableName, string? Path, string Title, string WindowClass,
    int Left, int Top, int Width, int Height, bool HasFrame, bool IsPopup, bool IsMinimized, bool IsMaximized);

/// <summary>What the Window Inspector lists: which windows there are, and what this app makes of them.</summary>
internal static class WindowInspector
{
    /// <summary>
    /// The visible top-level windows of other programs, the ones that could be a game's: with a title or without, no tool
    /// windows, nothing cloaked. Does not wait for any program. Never throws for a window that closes meanwhile.
    /// </summary>
    public static unsafe IReadOnlyList<InspectedWindow> Collect()
    {
        var windows = new List<InspectedWindow>();
        foreach (var hwnd in GetTopLevelWindows())
        {
            // Our own windows first: asking one for its title is a message to our UI thread
            var processId = GetProcessId(hwnd);
            if (processId == 0 || processId == Environment.ProcessId || !IsMainWindowCandidate(hwnd, requireTitle: false))
            {
                continue;
            }

            var path = GetExecutablePath(processId);
            if (!PInvoke.GetWindowRect(hwnd, out var rect))
            {
                continue;
            }

            var style = (WINDOW_STYLE)(uint)PInvoke.GetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_STYLE);
            windows.Add(new InspectedWindow(
                (nint)hwnd.Value, (int)processId, path is null ? "?" : Path.GetFileName(path), path, GetWindowTitle(hwnd), GetWindowClass(hwnd),
                rect.left, rect.top, rect.right - rect.left, rect.bottom - rect.top,
                (style & (WINDOW_STYLE.WS_CAPTION | WINDOW_STYLE.WS_THICKFRAME)) != 0,
                (style & WINDOW_STYLE.WS_POPUP) != 0,
                PInvoke.IsIconic(hwnd), PInvoke.IsZoomed(hwnd)));
        }

        return windows;
    }
}

/// <summary>What this app makes of a window: which game takes it, or why none does.</summary>
internal enum MatchOutcome
{
    /// <summary>A turned-on game takes it.</summary>
    Matched,

    /// <summary>The exe isn't in the games list at all.</summary>
    NoGameForProgram,

    /// <summary>A game would take it, but it is turned off.</summary>
    GameIsOff,

    /// <summary>The games with this exe name want another exe file.</summary>
    WrongFile,

    /// <summary>The games with this exe name want another window class.</summary>
    WrongClass,

    /// <summary>The games with this exe name want another window title.</summary>
    WrongTitle,

    /// <summary>A game skips this window (a title or class it excludes).</summary>
    Excluded,

    /// <summary>Windows doesn't tell us the program (administrator or protected): nothing can be matched.</summary>
    UnknownProgram,
}

internal static class MatchExplainer
{
    /// <returns>The game that takes the window (a turned-on one) or, for the other outcomes, the game closest to it; null if none.</returns>
    public static (MatchOutcome Outcome, GameProfile? Game) Explain(IReadOnlyList<GameProfile> games, InspectedWindow window)
    {
        if (window.Path is null)
        {
            return (MatchOutcome.UnknownProgram, null);
        }

        var best = GameMatcher.FindBest(games.Where(g => g.Enabled), window.ExecutableName, window.Path, () => window.Title, () => window.WindowClass);
        if (best is not null)
        {
            return (MatchOutcome.Matched, best);
        }

        var sameExe = games.Where(g => string.Equals(g.ExecutableName.Trim(), window.ExecutableName, StringComparison.OrdinalIgnoreCase)).ToList();
        if (sameExe.Count == 0)
        {
            return (MatchOutcome.NoGameForProgram, null);
        }

        var off = GameMatcher.FindBest(sameExe.Where(g => !g.Enabled), window.ExecutableName, window.Path, () => window.Title, () => window.WindowClass);
        if (off is not null)
        {
            return (MatchOutcome.GameIsOff, off);
        }

        // Which filter of the first one keeps it out: the file, then what it excludes, then class and title
        var game = sameExe[0];
        if (GameMatcher.RequiredPath(game) is not null
            && !GameMatcher.Matches(game.ExecutableName, GameMatcher.RequiredPath(game), null, window.ExecutableName, window.Path, window.Title))
        {
            return (MatchOutcome.WrongFile, game);
        }

        if (!GameMatcher.Matches(game.ExecutableName, null, null, window.ExecutableName, window.Path, window.Title,
                null, window.WindowClass, game.WindowTitleExcludes, game.WindowClassExcludes))
        {
            return (MatchOutcome.Excluded, game);
        }

        if (GameMatcher.NormalizeClass(game.WindowClassName) is not null
            && !GameMatcher.Matches(game.ExecutableName, null, null, window.ExecutableName, window.Path, window.Title, game.WindowClassName, window.WindowClass))
        {
            return (MatchOutcome.WrongClass, game);
        }

        return (MatchOutcome.WrongTitle, game);
    }
}
