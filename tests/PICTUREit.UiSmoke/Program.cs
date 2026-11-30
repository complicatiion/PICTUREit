using System.Buffers.Binary;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PICTUREit.App;
using PICTUREit.App.Controls;
using PICTUREit.App.Localization;
using PICTUREit.App.Services;
using PICTUREit.App.ViewModels;
using PICTUREit.App.Views;
using PICTUREit.Core.Editing;
using SkiaSharp;

namespace PICTUREit.UiSmoke;

/// <summary>
/// Headless smoke test of the whole app. Exit code 0 = passed, 1 = failed (the reasons are printed).
/// Checks: no unhandled exception (UI thread, tasks), no error toast, nothing hangs, every step reaches its state.
/// </summary>
internal static class Program
{
    private static readonly List<string> Failures = [];
    private static int _unhandled;

    private static int Main()
    {
        var folder = Path.Combine(Path.GetTempPath(), "pictureit-uismoke-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        try
        {
            Run(folder);
        }
        catch (Exception e)
        {
            Fail("crashed: " + e);
        }
        finally
        {
            try
            {
                Directory.Delete(folder, true);
            }
            catch (IOException)
            {
            }
        }

        if (_unhandled > 0)
        {
            Fail($"{_unhandled} unhandled exception(s)");
        }

        Console.WriteLine(Failures.Count == 0 ? "PASSED" : "FAILED:\n  " + string.Join("\n  ", Failures));
        return Failures.Count == 0 ? 0 : 1;
    }

    private static void Run(string folder)
    {
        var images = CreateImages(folder);
        // Same order as Program.Main: nothing before the Avalonia setup may create the UI dispatcher
        // (0.0.4 crashed with PlatformNotSupportedException in Dispatcher.MainLoop because of that).
        AppServices.Initialize();
        CrashGuard.Install();
        Step("no UI dispatcher before the platform starts", () => !DispatcherCreated());
        AppServices.Settings.AdvancedTools = true;
        AppServices.Settings.WindowMaximized = false;
        AppServices.Settings.ConfirmOverwrite = false;
        AppBuilder.Configure<App.App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Interlocked.Increment(ref _unhandled);
            Console.WriteLine("UI exception: " + e.Exception);
            e.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Interlocked.Increment(ref _unhandled);
            Console.WriteLine("Task exception: " + e.Exception);
            e.SetObserved();
        };
        Loc.Apply("de");
        ThemeService.Apply();
        ThemeService.ApplyMotion();

        var vm = new MainViewModel();
        var window = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        window.Show();
        Pump(500);

        // ---- viewer: every generated format opens
        foreach (var image in images)
        {
            Step($"open {Path.GetFileName(image)}", () =>
            {
                _ = vm.OpenPathAsync(image);
                return Wait(() => vm.HasImage && vm.DetailsReady && vm.CurrentPath == image);
            });
            CheckToast(vm);
        }

        // ---- gallery
        Step("gallery", () =>
        {
            vm.ToggleGalleryCommand.Execute(null);
            Pump(1500);
            vm.Gallery.SelectAllCommand.Execute(null);
            Pump(200);
            vm.Gallery.SelectNoneCommand.Execute(null);
            vm.ToggleGalleryCommand.Execute(null);
            Pump(300);
            return true;
        });

        Step("0.1.3 gallery: tile presets, wheel on the slider, sort arrow, centred search", () =>
        {
            vm.ToggleGalleryCommand.Execute(null);
            Pump(800);
            var g = vm.Gallery;
            g.TileSize = 160;
            g.NextTilePresetCommand.Execute(null);
            var preset = g.TileSize == 224;
            g.TileSize = 320;
            g.NextTilePresetCommand.Execute(null);
            preset &= g.TileSize == 112;
            var gallery = window.GetVisualDescendants().OfType<GalleryView>().First();
            var slider = gallery.GetVisualDescendants().OfType<Slider>().First(s => s.Maximum == 320);
            var hooked = PICTUREit.App.Behaviors.SliderWheel.GetIsEnabled(slider);
            PICTUREit.App.Behaviors.SliderWheel.Step(slider, 1);
            var wheel = hooked && g.TileSize == 128;
            var before = g.SortDescending;
            g.ToggleSortDirectionCommand.Execute(null);
            Pump(300);
            var arrows = gallery.GetVisualDescendants().OfType<PathIcon>().Where(p => p.IsEffectivelyVisible).ToList();
            var sortTip = g.SortDirectionTip;
            g.ToggleSortDirectionCommand.Execute(null);
            Pump(300);
            var search = gallery.GetVisualDescendants().OfType<TextBox>().First(t => t.Name == "SearchBox");
            var middle = search.TranslatePoint(new Point(search.Bounds.Width / 2, 0), gallery)!.Value.X;
            var centred = Math.Abs(middle - gallery.Bounds.Width / 2) < 2;
            g.TileSize = 160;
            Pump(300);
            Shot(window, "60-gallery-toolbar");
            Console.WriteLine($"  preset {preset} wheel {wheel} sort {before}->{!before} tip '{sortTip}' search middle {middle:0}/{gallery.Bounds.Width / 2:0}");
            vm.ToggleGalleryCommand.Execute(null);
            Pump(300);
            return preset && wheel && centred && sortTip.Length > 0;
        });

        Step("0.1.5 gallery: edit and slideshow buttons, check mark, centred pill, empty click, context menu", () =>
        {
            vm.ToggleGalleryCommand.Execute(null);
            Pump(1200);
            var g = vm.Gallery;
            var gallery = window.GetVisualDescendants().OfType<GalleryView>().First();
            var first = gallery.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("tile") && b.Tag is GalleryItem { IsImage: true });
            var item = (GalleryItem)first.Tag!;
            var check = first.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("selcheck"));
            var badge = first.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("badge"));
            var ok = badge.HorizontalAlignment == Avalonia.Layout.HorizontalAlignment.Center;
            g.Click(item, true, false); // what the check mark does
            Pump(300);
            ok &= item.IsSelected && check.Classes.Contains("checked") && check.Opacity > 0.9;
            var bar = gallery.GetVisualDescendants().OfType<StackPanel>().First(s => s.Name == "SelectionButtons");
            var texts = bar.GetVisualDescendants().OfType<IconLabel>().Select(l => l.Text).ToList();
            ok &= texts.Contains(Loc.T("GalBtnEdit")) && texts.Contains(Loc.T("GalBtnSlideshow"));
            var edit = texts.IndexOf(Loc.T("GalBtnEdit"));
            ok &= edit >= 0 && texts.IndexOf(Loc.T("BtnConvert")) == edit + 1;
            Shot(window, "70-gallery-check-and-bar");
            // A click into an empty spot clears the selection.
            var list = gallery.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "RowsList");
            var empty = list.TranslatePoint(new Point(list.Bounds.Width - 20, list.Bounds.Height - 6), window)!.Value;
            window.MouseDown(empty, MouseButton.Left);
            window.MouseUp(empty, MouseButton.Left);
            Pump(200);
            ok &= !g.HasSelection;
            // Right-click on a tile: the context menu with slideshow and edit.
            var tileCenter = first.TranslatePoint(new Point(first.Bounds.Width / 2, first.Bounds.Height / 2), window)!.Value;
            window.MouseDown(tileCenter, MouseButton.Right);
            window.MouseUp(tileCenter, MouseButton.Right);
            Pump(500);
            Shot(window, "71-gallery-context-menu");
            ok &= item.IsSelected; // right-click selects the picture under the cursor
            window.MouseDown(empty, MouseButton.Left); // light dismiss of the menu
            window.MouseUp(empty, MouseButton.Left);
            Pump(200);
            g.SelectNoneCommand.Execute(null);
            Console.WriteLine($"  gallery 0.1.5 ok {ok} bar [{string.Join(", ", texts)}]");
            vm.ToggleGalleryCommand.Execute(null);
            Pump(300);
            return ok;
        });

        Step("0.1.5 slideshow: player, transitions, keys", () =>
        {
            var files = vm.Files.Select(f => f.Path).Take(4).ToList();
            var show = SlideshowWindow.Start(files, 0, window);
            var ok = show is not null;
            if (show is null)
            {
                return false;
            }

            ok &= Wait(() => show.IsVisible, 5000);
            Pump(1500);
            var player = show.GetVisualDescendants().OfType<SlideshowView>().First();
            ok &= player.Count == files.Count && player.Index == 0;
            player.Step(1);
            Pump(400);
            Shot(show, "72-slideshow-transition");
            ok &= player.Index == 1;
            Pump(1500);
            Shot(show, "73-slideshow");
            player.Step(-1);
            Pump(1200);
            ok &= player.Index == 0;
            player.TogglePause();
            ok &= player.IsPaused;
            show.Close();
            Pump(300);
            Console.WriteLine($"  slideshow ok {ok}");
            return ok;
        });

        Step("0.1.3 library \"Pictures\": virtual folder with its locations, home button", () =>
        {
            var lib = Path.Combine(folder, "lib");
            Directory.CreateDirectory(Path.Combine(lib, "Urlaub"));
            Directory.CreateDirectory(Path.Combine(lib, "Autos"));
            var file = Path.Combine(folder, "Pictures.library-ms");
            File.WriteAllText(file, $"<l><url>{Path.Combine(lib, "Urlaub")}</url><url>{Path.Combine(lib, "Autos")}</url></l>");
            PICTUREit.Core.Files.PicturesLibrary.LibraryFileOverride = file;
            var keep = vm.CurrentPath!;
            AppServices.Settings.GalleryFolder = PICTUREit.Core.Settings.GalleryFolders.Library;
            _ = vm.OpenPathAsync(PICTUREit.Core.Files.PicturesLibrary.Token);
            var ok = Wait(() => vm.IsGallery && vm.Gallery.Rows.Count > 0);
            var tiles = vm.Gallery.Rows.SelectMany(r => r.Items).Count(i => i.IsFolder);
            ok &= tiles == 2 && vm.Gallery.Crumbs.Count == 1 && vm.Gallery.HasHome;
            Pump(400);
            Shot(window, "61-gallery-library");
            // Into a location and back up to the library.
            _ = vm.Gallery.OpenAsync(vm.Gallery.Rows.SelectMany(r => r.Items).First(i => i.IsFolder));
            ok &= Wait(() => vm.Folder != PICTUREit.Core.Files.PicturesLibrary.Token);
            ok &= vm.Gallery.CanGoUp && vm.Gallery.Crumbs[0].Path == PICTUREit.Core.Files.PicturesLibrary.Token;
            vm.Gallery.GoUpCommand.Execute(null);
            ok &= Wait(() => vm.Folder == PICTUREit.Core.Files.PicturesLibrary.Token);
            AppServices.Settings.GalleryFolder = "";
            PICTUREit.Core.Files.PicturesLibrary.LibraryFileOverride = null;
            _ = vm.OpenPathAsync(keep);
            ok &= Wait(() => vm.CurrentPath == keep && vm.HasImage && vm.Files.Count > 1);
            Console.WriteLine($"  library tiles {tiles} ok {ok}");
            return ok;
        });

        Step("0.1.1 gallery: folder back / forward, viewer context menu", () =>
        {
            var start = vm.Folder!;
            var sub = Path.Combine(folder, "sub");
            Directory.CreateDirectory(sub);
            File.Copy(images[0], Path.Combine(sub, Path.GetFileName(images[0])), true);
            _ = vm.OpenPathAsync(sub);
            var inSub = Wait(() => vm.Folder is { } f && f.TrimEnd(Path.DirectorySeparatorChar) == sub);
            vm.ToggleGalleryCommand.Execute(null);
            Pump(300);
            vm.Gallery.GoUpCommand.Execute(null);
            var up = Wait(() => vm.Folder is { } f && f.TrimEnd(Path.DirectorySeparatorChar) == start.TrimEnd(Path.DirectorySeparatorChar));
            _ = vm.Gallery.BackCommand.ExecuteAsync(null);
            var backOk = Wait(() => vm.Folder is { } f && f.TrimEnd(Path.DirectorySeparatorChar) == sub);
            _ = vm.Gallery.ForwardCommand.ExecuteAsync(null);
            var forward = Wait(() => vm.Folder is { } f && f.TrimEnd(Path.DirectorySeparatorChar) == start.TrimEnd(Path.DirectorySeparatorChar));
            Pump(300);
            if (vm.IsGallery)
            {
                vm.ToggleGalleryCommand.Execute(null);
            }

            _ = vm.OpenPathAsync(images[0]);
            Wait(() => vm.IsViewer && vm.HasImage);
            Pump(300);
            Directory.Delete(sub, true);
            var canvas = window.GetVisualDescendants().OfType<ImageCanvas>().First();
            var menu = false;
            if (canvas.ContextMenu is { ItemCount: > 8 } m)
            {
                m.Open(canvas);
                Pump(300);
                menu = m.Items.OfType<MenuItem>().Any(i => ReferenceEquals(i.Command, vm.SaveCopyAsCommand));
                Shot(window, "20-viewer-context-menu");
                m.Close();
                Pump(200);
            }
            Console.WriteLine($"  sub {inSub} up {up} back {backOk} forward {forward} menu {menu}");
            return inSub && up && backOk && forward && menu;
        });

        // ---- editing
        Step("open photo for editing", () =>
        {
            _ = vm.OpenPathAsync(images[0]);
            return Wait(() => vm.HasImage && vm.DetailsReady && vm.CurrentPath == images[0]);
        });
        Step("start edit", () =>
        {
            vm.StartEditCommand.Execute(null);
            return Wait(() => vm.Edit is { IsBusy: false, Preview: not null });
        });
        var edit = vm.Edit!;
        Pump(400);
        Shot(window, "50-edit-topbar");
        Step("0.1.2 edit: Cancel and Save with text and the same width, tabs centred", () =>
        {
            var cancel = window.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Command == edit.CancelCommand && b.IsEffectivelyVisible);
            var save = window.GetVisualDescendants().OfType<SplitButton>().FirstOrDefault(b => b.IsEffectivelyVisible);
            var tabs = window.GetVisualDescendants().OfType<StackPanel>().FirstOrDefault(p => p.Name == "EditTabs");
            if (cancel is null || save is null || tabs is null || tabs.Children.Count == 0)
            {
                return false;
            }

            // The tabs must fit (no overflow) and sit in the middle of the window.
            var first = tabs.Children[0].TranslatePoint(default, window)!.Value.X;
            var last = tabs.Children[^1].TranslatePoint(new Point(tabs.Children[^1].Bounds.Width, 0), window)!.Value.X;
            var middle = (first + last) / 2;
            Console.WriteLine($"  cancel {cancel.Bounds.Width} save {save.Bounds.Width} tabs {first:0}–{last:0} middle {middle:0} window {window.Bounds.Width}");
            return Math.Abs(cancel.Bounds.Width - save.Bounds.Width) < 0.5 && Math.Abs(middle - window.Bounds.Width / 2) < 6 &&
                   tabs.Bounds.Width + 0.5 >= tabs.Children.Sum(c => c.Bounds.Width);
        });
        Step("fast slider drags (adjust)", () =>
        {
            for (var i = 0; i < 60; i++)
            {
                edit.Exposure = i % 40;
                edit.Contrast = -i % 30;
                edit.Sharpness = i;
                edit.SharpenRadius = 5 + i % 40;
                Pump(8);
            }

            return Wait(() => !edit.IsBusy);
        });
        Step("effects: all blur modes", () =>
        {
            edit.IsEffectsTab = true;
            foreach (var mode in new[] { BlurMode.Field, BlurMode.Iris, BlurMode.TiltShift })
            {
                edit.IsBlurField = mode == BlurMode.Field;
                edit.IsBlurIris = mode == BlurMode.Iris;
                edit.IsBlurTiltShift = mode == BlurMode.TiltShift;
                for (var i = 0; i < 25; i++)
                {
                    edit.Blur = 10 + i * 3;
                    edit.Bokeh = i * 4;
                    edit.FocusSize = 20 + i * 2;
                    edit.FocusAngle = -45 + i * 4;
                    edit.Grain = i;
                    Pump(8);
                }
            }

            return Wait(() => !edit.IsBusy);
        });
        Step("focus area drag", () =>
        {
            edit.IsBlurIris = true;
            edit.FocusSize = 40;
            Pump(800);
            var overlay = window.GetVisualDescendants().OfType<FocusOverlay>().FirstOrDefault(o => o.IsEffectivelyVisible);
            if (overlay is null)
            {
                return false;
            }

            var origin = overlay.TranslatePoint(new Point(0, 0), window)!.Value;
            var rect = overlay.ImageRect;
            var center = new Point(origin.X + rect.X + edit.State.Fx.FocusX * rect.Width, origin.Y + rect.Y + edit.State.Fx.FocusY * rect.Height);
            var before = edit.State.Fx.FocusX;
            window.MouseDown(center, MouseButton.Left);
            for (var i = 1; i <= 8; i++)
            {
                window.MouseMove(center + new Vector(-10 * i, 0));
                Pump(15);
            }

            window.MouseUp(center + new Vector(-80, 0), MouseButton.Left);
            Pump(500);
            return edit.State.Fx.FocusX < before - 0.02;
        });
        Step("redact: draw, move, resize, delete", () =>
        {
            edit.IsRedactTab = true;
            Pump(800);
            var overlay = window.GetVisualDescendants().OfType<RedactOverlay>().FirstOrDefault(o => o.IsEffectivelyVisible);
            if (overlay is null || overlay.ImageRect.Width <= 0)
            {
                return false;
            }

            var origin = overlay.TranslatePoint(new Point(0, 0), window)!.Value;
            var rect = overlay.ImageRect;
            Point At(double fx, double fy) => new(origin.X + rect.X + fx * rect.Width, origin.Y + rect.Y + fy * rect.Height);

            // Draw two areas, the second as pixelated ellipse.
            void DragFromTo(Point a, Point b)
            {
                window.MouseDown(a, MouseButton.Left);
                for (var i = 1; i <= 6; i++)
                {
                    window.MouseMove(a + (b - a) * (i / 6.0));
                    Pump(15);
                }

                window.MouseUp(b, MouseButton.Left);
                Pump(300);
            }

            DragFromTo(At(0.2, 0.2), At(0.4, 0.3));
            edit.SelectedRedaction = -1; // tool settings for the next area, not for the selected one
            edit.IsRedactPixelate = true;
            edit.IsRedactEllipse = true;
            DragFromTo(At(0.6, 0.6), At(0.8, 0.8));
            if (edit.State.Redactions.Length != 2 || edit.State.Redactions[1].Mode != RedactionMode.Pixelate
                || edit.State.Redactions[1].Shape != RedactionShape.Ellipse || edit.SelectedRedaction != 1)
            {
                Console.WriteLine("  areas: " + edit.State.Redactions.Length);
                return false;
            }

            // Select the first, move it, resize it with the bottom-right handle, change its strength.
            var first = edit.State.Redactions[0];
            DragFromTo(At(0.3, 0.25), At(0.35, 0.3));
            var moved = edit.State.Redactions[0];
            DragFromTo(At(moved.X + moved.Width, moved.Y + moved.Height), At(moved.X + moved.Width + 0.05, moved.Y + moved.Height + 0.05));
            var resized = edit.State.Redactions[0];
            edit.RedactStrength = 100;
            if (edit.State.Redactions[1].Strength == 100)
            {
                return false; // must only change the selected area
            }

            Pump(200);
            var ok = edit.SelectedRedaction == 0 && moved.X > first.X + 0.03 && resized.Width > moved.Width + 0.03
                     && edit.State.Redactions[0].Strength == 100 && edit.State.Redactions[0].Mode == RedactionMode.Blur;

            // Rotation keeps the areas on the same image content (upright coordinates do not change).
            edit.IsCropTab = true;
            Pump(300);
            edit.RotateRightCommand.Execute(null);
            Pump(300);
            ok &= edit.State.Redactions[0] == resized with { Strength = 100 };
            edit.UndoCommand.Execute(null);
            edit.IsRedactTab = true;
            Pump(500);

            // Delete key removes the selected area, undo brings it back, "remove all" clears.
            edit.SelectedRedaction = 1;
            window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
            Pump(200);
            ok &= edit.State.Redactions.Length == 1;
            edit.UndoCommand.Execute(null);
            Pump(200);
            ok &= edit.State.Redactions.Length == 2;
            ok &= Wait(() => !edit.IsBusy);
            edit.ClearRedactionsCommand.Execute(null);
            ok &= !edit.State.HasRedactions;
            edit.UndoCommand.Execute(null);
            Console.WriteLine($"  redact ok={ok} moved={moved.X - first.X:0.000} resized={resized.Width - moved.Width:0.000}");
            return ok && edit.State.Redactions.Length == 2;
        });
        Step("redact: perspective, corner drag, layers, context menu", () =>
        {
            edit.IsRedactTab = true;
            Pump(500);
            var overlay = window.GetVisualDescendants().OfType<RedactOverlay>().FirstOrDefault(o => o.IsEffectivelyVisible);
            if (overlay is null || edit.State.Redactions.Length != 2)
            {
                return false;
            }

            var origin = overlay.TranslatePoint(new Point(0, 0), window)!.Value;
            var rect = overlay.ImageRect;
            Point At(double fx, double fy) => new(origin.X + rect.X + fx * rect.Width, origin.Y + rect.Y + fy * rect.Height);

            var log = new List<string>();
            var ok = edit.RedactionLayers.Count == 2 && edit.RedactionLayers[0].Index == 1; // top of the list = drawn last
            log.Add("a" + ok);
            edit.SetRedactionPerspective(0, true);
            Pump(200);
            ok &= edit.State.Redactions[0].IsQuad && edit.RedactionLayers[1].Detail.Length > 0;

            // Drag the top-left corner: only that corner moves.
            var q = edit.State.Redactions[0].Quad;
            var start = At(q[0].X, q[0].Y);
            window.MouseDown(start, MouseButton.Left);
            for (var i = 1; i <= 5; i++)
            {
                window.MouseMove(start + new Vector(-6 * i, -4 * i));
                Pump(15);
            }

            window.MouseUp(start + new Vector(-30, -20), MouseButton.Left);
            Pump(300);
            var q2 = edit.State.Redactions[0].Quad;
            ok &= q2[0].X < q[0].X - 0.01 && Math.Abs(q2[2].X - q[2].X) < 1e-4;
            log.Add("b" + ok);

            // Right-click opens the context menu for the area under the cursor.
            var center = At((q2[0].X + q2[2].X) / 2, (q2[0].Y + q2[2].Y) / 2);
            window.MouseDown(center, MouseButton.Right);
            window.MouseUp(center, MouseButton.Right);
            Pump(400);
            var menu = window.GetVisualDescendants().OfType<Control>().Select(c => c.ContextMenu).FirstOrDefault(m => m?.IsOpen == true)
                       ?? TopLevel.GetTopLevel(window)?.GetVisualDescendants().OfType<ContextMenu>().FirstOrDefault(m => m.IsOpen);
            var menuOpen = menu is not null || edit.SelectedRedaction == 0;
            menu?.Close();
            ok &= menuOpen;
            log.Add("c" + ok);

            // Layer list: hide, reorder, duplicate, delete.
            edit.RedactionLayers.First(l => l.Index == 0).ToggleVisibleCommand.Execute(null);
            ok &= edit.State.Redactions[0].Hidden;
            log.Add("d" + ok);
            edit.RedactionLayers.First(l => l.Index == 0).UpCommand.Execute(null);
            ok &= edit.State.Redactions[1].Hidden && edit.State.Redactions[1].IsQuad;
            log.Add("e" + ok);
            edit.DuplicateRedaction(1);
            ok &= edit.State.Redactions.Length == 3 && edit.RedactionLayers.Count == 3;
            log.Add("f" + ok);
            edit.RedactionLayers.First(l => l.Index == 2).DeleteCommand.Execute(null);
            ok &= edit.State.Redactions.Length == 2;
            log.Add("g" + ok);
            edit.SetRedactionPerspective(1, false);
            ok &= !edit.State.Redactions[1].IsQuad;
            ok &= Wait(() => !edit.IsBusy);
            Console.WriteLine($"  perspective ok={ok} menu={menu is not null} log={string.Join(',', log)}");
            return ok;
        });
        Step("blur: focus plane, spin, lens bokeh, protect subject; automotive look", () =>
        {
            edit.IsEffectsTab = true;
            Pump(300);
            edit.Blur = 60;
            edit.IsBlurFocusPlane = true;
            Pump(400);
            var ok = edit.State.Fx.BlurMode == BlurMode.FocusPlane && edit.HasFocusAngle;
            edit.IsBlurSpin = true;
            edit.FocusAspect = 50;
            edit.LensBokeh = true;
            edit.ProtectSubject = true;
            Pump(400);
            ok &= edit.State.Fx.BlurMode == BlurMode.Spin && edit.State.Fx.LensBokeh && edit.State.Fx.ProtectSubject;
            ok &= window.GetVisualDescendants().OfType<FocusOverlay>().Any(o => o.IsEffectivelyVisible);
            ok &= Wait(() => !edit.IsBusy, 20000);
            edit.Blur = 0;

            edit.StyleCategory = edit.StyleCategories.First(c => c.Value == "Automotive");
            ok &= edit.VisibleStyles.Count(i => i.Preset is not null) >= 7;
            edit.StyleCategory = edit.StyleCategories[0];
            Console.WriteLine($"  blur modes ok={ok}");
            return ok && Wait(() => !edit.IsBusy, 20000);
        });
        Step("hint card closes for good, settings bring it back", () =>
        {
            // Hints are off by default since 0.1.1: switched on for this step.
            AppServices.Settings.ShowHints = true;
            AppServices.SaveSettings();
            Pump(100);
            foreach (var show in new Action[] { () => edit.IsRedactTab = true, () => edit.IsMaskTab = true, () => edit.IsLocalTab = true, () => edit.IsCropTab = true })
            {
                show();
                Pump(300);
                if (window.GetVisualDescendants().OfType<HintCard>().Any(c => c.IsEffectivelyVisible))
                {
                    break;
                }
            }

            var card = window.GetVisualDescendants().OfType<HintCard>().FirstOrDefault(c => c.IsEffectivelyVisible && c.HintId is not null);
            if (card is null)
            {
                var all = window.GetVisualDescendants().OfType<HintCard>().ToList();
                Console.WriteLine($"  cards={all.Count} show={AppServices.Settings.ShowHints} dismissed={AppServices.Settings.DismissedHints} vis={all.Count(c => c.IsVisible)} eff={all.Count(c => c.IsEffectivelyVisible)}");
                return false;
            }

            var id = card.HintId!;
            card.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("hintclose")).Command?.Execute(null);
            card.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("hintclose"))
                .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Pump(100);
            var ok = !card.IsVisible && AppServices.Settings.DismissedHints.Contains(id);
            AppServices.Settings.DismissedHints = "";
            AppServices.SaveSettings();
            Pump(100);
            ok &= card.IsVisible;
            AppServices.Settings.ShowHints = false;
            AppServices.SaveSettings();
            return ok;
        });
        Step("crop: drag and wheel", () =>
        {
            edit.IsCropTab = true;
            Pump(800);
            var size = edit.PreviewLogicalSize;
            edit.CropRect = new CropRect(size.Width * 0.3, size.Height * 0.25, size.Width * 0.4, size.Height * 0.4);
            Pump(600);
            var overlay = window.GetVisualDescendants().OfType<CropOverlay>().First();
            var origin = overlay.TranslatePoint(new Point(0, 0), window)!.Value;
            var c = new Point(origin.X + overlay.Frame.Center.X, origin.Y + overlay.Frame.Center.Y);
            var before = edit.CropRect;
            window.MouseDown(c, MouseButton.Left);
            for (var i = 1; i <= 8; i++)
            {
                window.MouseMove(c + new Vector(-12 * i, -4 * i));
                Pump(15);
            }

            window.MouseUp(c + new Vector(-96, -32), MouseButton.Left);
            Pump(400);
            var moved = edit.CropRect.X > before.X;
            var width = edit.CropRect.Width;
            window.MouseWheel(c, new Vector(0, 2));
            Pump(400);
            return moved && edit.CropRect.Width < width;
        });
        edit.IsEffectsTab = true;
        Pump(400);
        ShotAt(window, Loc.T("FxBlur"), "51-edit-effects-blur");
        Step("mask: shape, stroke, gradient, background blur", () =>
        {
            edit.IsMaskTab = true;
            Pump(600);
            ShotAt(window, Loc.T("MaskSubject"), "52-edit-mask");
            var overlay = window.GetVisualDescendants().OfType<MaskOverlay>().FirstOrDefault(o => o.IsEffectivelyVisible);
            if (overlay is null || overlay.ImageRect.Width <= 0)
            {
                return false;
            }

            var origin = overlay.TranslatePoint(new Point(0, 0), window)!.Value;
            var rect = overlay.ImageRect;
            Point At(double fx, double fy) => new(origin.X + rect.X + fx * rect.Width, origin.Y + rect.Y + fy * rect.Height);
            void DragFromTo(Point a, Point b)
            {
                window.MouseDown(a, MouseButton.Left);
                for (var i = 1; i <= 8; i++)
                {
                    window.MouseMove(a + (b - a) * (i / 8.0));
                    Pump(10);
                }

                window.MouseUp(b, MouseButton.Left);
                Pump(200);
            }

            edit.IsToolEllipse = true;
            DragFromTo(At(0.3, 0.3), At(0.7, 0.8));
            edit.IsToolBrush = true;
            DragFromTo(At(0.2, 0.5), At(0.35, 0.55));
            edit.IsToolEraser = true;
            DragFromTo(At(0.45, 0.5), At(0.5, 0.55));
            edit.IsToolGradient = true;
            DragFromTo(At(0.5, 0.05), At(0.5, 0.6));
            var items = edit.State.Mask.Items;
            var ok = items.Length == 3 && items[0].Kind == MaskItemKind.Ellipse && items[1].Kind == MaskItemKind.Stroke && !items[1].Erase
                     && items[2].Erase && edit.State.Local.Gradient && edit.MaskPreview is not null;
            edit.LocalBlur = 60;
            edit.IsLocalMotion = true;
            edit.MotionAngle = 10;
            edit.LocalExposure = -20;
            ok &= Wait(() => !edit.IsBusy, 15000);
            edit.UndoCommand.Execute(null);
            Pump(100);
            ok &= edit.State.Local.Exposure == 0;
            edit.RedoCommand.Execute(null);
            ok &= Wait(() => !edit.IsBusy, 15000);
            Console.WriteLine($"  mask items={items.Length} gradient={edit.State.Local.Gradient} ok={ok}");
            return ok;
        });
        Step("looks: categories and extended looks", () =>
        {
            edit.IsBasicLooks = true;
            Pump(200);
            var all = edit.VisibleFilters.Count;
            edit.LookCategory = edit.LookCategories.First(c => c.Value == "Mono");
            var mono = edit.VisibleFilters.Count;
            edit.LookCategory = edit.LookCategories[0];
            edit.IsExtendedLooks = true;
            Pump(300);
            var ok = all >= 50 && mono is > 3 and < 15;
            foreach (var style in edit.Styles)
            {
                edit.SelectStyle(style);
                edit.StyleStrength = 60;
                edit.StyleParamB = 30;
                Pump(60);
            }

            edit.SelectStyle(edit.Styles.First(st => st.Preset?.Id == "jdm"));
            ok &= edit.HasStyleHueA && edit.State.Style.Kind == PICTUREit.Core.Looks.StyleKind.TwoTone;
            ok &= Wait(() => !edit.IsBusy, 15000);
            Console.WriteLine($"  looks all={all} mono={mono} styles={edit.Styles.Count}");
            return ok;
        });
        Step("filters", () =>
        {
            edit.IsFilterTab = true;
            return Wait(() => !edit.IsBusy, 15000);
        });
        Step("0.1.3 flares: presets, sliders, light source, new lens", () =>
        {
            edit.IsFlareLooks = true;
            Pump(300);
            var ok = edit.FlareItems.Count == 12 && !edit.HasFlare;
            edit.SelectFlare(edit.FlareItems.First(f => f.Preset?.Id == "sun"));
            ok &= edit.HasFlare && edit.SelFlare.PresetId == "sun";
            edit.FlareDirt = 60;
            edit.FlareStreak = 40;
            edit.SetFlarePosition(0.7, 0.2);
            ok &= Math.Abs(edit.SelFlare.X - 0.7) < 0.001;
            var seed = edit.SelFlare.Seed;
            edit.NewFlareSeedCommand.Execute(null);
            ok &= edit.SelFlare.Seed != seed;
            ok &= Wait(() => !edit.IsBusy, 15000);
            Pump(600);
            var overlay = window.GetVisualDescendants().OfType<FlareOverlay>().FirstOrDefault(o => o.Name == "FlareArea");
            ok &= overlay is { IsVisible: true };
            // 0.1.4: parts in sections, styles, own axis, brightest point, light behind the subject.
            edit.FlareOpenRays = true;
            edit.FlareOpenStreak = true;
            edit.FlareRayCount = 6;
            edit.FlareRayStyleChoice = edit.FlareRayStyleChoices.First(c => c.Value == RayStyle.Star);
            edit.FlareStreakBlur = 70;
            edit.FlareStreakStyleChoice = edit.FlareStreakStyleChoices.First(c => c.Value == StreakStyle.Lines);
            edit.FlareGhostShapeChoice = edit.FlareGhostShapeChoices.First(c => c.Value == GhostShape.Oval);
            edit.FlareRain = 60;
            edit.FlareUseAxis = true;
            edit.SetFlareAxis(0.8, 0.8);
            ok &= edit.SelFlare.RayStyle == RayStyle.Star && edit.SelFlare.StreakStyle == StreakStyle.Lines && Math.Abs(edit.SelFlare.AxisX - 0.8) < 0.001;
            edit.PlaceFlareOnBrightestCommand.Execute(null);
            ok &= Wait(() => !edit.IsBusy, 15000);
            Pump(800);
            ok &= window.GetVisualDescendants().OfType<FocusOverlay>().Any(o => o.Name == "AxisArea" && o.IsVisible);
            ShotAt(window, Loc.T("FlareSecRays"), "62-edit-flares");
            edit.FlareOpenRays = false;
            edit.FlareOpenStreak = false;
            edit.FlareOpenGhosts = true;
            Pump(300);
            ShotAt(window, Loc.T("FlareSecGhosts"), "62b-edit-flare-reflections");
            edit.FlareOpenGhosts = false;
            edit.FlareOpenRain = true;
            Pump(300);
            ShotAt(window, Loc.T("FlareSecRain"), "62c-edit-flare-rain");
            edit.FlareOpenRain = false;
            edit.FlareUseAxis = false;
            edit.FlareRain = 0;
            edit.SelectFlare(edit.FlareItems[0]);
            ok &= !edit.HasFlare;
            Console.WriteLine($"  flares ok {ok}");
            return ok;
        });
        Step("0.1.5 flare layers: add, duplicate, hide, isolate, order, delete, keys", () =>
        {
            edit.IsFlareLooks = true;
            Pump(300);
            edit.SelectFlare(edit.FlareItems.First(f => f.Preset?.Id == "sun"));
            var ok = edit.State.FlareLayers.Length == 1 && edit.SelectedFlare == 0;
            edit.AddFlareAt(0.75, 0.7);
            ok &= edit.State.FlareLayers.Length == 2 && edit.SelectedFlare == 1 && Math.Abs(edit.SelFlare.X - 0.75) < 1e-6;
            edit.FlareIntensity = 40; // only the selected layer
            ok &= edit.State.FlareLayers[0].Intensity != 40 && edit.State.FlareLayers[1].Intensity == 40;
            edit.DuplicateFlare(1);
            ok &= edit.State.FlareLayers.Length == 3 && edit.SelectedFlare == 2;
            edit.SetFlareVisible(0, false);
            ok &= !edit.State.FlareLayers[0].Visible;
            edit.IsolateFlare(2);
            ok &= edit.State.FlareLayers.Count(f => f.Visible) == 1 && edit.State.FlareLayers[2].Visible;
            edit.IsolateFlare(2);
            ok &= edit.State.FlareLayers.All(f => f.Visible);
            edit.MoveFlareTo(2, 0);
            ok &= edit.SelectedFlare == 0 && edit.FlareLayers.Count == 3 && edit.FlareLayers[^1].IsSelected;
            ok &= edit.HandleFlareKey(Key.J, true, false, false) && edit.State.FlareLayers.Length == 4;
            ok &= edit.HandleFlareKey(Key.H, false, false, false) && !edit.SelFlare.Visible;
            var x = edit.SelFlare.X;
            ok &= edit.HandleFlareKey(Key.Right, false, true, false) && Math.Abs(edit.SelFlare.X - x - 0.02) < 1e-6;
            ok &= edit.HandleFlareKey(Key.Delete, false, false, false) && edit.State.FlareLayers.Length == 3;
            ok &= Wait(() => !edit.IsBusy, 15000);
            Pump(600);
            var overlay = window.GetVisualDescendants().OfType<FlareOverlay>().First(o => o.Name == "FlareArea");
            ok &= overlay.IsVisible && overlay.Spots.Count == 3;
            ShotAt(window, Loc.T("FlareLayers"), "69-edit-flare-layers");
            edit.UndoCommand.Execute(null);
            ok &= edit.State.FlareLayers.Length == 4;
            edit.SelectFlare(edit.FlareItems[0]); // "None" removes the selected layer
            ok &= edit.State.FlareLayers.Length == 3;
            while (edit.State.FlareLayers.Length > 0)
            {
                edit.DeleteFlareAt(0);
            }

            ok &= !edit.HasFlare && !edit.State.HasVisibleFlares;
            Console.WriteLine($"  flare layers ok {ok}");
            return ok;
        });
        Step("0.1.5 brush: size 200, opacity, keys, real depth, balanced lens blur", () =>
        {
            edit.IsMaskTab = true;
            Pump(200);
            var before = edit.State;
            edit.BrushSize = 200;
            var ok = edit.BrushSize == 200 && edit.BrushFraction > 0.3;
            ok &= edit.HandleBrushKey(Key.OemOpenBrackets, false) && edit.BrushSize == 180;
            var hard = edit.BrushHardness;
            ok &= edit.HandleBrushKey(Key.OemCloseBrackets, true) && edit.BrushHardness == Math.Min(100, hard + 10);
            ok &= edit.HandleBrushKey(Key.E, false) && edit.MaskTool == MaskTool.Eraser;
            ok &= edit.HandleBrushKey(Key.X, false) && edit.MaskTool == MaskTool.Brush;
            edit.BrushFlow = 40;
            edit.AddMaskItem(MaskItem.Stroke([0.3f, 0.5f, 0.7f, 0.5f], 0.1, 0.6));
            ok &= Math.Abs(edit.State.Mask.Items[^1].Flow - 0.4) < 1e-6;
            edit.IsToolGradient = true;
            ok &= edit.ProgressiveDepth;
            edit.LocalBlur = 50;
            ok &= Wait(() => !edit.IsBusy, 20000);
            Pump(600);
            ShotAt(window, Loc.T("MaskProgressiveDepth"), "74-edit-mask-depth");
            edit.IsToolBrush = true;
            Pump(300);
            var mask = window.GetVisualDescendants().OfType<MaskOverlay>().First(m => m.Name == "MaskArea");
            var at = mask.TranslatePoint(new Point(mask.Bounds.Width / 2, mask.Bounds.Height / 2), window)!.Value;
            window.MouseMove(at, RawInputModifiers.Alt);
            Pump(300);
            Shot(window, "75-edit-brush-minus");
            window.MouseMove(at + new Vector(4, 0), RawInputModifiers.None);
            // Back to the state before this step (later steps build on it).
            for (var i = 0; i < 20 && edit.State != before && edit.UndoCommand.CanExecute(null); i++)
            {
                edit.UndoCommand.Execute(null);
            }

            ok &= edit.State == before;
            edit.BrushSize = 20;
            edit.BrushFlow = 100;
            Console.WriteLine($"  brush ok {ok}");
            return ok;
        });
        Step("0.1.5 save dialog: three buttons on one line with icons", () =>
        {
            // The dialog is modal: build the same content and check the layout.
            var buttons = new List<DialogButton>
            {
                new("cancel", Loc.T("BtnCancel"), "IconClose", IsCancel: true),
                new("copy", Loc.T("BtnSaveCopyShort"), "IconContentCopy"),
                new("ok", Loc.T("BtnOverwrite"), "IconContentSaveOutline", Primary: true)
            };
            var task = Dialogs.ShowAsync(window, Loc.T("DlgOverwriteTitle"), Dialogs.Text(Loc.F("DlgOverwriteText", "photo.jpg")), buttons);
            Pump(800);
            var dialog = window.OwnedWindows.LastOrDefault();
            var ok = dialog is not null;
            if (dialog is not null)
            {
                var bs = dialog.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).ToList();
                var tops = bs.Select(b => b.TranslatePoint(default, dialog)!.Value.Y).Distinct().Count();
                ok &= bs.Count == 3 && tops == 1 && bs.All(b => b.GetVisualDescendants().OfType<PathIcon>().Any());
                // No cut-off text: each label fits its button.
                ok &= bs.All(b => b.GetVisualDescendants().OfType<TextBlock>().All(t => t.DesiredSize.Width <= b.Bounds.Width));
                Shot(dialog, "76-dialog-overwrite");
                dialog.Close();
            }

            Pump(200);
            Console.WriteLine($"  overwrite dialog ok {ok}");
            return ok && task.IsCompleted;
        });
        Step("0.1.3 recipes in the looks: section, filter, apply, rename, delete", () =>
        {
            edit.IsBasicLooks = true;
            edit.Warmth = 25;
            var store = RecipeService.Store;
            var recipe = PICTUREit.Core.Editing.EditRecipe.From(edit.State, PICTUREit.Core.Editing.RecipeParts.All, "Smoke warm");
            store.Save(recipe);
            edit.Warmth = 0;
            edit.LookCategory = edit.LookCategories.First(c => c.Value == "Recipes");
            Pump(200);
            typeof(EditViewModel).GetMethod("LoadRecipes", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(edit, null);
            Pump(800);
            var item = edit.VisibleRecipes.FirstOrDefault(r => r.Recipe.Name == "Smoke warm");
            var ok = item is not null && edit.ShowRecipes && !edit.ShowLookTiles;
            if (item is not null)
            {
                edit.ApplyRecipe(item);
                ok &= edit.Warmth == 25;
                edit.Warmth = 0;
                edit.ApplyRecipeEffectsCommand.Execute(item);
                ok &= edit.Warmth == 0;
                edit.ApplyRecipeColorCommand.Execute(item);
                ok &= edit.Warmth == 25;
            }

            ShotAt(window, Loc.T("RecipesTitle"), "63-edit-recipes");
            edit.LookCategory = edit.LookCategories[0];
            ok &= edit.ShowRecipes && edit.ShowLookTiles;
            store.Delete("Smoke warm");
            edit.Warmth = 0;
            Console.WriteLine($"  recipes ok {ok} count {edit.VisibleRecipes.Count}");
            return ok;
        });
        Step("0.1.4 histogram, HSL per colour, before/after split", () =>
        {
            edit.IsAdjustTab = true;
            edit.ShowHistogram = true;
            edit.HslOpen = true;
            edit.HslBand = 5;
            edit.HslSaturation = -60;
            edit.HslHue = 20;
            var ok = edit.HasHsl && edit.HslBands[5].IsChanged && edit.State.Adjust.Hsl.Blue.Saturation == -60;
            ok &= Wait(() => !edit.IsBusy && edit.Histogram is not null, 15000);
            Pump(500);
            ShotAt(window, Loc.T("HslTitle"), "66-edit-hsl");
            if (window.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(s => s.IsEffectivelyVisible && s.Extent.Height > s.Viewport.Height) is { } sv)
            {
                sv.Offset = default;
                Pump(200);
            }

            Shot(window, "67-edit-histogram");
            edit.ShowSplit = true;
            ok &= Wait(() => edit.SplitOriginal is not null, 15000);
            Pump(500);
            ok &= window.GetVisualDescendants().OfType<SplitOverlay>().Any(s => s.IsVisible);
            Shot(window, "68-edit-split");
            edit.ShowSplit = false;
            edit.ResetHslCommand.Execute(null);
            ok &= !edit.HasHsl;
            edit.ShowHistogram = false;
            edit.HslOpen = false;
            Console.WriteLine($"  histogram/hsl/split ok {ok}");
            return ok;
        });
        Step("0.1.3 lens focus: aberration and vignette follow their own focus", () =>
        {
            edit.IsEffectsTab = true;
            edit.Blur = 0;
            edit.IsBlurField = true;
            edit.ChromaticAberration = 80;
            edit.CenterOnFocus = true;
            Pump(300);
            var ok = edit.HasLensFocus && edit.ShowsLensFocus && !edit.LensAndBlurFocus;
            edit.LensSize = 60;
            edit.LensFeather = 40;
            edit.LensAspect = 70;
            edit.LensAngle = 20;
            edit.SetLensGeometry(0.4, 0.45, 0.6, 0.4, 20, 0.7);
            ok &= Math.Abs(edit.State.Fx.LensFocus.X - 0.4) < 0.001 && edit.LensAspect == 70;
            ok &= Wait(() => !edit.IsBusy, 15000);
            Pump(500);
            var overlay = window.GetVisualDescendants().OfType<FocusOverlay>().FirstOrDefault(o => o.Name == "LensArea");
            ok &= overlay is { IsVisible: true };
            ShotAt(window, Loc.T("FxLensSize"), "64-edit-lens-focus");
            edit.CenterOnFocus = false;
            edit.ChromaticAberration = 0;
            Console.WriteLine($"  lens focus ok {ok}");
            return ok;
        });
        Step("0.0.8 effects: zoom, motion, more focus areas, aberration colours", () =>
        {
            edit.IsEffectsTab = true;
            Pump(200);
            edit.Blur = 50;
            edit.IsBlurZoom = true;
            Pump(300);
            var ok = edit.State.Fx.BlurMode == BlurMode.Zoom && edit.HasFocusFeather && edit.CanAddFocus;
            edit.AddFocusCommand.Execute(null);
            edit.AddFocusCommand.Execute(null);
            ok &= edit.FocusCount == 3 && edit.State.Fx.MoreFoci.Length == 2;
            var first = edit.State.Fx.PrimaryFocus;
            edit.SelectFocus(0);
            ok &= edit.State.Fx.MoreFoci[0] == first && edit.FocusCount == 3;
            var overlay = window.GetVisualDescendants().OfType<FocusOverlay>().FirstOrDefault(o => o.IsEffectivelyVisible && o.Name == "FocusArea");
            ok &= overlay is not null && overlay.Extras.Count == 2;
            edit.RemoveFocusCommand.Execute(null);
            ok &= edit.FocusCount == 2;
            edit.IsBlurMotion = true;
            edit.FocusAngle = 30;
            ok &= edit.State.Fx.BlurMode == BlurMode.Motion && edit.HasFocusAngle;
            edit.IsBlurFocusPlane = true;
            edit.FocusAngle = 150;
            ok &= edit.State.Fx.FocusAngle == 150 && edit.FocusAngleMaximum == 180;
            ok &= Wait(() => !edit.IsBusy, 20000);
            edit.Blur = 0;
            edit.IsBlurField = true;
            edit.ChromaticAberration = 60;
            edit.AberrationColor = edit.AberrationColorChoices.First(c => c.Value == AberrationColors.GreenMagenta);
            edit.CenterOnFocus = true;
            Pump(300);
            // 0.1.3: the lens focus has its own overlay instead of the point-only blur focus.
            ok &= edit.State.Fx.AberrationColors == AberrationColors.GreenMagenta && edit.ShowsLensFocus && !edit.HasFocusArea;
            ok &= window.GetVisualDescendants().OfType<FocusOverlay>().Any(o => o.Name == "LensArea" && o.IsEffectivelyVisible);
            ok &= Wait(() => !edit.IsBusy, 20000);
            edit.ChromaticAberration = 0;
            edit.CenterOnFocus = false;
            Console.WriteLine($"  effects 0.0.8 ok={ok}");
            return ok;
        });
        Step("0.0.8 paint blur: brush, flow, eraser, undo", () =>
        {
            edit.IsPaintTab = true;
            Pump(500);
            var overlay = window.GetVisualDescendants().OfType<MaskOverlay>().FirstOrDefault(o => o.IsEffectivelyVisible && o.Name == "PaintArea");
            if (overlay is null || overlay.ImageRect.Width <= 0 || edit.IsMaskTab || edit.IsRedactTab)
            {
                return false;
            }

            var origin = overlay.TranslatePoint(new Point(0, 0), window)!.Value;
            var rect = overlay.ImageRect;
            Point At(double fx, double fy) => new(origin.X + rect.X + fx * rect.Width, origin.Y + rect.Y + fy * rect.Height);
            void Stroke(Point a, Point b)
            {
                window.MouseDown(a, MouseButton.Left);
                for (var i = 1; i <= 8; i++)
                {
                    window.MouseMove(a + (b - a) * (i / 8.0));
                    Pump(10);
                }

                window.MouseUp(b, MouseButton.Left);
                Pump(200);
            }

            edit.PaintFlow = 40;
            edit.PaintSize = 40;
            Stroke(At(0.1, 0.15), At(0.8, 0.15));
            edit.IsPaintEraser = true;
            Stroke(At(0.4, 0.15), At(0.5, 0.15));
            var items = edit.State.Paint.Items;
            var ok = items.Length == 2 && Math.Abs(items[0].Flow - 0.4) < 0.01 && !items[0].Erase && items[1].Erase && edit.PaintPreview is not null;
            edit.PaintStrength = 80;
            edit.PaintLensBokeh = true;
            ok &= Wait(() => !edit.IsBusy, 20000);
            edit.UndoCommand.Execute(null);
            edit.UndoCommand.Execute(null);
            ok &= !edit.State.Paint.LensBokeh;
            edit.IsPaintBrush = true;
            edit.ClearPaintCommand.Execute(null);
            ok &= !edit.State.Paint.HasItems && Wait(() => !edit.IsBusy, 20000);
            Console.WriteLine($"  paint items={items.Length} ok={ok}");
            return ok;
        });
        Step("0.0.8 looks: favourites, groups, placed look with handles", () =>
        {
            // Start without favourites (the settings file may hold some from an earlier run).
            AppServices.Settings.FavoriteLooks = "";
            foreach (var f in edit.Filters) f.IsFavorite = false;
            foreach (var st in edit.Styles) st.IsFavorite = false;
            edit.IsFilterTab = true;
            edit.IsBasicLooks = true;
            Pump(200);
            var lut = edit.Filters.First(f => f.Entry is not null);
            edit.ToggleFavoriteCommand.Execute(lut);
            edit.LookCategory = edit.LookCategories.First(c => c.Value == "Favorites");
            var ok = lut.IsFavorite && edit.VisibleFilters.Contains(lut) && edit.VisibleFilters.Count == 2;
            ok &= AppServices.Settings.FavoriteLooks.Contains(lut.Entry!.Id);
            edit.LookCategory = edit.LookCategories.First(c => c.Value == "Social");
            ok &= edit.VisibleFilters.Count >= 13;
            edit.LookCategory = edit.LookCategories[0];

            edit.IsExtendedLooks = true;
            Pump(300);
            var leak = edit.Styles.First(st => st.Preset?.Id == "leakwarm");
            edit.ToggleFavoriteCommand.Execute(leak);
            edit.StyleCategory = edit.StyleCategories.First(c => c.Value == "Favorites");
            ok &= edit.VisibleStyles.Contains(leak) && edit.VisibleStyles.Count == 2;
            edit.StyleCategory = edit.StyleCategories.First(c => c.Value == "Light");
            ok &= edit.VisibleStyles.Count >= 5;
            edit.SelectStyle(leak);
            Pump(400);
            ok &= edit.HasStyleGeometry && edit.HasStyleShape && edit.HasStyleAngle;
            var area = window.GetVisualDescendants().OfType<FocusOverlay>().FirstOrDefault(o => o.Name == "StyleArea");
            ok &= area is { IsEffectivelyVisible: true };
            edit.SetStyleGeometry(0.7, 0.3, 0.5, 0.7, -120, 0.4);
            ok &= Math.Abs(edit.State.Style.X - 0.7) < 1e-6 && edit.State.Style.Angle == -120 && edit.StyleAngle == -120;
            edit.StyleShapeChoice = edit.StyleShapes.First(c => c.Value == PICTUREit.Core.Looks.StyleShape.Strip);
            ok &= edit.State.Style.Shape == PICTUREit.Core.Looks.StyleShape.Strip;
            edit.SelectStyle(edit.Styles.First(st => st.Preset?.Id == "gradsunset"));
            edit.StyleBlendChoice = edit.StyleBlends.First(c => c.Value == PICTUREit.Core.Looks.StyleBlend.Overlay);
            ok &= edit.HasStyleBlend && edit.State.Style.Blend == PICTUREit.Core.Looks.StyleBlend.Overlay;
            edit.UndoCommand.Execute(null);
            ok &= edit.Styles.First(st => st.Preset?.Id == "gradsunset").IsSelected;
            edit.StyleCategory = edit.StyleCategories[0];
            edit.ToggleFavoriteCommand.Execute(leak);
            edit.ToggleFavoriteCommand.Execute(lut);
            ok &= !leak.IsFavorite && AppServices.Settings.FavoriteLooks.Length == 0;
            ok &= Wait(() => !edit.IsBusy, 20000);
            Console.WriteLine($"  looks 0.0.8 ok={ok}");
            return ok;
        });
        Step("0.0.8 copy settings and paste", () =>
        {
            edit.Exposure = 25;
            edit.CopySettingsCommand.Execute(null);
            var ok = RecipeService.Copied is { } r && r.Adjust.Exposure == 25 && r.Style.PresetId == "gradsunset";
            edit.ResetAllCommand.Execute(null);
            edit.PasteSettings();
            ok &= edit.State.Adjust.Exposure == 25 && edit.State.Style.PresetId == "gradsunset";
            return ok && Wait(() => !edit.IsBusy, 20000);
        });
        Step("save as copy", () =>
        {
            var count = Directory.GetFiles(folder).Length;
            _ = edit.SaveCopyCommand.ExecuteAsync(null);
            return Wait(() => Directory.GetFiles(folder).Length > count && vm.Edit is null, 20000);
        });
        CheckToast(vm);

        // ---- conversion (context menu / command line path without Explorer)
        Step("convert: quick action and dialog", () =>
        {
            var sources = Directory.GetFiles(folder).Where(f => PICTUREit.Core.Imaging.SupportedFormats.IsImage(f)).Take(3).ToArray();
            var request = PICTUREit.Core.Cli.CommandLine.Parse(["--convert", "webp", .. sources]);
            var before = Directory.GetFiles(folder, "*.webp").Length;
            var convert = ConvertWindow.Show(request, window);
            var vmc = (ConvertViewModel)convert.DataContext!;
            var ok = Wait(() => vmc.IsFinished, 30000) && vmc.DoneCount + vmc.Items.Count(i => i.IsSkipped) == sources.Length;
            ok &= Directory.GetFiles(folder, "*.webp").Length > before;
            convert.Close();

            var dialog = ConvertWindow.Show(PICTUREit.Core.Cli.CommandLine.Parse(["--convert-dialog", .. sources]), window);
            var vmd = (ConvertViewModel)dialog.DataContext!;
            Pump(500);
            Shot(dialog, "55-convert-dialog");
            ok &= !dialog.GetVisualDescendants().OfType<CheckBox>().Any(c => c.IsEffectivelyVisible && c.Parent is not null &&
                                                                              c.Content is string s && (s == Loc.T("ConvRemoveMetadata") || s == Loc.T("ConvKeepDate")));
            vmd.UsePresetCommand.Execute("mail");
            ok &= vmd.CanEditOptions && vmd.Size.Value == 1280 && vmd.RemoveMetadata;
            // Custom size: width 300 px.
            vmd.Size = vmd.Sizes.First(x => x.Value == ConvertViewModel.CustomSize);
            ok &= vmd.IsCustomSize;
            vmd.ResizeBy = vmd.ResizeKinds.First(x => x.Value == PICTUREit.Core.Conversion.ResizeKind.Width);
            vmd.CustomValue = 300;
            vmd.NamePattern = "{name}_smoke";
            _ = vmd.StartAsync();
            ok &= Wait(() => vmd.IsFinished, 30000) && Directory.GetFiles(folder, "*_smoke.*").Length > 0;
            foreach (var f in Directory.GetFiles(folder, "*_smoke.*"))
            {
                using var codec = SkiaSharp.SKCodec.Create(f);
                ok &= codec is not null && codec.Info.Width <= 300;
            }
            dialog.Close();
            Pump(200);
            Console.WriteLine($"  convert ok={ok} done={vmc.DoneCount}/{sources.Length}");
            return ok;
        });

        Step("0.1.5 convert dialog: slideshow video part", () =>
        {
            var sources = Directory.GetFiles(folder).Where(f => PICTUREit.Core.Imaging.SupportedFormats.IsImage(f)).Take(3).ToArray();
            var dialog = ConvertWindow.Show(PICTUREit.Core.Cli.CommandLine.Parse(["--convert-dialog", .. sources]), window, slideshow: true);
            var vmd = (ConvertViewModel)dialog.DataContext!;
            Pump(800);
            var ok = vmd.CanSlideshow && vmd.IsSlideshowTab && vmd.Slideshow.LengthText.Contains("1920");
            vmd.Slideshow.Aspect = vmd.Slideshow.Aspects.First(a => a.Value == "9:16");
            ok &= vmd.Slideshow.FrameSize == (1080, 1920);
            vmd.Slideshow.Aspect = vmd.Slideshow.Aspects[0];
            ok &= dialog.GetVisualDescendants().OfType<SlideshowExportView>().Any(v => v.IsEffectivelyVisible);
            Shot(dialog, "78-convert-slideshow");
            vmd.IsPicturesTab = true;
            Pump(300);
            ok &= !dialog.GetVisualDescendants().OfType<SlideshowExportView>().Any(v => v.IsEffectivelyVisible);
            dialog.Close();
            Pump(200);
            Console.WriteLine($"  convert slideshow ok {ok}");
            return ok;
        });

        Step("0.0.8 batch: copied settings on several files", () =>
        {
            var sources = Directory.GetFiles(folder).Where(f => PICTUREit.Core.Imaging.SupportedFormats.IsImage(f) && !f.Contains("_smoke")).Take(2).ToArray();
            var dialog = ConvertWindow.Show(PICTUREit.Core.Cli.CommandLine.Parse(["--batch", .. sources]), window);
            var vmd = (ConvertViewModel)dialog.DataContext!;
            var ok = vmd.UseRecipe && vmd.HasRecipe && vmd.RecipeHasAdjust && vmd.RecipeHasStyle && !vmd.RecipeHasEffects == vmd.SelectedRecipe!.Recipe.Fx.IsNeutral;
            Pump(300);
            ok &= dialog.GetVisualDescendants().OfType<ComboBox>().Any(c => c.IsEffectivelyVisible && c.ItemsSource == vmd.Recipes);
            vmd.ApplyStyle = false;
            vmd.NamePattern = "{name}_batch";
            vmd.Format = vmd.Formats.First(f => f.Value == PICTUREit.Core.Imaging.OutputFormat.Png);
            _ = vmd.StartAsync();
            ok &= Wait(() => vmd.IsFinished, 60000) && vmd.DoneCount == sources.Length;
            var outputs = Directory.GetFiles(folder, "*_batch.png");
            ok &= outputs.Length == sources.Length;
            dialog.Close();
            Console.WriteLine($"  batch ok={ok} outputs={outputs.Length}");
            return ok;
        });
        Step("0.0.8 collage: template, swap, text, free layout, export, project", () =>
        {
            var sources = Directory.GetFiles(folder).Where(f => PICTUREit.Core.Imaging.SupportedFormats.IsImage(f) && !f.Contains("_")).Take(3).ToArray();
            var collage = CollageWindow.Open(sources, window);
            var cvm = (CollageViewModel)collage.DataContext!;
            var ok = Wait(() => cvm.Preview is not null, 10000) && cvm.Doc.Cells.Length == Math.Clamp(sources.Length, 1, 9);
            ok &= cvm.Templates.Count >= 4 && cvm.Templates.Any(t => t.IsSelected);
            cvm.SelectTemplate(cvm.Templates.Last());
            ok &= cvm.Doc.TemplateId == cvm.Templates.Last().Template.Id && cvm.Templates.Last().IsSelected;
            var a = cvm.Doc.Cells[0].Path;
            cvm.SwapCells(0, 1);
            ok &= cvm.Doc.Cells[1].Path == a;
            cvm.Select(0, -1);
            cvm.CellZoom = 150;
            cvm.PanCell(0, 30, 0);
            ok &= cvm.Doc.Cells[0].Zoom == 1.5;
            cvm.AddTextCommand.Execute(null);
            cvm.TextContent = "Smoke";
            ok &= cvm.HasText && cvm.Doc.Texts[0].Text == "Smoke";
            cvm.Spacing = 30;
            cvm.Radius = 40;
            cvm.BackgroundKind = cvm.BackgroundKinds.First(b => b.Value == PICTUREit.Core.Collage.CollageBackground.Gradient);
            cvm.SetColor2Command.Execute("#F472B6");
            cvm.SelectedFormat = cvm.Formats.First(f => f.Key == "CollageFmtStory");
            ok &= cvm.Doc.Height == 3840 && cvm.IsGradient;
            cvm.Freeform = true;
            ok &= cvm.Doc.Freeform;
            cvm.PlaceCell(0, 0.1, 0.1, 0.5, 0.4, 12);
            ok &= Math.Abs(cvm.Doc.Cells[0].Rotation - 12) < 1e-6;
            cvm.UndoCommand.Execute(null);
            ok &= cvm.Doc.Cells[0].Rotation != 12;
            cvm.RedoCommand.Execute(null);
            ok &= Wait(() => cvm.Preview is not null, 10000);
            Pump(400);
            var canvas = collage.GetVisualDescendants().OfType<CollageCanvas>().First();
            ok &= canvas.Bounds.Width > 100;

            var target = Path.Combine(folder, "collage_smoke.jpg");
            CollageViewModel.ExportTo(cvm.Doc with { Width = 600, Height = 900 }, target, PICTUREit.Core.Imaging.OutputFormat.Jpeg);
            using (var codec = SkiaSharp.SKCodec.Create(target))
            {
                ok &= codec is not null && codec.Info.Width == 600 && codec.Info.Height == 900;
            }

            var project = Path.Combine(folder, "smoke" + PICTUREit.Core.Collage.CollageDocument.Extension);
            cvm.Doc.Save(project);
            collage.Close();
            var reopened = CollageWindow.Open([project], window);
            var rvm = (CollageViewModel)reopened.DataContext!;
            ok &= rvm.Doc.Freeform && rvm.Doc.Texts.Length == 1 && rvm.ProjectPath == project;
            ok &= Wait(() => rvm.Preview is not null, 10000);
            reopened.Close();
            Pump(200);
            Console.WriteLine($"  collage ok={ok}");
            return ok;
        });

        Step("0.1.1 collage: 12 pictures, own format, layers, text handles, transparency, colours", () =>
        {
            var sources = Directory.GetFiles(folder).Where(f => PICTUREit.Core.Imaging.SupportedFormats.IsImage(f) && !f.Contains("_")).ToList();
            var many = new List<string>();
            for (var i = 0; many.Count < 12; i++)
            {
                var copy = Path.Combine(folder, $"many{i:00}" + Path.GetExtension(sources[i % sources.Count]));
                File.Copy(sources[i % sources.Count], copy, true);
                many.Add(copy);
            }

            var collage = CollageWindow.Open(many, window);
            var cvm = (CollageViewModel)collage.DataContext!;
            var ok = Wait(() => cvm.Preview is not null, 15000);
            var twelve = cvm.Doc.Cells.Length == 12 && cvm.Doc.PictureCount == 12 && cvm.Templates.Count == 3 && cvm.SlotCount == 12;
            // Own format
            cvm.SelectedFormat = CollageViewModel.CustomFormat;
            cvm.CustomWidth = 1500;
            cvm.CustomHeight = 900;
            var custom = cvm.IsCustomFormat && cvm.Doc.Width == 1500 && cvm.Doc.Height == 900;
            // Free layout: more frames, layers
            cvm.Freeform = true;
            cvm.SlotCount = 14;
            var frames = cvm.Doc.Cells.Length == 14;
            var first = cvm.Doc.Cells[0].Path;
            cvm.Select(0, -1);
            cvm.BringToFrontCommand.Execute(null);
            var front = cvm.Doc.Cells[^1].Path == first && cvm.SelectedCell == cvm.Doc.Cells.Length - 1;
            cvm.SendBackwardCommand.Execute(null);
            var backward = cvm.Doc.Cells[^2].Path == first;
            cvm.SendToBackCommand.Execute(null);
            var back = cvm.Doc.Cells[0].Path == first;
            // Text with handles (scale and rotate as the canvas does), switches
            cvm.AddTextCommand.Execute(null);
            cvm.TextContent = "Layer";
            cvm.ResizeText(cvm.SelectedText, 0.15);
            cvm.RotateText(cvm.SelectedText, -30);
            cvm.TextBold = false;
            var text = Math.Abs(cvm.Doc.Texts[0].Size - 0.15) < 1e-6 && Math.Abs(cvm.Doc.Texts[0].Rotation + 30) < 1e-6 && !cvm.Doc.Texts[0].Bold;
            cvm.TextColorValue = Avalonia.Media.Color.Parse("#FF8800");
            text &= cvm.Doc.Texts[0].Color == "#FF8800";
            // Background: transparent, own colour
            cvm.BackgroundKind = cvm.BackgroundKinds.First(b => b.Value == PICTUREit.Core.Collage.CollageBackground.Transparent);
            var transparent = cvm.IsTransparent && !cvm.UsesColor1;
            Wait(() => cvm.Preview is not null, 5000);
            Pump(800);
            Shot(collage, "30-collage-transparent-text");
            cvm.BackgroundKind = cvm.BackgroundKinds.First(b => b.Value == PICTUREit.Core.Collage.CollageBackground.Color);
            cvm.Color1Value = Avalonia.Media.Color.Parse("#123456");
            var colour = cvm.Doc.Color1 == "#123456";
            cvm.Select(-1, -1);
            Pump(600);
            Shot(collage, "31-collage-colour");
            // Layers panel with a selected picture: scroll the right panel to the end.
            cvm.Select(0, -1);
            Pump(400);
            var right = collage.GetVisualDescendants().OfType<ScrollViewer>().LastOrDefault(s => s.IsEffectivelyVisible && s.Extent.Height > s.Viewport.Height);
            if (right is not null)
            {
                for (var i = 0; i < 3; i++)
                {
                    right.Offset = new Vector(0, right.Extent.Height);
                    Pump(200);
                }
            }

            Shot(collage, "32-collage-layers");
            if (right is not null)
            {
                Console.WriteLine($"  right panel {right.Bounds} viewport {right.Viewport} extent {right.Extent} offset {right.Offset} client {collage.ClientSize}");
            }
            var cut = collage.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Parent is UniformGrid)
                .Where(b => b.Content is Control c && c.DesiredSize.Width > b.Bounds.Width - b.Padding.Left - b.Padding.Right + 1).ToList();
            Console.WriteLine($"  collage window {collage.WindowState} {collage.Bounds.Width}x{collage.Bounds.Height}, cut buttons {cut.Count}");
            colour &= cut.Count == 0 && collage.WindowState == WindowState.Maximized;
            cvm.Select(-1, -1);
            var target = Path.Combine(folder, "collage_alpha.png");
            CollageViewModel.ExportTo(cvm.Doc with { Background = PICTUREit.Core.Collage.CollageBackground.Transparent, Width = 300, Height = 200 }, target, PICTUREit.Core.Imaging.OutputFormat.Png);
            using (var exported = SKBitmap.Decode(target))
            {
                transparent &= exported is not null && exported.Pixels.Any(px => px.Alpha == 0);
            }

            collage.Close();
            Pump(200);
            Console.WriteLine($"  twelve {twelve} custom {custom} frames {frames} front {front} backward {backward} back {back} text {text} transparent {transparent} colour {colour}");
            return ok && twelve && custom && frames && front && backward && back && text && transparent && colour;
        });

        // ---- one job from an Explorer multi-selection (one process per file → forwarded requests)
        Step("request hub merges a multi-selection", () =>
        {
            var received = new List<PICTUREit.Core.Cli.CommandLine>();
            RequestHub.Attach(r => { lock (received) received.Add(r); });
            foreach (var f in new[] { "a.webp", "b.webp", "c.webp" })
            {
                RequestHub.Enqueue(PICTUREit.Core.Cli.CommandLine.Parse(["--convert", "jpg", Path.Combine(folder, f)]));
            }

            RequestHub.Enqueue(PICTUREit.Core.Cli.CommandLine.Parse(["--compress", "web", Path.Combine(folder, "d.png")]));
            Thread.Sleep(700);
            RequestHub.Enqueue(PICTUREit.Core.Cli.CommandLine.Parse([Path.Combine(folder, "e.jpg")]));
            lock (received)
            {
                Console.WriteLine("  requests: " + string.Join(" | ", received.Select(r => $"{r.Action}:{r.Files.Count}")));
                return received.Count == 3 && received[0].Files.Count == 3 && received[1].Action == PICTUREit.Core.Cli.CliAction.Compress
                       && received[2].Action == PICTUREit.Core.Cli.CliAction.Open;
            }
        });

        // ---- 0.1.3 keyboard overview (F1), interface elements, middle click scroll
        Step("0.1.3 F1 overview, interface elements hide buttons", () =>
        {
            vm.ToggleShortcutsCommand.Execute(null);
            Pump(400);
            Shot(window, "65-shortcuts-overlay");
            var ok = vm.ShowShortcuts;
            _ = vm.EscapeAsync();
            Pump(200);
            ok &= !vm.ShowShortcuts;
            AppServices.Settings.ShowDeleteButton = false;
            AppServices.Settings.ShowZoomControls = false;
            vm.RefreshUiElements();
            Pump(300);
            ok &= !window.GetVisualDescendants().OfType<Slider>().Any(s => s.Name == "ZoomSlider" && s.IsEffectivelyVisible);
            ok &= !window.GetVisualDescendants().OfType<Button>().Any(b => b.Command == vm.DeleteCommand && b.IsEffectivelyVisible);
            AppServices.Settings.ShowDeleteButton = true;
            AppServices.Settings.ShowZoomControls = true;
            vm.RefreshUiElements();
            Pump(300);
            ok &= window.GetVisualDescendants().OfType<Slider>().Any(s => s.Name == "ZoomSlider" && s.IsEffectivelyVisible);
            return ok;
        });

        // ---- 0.1.2 resize dialog: three buttons fit, switch and radios centred
        Step("0.1.2 resize dialog", () =>
        {
            if (vm.CurrentPath is not { } current)
            {
                return false;
            }

            var rvm = new ResizeViewModel(current, 800, 600, false);
            _ = ResizeDialog.ShowAsync(window, rvm);
            Pump(600);
            var dlg = window.OwnedWindows.LastOrDefault();
            if (dlg is null)
            {
                return false;
            }

            Shot(dlg, "56-resize-dialog");
            var buttons = dlg.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Parent is UniformGrid).ToList();
            var fits = buttons.Count == 3 && buttons.All(b =>
            {
                var r = b.TranslatePoint(new Point(b.Bounds.Width, 0), dlg)!.Value.X;
                return r <= dlg.Bounds.Width - 20 && (b.Content is not Control c || c.Bounds.Width + 0.5 >= c.DesiredSize.Width - c.Margin.Left - c.Margin.Right);
            });
            var equal = buttons.Select(b => Math.Round(b.Bounds.Width)).Distinct().Count() == 1;
            foreach (var b in buttons)
            {
                if (b.Content is Control c)
                {
                    Console.WriteLine($"  button {b.Bounds.Width:0} content {c.Bounds.Width:0}/{c.DesiredSize.Width:0} right {b.TranslatePoint(new Point(b.Bounds.Width, 0), dlg)!.Value.X:0}");
                }
            }
            Console.WriteLine($"  resize buttons {string.Join(", ", buttons.Select(b => b.Bounds.Width.ToString("0")))} dialog {dlg.Bounds.Width}");
            dlg.Close();
            Pump(200);
            return fits && equal;
        });

        // ---- settings
        Step("settings", () =>
        {
            _ = vm.OpenSettingsCommand.ExecuteAsync(null);
            Pump(800);
            Shot(window, "40-settings-quick");
            var scroll = window.GetVisualDescendants().OfType<SettingsView>().First().GetVisualDescendants().OfType<ScrollViewer>().First();
            for (var y = 0; y <= 4000; y += 400)
            {
                scroll.Offset = new Vector(0, y);
                Pump(60);
            }

            if (window.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Text == Loc.T("SetDiagnostics")) is { } diag &&
                diag.TranslatePoint(default, scroll) is { } at)
            {
                scroll.Offset = new Vector(0, Math.Max(0, scroll.Offset.Y + at.Y - 60));
                Pump(300);
                Shot(window, "41-settings-diagnostics");
            }

            if (window.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Text == Loc.T("SetShortcuts")) is { } keys &&
                keys.TranslatePoint(default, scroll) is { } kat)
            {
                scroll.Offset = new Vector(0, Math.Max(0, scroll.Offset.Y + kat.Y - 60));
                Pump(300);
                Shot(window, "42-settings-keyboard");
            }

            // 0.1.3: middle click scrolls the settings like a browser.
            var y0 = scroll.Offset.Y;
            PICTUREit.App.Behaviors.MiddleClickScroll.Start(scroll, new Point(400, 300));
            PICTUREit.App.Behaviors.MiddleClickScroll.MoveTo(new Point(400, 200));
            for (var i = 0; i < 10; i++)
            {
                PICTUREit.App.Behaviors.MiddleClickScroll.Tick();
            }

            var scrolled = scroll.Offset.Y < y0 || y0 == 0;
            PICTUREit.App.Behaviors.MiddleClickScroll.Stop();
            if (!scrolled || PICTUREit.App.Behaviors.MiddleClickScroll.IsActive)
            {
                Fail("middle click scroll");
            }

            foreach (var (text, name) in new[] { ("SetUiElements", "43-settings-interface"), ("SetTransparency", "44-settings-appearance"), ("SetHardware", "45-settings-performance"), ("SetUpdates", "46-settings-updates"), ("SetGalleryFolder", "47-settings-viewer") })
            {
                if (window.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Text == Loc.T(text)) is { } block && block.TranslatePoint(default, scroll) is { } p)
                {
                    scroll.Offset = new Vector(0, Math.Max(0, scroll.Offset.Y + p.Y - 80));
                    Pump(300);
                    Shot(window, name);
                }
            }

            // All settings buttons share one width.
            var widths = window.GetVisualDescendants().OfType<SettingsView>().First().GetVisualDescendants().OfType<Button>()
                .Where(b => b.Classes.Contains("std") && b.IsEffectivelyVisible).Select(b => Math.Round(b.Bounds.Width)).Where(w => w > 0).Distinct().ToList();
            Console.WriteLine("  settings button widths: " + string.Join(", ", widths));
            if (widths.Count != 1)
            {
                Fail("settings buttons differ in width");
            }

            vm.BackCommand.Execute(null);
            Pump(300);
            return true;
        });

        // ---- full screen and back
        Step("0.1.5 settings: slideshow card", () =>
        {
            _ = vm.OpenSettingsCommand.ExecuteAsync(null);
            Pump(800);
            var sv = (SettingsViewModel)window.GetVisualDescendants().OfType<SettingsView>().First().DataContext!;
            sv.SlideDuration = 2.5;
            var ok = Math.Abs(AppServices.Settings.SlideDuration - 2.5) < 1e-9;
            sv.SlideDuration = 500;
            ok &= Math.Abs(AppServices.Settings.SlideDuration - 60) < 1e-9;
            sv.SlideDuration = 4;
            sv.SlideTransitionChoice = sv.SlideTransitionChoices.First(c => c.Value == PICTUREit.Core.Slideshow.SlideTransition.WipeLeft);
            ok &= AppServices.Settings.SlideshowOptions().Transition == PICTUREit.Core.Slideshow.SlideTransition.WipeLeft;
            sv.SlideTransitionChoice = sv.SlideTransitionChoices.First(c => c.Value == PICTUREit.Core.Slideshow.SlideTransition.Crossfade);
            ShotAt(window, Loc.T("SetSlideshow"), "77-settings-slideshow");
            vm.CloseSettingsCommand.Execute(null);
            Pump(300);
            Console.WriteLine($"  slideshow settings ok {ok}");
            return ok;
        });

        Step("full screen", () =>
        {
            window.ToggleFullScreen();
            Pump(300);
            window.ToggleFullScreen();
            Pump(300);
            return window.WindowState != WindowState.FullScreen;
        });
        CheckToast(vm);
    }

    /// <summary>True when Avalonia's UI dispatcher singleton already exists (checked by reflection, no side effects).</summary>
    private static bool DispatcherCreated() =>
        typeof(Dispatcher).GetFields(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
            .Where(f => f.FieldType == typeof(Dispatcher))
            .Any(f => f.GetValue(null) is not null);

    private static void Step(string name, Func<bool> action)
    {
        var started = DateTime.UtcNow;
        bool ok;
        try
        {
            ok = action();
        }
        catch (Exception e)
        {
            Console.WriteLine($"  {name}: {e}");
            ok = false;
        }

        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name} ({(DateTime.UtcNow - started).TotalMilliseconds:0} ms)");
        if (!ok)
        {
            Fail(name);
        }
    }

    private static void CheckToast(MainViewModel vm)
    {
        if (vm.ToastIsError && vm.Toast is { } text)
        {
            Fail("error toast: " + text);
        }
    }

    private static void Fail(string message) => Failures.Add(message);

    /// <summary>Screenshot for the review (only with PICTUREIT_SHOTS set).</summary>
    private static readonly string? Shots = Environment.GetEnvironmentVariable("PICTUREIT_SHOTS");

    /// <summary>Scrolls the panel that holds this text to it, then takes the screenshot.</summary>
    private static void ShotAt(Window window, string text, string name)
    {
        var block = window.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Text == text && t.IsEffectivelyVisible);
        if (block?.FindAncestorOfType<ScrollViewer>() is { } scroll && block.TranslatePoint(default, scroll) is { } at)
        {
            scroll.Offset = new Vector(0, Math.Max(0, scroll.Offset.Y + at.Y - 20));
            Pump(300);
        }

        Shot(window, name);
    }

    private static void Shot(Window window, string name)
    {
        if (Shots is null)
        {
            return;
        }

        Directory.CreateDirectory(Shots);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.SystemIdle);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, name + ".png"));
    }

    private static void Pump(int ms)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < end)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
    }

    private static bool Wait(Func<bool> condition, int ms = 10000)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < end)
        {
            Dispatcher.UIThread.RunJobs();
            if (condition())
            {
                return true;
            }

            Thread.Sleep(10);
        }

        return false;
    }

    /// <summary>Test images: photo-like JPEG, PNG with alpha, DDS (DXT1) and TGA.</summary>
    private static List<string> CreateImages(string folder)
    {
        var result = new List<string>();
        using (var bitmap = new SKBitmap(1600, 1000))
        {
            using (var canvas = new SKCanvas(bitmap))
            using (var paint = new SKPaint { IsAntialias = true })
            {
                paint.Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(1600, 1000),
                    [new SKColor(30, 60, 120), new SKColor(220, 140, 60)], SKShaderTileMode.Clamp);
                canvas.DrawRect(0, 0, 1600, 1000, paint);
                paint.Shader = null;
                var rng = new Random(5);
                for (var i = 0; i < 40; i++)
                {
                    paint.Color = new SKColor((byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256), 200);
                    canvas.DrawCircle(rng.Next(1600), rng.Next(1000), rng.Next(20, 120), paint);
                }
            }

            result.Add(Save(folder, "photo.jpg", bitmap, SKEncodedImageFormat.Jpeg));
        }

        using (var alpha = new SKBitmap(new SKImageInfo(256, 256, SKColorType.Bgra8888, SKAlphaType.Premul)))
        {
            using (var canvas = new SKCanvas(alpha))
            using (var paint = new SKPaint { Color = new SKColor(255, 0, 0, 128), IsAntialias = true })
            {
                canvas.Clear(SKColors.Transparent);
                canvas.DrawCircle(128, 128, 100, paint);
            }

            result.Add(Save(folder, "alpha.png", alpha, SKEncodedImageFormat.Png));
        }

        // DDS, DXT1, 64 × 64 with stripes
        var dds = new byte[128 + 16 * 16 * 8];
        "DDS "u8.CopyTo(dds);
        BinaryPrimitives.WriteUInt32LittleEndian(dds.AsSpan(4), 124);
        BinaryPrimitives.WriteUInt32LittleEndian(dds.AsSpan(8), 0x1007);
        BinaryPrimitives.WriteUInt32LittleEndian(dds.AsSpan(12), 64);
        BinaryPrimitives.WriteUInt32LittleEndian(dds.AsSpan(16), 64);
        BinaryPrimitives.WriteUInt32LittleEndian(dds.AsSpan(76), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(dds.AsSpan(80), 0x4);
        "DXT1"u8.CopyTo(dds.AsSpan(84));
        BinaryPrimitives.WriteUInt32LittleEndian(dds.AsSpan(108), 0x1000);
        for (var b = 0; b < 256; b++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(dds.AsSpan(128 + b * 8), (ushort)(b % 2 == 0 ? 0xF800 : 0x07E0));
            BinaryPrimitives.WriteUInt16LittleEndian(dds.AsSpan(130 + b * 8), 0x001F);
            BinaryPrimitives.WriteUInt32LittleEndian(dds.AsSpan(132 + b * 8), 0x55AA55AA);
        }

        var ddsPath = Path.Combine(folder, "texture.dds");
        File.WriteAllBytes(ddsPath, dds);
        result.Add(ddsPath);

        // TGA, 24-bit uncompressed, 32 × 16
        var tga = new byte[18 + 32 * 16 * 3];
        tga[2] = 2;
        BinaryPrimitives.WriteUInt16LittleEndian(tga.AsSpan(12), 32);
        BinaryPrimitives.WriteUInt16LittleEndian(tga.AsSpan(14), 16);
        tga[16] = 24;
        for (var i = 18; i < tga.Length; i++)
        {
            tga[i] = (byte)(i * 7);
        }

        var tgaPath = Path.Combine(folder, "sprite.tga");
        File.WriteAllBytes(tgaPath, tga);
        result.Add(tgaPath);
        return result;
    }

    private static string Save(string folder, string name, SKBitmap bitmap, SKEncodedImageFormat format)
    {
        var path = Path.Combine(folder, name);
        using var data = bitmap.Encode(format, 92);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }
}
