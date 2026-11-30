using Avalonia;
using PICTUREit.Core.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PICTUREit.App.Services;
using PICTUREit.App.ViewModels;
using PICTUREit.Core.Settings;

namespace PICTUREit.App.Views;

public partial class MainWindow : Window, IViewHost
{
    private WindowState _stateBeforeFullScreen = WindowState.Normal;
    private bool _updatingSlider;

    public MainWindow()
    {
        InitializeComponent();
        ThemeService.Track(this);

        // No fixed pixel size: the restored size follows the screen (80 % of the work area) unless the user resized it.
        var s = AppServices.Settings;
        var screen = Screens.Primary;
        var work = screen is null ? new Size(1280, 800) : screen.WorkingArea.Size.ToSize(screen.Scaling);
        Width = s.WindowWidth > 0 ? Math.Min(s.WindowWidth, work.Width) : Math.Round(work.Width * 0.8);
        Height = s.WindowHeight > 0 ? Math.Min(s.WindowHeight, work.Height) : Math.Round(work.Height * 0.8);
        if (s.WindowMaximized)
        {
            WindowState = WindowState.Maximized;
        }

        // Maximized windows with an extended client area reach a few pixels beyond the screen: keep the bars inside.
        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty || e.Property == OffScreenMarginProperty)
            {
                UpdateOffScreenMargin();
            }
        };
        LayoutUpdated += (_, _) => UpdateCenterWidth();

        Canvas.PointerMoved += (_, e) =>
        {
            if (ViewModel is { ShowAnalysis: true } vm && Canvas.ImageRect is { Width: > 0, Height: > 0 } rect)
            {
                var p = e.GetPosition(Canvas);
                vm.Analysis.Inspect((p.X - rect.X) / rect.Width, (p.Y - rect.Y) / rect.Height);
            }
        };
        Canvas.PointerExited += (_, _) => ViewModel?.Analysis.Inspect(-1, -1);

        ApplySettings();
        AppServices.SettingsChanged += ApplySettings;

        Canvas.NavigateRequested += delta => _ = ViewModel?.NavigateAsync(delta);
        Canvas.PropertyChanged += (_, e) =>
        {
            if (e.Property == Controls.ImageCanvas.ZoomProperty && ViewModel is { } vm)
            {
                _updatingSlider = true;
                vm.OnZoomChanged(Canvas.Zoom);
                _updatingSlider = false;
            }
        };
        // Wheel over the zoom slider zooms in and out.
        ZoomSlider.PointerWheelChanged += (_, e) =>
        {
            if (e.Delta.Y > 0)
            {
                ZoomIn();
            }
            else if (e.Delta.Y < 0)
            {
                ZoomOut();
            }

            e.Handled = true;
        };
        ZoomSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property == Slider.ValueProperty && !_updatingSlider && ZoomSlider.IsPointerOver)
            {
                Canvas.ZoomTo(ZoomSlider.Value / 100);
            }
        };
        Filmstrip.SelectionChanged += (_, _) =>
        {
            if (ViewModel is { } vm && Filmstrip.SelectedIndex >= 0 && Filmstrip.SelectedIndex != vm.CurrentIndex)
            {
                vm.GoToAsync(Filmstrip.SelectedIndex).Forget("vm.GoToAsync");
            }
        };

        AddHandler(DragDrop.DropEvent, OnDrop);
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = e.Data.Contains(DataFormats.Files) ? DragDropEffects.Copy : DragDropEffects.None);
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        // Tunnel: the list's own scroll viewer would take the wheel first (vertical, which it cannot scroll).
        Filmstrip.AddHandler(PointerWheelChangedEvent, OnFilmWheel, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnMouseSideButton, RoutingStrategies.Tunnel);
        // Gallery: a click on an empty part of the top bar (window caption) clears the selection; dragging still moves the window.
        if (OperatingSystem.IsWindows())
        {
            Win32Properties.AddWndProcHookCallback(this, (IntPtr _, uint msg, IntPtr wParam, IntPtr _, ref bool _) =>
            {
                const uint nclButtonDown = 0x00A1;
                const int caption = 2;
                if (msg == nclButtonDown && wParam.ToInt64() == caption && ViewModel is { IsGallery: true } gvm)
                {
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => gvm.Gallery.SelectNoneCommand.Execute(null));
                }

                return IntPtr.Zero;
            });
        }
        Closing += (_, _) => SaveWindow();
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    /// <summary>
    /// The wheel scrolls the filmstrip sideways: wheel up/down and two fingers sideways or up/down on the touchpad. A wheel
    /// notch moves about one thumbnail, a touchpad follows the fingers.
    /// </summary>
    private void OnFilmWheel(object? sender, PointerWheelEventArgs e)
    {
        if (Filmstrip.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is not { } sv)
        {
            return;
        }

        // Touchpad: fingers to the left (Delta.X < 0) move the strip on to the right, like any sideways list.
        var delta = Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y) ? e.Delta.X : e.Delta.Y;
        var max = Math.Max(0, sv.Extent.Width - sv.Viewport.Width);
        sv.Offset = sv.Offset.WithX(Math.Clamp(sv.Offset.X - delta * 96, 0, max));
        e.Handled = true;
    }

    /// <summary>Mouse back / forward buttons in the viewer: previous / next image (the gallery handles its own folders).</summary>
    private async void OnMouseSideButton(object? sender, PointerPressedEventArgs e)
    {
        var kind = e.GetCurrentPoint(this).Properties.PointerUpdateKind;
        if (kind is not (PointerUpdateKind.XButton1Pressed or PointerUpdateKind.XButton2Pressed) || ViewModel is not { } vm || vm.IsGallery)
        {
            return;
        }

        if (vm.IsViewer)
        {
            e.Handled = true;
            await (kind == PointerUpdateKind.XButton1Pressed ? vm.PreviousCommand : vm.NextCommand).ExecuteAsync(null);
        }
    }

    private void UpdateOffScreenMargin()
    {
        Root.Margin = WindowState == WindowState.Maximized ? OffScreenMargin : default;
    }

    /// <summary>The centred title may use the space between the left and right bars (symmetrical, so it stays centred).</summary>
    private void UpdateCenterWidth()
    {
        if (CenterArea.Parent is not Control parent)
        {
            return;
        }

        var width = parent.Bounds.Width;
        var left = LeftBar.Bounds.Right + 6;
        var right = width - RightBar.Bounds.X;
        var max = Math.Max(0, width - 2 * Math.Max(left, right) - 24);
        if (Math.Abs(CenterArea.MaxWidth - max) > 0.5)
        {
            CenterArea.MaxWidth = max;
        }

        // Edit tabs: compact (smaller text and padding) when the full tabs would not fit – they stay centred instead of overflowing.
        if (EditTabs.IsVisible)
        {
            var need = EditTabs.Children.Sum(c => c.DesiredSize.Width) + EditTabs.Spacing * (EditTabs.Children.Count - 1);
            if (!EditTabs.Classes.Contains("compact"))
            {
                _editTabsFull = need;
            }

            var compact = _editTabsFull > max;
            if (compact != EditTabs.Classes.Contains("compact"))
            {
                EditTabs.Classes.Set("compact", compact);
            }
        }
    }

    private double _editTabsFull;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (ViewModel is { } vm)
        {
            vm.Host = this;
            vm.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(MainViewModel.CurrentIndex) && vm.CurrentIndex >= 0 && vm.ShowFilmstrip)
                {
                    Dispatcher.UIThread.Post(() => Filmstrip.ScrollIntoView(vm.CurrentIndex), DispatcherPriority.Background);
                }
                else if (args.PropertyName is nameof(MainViewModel.ShowInfo) or nameof(MainViewModel.ShowFilmstrip) or nameof(MainViewModel.Mode))
                {
                    Canvas.Refresh();
                }
            };
        }
    }

    private void ApplySettings()
    {
        var s = AppServices.Settings;
        Canvas.CheckerSize = s.CheckerSize;
        Canvas.PixelatedThreshold = s.PixelatedZoomThreshold;
        Canvas.EnlargeSmall = s.EnlargeSmallImages;
        Canvas.WheelZooms = s.MouseWheel == WheelModes.Zoom;
    }

    private void SaveWindow()
    {
        var s = AppServices.Settings;
        s.WindowMaximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Normal)
        {
            s.WindowWidth = Bounds.Width;
            s.WindowHeight = Bounds.Height;
        }

        AppServices.SaveSettings();
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        var item = e.Data.GetFiles()?.FirstOrDefault();
        if (item?.TryGetLocalPath() is { } path && ViewModel is { } vm && vm.Mode != AppMode.Edit)
        {
            await vm.OpenPathAsync(path);
        }
    }

    // ------------------------------------------------------------------------------------------------ keyboard

    /// <summary>Click beside the keyboard overview closes it.</summary>
    private void OnShortcutsBackdrop(object? sender, PointerPressedEventArgs e)
    {
        if (ReferenceEquals(e.Source, sender) && ViewModel is { } vm)
        {
            vm.ShowShortcuts = false;
        }
    }

    private async void OnKey(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        var typing = e.Source is TextBox || FocusManager?.GetFocusedElement() is TextBox or NumericUpDown;

        // Gallery: Alt+← / Alt+→ = folder back / forward like in Explorer (wherever the focus is).
        if (!typing && vm.IsGallery && e.KeyModifiers == KeyModifiers.Alt && e.Key is Key.Left or Key.Right)
        {
            e.Handled = true;
            await (e.Key == Key.Left ? vm.Gallery.BackCommand : vm.Gallery.ForwardCommand).ExecuteAsync(null);
            return;
        }

        // Shortcuts that work everywhere.
        switch (e.Key)
        {
            case Key.Escape:
                await vm.EscapeAsync();
                e.Handled = true;
                return;
            case Key.F11:
                vm.ToggleFullScreenCommand.Execute(null);
                e.Handled = true;
                return;
            case Key.F1:
                vm.ToggleShortcutsCommand.Execute(null);
                e.Handled = true;
                return;
            case Key.F5 when vm.Mode is AppMode.Viewer or AppMode.Gallery:
                vm.StartSlideshowCommand.Execute(null);
                e.Handled = true;
                return;
            case Key.OemComma when ctrl:
                await vm.OpenSettingsCommand.ExecuteAsync(null);
                e.Handled = true;
                return;
        }

        if (vm.Mode == AppMode.Edit && vm.Edit is { } edit)
        {
            if (ctrl && e.Key == Key.Z && !typing)
            {
                if (edit.UndoCommand.CanExecute(null)) edit.UndoCommand.Execute(null);
                e.Handled = true;
            }
            else if (ctrl && (e.Key == Key.Y || (shift && e.Key == Key.Z)) && !typing)
            {
                if (edit.RedoCommand.CanExecute(null)) edit.RedoCommand.Execute(null);
                e.Handled = true;
            }
            else if (ctrl && alt && e.Key == Key.C && !typing)
            {
                edit.CopySettingsCommand.Execute(null);
                e.Handled = true;
            }
            else if (ctrl && alt && e.Key == Key.V && !typing)
            {
                edit.PasteSettings();
                e.Handled = true;
            }
            else if (!ctrl && !alt && !typing && (edit.IsPaintTab || edit.IsMaskTab) && edit.HandleBrushKey(e.Key, shift))
            {
                // Brushes: O tint, [ ] size, Shift+[ ] hardness, B brush, E eraser, X swaps them.
                e.Handled = true;
            }
            else if (!typing && edit.IsFlareLooks && edit.HandleFlareKey(e.Key, ctrl, shift, alt))
            {
                e.Handled = true;
            }
            else if (ctrl && e.Key == Key.S)
            {
                await (shift ? edit.SaveCopyCommand.ExecuteAsync(null) : edit.SaveCommand.ExecuteAsync(null));
                e.Handled = true;
            }
            else if (!ctrl && !typing && (e.Key is Key.Delete or Key.Back) && edit.IsRedactTab && edit.HasSelectedRedaction)
            {
                // Redact tab: remove the selected area.
                edit.DeleteRedactionCommand.Execute(null);
                e.Handled = true;
            }

            return;
        }

        if (typing || vm.Mode == AppMode.Settings)
        {
            return;
        }

        // Tab moved the focus to a control (focus ring visible): Enter and Space press it, a slider or list keeps its arrows.
        if (!ctrl && FocusManager?.GetFocusedElement() is Control { Classes: var focusClasses } focused && focusClasses.Contains(":focus-visible") &&
            (e.Key is Key.Enter or Key.Space ||
             (focused is Slider or ComboBox && e.Key is Key.Up or Key.Down or Key.Left or Key.Right)))
        {
            return;
        }

        if (ctrl)
        {
            switch (e.Key)
            {
                case Key.O when shift:
                    await vm.OpenFolderCommand.ExecuteAsync(null);
                    break;
                case Key.O:
                    await vm.OpenCommand.ExecuteAsync(null);
                    break;
                case Key.C when shift:
                    await vm.CopyPathCommand.ExecuteAsync(null);
                    break;
                case Key.C when vm.Mode == AppMode.Viewer:
                    await vm.CopyImageCommand.ExecuteAsync(null);
                    break;
                case Key.S when vm.Mode == AppMode.Viewer && alt:
                    await vm.SaveCopyAsCommand.ExecuteAsync(null);
                    break;
                case Key.S when vm.Mode == AppMode.Viewer:
                    await vm.SaveAsCommand.ExecuteAsync(null);
                    break;
                case Key.R when vm.Mode == AppMode.Viewer:
                    await vm.ResizeCommand.ExecuteAsync(null);
                    break;
                case Key.P when vm.Mode == AppMode.Viewer:
                    vm.PrintCommand.Execute(null);
                    break;
                case Key.E when vm.Mode == AppMode.Viewer:
                    await vm.StartEditCommand.ExecuteAsync(null);
                    break;
                case Key.A when vm.Mode == AppMode.Gallery:
                    vm.Gallery.ToggleSelectAllCommand.Execute(null);
                    break;
                case Key.V when alt:
                    vm.BatchCommand.Execute(null);
                    break;
                case Key.D0 or Key.NumPad0:
                    Fit();
                    break;
                case Key.D1 or Key.NumPad1:
                    ActualSize();
                    break;
                case Key.OemPlus or Key.Add:
                    ZoomIn();
                    break;
                case Key.OemMinus or Key.Subtract:
                    ZoomOut();
                    break;
                default:
                    return;
            }

            e.Handled = true;
            return;
        }

        if (vm.Mode == AppMode.Gallery)
        {
            // Arrows / WASD move the tile frame, Shift extends the selection, Enter opens, Space selects, Backspace = back.
            var columns = vm.Gallery.Columns;
            var delta = e.Key switch
            {
                Key.Left or Key.A => -1,
                Key.Right or Key.D => 1,
                Key.Up or Key.W => -columns,
                Key.Down or Key.S => columns,
                _ => 0
            };
            if (delta != 0 && !alt)
            {
                vm.Gallery.MoveCursor(delta, shift);
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Enter && vm.Gallery.CursorItem is { } cursor)
            {
                e.Handled = true;
                await vm.Gallery.OpenAsync(cursor);
                return;
            }

            if (e.Key == Key.Space)
            {
                vm.Gallery.ToggleCursorSelection();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Back)
            {
                e.Handled = true;
                await vm.Gallery.BackCommand.ExecuteAsync(null);
                return;
            }

            if (e.Key == Key.Delete)
            {
                await vm.DeleteCommand.ExecuteAsync(null);
                e.Handled = true;
            }
            else if (e.Key == Key.G)
            {
                await vm.ToggleGalleryCommand.ExecuteAsync(null);
                e.Handled = true;
            }
            else if (e.Key == Key.C)
            {
                vm.CollageCommand.Execute(null);
                e.Handled = true;
            }

            return;
        }

        if (vm.Mode != AppMode.Viewer)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Right or Key.PageDown or Key.Space or Key.D:
                await vm.NavigateAsync(1);
                break;
            case Key.Left or Key.PageUp or Key.Back or Key.A:
                await vm.NavigateAsync(-1);
                break;
            case Key.Up or Key.W:
                ZoomIn();
                break;
            case Key.Down or Key.S:
                ZoomOut();
                break;
            case Key.Enter:
                vm.ToggleFullScreenCommand.Execute(null);
                break;
            case Key.Home:
                await vm.FirstCommand.ExecuteAsync(null);
                break;
            case Key.End:
                await vm.LastCommand.ExecuteAsync(null);
                break;
            case Key.Delete:
                await vm.DeleteCommand.ExecuteAsync(null);
                break;
            case Key.OemPlus or Key.Add:
                ZoomIn();
                break;
            case Key.OemMinus or Key.Subtract:
                ZoomOut();
                break;
            case Key.D0 or Key.NumPad0:
                Fit();
                break;
            case Key.D1 or Key.NumPad1:
                ActualSize();
                break;
            case Key.R:
                await (shift ? vm.RotateLeftCommand.ExecuteAsync(null) : vm.RotateRightCommand.ExecuteAsync(null));
                break;
            case Key.L:
                await vm.RotateLeftCommand.ExecuteAsync(null);
                break;
            case Key.E:
                await vm.StartEditCommand.ExecuteAsync(null);
                break;
            case Key.K:
                vm.ConvertCommand.Execute(null);
                break;
            case Key.C:
                vm.CollageCommand.Execute(null);
                break;
            case Key.I:
                vm.ToggleInfoCommand.Execute(null);
                break;
            case Key.F:
                vm.ToggleFilmstripCommand.Execute(null);
                break;
            case Key.G:
                await vm.ToggleGalleryCommand.ExecuteAsync(null);
                break;
            case Key.T:
                vm.ToggleCheckerboardCommand.Execute(null);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    // ------------------------------------------------------------------------------------------------ IViewHost

    Window IViewHost.Window => this;

    public IntPtr Handle => TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;

    public void Fit() => Canvas.Fit();

    public void ZoomIn() => Canvas.ZoomIn();

    public void ZoomOut() => Canvas.ZoomOut();

    public void ActualSize() => Canvas.ActualSize();

    public bool IsFullScreen => WindowState == WindowState.FullScreen;

    public void ToggleFullScreen()
    {
        if (WindowState == WindowState.FullScreen)
        {
            // Back to the extended title bar with the native frame.
            WindowState = _stateBeforeFullScreen;
            SystemDecorations = SystemDecorations.Full;
            ExtendClientAreaToDecorationsHint = true;
            ExtendClientAreaTitleBarHeightHint = 48;
            Services.ThemeService.RefreshFrames();
        }
        else
        {
            // Full screen without any native frame: otherwise Windows keeps a thin title/border strip
            // (accent colored) at the top edge above the top bar.
            _stateBeforeFullScreen = WindowState;
            ExtendClientAreaToDecorationsHint = false;
            SystemDecorations = SystemDecorations.None;
            WindowState = WindowState.FullScreen;
            if (OperatingSystem.IsWindows() && TryGetPlatformHandle()?.Handle is { } hwnd)
            {
                PICTUREit.Platform.Windows.Native.DwmTitleBar.HideBorder(hwnd);
            }
        }

        UpdateOffScreenMargin();
        Canvas.Refresh();
    }

    public void FocusCanvas() => Canvas.Focus();
}
