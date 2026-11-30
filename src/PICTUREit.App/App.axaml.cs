using Avalonia;
using PICTUREit.Core.Diagnostics;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using PICTUREit.App.Localization;
using PICTUREit.App.Services;
using PICTUREit.App.ViewModels;
using PICTUREit.App.Views;
using PICTUREit.Core.Cli;

namespace PICTUREit.App;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        // The platform (and with it the UI dispatcher) exists only from here on.
        CrashGuard.InstallUiThread();
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            Loc.Apply(AppServices.Settings.Language ?? Loc.Detect());
            ThemeService.Apply();
            ThemeService.ApplyMotion();
            AppServices.SettingsChanged += ThemeService.ApplyMotion;

            var start = Program.Start;
            MainWindow? main = null;
            MainViewModel? viewModel = null;

            // The main window exists unless this process was started only to convert (context menu): then it is
            // created when a later request needs it (double-click on an image while converting).
            MainWindow EnsureMain()
            {
                if (main is not null)
                {
                    return main;
                }

                viewModel = new MainViewModel();
                main = new MainWindow { DataContext = viewModel };
                if (desktop.MainWindow is null)
                {
                    desktop.MainWindow = main;
                }

                return main;
            }

            if (start.IsBatch)
            {
                desktop.ShutdownMode = ShutdownMode.OnLastWindowClose;
                RequestHub.Enqueue(start);
            }
            else
            {
                desktop.MainWindow = EnsureMain();
                if (start.Action is CliAction.Open or CliAction.Edit && start.Files.Count > 0)
                {
                    var first = start;
                    main!.Opened += (_, _) => Dispatcher.UIThread.Post(() => OpenAsync(viewModel!, first).Forget("OpenAsync"), DispatcherPriority.Loaded);
                }

                // The last session ended without closing (native crash in a codec or driver, killed, power loss).
                if (AppServices.AbandonedReports.Count > 0)
                {
                    main!.Opened += (_, _) => Dispatcher.UIThread.Post(() => viewModel!.ShowToast(Loc.T("ToastLastSessionCrashed"), true), DispatcherPriority.Background);
                }

                // Safe mode: say so once, the settings stay untouched.
                if (AppServices.SafeMode)
                {
                    main!.Opened += (_, _) => Dispatcher.UIThread.Post(() => viewModel!.ShowToast(Loc.T("ToastSafeMode")), DispatcherPriority.Background);
                }
            }

            // This command line and later starts (single instance per session) arrive here.
            RequestHub.Attach(request => Dispatcher.UIThread.Post(async () =>
            {
                if (request.Errors.Count > 0)
                {
                    PICTUREit.Core.Diagnostics.Log.Warn("Command line: unknown or invalid " + string.Join(", ", request.Errors));
                }

                if (request.Action == CliAction.Collage)
                {
                    CollageWindow.Open(request.Files, main);
                    return;
                }

                if (request.Action == CliAction.Slideshow)
                {
                    // Explorer folder menu: the slideshow alone (the process ends with its window).
                    SlideshowWindow.Start(request.Files, 0, main?.IsVisible == true ? main : null,
                        e => PICTUREit.Core.Diagnostics.Log.Warn("Slideshow: " + e));
                    return;
                }

                if (request.IsBatch)
                {
                    ConvertWindow.Show(request, main);
                    return;
                }

                var window = EnsureMain();
                if (!window.IsVisible)
                {
                    window.Show();
                }

                if (window.WindowState == WindowState.Minimized)
                {
                    window.WindowState = WindowState.Normal;
                }

                window.Activate();
                await OpenAsync(viewModel!, request);
            }));
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Opens the file of a request; --edit then starts the editor once the image is loaded.</summary>
    private static async Task OpenAsync(MainViewModel viewModel, CommandLine request)
    {
        if (request.Files.FirstOrDefault() is not { } file)
        {
            return;
        }

        await viewModel.OpenPathAsync(file);
        if (request.Action != CliAction.Edit)
        {
            return;
        }

        for (var i = 0; i < 150 && !viewModel.DetailsReady; i++)
        {
            await Task.Delay(100);
        }

        if (viewModel.DetailsReady && viewModel.StartEditCommand.CanExecute(null))
        {
            await viewModel.StartEditCommand.ExecuteAsync(null);
        }
    }
}
