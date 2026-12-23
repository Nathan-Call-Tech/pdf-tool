using PdfTool.Core;

namespace PdfTool.Tests;

public class OperationsTests
{
    private static readonly TextStyle Plain = new(TextFont.Sans, 12, Rgb.Black);

    private static TextLine LineAt(byte[] pdf, double x, double y)
    {
        using var doc = PdfDoc.Open(pdf);
        return doc.FindTextLine(0, new(x, y)) ?? throw new Xunit.Sdk.XunitException("No text there.");
    }

    private static string TextIn(byte[] pdf) => Samples.Text(pdf).Replace("\r\n", "|");

    [Theory]
    [InlineData("3", new[] { 2 })]
    [InlineData("1-3,5", new[] { 0, 1, 2, 4 })]
    [InlineData("4-", new[] { 3, 4 })]
    [InlineData("-2", new[] { 0, 1 })]
    [InlineData("3-1", new[] { 2, 1, 0 })]
    [InlineData("last, 1", new[] { 4, 0 })]
    [InlineData("all", new[] { 0, 1, 2, 3, 4 })]
    public void Page_lists(string text, int[] expected) => Assert.Equal(expected, PageRanges.Parse(text, 5));

    [Theory]
    [InlineData("0")] [InlineData("6")] [InlineData("1-9")] [InlineData("x")] [InlineData("")] [InlineData("1,,2")] [InlineData("-")] [InlineData("1-2-3")]
    public void Bad_page_lists(string text) => Assert.Throws<PdfToolException>(() => PageRanges.Parse(text, 5));

    [Theory]
    [InlineData("")] // upright
    [InlineData("/Rotate 90")]
    [InlineData("/Rotate 180")]
    [InlineData("/Rotate 270")]
    [InlineData("/CropBox[100 200 500 700]")]
    [InlineData("/CropBox[100 200 500 700]/Rotate 90")]
    public void Added_content_lands_where_you_see_it(string extras)
    {
        // The unbalanced scale at the end is common in real files and must not affect what is added.
        var pdf = Samples.Raw("q 1 0 0 1 0 0 cm Q 0.5 0 0 0.5 30 40 cm", extras);

        var box = Samples.Ink(Samples.Render(Operations.Change(pdf, d => d.DrawRectangle(0, new(50, 60, 100, 40), Rgb.Black))));
        Assert.InRange(box.X, 49, 51); Assert.InRange(box.Y, 59, 61);
        Assert.InRange(box.Width, 99, 102); Assert.InRange(box.Height, 39, 42);

        var text = Samples.Ink(Samples.Render(Operations.AddText(pdf, 0, "HHHH", new(50, 60), Plain with { Size = 40 })));
        Assert.InRange(text.X, 49, 56); Assert.InRange(text.Y, 60, 74);
        Assert.True(text.Width > 2 * text.Height, "text should read left to right on screen");
    }

    [Fact]
    public void Added_text_is_real_text_in_any_supported_language()
    {
        var result = Operations.AddText(Samples.Blank(1, 612, 792), 0, "Año nuevo – “Faribault”\nŁódź Ωμέγα", new(72, 72), Plain);
        Assert.Equal("Año nuevo – “Faribault”|Łódź Ωμέγα", TextIn(result));
        Assert.True(result.Length < 80_000, $"only used letters should be embedded, got {result.Length} bytes");
    }

    [Fact]
    public void Characters_the_font_lacks_are_reported_not_dropped()
    {
        var e = Assert.Throws<PdfToolException>(() => Operations.AddText(Samples.Blank(1), 0, "Hi 漢", new(9, 9), Plain));
        Assert.Contains("漢", e.Message);
    }

    [Fact]
    public void Retype_replaces_one_line_and_keeps_its_look()
    {
        var pdf = Samples.Raw("BT /F2 14 Tf 0.8 0 0 rg 72 700 Td (Invoice 1001) Tj ET BT /F1 12 Tf 0 g 72 670 Td (Due: March 1) Tj ET");
        var line = LineAt(pdf, 80, 88);
        Assert.Equal("Invoice 1001", line.Text);
        Assert.Equal(new TextStyle(TextFont.Serif, 14, new Rgb(204, 0, 0), Bold: true), line.Style);

        var result = Operations.Retype(pdf, 0, line, "Invoice 1002", line.Style);
        Assert.Null(result.Warning);
        Assert.Equal("Due: March 1|Invoice 1002", TextIn(result.Pdf));
        Assert.Equal(new(72, 92), LineAt(result.Pdf, 80, 88).Baseline);
    }

