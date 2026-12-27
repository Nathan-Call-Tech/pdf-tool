namespace PdfTool.Core;

/// <summary>Everything the tool can do to a PDF, each as bytes in, bytes out. The window and the command line both use these.</summary>
public static class Operations
{
    private const double CompareScale = 1.0;

    public static byte[] ReadPdf(string path)
    {
        try
        {
            var pdf = File.ReadAllBytes(path);
            PdfDoc.Open(pdf).Dispose();
            return pdf;
        }
        catch (Exception e) when (e is PdfToolException or IOException or UnauthorizedAccessException)
        {
            throw new PdfToolException($"Error reading '{Path.GetFileName(path)}': {e.Message}");
        }
    }

    /// <summary>Writes through a temporary file, so a failure part-way never damages an existing PDF.</summary>
    public static void WritePdf(string path, byte[] pdf)
    {
        var temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, $".{Path.GetRandomFileName()}.tmp");
        try
        {
            File.WriteAllBytes(temp, pdf);
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            File.Delete(temp);
            throw new PdfToolException($"Could not save '{path}': {e.Message} If it is open in another program, close it there first.");
        }
    }

    public static byte[] Change(byte[] pdf, Action<PdfDoc> change)
    {
        using var doc = PdfDoc.Open(pdf);
        change(doc);
        return doc.Save();
    }

    /// <summary>A new file holding only these pages. Nothing from the other pages is carried along.</summary>
    public static byte[] Extract(byte[] pdf, IReadOnlyList<int> pages) => Merge([(pdf, pages)]);

    public static byte[] Merge(IEnumerable<(byte[] Pdf, IReadOnlyList<int> Pages)> parts)
    {
        using var result = PdfDoc.Create();
        foreach (var (pdf, pages) in parts)
        {
            using var source = PdfDoc.Open(pdf);
            result.Import(source, pages, result.PageCount);
        }
        return result.Save();
    }

    /// <summary>
    /// A file's optional layers don't survive a merge or extract, so ones that were switched off may start to show.
    /// </summary>
    public static bool HasLayers(byte[] pdf)
    {
        using var doc = PdfDoc.Open(pdf);
        return doc.Save().AsSpan().IndexOf("/OCProperties"u8) >= 0; // after saving, the document's catalog is plain text
    }

    public const string LayersWarning = "uses layers. Layers that were hidden may show in the result, so look it over before sending it.";

    /// <summary>Adds text. <paramref name="topLeft"/> is where the first line starts.</summary>
    public static byte[] AddText(byte[] pdf, int page, string text, ViewPoint topLeft, TextStyle style)
    {
        var font = FontFile.For(style.Font, style.Bold, style.Italic);
        var lines = text.Split('\n');
        var area = new ViewRect(topLeft.X, topLeft.Y, lines.Max(l => font.Measure(l, style.Size)), lines.Length * font.LineHeight * style.Size);
        return Change(WithoutFieldsIn(pdf, page, area), d => d.DrawText(page, text, topLeft with { Y = topLeft.Y + font.Ascent * style.Size }, style));
    }

    public static byte[] Sign(byte[] pdf, int page, SignatureStamp stamp, ViewPoint topLeft, double width, DateTimeOffset time)
    {
        var size = stamp.Measure(width, time);
        var area = new ViewRect(topLeft.X, topLeft.Y, size.Width, size.Height);
        return Change(WithoutFieldsIn(pdf, page, area), d => stamp.Draw(d, page, topLeft, width, time));
    }

    public static byte[] AddShape(byte[] pdf, int page, Shape shape) =>
        Change(WithoutFieldsIn(pdf, page, shape.PaintedArea), d => d.DrawShape(page, shape));

    /// <summary>Changes shapes drawn earlier, matched by id. A null deletes the shape.</summary>
    public static byte[] ChangeShapes(byte[] pdf, int page, IReadOnlyDictionary<string, Shape?> changes, bool toFront = false)
    {
        List<ViewRect> touched;
        using (var doc = PdfDoc.Open(pdf))
            touched = doc.GetShapes(page).Where(s => changes.ContainsKey(s.Id)).Concat(changes.Values.OfType<Shape>()).Select(s => s.PaintedArea.Inflate(2)).ToList();
        foreach (var shape in changes.Values.OfType<Shape>()) pdf = WithoutFieldsIn(pdf, page, shape.PaintedArea);
        RenderedPage before;
        using (var doc = PdfDoc.Open(pdf)) before = doc.Render(page, CompareScale);
        var result = Change(pdf, d => d.ChangeShapes(page, changes, toFront));
        using var check = PdfDoc.Open(result);
        return LooksSame(before, check.Render(page, CompareScale), [.. touched]) ? result
            : throw new PdfToolException("That shape can't be changed without disturbing the rest of this page, so nothing was done. Undo can still remove it if you just added it.");
    }

    /// <summary>Hides an area and deletes the text under it where possible. With no color, matches the surroundings.</summary>
    public static EditResult WhiteOut(byte[] pdf, int page, ViewRect area, Rgb? color = null)
    {
        var fill = color ?? BackgroundAround(pdf, page, area);
        pdf = WithoutFieldsIn(pdf, page, area);
        bool shapesRemain = false;
        try { pdf = WithoutShapesIn(pdf, page, area); }
        catch (PdfToolException) { shapesRemain = true; }
        var (result, _) = RemoveTextSafely(pdf, page, area);
        var outcome = Describe(Change(result, d => d.DrawRectangle(page, area, fill)), page, area);
        return outcome with { PictureUnderneath = outcome.PictureUnderneath || shapesRemain };
    }

    /// <summary>Replaces one line of text. An empty replacement just deletes it.</summary>
    public static EditResult Retype(byte[] pdf, int page, TextLine line, string text, TextStyle style)
    {
        var background = BackgroundAround(pdf, page, line.Bounds);
        var (result, removed) = RemoveTextSafely(pdf, page, line.Bounds);
        // Scans often have invisible text over a picture of the words: the picture has to be covered too.
        bool cover = !removed || line.Invisible;
        result = Change(result, d =>
        {
            if (cover) d.DrawRectangle(page, line.Bounds, background);
        });
        var outcome = cover ? Describe(result, page, line.Bounds) : new EditResult(result, false, false);
        return outcome with { Pdf = Change(result, d => d.DrawText(page, text, line.Baseline, style)) };
    }

    /// <summary>Deletes shapes that would be hidden completely, so nobody trips over them later.</summary>
    private static byte[] WithoutShapesIn(byte[] pdf, int page, ViewRect area)
    {
        Dictionary<string, Shape?> covered;
        using (var doc = PdfDoc.Open(pdf))
            covered = doc.GetShapes(page).Where(s => area.Contains(s.PaintedArea)).ToDictionary(s => s.Id, _ => (Shape?)null);
        return covered.Count == 0 ? pdf : ChangeShapes(pdf, page, covered);
    }

    private static EditResult Describe(byte[] pdf, int page, ViewRect area)
    {
        using var doc = PdfDoc.Open(pdf);
        return new EditResult(pdf, !string.IsNullOrWhiteSpace(doc.GetText(page, area)), doc.HasPictureIn(page, area));
    }

    /// <summary>
    /// Deletes text, then checks that the rest of the page still looks the same. If an unusual file makes that fail,
    /// the original comes back unchanged and the caller covers the text instead.
    /// </summary>
    private static (byte[] Pdf, bool Removed) RemoveTextSafely(byte[] pdf, int page, ViewRect area)
    {
        RenderedPage before;
        using (var doc = PdfDoc.Open(pdf)) before = doc.Render(page, CompareScale);

        var edited = pdf;
        try
        {
            // Fake bold is the same text drawn more than once, and only the top copy is reported, so repeat.
            for (int pass = 0; pass < 6; pass++)
            {
                using var doc = PdfDoc.Open(edited);
                if (doc.WithoutText(page, area) is not { } next) break;
                edited = next;
            }
            if (ReferenceEquals(edited, pdf)) return (pdf, false);

            using var check = PdfDoc.Open(edited);
            if (!LooksSame(before, check.Render(page, CompareScale), area.Inflate(3))) return (pdf, false);
            // Saving again drops the replaced content, which is still in the file but no longer used.
            return (check.Save(), string.IsNullOrWhiteSpace(check.GetText(page, area)));
        }
        catch (Exception e) when (e is not OutOfMemoryException) // PDFsharp can't read every file PDFium can
        {
            return (pdf, false);
        }
    }

    /// <summary>
    /// Form fields are always drawn on top, so they would hide anything placed over them. If a field touches the area,
    /// the page's fields become plain content first. Skipped if that would change how the page looks.
    /// </summary>
    private static byte[] WithoutFieldsIn(byte[] pdf, int page, ViewRect area)
    {
        RenderedPage before;
        using (var doc = PdfDoc.Open(pdf))
        {
            if (!doc.HasFormFields(page, area)) return pdf;
            before = doc.Render(page, CompareScale);
        }
        try
        {
            var flat = Change(ContentEditor.WithOwnResources(Change(pdf, d => d.PrepareFormFields(page))) ?? pdf, d => d.FlattenFormFields(page));
            using var check = PdfDoc.Open(flat);
            return LooksSame(before, check.Render(page, CompareScale)) ? flat : pdf;
        }
        catch (Exception e) when (e is not OutOfMemoryException) // PDFsharp can't read every file PDFium can
        {
            return pdf;
        }
    }

    private static bool LooksSame(RenderedPage a, RenderedPage b, params ViewRect[] except)
    {
        int different = 0;
        for (int y = 0; y < a.Height; y++)
            for (int x = 0; x < a.Width; x++)
            {
                var (p, q) = (a.At(x, y), b.At(x, y));
                if (Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B) <= 48 || except.Any(e => e.Contains(x / CompareScale, y / CompareScale))) continue;
                if (++different > 4) return false;
            }
        return true;
    }

    /// <summary>The most common color along the edge of an area.</summary>
    private static Rgb BackgroundAround(byte[] pdf, int page, ViewRect area)
    {
        using var doc = PdfDoc.Open(pdf);
        var image = doc.Render(page, 1);
        int left = (int)area.X - 1, right = (int)Math.Ceiling(area.Right), top = (int)area.Y - 1, bottom = (int)Math.Ceiling(area.Bottom);
        var edge = Enumerable.Range(left, right - left + 1).SelectMany(x => new[] { (x, y: top), (x, y: bottom) })
            .Concat(Enumerable.Range(top, bottom - top + 1).SelectMany(y => new[] { (x: left, y), (x: right, y) }));
        return edge.Where(p => p.Item1 >= 0 && p.Item2 >= 0 && p.Item1 < image.Width && p.Item2 < image.Height)
            .Select(p => image.At(p.Item1, p.Item2)).DefaultIfEmpty(Rgb.White)
            .GroupBy(c => c).MaxBy(g => g.Count())!.Key;
    }
}
