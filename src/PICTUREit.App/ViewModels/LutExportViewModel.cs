using CommunityToolkit.Mvvm.ComponentModel;
using PICTUREit.App.Localization;
using PICTUREit.Core.Luts;

namespace PICTUREit.App.ViewModels;

public sealed record LutTarget(LutFileFormat Format, int CubeSize);

/// <summary>"Export adjustments as LUT": name, format (.cube 33/65, Hald, Unity, Unreal) and whether it goes into the library.</summary>
public sealed partial class LutExportViewModel : ObservableObject
{
    public LutExportViewModel(string name, bool allowLibrary)
    {
        _name = name;
        AllowLibrary = allowLibrary;
        _selectedFormat = Formats[0];
    }

    public bool AllowLibrary { get; }

    public IReadOnlyList<Choice<LutTarget>> Formats { get; } =
    [
        new(new LutTarget(LutFileFormat.Cube, 33), Loc.T("LutFormatCube33")),
        new(new LutTarget(LutFileFormat.Cube, 65), Loc.T("LutFormatCube65")),
        new(new LutTarget(LutFileFormat.UnityStrip, 32), Loc.T("LutFormatUnity")),
        new(new LutTarget(LutFileFormat.UnrealStrip, 16), Loc.T("LutFormatUnreal")),
        new(new LutTarget(LutFileFormat.Hald, 64), Loc.T("LutFormatHald"))
    ];

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    private Choice<LutTarget> _selectedFormat;

    [ObservableProperty]
    private bool _addToLibrary;

    [ObservableProperty]
    private bool _alsoSaveFile = true;
}
