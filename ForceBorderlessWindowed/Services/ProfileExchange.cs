using System.IO;
using System.Text.Json;

using ForceBorderlessWindowed.Models;

namespace ForceBorderlessWindowed.Services;

/// <summary>
/// Games as a file to keep or to give to someone: "Export games" and "Import games" on the Games tab. The same JSON as
/// settings.json holds (only the games), so a hand-made file works too; what comes in is checked like a settings file.
/// </summary>
internal static class ProfileExchange
{
    /// <summary>Larger than any real list of games; a file beyond this is not one.</summary>
    public const long MaxFileSize = 4 * 1024 * 1024;

    /// <param name="includePaths">
    /// Keep each game's exe path (and "only this exe file"). Off for a file to give away: a path says where something is
    /// installed, and means nothing on another PC.
    /// </param>
    public static byte[] Export(IReadOnlyList<GameProfile> games, bool includePaths) =>
        JsonSerializer.SerializeToUtf8Bytes(
            new AppSettings
            {
                Games = [.. games.Select(game => includePaths ? game : game with { ExecutablePath = null, MatchExecutablePath = false })],
            },
            SettingsJsonContext.Default.AppSettings);

    /// <summary>The games in the file, or null if it is no such file (not JSON, too large, nothing in it).</summary>
    public static IReadOnlyList<GameProfile>? TryRead(Stream file)
    {
        if (file.CanSeek && file.Length > MaxFileSize)
        {
            return null;
        }

        try
        {
            var settings = JsonSerializer.Deserialize(file, SettingsJsonContext.Default.AppSettings);
            // A null entry in the list is no game: a file of only those is not a games file
            return settings?.Games is { } games && games.Where(g => g is not null).ToList() is { Count: > 0 } found ? found : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
