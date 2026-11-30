using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using PICTUREit.App.Localization;
using PICTUREit.App.Services;
using PICTUREit.Core.Slideshow;

namespace PICTUREit.App.Views;

/// <summary>
/// Full-screen slideshow. Keys: ← → (and wheel) previous / next, Space pause, Home / End, F11 window / full screen, Esc close.
/// A click on the picture goes on; the control bar shows while the mouse moves.
/// </summary>
public partial class SlideshowWindow : Window
{
    private readonly DispatcherTimer _hide;
    private Point? _lastMouse;

    public SlideshowWindow()
    {
        InitializeComponent();
        _hide = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _hide.Tick += (_, _) => ShowBar(false);
        PrevButton.Click += (_, _) => Player.Step(-1);
        NextButton.Click += (_, _) => Player.Step(1);
        PlayButton.Click += (_, _) => TogglePause();
        FullButton.Click += (_, _) => ToggleFullScreen();
        CloseButton.Click += (_, _) => Close();
        Player.PositionChanged += (i, n) => Counter.Text = $"{i + 1} / {n}";
        Player.Finished += () => Dispatcher.UIThread.Post(Close);
        Player.PointerPressed += (_, e) =>
        {
            var p = e.GetCurrentPoint(Player).Properties;
            if (p.IsLeftButtonPressed)
            {
                Player.Step(1);
            }
            else if (p.IsRightButtonPressed)
            {
                Player.Step(-1);
            }
        };
        PointerMoved += (_, e) =>
        {
            // Small jitter does not count as movement.
            var at = e.GetPosition(this);
            if (_lastMouse is { } last && Math.Abs(at.X - last.X) + Math.Abs(at.Y - last.Y) < 3)
            {
                return;
            }

            _lastMouse = at;
            ShowBar(true);
        };
        PointerWheelChanged += (_, e) =>
        {
            Player.Step(e.Delta.Y > 0 ? -1 : 1);
            e.Handled = true;
        };
        KeyDown += OnKey;
        Closed += (_, _) =>
        {
            _hide.Stop();
            Player.Stop();
        };
        ThemeService.Track(this);
    }

    /// <summary>Starts a slideshow of files and folders (folders: their supported pictures).</summary>
    public static SlideshowWindow? Start(IEnumerable<string> paths, int startIndex = 0, Window? owner = null, Action<string>? error = null)
    {
        var settings = AppServices.Settings;
        var options = settings.SlideshowOptions();
        var expanded = new List<string>();
        foreach (var p in paths)
        {
            if (Directory.Exists(p))
            {
                expanded.AddRange(SlideshowSources.FromFolder(p, options.IncludeSubfolders));
            }
            else
            {
                expanded.Add(p);
            }
        }

        var start = startIndex >= 0 && startIndex < expanded.Count ? expanded[startIndex] : null;
        var files = SlideshowSources.Prepare(expanded, options.Shuffle);
        if (files.Count == 0)
        {
            error?.Invoke(Loc.T("SlideNoPictures"));
            return null;
        }

        var index = start is null ? 0 : Math.Max(0, files.FindIndex(f => string.Equals(f, start, StringComparison.OrdinalIgnoreCase)));
        var window = new SlideshowWindow();
        window.Opened += (_, _) =>
        {
            window.WindowState = WindowState.FullScreen;
            Dispatcher.UIThread.Post(() => window.Player.Start(files, options.Shuffle ? 0 : index, options), DispatcherPriority.Loaded);
            window.Focus();
        };
        if (owner is not null)
        {
            window.Show(owner);
        }
        else
        {
            window.Show();
        }

        window.Activate();
        return window;
    }

    private void TogglePause()
    {
        Player.TogglePause();
        PauseIcon.IsVisible = !Player.IsPaused;
        PlayIcon.IsVisible = Player.IsPaused;
        ToolTip.SetTip(PlayButton, Loc.T(Player.IsPaused ? "SlidePlay" : "SlidePause"));
        ShowBar(true);
    }

    private void ToggleFullScreen() => WindowState = WindowState == WindowState.FullScreen ? WindowState.Normal : WindowState.FullScreen;

    private void ShowBar(bool show)
    {
        Bar.Opacity = show ? 1 : 0;
        Bar.IsHitTestVisible = show;
        Cursor = show ? Cursor.Default : new Cursor(StandardCursorType.None);
        _hide.Stop();
        if (show && !Player.IsPaused && !Bar.IsPointerOver)
        {
            _hide.Start();
        }
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                Close();
                break;
            case Key.Right or Key.Down or Key.PageDown or Key.Enter:
                Player.Step(1);
                break;
            case Key.Left or Key.Up or Key.PageUp or Key.Back:
                Player.Step(-1);
                break;
            case Key.Space or Key.P:
                TogglePause();
                break;
            case Key.Home:
                Player.GoTo(0);
                break;
            case Key.End:
                Player.GoTo(Player.Count - 1);
                break;
            case Key.F11 or Key.F:
                ToggleFullScreen();
                break;
            default:
                return;
        }

        e.Handled = true;
    }
}
