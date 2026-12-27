using System.Globalization;

namespace PdfTool.Core;

public enum ShapeKind { Line, Arrow, DoubleArrow, Rectangle, Square, RoundedRectangle, Ellipse, Circle, Triangle, Diamond, Angle }

public enum LineDash { Solid, Dashed, Dotted }

/// <param name="Border">Null for no border.</param>
/// <param name="Fill">Null for no fill.</param>
/// <param name="Opacity">From 0 (invisible) to 1 (solid). Covers border and fill.</param>
public sealed record ShapeStyle(Rgb? Border, double Width = 2, LineDash Dash = LineDash.Solid, Rgb? Fill = null, double Opacity = 1)
{
    /// <summary>Lengths of the dashes and gaps, in points. Empty for a solid line.</summary>
    public IReadOnlyList<double> DashLengths => Dash switch
    {
        LineDash.Dashed => [Math.Max(3, Width * 3), Math.Max(2, Width * 2)],
        LineDash.Dotted => [0.01, Math.Max(2, Width * 2)], // with round ends, almost nothing is a dot
        _ => [],
    };
}

/// <summary>One piece of an outline. The points are the ends of straight steps, or groups of three for curves.</summary>
/// <param name="Solid">Filled with the border color, like an arrowhead.</param>
public sealed record Figure(ViewPoint Start, IReadOnlyList<ViewPoint> Points, bool Curved = false, bool Closed = false, bool Solid = false);

