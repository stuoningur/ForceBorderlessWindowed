using System.IO;

namespace ForceBorderlessWindowed.ViewModels;

/// <summary>The one rule for what a typed exe name becomes when it is saved.</summary>
internal static class ExecutableNames
{
    /// <summary>
    /// The exe name Save stores for what was typed: ".exe" added when there is no extension ("eldenring" becomes
    /// "eldenring.exe"), trailing dots and spaces dropped ("eldenring.exe." becomes "eldenring.exe"): the watcher compares
    /// with the file names of running programs, and Windows never has those at the end. Null if it can't be one: empty,
    /// nothing but dots, or more than a file name (a path). The one rule for completing, the field errors and the banner,
    /// so they always agree.
    /// </summary>
    public static string? ToSavedName(string typed)
    {
        var exe = typed.Trim().TrimEnd('.', ' ');

        // Only a file name, no path: the watcher compares it with the file name of each running program
        if (exe.Length == 0 || exe.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return null;
        }

        return Path.HasExtension(exe) ? exe : exe + ".exe";
    }
}
