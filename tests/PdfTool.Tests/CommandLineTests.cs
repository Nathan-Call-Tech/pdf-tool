using PdfTool.Core;

namespace PdfTool.Tests;

/// <summary>Runs commands the way a terminal would. Covers everything the old Python script's tests did, and the new commands.</summary>
public sealed class CommandLineTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("pdf tool ").FullName;

    private string At(string name) => Path.Combine(_folder, name);
    private byte[] Bytes(string name) => File.ReadAllBytes(At(name));
    private void Put(string name, byte[] pdf) => File.WriteAllBytes(At(name), pdf);

    /// <summary>File names are given as full paths because tests share one current folder.</summary>
    private (int Code, string Out, string Error) Run(params string[] args)
    {
        var (output, error) = (new StringWriter(), new StringWriter());
        int code = new CommandLine(output, error) { FallbackFolder = _folder, SignaturePath = At("signature.json") }.Run(args);
        return (code, output.ToString(), error.ToString());
    }

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void Merge_keeps_the_given_order()
    {
        Put("a.pdf", Samples.Blank(2, 100));
        Put("b.pdf", Samples.Blank(3, 200));
        Put("c.pdf", Samples.Blank(1, 300));
        var r = Run("merge", "c.pdf", "a.pdf", "b.pdf", "-o", At("out.pdf"));
        Assert.Equal((0, ""), (r.Code, r.Error));
        Assert.Equal([300, 100, 100, 200, 200, 200], Samples.Widths(Bytes("out.pdf")));
        Assert.Contains("Merged 3 files, 6 pages", r.Out);
    }

    [Fact]
    public void Merge_takes_page_lists_spaces_and_missing_extensions()
    {
        Put("Main Report.pdf", Samples.Numbered(5));
        Put("b.pdf", Samples.Blank(1));
        // "4" on its own is what PowerShell makes of  "Main Report:1-2,4"  without quotes.
        Assert.Equal(0, Run("merge", "Main Report:1-2", "4", "b", At("Main Report.pdf") + ":last", "-o", At("Final Report")).Code);
        Assert.Equal(["Page 1", "Page 2", "Page 4", "", "Page 5"], Samples.Texts(Bytes("Final Report.pdf")));
    }

    [Fact]
    public void Existing_files_are_kept_unless_forced()
    {
        Put("a.pdf", Samples.Blank(1));
        Put("out.pdf", Samples.Blank(5));
        var before = Bytes("out.pdf");
        var r = Run("merge", "a.pdf", "a.pdf", "-o", At("out.pdf"));
        Assert.Equal(1, r.Code);
        Assert.Contains("already exists", r.Error);
        Assert.Equal(before, Bytes("out.pdf"));
        Assert.Equal(0, Run("merge", "a.pdf", "a.pdf", "-o", At("out.pdf"), "-f").Code);
        Assert.Equal(2, Samples.Widths(Bytes("out.pdf")).Count);
    }

    [Fact]
    public void Merge_refuses_to_write_over_an_input()
    {
        Put("a.pdf", Samples.Blank(1));
        Put("b.pdf", Samples.Blank(1));
        var r = Run("merge", "a.pdf", "b.pdf", "-o", At("a.pdf"), "-f");
        Assert.Equal(1, r.Code);
        Assert.Contains("also one of the inputs", r.Error);
    }

    [Fact]
    public void Unreadable_inputs_stop_the_merge()
    {
        Put("a.pdf", Samples.Blank(1));
        Put("fake.pdf", "this is not a pdf"u8.ToArray());
        Put("locked.pdf", Samples.Locked);
        Put("restricted.pdf", Samples.Restricted);
        foreach (var (file, message) in new[] { ("fake.pdf", "not a PDF"), ("locked.pdf", "password-protected"), ("restricted.pdf", "locked it against changes") })
        {
            var r = Run("merge", "a.pdf", file, "-o", At("out.pdf"));
            Assert.Equal(1, r.Code);
            Assert.Contains($"Error reading '{file}'", r.Error);
            Assert.Contains(message, r.Error);
            Assert.False(File.Exists(At("out.pdf")));
        }
        var missing = Run("merge", "a.pdf", "nope.pdf");
        Assert.Equal(1, missing.Code);
        Assert.Contains("Could not find 'nope.pdf'", missing.Error);
    }

    [Theory]
    [InlineData("merge", "a.pdf")]
    [InlineData("frobnicate")]
    [InlineData("split", "a.pdf", "--every", "x")]
    [InlineData("split", "a.pdf", "--every", "0")]
    [InlineData("split", "a.pdf", "--to", "3")]
    [InlineData("move", "a.pdf", "1")]
    [InlineData("whiteout", "a.pdf")]
    [InlineData("whiteout", "a.pdf", "--area", "1,2,3")]
    [InlineData("stamp", "a.pdf", "--name", "N", "--font", "Comic")]
    [InlineData("text", "a.pdf")]
    [InlineData("info", "a.pdf", "-x")]
    [InlineData("info", "a.pdf", "-o")]
    public void Mistyped_commands_exit_2(params string[] args)
    {
        Put("a.pdf", Samples.Blank(2));
        var r = Run(args);
        Assert.Equal(2, r.Code);
        Assert.StartsWith("Error:", r.Error);
    }

    [Fact]
    public void Split_every_way()
    {
        Put("doc.pdf", Samples.Numbered(5));
        Assert.Equal(0, Run("split", "doc.pdf").Code);
        Assert.Equal(["doc 01.pdf", "doc 02.pdf", "doc 03.pdf", "doc 04.pdf", "doc 05.pdf"], Directory.GetFiles(At("doc pages")).Select(Path.GetFileName).Order());
        Assert.Equal("Page 3", Samples.Text(File.ReadAllBytes(At("doc pages/doc 03.pdf"))));
        Assert.Contains("already exists", Run("split", "doc.pdf").Error);

        Assert.Equal(0, Run("split", "doc.pdf", "--every", "2", "-o", At("two")).Code);
        Assert.Equal(["Page 5"], Samples.Texts(File.ReadAllBytes(At("two/doc 03.pdf"))));
        Assert.Equal(0, Run("split", "doc.pdf", "--ranges", "1-3;5,4", "-o", At("ranges")).Code);
        Assert.Equal(["Page 5", "Page 4"], Samples.Texts(File.ReadAllBytes(At("ranges/doc 02.pdf"))));
    }

    [Theory]
    [InlineData("move|doc.pdf|3-4|--to|1", "doc-edited.pdf", "3 4 1 2 5")]
    [InlineData("move|doc.pdf|1|--to|last", "doc-edited.pdf", "2 3 4 5 1")]
    [InlineData("move|doc.pdf|1-2|--to|last", "doc-edited.pdf", "3 4 5 1 2")]
    [InlineData("extract|doc.pdf|5|1-2", "doc-extracted.pdf", "5 1 2")] // PowerShell's version of 5,1-2
    [InlineData("delete|doc.pdf|2,5", "doc-edited.pdf", "1 3 4")]
    public void Page_commands(string command, string file, string expected)
    {
        Put("doc.pdf", Samples.Numbered(5));
        var r = Run(command.Split('|'));
        Assert.Equal((0, ""), (r.Code, r.Error));
        Assert.Equal(expected, string.Join(" ", Samples.Texts(Bytes(file)).Select(t => t.Replace("Page ", ""))));
        Assert.Equal(5, Samples.Texts(Bytes("doc.pdf")).Count);
    }

    [Fact]
    public void Rotate_turns_only_the_chosen_pages()
    {
        Put("doc.pdf", Samples.Blank(3, 200, 300));
        Assert.Equal(0, Run("rotate", "doc.pdf", "2", "--by", "-90").Code);
        Assert.Equal([200, 300, 200], Samples.Widths(Bytes("doc-rotated.pdf")));
        Assert.Equal(1, Run("rotate", "doc.pdf", "2", "--by", "45", "-f").Code);
    }

    [Fact]
    public void Stamp_uses_a_typed_name_or_the_saved_signature()
    {
        Put("doc.pdf", Samples.Numbered(2));
        Assert.Contains("No saved signature", Run("stamp", "doc.pdf").Error);
        Assert.Equal(0, Run("stamp", "doc.pdf", "--name", "Jane Doe", "--font", "allura").Code);
        var texts = Samples.Texts(Bytes("doc-signed.pdf"));
        Assert.Equal("Page 1", texts[0]);
        Assert.Contains("Jane Doe", texts[1]);
        Assert.Contains($"Signed {DateTime.Now:yyyy-MM-dd}", texts[1]);

        new SignatureStamp { Strokes = [[new(0, 0), new(90, 30)]] }.Save(At("signature.json"));
        Assert.Equal(0, Run("stamp", "doc.pdf", "--page", "1", "--at", "100", "200", "--no-timestamp", "-o", At("drawn.pdf")).Code);
        Assert.Equal("Page 1", Samples.Texts(Bytes("drawn.pdf"))[0]);
        Assert.NotEqual(Samples.Render(Bytes("doc.pdf")).Pixels, Samples.Render(Bytes("drawn.pdf")).Pixels);
        Assert.Contains("off the page", Run("stamp", "doc.pdf", "--at", "900,10", "-o", At("x.pdf")).Error);
    }

    [Fact]
    public void Text_and_white_out()
    {
        Put("doc.pdf", Samples.Numbered(1));
        Assert.Equal(0, Run("text", "doc.pdf", "PAID in full", "--at", "72,200", "--size", "18", "--bold", "--color", "red").Code);
        Assert.Contains("PAID in full", Run("find-text", "doc-edited.pdf").Out);
        var r = Run("whiteout", "doc-edited.pdf", "--area", "60,70,200,45", "-o", At("doc-edited.pdf"), "-f");
        Assert.Equal((0, ""), (r.Code, r.Error));
        Assert.Equal("PAID in full", Samples.Text(Bytes("doc-edited.pdf")));
    }

    [Fact]
    public void Hidden_layers_get_a_warning()
    {
        var pdf = System.Text.Encoding.Latin1.GetString(Samples.Raw("", moreObjects: "<</Type/OCG/Name(Draft)>>"));
        Put("layers.pdf", System.Text.Encoding.Latin1.GetBytes(pdf.Replace("/Type/Catalog", "/Type/Catalog/OCProperties<</OCGs[7 0 R]/D<<>>>>")));
        Put("plain.pdf", Samples.Blank(1));
        Assert.Contains("layers.pdf uses layers", Run("merge", "plain.pdf", "layers.pdf", "-o", At("out.pdf")).Error);
        Assert.Equal("", Run("extract", "plain.pdf", "1").Error);
    }

    [Fact]
    public void Shape()
    {
        Put("doc.pdf", Samples.Blank(1, 612, 792));
        Assert.Equal(0, Run("shape", "doc.pdf", "rounded-rectangle", "--from", "100,100", "--to", "200,180", "--fill", "yellow", "--border", "none", "--angle", "90", "-o", At("out.pdf")).Code);
        var ink = Samples.Ink(Samples.Render(File.ReadAllBytes(At("out.pdf"))));
        Assert.InRange(ink.Height - ink.Width, 18, 22);
        Assert.Equal(2, Run("shape", "doc.pdf", "blob", "--from", "1,1", "--to", "2,2").Code);
        Assert.Equal(2, Run("shape", "doc.pdf", "3", "--from", "1,1", "--to", "2,2").Code);
        Assert.Equal(2, Run("shape", "doc.pdf", "line", "--from", "1,1").Code);
        Assert.Equal(1, Run("shape", "doc.pdf", "line", "--from", "900,1", "--to", "2,2").Code);
    }

    [Fact]
    public void Info_and_help()
    {
        Put("doc.pdf", Samples.Blank(1, 612, 792));
        Assert.Contains("8.5 x 11 in", Run("info", "doc.pdf").Out);
        Assert.Contains("merge", Run("help").Out);
        Assert.Equal(0, Run("merge", "--help").Code);
    }

    [Fact]
    public void Licenses_travel_with_the_program()
    {
        string text = Run("licenses").Out;
        foreach (string part in new[] { "Nathan Call Tech LLC", "The PDFium Authors", "empira Software GmbH", ".NET Foundation", "MICROSOFT .NET LIBRARY", "SIL OPEN FONT LICENSE" })
            Assert.Contains(part, text);
    }
}
