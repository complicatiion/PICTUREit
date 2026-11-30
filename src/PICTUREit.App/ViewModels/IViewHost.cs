using Avalonia.Controls;

namespace PICTUREit.App.ViewModels;

/// <summary>What the view models need from the main window.</summary>
public interface IViewHost
{
    Window Window { get; }

    IntPtr Handle { get; }

    void Fit();

    void ZoomIn();

    void ZoomOut();

    void ActualSize();

    void ToggleFullScreen();

    bool IsFullScreen { get; }

    void FocusCanvas();
}
