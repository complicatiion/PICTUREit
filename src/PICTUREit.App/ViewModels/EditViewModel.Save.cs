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
    // ------------------------------------------------------------------------------------------------ batch: copy settings / recipes

    /// <summary>Copies colour, looks and effects (not crop, mask, paint or redactions) for "paste to selection" in the gallery.</summary>
    [RelayCommand]
    private void CopySettings()
    {
        RecipeService.Copy(EditRecipe.From(State, RecipeParts.All, Loc.T("ConvRecipeCopied")));
        _main.ShowToast(Loc.T("ToastSettingsCopied"));
    }

    /// <summary>Applies the copied settings to this picture (one undo step).</summary>
    public void PasteSettings()
    {
        if (RecipeService.Copied is { } recipe)
        {
            Change(recipe.ApplyTo(State));
        }
    }

    [RelayCommand]
    private async Task SaveRecipe()
    {
        var name = await Dialogs.InputAsync(_main.Host.Window, Loc.T("DlgRecipeTitle"), "",
            System.IO.Path.GetFileNameWithoutExtension(_path), Loc.T("BtnSave"), "IconContentSaveOutline");
        if (name is null)
        {
            return;
        }

        try
        {
            var recipe = EditRecipe.From(State, RecipeParts.All, name);
            RecipeService.Store.Save(recipe);
            RecipeService.Copy(recipe);
            _main.ShowToast(Loc.F("ToastRecipeSaved", name));
            LoadRecipes();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _main.ShowToast(Loc.F("ErrSave", e.Message), true);
        }
    }

    /// <summary>Pick more pictures; the batch dialog opens with these settings.</summary>
    [RelayCommand]
    private async Task ApplyToOthers()
    {
        var files = await Dialogs.OpenFilesAsync(_main.Host.Window, Loc.T("DlgApplyToOthers"), [Dialogs.ImageTypes()], _path);
        if (files.Count == 0)
        {
            return;
        }

        RecipeService.Copy(EditRecipe.From(State, RecipeParts.All, Loc.T("ConvRecipeCopied")));
        Views.ConvertWindow.Show(new PICTUREit.Core.Cli.CommandLine(PICTUREit.Core.Cli.CliAction.Batch, files), _main.Host.Window);
    }

    /// <summary>Click on the main part of the split button: overwrite when possible, otherwise "Save as copy".</summary>
    [RelayCommand]
    private Task SaveDefault() => CanOverwrite ? Save() : SaveCopy();

    public string SaveTip => CanOverwrite ? Loc.T("TipSaveOverwrite") : Loc.T("TipSaveCopy");

    [RelayCommand]
    private async Task AutoEnhance()
    {
        if (_proxy is not { } proxy)
        {
            return;
        }

        var suggestion = await Task.Run(() => Core.Editing.AutoEnhance.Suggest(proxy));
        Change(State with { Adjust = suggestion with { Vignette = State.Adjust.Vignette, Sharpness = State.Adjust.Sharpness } });
    }

    // ------------------------------------------------------------------------------------------------ save / cancel

    [RelayCommand]
    private async Task Save()
    {
        if (!CanOverwrite)
        {
            await SaveAs();
            return;
        }

        if (AppServices.Settings.ConfirmOverwrite)
        {
            var (choice, dontAsk) = await Dialogs.OverwriteAsync(_main.Host.Window, Loc.T("DlgOverwriteTitle"), Loc.F("DlgOverwriteEditText", FileName),
                !AppServices.Settings.IsLocked(nameof(AppSettings.ConfirmOverwrite)));
            if (choice == "copy")
            {
                await SaveCopy();
                return;
            }

            if (choice != "ok")
            {
                return;
            }

            if (dontAsk)
            {
                AppServices.Settings.ConfirmOverwrite = false;
                AppServices.SaveSettings();
            }
        }

        await SaveToAsync(_path, overwrite: true);
    }

    [RelayCommand]
    private async Task SaveCopy()
    {
        var extension = CanOverwrite ? null : SupportedFormats.Extension(ImageSaver.FormatFor(_path, _details.HasAlpha));
        var target = CopyNaming.CopyPath(_path, AppServices.Settings.CopySuffix, DateTime.Now, extension);
        await SaveToAsync(target, overwrite: false);
    }

    [RelayCommand]
    private async Task SaveAs()
    {
        var ext = CanOverwrite ? Path.GetExtension(_path) : SupportedFormats.Extension(ImageSaver.FormatFor(_path, _details.HasAlpha));
        var target = await Dialogs.SaveFileAsync(_main.Host.Window, Loc.T("DlgSaveAsTitle"), Path.GetFileNameWithoutExtension(_path),
            Dialogs.SaveImageTypes(ext), _path, ext.TrimStart('.'));
        if (target is not null)
        {
            await SaveToAsync(target, overwrite: true);
        }
    }

    private async Task SaveToAsync(string target, bool overwrite)
    {
        BusyText = Loc.T("EditSaving");
        IsBusy = true;
        var state = State;
        var filter = LoadFilterLut(state.FilterId);
        try
        {
            await Task.Run(() => ImageSaver.Save(_path, target, state, filter, overwrite));
            AppServices.SaveSettings();
            _main.ShowToast(string.Equals(target, _path, StringComparison.OrdinalIgnoreCase) ? Loc.T("ToastSaved") : Loc.F("ToastSavedAs", Path.GetFileName(target)));
            await _main.EndEditAsync(target);
        }
        catch (Exception e)
        {
            IsBusy = false;
            _main.ShowToast(Loc.F("ErrSave", e.Message), true);
        }
    }

    [RelayCommand]
    private async Task Cancel()
    {
        if (IsModified)
        {
            var (ok, _) = await Dialogs.ConfirmAsync(_main.Host.Window, Loc.T("DlgDiscardTitle"), Loc.T("DlgDiscardText"), Loc.T("BtnDiscard"), "IconClose");
            if (!ok)
            {
                return;
            }
        }

        AppServices.SaveSettings();
        await _main.EndEditAsync(null);
    }

    public void Dispose()
    {
        _disposed = true;
        _renderCts?.Cancel();
        _full?.Dispose();
        _proxy?.Dispose();
        _renderCache.Dispose();
        Preview?.Dispose();
        Original?.Dispose();
        MaskPreview?.Dispose();
        foreach (var f in Filters)
        {
            f.Preview?.Dispose();
        }

        foreach (var st in Styles)
        {
            st.Preview?.Dispose();
        }
    }
}
