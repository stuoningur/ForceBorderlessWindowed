using System.ComponentModel;
using System.Diagnostics;

using ForceBorderlessWindowed.Services;

using Windows.Win32.Foundation;

namespace ForceBorderlessWindowed;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // Started as the elevated helper for "start as administrator": do that and exit, no UI, no single instance
        if (ElevatedAutostart.TryRunFromCommandLine(args, out var helperExitCode))
        {
            return helperExitCode;
        }

        int exitCode;
        bool restart;
        bool asAdministrator;

        // Windows autostart passes this: start in the tray only. Started by the user: show the window.
        var startedAtSignIn = args.Contains(AutostartService.StartedAtSignInArgument, StringComparer.OrdinalIgnoreCase);

        var command = CliCommands.Parse(args);

        var instance = SingleInstance.TryAcquire();
        Version? replacedVersion = null;

        // A command for the running instance (a launcher, a script): sent, and this start ends. Exit code 0 = it was
        // asked, 1 = nothing runs to ask, 2 = it can't be reached (an older version, or one that runs as administrator).
        if (command is { } asked && asked != CliCommand.OpenSettings)
        {
            if (instance is not null)
            {
                instance.Dispose();
                return 1;
            }

            return SingleInstance.TrySendCommand(asked) ? 0 : 2;
        }

        if (instance is null)
        {
            if (command == CliCommand.OpenSettings && SingleInstance.TrySendCommand(CliCommand.OpenSettings))
            {
                return 0;
            }

            // Already running. An autostart just quits.
            if (startedAtSignIn)
            {
                return 0;
            }

            // Started by the user: a newer version takes the place of an older one (an update), otherwise the
            // running one brings up its window
            var handover = SingleInstance.TryHandOverFromOlderVersion(out replacedVersion);
            if (handover == HandoverResult.Done)
            {
                instance = SingleInstance.TryAcquire();
            }

            if (instance is null)
            {
                // Declined: the older one stays, and its window is open already (it asked about unsaved changes)
                if (handover != HandoverResult.Declined)
                {
                    SingleInstance.SignalFirstInstance();
                }

                return 0;
            }
        }

        using (instance)
        {
            // Before App's own exception handlers exist (set up in its constructor) and outside OnStartup's catch:
            // settings, culture, XAML resources. Without this a failure here ends the app without a word.
            App app;
            try
            {
                app = new App { StartedAtSignIn = startedAtSignIn, ReplacedVersion = replacedVersion };
                app.InitializeComponent();
            }
            catch (Exception ex)
            {
                ReportStartupCrash(ex);
                return 1;
            }

            // Called on thread-pool threads; the App methods move themselves to the UI thread
            instance.ListenForActivation(app.ShowSettingsWindow);
            instance.ListenForCommands(app.RunCommand);
            instance.ListenForExitRequest(() =>
                app.ExitForNewerVersion(instance.DeclineExit, SingleInstance.IsNewerVersionWaiting));

            exitCode = app.Run();
            restart = app.RestartRequested;
            asAdministrator = app.RestartAsAdministrator;
        } // Mutex is released here

        // Only now: the new instance would otherwise see the mutex, hand over to us and quit
        if (restart)
        {
            StartNewInstance(asAdministrator);
        }

        return exitCode;
    }

    /// <summary>A crash file (the logger may not exist yet) and a plain message box (WPF resources may be what failed).</summary>
    private static void ReportStartupCrash(Exception ex)
    {
        var written = LoggingSetup.TryWriteCrashFile(ex);

        string message;
        try
        {
            message = App.UnexpectedErrorMessage(written);
        }
        catch (Exception)
        {
            message = "An unexpected error occurred.";   // even the texts couldn't be loaded
        }

        System.Windows.MessageBox.Show($"{message}\n\n{ex.Message}", "Force Borderless Windowed",
            System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
    }

    private static void StartNewInstance(bool asAdministrator)
    {
        // UseShellExecute is required for Verb "runas", which shows the UAC prompt
        var startInfo = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = true,
            Verb = asAdministrator ? "runas" : "",
        };
        foreach (var argument in AppInfo.PortableArguments)
        {
            startInfo.ArgumentList.Add(argument);   // the same data folder in the new instance
        }

        try
        {
            Process.Start(startInfo)?.Dispose();
        }
        catch (Win32Exception ex) when (asAdministrator)
        {
            // UAC declined (or elevation failed some other way): we have already exited, so come back without admin
            // rights instead of vanishing. A failure other than the cancel goes into the crash file: no logger here.
            if (ex.NativeErrorCode != (int)WIN32_ERROR.ERROR_CANCELLED)   // "No" in the UAC prompt
            {
                LoggingSetup.TryWriteCrashFile(ex);
            }

            TryStartPlain();
        }
        catch (Win32Exception ex)
        {
            // The new instance couldn't be started at all (file locked by a virus scanner, path gone): nothing can
            // be shown any more, so the crash file is the only trace
            LoggingSetup.TryWriteCrashFile(ex);
        }
    }

    private static void TryStartPlain()
    {
        try
        {
            var startInfo = new ProcessStartInfo(Environment.ProcessPath!);
            foreach (var argument in AppInfo.PortableArguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            Process.Start(startInfo)?.Dispose();
        }
        catch (Win32Exception ex)
        {
            LoggingSetup.TryWriteCrashFile(ex);
        }
    }
}
