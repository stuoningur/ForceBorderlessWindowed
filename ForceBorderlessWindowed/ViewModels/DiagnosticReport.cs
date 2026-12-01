using System.Globalization;
using System.Text;

using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.Services;

namespace ForceBorderlessWindowed.ViewModels;

/// <summary>
/// The text "Copy diagnostic summary" puts on the clipboard, for a bug report. Only what helps to find a problem: the
/// version, Windows, whether the app is elevated, the displays, each game's exe name and status, the hotkeys Windows
/// refused. No folders, no user name, no game titles or window titles.
/// </summary>
internal static class DiagnosticReport
{
    public static string Build(
        string version, string windows, bool elevated, string? language, bool paused,
        IReadOnlyList<DisplayInfo> displays,
        IReadOnlyList<(string Exe, bool Enabled, GameWindowStatus? Status)> games,
        IEnumerable<HotkeyAction> failedHotkeys)
    {
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"Force Borderless Windowed {version}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Windows {windows}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Elevated: {(elevated ? "yes" : "no")}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Language: {language ?? "system"}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Detection: {(paused ? "paused" : "on")}");

        text.AppendLine(CultureInfo.InvariantCulture, $"Displays: {displays.Count}");
        foreach (var display in displays)
        {
            var bounds = display.Bounds;
            text.AppendLine(CultureInfo.InvariantCulture,
                $"  {display.Number}: {bounds.Width}x{bounds.Height} at {bounds.Left},{bounds.Top}{(display.IsPrimary ? " (primary)" : "")}");
        }

        text.AppendLine(CultureInfo.InvariantCulture, $"Games: {games.Count}");
        foreach (var (exe, enabled, status) in games)
        {
            text.AppendLine(CultureInfo.InvariantCulture,
                $"  {exe}: {(enabled ? "on" : "off")}, {(status is { } s ? s.ToString() : "not running")}");
        }

        var failed = failedHotkeys.Select(h => h.ToString()).Order().ToList();
        text.AppendLine(CultureInfo.InvariantCulture, $"Hotkeys Windows refused: {(failed.Count == 0 ? "none" : string.Join(", ", failed))}");
        return text.ToString();
    }
}
