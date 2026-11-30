using PICTUREit.Core.Diagnostics;
using PICTUREit.Core.Editing;
using PICTUREit.App.Localization;
using Avalonia.Media;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using PICTUREit.App.ViewModels;

namespace PICTUREit.App.Views;

public partial class EditView : UserControl
{
    public EditView()
    {
        InitializeComponent();

        // Double-click on a slider resets it to 0.
        AddHandler(DoubleTappedEvent, (_, e) =>
        {
            if (DataContext is not EditViewModel vm)
            {
                return;
            }

            var slider = (e.Source as Control)?.FindAncestorOfType<Slider>(includeSelf: true);
            if (slider?.Tag is string name)
            {
                if (name == nameof(EditViewModel.Straighten))
                {
                    vm.Straighten = 0;
                }
                else
                {
                    vm.ResetSliderCommand.Execute(name);
                }

                e.Handled = true;
            }
        }, RoutingStrategies.Bubble, handledEventsToo: true);

        // Effects tab: iris / tilt-shift focus area with handles.
        FocusArea.FocusChanged += (x, y, size, feather, angle, aspect) =>
            (DataContext as EditViewModel)?.SetFocusGeometry(x, y, size, feather, angle, aspect);
        FocusArea.ExtraSelected += i => (DataContext as EditViewModel)?.SelectFocus(i);

        // Looks tab: placed looks (light leak, gradient, zoom …) are moved, sized and turned in the picture.
        StyleArea.FullTurn = true;
        StyleArea.FocusChanged += (x, y, size, feather, angle, aspect) =>
            (DataContext as EditViewModel)?.SetStyleGeometry(x, y, size, feather, angle, aspect);
        // Looks tab: light source of the lens flare (centre handle only).
        // Flare layers: select, move, Shift+click adds, Alt+click removes, Alt+drag duplicates, right-click menu.
        FlareArea.Selected += i => (DataContext as EditViewModel)?.SelectFlareLayer(i);
        FlareArea.Moved += (i, x, y) => (DataContext as EditViewModel)?.MoveFlare(i, x, y);
        FlareArea.AddRequested += (x, y) => (DataContext as EditViewModel)?.AddFlareAt(x, y);
        FlareArea.DeleteRequested += i => (DataContext as EditViewModel)?.DeleteFlareAt(i);
        FlareArea.DuplicateRequested += i =>
        {
            if (DataContext is not EditViewModel dvm || !dvm.CanAddFlare)
            {
                return -1;
            }

            dvm.DuplicateFlare(i);
            return dvm.SelectedFlare;
        };
        FlareArea.MenuRequested += ShowFlareMenu;
        // Layer rows: Alt+click on the eye shows only this layer; dragging a row changes the order.
        AddHandler(PointerPressedEvent, OnFlareRowPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnFlareRowMoved, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, (_, _) => _rowDrag = null, RoutingStrategies.Tunnel);
        AxisArea.PointOnly = true;
        AxisArea.ClickAnywhere = false;
        AxisArea.FocusChanged += (x, y, _, _, _, _) => (DataContext as EditViewModel)?.SetFlareAxis(x, y);

        // Effects tab: lens focus of aberration and vignette (own handles).
        LensArea.FocusChanged += (x, y, size, feather, angle, aspect) =>
            (DataContext as EditViewModel)?.SetLensGeometry(x, y, size, feather, angle, aspect);
        LayoutUpdated += (_, _) => UpdateFocusMarker();

        // Redact tab: draw, select, move and resize areas.
        MaskArea.View = Canvas;
        MaskArea.ItemCreated += item => (DataContext as EditViewModel)?.AddMaskItem(item);
        MaskArea.GradientChanged += (a, b) => (DataContext as EditViewModel)?.SetGradient(a, b);
        PaintArea.View = Canvas;
        PaintArea.ItemCreated += item => (DataContext as EditViewModel)?.AddPaintItem(item);
        RedactArea.View = Canvas;
        RedactArea.Created += r => (DataContext as EditViewModel)?.AddRedaction(r);
        RedactArea.Changed += (i, r) => (DataContext as EditViewModel)?.MoveRedaction(i, r);
        RedactArea.ContextRequested += ShowRedactMenu;

        // Hold the compare button (or press-and-hold the backslash key) to see the original.
        CompareButton.AddHandler(PointerPressedEvent, (_, _) => SetCompare(true), RoutingStrategies.Tunnel);
        CompareButton.AddHandler(PointerReleasedEvent, (_, _) => SetCompare(false), RoutingStrategies.Tunnel);
        CompareButton.AddHandler(PointerCaptureLostEvent, (_, _) => SetCompare(false), RoutingStrategies.Tunnel);
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.OemBackslash || e.Key == Key.OemPipe)
            {
                SetCompare(true);
                return;
            }

