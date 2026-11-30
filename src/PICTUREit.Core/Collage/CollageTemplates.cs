namespace PICTUREit.Core.Collage;

/// <summary>A slot of a template (fractions of the inner area).</summary>
public readonly record struct CellRect(double X, double Y, double W, double H);

public sealed record CollageTemplate(string Id, IReadOnlyList<CellRect> Cells)
{
    public int Count => Cells.Count;
}

/// <summary>
/// Built-in layouts for 1 … 9 pictures, generated from a few rules (rows, columns, one big picture plus a grid, mosaic).
/// Own layouts; no third-party templates.
/// </summary>
public static class CollageTemplates
{
    public static IReadOnlyList<CollageTemplate> All { get; } = Build();

    /// <summary>Templates for <paramref name="count"/> pictures: the built-in ones up to 9, generated grids above (up to 50).</summary>
    public static IEnumerable<CollageTemplate> For(int count) =>
        count <= 9 ? All.Where(t => t.Count == count) : Grids(Math.Clamp(count, 10, CollageDocument.MaxPictures));

    public static CollageTemplate? Find(string? id) =>
        All.FirstOrDefault(t => t.Id == id) ??
        (id is not null && id.StartsWith('g') && id.Split('-') is [var n, ..] && int.TryParse(n[1..], out var count) ? Grids(count).FirstOrDefault(t => t.Id == id) : null);

    /// <summary>The first template for <paramref name="count"/> pictures (1 … 50).</summary>
    public static CollageTemplate Default(int count) => For(Math.Clamp(count, 1, CollageDocument.MaxPictures)).First();

    /// <summary>
    /// Grids for 10 … 50 pictures: rows as even as possible (the last rows get one picture less), the same with columns, and a
    /// grid with one wide picture on top.
    /// </summary>
    private static IEnumerable<CollageTemplate> Grids(int count)
    {
        var columns = (int)Math.Ceiling(Math.Sqrt(count));
        var rows = (int)Math.Ceiling(count / (double)columns);
        // Spread the pictures over the rows: some rows have one fewer.
        var perRow = Enumerable.Range(0, rows).Select(r => count / rows + (r < count % rows ? 1 : 0)).ToArray();
        yield return new CollageTemplate($"g{count}-rows", Rows(perRow).ToList());
        yield return new CollageTemplate($"g{count}-cols", Transpose(Rows(perRow)).ToList());
        var rest = count - 1;
        var restColumns = (int)Math.Ceiling(Math.Sqrt(rest));
        var restRows = (int)Math.Ceiling(rest / (double)restColumns);
        var restPerRow = Enumerable.Range(0, restRows).Select(r => rest / restRows + (r < rest % restRows ? 1 : 0)).ToArray();
        const double top = 0.34;
        var cells = new List<CellRect> { new(0, 0, 1, top) };
        cells.AddRange(Rows(restPerRow).Select(c => c with { Y = top + c.Y * (1 - top), H = c.H * (1 - top) }));
        yield return new CollageTemplate($"g{count}-hero", cells);
    }

