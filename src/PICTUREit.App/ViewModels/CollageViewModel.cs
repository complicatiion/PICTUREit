using System.Collections.Immutable;
using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PICTUREit.App.Localization;
using PICTUREit.App.Services;
using PICTUREit.Core.Collage;
using PICTUREit.Core.Diagnostics;
using PICTUREit.Core.Imaging;
using SkiaSharp;

namespace PICTUREit.App.ViewModels;

/// <summary>Layout tile in the template list (schematic preview).</summary>
public sealed partial class CollageTemplateItem : ObservableObject
{
    public required CollageTemplate Template { get; init; }

    public required Bitmap Preview { get; init; }

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>Colour swatch (background, text).</summary>
public sealed record ColorSwatch(string Hex)
{
    public IBrush Brush { get; } = new SolidColorBrush(Color.Parse(Hex));
}

/// <summary>Canvas size choice: aspect ratio with the export size in pixels.</summary>
public sealed record CollageFormat(string Key, int Width, int Height)
{
    /// <summary>"Own format" entry: width and height come from the two input fields.</summary>
    public bool IsCustom => Width <= 0;

    public string Name => Loc.T(Key);

    /// <summary>Resolution, right-aligned in the dropdown (empty for the own format).</summary>
    public string SizeText => IsCustom ? "" : $"{Width} × {Height}";

    public string Label => IsCustom ? Name : Name + $"  ·  {Width} × {Height}";
}

/// <summary>
/// The collage maker: pictures, layout template or free layout, spacing, corners, background, text; preview, undo,
/// export (JPG/PNG/WebP) and project files (.picollage). Pictures stay files on disk; nothing leaves the computer.
/// </summary>
public sealed partial class CollageViewModel : ObservableObject, IDisposable
{
    private const int PreviewLonger = 1400;
    private const int CacheLonger = 1800;

    private readonly Dictionary<string, SKBitmap?> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _loading = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<CollageDocument> _history = [];
    private int _historyIndex;
    private string? _lastKey;
    private DateTime _lastTime;
    private CancellationTokenSource? _renderCts;
    private bool _disposed;

    public CollageViewModel(IReadOnlyList<string> files)
    {
        Formats =
        [
            CustomFormat,
            new("CollageFmtSquare", 2048, 2048),
            new("CollageFmtPortrait45", 2160, 2700),
            new("CollageFmtStory", 2160, 3840),
            new("CollageFmtLandscape", 3840, 2160),
            new("CollageFmtPhoto32", 3600, 2400),
            new("CollageFmtPhoto23", 2400, 3600),
            new("CollageFmtA4Portrait", 2480, 3508),
            new("CollageFmtA4Landscape", 3508, 2480)
        ];
        Swatches =
        [
            new("#FFFFFF"), new("#F3F4F6"), new("#111827"), new("#000000"), new("#F5E6D3"), new("#FDE68A"),
            new("#FCA5A5"), new("#F472B6"), new("#A78BFA"), new("#60A5FA"), new("#2563EB"), new("#34D399"),
            new("#065F46"), new("#F97316"), new("#DC2626"), new("#7C3AED"),
            new("#9CA3AF"), new("#4B5563"), new("#B45309"), new("#0EA5E9"), new("#14B8A6"), new("#FB7185")
        ];
        Fonts = [string.Empty, .. SKFontManager.Default.FontFamilies.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).Take(400)];
        BackgroundKinds =
        [
            new LocChoice<CollageBackground>(CollageBackground.Color, "CollageBgColor"),
            new LocChoice<CollageBackground>(CollageBackground.Gradient, "CollageBgGradient"),
            new LocChoice<CollageBackground>(CollageBackground.BlurredPhoto, "CollageBgPhoto"),
            new LocChoice<CollageBackground>(CollageBackground.Transparent, "CollageBgTransparent")
        ];

