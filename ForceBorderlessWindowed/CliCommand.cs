namespace ForceBorderlessWindowed;

/// <summary>What a second start of the exe can ask the running instance to do (see <see cref="CliCommands"/>).</summary>
public enum CliCommand
{
    Pause,
    Resume,
    TogglePause,
    Reapply,
    OpenSettings,
    Exit,
}

/// <summary>The command line of the exe for controlling the running instance, e.g. from a launcher or a script.</summary>
public static class CliCommands
{
    /// <summary>The command a start with these arguments asks for; null if there is none.</summary>
    public static CliCommand? Parse(IEnumerable<string> args)
    {
        foreach (var arg in args)
        {
            switch (arg.ToLowerInvariant())
            {
                case "--pause":
                    return CliCommand.Pause;
                case "--resume":
                    return CliCommand.Resume;
                case "--toggle-pause":
                    return CliCommand.TogglePause;
                case "--reapply":
                    return CliCommand.Reapply;
                case "--open-settings":
                    return CliCommand.OpenSettings;
                case "--exit":
                    return CliCommand.Exit;
            }
        }

        return null;
    }
}
