using System.Diagnostics;
using System.IO;

namespace ForceBorderlessWindowed.Services;

internal static class GameNames
{
    // What engines put into the version info of every game built with them: no name of the game, so the window
    // title (or the exe name) is the better choice
    private static readonly HashSet<string> GenericNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "UnrealGame", "Unreal Engine", "UnrealEngine", "UE4", "UE5", "UnityPlayer", "Unity Player", "Unity",
        "Godot Engine", "Godot", "GameMaker", "GameMaker Studio", "SDL_App", "Java(TM) Platform SE binary",
        "OpenJDK Platform binary", "Java Platform SE binary",
    };

    /// <summary>
    /// "Elden Ring" from the file's version info; most games set at least one of the two. null if the file has no
    /// usable name, can't be read, or only names its engine.
    /// </summary>
    public static string? GetFriendlyName(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            return new[] { info.FileDescription, info.ProductName }
                .Select(name => name?.Trim())
                .FirstOrDefault(name => !string.IsNullOrEmpty(name) && !GenericNames.Contains(name));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Gone, locked or not readable for us (a protected game folder): the caller uses another name
            return null;
        }
    }
}