    private static List<CollageTemplate> Build()
    {
        var list = new List<CollageTemplate>();
        void Add(string id, IEnumerable<CellRect> cells)
        {
            var c = cells.ToList();
            if (list.All(t => t.Id != id))
            {
                list.Add(new CollageTemplate(id, c));
            }
        }

        Add("1", [new CellRect(0, 0, 1, 1)]);

        // Rows with n pictures each, and the same turned into columns.
        int[][] rowSets =
        [
            [2], [1, 1], [3], [1, 2], [2, 1], [1, 1, 1], [2, 2], [1, 3], [3, 1], [4], [1, 1, 1, 1],
            [2, 3], [3, 2], [1, 2, 2], [2, 1, 2], [3, 3], [2, 2, 2], [2, 4], [4, 2], [1, 2, 3], [3, 4], [4, 3],
            [2, 3, 2], [1, 3, 3], [4, 4], [2, 2, 2, 2], [3, 2, 3], [3, 3, 3], [2, 3, 4], [4, 1, 4]
        ];
        foreach (var rows in rowSets)
        {
            Add("r" + string.Join("-", rows), Rows(rows));
        }

        foreach (var cols in rowSets.Where(r => r.Length > 1 || r[0] > 1))
        {
            Add("c" + string.Join("-", cols), Transpose(Rows(cols)));
        }

        // One big picture plus a column (or grid) of small ones, on each side.
        for (var small = 2; small <= 8; small++)
        {
            var columns = small <= 4 ? 1 : 2;
            foreach (var side in new[] { "l", "r", "t", "b" })
            {
                Add($"big{side}{small}", BigPlus(side, small, columns, small <= 3 ? 0.62 : 0.55));
            }
        }

        // Mosaic: a 2×2 block in a 3×3 grid (6 pictures), and a centre picture in a ring (5, 9).
        Add("mosaic6", Mosaic3());
        Add("center5", [new(0, 0, 0.5, 0.5), new(0.5, 0, 0.5, 0.5), new(0, 0.5, 0.5, 0.5), new(0.5, 0.5, 0.5, 0.5), new(0.25, 0.25, 0.5, 0.5)]);
        return [.. list.OrderBy(t => t.Count).ThenBy(t => Rank(t.Id))];
    }

    private static int Rank(string id)
    {
        var uniform = id.Length > 1 && id[0] is 'r' or 'c' && !id.StartsWith("center", StringComparison.Ordinal)
                      && id[1..].Split('-').Distinct().Count() == 1;
        return id switch
        {
            _ when uniform && id[0] == 'r' => 0,
            _ when uniform => 1,
            _ when id.StartsWith("big", StringComparison.Ordinal) => 2,
            _ when id.StartsWith("mosaic", StringComparison.Ordinal) || id.StartsWith("center", StringComparison.Ordinal) => 3,
            _ when id[0] == 'r' => 4,
            _ => 5
        };
    }

    private static IEnumerable<CellRect> Rows(int[] rows)
    {
        var h = 1.0 / rows.Length;
        for (var r = 0; r < rows.Length; r++)
        {
            var w = 1.0 / rows[r];
            for (var c = 0; c < rows[r]; c++)
            {
                yield return new CellRect(c * w, r * h, w, h);
            }
        }
    }

    private static IEnumerable<CellRect> Transpose(IEnumerable<CellRect> cells) => cells.Select(c => new CellRect(c.Y, c.X, c.H, c.W));

    private static IEnumerable<CellRect> BigPlus(string side, int small, int columns, double big)
    {
        var rest = 1 - big;
        var perColumn = (int)Math.Ceiling(small / (double)columns);
        var cells = new List<CellRect> { new(0, 0, big, 1) };
        var placed = 0;
        for (var c = 0; c < columns; c++)
        {
            var n = Math.Min(perColumn, small - placed);
            var cw = rest / columns;
            for (var i = 0; i < n; i++)
            {
                cells.Add(new CellRect(big + c * cw, i / (double)n, cw, 1.0 / n));
            }

            placed += n;
        }

        return side switch
        {
            "r" => cells.Select(c => new CellRect(1 - c.X - c.W, c.Y, c.W, c.H)),
            "t" => Transpose(cells),
            "b" => Transpose(cells).Select(c => new CellRect(c.X, 1 - c.Y - c.H, c.W, c.H)),
            _ => cells
        };
    }

    private static IEnumerable<CellRect> Mosaic3()
    {
        const double t = 1.0 / 3;
        yield return new CellRect(0, 0, 2 * t, 2 * t);
        yield return new CellRect(2 * t, 0, t, t);
        yield return new CellRect(2 * t, t, t, t);
        yield return new CellRect(0, 2 * t, t, t);
        yield return new CellRect(t, 2 * t, t, t);
        yield return new CellRect(2 * t, 2 * t, t, t);
    }
}