            // Crop: arrow keys move the image under the frame (Shift = 10 px).
            if (DataContext is EditViewModel { IsCropTab: true } && e.Source is not TextBox && e.Source is not NumericUpDown)
            {
                var step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1;
                (double dx, double dy) = e.Key switch
                {
                    Key.Left => (-step, 0),
                    Key.Right => (step, 0),
                    Key.Up => (0, -step),
                    Key.Down => (0, step),
                    _ => (0, 0)
                };
                if (dx != 0 || dy != 0)
                {
                    Overlay.Nudge(dx, dy);
                    e.Handled = true;
                }
            }
        };

        // Crop: the overlay moves/zooms the canvas so the frame stays fixed (Photoshop style).
        Overlay.View = Canvas;
        DataContextChanged += (_, _) => AttachCropMode();
        AttachCropMode();
        KeyUp += (_, e) =>
        {
            if (e.Key == Key.OemBackslash || e.Key == Key.OemPipe)
            {
                SetCompare(false);
            }
        };
    }

    private EditViewModel? _attached;

    private void AttachCropMode()
    {
        if (_attached is not null)
        {
            _attached.PropertyChanged -= OnVmPropertyChanged;
        }

        _attached = DataContext as EditViewModel;
        if (_attached is not null)
        {
            _attached.PropertyChanged += OnVmPropertyChanged;
        }

        UpdateCropMode();
    }

    private void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        UpdateFocusMarker();
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(EditViewModel.IsCropTab))
        {
            UpdateCropMode();
        }
        else if (e.PropertyName == nameof(EditViewModel.CropRect) && Canvas.AllowFreePan)
        {
            // Reset, aspect ratio or typed values may put the frame outside the moved view: show everything again.
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                var frame = Overlay.Frame;
                var view = new Avalonia.Rect(Canvas.Bounds.Size);
                if (frame.Width > 0 && !view.Inflate(1).Contains(frame))
                {
                    Canvas.Fit();
                }
            });
        }
    }

    /// <summary>Free panning only while cropping; leaving the crop tab shows the whole result again.</summary>
    private void UpdateCropMode()
    {
        var crop = _attached?.IsCropTab == true;
        if (Canvas.AllowFreePan != crop)
        {
            Canvas.AllowFreePan = crop;
            Canvas.Fit();
        }
    }

    private void UpdateFocusMarker()
    {
        RedactArea.IsVisible = DataContext is EditViewModel { IsRedactTab: true, ShowOriginal: false };
        MaskArea.IsVisible = DataContext is EditViewModel { IsMaskTab: true, ShowOriginal: false };

        PaintArea.IsVisible = DataContext is EditViewModel { IsPaintTab: true, ShowOriginal: false };
        if (DataContext is EditViewModel { IsExtendedLooks: true, IsFilterTab: true, ShowOriginal: false } svm && svm.State.Style.Geometry is { } geo
            && Canvas.ImageRect is { Width: > 0 } srect)
        {
            StyleArea.IsVisible = true;
            StyleArea.Update(srect, geo);
        }
        else
        {
            StyleArea.IsVisible = false;
        }

        if (DataContext is EditViewModel { ShowSplit: true, CanSplit: true, ShowOriginal: false } svm2 && svm2.SplitOriginal is { } before
            && Canvas.ImageRect is { Width: > 0 } splitRect)
        {
            SplitArea.IsVisible = true;
            SplitArea.BeforeText = Loc.T("SplitBefore");
            SplitArea.AfterText = Loc.T("SplitAfter");
            SplitArea.Update(splitRect, before);
        }
        else
        {
            SplitArea.IsVisible = false;
        }

        if (DataContext is EditViewModel { IsFlareLooks: true, ShowOriginal: false } fvm && Canvas.ImageRect is { Width: > 0 } frect)
        {
            FlareArea.IsVisible = true;
            FlareArea.Update(frect, fvm.FlareSpots);
        }
        else
        {
            FlareArea.IsVisible = false;
        }

        if (DataContext is EditViewModel { IsFlareLooks: true, HasFlare: true, ShowOriginal: false } avm && avm.SelFlare.UseAxis && Canvas.ImageRect is { Width: > 0 } arect)
        {
            AxisArea.IsVisible = true;
            AxisArea.Update(arect, PICTUREit.Core.Editing.Effects.None with
            {
                BlurMode = PICTUREit.Core.Editing.BlurMode.Iris, FocusX = avm.SelFlare.AxisX, FocusY = avm.SelFlare.AxisY, FocusSize = 0.03, FocusFeather = 0
            });
        }
        else
        {
            AxisArea.IsVisible = false;
        }

        if (DataContext is EditViewModel { ShowsLensFocus: true, ShowOriginal: false } lvm && Canvas.ImageRect is { Width: > 0 } lrect)
        {
            // Lens focus drawn as an ellipse (centre, size, softness, angle, height).
            LensArea.IsVisible = true;
            FocusArea.IsVisible = false;
            LensArea.Update(lrect, PICTUREit.Core.Editing.Effects.None.WithFocus(lvm.State.Fx.LensFocus) with { BlurMode = PICTUREit.Core.Editing.BlurMode.Spin });
            return;
        }

        LensArea.IsVisible = false;
        if (DataContext is not EditViewModel vm || !vm.IsEffectsTab || !vm.HasFocusArea || vm.ShowOriginal || Canvas.ImageRect is not { Width: > 0 } rect)
        {
            FocusArea.IsVisible = false;
            return;
        }

        FocusArea.IsVisible = true;
        FocusArea.PointOnly = false;
        FocusArea.Update(rect, vm.State.Fx);
    }

    private void SetCompare(bool on)
    {
        if (DataContext is not EditViewModel vm || vm.ShowOriginal == on)
        {
            return;
        }

        vm.ShowOriginal = on;
    }

    private void OnStylePressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { Tag: StyleItem item } && DataContext is EditViewModel vm && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            vm.SelectStyle(item);
        }
    }

    private (int Index, Point Start)? _rowDrag;

    private static FlareLayer? RowOf(object? source) =>
        (source as Visual)?.GetSelfAndVisualAncestors().OfType<Border>().Select(b => b.Tag).OfType<FlareLayer>().FirstOrDefault();

    private void OnFlareRowPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not EditViewModel vm || RowOf(e.Source) is not { } layer || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Alt) && e.Source is Visual s && s.GetSelfAndVisualAncestors().OfType<ToggleButton>().Any(t => t.Classes.Contains("flareeye")))
        {
            vm.IsolateFlare(layer.Index);
            e.Handled = true;
            return;
        }

        _rowDrag = (layer.Index, e.GetPosition(FlareLayerList));
    }

    private void OnFlareRowMoved(object? sender, PointerEventArgs e)
    {
        if (_rowDrag is not { } drag || DataContext is not EditViewModel vm || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var p = e.GetPosition(FlareLayerList);
        if (Math.Abs(p.Y - drag.Start.Y) < 8)
        {
            return;
        }

        // Row under the pointer; rows are listed topmost first.
        for (var row = 0; row < vm.FlareLayers.Count; row++)
        {
            if (FlareLayerList.ContainerFromIndex(row) is { } c && p.Y >= c.Bounds.Top && p.Y < c.Bounds.Bottom + 4)
            {
                var target = vm.FlareLayers.Count - 1 - row;
                if (target != drag.Index)
                {
                    vm.MoveFlareTo(drag.Index, target);
                    _rowDrag = (target, p);
                }

                break;
            }
        }
    }

    private void OnFlareRowDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { Tag: FlareLayer layer } && DataContext is EditViewModel vm)
        {
            vm.RenameFlare(layer.Index).Forget("RenameFlare");
        }
    }

    private void OnFlarePressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { Tag: FlareItem item } && DataContext is EditViewModel vm && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            vm.SelectFlare(item);
        }
    }

    private void OnRecipePressed(object? sender, PointerPressedEventArgs e)
    {
        // The heart button handles its own click.
        var onButton = e.Source is Visual source && (source is Button || source.FindAncestorOfType<Button>() is not null);
        if (!onButton && sender is Control { Tag: RecipeItem item } && DataContext is EditViewModel vm && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            vm.ApplyRecipe(item);
        }
    }

    private void OnFilterPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { Tag: FilterItem item } && DataContext is EditViewModel vm && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            vm.SelectedFilter = item;
        }
    }

    private static MenuItem MenuEntry(string key, string icon, Action action, string? gesture = null)
    {
        var item = new MenuItem { Header = Loc.T(key) };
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

    /// <summary>Right-click on a flare light: duplicate, visibility, brightest point, order, rename, delete.</summary>
    private void ShowFlareMenu(int index)
    {
        if (DataContext is not EditViewModel vm || index < 0 || index >= vm.State.FlareLayers.Length)
        {
            return;
        }

        var f = vm.State.FlareLayers[index];
        var menu = new ContextMenu();
        menu.Items.Add(MenuEntry("FlareDuplicate", "IconContentCopy", () => vm.DuplicateFlare(index), "Ctrl+J"));
        menu.Items.Add(f.Visible
            ? MenuEntry("FlareHide", "IconEyeOffOutline", () => vm.SetFlareVisible(index, false), "H")
            : MenuEntry("FlareShow", "IconEyeOutline", () => vm.SetFlareVisible(index, true), "H"));
        menu.Items.Add(MenuEntry("FlareBrightest", "IconCrosshairsGps", () => vm.PlaceFlareOnBrightestCommand.Execute(null)));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuEntry("RedactToFront", "IconArrowUp", () => vm.MoveFlareOrder(index, 1), "Ctrl+OemCloseBrackets"));
        menu.Items.Add(MenuEntry("RedactToBack", "IconArrowDown", () => vm.MoveFlareOrder(index, -1), "Ctrl+OemOpenBrackets"));
        menu.Items.Add(MenuEntry("BtnRename", "IconPencilOutline", () => vm.RenameFlare(index).Forget("RenameFlare")));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuEntry("BtnDelete", "IconDeleteOutline", () => vm.DeleteFlareAt(index), "Delete"));
        menu.Open(FlareArea);
    }

    /// <summary>Right-click on a redact area: transform, method, shape, order, visibility, delete.</summary>
    private void ShowRedactMenu(int index)
    {
        if (DataContext is not EditViewModel vm || index < 0 || index >= vm.State.Redactions.Length)
        {
            return;
        }

        var r = vm.State.Redactions[index];
        MenuItem Item(string key, string icon, Action action, bool check = false)
        {
            var item = new MenuItem { Header = Loc.T(key) };
            if (Application.Current!.TryFindResource(icon, out var g) && g is Geometry geometry)
            {
                item.Icon = new PathIcon { Data = geometry };
            }

            if (check)
            {
                item.Classes.Add("checked");
                item.FontWeight = FontWeight.SemiBold;
            }

            item.Click += (_, _) => action();
            return item;
        }

        var method = new MenuItem { Header = Loc.T("RedactMethod") };
        method.Items.Add(Item("RedactBlur", "IconBlur", () => vm.SetRedactionMode(index, RedactionMode.Blur), r.Mode == RedactionMode.Blur));
        method.Items.Add(Item("RedactPixelate", "IconDotsGrid", () => vm.SetRedactionMode(index, RedactionMode.Pixelate), r.Mode == RedactionMode.Pixelate));
        method.Items.Add(Item("RedactFill", "IconFormatColorFill", () => vm.SetRedactionMode(index, RedactionMode.Fill), r.Mode == RedactionMode.Fill));
        var shape = new MenuItem { Header = Loc.T("RedactShape") };
        shape.Items.Add(Item("RedactRect", "IconRectangleOutline", () => vm.SetRedactionShape(index, RedactionShape.Rectangle), r.Shape == RedactionShape.Rectangle));
        shape.Items.Add(Item("RedactEllipse", "IconEllipseOutline", () => vm.SetRedactionShape(index, RedactionShape.Ellipse), r.Shape == RedactionShape.Ellipse));

        var menu = new ContextMenu();
        menu.Items.Add(r.IsQuad
            ? Item("RedactToRect", "IconRectangleOutline", () => vm.SetRedactionPerspective(index, false))
            : Item("RedactMakePerspective", "IconShape", () => vm.SetRedactionPerspective(index, true)));
        menu.Items.Add(Item("RedactDuplicate", "IconContentCopy", () => vm.DuplicateRedaction(index)));
        menu.Items.Add(new Separator());
        menu.Items.Add(method);
        menu.Items.Add(shape);
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("RedactToFront", "IconArrowUp", () => vm.MoveRedactionOrder(index, 1)));
        menu.Items.Add(Item("RedactToBack", "IconArrowDown", () => vm.MoveRedactionOrder(index, -1)));
        menu.Items.Add(r.Hidden
            ? Item("RedactShow", "IconEyeOutline", () => vm.SetRedactionHidden(index, false))
            : Item("RedactHide", "IconEyeOffOutline", () => vm.SetRedactionHidden(index, true)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("BtnDelete", "IconDeleteOutline", () => vm.DeleteRedactionAt(index)));
        menu.Open(RedactArea);
    }
}
