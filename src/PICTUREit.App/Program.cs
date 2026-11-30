using Avalonia;
using PICTUREit.App.Services;
using PICTUREit.Core.Cli;
using PICTUREit.Core.Settings;
using PICTUREit.Platform.Windows.Native;

namespace PICTUREit.App;

internal static class Program
{
    /// <summary>File or folder given on the command line (double-click in Explorer, "Open with").</summary>
    internal static string? StartPath { get; private set; }

    /// <summary>The parsed command line of this process.</summary>
    internal static CommandLine Start { get; private set; } = new(CliAction.Activate, []);

    internal static SingleInstance? Instance { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        // Elevated helper calls from the settings page (UAC): default associations policy for all users.
        if (OperatingSystem.IsWindows() && args.Length >= 1 && args[0] == "--set-default-policy")
        {
            var extensions = args.Length > 1 ? args[1].Split(',', StringSplitOptions.RemoveEmptyEntries) : [];
            return PICTUREit.Platform.Windows.Shell.FileAssociations.WritePolicy(extensions, out var conflict) ? 0 : conflict is null ? 1 : 2;
        }

        if (OperatingSystem.IsWindows() && args.Length >= 1 && args[0] == "--clear-default-policy")
        {
            return PICTUREit.Platform.Windows.Shell.FileAssociations.RemovePolicy() ? 0 : 1;
        }

        // Context menu and scripts: --edit, --convert, --compress, --convert-dialog (see PICTUREit.Core.Cli.CommandLine).
        var absolute = CommandLine.Absolutize(args, Environment.CurrentDirectory);
        Start = CommandLine.Parse(absolute);
        StartPath = Start.Action is CliAction.Open or CliAction.Edit ? Start.Files.FirstOrDefault() : null;

        // One window per user session: later starts (double-click, every file of an Explorer multi-selection) pass their
        // arguments to the running instance and exit within milliseconds – before Avalonia is loaded.
        if (OperatingSystem.IsWindows() && !Start.NewWindow)
        {
            var instance = SingleInstance.Create();
            if (!instance.IsFirst)
            {
                if (instance.Forward(absolute.Count == 0 ? [] : absolute))
                {
                    instance.Dispose();
                    return 0;
                }

                // First instance not reachable (hangs, other desktop): this process works on its own.
                instance.Dispose();
            }
            else
            {
                Instance = instance;
                // Listen right away: starts arriving while Avalonia loads are kept until the UI attaches.
                instance.Listen(forwarded => RequestHub.Enqueue(CommandLine.Parse(forwarded)));
            }
        }

        AppServices.Initialize();
        AppServices.SafeMode = Start.Safe || SessionInfo.IsShiftDown();
        CrashGuard.Install();
        AppServices.BeginSession();
        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            AppServices.EndSession();
            Instance?.Dispose();
        }
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

        // Hardware acceleration off (settings/policy) or forced software rendering on GPU-less terminal servers.
        if (AppServices.Settings.HardwareAcceleration == HardwareModes.Off || AppServices.SafeMode)
        {
            builder = builder.With(new Win32PlatformOptions { RenderingMode = [Win32RenderingMode.Software] });
        }

        return builder;
    }
}
