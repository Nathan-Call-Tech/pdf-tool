using System.Text.Json;
using System.Text.Json.Serialization;

namespace PdfTool.Core;

/// <summary>
/// A visible signature: a typed name or a drawing, with an optional date line underneath.
/// It is a picture of a signature, not a certificate: it doesn't prove who signed or detect later changes.
/// </summary>
public sealed record SignatureStamp
{
    public string Name { get; init; } = "";
    public SignatureFont Font { get; init; } = SignatureFont.GreatVibes;
    /// <summary>Pen strokes, in any unit. When present they are used instead of the typed name.</summary>
    public IReadOnlyList<IReadOnlyList<ViewPoint>>? Strokes { get; init; }
    public bool ShowTimestamp { get; init; } = true;
    public string Color { get; init; } = Rgb.Ink.ToString();

    [JsonIgnore] public bool IsDrawn => Strokes is { Count: > 0 };
    [JsonIgnore] public bool IsEmpty => !IsDrawn && string.IsNullOrWhiteSpace(Name);

    // ---- The signature remembered between uses ----

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Nathan Call Tech", "PDF Tool", "signature.json");

    public static SignatureStamp? Load(string path)
    {
        try { return JsonSerializer.Deserialize<SignatureStamp>(File.ReadAllText(path)); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this));
    }

    // ---- Layout and drawing ----

    public static string FormatTime(DateTimeOffset time) =>
        FormattableString.Invariant($"{time:yyyy-MM-dd h:mm tt} (UTC{time:zzz})");

    private sealed record Layout(PageSize Size, double SignatureHeight, double FontSize, double SmallSize, string? Caption);

    private Layout Arrange(double width, DateTimeOffset time)
    {
        if (IsEmpty) throw new PdfToolException("The signature is empty. Type a name or draw one.");
        double maxHeight = width * 0.35, fontSize = 0, height;
        if (IsDrawn)
        {
            var box = StrokeBounds();
            height = Math.Min(maxHeight, box.Height * Math.Min(width / Math.Max(box.Width, 1), maxHeight / Math.Max(box.Height, 1)) + PenWidth(width) * 2);
        }
        else
        {
            var font = FontFile.For(Font);
            font.RequireCharacters(Name);
            // 0.92: script fonts have flourishes that reach past their measured width.
            fontSize = Math.Min(width * 0.92 / font.Measure(Name, 1), maxHeight / font.LineHeight);
            height = fontSize * font.LineHeight;
        }

        string? caption = ShowTimestamp ? $"Signed {(IsDrawn && Name.Trim().Length > 0 ? $"by {Name.Trim()} " : "")}{FormatTime(time)}" : null;
        if (caption is null) return new(new(width, height), height, fontSize, 0, null);
        var small = FontFile.For(TextFont.Sans, false, false);
        small.RequireCharacters(caption);
        double smallSize = Math.Min(width / small.Measure(caption, 1), 9);
        return new(new(width, height + smallSize * 1.4), height, fontSize, smallSize, caption);
    }

    public PageSize Measure(double width, DateTimeOffset time) => Arrange(width, time).Size;

    public void Draw(PdfDoc doc, int page, ViewPoint topLeft, double width, DateTimeOffset time)
    {
        var layout = Arrange(width, time);
        var color = Rgb.Parse(Color);
        if (IsDrawn)
        {
            var box = StrokeBounds();
            double pen = PenWidth(width);
            double scale = Math.Min((width - pen * 2) / Math.Max(box.Width, 1), (layout.SignatureHeight - pen * 2) / Math.Max(box.Height, 1));
            doc.DrawStrokes(page, Strokes!.Select(s => s.Select(p =>
                new ViewPoint(topLeft.X + pen + (p.X - box.X) * scale, topLeft.Y + pen + (p.Y - box.Y) * scale)).ToList()), pen, color);
        }
        else
        {
            var font = FontFile.For(Font);
            doc.DrawText(page, Name, new(topLeft.X + width * 0.04, topLeft.Y + font.Ascent * layout.FontSize), font, layout.FontSize, color);
        }
        if (layout.Caption is null) return;
        var small = new TextStyle(TextFont.Sans, layout.SmallSize, new Rgb(70, 70, 70));
        doc.DrawText(page, layout.Caption, new(topLeft.X, topLeft.Y + layout.SignatureHeight + layout.SmallSize * 1.1), small);
    }

    /// <summary>Draws the stamp exactly as it will appear, on a transparent background.</summary>
    public RenderedPage Preview(double width, DateTimeOffset time, double scale)
    {
        var size = Measure(width, time);
        using var doc = PdfDoc.Create();
        doc.AddBlankPage(size.Width, size.Height);
        Draw(doc, 0, new(0, 0), width, time);
        return doc.Render(0, scale, transparent: true);
    }

    private static double PenWidth(double width) => Math.Max(0.8, width / 110);

    private ViewRect StrokeBounds()
    {
        var points = Strokes!.SelectMany(s => s).ToList();
        if (points.Count == 0) throw new PdfToolException("The drawn signature is empty.");
        return ViewRect.Between(new(points.Min(p => p.X), points.Min(p => p.Y)), new(points.Max(p => p.X), points.Max(p => p.Y)));
    }
}