    [Fact]
    public void Retype_reads_scaled_text_size_and_joins_split_words_but_not_columns()
    {
        var pdf = Samples.Raw("BT /F1 1 Tf 10 0 0 10 72 700 Tm (Web) Tj 2.2 0 Td (site) Tj ET BT /F1 10 Tf 300 700 Td ($750.00) Tj ET");
        var line = LineAt(pdf, 75, 88);
        Assert.Equal(10, line.Style.Size);
        Assert.StartsWith("Web", line.Text);
        Assert.EndsWith("site", line.Text);
        Assert.DoesNotContain("$", line.Text);
        Assert.Equal("$900.00", TextIn(Operations.Retype(Operations.Retype(pdf, 0, line, "", line.Style).Pdf, 0, LineAt(pdf, 305, 88), "$900.00", line.Style).Pdf));
    }

    [Fact]
    public void Removed_text_is_gone_from_the_file()
    {
        var pdf = Samples.Raw("BT /F1 12 Tf 72 700 Td (SECRET-4411) Tj ET BT /F1 12 Tf 72 600 Td (Public) Tj ET");
        var result = Operations.WhiteOut(pdf, 0, new(60, 75, 200, 30));
        Assert.Null(result.Warning);
        Assert.Equal("Public", TextIn(result.Pdf));
        Assert.Contains("SECRET-4411", Samples.Everything(pdf));
        Assert.DoesNotContain("SECRET-4411", Samples.Everything(result.Pdf));
    }

    [Fact]
    public void Text_drawn_twice_for_bold_is_removed_completely()
    {
        var pdf = Samples.Raw("BT /F1 12 Tf 72 700 Td (Total) Tj ET BT /F1 12 Tf 72.2 700 Td (Total) Tj ET");
        var result = Operations.WhiteOut(pdf, 0, new(60, 75, 200, 30));
        Assert.Null(result.Warning);
        Assert.DoesNotContain("Total", Samples.Everything(result.Pdf));
    }

    [Fact]
    public void White_out_warns_when_part_of_the_text_stays()
    {
        var pdf = Samples.Raw("BT /F1 12 Tf 72 700 Td (Account number 123456789) Tj ET");
        var line = LineAt(pdf, 80, 88);
        var result = Operations.WhiteOut(pdf, 0, new(line.Bounds.X + 95, 78, 100, 20));
        Assert.True(result.TextRemains);
        Assert.Contains("still in the file", result.Warning);
        Assert.Contains("Account number", TextIn(result.Pdf));
    }

    [Fact]
    public void White_out_warns_about_text_inside_nested_graphics_and_about_pictures()
    {
        var form = Samples.Stream("/Type/XObject/Subtype/Form/BBox[0 0 612 792]/Resources<</Font<</F1 5 0 R>>>>", "BT /F1 12 Tf 72 700 Td (Nested) Tj ET");
        var nested = Samples.Raw("/X1 Do", resources: "/XObject<</X1 7 0 R>>", moreObjects: form);
        Assert.True(Operations.WhiteOut(nested, 0, new(60, 75, 200, 30)).TextRemains);

        var image = Samples.Stream("/Type/XObject/Subtype/Image/Width 1/Height 1/BitsPerComponent 8/ColorSpace/DeviceRGB", "abc");
        var picture = Samples.Raw("q 200 0 0 100 60 650 cm /I1 Do Q", resources: "/XObject<</I1 7 0 R>>", moreObjects: image);
        var result = Operations.WhiteOut(picture, 0, new(60, 60, 50, 20));
        Assert.False(result.TextRemains);
        Assert.True(result.PictureUnderneath);
    }

    [Fact]
    public void Retype_over_a_scan_covers_the_picture_of_the_words()
    {
        var image = Samples.Stream("/Type/XObject/Subtype/Image/Width 1/Height 1/BitsPerComponent 8/ColorSpace/DeviceGray", "z");
        var scan = Samples.Raw("q 612 0 0 792 0 0 cm /I1 Do Q BT 3 Tr /F1 12 Tf 72 700 Td (Scanned) Tj ET", resources: "/XObject<</I1 7 0 R>>", moreObjects: image);
        var line = LineAt(scan, 80, 88);
        Assert.True(line.Invisible);
        var result = Operations.Retype(scan, 0, line, "Typed", line.Style);
        Assert.Equal("Typed", TextIn(result.Pdf));
        Assert.True(result.PictureUnderneath);
    }

