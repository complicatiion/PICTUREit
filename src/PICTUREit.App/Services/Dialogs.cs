using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using PICTUREit.App.Controls;
using PICTUREit.App.Localization;

namespace PICTUREit.App.Services;

public sealed record DialogButton(string Id, string Text, string? Icon = null, bool Primary = false, bool Danger = false, bool IsCancel = false);

/// <summary>
/// Modal dialogs in the app style: title, message, check boxes and buttons are centred; the buttons stay side by side in the
/// house order (main action on the right, Cancel and other buttons to its left).
/// </summary>
public static class Dialogs
{
    public static async Task<string?> ShowAsync(Window owner, string title, Control content, IReadOnlyList<DialogButton> buttons, double width = 460)
    {
        string? result = null;
        // Three or more buttons side by side on one line: wide enough for the texts.
        if (buttons.Count > 2)
        {
            width = Math.Max(width, 170 * buttons.Count + 48);
        }

        var window = new Window
        {
            Title = title,
            Width = width,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Icon = owner.Icon
        };
        window.Classes.Add("dialog");
        ThemeService.Track(window);

        // Equal button widths; with many buttons they shrink to the dialog width instead of being cut off.
        var row = new UniformGrid { Rows = 1, ColumnSpacing = 8, HorizontalAlignment = buttons.Count > 2 ? HorizontalAlignment.Stretch : HorizontalAlignment.Center };
        // Secondary buttons first, the primary one last (= right).
        foreach (var b in buttons.OrderBy(b => b.Primary ? 1 : 0))
        {
            // Every button has an icon; Cancel gets the X like the editor's Cancel.
            var icon = b.Icon ?? (b.IsCancel ? "IconClose" : null);
            var button = new Button
            {
                Content = icon is not null && Application.Current!.TryFindResource(icon, out var g) && g is Geometry geometry
                    ? new IconLabel { Icon = geometry, Text = b.Text }
                    : b.Text,
                MinWidth = buttons.Count > 2 ? 0 : 120,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                IsDefault = b.Primary,
                IsCancel = b.IsCancel
            };
            if (b.Primary)
            {
                button.Classes.Add(b.Danger ? "danger" : "primary");
            }

            if (buttons.Count > 2)
            {
                // Three buttons: a bit smaller so the texts fit next to each other.
                button.FontSize = 13;
                button.Padding = new Thickness(6, 0);
            }

            var id = b.Id;
            button.Click += (_, _) =>
            {
                result = id;
                window.Close();
            };
            row.Children.Add(button);
        }

        var heading = new TextBlock { Text = title, Classes = { "h2" }, Margin = new Thickness(0, 0, 0, 12), TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        window.Content = new Border
        {
            Padding = new Thickness(24, 20, 24, 20),
            Child = new DockPanel
            {
                Children =
                {
                    heading.Also(h => DockPanel.SetDock(h, Dock.Top)),
                    row.Also(r =>
                    {
                        DockPanel.SetDock(r, Dock.Bottom);
                        r.Margin = new Thickness(0, 20, 0, 0);
                    }),
                    content
                }
            }
        };
        window.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                window.Close();
            }
        };
        await window.ShowDialog(owner);
        return result;
    }

    private static T Also<T>(this T value, Action<T> action)
    {
        action(value);
        return value;
    }

    public static TextBlock Text(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        TextAlignment = TextAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center,
        Classes = { "body" }
    };

    public static Task MessageAsync(Window owner, string title, string message) =>
        ShowAsync(owner, title, Text(message), [new DialogButton("ok", Loc.T("BtnOk"), "IconCheck", Primary: true)]);

    /// <summary>Yes/no question; <paramref name="dontAsk"/> adds "Don't ask again" (returned as second value).</summary>
    public static async Task<(bool Ok, bool DontAskAgain)> ConfirmAsync(Window owner, string title, string message, string confirmText,
        string confirmIcon, bool danger = false, bool dontAsk = false)
    {
        var panel = new StackPanel { Spacing = 14 };
        panel.Children.Add(Text(message));
        CheckBox? check = null;
        if (dontAsk)
        {
            check = new CheckBox { Content = Loc.T("DlgDontAskAgain"), HorizontalAlignment = HorizontalAlignment.Center };
            panel.Children.Add(check);
        }

        var result = await ShowAsync(owner, title, panel,
        [
            new DialogButton("cancel", Loc.T("BtnCancel"), IsCancel: true),
            new DialogButton("ok", confirmText, confirmIcon, Primary: true, Danger: danger)
        ]);
        return (result == "ok", check?.IsChecked == true);
    }

    /// <summary>Overwrite the original? Cancel | Save copy | Overwrite. Returns "copy", "ok" or null, plus "Don't ask again".</summary>
    public static async Task<(string? Choice, bool DontAskAgain)> OverwriteAsync(Window owner, string title, string message, bool dontAsk)
    {
        var panel = new StackPanel { Spacing = 14 };
        panel.Children.Add(Text(message));
        CheckBox? check = null;
        if (dontAsk)
        {
            check = new CheckBox { Content = Loc.T("DlgDontAskAgain"), HorizontalAlignment = HorizontalAlignment.Center };
            panel.Children.Add(check);
        }

        var result = await ShowAsync(owner, title, panel,
        [
            new DialogButton("cancel", Loc.T("BtnCancel"), "IconClose", IsCancel: true),
            new DialogButton("copy", Loc.T("BtnSaveCopyShort"), "IconContentCopy"),
            new DialogButton("ok", Loc.T("BtnOverwrite"), "IconContentSaveOutline", Primary: true)
        ]);
        return (result, check?.IsChecked == true && result == "ok");
    }

    /// <summary>Plain yes / no question (yes = main action, right).</summary>
    public static async Task<bool> YesNoAsync(Window owner, string title, string message) =>
        await ShowAsync(owner, title, Text(message),
        [
            new DialogButton("no", Loc.T("BtnNo"), "IconClose", IsCancel: true),
            new DialogButton("yes", Loc.T("BtnYes"), "IconCheck", Primary: true)
        ]) == "yes";

    public static async Task<string?> InputAsync(Window owner, string title, string label, string value, string okText, string okIcon)
    {
        // Without a label the field stands alone (the title says what it is for).
        var box = new TextBox { Text = value };
        var panel = new StackPanel { Spacing = 8 };
        if (!string.IsNullOrEmpty(label))
        {
            panel.Children.Add(Text(label));
        }

        panel.Children.Add(box);
        box.AttachedToVisualTree += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
        };
        var result = await ShowAsync(owner, title, panel,
        [
            new DialogButton("cancel", Loc.T("BtnCancel"), IsCancel: true),
            new DialogButton("ok", okText, okIcon, Primary: true)
        ]);
        return result == "ok" && !string.IsNullOrWhiteSpace(box.Text) ? box.Text.Trim() : null;
    }

    // ------------------------------------------------------------------------------------------------ pickers

    public static FilePickerFileType ImageTypes() => new(Loc.T("FileTypeImages"))
    {
        Patterns = Core.Imaging.SupportedFormats.AvailableExtensions.Select(e => "*" + e).ToArray()
    };

    public static async Task<IStorageFolder?> StartFolder(Window owner, string? path)
    {
        try
        {
            var folder = path is not null && Directory.Exists(path) ? path
                : path is not null ? Path.GetDirectoryName(path)
                : AppServices.Settings.LastFolder;
            return folder is not null && Directory.Exists(folder) ? await owner.StorageProvider.TryGetFolderFromPathAsync(folder) : null;
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("Dialogs:165", caught);
            return null;
        }
    }

    public static async Task<string?> OpenFileAsync(Window owner, string title, IReadOnlyList<FilePickerFileType> types, string? near = null)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = types,
            SuggestedStartLocation = await StartFolder(owner, near)
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    public static async Task<IReadOnlyList<string>> OpenFilesAsync(Window owner, string title, IReadOnlyList<FilePickerFileType> types, string? near = null)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = true,
            FileTypeFilter = types,
            SuggestedStartLocation = await StartFolder(owner, near)
        });
        return files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
    }

    public static async Task<string?> OpenFolderAsync(Window owner, string title, string? near = null)
    {
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            SuggestedStartLocation = await StartFolder(owner, near)
        });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    public static async Task<string?> SaveFileAsync(Window owner, string title, string suggestedName, IReadOnlyList<FilePickerFileType> types, string? near, string defaultExtension)
    {
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            FileTypeChoices = types,
            DefaultExtension = defaultExtension,
            ShowOverwritePrompt = true,
            SuggestedStartLocation = await StartFolder(owner, near)
        });
        return file?.TryGetLocalPath();
    }

    /// <summary>Save types for images (the original format first).</summary>
    public static List<FilePickerFileType> SaveImageTypes(string? preferredExtension)
    {
        var all = new List<FilePickerFileType>
        {
            new("JPEG") { Patterns = ["*.jpg", "*.jpeg"] },
            new("PNG") { Patterns = ["*.png"] },
            new("WebP") { Patterns = ["*.webp"] },
            new("BMP") { Patterns = ["*.bmp"] }
        };
        var preferred = all.FindIndex(t => t.Patterns!.Any(p => string.Equals(p, "*" + preferredExtension, StringComparison.OrdinalIgnoreCase)));
        if (preferred > 0)
        {
            var item = all[preferred];
            all.RemoveAt(preferred);
            all.Insert(0, item);
        }

        return all;
    }
}
