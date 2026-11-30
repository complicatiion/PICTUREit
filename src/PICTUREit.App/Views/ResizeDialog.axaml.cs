using Avalonia.Controls;
using PICTUREit.App.Localization;
using PICTUREit.App.Services;
using PICTUREit.App.ViewModels;

namespace PICTUREit.App.Views;

public partial class ResizeDialog : UserControl
{
    public ResizeDialog()
    {
        InitializeComponent();
    }

    /// <summary>Returns "saveas", "copy" or null (cancelled).</summary>
    public static Task<string?> ShowAsync(Window owner, ResizeViewModel vm) =>
        Dialogs.ShowAsync(owner, Loc.T("DlgResizeTitle"), new ResizeDialog { DataContext = vm },
        [
            new DialogButton("cancel", Loc.T("BtnCancel"), IsCancel: true),
            new DialogButton("copy", Loc.T("BtnCopySave"), "IconContentCopy"),
            new DialogButton("saveas", Loc.T("BtnSaveDots"), "IconContentSaveOutline", Primary: true)
        ], width: 500);
}
