using System.Globalization;

using ForceBorderlessWindowed.Resources;

namespace ForceBorderlessWindowed.ViewModels;

internal enum ExeNameProblem { None, Missing, NotFileName, Duplicate }

/// <param name="SameNameAs">For <see cref="ExeNameProblem.Duplicate"/>: the first other game with that name.</param>
internal sealed record ExeNameCheck(GameProfileViewModel Profile, ExeNameProblem Problem, GameProfileViewModel? SameNameAs = null);

/// <summary>
/// Checks the exe name of every game in the list: the error shown below its field and the banner below the list come
/// from the same result, so they always agree. Duplicates are found by the name Save would store ("game" and "game.exe"
/// are the same), and the same exe name is fine when the filters differ (exe file, window class, window title): see GameMatcher.
/// </summary>
internal static class GamesValidator
{
    /// <param name="isQuiet">
    /// Games just added with "Enter manually": their empty exe field isn't an error yet, see GamesViewModel.
    /// </param>
    public static IReadOnlyList<ExeNameCheck> Check(IReadOnlyList<GameProfileViewModel> profiles, Func<GameProfileViewModel, bool> isQuiet)
    {
        var savedNames = profiles.ToDictionary(p => p, p => ExecutableNames.ToSavedName(p.ExecutableName));
        var gamesByName = savedNames
            .Where(pair => pair.Value is not null)
            .GroupBy(pair => pair.Key.DuplicateKey(pair.Value!), pair => pair.Key)
            .ToDictionary(group => group.Key, group => group.ToList());

        var checks = new List<ExeNameCheck>(profiles.Count);
        foreach (var profile in profiles)
        {
            checks.Add(
                string.IsNullOrWhiteSpace(profile.ExecutableName)
                    ? new ExeNameCheck(profile, isQuiet(profile) ? ExeNameProblem.None : ExeNameProblem.Missing)
                : savedNames[profile] is not { } name
                    ? new ExeNameCheck(profile, ExeNameProblem.NotFileName)
                : gamesByName[profile.DuplicateKey(name)].FirstOrDefault(other => other != profile) is { } other
                    ? new ExeNameCheck(profile, ExeNameProblem.Duplicate, other)
                : new ExeNameCheck(profile, ExeNameProblem.None));
        }

        return checks;
    }

    /// <summary>The text below the game's exe field; null = fine.</summary>
    public static string? FieldError(ExeNameCheck check) => check.Problem switch
    {
        ExeNameProblem.Missing => Strings.Games_Error_MissingExe_Field,
        ExeNameProblem.NotFileName => Strings.Games_Error_ExeNotFileName_Field,
        ExeNameProblem.Duplicate => string.Format(CultureInfo.CurrentCulture, Formats.Games_Error_DuplicateExe_Field, check.SameNameAs!.Title),
        _ => null,
    };

    /// <summary>
    /// Why the games can't be saved, naming the affected game, or null if everything is fine. The most basic problem
    /// first: a missing name, then a name that is a path, then a duplicate.
    /// </summary>
    public static string? BannerMessage(IReadOnlyList<ExeNameCheck> checks)
    {
        if (First(ExeNameProblem.Missing) is { } missing)
        {
            return string.Format(CultureInfo.CurrentCulture, Formats.Games_Error_MissingExe, missing.Profile.Title);
        }

        if (First(ExeNameProblem.NotFileName) is { } notFileName)
        {
            return string.Format(CultureInfo.CurrentCulture, Formats.Games_Error_ExeNotFileName, notFileName.Profile.Title);
        }

        return First(ExeNameProblem.Duplicate) is { } duplicate
            ? string.Format(CultureInfo.CurrentCulture, Formats.Games_Error_DuplicateExe,
                duplicate.Profile.Title, duplicate.SameNameAs!.Title)
            : null;

        ExeNameCheck? First(ExeNameProblem problem) => checks.FirstOrDefault(c => c.Problem == problem);
    }
}
