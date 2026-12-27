namespace PdfTool.Core;

public enum Alignment { Left, Center, Right, Top, Middle, Bottom, SpreadAcross, SpreadDown }

/// <summary>Lining shapes up with each other and with the page.</summary>
public static class ShapeLayout
{
    /// <summary>Several shapes line up with each other. A single one lines up with the page.</summary>
    public static IReadOnlyList<Shape> Align(IReadOnlyList<Shape> shapes, Alignment how, PageSize page)
    {
        if (shapes.Count == 0) return shapes;
        if (how is Alignment.SpreadAcross or Alignment.SpreadDown) return Spread(shapes, how == Alignment.SpreadAcross);
        var to = shapes.Count == 1 ? new ViewRect(0, 0, page.Width, page.Height) : shapes.Select(s => s.Bounds).Aggregate((a, b) => a.Union(b));
        return shapes.Select(s =>
        {
            var b = s.Bounds;
            return how switch
            {
                Alignment.Left => s.Move(to.X - b.X, 0),
                Alignment.Center => s.Move(to.X + to.Width / 2 - b.X - b.Width / 2, 0),
                Alignment.Right => s.Move(to.Right - b.Right, 0),
                Alignment.Top => s.Move(0, to.Y - b.Y),
                Alignment.Middle => s.Move(0, to.Y + to.Height / 2 - b.Y - b.Height / 2),
                _ => s.Move(0, to.Bottom - b.Bottom),
            };
        }).ToList();
    }

    /// <summary>Makes the gaps equal. The first and last shape stay where they are.</summary>
    private static IReadOnlyList<Shape> Spread(IReadOnlyList<Shape> shapes, bool across)
    {
        if (shapes.Count < 3) return shapes;
        var ordered = shapes.Select(s => (Shape: s, Start: across ? s.Bounds.X : s.Bounds.Y, Size: across ? s.Bounds.Width : s.Bounds.Height))
            .OrderBy(s => s.Start + s.Size / 2).ToList();
        double gap = (ordered[^1].Start + ordered[^1].Size - ordered[0].Start - ordered.Sum(s => s.Size)) / (ordered.Count - 1);
        double at = ordered[0].Start;
        var moved = new Dictionary<string, Shape>();
        foreach (var (shape, start, size) in ordered)
        {
            moved[shape.Id] = across ? shape.Move(at - start, 0) : shape.Move(0, at - start);
            at += size + gap;
        }
        return shapes.Select(s => moved[s.Id]).ToList();
    }

    /// <summary>
    /// How far to nudge something being dragged so that an edge or its middle lines up with another shape or the middle
    /// of the page, and where to draw the guide lines. A null guide means nothing was close enough.
    /// </summary>
    public static (double X, double Y, double? GuideX, double? GuideY) Snap(ViewRect moving, IEnumerable<ViewRect> others, PageSize page, double within)
    {
        var list = others.ToList();
        var (x, guideX) = Nearest([moving.X, moving.X + moving.Width / 2, moving.Right],
            [page.Width / 2, .. list.SelectMany(o => new[] { o.X, o.X + o.Width / 2, o.Right })], within);
        var (y, guideY) = Nearest([moving.Y, moving.Y + moving.Height / 2, moving.Bottom],
            [page.Height / 2, .. list.SelectMany(o => new[] { o.Y, o.Y + o.Height / 2, o.Bottom })], within);
        return (x, y, guideX, guideY);
    }

    private static (double By, double? At) Nearest(double[] mine, double[] theirs, double within)
    {
        (double By, double? At) best = (0, null);
        foreach (double m in mine)
            foreach (double t in theirs)
                if (Math.Abs(t - m) <= within && (best.At is null || Math.Abs(t - m) < Math.Abs(best.By))) best = (t - m, t);
        return best;
    }
}
