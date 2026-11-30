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
    // ------------------------------------------------------------------------------------------------ adjustments

    private void Adjust(Func<Adjustments, Adjustments> change, string key) =>
        Change(State with { Adjust = change(State.Adjust) }, key);

    public int Exposure { get => State.Adjust.Exposure; set => Adjust(a => a with { Exposure = value }, nameof(Exposure)); }
    public int Brightness { get => State.Adjust.Brightness; set => Adjust(a => a with { Brightness = value }, nameof(Brightness)); }
    public int Contrast { get => State.Adjust.Contrast; set => Adjust(a => a with { Contrast = value }, nameof(Contrast)); }
    public int Highlights { get => State.Adjust.Highlights; set => Adjust(a => a with { Highlights = value }, nameof(Highlights)); }
    public int Shadows { get => State.Adjust.Shadows; set => Adjust(a => a with { Shadows = value }, nameof(Shadows)); }
    public int Saturation { get => State.Adjust.Saturation; set => Adjust(a => a with { Saturation = value }, nameof(Saturation)); }
    public int Warmth { get => State.Adjust.Warmth; set => Adjust(a => a with { Warmth = value }, nameof(Warmth)); }
    public int Tint { get => State.Adjust.Tint; set => Adjust(a => a with { Tint = value }, nameof(Tint)); }
    public int Hue { get => State.Adjust.Hue; set => Adjust(a => a with { Hue = value }, nameof(Hue)); }
    public int Vignette { get => State.Adjust.Vignette; set => Adjust(a => a with { Vignette = value }, nameof(Vignette)); }
    public int Sharpness { get => State.Adjust.Sharpness; set => Adjust(a => a with { Sharpness = value }, nameof(Sharpness)); }

    /// <summary>Double-click on a slider: back to 0.</summary>
    [RelayCommand]
    private void ResetSlider(string? name)
    {
        var a = State.Adjust;
        var next = name switch
        {
            nameof(Exposure) => a with { Exposure = 0 },
            nameof(Brightness) => a with { Brightness = 0 },
            nameof(Contrast) => a with { Contrast = 0 },
            nameof(Highlights) => a with { Highlights = 0 },
            nameof(Shadows) => a with { Shadows = 0 },
            nameof(Saturation) => a with { Saturation = 0 },
            nameof(Warmth) => a with { Warmth = 0 },
            nameof(Tint) => a with { Tint = 0 },
            nameof(Hue) => a with { Hue = 0 },
            nameof(Vignette) => a with { Vignette = 0 },
            nameof(Sharpness) => a with { Sharpness = 0 },
            nameof(SharpenRadius) => a with { SharpenRadius = 1.0 },
            _ => a
        };
        var f = State.Fx;
        var fx = name switch
        {
            nameof(Blur) => f with { Blur = 0 },
            nameof(Bokeh) => f with { Bokeh = 0 },
            nameof(FocusFeather) => f with { FocusFeather = 0.5 },
            nameof(FocusAngle) => f with { FocusAngle = 0 },
            nameof(ChromaticAberration) => f with { ChromaticAberration = 0 },
            nameof(Grain) => f with { Grain = 0 },
            nameof(Glow) => f with { Glow = 0 },
            nameof(Clarity) => f with { Clarity = 0 },
            nameof(Pixelate) => f with { Pixelate = 0 },
            nameof(Posterize) => f with { Posterize = 0 },
            nameof(VignetteSize) => f with { VignetteSize = 0 },
            nameof(VignetteFeather) => f with { VignetteFeather = 50 },
            nameof(FocusSize) => f with { FocusSize = 0.5 },
            _ => f
        };
        Change(State with { Adjust = next, Fx = fx });
    }

    [RelayCommand]
    private void ResetAdjustments() => Change(State with { Adjust = Adjustments.None });

    // ------------------------------------------------------------------------------------------------ effects

    private void Fx(Func<Effects, Effects> change, string key) => Change(State with { Fx = change(State.Fx) }, key);

    public int Blur { get => State.Fx.Blur; set => Fx(f => f with { Blur = value }, nameof(Blur)); }
    public int Bokeh { get => State.Fx.Bokeh; set => Fx(f => f with { Bokeh = value }, nameof(Bokeh)); }
    public int ChromaticAberration { get => State.Fx.ChromaticAberration; set => Fx(f => f with { ChromaticAberration = value }, nameof(ChromaticAberration)); }
    public int Grain { get => State.Fx.Grain; set => Fx(f => f with { Grain = value }, nameof(Grain)); }
    public int Glow { get => State.Fx.Glow; set => Fx(f => f with { Glow = value }, nameof(Glow)); }
    public int Clarity { get => State.Fx.Clarity; set => Fx(f => f with { Clarity = value }, nameof(Clarity)); }
    public int Pixelate { get => State.Fx.Pixelate; set => Fx(f => f with { Pixelate = value }, nameof(Pixelate)); }
    public int Posterize { get => State.Fx.Posterize; set => Fx(f => f with { Posterize = value }, nameof(Posterize)); }
    public int VignetteSize { get => State.Fx.VignetteSize; set => Fx(f => f with { VignetteSize = value }, nameof(VignetteSize)); }
    public int VignetteFeather { get => State.Fx.VignetteFeather; set => Fx(f => f with { VignetteFeather = value }, nameof(VignetteFeather)); }
    public int FocusSize { get => (int)Math.Round(State.Fx.FocusSize * 100); set => Fx(f => f with { FocusSize = value / 100.0 }, nameof(FocusSize)); }
    public int FocusFeather { get => (int)Math.Round(State.Fx.FocusFeather * 100); set => Fx(f => f with { FocusFeather = value / 100.0 }, nameof(FocusFeather)); }
    public int FocusAngle { get => (int)Math.Round(State.Fx.FocusAngle); set => Fx(f => f with { FocusAngle = value }, nameof(FocusAngle)); }
    public bool CenterOnFocus { get => State.Fx.CenterOnFocus; set => Fx(f => f with { CenterOnFocus = value }, nameof(CenterOnFocus)); }

    /// <summary>Sharpening radius in tenths of a pixel (5 … 50) for the slider; shown as "1.0 px".</summary>
    public int SharpenRadius
    {
        get => (int)Math.Round(State.Adjust.SharpenRadius * 10);
        set => Adjust(a => a with { SharpenRadius = Math.Clamp(value, 5, 50) / 10.0 }, nameof(SharpenRadius));
    }

    public string SharpenRadiusText => $"{State.Adjust.SharpenRadius:0.0} px";

    // Blur gallery mode (segment buttons)
    public bool IsBlurField { get => State.Fx.BlurMode == BlurMode.Field; set => SetBlurMode(value, BlurMode.Field); }
    public bool IsBlurIris { get => State.Fx.BlurMode == BlurMode.Iris; set => SetBlurMode(value, BlurMode.Iris); }
    public bool IsBlurTiltShift { get => State.Fx.BlurMode == BlurMode.TiltShift; set => SetBlurMode(value, BlurMode.TiltShift); }
    public bool IsBlurFocusPlane { get => State.Fx.BlurMode == BlurMode.FocusPlane; set => SetBlurMode(value, BlurMode.FocusPlane); }
    public bool IsBlurSpin { get => State.Fx.BlurMode == BlurMode.Spin; set => SetBlurMode(value, BlurMode.Spin); }
    public bool IsBlurZoom { get => State.Fx.BlurMode == BlurMode.Zoom; set => SetBlurMode(value, BlurMode.Zoom); }
    public bool IsBlurMotion { get => State.Fx.BlurMode == BlurMode.Motion; set => SetBlurMode(value, BlurMode.Motion); }

    /// <summary>Angle slider: tilt-shift, focus plane, spin, motion.</summary>
    public bool HasFocusAngle => State.Fx.BlurMode is BlurMode.TiltShift or BlurMode.FocusPlane or BlurMode.Spin or BlurMode.Motion;

    /// <summary>The focus plane turns all the way round (blurred side in any direction).</summary>
    public int FocusAngleMinimum => State.Fx.BlurMode == BlurMode.FocusPlane ? -180 : -90;

    public int FocusAngleMaximum => State.Fx.BlurMode == BlurMode.FocusPlane ? 180 : 90;

    /// <summary>Transition slider: not for the focus plane (its two lines are the transition).</summary>
    public bool HasFocusFeather => State.Fx.BlurMode is BlurMode.Iris or BlurMode.TiltShift or BlurMode.Spin or BlurMode.Zoom or BlurMode.Motion;

    // ---- more focus areas (up to four in total)

    public const int MaxFoci = 4;

    public int FocusCount => 1 + (State.Fx.MoreFoci.IsDefaultOrEmpty ? 0 : State.Fx.MoreFoci.Length);

    public string FocusCountText => Loc.F("FxFocusCount", FocusCount);

    public bool CanAddFocus => HasFocusArea && State.Fx.BlurMode != BlurMode.Field && FocusCount < MaxFoci;

    public bool CanRemoveFocus => FocusCount > 1;

    /// <summary>A copy of the current focus area, moved a bit, becomes the one being edited.</summary>
    [RelayCommand]
    private void AddFocus()
    {
        if (!CanAddFocus)
        {
            return;
        }

        var fx = State.Fx;
        var moved = fx.PrimaryFocus with { X = Math.Clamp(fx.FocusX + (fx.FocusX < 0.6 ? 0.22 : -0.22), 0.05, 0.95) };
        Change(State with { Fx = fx.WithFocus(moved) with { MoreFoci = fx.MoreFoci.Add(fx.PrimaryFocus) } });
    }

    /// <summary>Removes the focus area being edited; the last of the others takes its place.</summary>
    [RelayCommand]
    private void RemoveFocus()
    {
        var fx = State.Fx;
        if (fx.MoreFoci.IsDefaultOrEmpty)
        {
            return;
        }

        var last = fx.MoreFoci[^1];
        Change(State with { Fx = fx.WithFocus(last) with { MoreFoci = fx.MoreFoci.RemoveAt(fx.MoreFoci.Length - 1) } });
    }

    /// <summary>Overlay: a click on another focus centre makes it the one being edited (swap).</summary>
    public void SelectFocus(int index)
    {
        var fx = State.Fx;
        if (fx.MoreFoci.IsDefaultOrEmpty || index < 0 || index >= fx.MoreFoci.Length)
        {
            return;
        }

        var other = fx.MoreFoci[index];
        // Not an edit: the order of the areas does not change the picture, so it replaces the state without an undo step.
        SetState(State with { Fx = fx.WithFocus(other) with { MoreFoci = fx.MoreFoci.SetItem(index, fx.PrimaryFocus) } });
    }

    // ---- chromatic aberration colours

    public IReadOnlyList<LocChoice<AberrationColors>> AberrationColorChoices { get; } =
        Enum.GetValues<AberrationColors>().Select(c => new LocChoice<AberrationColors>(c, "FxCa" + c)).ToList();

    public LocChoice<AberrationColors>? AberrationColor
    {
        get => AberrationColorChoices.FirstOrDefault(c => c.Value == State.Fx.AberrationColors);
        set
        {
            if (value is not null && value.Value != State.Fx.AberrationColors)
            {
                Fx(f => f with { AberrationColors = value.Value }, null!);
            }
        }
    }

    /// <summary>Kept for the layout: the lens focus now has its own handles (<see cref="ShowsLensFocus"/>).</summary>
    public bool ShowsFocusPointOnly => false;

    // ------------------------------------------------------------------------------------------------ lens focus (aberration, vignette)

    private void Lens(Func<FocusSpot, FocusSpot> change, string key) => Fx(f => f with { LensFocus = change(f.LensFocus) }, key);

    public int LensSize { get => (int)Math.Round(State.Fx.LensFocus.Size * 100); set => Lens(l => l with { Size = Math.Clamp(value / 100.0, 0.05, 1.5) }, nameof(LensSize)); }
    public int LensFeather { get => (int)Math.Round(State.Fx.LensFocus.Feather * 100); set => Lens(l => l with { Feather = Math.Clamp(value / 100.0, 0, 1) }, nameof(LensFeather)); }
    public int LensAspect { get => (int)Math.Round(State.Fx.LensFocus.Aspect * 100); set => Lens(l => l with { Aspect = Math.Clamp(value / 100.0, 0.2, 1) }, nameof(LensAspect)); }
    public int LensAngle { get => (int)Math.Round(State.Fx.LensFocus.Angle); set => Lens(l => l with { Angle = Math.Clamp(value, -90, 90) }, nameof(LensAngle)); }

    /// <summary>The lens focus works (aberration or vignette with "centre on the focus").</summary>
    public bool HasLensFocus => State.Fx.CenterOnFocus && (State.Fx.ChromaticAberration > 0 || State.Adjust.Vignette != 0);

    /// <summary>Blur focus and lens focus at once: the switch decides which handles the picture shows.</summary>
    public bool LensAndBlurFocus => HasLensFocus && HasFocusArea;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsLensFocus))]
    private bool _editLensFocus = true;

    /// <summary>Handles of the lens focus in the picture (instead of the blur focus).</summary>
    public bool ShowsLensFocus => IsEffectsTab && HasLensFocus && (!HasFocusArea || EditLensFocus);

    /// <summary>Lens focus overlay: centre, size, softness, angle and ellipse height at once (one undo step per drag).</summary>
    public void SetLensGeometry(double x, double y, double size, double feather, double angle, double aspect)
    {
        if (!ShowsLensFocus)
        {
            return;
        }

        Lens(_ => new FocusSpot(Math.Clamp(x, 0, 1), Math.Clamp(y, 0, 1), Math.Clamp(size, 0.05, 1.5), Math.Clamp(feather, 0, 1),
            Math.Clamp(angle, -90, 90), Math.Clamp(aspect, 0.2, 1)), "LensFocus");
    }

    public bool IsBlurNotSpin => State.Fx.BlurMode != BlurMode.Spin;

    public int FocusAspect { get => (int)Math.Round(State.Fx.FocusAspect * 100); set => Fx(f => f with { FocusAspect = Math.Clamp(value / 100.0, 0.2, 1) }, nameof(FocusAspect)); }

    public bool LensBokeh { get => State.Fx.LensBokeh; set => Fx(f => f with { LensBokeh = value }, nameof(LensBokeh)); }

    public bool ProtectSubject { get => State.Fx.ProtectSubject; set => Fx(f => f with { ProtectSubject = value }, nameof(ProtectSubject)); }

    private void SetBlurMode(bool on, BlurMode mode)
    {
        if (on && State.Fx.BlurMode != mode)
        {
            Fx(f => f with { BlurMode = mode }, null!);
        }
    }

    /// <summary>Iris / tilt-shift: the focus area is shown in the picture and can be dragged.</summary>
    public bool HasFocusArea => State.Fx.BlurMode != BlurMode.Field;

    public bool UsesFocus => State.Fx.UsesFocus;

    /// <summary>Click on the preview in the effects tab: moves the focus point (fractions of the image).</summary>
    public void SetFocus(double fx, double fy)
    {
        if (!IsEffectsTab || !HasFocusArea || fx < 0 || fy < 0 || fx > 1 || fy > 1)
        {
            return;
        }

        Fx(f => f with { FocusX = fx, FocusY = fy }, "Focus");
    }

    /// <summary>Focus overlay: centre, size, softness and angle at once (one undo step per drag).</summary>
    public void SetFocusGeometry(double x, double y, double size, double feather, double angle, double aspect = 1)
    {
        if (!IsEffectsTab || !HasFocusArea)
        {
            return;
        }

        Fx(f => f with
        {
            FocusX = Math.Clamp(x, 0, 1),
            FocusY = Math.Clamp(y, 0, 1),
            FocusSize = Math.Clamp(size, 0.03, 1.5),
            FocusFeather = Math.Clamp(feather, 0, 1),
            FocusAngle = State.Fx.BlurMode == BlurMode.FocusPlane ? Math.Clamp(angle, -180, 180) : Math.Clamp(angle, -90, 90),
            FocusAspect = Math.Clamp(aspect, 0.2, 1)
        }, "Focus");
    }
}