/// <summary>
/// A shape drawn on a page. It's saved as ordinary page content, so every PDF viewer shows it, with a tag that lets
/// this tool find it again and change it. Angles are in degrees.
/// </summary>
/// <param name="A">A line's start, a box's top-left corner before turning, or the end of an angle's first side.</param>
/// <param name="B">A line's end, a box's bottom-right corner before turning, or the corner of an angle.</param>
/// <param name="C">The end of an angle's second side. Not used by the others.</param>
/// <param name="Rotation">How far a box is turned clockwise around its center.</param>
public sealed record Shape(ShapeKind Kind, ViewPoint A, ViewPoint B, ShapeStyle Style, ViewPoint C = default, double Rotation = 0)
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    public bool IsLine => Kind is ShapeKind.Line or ShapeKind.Arrow or ShapeKind.DoubleArrow;
    public bool IsBox => !IsLine && Kind != ShapeKind.Angle;
    public ViewRect Box => ViewRect.Between(A, B);
    public ViewPoint Center => IsBox || IsLine ? Middle(A, B) : B;

    /// <summary>The border color, making sure that something always shows.</summary>
    public Rgb? LineColor => Style.Border ?? (IsBox && Style.Fill is not null ? null : Rgb.Black);
    public Rgb? FillColor => IsBox ? Style.Fill : null;

    // ---- Drawing one by dragging ----

    /// <param name="regular">Shift: equal sides, or a line at a multiple of 15 degrees.</param>
    public static Shape Drag(ShapeKind kind, ViewPoint from, ViewPoint to, ShapeStyle style, bool regular = false)
    {
        var shape = new Shape(kind, from, to, style);
        if (kind == ShapeKind.Angle)
        {
            if (regular) to = SnapDirection(from, to);
            return shape with { A = to, B = from, C = Turn(to, from, -45) };
        }
        if (shape.IsLine) return regular ? shape with { B = SnapDirection(from, to) } : shape;
        if (regular || shape.EqualSides)
        {
            double side = Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y));
            to = new(from.X + (to.X < from.X ? -side : side), from.Y + (to.Y < from.Y ? -side : side));
        }
        return shape with { A = new(Math.Min(from.X, to.X), Math.Min(from.Y, to.Y)), B = new(Math.Max(from.X, to.X), Math.Max(from.Y, to.Y)) };
    }

    private bool EqualSides => Kind is ShapeKind.Square or ShapeKind.Circle;

    // ---- Changing one ----

    public Shape Move(double x, double y) => this with { A = new(A.X + x, A.Y + y), B = new(B.X + x, B.Y + y), C = new(C.X + x, C.Y + y) };

    /// <summary>What the "angle" setting means: a box's turn, a line's direction, or how wide an angle is open.</summary>
    public double Degrees => Kind == ShapeKind.Angle ? Opening : Normalize(IsLine ? -Direction(A, B) : Rotation);

    public Shape WithDegrees(double degrees) => Kind == ShapeKind.Angle ? this with { C = Turn(A, B, C == A || Sweep > 0 ? degrees : -degrees) }
        : IsLine ? this with { A = Turn(A, Center, -degrees - Direction(A, B)), B = Turn(B, Center, -degrees - Direction(A, B)) }
        : this with { Rotation = Normalize(degrees) };

    private double Sweep => Normalize(Direction(B, C) - Direction(B, A) + 180) - 180;
    private double Opening => Math.Abs(Sweep);

    /// <summary>The spots to grab for resizing. Boxes have eight, clockwise from the top left. The others have their points.</summary>
    public IReadOnlyList<ViewPoint> Handles => IsLine ? [A, B] : !IsBox ? [A, B, C]
        : BoxHandles.Select(h => Turn(new(Center.X + h.X * Box.Width / 2, Center.Y + h.Y * Box.Height / 2), Center, Rotation)).ToList();

    private static readonly (int X, int Y)[] BoxHandles = [(-1, -1), (0, -1), (1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0)];

    public Shape DragHandle(int handle, ViewPoint to, bool regular = false)
    {
        if (IsLine) return handle == 0 ? this with { A = regular ? SnapDirection(B, to) : to } : this with { B = regular ? SnapDirection(A, to) : to };
        if (!IsBox)
            return handle == 1 ? this with { B = to } : handle == 0 ? this with { A = regular ? SnapDirection(B, to) : to } : this with { C = regular ? SnapDirection(B, to) : to };

        // The opposite side stays where it is, also when the box is turned.
        var (x, y) = BoxHandles[handle];
        var (w, h) = (Box.Width, Box.Height);
        var fixedPoint = Turn(new(Center.X - x * w / 2, Center.Y - y * h / 2), Center, Rotation);
        var pulled = Turn(to, fixedPoint, -Rotation);
        if (x != 0) w = Math.Max(Smallest, (pulled.X - fixedPoint.X) * x);
        if (y != 0) h = Math.Max(Smallest, (pulled.Y - fixedPoint.Y) * y);
        if (regular || EqualSides) w = h = x == 0 ? h : y == 0 ? w : Math.Max(w, h);
        var center = Turn(new(fixedPoint.X + x * w / 2, fixedPoint.Y + y * h / 2), fixedPoint, Rotation);
        return this with { A = new(center.X - w / 2, center.Y - h / 2), B = new(center.X + w / 2, center.Y + h / 2) };
    }

    /// <summary>Turns a box so that its top points at a spot.</summary>
    public Shape RotateTowards(ViewPoint to, bool regular = false)
    {
        double angle = Direction(Center, to) + 90;
        return this with { Rotation = Normalize(regular ? Math.Round(angle / 15) * 15 : angle) };
    }

    private const double Smallest = 2;

    // ---- Outline ----

    public IReadOnlyList<Figure> Outline()
    {
        if (IsLine) return LineFigures();
        if (Kind == ShapeKind.Angle) return AngleFigures();
        var (l, t, r, b) = (Box.X, Box.Y, Box.Right, Box.Bottom);
        var (cx, cy) = (Center.X, Center.Y);
        var figure = Kind switch
        {
            ShapeKind.Triangle => new Figure(new(cx, t), [new(r, b), new(l, b)], Closed: true),
            ShapeKind.Diamond => new Figure(new(cx, t), [new(r, cy), new(cx, b), new(l, cy)], Closed: true),
            ShapeKind.Ellipse or ShapeKind.Circle => Rounded(Box.Width / 2, Box.Height / 2),
            ShapeKind.RoundedRectangle => Rounded(Math.Min(Box.Width, Box.Height) * 0.2, Math.Min(Box.Width, Box.Height) * 0.2),
            _ => new Figure(new(l, t), [new(r, t), new(r, b), new(l, b)], Closed: true),
        };
        return [figure with { Start = Turn(figure.Start, Center, Rotation), Points = figure.Points.Select(p => Turn(p, Center, Rotation)).ToList() }];

        // Four quarter circles, joined by curves that happen to be straight.
        Figure Rounded(double rx, double ry)
        {
            const double k = 1 - 0.5522847498;
            ViewPoint[] points =
            [
                .. Straight(new(l + rx, t), new(r - rx, t)), new(r - rx * k, t), new(r, t + ry * k), new(r, t + ry),
                .. Straight(new(r, t + ry), new(r, b - ry)), new(r, b - ry * k), new(r - rx * k, b), new(r - rx, b),
                .. Straight(new(r - rx, b), new(l + rx, b)), new(l + rx * k, b), new(l, b - ry * k), new(l, b - ry),
                .. Straight(new(l, b - ry), new(l, t + ry)), new(l, t + ry * k), new(l + rx * k, t), new(l + rx, t),
            ];
            return new(new(l + rx, t), points, Curved: true, Closed: true);
        }

        static ViewPoint[] Straight(ViewPoint from, ViewPoint to) => Distance(from, to) < 0.001 ? [] : [from, to, to];
    }

    private List<Figure> LineFigures()
    {
        double length = Distance(A, B);
        if (Kind == ShapeKind.Line || length < 0.1) return [new(A, [length < 0.1 ? B with { X = B.X + 0.1 } : B])];
        double head = Math.Min(Math.Max(8, Style.Width * 4), Kind == ShapeKind.DoubleArrow ? length / 2 : length);
        var heads = new List<Figure> { Head(A, B) };
        var (from, to) = (A, Along(B, A, head * 0.8));
        if (Kind == ShapeKind.DoubleArrow)
        {
            heads.Add(Head(B, A));
            from = Along(A, B, head * 0.8);
        }
        return [new(from, [to]), .. heads];

        Figure Head(ViewPoint tail, ViewPoint tip)
        {
            var back = Along(tip, tail, head);
            double x = (tip.X - tail.X) / length * head * 0.42, y = (tip.Y - tail.Y) / length * head * 0.42;
            return new(tip, [new(back.X - y, back.Y + x), new(back.X + y, back.Y - x)], Closed: true, Solid: true);
        }
        ViewPoint Along(ViewPoint start, ViewPoint end, double by) => new(start.X + (end.X - start.X) / length * by, start.Y + (end.Y - start.Y) / length * by);
    }

    private List<Figure> AngleFigures()
    {
        var sides = new Figure(A, [B, C]);
        double radius = Math.Min(24, 0.4 * Math.Min(Distance(A, B), Distance(B, C))), start = Direction(B, A), sweep = Sweep;
        if (radius < 1 || Math.Abs(sweep) < 1) return [sides];
        int steps = (int)Math.Ceiling(Math.Abs(sweep) / 90);
        double step = sweep / steps, bend = 4.0 / 3 * Math.Tan(step * Math.PI / 180 / 4);
        var points = new List<ViewPoint>();
        for (int i = 0; i < steps; i++)
        {
            var (from, to) = (Unit(start + i * step), Unit(start + (i + 1) * step));
            points.Add(new(B.X + radius * (from.X - bend * from.Y), B.Y + radius * (from.Y + bend * from.X)));
            points.Add(new(B.X + radius * (to.X + bend * to.Y), B.Y + radius * (to.Y - bend * to.X)));
            points.Add(new(B.X + radius * to.X, B.Y + radius * to.Y));
        }
        var first = Unit(start);
        return [sides, new(new(B.X + radius * first.X, B.Y + radius * first.Y), points, Curved: true)];
    }

    /// <summary>The space it takes up, not counting the thickness of the border.</summary>
    public ViewRect Bounds
    {
        get
        {
            var points = Outline().SelectMany(Flatten).ToList();
            return ViewRect.Between(new(points.Min(p => p.X), points.Min(p => p.Y)), new(points.Max(p => p.X), points.Max(p => p.Y)));
        }
    }

    /// <summary>The space it takes up, border included.</summary>
    public ViewRect PaintedArea => Bounds.Inflate(LineColor is null ? 0 : Style.Width); // corners stick out more than half the width

    /// <summary>True if a click here is on the shape. The inside only counts if it's filled.</summary>
    public bool IsHit(ViewPoint at, double tolerance)
    {
        double reach = tolerance + Style.Width / 2;
        foreach (var figure in Outline())
        {
            var points = Flatten(figure);
            if (figure.Closed) points.Add(points[0]);
            bool inside = false;
            for (int i = 1; i < points.Count; i++)
            {
                var (p, q) = (points[i - 1], points[i]);
                if (DistanceToLine(at, p, q) <= reach) return true;
                if (p.Y > at.Y != q.Y > at.Y && at.X < (q.X - p.X) * (at.Y - p.Y) / (q.Y - p.Y) + p.X) inside = !inside;
            }
            if (inside && (figure.Solid || FillColor is not null)) return true;
        }
        return false;
    }

    private static List<ViewPoint> Flatten(Figure figure)
    {
        var points = new List<ViewPoint> { figure.Start };
        if (!figure.Curved) { points.AddRange(figure.Points); return points; }
        for (int i = 0; i + 2 < figure.Points.Count; i += 3)
        {
            var (a, b, c, d) = (points[^1], figure.Points[i], figure.Points[i + 1], figure.Points[i + 2]);
            for (int n = 1; n <= 12; n++)
            {
                double t = n / 12.0, u = 1 - t;
                points.Add(new(u * u * u * a.X + 3 * u * u * t * b.X + 3 * u * t * t * c.X + t * t * t * d.X, u * u * u * a.Y + 3 * u * u * t * b.Y + 3 * u * t * t * c.Y + t * t * t * d.Y));
            }
        }
        return points;
    }

    // ---- The tag in the PDF ----

    internal const string TagName = "PDFToolShape";

    /// <summary>
    /// Written in the page's own coordinates, so it stays right when the page is turned. A box is its center and size,
    /// because its corners would trade places.
    /// </summary>
    internal string ToTag(Func<ViewPoint, (double X, double Y)> toPage, int pageRotation)
    {
        var (a, b, c) = (toPage(IsBox ? Center : A), IsBox ? (Box.Width, Box.Height) : toPage(B), Kind == ShapeKind.Angle ? toPage(C) : default);
        double rotation = Normalize(Rotation - 90 * pageRotation);
        return string.Create(CultureInfo.InvariantCulture,
            $"1;{Id};{Kind};{a.X:0.###};{a.Y:0.###};{b.Item1:0.###};{b.Item2:0.###};{c.X:0.###};{c.Y:0.###};{rotation:0.###};{Style.Border?.ToString() ?? "-"};{Style.Width:0.###};{Style.Dash};{Style.Fill?.ToString() ?? "-"};{Style.Opacity:0.###}");
    }

    /// <summary>Null if the tag is from a newer version, or was damaged by another program.</summary>
    internal static Shape? FromTag(string tag, Func<double, double, ViewPoint> toView, int pageRotation)
    {
        var parts = tag.Split(';');
        if (parts.Length != 15 || parts[0] != "1" || parts[1].Length == 0
            || !Enum.TryParse(parts[2], out ShapeKind kind) || !Enum.IsDefined(kind) || !Enum.TryParse(parts[12], out LineDash dash) || !Enum.IsDefined(dash)) return null;
        var n = new double[15];
        foreach (int i in new[] { 3, 4, 5, 6, 7, 8, 9, 11, 14 })
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out n[i]) || !(Math.Abs(n[i]) < 1e6)) return null;
        Rgb? border, fill;
        try { (border, fill) = (Color(parts[10]), Color(parts[13])); }
        catch (PdfToolException) { return null; }

        var style = new ShapeStyle(border, Math.Clamp(n[11], 0, 100), dash, fill, Math.Clamp(n[14], 0, 1));
        var shape = new Shape(kind, toView(n[3], n[4]), default, style) { Id = parts[1] };
        if (!shape.IsBox) return shape with { B = toView(n[5], n[6]), C = kind == ShapeKind.Angle ? toView(n[7], n[8]) : default };
        var (center, w, h) = (shape.A, Math.Abs(n[5]), Math.Abs(n[6]));
        return shape with { A = new(center.X - w / 2, center.Y - h / 2), B = new(center.X + w / 2, center.Y + h / 2), Rotation = Normalize(n[9] + 90 * pageRotation) };

        static Rgb? Color(string text) => text == "-" ? null : Rgb.Parse(text);
    }

    // ---- Geometry. Y points down, so positive angles turn clockwise. ----

    private static ViewPoint Middle(ViewPoint a, ViewPoint b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);
    private static double Distance(ViewPoint a, ViewPoint b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
    private static double Direction(ViewPoint from, ViewPoint to) => Math.Atan2(to.Y - from.Y, to.X - from.X) * 180 / Math.PI;
    private static (double X, double Y) Unit(double degrees) => (Math.Cos(degrees * Math.PI / 180), Math.Sin(degrees * Math.PI / 180));

    /// <summary>From 0 up to, but not including, 360.</summary>
    private static double Normalize(double degrees) => ((Math.Round(degrees, 3) % 360) + 360) % 360;

    private static ViewPoint Turn(ViewPoint p, ViewPoint around, double degrees)
    {
        if (degrees == 0) return p;
        var (cos, sin) = Unit(degrees);
        double x = p.X - around.X, y = p.Y - around.Y;
        return new(around.X + x * cos - y * sin, around.Y + x * sin + y * cos);
    }

    private static ViewPoint SnapDirection(ViewPoint from, ViewPoint to)
    {
        var (x, y) = Unit(Math.Round(Direction(from, to) / 15) * 15);
        double length = Distance(from, to);
        return new(from.X + x * length, from.Y + y * length);
    }

    private static double DistanceToLine(ViewPoint p, ViewPoint a, ViewPoint b)
    {
        double x = b.X - a.X, y = b.Y - a.Y, length = x * x + y * y;
        double t = length == 0 ? 0 : Math.Clamp(((p.X - a.X) * x + (p.Y - a.Y) * y) / length, 0, 1);
        return Distance(p, new(a.X + t * x, a.Y + t * y));
    }
}
