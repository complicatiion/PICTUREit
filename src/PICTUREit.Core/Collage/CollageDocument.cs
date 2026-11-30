using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using PICTUREit.Core.Diagnostics;
using PICTUREit.Core.Files;

namespace PICTUREit.Core.Collage;

/// <summary>
/// One picture slot. <see cref="X"/> … <see cref="Height"/> are fractions of the area inside the outer margin. The picture
/// fills the slot (cover); <see cref="Zoom"/> ≥ 1 enlarges it, <see cref="PanX"/>/<see cref="PanY"/> (−1 … 1) move it inside.
/// </summary>
public sealed record CollageCell
{
    public double X { get; init; }
    public double Y { get; init; }
    public double Width { get; init; } = 1;
    public double Height { get; init; } = 1;

    /// <summary>Picture file (null = empty slot).</summary>
    public string? Path { get; init; }

    public double Zoom { get; init; } = 1;
    public double PanX { get; init; }
    public double PanY { get; init; }

    /// <summary>Quarter turns of the picture inside the slot (0 … 3).</summary>
    public int Turns { get; init; }

    /// <summary>Free layout: rotation of the whole slot in degrees.</summary>
    public double Rotation { get; init; }

    public CollageCell WithFrame(double x, double y, double w, double h) => this with { X = x, Y = y, Width = w, Height = h };
}

public sealed record CollageText
{
    public string Text { get; init; } = "";

    /// <summary>Centre as fractions of the canvas.</summary>
    public double X { get; init; } = 0.5;

    public double Y { get; init; } = 0.5;

    /// <summary>Font size as a fraction of the canvas height.</summary>
    public double Size { get; init; } = 0.07;

    /// <summary>#RRGGBB.</summary>
    public string Color { get; init; } = "#FFFFFF";

    public string Font { get; init; } = "";

    public bool Bold { get; init; } = true;

    public bool Shadow { get; init; } = true;

    public double Rotation { get; init; }
}

public enum CollageBackground
{
    Color,
    Gradient,

    /// <summary>The first picture, blurred and a little darker, fills the canvas.</summary>
    BlurredPhoto,

    /// <summary>No background: PNG / WebP keep full transparency (JPEG has none – exported as PNG).</summary>
    Transparent
}

/// <summary>A collage: canvas size, slots with pictures, spacing, corners, background and text. Saved as JSON (.picollage).</summary>
public sealed record CollageDocument
{
    public const string Extension = ".picollage";

    /// <summary>Most pictures in one collage (memory: each one stays as a preview while editing).</summary>
    public const int MaxPictures = 50;

    /// <summary>Own canvas size: limits per side in pixels.</summary>
    public const int MinSide = 100;

    public const int MaxSide = 8000;

    public int Width { get; init; } = 2048;

    public int Height { get; init; } = 2048;

    /// <summary>Template the slots came from (empty = free layout).</summary>
    public string TemplateId { get; init; } = "";

    public ImmutableArray<CollageCell> Cells { get; init; } = ImmutableArray<CollageCell>.Empty;

    /// <summary>Free layout: slots can be moved, resized and rotated anywhere (with shadow and frame).</summary>
    public bool Freeform { get; init; }

    /// <summary>Gap between slots, fraction of the shorter canvas side (0 … 0.1).</summary>
    public double Spacing { get; init; } = 0.012;

    /// <summary>Outer margin, fraction of the shorter canvas side (0 … 0.15).</summary>
    public double Margin { get; init; } = 0.02;

    /// <summary>Corner radius, fraction of the shorter canvas side (0 … 0.1).</summary>
    public double Radius { get; init; }

    public CollageBackground Background { get; init; } = CollageBackground.Color;

    public string Color1 { get; init; } = "#FFFFFF";

    public string Color2 { get; init; } = "#2563EB";

    public double GradientAngle { get; init; } = 135;

    /// <summary>Free layout: white frame around each picture (fraction of the shorter side) and drop shadow.</summary>
    public double Frame { get; init; } = 0.008;

    public bool Shadow { get; init; } = true;

    public ImmutableArray<CollageText> Texts { get; init; } = ImmutableArray<CollageText>.Empty;

    public int PictureCount => Cells.Count(c => c.Path is not null);

    /// <summary>Puts <paramref name="paths"/> into the slots in order (extra slots stay empty).</summary>
    public CollageDocument Fill(IReadOnlyList<string> paths)
    {
        var cells = Cells.ToBuilder();
        for (var i = 0; i < cells.Count; i++)
        {
            cells[i] = cells[i] with { Path = i < paths.Count ? paths[i] : null, Zoom = 1, PanX = 0, PanY = 0, Turns = 0 };
        }

        return this with { Cells = cells.ToImmutable() };
    }

