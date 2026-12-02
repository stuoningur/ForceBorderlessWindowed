using System.Globalization;

using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.Resources;
using ForceBorderlessWindowed.Services;

namespace ForceBorderlessWindowed.ViewModels;

/// <summary>One line of the Window Inspector: every cell as text.</summary>
public sealed record InspectorRow(
    string Program, string Title, string WindowClass, string Size, string Style, string Result)
{
    /// <summary>The whole line, tab separated, for copying.</summary>
    public string AsText() => string.Join('\t', Program, Title, WindowClass, Size, Style, Result);

    internal static IReadOnlyList<InspectorRow> Build(IReadOnlyList<InspectedWindow> windows, IReadOnlyList<GameProfile> games) =>
        [.. windows
            .OrderBy(w => w.ExecutableName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(w => w.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(w => From(w, games))];

    internal static InspectorRow From(InspectedWindow window, IReadOnlyList<GameProfile> games)
    {
        var (outcome, game) = MatchExplainer.Explain(games, window);
        var name = game is null ? "" : string.IsNullOrWhiteSpace(game.DisplayName) ? game.ExecutableName : game.DisplayName.Trim();
        var result = outcome switch
        {
            MatchOutcome.Matched => string.Format(CultureInfo.CurrentCulture, Formats.Inspector_Matched, name),
            MatchOutcome.GameIsOff => string.Format(CultureInfo.CurrentCulture, Formats.Inspector_GameIsOff, name),
            MatchOutcome.WrongFile => string.Format(CultureInfo.CurrentCulture, Formats.Inspector_WrongFile, name),
            MatchOutcome.WrongClass => string.Format(CultureInfo.CurrentCulture, Formats.Inspector_WrongClass, name),
            MatchOutcome.WrongTitle => string.Format(CultureInfo.CurrentCulture, Formats.Inspector_WrongTitle, name),
            MatchOutcome.Excluded => string.Format(CultureInfo.CurrentCulture, Formats.Inspector_Excluded, name),
            MatchOutcome.UnknownProgram => Strings.Inspector_UnknownProgram,
            _ => Strings.Inspector_NoGame,
        };

        var style = string.Join(", ", new[]
        {
            window.HasFrame ? Strings.Inspector_Frame : Strings.Inspector_NoFrame,
            window.IsPopup ? Strings.Inspector_Popup : null,
            window.IsMinimized ? Strings.Inspector_Minimized : window.IsMaximized ? Strings.Inspector_Maximized : null,
        }.Where(part => part is not null));

        return new InspectorRow(
            window.ExecutableName, window.Title, window.WindowClass,
            string.Format(CultureInfo.CurrentCulture, "{0} × {1} @ {2},{3}", window.Width, window.Height, window.Left, window.Top),
            style, result);
    }
}