    [Theory]
    [InlineData("q 72 300 200 100 re W n /S1 sh Q")] // gradient
    [InlineData("q 300 300 m 400 300 l 350 400 l h W n 0 0.5 0 rg 300 300 100 100 re f Q")] // clip
    [InlineData("0 1 0 0 k 60 480 300 40 re f 1 0 0 RG [6 4] 0 d 2 w 60 470 m 400 470 l S")] // CMYK, dashes
    [InlineData("/Pattern cs /P1 scn 60 380 300 40 re f")]
    [InlineData("q /G1 gs 1 0 0 rg 60 380 300 40 re f Q")] // see-through
    [InlineData("BT 3 Tc 10 Tw 80 Tz /F1 20 Tf 60 505 Td (Spaced \\) (out) words) Tj ET")]
    [InlineData("q 90 0 0 90 60 400 cm BI /W 2 /H 1 /BPC 8 /CS /G ID a( EI Q")] // inline image
    public void Deleting_text_changes_nothing_else_on_the_page(string content)
    {
        var gradient = "<</ShadingType 2/ColorSpace/DeviceRGB/Coords[72 0 540 0]/Function<</FunctionType 2/Domain[0 1]/C0[1 0 0]/C1[0 0 1]/N 1>>/Extend[true true]>>";
        var pattern = Samples.Stream("/Type/Pattern/PatternType 1/PaintType 1/TilingType 1/BBox[0 0 10 10]/XStep 10/YStep 10/Resources<<>>", "1 0 0 rg 0 0 5 5 re f");
        var pdf = Samples.Raw(content + " 0.9 0.9 0.5 rg 60 680 300 40 re f /Span<</ActualText(Header)>>BDC BT 0 Tc 0 Tw 100 Tz /F1 14 Tf 0 g 72 695 Td (Header) Tj ET EMC",
            resources: "/Shading<</S1 7 0 R>>/Pattern<</P1 8 0 R>>/ExtGState<</G1<</ca 0.3>>>>", moreObjects: [gradient, pattern]);
        var line = LineAt(pdf, 80, 92);
        var result = Operations.Retype(pdf, 0, line, "New", line.Style);
        Assert.Null(result.Warning);
        Assert.DoesNotContain("Header", Samples.Everything(result.Pdf));

        var (before, after) = (Samples.Render(pdf), Samples.Render(result.Pdf));
        for (int y = 0; y < before.Height; y++)
            for (int x = 0; x < before.Width; x++)
                if (!line.Bounds.Inflate(2).Contains(x, y)) Assert.Equal(before.At(x, y), after.At(x, y));
        Assert.Equal(before.At(300, 92), after.At((int)line.Bounds.Right - 2, 92)); // yellow bar still behind the text
    }

    [Theory]
    [InlineData("BT /F1 12 Tf 72 700 Td (Total: ) Tj /F2 12 Tf (Left) Tj ET BT /F1 12 Tf 200 700 Td (After) Tj ET", 31)]
    [InlineData("BT 2 0 0 2 72 700 Tm /F1 6 Tf 90 Tz 1 Tc [(To)50(tal:)] TJ /F2 6 Tf (Left) Tj ET", 36)]
    [InlineData("BT /F1 12 Tf 14 TL 72 714 Td (Total:) ' (Left) ' ET", 31)]
    [InlineData("BT /F1 12 Tf 14 TL 72 714 Td 1 0.5 (Total:) \" (Left) ' ET", 33.5)]
    public void Deleting_text_does_not_shift_the_text_after_it(string content, double width)
    {
        var pdf = Samples.Raw(content);
        var area = new ViewRect(70, 80, width + 2, 15);
        var result = Operations.WhiteOut(pdf, 0, area);
        Assert.Null(result.Warning);
        Assert.DoesNotContain("Total", TextIn(result.Pdf));
        Assert.Contains("Left", TextIn(result.Pdf));
        var (before, after) = (Samples.Render(pdf), Samples.Render(result.Pdf));
        for (int y = 0; y < before.Height; y++)
            for (int x = 0; x < before.Width; x++)
                if (!area.Inflate(1.5).Contains(x, y)) Assert.Equal(before.At(x, y), after.At(x, y));
    }