    /// <summary>Same pictures in another template (by order); pictures beyond the new slot count are dropped.</summary>
    public CollageDocument WithTemplate(CollageTemplate template)
    {
        var paths = Cells.Where(c => c.Path is not null).Select(c => c.Path!).ToList();
        var cells = template.Cells.Select(r => new CollageCell { X = r.X, Y = r.Y, Width = r.W, Height = r.H }).ToImmutableArray();
        return (this with { TemplateId = template.Id, Cells = cells, Freeform = false }).Fill(paths);
    }

    /// <summary>Free layout: the slot (picture) at <paramref name="from"/> moves to the drawing position <paramref name="to"/> (0 = back).</summary>
    public CollageDocument MoveCell(int from, int to)
    {
        if (from < 0 || from >= Cells.Length)
        {
            return this;
        }

        to = Math.Clamp(to, 0, Cells.Length - 1);
        if (to == from)
        {
            return this;
        }

        var cell = Cells[from];
        return this with { Cells = Cells.RemoveAt(from).Insert(to, cell) };
    }

    /// <summary>Text layers are drawn above the pictures, in their own order (0 = back).</summary>
    public CollageDocument MoveText(int from, int to)
    {
        if (from < 0 || from >= Texts.Length)
        {
            return this;
        }

        to = Math.Clamp(to, 0, Texts.Length - 1);
        if (to == from)
        {
            return this;
        }

        var text = Texts[from];
        return this with { Texts = Texts.RemoveAt(from).Insert(to, text) };
    }

    /// <summary>Free layout from the current slots: each picture keeps its place, slightly turned for a scattered look.</summary>
    public CollageDocument ToFreeform()
    {
        if (Freeform)
        {
            return this;
        }

        var cells = Cells.Select((c, i) => c with
        {
            X = c.X + c.Width * 0.06, Y = c.Y + c.Height * 0.06, Width = c.Width * 0.88, Height = c.Height * 0.88,
            Rotation = (i % 2 == 0 ? -1 : 1) * (2 + i % 3 * 1.5)
        }).ToImmutableArray();
        return this with { Freeform = true, TemplateId = "", Cells = cells };
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public void Save(string path)
    {
        // Paths next to the project file are stored relative, so a folder with collage and pictures can be moved.
        var folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path)) ?? "";
        var stored = this with
        {
            Cells = Cells.Select(c => c.Path is { } p && IsInside(p, folder) ? c with { Path = System.IO.Path.GetRelativePath(folder, p) } : c)
                .ToImmutableArray()
        };
        AtomicFile.Write(path, System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(stored, Json)));
    }

    public static CollageDocument? Load(string path)
    {
        try
        {
            var doc = JsonSerializer.Deserialize<CollageDocument>(File.ReadAllText(path), Json);
            if (doc is null)
            {
                return null;
            }

            var folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path)) ?? "";
            return doc.Normalize() with
            {
                Cells = doc.Cells.Select(c => c.Path is { } p && !System.IO.Path.IsPathRooted(p) ? c with { Path = System.IO.Path.GetFullPath(System.IO.Path.Combine(folder, p)) } : c)
                    .ToImmutableArray()
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            Log.Warn($"Collage: cannot read {path}: {e.Message}");
            return null;
        }
    }

    /// <summary>Values in their ranges (files from elsewhere).</summary>
    public CollageDocument Normalize() => this with
    {
        Width = Math.Clamp(Width, 64, 16384),
        Height = Math.Clamp(Height, 64, 16384),
        Spacing = Math.Clamp(Spacing, 0, 0.1),
        Margin = Math.Clamp(Margin, 0, 0.15),
        Radius = Math.Clamp(Radius, 0, 0.1),
        Frame = Math.Clamp(Frame, 0, 0.05),
        Cells = Cells.IsDefault ? [] : Cells.Take(MaxPictures).Select(c => c with { Zoom = Math.Clamp(c.Zoom, 1, 8), PanX = Math.Clamp(c.PanX, -1, 1), PanY = Math.Clamp(c.PanY, -1, 1), Turns = ((c.Turns % 4) + 4) % 4 }).ToImmutableArray(),
        Texts = Texts.IsDefault ? [] : Texts.Take(20).ToImmutableArray()
    };

    private static bool IsInside(string path, string folder)
    {
        var full = System.IO.Path.GetFullPath(path);
        return folder.Length > 0 && full.StartsWith(folder.TrimEnd(System.IO.Path.DirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}
