using System.Globalization;

namespace PdfTool.Core;

/// <summary>A problem to show to the user as-is, without a stack trace.</summary>
public class PdfToolException(string message) : Exception(message);

/// <summary>A point on the page as you see it: PDF points (1/72 inch) from the top-left corner.</summary>
public readonly record struct ViewPoint(double X, double Y);

/// <summary>An area on the page as you see it: PDF points from the top-left corner.</summary>
public readonly record struct ViewRect(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public bool Contains(double x, double y) => x >= X && x <= Right && y >= Y && y <= Bottom;
    public bool Contains(ViewRect o) => Contains(o.X, o.Y) && Contains(o.Right, o.Bottom);
    public bool Intersects(ViewRect o) => X < o.Right && o.X < Right && Y < o.Bottom && o.Y < Bottom;
    public ViewRect Inflate(double by) => new(X - by, Y - by, Width + 2 * by, Height + 2 * by);

    public static ViewRect Between(ViewPoint a, ViewPoint b) =>
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    public ViewRect Union(ViewRect o)
    {
        double x = Math.Min(X, o.X), y = Math.Min(Y, o.Y);
        return new(x, y, Math.Max(Right, o.Right) - x, Math.Max(Bottom, o.Bottom) - y);
    }
}

public readonly record struct PageSize(double Width, double Height);

public readonly record struct Rgb(byte R, byte G, byte B)
{
    public static readonly Rgb Black = new(0, 0, 0);
    public static readonly Rgb White = new(255, 255, 255);
    public static readonly Rgb Ink = new(16, 42, 120);

    private static readonly Dictionary<string, Rgb> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["black"] = Black,
        ["white"] = White,
        ["blue"] = Ink,
        ["red"] = new(192, 24, 24),
        ["gray"] = new(110, 110, 110),
        ["green"] = new(20, 110, 50),
        ["yellow"] = new(255, 221, 51),
        ["orange"] = new(230, 110, 20),
        ["purple"] = new(110, 50, 150),
    };

    public static Rgb Parse(string text)
    {
        if (Names.TryGetValue(text, out var named)) return named;
        var hex = text.TrimStart('#');
        if (hex.Length == 6 && int.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int v))
            return new((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        throw new PdfToolException($"'{text}' is not a color. Use {string.Join(", ", Names.Keys)} or a hex value like #1A2B3C.");
    }

    public override string ToString() => $"#{R:X2}{G:X2}{B:X2}";
}

public sealed record TextStyle(TextFont Font, double Size, Rgb Color, bool Bold = false, bool Italic = false);

/// <summary>A run of text found on a page that can be retyped.</summary>
public sealed record TextLine(string Text, ViewRect Bounds, ViewPoint Baseline, TextStyle Style, bool Invisible);

/// <summary>What was really done to the content under a white-out or a retype.</summary>
/// <param name="TextRemains">Some covered text could not be deleted and can still be copied out of the file.</param>
/// <param name="PictureUnderneath">An image or graphic group is under the area. It is hidden, not deleted.</param>
public sealed record EditResult(byte[] Pdf, bool TextRemains, bool PictureUnderneath)
{
    public string? Warning => (TextRemains, PictureUnderneath) switch
    {
        (true, _) => "Covered, but some text underneath is still in the file and could be copied out. Don't rely on this to hide private information.",
        (_, true) => "Covered, but the picture or graphic underneath is still in the file. Don't rely on this to hide private information.",
        _ => null,
    };
}
