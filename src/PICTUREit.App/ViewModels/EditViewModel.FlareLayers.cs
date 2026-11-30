using System.Collections.Immutable;
using System.Collections.ObjectModel;
using Avalonia.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PICTUREit.App.Localization;
using PICTUREit.App.Services;
using PICTUREit.Core.Editing;

namespace PICTUREit.App.ViewModels;

/// <summary>Row of the flare layer list (eye, copy, trash).</summary>
public sealed partial class FlareLayer(EditViewModel owner) : ObservableObject
{
    public int Index { get; private set; }

    [ObservableProperty]
    private string _name = "";

    [ObservableProperty]
    private string _detail = "";

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private bool _isVisible = true;

    internal void Update(int index, LensFlare f, bool selected)
    {
        Index = index;
        var preset = f.PresetId is { } id ? Loc.T("FlarePreset." + id) : "";
        Name = string.IsNullOrWhiteSpace(f.Name) ? Loc.F("FlareLayer", index + 1) : f.Name!;
        Detail = preset;
        IsSelected = selected;
        IsVisible = f.Visible;
    }

    [RelayCommand]
    private void Select() => owner.SelectFlareLayer(Index);

    [RelayCommand]
    private void ToggleVisible() => owner.SetFlareVisible(Index, !IsVisible);

    [RelayCommand]
    private void Duplicate() => owner.DuplicateFlare(Index);

    [RelayCommand]
    private void Delete() => owner.DeleteFlareAt(Index);

    [RelayCommand]
    private Task Rename() => owner.RenameFlare(Index);
}

public sealed partial class EditViewModel
{
    /// <summary>More layers add nothing visible and cost render time at full size.</summary>
    public const int MaxFlares = 8;

    /// <summary>Selected flare layer (index into <see cref="EditState.FlareLayers"/>), −1 = none.</summary>
    [ObservableProperty]
    private int _selectedFlare = -1;

    partial void OnSelectedFlareChanged(int value)
    {
        UpdateFlareLayers();
        foreach (var fl in FlareItems)
        {
            fl.IsSelected = fl.Preset is null ? SelFlare.IsNeutral : fl.Preset.Id == SelFlare.PresetId;
        }

        OnPropertyChanged(string.Empty);
    }

    private bool ValidFlare(int index) => index >= 0 && index < State.FlareLayers.Length;

    /// <summary>The flare the sliders edit.</summary>
    public LensFlare SelFlare => ValidFlare(SelectedFlare) ? State.FlareLayers[SelectedFlare] : LensFlare.None;

    public bool HasFlareLayers => State.FlareLayers.Length > 0;

    public bool CanAddFlare => State.FlareLayers.Length < MaxFlares;

    public string FlareCountText => Loc.F("FlareCount", State.FlareLayers.Length, MaxFlares);

    /// <summary>Topmost layer first, like Photoshop.</summary>
    public ObservableCollection<FlareLayer> FlareLayers { get; } = [];

    /// <summary>Positions of all visible layers for the overlay (oriented fractions), selected one flagged.</summary>
    public IReadOnlyList<(double X, double Y, bool Selected, bool Visible)> FlareSpots =>
        State.FlareLayers.Select((f, i) => (f.X, f.Y, i == SelectedFlare, f.Visible)).ToArray();

    private void UpdateFlareLayers()
    {
        var items = State.FlareLayers;
        if (FlareLayers.Count != items.Length)
        {
            FlareLayers.Clear();
            for (var i = items.Length - 1; i >= 0; i--)
            {
                FlareLayers.Add(new FlareLayer(this));
            }
        }

        for (var i = 0; i < items.Length; i++)
        {
            FlareLayers[items.Length - 1 - i].Update(i, items[i], i == SelectedFlare);
        }
    }

    /// <summary>After undo, redo or a pasted state: keep a valid selection.</summary>
    private void ClampFlareSelection(EditState next)
    {
        var n = next.FlareLayers.Length;
        if (SelectedFlare >= n || (SelectedFlare < 0 && n > 0))
        {
#pragma warning disable MVVMTK0034 // field: SetState raises everything afterwards
            _selectedFlare = n - 1;
#pragma warning restore MVVMTK0034
        }
    }

    private void SetFlares(ImmutableArray<LensFlare> layers, int select, string? key = null)
    {
#pragma warning disable MVVMTK0034 // Change raises everything
        _selectedFlare = Math.Clamp(select, -1, layers.Length - 1);
#pragma warning restore MVVMTK0034
        Change(State.WithFlares(layers), key);
    }

    private void ReplaceFlare(int index, LensFlare value, string? key)
    {
        if (ValidFlare(index))
        {
            SetFlares(State.FlareLayers.SetItem(index, value), index, key);
        }
    }

    public void SelectFlareLayer(int index) => SelectedFlare = ValidFlare(index) ? index : SelectedFlare;

    /// <summary>New layer at a point: the selected flare's look (or <paramref name="look"/>) with its own pattern.</summary>
    public void AddFlareAt(double x, double y, LensFlare? look = null)
    {
        if (!CanAddFlare)
        {
            _main.ShowToast(Loc.F("FlareMax", MaxFlares), true);
            return;
        }

        var basis = look ?? (HasFlare ? SelFlare : FlarePresets.All[0].Values);
        var layer = basis with
        {
            X = Math.Clamp(x, -0.2, 1.2), Y = Math.Clamp(y, -0.2, 1.2), Name = null, Visible = true,
            Seed = look is null ? Random.Shared.Next(1, 100000) : basis.Seed
        };
        SetFlares(State.FlareLayers.Add(layer), State.FlareLayers.Length);
    }