    [Fact]
    public void Extracting_pages_carries_nothing_from_the_others()
    {
        var pdf = Operations.Merge([(Samples.Raw("BT /F1 12 Tf 72 700 Td (Keep) Tj ET"), [0]), (Samples.Raw("BT /F1 12 Tf 72 700 Td (PRIVATE) Tj ET"), [0])]);
        Assert.Contains("PRIVATE", Samples.Everything(pdf));
        Assert.DoesNotContain("PRIVATE", Samples.Everything(Operations.Extract(pdf, [0])));
        Assert.DoesNotContain("PRIVATE", Samples.Everything(Operations.Change(pdf, d => d.DeletePages([1]))));
    }

    [Fact]
    public void Filled_form_fields_survive_a_merge()
    {
        var look = Samples.Stream("/Type/XObject/Subtype/Form/BBox[0 0 200 20]/Resources<</Font<</F1 5 0 R>>>>", "BT /F1 12 Tf 2 5 Td (Jane Doe) Tj ET");
        var form = Samples.Raw("", "/Annots[8 0 R]", moreObjects:
            [look, "<</Type/Annot/Subtype/Widget/FT/Tx/T(name)/V(Jane Doe)/F 4/Rect[72 600 272 620]/AP<</N 7 0 R>>/P 3 0 R>>"]);
        Assert.InRange(Samples.Ink(Samples.Render(form)).Y, 172, 192); // shown on screen before any change

        // Covering a field hides it, and new text goes on top of it.
        Assert.Equal(default, Samples.Ink(Samples.Render(Operations.WhiteOut(form, 0, new(60, 165, 250, 35), Rgb.White).Pdf)));

        var merged = Operations.Merge([(form, [0]), (Samples.Blank(1), [0])]);
        Assert.Equal("Jane Doe", Samples.Texts(merged)[0]);
        Assert.InRange(Samples.Ink(Samples.Render(merged)).Y, 172, 192);
    }

    [Fact]
    public void Form_pages_that_share_fonts_or_lack_drawn_fields_survive_a_merge()
    {
        // The font list sits on the parent, and the field has a value but no drawing of it.
        var form = System.Text.Encoding.Latin1.GetString(Samples.Raw("BT /F1 12 Tf 72 700 Td (Height) Tj ET", "/Annots[7 0 R]", moreObjects:
            "<</Type/Annot/Subtype/Widget/FT/Tx/T(h)/V(150)/DA(/F1 12 Tf 0 g)/F 4/Rect[72 600 272 620]/P 3 0 R>>"))
            .Replace("/Contents 4 0 R/Resources<</Font<</F1 5 0 R/F2 6 0 R>>>>", "/Contents 4 0 R")
            .Replace("/Count 1>>", "/Count 1/Resources<</Font<</F1 5 0 R/F2 6 0 R>>>>>>")
            .Replace("/Type/Catalog", "/Type/Catalog/AcroForm<</Fields[7 0 R]/DA(/F1 12 Tf 0 g)/DR<</Font<</F1 5 0 R>>>>>>");
        var pdf = System.Text.Encoding.Latin1.GetBytes(form);
        var merged = Operations.Merge([(pdf, [0])]);
        Assert.Contains("150", Samples.Text(merged));
        Assert.Equal(Samples.Render(pdf).Pixels, Samples.Render(merged).Pixels);

        var typed = Operations.AddText(pdf, 0, "X", new(200, 175), Plain); // on top of the field, in place
        Assert.Contains("Height", Samples.Text(typed));
        Assert.Contains("150", Samples.Text(typed));
        Assert.Contains("X", Samples.Text(typed));
    }

    [Fact]
    public void Merging_does_not_change_embedded_fonts()
    {
        // Two sources whose fonts were trimmed to different letters. A bug here once turned merged text into boxes.
        var a = Operations.AddText(Samples.Blank(1, 612, 792), 0, "Quick brown fox", new(72, 72), Plain);
        var b = Operations.AddText(Samples.Blank(1, 612, 792), 0, "Jumps over dogs", new(72, 72), Plain);
        var merged = Operations.Merge([(a, [0]), (b, [0])]);
        Assert.Equal(Samples.Render(a).Pixels, Samples.Render(merged, 0).Pixels);
        Assert.Equal(Samples.Render(b).Pixels, Samples.Render(merged, 1).Pixels);
        // The same, when words were added in the same step as the import.
        var both = Operations.Change(a, d =>
        {
            using var source = PdfDoc.Open(b);
            d.Import(source, [0], 1);
            d.DrawText(0, "More", new(72, 300), Plain);
        });
        Assert.Equal(Samples.Render(b).Pixels, Samples.Render(both, 1).Pixels);
    }

