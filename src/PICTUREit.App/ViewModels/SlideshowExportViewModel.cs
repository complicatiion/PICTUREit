using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PICTUREit.App.Localization;
using PICTUREit.App.Services;
using PICTUREit.Core.Diagnostics;
using PICTUREit.Core.Slideshow;

namespace PICTUREit.App.ViewModels;

/// <summary>
/// "Slideshow" part of the convert dialog: the pictures of the list as an MP4 video (Windows Media Foundation, H.264).
/// The slideshow settings are the start values; changes here apply to this video only.
/// </summary>
public sealed partial class SlideshowExportViewModel : ObservableObject
{
    private readonly Func<IReadOnlyList<string>> _files;
    private CancellationTokenSource? _cts;

    public SlideshowExportViewModel(Func<IReadOnlyList<string>> files)
    {
        _files = files;
        var o = AppServices.Settings.SlideshowOptions();
        _duration = o.Duration;
        _transitionDuration = o.TransitionDuration;
        _transitionsEnabled = o.TransitionsEnabled;
        _kenBurns = o.KenBurns;
        _showName = o.ShowFileName;
        _shuffle = o.Shuffle;
        Transitions = TransitionChoices();
        _transition = Transitions.FirstOrDefault(t => t.Value == o.Transition) ?? Transitions[1];
        Backgrounds = [new(SlideBackground.Black, "SlideBgBlack"), new(SlideBackground.Blurred, "SlideBgBlurred")];
        _background = Backgrounds.First(b => b.Value == o.Background);
        Resolutions = [new(720, "720p (HD)", false), new(1080, "1080p (Full HD)", false), new(1440, "1440p (QHD)", false), new(2160, "2160p (4K)", false)];
        _resolution = Resolutions[1];
        Aspects = [new("16:9", "16:9", false), new("4:3", "4:3", false), new("1:1", "1:1", false), new("9:16", "9:16", false)];
        _aspect = Aspects[0];
        Rates = [new(30, "30 fps", false), new(60, "60 fps", false)];
        _rate = Rates[0];
        Qualities = [new(0, "SlideQStandard"), new(1, "SlideQHigh"), new(2, "SlideQVeryHigh")];
        _quality = Qualities[1];
        var first = files().FirstOrDefault();
        var folder = first is null ? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos) : Path.GetDirectoryName(first)!;
        _target = Path.Combine(folder, Loc.T("SlideFileName") + ".mp4");
    }

    public static IReadOnlyList<LocChoice<SlideTransition>> TransitionChoices() =>
        Enum.GetValues<SlideTransition>().Select(t => new LocChoice<SlideTransition>(t, "SlideTr." + t)).ToList();

    public IReadOnlyList<LocChoice<SlideTransition>> Transitions { get; }

    public IReadOnlyList<LocChoice<SlideBackground>> Backgrounds { get; }

    public IReadOnlyList<LocChoice<int>> Resolutions { get; }

    public IReadOnlyList<LocChoice<string>> Aspects { get; }

    public IReadOnlyList<LocChoice<int>> Rates { get; }

    public IReadOnlyList<LocChoice<int>> Qualities { get; }

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(LengthText))] private double _duration;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(LengthText))] private double _transitionDuration;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(LengthText))] private bool _transitionsEnabled;
    [ObservableProperty] private LocChoice<SlideTransition> _transition;
    [ObservableProperty] private bool _kenBurns;
    [ObservableProperty] private bool _showName;
    [ObservableProperty] private bool _shuffle;
    [ObservableProperty] private LocChoice<SlideBackground> _background;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(LengthText))] private LocChoice<int> _resolution;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(LengthText))] private LocChoice<string> _aspect;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(LengthText))] private LocChoice<int> _rate;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(LengthText))] private LocChoice<int> _quality;
    [ObservableProperty] private string _target;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit), nameof(ShowStart))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    private bool _isRunning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowStart))]
    [NotifyCanExecuteChangedFor(nameof(OpenFolderCommand))]
    private bool _isDone;

    [ObservableProperty] private double _progress;
    [ObservableProperty] private string _summary = "";

    public bool CanEdit => !IsRunning;

    public bool ShowStart => !IsRunning;

    public SlideshowOptions Options => new SlideshowOptions
    {
        Duration = Duration,
        TransitionDuration = TransitionDuration,
        TransitionsEnabled = TransitionsEnabled,
        Transition = Transition.Value,
        KenBurns = KenBurns,
        ShowFileName = ShowName,
        Shuffle = Shuffle,
        Background = Background.Value,
        Loop = false
    }.Normalize();

    /// <summary>Frame size: the resolution is the short side (2160p = 3840 × 2160, 9:16 = 1080 × 1920).</summary>
    public (int Width, int Height) FrameSize
    {
        get
        {
            var shortSide = Resolution.Value;
            var (a, b) = Aspect.Value switch { "4:3" => (4, 3), "1:1" => (1, 1), "9:16" => (9, 16), _ => (16, 9) };
            var w = a >= b ? shortSide * a / b : shortSide;
            var h = a >= b ? shortSide : shortSide * b / a;
            return (w & ~1, h & ~1);
        }
    }

    /// <summary>Length and size estimate of the video.</summary>
    public string LengthText
    {
        get
        {
            var seconds = new SlideTimeline(_files().Count, Options).Total;
            var (w, h) = FrameSize;
            var bytes = (long)(SlideshowVideoOptions.BitrateFor(w, h, Rate.Value, Quality.Value) / 8.0 * seconds);
            return Loc.F("SlideLength", TimeSpan.FromSeconds(Math.Round(seconds)).ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss"),
                $"{w} × {h}", ConvertViewModel.Bytes(bytes));
        }
    }

    public string CountText => Loc.F("ConvCount", _files().Count);

    private bool CanStart() => !IsRunning && _files().Count > 0;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task Start()
    {
        if (!OperatingSystem.IsWindows())
        {
            Summary = Loc.T("SlideWindowsOnly");
            return;
        }

        var files = SlideshowSources.Prepare(_files(), Shuffle);
        if (files.Count == 0)
        {
            Summary = Loc.T("SlideNoPictures");
            return;
        }

        var target = Path.ChangeExtension(Target, ".mp4");
        var (w, h) = FrameSize;
        var video = new SlideshowVideoOptions { Width = w, Height = h, Fps = Rate.Value, Bitrate = SlideshowVideoOptions.BitrateFor(w, h, Rate.Value, Quality.Value) };
        var options = Options;
        IsRunning = true;
        IsDone = false;
        Progress = 0;
        Summary = Loc.T("SlideRendering");
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        var progress = new Progress<double>(p => Progress = p);
        var started = DateTime.UtcNow;
        try
        {
            await Task.Run(() =>
            {
                using var sink = new PICTUREit.Platform.Windows.Media.Mp4Writer(target, w, h, video.Fps, video.Bitrate);
                SlideshowVideo.Render(files, options, video, sink, progress, token);
            }, token);
            IsDone = true;
            Progress = 1;
            Summary = Loc.F("SlideDone", Path.GetFileName(target), ConvertViewModel.Bytes(new FileInfo(target).Length),
                (DateTime.UtcNow - started).ToString(@"m\:ss"));
            Log.Info($"Slideshow video: {files.Count} pictures, {w}x{h}@{video.Fps}, {target}");
        }
        catch (OperationCanceledException)
        {
            Summary = Loc.T("ConvCanceled");
            TryDelete(target);
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or DllNotFoundException or EntryPointNotFoundException)
        {
            // Windows N without the Media Feature Pack, or no H.264 encoder.
            Log.Warn("Slideshow video: " + e.Message);
            Summary = Loc.F("SlideNoEncoder", e.Message);
            TryDelete(target);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Summary = Loc.F("ErrSave", e.Message);
            TryDelete(target);
        }
        finally
        {
            IsRunning = false;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Debug("Slideshow delete", e);
        }
    }

    [RelayCommand]
    private void Cancel() => _cts?.Cancel();

    private bool CanOpenFolder() => IsDone;

    [RelayCommand(CanExecute = nameof(CanOpenFolder))]
    private void OpenFolder()
    {
        if (OperatingSystem.IsWindows() && File.Exists(Target))
        {
            PICTUREit.Platform.Windows.Shell.ShellActions.ShowInExplorer(Path.ChangeExtension(Target, ".mp4"));
        }
    }

    /// <summary>Plays the result with the app Windows uses for MP4.</summary>
    [RelayCommand(CanExecute = nameof(CanOpenFolder))]
    private void Play()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.ChangeExtension(Target, ".mp4")) { UseShellExecute = true });
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Summary = e.Message;
        }
    }

    public void Refresh() => OnPropertyChanged(string.Empty);
}
