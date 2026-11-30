using System.Collections.ObjectModel;
using PICTUREit.Core.Diagnostics;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PICTUREit.App.Localization;
using PICTUREit.App.Services;
using PICTUREit.Core.Editing;
using PICTUREit.Core.Files;
using PICTUREit.Core.Imaging;
using PICTUREit.Core.Looks;
using PICTUREit.Core.Luts;
using Avalonia.Media;
using PICTUREit.Core.Settings;
using PICTUREit.Platform.Windows.Shell;
using SkiaSharp;

namespace PICTUREit.App.ViewModels;

public sealed partial class EditViewModel
{
    // ------------------------------------------------------------------------------------------------ crop & rotate

    public IReadOnlyList<Choice<AspectRatio>> AspectChoices { get; } = AspectRatio.Presets
        .Select(a => new Choice<AspectRatio>(a, a.Key switch
        {
            "Free" => Loc.T("AspectFree"),
            "Original" => Loc.T("AspectOriginal"),
            _ => a.Key
        })).ToList();

    [ObservableProperty]
    private Choice<AspectRatio> _selectedAspect;

    [ObservableProperty]
    private bool _portrait;

    /// <summary>Current aspect (width/height) for the overlay, 0 = free.</summary>
    public double AspectValue
    {
        get
        {
            var a = SelectedAspect.Value;
            if (a.Key == "Original")
            {
                var (w, h) = Oriented;
                return Portrait ? (double)h / w : (double)w / h;
            }

            if (a.IsFree)
            {
                return 0;
            }

            var p = Portrait ? a.Portrait() : a;
            return p.Value;
        }
    }

    partial void OnSelectedAspectChanged(Choice<AspectRatio> value) => ApplyAspect();

    partial void OnPortraitChanged(bool value) => ApplyAspect();

    private void ApplyAspect()
    {
        OnPropertyChanged(nameof(AspectValue));
        var aspect = AspectValue;
        if (aspect <= 0)
        {
            return;
        }

        var (w, h) = Oriented;
        var current = State.Crop ?? CropMath.MaxCentered(w, h, State.Straighten);
        Change(State with { Crop = CropMath.Refit(w, h, State.Straighten, current, aspect) });
    }

    /// <summary>Crop rectangle for the overlay (full-size oriented pixels); the whole image when nothing is cropped.</summary>
    public CropRect CropRect
    {
        get
        {
            var (w, h) = Oriented;
            return State.Crop ?? (Math.Abs(State.Straighten) > 0.001 ? CropMath.MaxCentered(w, h, State.Straighten) : CropRect.Full(w, h));
        }
        set
        {
            var snapped = SnapBlock4 ? CropMath.Snap(value, 4) : value;
            var (w, h) = Oriented;
            if (!CropMath.Valid(w, h, State.Straighten, snapped))
            {
                snapped = value;
            }

            Change(State with { Crop = IsFull(snapped) ? null : snapped }, "crop");
        }
    }

    private bool IsFull(CropRect c)
    {
        var (w, h) = Oriented;
        return Math.Abs(State.Straighten) < 0.001 && Math.Abs(c.X) < 0.5 && Math.Abs(c.Y) < 0.5 && Math.Abs(c.Width - w) < 0.5 && Math.Abs(c.Height - h) < 0.5;
    }

    public int CropX
    {
        get => (int)Math.Round(CropRect.X);
        set => SetCropField(r => r with { X = value });
    }

    public int CropY
    {
        get => (int)Math.Round(CropRect.Y);
        set => SetCropField(r => r with { Y = value });
    }

    public int CropWidth
    {
        get => (int)Math.Round(CropRect.Width);
        set => SetCropField(r =>
        {
            var aspect = AspectValue;
            return aspect > 0 ? r with { Width = value, Height = value / aspect } : r with { Width = value };
        });
    }

    public int CropHeight
    {
        get => (int)Math.Round(CropRect.Height);
        set => SetCropField(r =>
        {
            var aspect = AspectValue;
            return aspect > 0 ? r with { Height = value, Width = value * aspect } : r with { Height = value };
        });
    }

    public string OutputSizeText
    {
        get
        {
            var (w, h) = State.OutputSize(FullUpright.Width, FullUpright.Height);
            return $"{w} × {h} px";
        }
    }

    private void SetCropField(Func<CropRect, CropRect> change)
    {
        var (w, h) = Oriented;
        var proposed = change(CropRect);
        if (proposed.Width < 1 || proposed.Height < 1)
        {
            return;
        }

        var result = CropMath.Constrain(w, h, State.Straighten, CropRect, proposed);
        Change(State with { Crop = IsFull(result) ? null : CropMath.Snap(result, SnapBlock4 ? 4 : 1) });
    }

    /// <summary>Width and height to the nearest powers of two (textures), centered.</summary>
    [RelayCommand]
    private void SnapPowerOfTwo()
    {
        var (w, h) = Oriented;
        var c = CropRect;
        var tw = CropMath.FloorPowerOfTwo(c.Width);
        var th = CropMath.FloorPowerOfTwo(c.Height);
        var proposed = new CropRect(Math.Round(c.CenterX - tw / 2.0), Math.Round(c.CenterY - th / 2.0), tw, th);
        if (!CropMath.Valid(w, h, State.Straighten, proposed))
        {
            proposed = CropMath.Constrain(w, h, State.Straighten, CropMath.MaxCentered(w, h, State.Straighten, (double)tw / th), proposed);
        }

        Change(State with { Crop = proposed });
    }

    [RelayCommand]
    private void ResetCrop()
    {
        SelectedAspect = AspectChoices[0];
        Change(State with { Crop = null, Straighten = 0 });
    }

    public double Straighten
    {
        get => State.Straighten;
        set
        {
            var angle = Math.Clamp(Math.Round(value, 1), -45, 45);
            var (w, h) = Oriented;
            var aspect = AspectValue > 0 ? AspectValue : (State.Crop is { } c ? c.Width / c.Height : (double)w / h);
            CropRect? crop = Math.Abs(angle) < 0.001 && State.Crop is null ? null
                : CropMath.Refit(w, h, angle, State.Crop ?? CropRect.Full(w, h), aspect);
            Change(State with { Straighten = angle, Crop = crop }, "straighten");
        }
    }

    [RelayCommand]
    private void RotateLeft() => Change(State with { Orientation = State.Orientation.RotateCounterClockwise(), Crop = null, Straighten = 0 });

    [RelayCommand]
    private void RotateRight() => Change(State with { Orientation = State.Orientation.RotateClockwise(), Crop = null, Straighten = 0 });

    [RelayCommand]
    private void FlipHorizontal() => Change(State with { Orientation = State.Orientation.FlipHorizontal(), Crop = MirrorCrop(true), Straighten = -State.Straighten });

    [RelayCommand]
    private void FlipVertical() => Change(State with { Orientation = State.Orientation.FlipVertical(), Crop = MirrorCrop(false), Straighten = -State.Straighten });

    private CropRect? MirrorCrop(bool horizontal)
    {
        if (State.Crop is not { } c)
        {
            return null;
        }

        var (w, h) = Oriented;
        return horizontal ? c with { X = w - c.Right } : c with { Y = h - c.Bottom };
    }
}