    [Fact]
    public void A_damaged_page_tree_does_not_crash_the_program()
    {
        var pdf = Samples.Raw("BT /F1 12 Tf 72 700 Td (Hello) Tj ET");
        var looped = System.Text.Encoding.Latin1.GetBytes(System.Text.Encoding.Latin1.GetString(pdf).Replace("Kids[3 0 R]/Count 1", "Kids[3 0 R 2 0 R]/Count 1"));
        Assert.True(Operations.WhiteOut(looped, 0, new(60, 75, 200, 30)).TextRemains);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Signature_stamp_draws_inside_its_measured_box(bool drawn)
    {
        var stamp = new SignatureStamp
        {
            Name = "Nathan Call",
            Strokes = drawn ? [[new(0, 40), new(50, 0), new(100, 40)], [new(120, 20)]] : null,
        };
        var time = new DateTimeOffset(2026, 12, 23, 13, 5, 0, TimeSpan.FromHours(-6));
        var signed = Operations.Change(Samples.Blank(1, 612, 792), d => stamp.Draw(d, 0, new(300, 500), 200, time));
        var ink = Samples.Ink(Samples.Render(signed));
        var size = stamp.Measure(200, time);
        Assert.InRange(ink.X, 296, 320); Assert.InRange(ink.Y, 494, 530);
        Assert.True(ink.Right <= 504 && ink.Bottom <= 500 + size.Height + 3, $"{ink} vs {size}");
        Assert.Contains("2026-12-23 1:05 PM (UTC-06:00)", Samples.Text(signed));
        Assert.Contains(drawn ? "Signed by Nathan Call" : "Nathan Call", Samples.Text(signed));
    }

    [Fact]
    public void Signature_is_remembered()
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory().FullName, "sub", "signature.json");
        Assert.Null(SignatureStamp.Load(path));
        new SignatureStamp { Name = "N", Strokes = [[new(1, 2), new(3, 4)]], Font = SignatureFont.Allura }.Save(path);
        var loaded = SignatureStamp.Load(path)!;
        Assert.Equal(new ViewPoint(3, 4), loaded.Strokes![0][1]);
        Assert.Equal(SignatureFont.Allura, loaded.Font);
    }

    [Fact]
    public void Session_moves_edits_undoes_and_redoes()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var (path, other) = (Path.Combine(folder, "a.pdf"), Path.Combine(folder, "b.pdf"));
        File.WriteAllBytes(path, Samples.Numbered(4));
        File.WriteAllBytes(other, Samples.Blank(2));
        using var s = EditorSession.Open(path);
        var original = s.Pages.ToList();

        Assert.Equal(2, s.MovePages([0, 1], 4));
        Assert.Equal(["Page 3", "Page 4", "Page 1", "Page 2"], Samples.Texts(s.Pdf));
        Assert.Equal([original[2], original[3], original[0], original[1]], s.Pages);
        Assert.Equal(0, s.MovePages([3], 0));
        Assert.Equal(["Page 2", "Page 3", "Page 4", "Page 1"], Samples.Texts(s.Pdf));

        s.DeletePages([1, 2]);
        Assert.Equal(2, s.InsertFiles([other], 1));
        Assert.Equal(["Page 2", "", "", "Page 1"], Samples.Texts(s.Pdf));
        s.RotatePages([0], 90);
        Assert.Equal(792, s.Doc.GetPageSize(0).Width);
        Assert.True(s.IsModified);

        while (s.CanUndo) s.Undo();
        Assert.Equal(original, s.Pages);
        Assert.False(s.IsModified);
        while (s.CanRedo) s.Redo();
        Assert.Equal(792, s.Doc.GetPageSize(0).Width);

        s.Save(path);
        Assert.False(s.IsModified);
        Assert.Equal(4, Samples.Texts(File.ReadAllBytes(path)).Count);
        Assert.Throws<PdfToolException>(() => s.DeletePages([0, 1, 2, 3]));
        Assert.Equal(4, s.Pages.Count);
    }
}
