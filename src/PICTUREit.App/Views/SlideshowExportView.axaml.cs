using Avalonia.Controls;
using Avalonia.Platform.Storage;
using PICTUREit.App.Localization;
using PICTUREit.App.ViewModels;

namespace PICTUREit.App.Views;

public partial class SlideshowExportView : UserControl
{
    public SlideshowExportView()
    {
        InitializeComponent();
        ChooseTarget.Click += async (_, _) =>
        {
            if (DataContext is not SlideshowExportViewModel vm || TopLevel.GetTopLevel(this) is not Window window)
            {
                return;
            }

            var file = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Loc.T("SlideSaveAs"),
                SuggestedFileName = Path.GetFileName(vm.Target),
                DefaultExtension = "mp4",
                ShowOverwritePrompt = true,
                FileTypeChoices = [new FilePickerFileType("MP4") { Patterns = ["*.mp4"] }],
                SuggestedStartLocation = await window.StorageProvider.TryGetFolderFromPathAsync(Path.GetDirectoryName(vm.Target) ?? "")
            });
            if (file?.TryGetLocalPath() is { } path)
            {
                vm.Target = path;
            }
        };
    }
}
