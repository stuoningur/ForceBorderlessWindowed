using System.Globalization;

using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.Resources;
using ForceBorderlessWindowed.Services;

namespace ForceBorderlessWindowed.ViewModels;

/// <summary>
/// For each game: a running window it takes, but that goes to another game (see GameMatcher.FindBest), as the watcher
/// would decide after Save. Only enabled games count, like in the watcher. A game that wins at least one of its windows
/// has no conflict. Cheap: a handful of games and running windows.
/// </summary>
internal static class MatchConflicts
{
    /// <returns>The warning text for each game that has a conflict; games without one are not in it.</returns>
    public static Dictionary<GameProfileViewModel, string> Find(
        IReadOnlyList<GameProfileViewModel> profiles, IReadOnlyList<RunningProgram> programs)
    {
        var result = new Dictionary<GameProfileViewModel, string>();
        var candidates = profiles
            .Where(p => p.Enabled && !string.IsNullOrWhiteSpace(p.ExecutableName))
            .Select(p => (Profile: p, Settings: p.ToProfile()))
            .ToList();

        foreach (var profile in profiles.Where(p => p.Enabled))
        {
            string? conflict = null;
            foreach (var program in programs.Where(profile.Matches))
            {
                var winner = GameMatcher.FindBest(candidates.Select(c => c.Settings),
                    program.ExecutableName, program.ExecutablePath, () => program.WindowTitle, () => program.WindowClassName);
                if (winner is null || winner.Id == profile.Id)
                {
                    conflict = null;   // wins at least one window: nothing to warn about
                    break;
                }

                conflict ??= string.Format(CultureInfo.CurrentCulture, Formats.Games_MatchConflict,
                    program.WindowTitle, candidates.First(c => c.Settings.Id == winner.Id).Profile.Title);
            }

            if (conflict is not null)
            {
                result[profile] = conflict;
            }
        }

        return result;
    }
}
