using CommunityToolkit.Mvvm.ComponentModel;
using PICTUREit.App.Localization;
using PICTUREit.App.Services;
using PICTUREit.Core.Settings;

namespace PICTUREit.App.ViewModels;

/// <summary>One switch of the "Interface elements" card: shows or hides a button of the viewer.</summary>
public sealed class UiElementSwitch : ObservableObject
{
    private readonly System.Reflection.PropertyInfo _property;
    private readonly Action _changed;

    public UiElementSwitch(string name, Action changed)
    {
        Name = name;
        _property = typeof(AppSettings).GetProperty(name)!;
        _changed = changed;
        Loc.LanguageChanged += () => OnPropertyChanged(nameof(Label));
    }

    public string Name { get; }

    public string Label => Loc.T("SetUi." + Name);

    public bool IsOn
    {
        get => (bool)_property.GetValue(AppServices.Settings)!;
        set
        {
            _property.SetValue(AppServices.Settings, value);
            AppServices.SaveSettings();
            OnPropertyChanged();
            _changed();
        }
    }

    public bool IsEnabled => !AppServices.Settings.IsLocked(Name);
}
