using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace PICTUREit.App.Behaviors;

/// <summary>Mouse wheel over a slider changes its value (one tick per notch, or SmallChange).</summary>
public static class SliderWheel
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<Slider, bool>("IsEnabled", typeof(SliderWheel));

    static SliderWheel()
    {
        IsEnabledProperty.Changed.AddClassHandler<Slider>((slider, e) =>
        {
            slider.PointerWheelChanged -= OnWheel;
            if (e.NewValue is true)
            {
                slider.PointerWheelChanged += OnWheel;
            }
        });
    }

    public static bool GetIsEnabled(Slider slider) => slider.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(Slider slider, bool value) => slider.SetValue(IsEnabledProperty, value);

    private static void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (sender is not Slider slider || e.Delta.Y == 0)
        {
            return;
        }

        Step(slider, e.Delta.Y);
        e.Handled = true;
    }

    /// <summary>One wheel notch up (&gt; 0) or down (&lt; 0).</summary>
    public static void Step(Slider slider, double delta)
    {
        var step = slider.IsSnapToTickEnabled && slider.TickFrequency > 0 ? slider.TickFrequency : slider.SmallChange;
        slider.Value = Math.Clamp(slider.Value + Math.Sign(delta) * step, slider.Minimum, slider.Maximum);
    }
}
