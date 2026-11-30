using SkiaSharp;

namespace PICTUREit.Core.Editing;

/// <summary>
/// Keeps the result of the first, expensive render stage (orientation → redactions → mask/background effects) for the
/// live preview: moving a colour, look or effect slider then skips the background blur. The key is the source bitmap
/// (by reference) plus the parts of the state that stage uses. Thread-safe; returns copies.
/// </summary>
public sealed class RenderCache : IDisposable
{
    private readonly object _gate = new();
    private SKBitmap? _source;
    private EditState? _key;
    private SKBitmap? _bitmap;

    /// <summary>Only worth it when the stage does more than rotate.</summary>
    private static bool Worth(EditState s) => s.HasRedactions || !s.Local.IsNeutral || !s.Paint.IsNeutral;

    private static bool SameStage(EditState a, EditState b) =>
        a.Orientation == b.Orientation && a.Redactions == b.Redactions && Equals(a.Mask, b.Mask) && Equals(a.Local, b.Local) && Equals(a.Paint, b.Paint);

    public SKBitmap? TryGet(SKBitmap source, EditState state)
    {
        lock (_gate)
        {
            return Worth(state) && _bitmap is not null && ReferenceEquals(_source, source) && _key is not null && SameStage(_key, state)
                ? _bitmap.Copy()
                : null;
        }
    }

    public void Store(SKBitmap source, EditState state, SKBitmap result)
    {
        if (!Worth(state))
        {
            return;
        }

        var copy = result.Copy();
        lock (_gate)
        {
            _bitmap?.Dispose();
            _bitmap = copy;
            _source = source;
            _key = state;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _bitmap?.Dispose();
            _bitmap = null;
            _source = null;
        }
    }
}
