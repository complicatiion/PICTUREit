using PICTUREit.App.Localization;

namespace PICTUREit.App.ViewModels;

public sealed record ShortcutRow(string Keys, string Text);

public sealed record ShortcutGroup(string Title, IReadOnlyList<ShortcutRow> Rows);

/// <summary>Keyboard card in the settings: the same keys as the key handlers of the windows, grouped.</summary>
public static class Shortcuts
{
    public static IReadOnlyList<ShortcutGroup> Build()
    {
        var ctrl = Loc.T("KeyCtrl");
        var shift = Loc.T("KeyShift");
        string K(string keys) => keys.Replace("Ctrl", ctrl).Replace("Shift", shift).Replace("Space", Loc.T("KeySpace"))
            .Replace("Backspace", Loc.T("KeyBackspace")).Replace("Del", Loc.T("KeyDelete")).Replace("Enter", Loc.T("KeyEnter"))
            .Replace("Right-click", Loc.T("KeyRightClick")).Replace("Click", Loc.T("KeyClick")).Replace("Drag", Loc.T("KeyDrag")).Replace("Wheel", Loc.T("KeyWheel"));
        ShortcutRow R(string keys, string text) => new(K(keys), Loc.T(text));

        return
        [
            new(Loc.T("ScGroupViewer"),
            [
                R("← / → · A / D", "ScNavigate"),
                R("Space / Backspace", "ScNextPrev"),
                R("Home / End", "ScFirstLast"),
                R("↑ / ↓ · W / S · + / −", "ScZoom"),
                R("Ctrl+0 / Ctrl+1", "ScFitActual"),
                R("Enter / F11", "ScFullScreen"),
                R("R / L", "ScRotate"),
                R("I", "ScInfo"),
                R("F", "ScFilmstrip"),
                R("T", "ScCheckerboard"),
                R("F5", "ScSlideshow"),
                R("Del", "ScDelete")
            ]),
            new(Loc.T("ScGroupGallery"),
            [
                R("← ↑ → ↓ · WASD", "ScGalleryMove"),
                R("Shift+← / →", "ScGallerySelectRange"),
                R("Space", "ScGallerySelect"),
                R("Enter", "ScGalleryOpen"),
                R("Ctrl+A", "ScSelectAll"),
                R("Backspace · Alt+←", "ScFolderBack"),
                R("Alt+→", "ScFolderForward"),
                R("F2", "ScRename"),
                R("F5", "ScSlideshow"),
                R("G", "ScGallery")
            ]),
            new(Loc.T("ScGroupFile"),
            [
                R("Ctrl+O", "ScOpen"),
                R("Ctrl+Shift+O", "ScOpenFolder"),
                R("Ctrl+S", "ScSaveAs"),
                R("Ctrl+Alt+S", "ScSaveCopyAs"),
                R("Ctrl+C", "ScCopyImage"),
                R("Ctrl+Shift+C", "ScCopyPath"),
                R("Ctrl+R", "ScResize"),
                R("Ctrl+P", "ScPrint"),
                R("E / Ctrl+E", "ScEdit"),
                R("K", "ScConvert"),
                R("C", "ScCollage"),
                R("Ctrl+Alt+V", "ScBatch")
            ]),
            new(Loc.T("ScGroupEdit"),
            [
                R("Ctrl+Z / Ctrl+Y", "ScUndoRedo"),
                R("Ctrl+S", "ScEditSave"),
                R("Ctrl+Shift+S", "ScEditSaveCopy"),
                R("Ctrl+Alt+C / V", "ScCopyPasteSettings"),
                R("\\", "ScCompare"),
                R("← ↑ → ↓", "ScCropNudge"),
                R("Del", "ScDeleteArea")
            ]),
            new(Loc.T("ScGroupBrush"),
            [
                R("[ / ]", "ScBrushSize"),
                R("Shift+[ / ]", "ScBrushHardness"),
                R("B / E", "ScBrushTool"),
                R("X", "ScBrushSwap"),
                R("Alt", "ScBrushSubtract"),
                R("Shift+Click", "ScBrushLine"),
                R("O", "ScShowMask")
            ]),
            new(Loc.T("ScGroupFlares"),
            [
                R("Shift+Click", "ScFlareAdd"),
                R("Alt+Click", "ScFlareRemove"),
                R("Alt+Drag", "ScFlareDuplicateDrag"),
                R("Ctrl+J", "ScFlareDuplicate"),
                R("Ctrl+Shift+N", "ScFlareNew"),
                R("Del", "ScFlareDelete"),
                R("H", "ScFlareHide"),
                R("Alt+Click 👁", "ScFlareIsolate"),
                R("Ctrl+[ / ]", "ScFlareOrder"),
                R("Alt+[ / ]", "ScFlareSelect"),
                R("← ↑ → ↓ · Shift", "ScFlareNudge")
            ]),
            new(Loc.T("ScGroupSlideshow"),
            [
                R("← / → · Wheel", "ScSlidePrevNext"),
                R("Space / P", "ScSlidePause"),
                R("Home / End", "ScFirstLast"),
                R("Click / Right-click", "ScSlideClick"),
                R("F11 / F", "ScFullScreen"),
                R("Esc", "ScSlideClose")
            ]),
            new(Loc.T("ScGroupCollage"),
            [
                R("Ctrl+Z / Ctrl+Y", "ScUndoRedo"),
                R("Ctrl+S", "ScSaveProject"),
                R("Ctrl+E", "ScExport"),
                R("Ctrl+↑ / ↓", "ScLayerStep"),
                R("Ctrl+Shift+↑ / ↓", "ScLayerEnd"),
                R("Del", "ScRemove")
            ]),
            new(Loc.T("ScGroupGeneral"),
            [
                R("Tab / Shift+Tab", "ScTab"),
                R("Enter / Space", "ScPress"),
                R("Esc", "ScBack"),
                R("F1", "ScShortcuts"),
                R("Ctrl+,", "ScSettings"),
                R("F11", "ScFullScreen")
            ])
        ];
    }
}
