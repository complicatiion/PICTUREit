using Avalonia.Controls;
using PICTUREit.Core.Diagnostics;
using Avalonia.Input;
using PICTUREit.App.Localization;
using PICTUREit.App.Services;
using PICTUREit.App.ViewModels;
using PICTUREit.Core.Cli;

namespace PICTUREit.App.Views;

/// <summary>Progress and results of a conversion (context menu, command line) or the convert dialog.</summary>
public partial class ConvertWindow : Window
{
    public ConvertWindow()
    {
        InitializeComponent();
        ThemeService.Track(this);
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && DataContext is ConvertViewModel vm)
            {
                if (vm.IsSlideshowTab && vm.Slideshow.IsRunning)
                {
                    vm.Slideshow.CancelCommand.Execute(null);
                }
                else
                {
                    vm.CancelCommand.Execute(null);
                }
            }
        };
        ChooseFolder.Click += async (_, _) =>
        {
            if (DataContext is ConvertViewModel vm)
            {
                var near = vm.OutputFolder ?? vm.Items.Select(i => Path.GetDirectoryName(i.Path)).FirstOrDefault();
                if (await Dialogs.OpenFolderAsync(this, Loc.T("ConvChooseFolder"), near) is { } folder)
                {
                    vm.OutputFolder = folder;
                }
            }
        };
        Closing += (_, e) =>
        {
            // Closing the window while converting stops the run first (files already written stay).
            if (DataContext is ConvertViewModel { IsRunning: true } running)
            {
                running.CancelCommand.Execute(null);
            }

            if (DataContext is ConvertViewModel { IsSlideshowTab: true, Slideshow.IsRunning: true } video)
            {
                video.Slideshow.CancelCommand.Execute(null);
            }
        };
    }

    /// <summary>Opens a window for the request; quick actions start at once, the dialog waits for "Convert".</summary>
    public static ConvertWindow Show(CommandLine request, Window? owner, bool slideshow = false)
    {
        var vm = new ConvertViewModel(request) { IsSlideshowTab = slideshow && request.Action == CliAction.ConvertDialog };
        var window = new ConvertWindow { DataContext = vm };
        if (vm.IsDialog)
        {
            // Options, batch editing and the file list need the height: maximized, so small screens cut nothing off.
            window.WindowState = WindowState.Maximized;
        }

        vm.CloseRequested += window.Close;
        window.Show();
        window.Activate();
        if (!vm.IsDialog)
        {
            vm.StartAsync().Forget("vm.StartAsync");
        }

        return window;
    }
}
