using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using PICTUREit.App.Localization;
using PICTUREit.App.ViewModels;

namespace PICTUREit.App.Views;

public partial class CollageWindow : Window
{
    private DispatcherTimer? _toastTimer;

    public CollageWindow()
    {
        InitializeComponent();
        KeyDown += OnKey;
    }

    /// <summary>Opens the collage maker with these pictures (gallery selection, context menu, logo menu).</summary>
    public static CollageWindow Open(IReadOnlyList<string> files, Window? owner)
    {
        var project = files.FirstOrDefault(f => f.EndsWith(PICTUREit.Core.Collage.CollageDocument.Extension, StringComparison.OrdinalIgnoreCase));
        var vm = new CollageViewModel(project is null ? files : []);
        var window = new CollageWindow { DataContext = vm };
        vm.Owner = window;
        if (project is not null)
        {
            vm.LoadProject(project);
        }

        window.Canvas.ViewModel = vm;
        window.Canvas.CellMenuRequested += window.ShowCellMenu;
        window.Canvas.TextMenuRequested += window.ShowTextMenu;
        vm.Toast += window.ShowToast;
        window.Closed += (_, _) => vm.Dispose();
        window.Show();
        window.Activate();
        return window;
    }

    private CollageViewModel? ViewModel => DataContext as CollageViewModel;

    private void OnTemplatePressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { Tag: CollageTemplateItem item } && ViewModel is { } vm)
        {
            vm.SelectTemplate(item);
        }
    }

    private MenuItem Item(string key, string icon, Action action, bool enabled = true, string? gesture = null)
    {
        var item = new MenuItem
        {
            Header = Loc.T(key), IsEnabled = enabled,
            Icon = new PathIcon { Data = (Geometry)this.FindResource(icon)! }
        };
        if (gesture is not null)
        {
            item.InputGesture = KeyGesture.Parse(gesture);
        }

        item.Click += (_, _) => action();
        return item;
    }

    /// <summary>Layer order (free layout pictures and texts): one step or all the way to the front / back.</summary>
    private IEnumerable<Control> LayerItems(CollageViewModel vm, bool enabled) =>
    [
        Item("CollageForward", "IconArrangeBringForward", () => vm.BringForwardCommand.Execute(null), enabled, "Ctrl+Up"),
        Item("CollageBackward", "IconArrangeSendBackward", () => vm.SendBackwardCommand.Execute(null), enabled, "Ctrl+Down"),
        Item("CollageToFront", "IconArrangeBringToFront", () => vm.BringToFrontCommand.Execute(null), enabled, "Ctrl+Shift+Up"),
        Item("CollageToBack", "IconArrangeSendToBack", () => vm.SendToBackCommand.Execute(null), enabled, "Ctrl+Shift+Down")
    ];

    private void ShowCellMenu(int index)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        var has = vm.Cell?.Path is not null;
        var items = new List<Control>
        {
            Item("CollageReplace", "IconImagePlus", () => vm.ReplacePictureCommand.Execute(null)),
            Item("CollageRotate", "IconRotateRight", () => vm.RotatePictureCommand.Execute(null), has),
            Item("CollageFit", "IconFitToScreenOutline", () => vm.ResetPictureCommand.Execute(null), has)
        };
        if (vm.Freeform)
        {
            items.Add(new Separator());
            items.AddRange(LayerItems(vm, true));
        }

        items.Add(new Separator());
        items.Add(Item("CollageRemove", "IconImageRemoveOutline", () => vm.RemovePictureCommand.Execute(null), has, "Delete"));
        var menu = new ContextMenu { ItemsSource = items };
        Canvas.ContextMenu = menu;
        menu.Open(Canvas);
    }

    private void ShowTextMenu(int index)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        var items = new List<Control>(LayerItems(vm, true))
        {
            new Separator(),
            Item("CollageDeleteText", "IconDeleteOutline", () => vm.DeleteTextCommand.Execute(null), true, "Delete")
        };
        var menu = new ContextMenu { ItemsSource = items };
        Canvas.ContextMenu = menu;
        menu.Open(Canvas);
    }

    private void ShowToast(string text, bool error)
    {
        ToastText.Text = text;
        ToastText.Foreground = error ? (IBrush?)this.FindResource("BrushDanger") : null;
        ToastBorder.IsVisible = true;
        _toastTimer?.Stop();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _toastTimer.Tick += (_, _) =>
        {
            ToastBorder.IsVisible = false;
            _toastTimer?.Stop();
        };
        _toastTimer.Start();
    }

    /// <summary>Top bar: leaves the collage maker without exporting.</summary>
    private void OnCancel(object? sender, RoutedEventArgs e) => Close();

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { } vm || FocusManager?.GetFocusedElement() is TextBox)
        {
            return;
        }

        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        switch (e.Key)
        {
            case Key.Z when ctrl:
                if (vm.UndoCommand.CanExecute(null)) vm.UndoCommand.Execute(null);
                break;
            case Key.Y when ctrl:
                if (vm.RedoCommand.CanExecute(null)) vm.RedoCommand.Execute(null);
                break;
            case Key.S when ctrl:
                vm.SaveProjectCommand.Execute(null);
                break;
            case Key.E when ctrl:
                vm.ExportCommand.Execute(null);
                break;
            case Key.Up when ctrl && vm.CanArrange:
                (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? vm.BringToFrontCommand : vm.BringForwardCommand).Execute(null);
                break;
            case Key.Down when ctrl && vm.CanArrange:
                (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? vm.SendToBackCommand : vm.SendBackwardCommand).Execute(null);
                break;
            case Key.Delete when vm.HasText:
                vm.DeleteTextCommand.Execute(null);
                break;
            case Key.Delete when vm.HasCell:
                vm.RemovePictureCommand.Execute(null);
                break;
            case Key.Escape:
                vm.Select(-1, -1);
                break;
            default:
                return;
        }

        e.Handled = true;
    }
}
