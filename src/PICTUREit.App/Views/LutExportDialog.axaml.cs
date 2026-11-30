using Avalonia.Controls;
using PICTUREit.App.Localization;
using PICTUREit.App.Services;
using PICTUREit.App.ViewModels;

namespace PICTUREit.App.Views;

public partial class LutExportDialog : UserControl
{
    public LutExportDialog()
    {
        InitializeComponent();
    }

    public static async Task<bool> ShowAsync(Window owner, LutExportViewModel vm)
    {
        var result = await Dialogs.ShowAsync(owner, Loc.T("DlgExportLutTitle"), new LutExportDialog { DataContext = vm },
        [
            new DialogButton("cancel", Loc.T("BtnCancel"), IsCancel: true),
            new DialogButton("ok", Loc.T("BtnExport"), "IconExport", Primary: true)
        ], width: 460);
        return result == "ok" && !string.IsNullOrWhiteSpace(vm.Name);
    }
}