    [RelayCommand]
    private void AddFlare()
    {
        var s = SelFlare;
        var (x, y) = HasFlare ? (s.X + 0.08 > 0.95 ? s.X - 0.3 : s.X + 0.08, s.Y + 0.06 > 0.95 ? s.Y - 0.3 : s.Y + 0.06) : (0.25, 0.25);
        AddFlareAt(x, y);
    }

    public void DuplicateFlare(int index)
    {
        if (!ValidFlare(index))
        {
            return;
        }

        if (!CanAddFlare)
        {
            _main.ShowToast(Loc.F("FlareMax", MaxFlares), true);
            return;
        }

        var f = State.FlareLayers[index];
        var copy = f with { X = Math.Min(1.2, f.X + 0.05), Y = Math.Min(1.2, f.Y + 0.05), Name = f.Name is null ? null : f.Name + " " + Loc.T("FlareCopySuffix") };
        SetFlares(State.FlareLayers.Insert(index + 1, copy), index + 1);
    }

    public void DeleteFlareAt(int index)
    {
        if (ValidFlare(index))
        {
            SetFlares(State.FlareLayers.RemoveAt(index), Math.Min(index, State.FlareLayers.Length - 2));
        }
    }

    public void SetFlareVisible(int index, bool visible)
    {
        if (ValidFlare(index))
        {
            SetFlares(State.FlareLayers.SetItem(index, State.FlareLayers[index] with { Visible = visible }), index);
        }
    }

    /// <summary>Alt+click on the eye: only this layer; again: all layers.</summary>
    public void IsolateFlare(int index)
    {
        if (!ValidFlare(index))
        {
            return;
        }

        var layers = State.FlareLayers;
        var isolated = layers.Select((f, i) => i == index ? f.Visible : !f.Visible).All(v => v);
        SetFlares([.. layers.Select((f, i) => f with { Visible = isolated || i == index })], index);
    }

    /// <summary>+1 = one step to the front (drawn later), −1 = one step back.</summary>
    public void MoveFlareOrder(int index, int delta) => MoveFlareTo(index, index + delta);

    public void MoveFlareTo(int index, int target)
    {
        if (!ValidFlare(index) || !ValidFlare(target) || index == target)
        {
            return;
        }

        var item = State.FlareLayers[index];
        SetFlares(State.FlareLayers.RemoveAt(index).Insert(target, item), target);
    }

    public async Task RenameFlare(int index)
    {
        if (!ValidFlare(index))
        {
            return;
        }

        var current = FlareLayers.FirstOrDefault(l => l.Index == index)?.Name ?? "";
        var name = await Dialogs.InputAsync(_main.Host.Window, Loc.T("DlgFlareRename"), "", current, Loc.T("BtnRename"), "IconPencilOutline");
        if (name is not null)
        {
            SetFlares(State.FlareLayers.SetItem(index, State.FlareLayers[index] with { Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim() }), index);
        }
    }

    /// <summary>Overlay: the layer under a point (topmost first), −1 = none. Distance in fractions of the longer side.</summary>
    public int FlareAt(double x, double y, double radius)
    {
        var layers = State.FlareLayers;
        for (var i = layers.Length - 1; i >= 0; i--)
        {
            var dx = layers[i].X - x;
            var dy = layers[i].Y - y;
            if (dx * dx + dy * dy <= radius * radius)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Overlay: drag of one layer's light source.</summary>
    public void MoveFlare(int index, double x, double y)
    {
        if (ValidFlare(index))
        {
            var f = State.FlareLayers[index];
            ReplaceFlare(index, f with { X = Math.Clamp(x, -0.2, 1.2), Y = Math.Clamp(y, -0.2, 1.2) }, "FlarePosition" + index);
        }
    }

    /// <summary>Flare keys (Photoshop-like). True = handled.</summary>
    public bool HandleFlareKey(Key key, bool ctrl, bool shift, bool alt)
    {
        switch (key)
        {
            case Key.Delete or Key.Back when !ctrl && HasFlare:
                DeleteFlareAt(SelectedFlare);
                return true;
            case Key.J when ctrl && HasFlare:
                DuplicateFlare(SelectedFlare);
                return true;
            case Key.N when ctrl && shift:
                AddFlare();
                return true;
            case Key.H when !ctrl && !alt && HasFlare:
                SetFlareVisible(SelectedFlare, !SelFlare.Visible);
                return true;
            case Key.OemOpenBrackets or Key.OemCloseBrackets when ctrl && HasFlare:
                MoveFlareOrder(SelectedFlare, key == Key.OemCloseBrackets ? 1 : -1);
                return true;
            case Key.OemOpenBrackets or Key.OemCloseBrackets when alt && HasFlareLayers:
            {
                var n = State.FlareLayers.Length;
                SelectedFlare = ((SelectedFlare + (key == Key.OemCloseBrackets ? 1 : -1)) % n + n) % n;
                return true;
            }
            case Key.Left or Key.Right or Key.Up or Key.Down when !ctrl && !alt && HasFlare:
            {
                var step = shift ? 0.02 : 0.002;
                var (dx, dy) = key switch { Key.Left => (-step, 0.0), Key.Right => (step, 0.0), Key.Up => (0.0, -step), _ => (0.0, step) };
                MoveFlare(SelectedFlare, SelFlare.X + dx, SelFlare.Y + dy);
                return true;
            }
            default:
                return false;
        }
    }
}
