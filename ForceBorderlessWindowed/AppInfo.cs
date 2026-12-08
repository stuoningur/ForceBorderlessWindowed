using System.Diagnostics;
using System.IO;
using System.Reflection;

namespace ForceBorderlessWindowed;

/// <summary>The app's own version and name, and how to recognize other copies of it (older or newer versions).</summary>
internal static class AppInfo
{
    private static readonly Assembly Assembly = typeof(AppInfo).Assembly;

    /// <summary>"ForceBorderlessWindowed": the assembly's name, and the exe's unless the user renamed it.</summary>
    public static string AssemblyName { get; } = Assembly.GetName().Name!;

    /// <summary>
    /// The one folder that holds everything the app stores, in portable mode (see <see cref="ResolvePortableFolder"/>);
    /// null otherwise: settings in %APPDATA%, the rest in %LOCALAPPDATA%.
    /// </summary>
    public static string? PortableFolder { get; } = ResolvePortableFolder(
        Environment.GetCommandLineArgs().Skip(1), AppContext.BaseDirectory, File.Exists);

    /// <summary>
    /// The arguments that keep the portable folder when the app starts itself again (language change, restart as
    /// administrator): "--data-dir" with the folder if that is how portable mode was asked for. Empty otherwise: the
    /// portable.flag file next to the exe is found by the new instance on its own.
    /// </summary>
    internal static IReadOnlyList<string> PortableArguments { get; } = ArgumentsForPortableFolder(Environment.GetCommandLineArgs().Skip(1));

    internal static IReadOnlyList<string> ArgumentsForPortableFolder(IEnumerable<string> args) =>
        ResolvePortableFolder(args, "", _ => false) is { } folder ? ["--data-dir", folder] : [];

    /// <summary>
    /// Portable mode is on with "--data-dir &lt;folder&gt;" on the command line, or with a file called portable.flag next to
    /// the exe (then the folder "data" next to it is used). Everything the app stores (settings, window positions, the
    /// recovery file, logs) then goes there, and nothing is written to the user's profile.
    /// </summary>
    internal static string? ResolvePortableFolder(IEnumerable<string> args, string exeFolder, Func<string, bool> fileExists)
    {
        var list = args.ToList();
        var index = list.FindIndex(a => string.Equals(a, "--data-dir", StringComparison.OrdinalIgnoreCase));
        if (index >= 0 && index + 1 < list.Count && !string.IsNullOrWhiteSpace(list[index + 1]))
        {
            try
            {
                return TrimTrailingSeparators(Path.GetFullPath(list[index + 1]));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return null;   // not a usable folder: the normal folders are used
            }
        }

        return fileExists(Path.Combine(exeFolder, "portable.flag")) ? Path.Combine(exeFolder, "data") : null;
    }

    /// <summary>
    /// "D:\Data\" becomes "D:\Data": a folder in quotes on a command line (the Run key entry) must not end with a
    /// backslash, which Windows reads as an escaped quote. A drive root ("D:\") keeps its one; the Run key entry
    /// escapes it (see AutostartService.QuoteFolder).
    /// </summary>
    private static string TrimTrailingSeparators(string fullPath)
    {
        var trimmed = fullPath.TrimEnd('\\', '/');
        return trimmed.Length < (Path.GetPathRoot(fullPath)?.Length ?? 0) ? fullPath : trimmed;
    }

    /// <summary>%APPDATA%\ForceBorderlessWindowed, or the portable folder: settings.json.</summary>
    public static string SettingsFolder { get; } = PortableFolder
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ForceBorderlessWindowed");

    /// <summary>%LOCALAPPDATA%\ForceBorderlessWindowed, or the portable folder: logs, recovery file and window positions (not the settings).</summary>
    public static string LocalDataFolder { get; } = PortableFolder
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ForceBorderlessWindowed");

    private static string Product { get; } = Assembly.GetCustomAttribute<AssemblyProductAttribute>()!.Product;

    /// <summary>
    /// For people, e.g. "0.9.0-beta" (the project's Version). Without the "+commit" part the SDK may append.
    /// </summary>
    public static string DisplayVersion { get; } =
        Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    /// <summary>
    /// For comparing copies: the number part, e.g. 0.9.0.0. It's also the exe's file version, which is how
    /// <see cref="GetVersionOfCopy"/> reads it from another exe.
    /// </summary>
    public static Version FileVersion { get; } =
        Version.Parse(Assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()!.Version);

    public static string Copyright { get; } = Assembly.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright ?? "";

    /// <summary>The license texts of the libraries inside the exe (Resources/ThirdPartyNotices.txt).</summary>
    public static string ReadThirdPartyNotices()
    {
        using var stream = Assembly.GetManifestResourceStream("ThirdPartyNotices.txt")
            ?? throw new InvalidOperationException("The third-party notices are missing from the build.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// The file version of another exe if it's a copy of this app (any version, under any file name), otherwise null
    /// (also if it doesn't exist). Recognized by the version resource the build writes into the exe: the internal
    /// name is the assembly's file name, and the product name is ours.
    /// </summary>
    public static Version? GetVersionOfCopy(string exePath)
    {
        if (!Path.IsPathFullyQualified(exePath))
        {
            return null;   // e.g. a hand-edited Run key entry: never resolved against the current folder
        }

        try
        {
            var info = FileVersionInfo.GetVersionInfo(exePath);
            return string.Equals(info.InternalName, AssemblyName + ".dll", StringComparison.OrdinalIgnoreCase)
                && string.Equals(info.ProductName, Product, StringComparison.Ordinal)
                ? new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, info.FilePrivatePart)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