        Pictures.AddRange(files.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).Take(CollageDocument.MaxPictures));
        var count = Math.Clamp(Pictures.Count, 1, CollageDocument.MaxPictures);
        _slotCount = count;
        var square = Formats[1];
        var doc = new CollageDocument { Width = square.Width, Height = square.Height }.WithTemplate(CollageTemplates.Default(count)).Fill(Pictures);
        _doc = doc;
        _history.Add(doc);
        _selectedFormat = square;
        LoadTemplates();
        Render();
    }

    /// <summary>All pictures added (more than the slots: kept for other templates).</summary>
    public List<string> Pictures { get; } = [];

    public IReadOnlyList<CollageFormat> Formats { get; }

    public IReadOnlyList<ColorSwatch> Swatches { get; }

    public IReadOnlyList<string> Fonts { get; }

    public IReadOnlyList<LocChoice<CollageBackground>> BackgroundKinds { get; }

    public string? ProjectPath { get; private set; }

    public string Title => ProjectPath is null ? Loc.T("CollageTitle") : $"{Path.GetFileNameWithoutExtension(ProjectPath)} – {Loc.T("CollageTitle")}";

    /// <summary>Owner for dialogs (set by the window).</summary>
    public Avalonia.Controls.Window? Owner { get; set; }

    public event Action<string, bool>? Toast;

    // ------------------------------------------------------------------------------------------------ document & history

    [ObservableProperty]
    private CollageDocument _doc;

    private void Change(CollageDocument next, string? key = null)
    {
        if (next == Doc)
        {
            return;
        }

        var now = DateTime.UtcNow;
        if (key is not null && key == _lastKey && (now - _lastTime).TotalMilliseconds < 900 && _historyIndex == _history.Count - 1 && _historyIndex > 0)
        {
            _history[_historyIndex] = next;
        }
        else
        {
            _history.RemoveRange(_historyIndex + 1, _history.Count - _historyIndex - 1);
            _history.Add(next);
            _historyIndex = _history.Count - 1;
        }

        _lastKey = key;
        _lastTime = now;
        SetDoc(next);
    }

    private void SetDoc(CollageDocument next)
    {
        Doc = next;
        if (SelectedCell >= next.Cells.Length)
        {
            SelectedCell = -1;
        }

        if (SelectedText >= next.Texts.Length)
        {
            SelectedText = -1;
        }

        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(string.Empty);
        foreach (var t in Templates)
        {
            t.IsSelected = t.Template.Id == next.TemplateId;
        }

        Render();
    }

    private bool CanUndo() => _historyIndex > 0;

    private bool CanRedo() => _historyIndex < _history.Count - 1;

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo()
    {
        _historyIndex--;
        _lastKey = null;
        SetDoc(_history[_historyIndex]);
    }

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo()
    {
        _historyIndex++;
        _lastKey = null;
        SetDoc(_history[_historyIndex]);
    }

    // ------------------------------------------------------------------------------------------------ preview

    [ObservableProperty]
    private Bitmap? _preview;

    /// <summary>Raised after a new preview (the canvas redraws).</summary>
    public event Action? PreviewChanged;

    public (int Width, int Height) PreviewSize
    {
        get
        {
            var k = Math.Min(1.0, PreviewLonger / (double)Math.Max(Doc.Width, Doc.Height));
            return (Math.Max(1, (int)Math.Round(Doc.Width * k)), Math.Max(1, (int)Math.Round(Doc.Height * k)));
        }
    }

    private void Render()
    {
        if (_disposed)
        {
            return;
        }

        _renderCts?.Cancel();
        var cts = _renderCts = new CancellationTokenSource();
        var doc = Doc;
        var (w, h) = PreviewSize;
        foreach (var path in doc.Cells.Select(c => c.Path).OfType<string>().Distinct())
        {
            EnsureLoaded(path);
        }

        Task.Run(() =>
        {
            if (cts.IsCancellationRequested)
            {
                return;
            }

            SKBitmap rendered;
            lock (_cache)
            {
                rendered = CollageRenderer.Render(doc, w, h, Cached, placeholders: true, token: cts.Token);
            }

            if (cts.IsCancellationRequested)
            {
                rendered.Dispose();
                return;
            }

            var bitmap = BitmapConvert.ToAvalonia(rendered);
            rendered.Dispose();
            Dispatcher.UIThread.Post(() =>
            {
                if (cts.IsCancellationRequested || _disposed)
                {
                    bitmap.Dispose();
                    return;
                }

                var old = Preview;
                Preview = bitmap;
                old?.Dispose();
                PreviewChanged?.Invoke();
            });
        }).Forget("CollageViewModel background job");
    }

    private SKBitmap? Cached(string path) => _cache.TryGetValue(path, out var b) ? b : null;

    /// <summary>Picture size (aspect) for the pan maths of the canvas; null while loading.</summary>
    public (int Width, int Height)? PictureSize(string path)
    {
        lock (_cache)
        {
            return Cached(path) is { } b ? (b.Width, b.Height) : null;
        }
    }

    private void EnsureLoaded(string path)
    {
        lock (_cache)
        {
            if (_cache.ContainsKey(path) || !_loading.Add(path))
            {
                return;
            }
        }

        Task.Run(() =>
        {
            SKBitmap? bitmap = null;
            try
            {
                using var decoded = ImageDecoder.Decode(path, new DecodeOptions { MaxDimension = CacheLonger, ReadMetadata = false });
                bitmap = decoded.Bitmap.Width > CacheLonger || decoded.Bitmap.Height > CacheLonger
                    ? BitmapOps.ResizeToFit(decoded.Bitmap, CacheLonger)
                    : decoded.Bitmap.Copy();
            }
            catch (Exception e)
            {
                Log.Warn($"Collage: cannot read {path}: {e.Message}");
            }

            lock (_cache)
            {
                _cache[path] = bitmap;
                _loading.Remove(path);
            }

            Dispatcher.UIThread.Post(Render);
        }).Forget("CollageViewModel background job");
    }

    // ------------------------------------------------------------------------------------------------ layout

    [ObservableProperty]
    private int _slotCount;

    /// <summary>Largest value of the picture count field.</summary>
    public int MaxPictures => CollageDocument.MaxPictures;

    partial void OnSlotCountChanged(int value)
    {
        value = Math.Clamp(value, 1, CollageDocument.MaxPictures);
        LoadTemplates();
        if (Doc.Freeform)
        {
            // Free layout: more frames land in a cascade over the middle, fewer remove empty frames from the top.
            var cells = Doc.Cells.ToBuilder();
            for (var i = cells.Count; i < value; i++)
            {
                var k = i % 10;
                cells.Add(new CollageCell { X = 0.28 + k * 0.03, Y = 0.28 + k * 0.03, Width = 0.36, Height = 0.36, Rotation = i % 2 == 0 ? -3 : 3 });
            }

            for (var i = cells.Count - 1; i >= 0 && cells.Count > value; i--)
            {
                if (cells[i].Path is null)
                {
                    cells.RemoveAt(i);
                }
            }

            Change(Doc with { Cells = cells.ToImmutable() });
            return;
        }

        if (CollageTemplates.Find(Doc.TemplateId)?.Count != value)
        {
            Change(Doc.WithTemplate(CollageTemplates.Default(value)).Fill(Pictures));
        }
    }

    public ObservableCollection<CollageTemplateItem> Templates { get; } = [];

    private void LoadTemplates()
    {
        foreach (var t in Templates)
        {
            t.Preview.Dispose();
        }

        Templates.Clear();
        foreach (var template in CollageTemplates.For(Math.Clamp(SlotCount, 1, CollageDocument.MaxPictures)))
        {
            Templates.Add(new CollageTemplateItem { Template = template, Preview = Schematic(template), IsSelected = template.Id == Doc.TemplateId });
        }
    }

    /// <summary>Small drawing of a template: grey slots on a light card.</summary>
    private static Bitmap Schematic(CollageTemplate template)
    {
        const int size = 64;
        using var bitmap = new SKBitmap(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            using var fill = new SKPaint { Color = new SKColor(150, 160, 175), IsAntialias = true };
            foreach (var c in template.Cells)
            {
                var r = new SKRect((float)(4 + c.X * 56) + 1.5f, (float)(4 + c.Y * 56) + 1.5f, (float)(4 + (c.X + c.W) * 56) - 1.5f, (float)(4 + (c.Y + c.H) * 56) - 1.5f);
                canvas.DrawRoundRect(r, 2, 2, fill);
            }
        }

        return BitmapConvert.ToAvalonia(bitmap);
    }

    public void SelectTemplate(CollageTemplateItem item) => Change(Doc.WithTemplate(item.Template).Fill(Pictures));

    public bool Freeform
    {
        get => Doc.Freeform;
        set
        {
            if (value == Doc.Freeform)
            {
                return;
            }

            Change(value ? Doc.ToFreeform() : Doc.WithTemplate(CollageTemplates.Default(SlotCount)).Fill(Pictures));
        }
    }

    [ObservableProperty]
    private CollageFormat _selectedFormat;

    /// <summary>The "own format" entry of the dropdown.</summary>
    public static readonly CollageFormat CustomFormat = new("CollageFmtCustom", 0, 0);

    public bool IsCustomFormat => SelectedFormat.IsCustom;

    partial void OnSelectedFormatChanged(CollageFormat value)
    {
        OnPropertyChanged(nameof(IsCustomFormat));
        if (!value.IsCustom)
        {
            Change(Doc with { Width = value.Width, Height = value.Height });
        }
    }

    /// <summary>Own format: canvas width / height in pixels.</summary>
    public int CustomWidth
    {
        get => Doc.Width;
        set => Change(Doc with { Width = Math.Clamp(value, CollageDocument.MinSide, CollageDocument.MaxSide) }, nameof(CustomWidth));
    }

    public int CustomHeight
    {
        get => Doc.Height;
        set => Change(Doc with { Height = Math.Clamp(value, CollageDocument.MinSide, CollageDocument.MaxSide) }, nameof(CustomHeight));
    }

    public int Spacing { get => (int)Math.Round(Doc.Spacing * 1000); set => Change(Doc with { Spacing = Math.Clamp(value / 1000.0, 0, 0.1) }, nameof(Spacing)); }
    public int Margin { get => (int)Math.Round(Doc.Margin * 1000); set => Change(Doc with { Margin = Math.Clamp(value / 1000.0, 0, 0.15) }, nameof(Margin)); }
    public int Radius { get => (int)Math.Round(Doc.Radius * 1000); set => Change(Doc with { Radius = Math.Clamp(value / 1000.0, 0, 0.1) }, nameof(Radius)); }
    public int Frame { get => (int)Math.Round(Doc.Frame * 1000); set => Change(Doc with { Frame = Math.Clamp(value / 1000.0, 0, 0.05) }, nameof(Frame)); }
    public bool Shadow { get => Doc.Shadow; set => Change(Doc with { Shadow = value }); }

    // ------------------------------------------------------------------------------------------------ background

    public LocChoice<CollageBackground>? BackgroundKind
    {
        get => BackgroundKinds.FirstOrDefault(b => b.Value == Doc.Background);
        set
        {
            if (value is not null && value.Value != Doc.Background)
            {
                Change(Doc with { Background = value.Value });
            }
        }
    }

    public bool IsGradient => Doc.Background == CollageBackground.Gradient;

    public bool IsTransparent => Doc.Background == CollageBackground.Transparent;

    public bool UsesColor1 => Doc.Background is CollageBackground.Color or CollageBackground.Gradient;

    /// <summary>Own colours (colour picker) as Avalonia colours.</summary>
    public Color Color1Value
    {
        get => Color.TryParse(Doc.Color1, out var c) ? c : Colors.White;
        set => Change(Doc with { Color1 = Hex(value) }, nameof(Color1Value));
    }

    public Color Color2Value
    {
        get => Color.TryParse(Doc.Color2, out var c) ? c : Colors.Black;
        set => Change(Doc with { Color2 = Hex(value) }, nameof(Color2Value));
    }

    public Color TextColorValue
    {
        get => Color.TryParse(Text?.Color, out var c) ? c : Colors.White;
        set => UpdateText(t => t with { Color = Hex(value) }, nameof(TextColorValue));
    }

    public IBrush TextColorBrush => new SolidColorBrush(TextColorValue);

    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    public IBrush Color1Brush => new SolidColorBrush(Color.Parse(Doc.Color1));

    public IBrush Color2Brush => new SolidColorBrush(Color.Parse(Doc.Color2));

    [RelayCommand]
    private void SetColor1(string hex) => Change(Doc with { Color1 = hex });

    [RelayCommand]
    private void SetColor2(string hex) => Change(Doc with { Color2 = hex });

    public int GradientAngle { get => (int)Math.Round(Doc.GradientAngle); set => Change(Doc with { GradientAngle = value }, nameof(GradientAngle)); }

    // ------------------------------------------------------------------------------------------------ cells

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCell), nameof(CellZoom))]
    private int _selectedCell = -1;

    public bool HasCell => SelectedCell >= 0 && SelectedCell < Doc.Cells.Length;

    public CollageCell? Cell => HasCell ? Doc.Cells[SelectedCell] : null;

    public bool CellHasPicture => Cell?.Path is not null;

    public int CellZoom
    {
        get => Cell is { } c ? (int)Math.Round(c.Zoom * 100) : 100;
        set => UpdateCell(SelectedCell, c => c with { Zoom = Math.Clamp(value / 100.0, 1, 8) }, nameof(CellZoom));
    }

    public void UpdateCell(int index, Func<CollageCell, CollageCell> change, string? key = null)
    {
        if (index < 0 || index >= Doc.Cells.Length)
        {
            return;
        }

        Change(Doc with { Cells = Doc.Cells.SetItem(index, change(Doc.Cells[index])) }, key);
    }

    /// <summary>Canvas: drag inside a slot moves the picture (delta in canvas pixels of the document).</summary>
    public void PanCell(int index, double dx, double dy)
    {
        if (index < 0 || index >= Doc.Cells.Length || Doc.Cells[index].Path is not { } path || PictureSize(path) is not { } size)
        {
            return;
        }

        var cell = Doc.Cells[index];
        var rect = CollageRenderer.CellRect(Doc, cell, Doc.Width, Doc.Height);
        var turned = cell.Turns % 2 == 1;
        double iw = turned ? size.Height : size.Width;
        double ih = turned ? size.Width : size.Height;
        var scale = Math.Max(rect.Width / iw, rect.Height / ih) * cell.Zoom;
        var spareX = iw * scale - rect.Width;
        var spareY = ih * scale - rect.Height;
        UpdateCell(index, c => c with
        {
            PanX = spareX > 0.5 ? Math.Clamp(c.PanX - 2 * dx / spareX, -1, 1) : 0,
            PanY = spareY > 0.5 ? Math.Clamp(c.PanY - 2 * dy / spareY, -1, 1) : 0
        }, "pan" + index);
    }

    public void ZoomCell(int index, double factor) =>
        UpdateCell(index, c => c with { Zoom = Math.Clamp(c.Zoom * factor, 1, 8) }, "zoom" + index);

    /// <summary>Free layout: moves, resizes and rotates a slot (fractions of the inner area / degrees).</summary>
    public void PlaceCell(int index, double x, double y, double w, double h, double rotation) =>
        UpdateCell(index, c => c with { X = x, Y = y, Width = Math.Max(0.03, w), Height = Math.Max(0.03, h), Rotation = rotation }, "place" + index);

    public void SwapCells(int a, int b)
    {
        if (a == b || a < 0 || b < 0 || a >= Doc.Cells.Length || b >= Doc.Cells.Length)
        {
            return;
        }

        var ca = Doc.Cells[a];
        var cb = Doc.Cells[b];
        Change(Doc with
        {
            Cells = Doc.Cells.SetItem(a, ca with { Path = cb.Path, Zoom = cb.Zoom, PanX = cb.PanX, PanY = cb.PanY, Turns = cb.Turns })
                .SetItem(b, cb with { Path = ca.Path, Zoom = ca.Zoom, PanX = ca.PanX, PanY = ca.PanY, Turns = ca.Turns })
        });
        SyncPictures();
    }

    /// <summary>Puts a picture into a slot (drop, replace).</summary>
    public void SetPicture(int index, string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        if (!Pictures.Contains(path, StringComparer.OrdinalIgnoreCase))
        {
            Pictures.Add(path);
        }

        UpdateCell(index, c => c with { Path = path, Zoom = 1, PanX = 0, PanY = 0, Turns = 0 });
        SyncPictures();
    }

    /// <summary>Order of <see cref="Pictures"/> = order in the slots, then the unused ones.</summary>
    private void SyncPictures()
    {
        var used = Doc.Cells.Select(c => c.Path).OfType<string>().ToList();
        var rest = Pictures.Where(p => !used.Contains(p, StringComparer.OrdinalIgnoreCase)).ToList();
        Pictures.Clear();
        Pictures.AddRange(used.Concat(rest));
    }

    [RelayCommand]
    private async Task ReplacePicture()
    {
        if (!HasCell || Owner is null)
        {
            return;
        }

        var path = await Dialogs.OpenFileAsync(Owner, Loc.T("CollageReplace"), [Dialogs.ImageTypes()], Cell?.Path ?? Pictures.FirstOrDefault());
        if (path is not null)
        {
            SetPicture(SelectedCell, path);
        }
    }

    [RelayCommand]
    private void RemovePicture()
    {
        if (HasCell)
        {
            var path = Cell?.Path;
            UpdateCell(SelectedCell, c => c with { Path = null });
            if (path is not null && Doc.Cells.All(c => !string.Equals(c.Path, path, StringComparison.OrdinalIgnoreCase)))
            {
                Pictures.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            }
        }
    }

    [RelayCommand]
    private void RotatePicture() => UpdateCell(SelectedCell, c => c with { Turns = (c.Turns + 1) % 4, PanX = 0, PanY = 0 });

    [RelayCommand]
    private void ResetPicture() => UpdateCell(SelectedCell, c => c with { Zoom = 1, PanX = 0, PanY = 0 });

    // ------------------------------------------------------------------------------------------------ layers (free layout)

    /// <summary>Free layout: layer order of the selected picture – or of the selected text among the texts.</summary>
    private void MoveLayer(Func<int, int, int> target)
    {
        if (HasText)
        {
            var to = target(SelectedText, Doc.Texts.Length);
            Change(Doc.MoveText(SelectedText, to));
            SelectedText = Math.Clamp(to, 0, Doc.Texts.Length - 1);
        }
        else if (HasCell && Doc.Freeform)
        {
            var to = target(SelectedCell, Doc.Cells.Length);
            Change(Doc.MoveCell(SelectedCell, to));
            SelectedCell = Math.Clamp(to, 0, Doc.Cells.Length - 1);
        }

        OnPropertyChanged(string.Empty);
        PreviewChanged?.Invoke();
    }

    public bool CanArrange => HasText || HasCell && Doc.Freeform;

    [RelayCommand]
    private void BringForward() => MoveLayer((i, _) => i + 1);

    [RelayCommand]
    private void SendBackward() => MoveLayer((i, _) => i - 1);

    [RelayCommand]
    private void BringToFront() => MoveLayer((_, n) => n - 1);

    [RelayCommand]
    private void SendToBack() => MoveLayer((_, _) => 0);

    [RelayCommand]
    private async Task AddPictures()
    {
        if (Owner is null)
        {
            return;
        }

        var files = await Dialogs.OpenFilesAsync(Owner, Loc.T("CollageAddPictures"), [Dialogs.ImageTypes()], Pictures.FirstOrDefault());
        AddFiles(files);
    }

    /// <summary>New pictures fill empty slots; with more pictures than slots a template for the new count is chosen (up to 9).</summary>
    public void AddFiles(IEnumerable<string> files)
    {
        var added = files.Where(File.Exists).Where(f => SupportedFormats.IsImage(f) && !Pictures.Contains(f, StringComparer.OrdinalIgnoreCase)).ToList();
        if (added.Count == 0)
        {
            return;
        }

        Pictures.AddRange(added);
        var doc = Doc;
        var queue = new Queue<string>(added);
        var cells = doc.Cells.ToBuilder();
        for (var i = 0; i < cells.Count && queue.Count > 0; i++)
        {
            if (cells[i].Path is null)
            {
                cells[i] = cells[i] with { Path = queue.Dequeue() };
            }
        }

        doc = doc with { Cells = cells.ToImmutable() };
        if (queue.Count > 0)
        {
            if (doc.Freeform)
            {
                // Free layout: new pictures land in a cascade over the middle.
                var extra = queue.Select((p, i) => new CollageCell { Path = p, X = 0.3 + i * 0.04, Y = 0.3 + i * 0.04, Width = 0.4, Height = 0.4, Rotation = i % 2 == 0 ? -3 : 3 });
                doc = doc with { Cells = doc.Cells.AddRange(extra) };
            }
            else
            {
                var count = Math.Clamp(Pictures.Count, 1, CollageDocument.MaxPictures);
                _slotCount = count;
                OnPropertyChanged(nameof(SlotCount));
                LoadTemplates();
                doc = doc.WithTemplate(CollageTemplates.Default(count)).Fill(Pictures);
            }
        }

        Change(doc);
    }

    // ------------------------------------------------------------------------------------------------ text

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasText))]
    private int _selectedText = -1;

    public bool HasText => SelectedText >= 0 && SelectedText < Doc.Texts.Length;

    private CollageText? Text => HasText ? Doc.Texts[SelectedText] : null;

    private void UpdateText(Func<CollageText, CollageText> change, string? key = null)
    {
        if (HasText)
        {
            Change(Doc with { Texts = Doc.Texts.SetItem(SelectedText, change(Doc.Texts[SelectedText])) }, key);
        }
    }

    [RelayCommand]
    private void AddText()
    {
        var text = new CollageText { Text = Loc.T("CollageTextDefault"), Y = 0.88 - Doc.Texts.Length * 0.08 };
        Change(Doc with { Texts = Doc.Texts.Add(text) });
        SelectedText = Doc.Texts.Length - 1;
        SelectedCell = -1;
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand]
    private void DeleteText()
    {
        if (HasText)
        {
            Change(Doc with { Texts = Doc.Texts.RemoveAt(SelectedText) });
            SelectedText = -1;
            OnPropertyChanged(string.Empty);
        }
    }

    public string TextContent { get => Text?.Text ?? ""; set => UpdateText(t => t with { Text = value }, nameof(TextContent)); }
    public int TextSize { get => (int)Math.Round((Text?.Size ?? 0.07) * 1000); set => UpdateText(t => t with { Size = Math.Clamp(value / 1000.0, 0.01, 0.4) }, nameof(TextSize)); }
    public int TextRotation { get => (int)Math.Round(Text?.Rotation ?? 0); set => UpdateText(t => t with { Rotation = value }, nameof(TextRotation)); }
    public bool TextBold { get => Text?.Bold ?? true; set => UpdateText(t => t with { Bold = value }); }
    public bool TextShadow { get => Text?.Shadow ?? true; set => UpdateText(t => t with { Shadow = value }); }
    public string TextFont { get => Text?.Font ?? ""; set => UpdateText(t => t with { Font = value ?? "" }); }

    [RelayCommand]
    private void SetTextColor(string hex) => UpdateText(t => t with { Color = hex });

    public void MoveText(int index, double x, double y)
    {
        if (index >= 0 && index < Doc.Texts.Length)
        {
            Change(Doc with { Texts = Doc.Texts.SetItem(index, Doc.Texts[index] with { X = Math.Clamp(x, 0, 1), Y = Math.Clamp(y, 0, 1) }) }, "text" + index);
        }
    }

    /// <summary>Canvas: scale the text with its corner handle (size as a fraction of the canvas height).</summary>
    public void ResizeText(int index, double size)
    {
        if (index >= 0 && index < Doc.Texts.Length)
        {
            Change(Doc with { Texts = Doc.Texts.SetItem(index, Doc.Texts[index] with { Size = Math.Clamp(size, 0.01, 0.4) }) }, "textsize" + index);
        }
    }

    /// <summary>Canvas: rotate the text with its knob (degrees, −180 … 180).</summary>
    public void RotateText(int index, double degrees)
    {
        if (index >= 0 && index < Doc.Texts.Length)
        {
            Change(Doc with { Texts = Doc.Texts.SetItem(index, Doc.Texts[index] with { Rotation = Math.Clamp(degrees, -180, 180) }) }, "textturn" + index);
        }
    }

    public void Select(int cell, int text)
    {
        SelectedCell = cell;
        SelectedText = text;
        OnPropertyChanged(string.Empty);
        PreviewChanged?.Invoke();
    }

    // ------------------------------------------------------------------------------------------------ files

    [RelayCommand]
    private async Task Export()
    {
        if (Owner is null)
        {
            return;
        }

        if (Doc.PictureCount == 0)
        {
            Toast?.Invoke(Loc.T("CollageEmpty"), true);
            return;
        }

        var name = ProjectPath is not null ? Path.GetFileNameWithoutExtension(ProjectPath) : "Collage_" + DateTime.Now.ToString("yyyy-MM-dd_HHmm");
        // Transparent background: PNG first (keeps the transparency), otherwise JPEG.
        var transparent = Doc.Background == CollageBackground.Transparent;
        FilePickerFileType jpeg = new("JPEG") { Patterns = ["*.jpg"] };
        FilePickerFileType png = new("PNG") { Patterns = ["*.png"] };
        FilePickerFileType webp = new("WebP") { Patterns = ["*.webp"] };
        var target = await Dialogs.SaveFileAsync(Owner, Loc.T("CollageExport"), name + (transparent ? ".png" : ".jpg"),
            transparent ? [png, webp, jpeg] : [jpeg, png, webp], Pictures.FirstOrDefault(), transparent ? "png" : "jpg");
        if (target is null)
        {
            return;
        }

        var format = Path.GetExtension(target).ToLowerInvariant() switch
        {
            ".png" => OutputFormat.Png,
            ".webp" => OutputFormat.Webp,
            _ => OutputFormat.Jpeg
        };
        // JPEG has no transparency: a transparent background is saved as PNG next to it.
        if (format == OutputFormat.Jpeg && Doc.Background == CollageBackground.Transparent)
        {
            target = Path.ChangeExtension(target, ".png");
            format = OutputFormat.Png;
            Toast?.Invoke(Loc.T("CollagePngForTransparency"), false);
        }
        IsBusy = true;
        try
        {
            var doc = Doc;
            await Task.Run(() => ExportTo(doc, target, format));
            Toast?.Invoke(Loc.F("ToastSavedAs", Path.GetFileName(target)), false);
        }
        catch (Exception e)
        {
            Log.Warn("Collage export", e);
            Toast?.Invoke(Loc.F("ErrSave", e.Message), true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Full-size export: every picture is decoded again just as large as its slot needs.</summary>
    public static void ExportTo(CollageDocument doc, string target, OutputFormat format, int quality = 92)
    {
        var full = new Dictionary<string, SKBitmap?>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var longer = Math.Max(doc.Width, doc.Height);
            foreach (var path in doc.Cells.Select(c => c.Path).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var need = (int)Math.Min(longer * 2.0, 8192);
                    using var decoded = ImageDecoder.Decode(path, new DecodeOptions { MaxDimension = need, ReadMetadata = false });
                    full[path] = decoded.Bitmap.Copy();
                }
                catch (Exception e)
                {
                    Log.Warn($"Collage export: cannot read {path}: {e.Message}");
                    full[path] = null;
                }
            }

            using var bitmap = CollageRenderer.Render(doc, doc.Width, doc.Height, p => full.GetValueOrDefault(p));
            var bytes = ImageEncoder.Encode(bitmap, format, quality);
            PICTUREit.Core.Files.AtomicFile.Write(target, bytes);
        }
        finally
        {
            foreach (var b in full.Values)
            {
                b?.Dispose();
            }
        }
    }

    [ObservableProperty]
    private bool _isBusy;

    [RelayCommand]
    private async Task SaveProject()
    {
        if (Owner is null)
        {
            return;
        }

        var target = ProjectPath ?? await Dialogs.SaveFileAsync(Owner, Loc.T("CollageSaveProject"), "Collage" + CollageDocument.Extension,
            [new FilePickerFileType(Loc.T("FileTypeCollage")) { Patterns = ["*" + CollageDocument.Extension] }], Pictures.FirstOrDefault(),
            CollageDocument.Extension.TrimStart('.'));
        if (target is null)
        {
            return;
        }

        try
        {
            Doc.Save(target);
            ProjectPath = target;
            OnPropertyChanged(nameof(Title));
            Toast?.Invoke(Loc.F("ToastSavedAs", Path.GetFileName(target)), false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Toast?.Invoke(Loc.F("ErrSave", e.Message), true);
        }
    }

    [RelayCommand]
    private async Task OpenProject()
    {
        if (Owner is null)
        {
            return;
        }

        var path = await Dialogs.OpenFileAsync(Owner, Loc.T("CollageOpenProject"),
            [new FilePickerFileType(Loc.T("FileTypeCollage")) { Patterns = ["*" + CollageDocument.Extension] }], ProjectPath);
        if (path is not null)
        {
            LoadProject(path);
        }
    }

    public void LoadProject(string path)
    {
        if (CollageDocument.Load(path) is not { } doc)
        {
            Toast?.Invoke(Loc.T("CollageCannotOpen"), true);
            return;
        }

        ProjectPath = path;
        Pictures.Clear();
        Pictures.AddRange(doc.Cells.Select(c => c.Path).OfType<string>());
        _slotCount = Math.Clamp(doc.Cells.Length, 1, CollageDocument.MaxPictures);
        _selectedFormat = Formats.FirstOrDefault(f => f.Width == doc.Width && f.Height == doc.Height) ?? CustomFormat;
        LoadTemplates();
        Change(doc);
        OnPropertyChanged(string.Empty);
    }

    public void Dispose()
    {
        _disposed = true;
        _renderCts?.Cancel();
        lock (_cache)
        {
            foreach (var b in _cache.Values)
            {
                b?.Dispose();
            }

            _cache.Clear();
        }

        Preview?.Dispose();
        foreach (var t in Templates)
        {
            t.Preview.Dispose();
        }
    }
}
