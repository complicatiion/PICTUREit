using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PICTUREit.App.Localization;
using PICTUREit.App.ViewModels;
using PICTUREit.Core.Diagnostics;

namespace PICTUREit.App.Views;

public partial class GalleryView : UserControl
{
    private Point? _pressPoint;
    private GalleryItem? _pressItem;

    /// <summary>Summed sideways wheel deltas for one back / forward step (a precision touchpad swipe is several small steps).</summary>
    public const double SwipeThreshold = 3.0;

    public GalleryView()
    {
        InitializeComponent();
        RowsList.SizeChanged += (_, e) => (DataContext as GalleryViewModel)?.SetWidth(e.NewSize.Width);
        LayoutUpdated += (_, _) => FitSearch();
        // Two fingers sideways on the touchpad (or the tilt wheel): folder back / forward, like a browser. One gesture = one
        // step: the sideways deltas are summed up, after a step the gesture is spent until the fingers rest for a moment.
        var swipe = 0.0;
        var spent = false;
        var last = DateTime.MinValue;
        AddHandler(PointerWheelChangedEvent, async (_, e) =>
        {
            if (e.Handled || DataContext is not GalleryViewModel vm || Math.Abs(e.Delta.X) <= Math.Abs(e.Delta.Y) || e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                return;
            }

            e.Handled = true;
            var now = DateTime.UtcNow;
            if ((now - last).TotalMilliseconds > 350)
            {
                swipe = 0;
                spent = false;
            }

            last = now;
            swipe += e.Delta.X;
            if (spent || Math.Abs(swipe) < SwipeThreshold)
            {
                return;
            }

            spent = true;
            await (swipe > 0 ? vm.BackCommand : vm.ForwardCommand).ExecuteAsync(null);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        // Mouse back / forward buttons: folder back / forward.
        AddHandler(PointerPressedEvent, async (_, e) =>
        {
            var kind = e.GetCurrentPoint(this).Properties.PointerUpdateKind;
            if (DataContext is GalleryViewModel vm && kind is PointerUpdateKind.XButton1Pressed or PointerUpdateKind.XButton2Pressed)
            {
                e.Handled = true;
                await (kind == PointerUpdateKind.XButton1Pressed ? vm.BackCommand : vm.ForwardCommand).ExecuteAsync(null);
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        KeyDown += async (_, e) =>
        {
            if (e.Key == Key.F2 && DataContext is GalleryViewModel vm)
            {
                e.Handled = true;
                await vm.RenameCommand.ExecuteAsync(null);
            }
        };
        // A click on an empty spot (gaps between the tiles, free toolbar area) clears the selection.
        AddHandler(PointerPressedEvent, OnEmptyPressed, RoutingStrategies.Bubble, handledEventsToo: true);
        // Narrow window: icons only in the selection bar.
        SelectionBar.SizeChanged += (_, _) => FitSelectionBar();
        SelectionButtons.SizeChanged += (_, _) => FitSelectionBar();
    }

    private double _fullBarWidth;

    private void FitSelectionBar()
    {
        var compact = SelectionBar.Classes.Contains("compact");
        if (!compact)
        {
            _fullBarWidth = SelectionButtons.DesiredSize.Width;
        }

        var room = SelectionBar.Bounds.Width - 24 - 180; // padding and the count pill
        var want = _fullBarWidth > room;
        if (want != compact && SelectionBar.Bounds.Width > 0)
        {
            SelectionBar.Classes.Set("compact", want);
        }
    }

    private static readonly Type[] Interactive = [typeof(Button), typeof(ToggleButton), typeof(TextBox), typeof(ComboBox), typeof(Slider), typeof(ScrollBar), typeof(Thumb)];

    private void OnEmptyPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not GalleryViewModel { HasSelection: true } vm || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed ||
            e.Source is not Visual source)
        {
            return;
        }

        foreach (var v in source.GetSelfAndVisualAncestors())
        {
            if (v is Border { Classes: var c } && (c.Contains("tile") || c.Contains("bottompanel")) || Interactive.Any(t => t.IsInstanceOfType(v)))
            {
                return;
            }
        }

        vm.SelectNoneCommand.Execute(null);
    }

    private MainViewModel? Main => TopLevel.GetTopLevel(this)?.DataContext as MainViewModel;

    /// <summary>Search stays in the middle; it gets narrower (or hides) when the tools left and right need the room.</summary>
    private void FitSearch()
    {
        if (SearchBox.Parent is not Control bar || bar.Bounds.Width <= 0)
        {
            return;
        }

        var side = Math.Max(LeftTools.DesiredSize.Width, RightTools.DesiredSize.Width);
        var room = bar.Bounds.Width - 2 * side - 24;
        var width = Math.Min(280, room);
        if (Math.Abs(SearchBox.Width - width) > 0.5 && width >= 120)
        {
            SearchBox.Width = width;
        }

        if (SearchBox.IsVisible != width >= 120)
        {
            SearchBox.IsVisible = width >= 120;
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is GalleryViewModel vm)
        {
            vm.ScrollRequested += row => Dispatcher.UIThread.Post(() =>
            {
                if (row >= 0 && row < vm.Rows.Count)
                {
                    RowsList.ScrollIntoView(row);
                }
            }, DispatcherPriority.Background);
            vm.SetWidth(RowsList.Bounds.Width);
            // The first layout may not have run yet (width 0): apply the saved tile size once the list is measured.
            Dispatcher.UIThread.Post(() => vm.SetWidth(RowsList.Bounds.Width, force: true), DispatcherPriority.Loaded);
        }
    }

    private void OnTileEntered(object? sender, PointerEventArgs e)
    {
        if (sender is Control { Tag: GalleryItem item })
        {
            item.RequestInfo();
        }
    }

    private void OnTilePressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control { Tag: GalleryItem item } tile || DataContext is not GalleryViewModel vm)
        {
            return;
        }

        var point = e.GetCurrentPoint(this).Properties;
        if (point.IsRightButtonPressed)
        {
            // Right-click: a picture outside the selection becomes the selection (like Explorer), then the menu.
            if (item.IsImage && !item.IsSelected)
            {
                vm.Click(item, false, false);
            }

            ShowTileMenu(item, tile);
            e.Handled = true;
            return;
        }

        if (!point.IsLeftButtonPressed)
        {
            return;
        }

        // The round check mark toggles the picture without touching the others.
        var onCheck = e.Source is Visual s && s.GetSelfAndVisualAncestors().OfType<Border>().Any(b => b.Classes.Contains("selcheck"));
        if (onCheck)
        {
            vm.Click(item, true, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            e.Handled = true;
            Focus();
            return;
        }

        vm.Click(item, e.KeyModifiers.HasFlag(KeyModifiers.Control), e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        _pressPoint = e.GetPosition(this);
        _pressItem = item;
        Focus();
    }

    private static MenuItem Entry(string key, string icon, Action action, string? gesture = null, bool enabled = true)
    {
        var item = new MenuItem { Header = Loc.T(key), IsEnabled = enabled };
        if (Application.Current!.TryFindResource(icon, out var g) && g is Geometry geometry)
        {
            item.Icon = new PathIcon { Data = geometry };
        }

        if (gesture is not null)
        {
            item.InputGesture = KeyGesture.Parse(gesture);
        }

        item.Click += (_, _) => action();
        return item;
    }

    /// <summary>Context menu of a tile: the selection bar's actions plus slideshow; folders get open, slideshow, convert all.</summary>
    private void ShowTileMenu(GalleryItem item, Control anchor)
    {
        if (DataContext is not GalleryViewModel vm || Main is not { } main)
        {
            return;
        }

        var menu = new ContextMenu();
        if (item.IsFolder)
        {
            var folder = item.Path;
            menu.Items.Add(Entry("MenuOpen", "IconFolderOpenOutline", () => vm.OpenAsync(item).Forget("gallery open")));
            menu.Items.Add(new Separator());
            menu.Items.Add(Entry("GalSlideshowFolder", "IconSlideshow", () => main.StartSlideshow([folder])));
            menu.Items.Add(Entry("GalSlideshowVideo", "IconMovieOpenOutline", () => main.CreateSlideshowVideo([folder])));
            menu.Items.Add(Entry("GalConvertFolder", "IconSwapHorizontal", () => ConvertFolder(folder)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Entry("MenuShowInExplorer", "IconFolderSearchOutline", () => OpenInExplorer(folder, select: false)));
        }
        else
        {
            var selected = vm.SelectedPaths();
            var single = selected.Count == 1;
            menu.Items.Add(Entry("MenuOpen", "IconFileImageOutline", () => vm.OpenAsync(item).Forget("gallery open")));
            menu.Items.Add(Entry("GalBtnEdit", "IconImageEditOutline", () => main.EditSelectedCommand.ExecuteAsync(null).Forget("gallery edit"), enabled: single));
            menu.Items.Add(single
                ? Entry("GalSlideshowFromHere", "IconSlideshow", () => main.StartSlideshow(vm.AllImagePaths(), vm.AllImagePaths().ToList().IndexOf(item.Path)), "F5")
                : Entry("GalSlideshowSelection", "IconSlideshow", () => main.StartSlideshow(selected), "F5"));
            menu.Items.Add(Entry("GalSlideshowVideo", "IconMovieOpenOutline", () => main.CreateSlideshowVideo(single ? vm.AllImagePaths() : selected)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Entry("BtnRename", "IconRenameOutline", () => vm.RenameCommand.ExecuteAsync(null).Forget("gallery rename"), "F2", single));
            menu.Items.Add(Entry("BtnConvert", "IconSwapHorizontal", () => main.ConvertCommand.Execute(null)));
            menu.Items.Add(Entry("GalBtnPaste", "IconContentPaste", () => main.BatchCommand.Execute(null)));
            menu.Items.Add(Entry("BtnCollage", "IconCollage", () => main.CollageCommand.Execute(null)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Entry("BtnCopyTo", "IconFolderPlusOutline", () => main.CopyToCommand.ExecuteAsync(null).Forget("gallery copy")));
            menu.Items.Add(Entry("BtnMoveTo", "IconFolderMoveOutline", () => main.MoveToCommand.ExecuteAsync(null).Forget("gallery move")));
            menu.Items.Add(Entry("MenuCopyPath", "IconLinkVariant", () => CopyPaths(selected)));
            menu.Items.Add(Entry("MenuShowInExplorer", "IconFolderSearchOutline", () => OpenInExplorer(item.Path, select: true)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Entry("BtnDelete", "IconDeleteOutline", () => main.DeleteCommand.ExecuteAsync(null).Forget("gallery delete"), "Delete"));
        }

        menu.Open(anchor);
    }

    private void ConvertFolder(string folder)
    {
        var files = PICTUREit.Core.Slideshow.SlideshowSources.FromFolder(folder, false);
        if (files.Count == 0)
        {
            Main?.ShowToast(Loc.T("SlideNoPictures"), true);
            return;
        }

        ConvertWindow.Show(new PICTUREit.Core.Cli.CommandLine(PICTUREit.Core.Cli.CliAction.ConvertDialog, files), TopLevel.GetTopLevel(this) as Window);
    }

    private async void CopyPaths(IReadOnlyList<string> paths)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard && paths.Count > 0)
        {
            await clipboard.SetTextAsync(string.Join(Environment.NewLine, paths));
            Main?.ShowToast(Loc.T("ToastCopiedPath"));
        }
    }

    private static void OpenInExplorer(string path, bool select)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        if (select)
        {
            PICTUREit.Platform.Windows.Shell.ShellActions.ShowInExplorer(path);
        }
        else
        {
            PICTUREit.Platform.Windows.Shell.ShellActions.OpenFolder(path);
        }
    }

    /// <summary>Dragging tiles out of the window hands the files to Explorer, mail, chat apps …</summary>
    private async void OnTileMoved(object? sender, PointerEventArgs e)
    {
        if (_pressPoint is not { } start || _pressItem is not { IsImage: true } || DataContext is not GalleryViewModel vm ||
            !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var delta = e.GetPosition(this) - start;
        if (Math.Abs(delta.X) < 8 && Math.Abs(delta.Y) < 8)
        {
            return;
        }

        _pressPoint = null;
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage is null)
        {
            return;
        }

        var files = new List<IStorageItem>();
        foreach (var path in vm.SelectedPaths())
        {
            if (await storage.TryGetFileFromPathAsync(path) is { } file)
            {
                files.Add(file);
            }
        }

        if (files.Count == 0)
        {
            return;
        }

        var data = new DataObject();
        data.Set(DataFormats.Files, files);
        await DragDrop.DoDragDrop(e, data, DragDropEffects.Copy | DragDropEffects.Move);
    }

    private async void OnTileDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { Tag: GalleryItem item } && DataContext is GalleryViewModel vm)
        {
            e.Handled = true;
            await vm.OpenAsync(item);
        }
    }
}
