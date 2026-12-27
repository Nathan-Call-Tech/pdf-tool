using PdfTool.Core;

namespace PdfTool.Tests;

public class ShapeTests
{
    private static readonly Rgb Red = Rgb.Parse("red"), Yellow = Rgb.Parse("yellow");
    private static readonly ShapeStyle Outline = new(Red), Filled = new(Red, Fill: Yellow);

    public static TheoryData<ShapeKind> Kinds => [.. Enum.GetValues<ShapeKind>()];

    private static Shape Only(byte[] pdf, int page = 0)
    {
        using var doc = PdfDoc.Open(pdf);
        return Assert.Single(doc.GetShapes(page));
    }

    private static List<Shape> All(byte[] pdf)
    {
        using var doc = PdfDoc.Open(pdf);
        return [.. doc.GetShapes(0)];
    }

    private static byte[] Replace(byte[] pdf, params Shape[] shapes) => Operations.ChangeShapes(pdf, 0, shapes.ToDictionary(s => s.Id, s => (Shape?)s));

    private static void Near(ViewRect expected, ViewRect actual, double by = 1.5)
    {
        Assert.InRange(actual.X, expected.X - by, expected.X + by);
        Assert.InRange(actual.Y, expected.Y - by, expected.Y + by);
        Assert.InRange(actual.Right, expected.Right - by, expected.Right + by);
        Assert.InRange(actual.Bottom, expected.Bottom - by, expected.Bottom + by);
    }

    [Theory, MemberData(nameof(Kinds))]
    public void Every_shape_is_drawn_where_it_was_asked_for_and_can_be_read_back(ShapeKind kind)
    {
        var shape = Shape.Drag(kind, new(200, 300), new(290, 360), new(Red, 3, LineDash.Dashed, Yellow, 0.5));
        var pdf = Operations.AddShape(Samples.Blank(1, 612, 792), 0, shape);
        var ink = Samples.Ink(Samples.Render(pdf));
        var area = shape.PaintedArea.Inflate(1);
        Assert.True(ink.Width > 20 && area.Contains(ink.X, ink.Y) && area.Contains(ink.Right, ink.Bottom), $"{ink} should be inside {area}");

        var back = Only(pdf);
        Assert.Equal((shape.Id, shape.Kind, shape.Style), (back.Id, back.Kind, back.Style));
        Near(shape.Bounds, back.Bounds, 0.01);
    }

    [Theory, MemberData(nameof(Kinds))]
    public void Shapes_stay_in_place_when_the_page_is_turned(ShapeKind kind)
    {
        for (int turn = 90; turn < 360; turn += 90)
        {
            // Drawn before turning the page, and drawn on a page that was already turned.
            var before = Operations.AddShape(Samples.Blank(1, 400, 600), 0, Shape.Drag(kind, new(100, 200), new(190, 250), Filled).WithDegrees(kind == ShapeKind.Angle ? 45 : 20));
            before = Operations.Change(before, d => d.RotatePages([0], turn));
            var after = Operations.AddShape(Operations.Change(Samples.Blank(1, 400, 600), d => d.RotatePages([0], turn)), 0, Shape.Drag(kind, new(100, 200), new(190, 250), Filled));
            foreach (var pdf in new[] { before, after })
            {
                Near(Samples.Ink(Samples.Render(pdf)), Only(pdf).PaintedArea, 4);
                // Redrawing it from its tag gives the same picture.
                var redrawn = Replace(pdf, Only(pdf));
                Near(Samples.Ink(Samples.Render(pdf)), Samples.Ink(Samples.Render(redrawn)), 1);
            }
        }
    }

    [Fact]
    public void Fill_border_and_opacity_show()
    {
        var box = Shape.Drag(ShapeKind.Rectangle, new(100, 100), new(200, 200), new(Red, 6, Fill: Yellow));
        var image = Samples.Render(Operations.AddShape(Samples.Blank(1, 400, 400), 0, box));
        Assert.Equal((Yellow, Red, Rgb.White), (image.At(150, 150), image.At(100, 150), image.At(300, 300)));

        var see = Samples.Render(Operations.AddShape(Samples.Blank(1, 400, 400), 0, box with { Style = new(null, Fill: Rgb.Black, Opacity: 0.5) }));
        Assert.InRange(see.At(150, 150).R, 125, 130);

        // Nothing at all to show would be a shape you can't find again.
        var bare = Samples.Render(Operations.AddShape(Samples.Blank(1, 400, 400), 0, box with { Style = new(null) }));
        Assert.True(bare.At(100, 150).R < 50);
    }

    [Theory, InlineData(LineDash.Dashed), InlineData(LineDash.Dotted)]
    public void Dashes_have_gaps(LineDash dash)
    {
        var line = Shape.Drag(ShapeKind.Line, new(50, 100), new(350, 100), new(Rgb.Black, 4, dash));
        var image = Samples.Render(Operations.AddShape(Samples.Blank(1, 400, 400), 0, line));
        int inked = Enumerable.Range(50, 300).Count(x => image.At(x, 100).R < 100);
        Assert.InRange(inked, 60, 240);
    }

    [Fact]
    public void A_shape_keeps_its_place_in_the_stack_when_it_changes()
    {
        var box = Shape.Drag(ShapeKind.Rectangle, new(100, 100), new(300, 200), new(null, Fill: Yellow));
        var cover = Shape.Drag(ShapeKind.Rectangle, new(250, 100), new(350, 200), new(null, Fill: Red));
        var pdf = Operations.AddShape(Samples.Numbered(1), 0, box);
        pdf = Operations.AddShape(pdf, 0, cover);
        pdf = Operations.AddText(pdf, 0, "On top", new(110, 110), new TextStyle(TextFont.Sans, 40, Rgb.Black, true));

        pdf = Replace(pdf, box with { Style = box.Style with { Fill = Rgb.Parse("green") } });
        var image = Samples.Render(pdf);
        Assert.Equal(Red, image.At(275, 150));
        Assert.Equal(Rgb.Parse("green"), image.At(105, 195));
        Assert.True(Enumerable.Range(110, 140).Any(x => image.At(x, 135) == Rgb.Black), "the text should still be on top");
        Assert.Equal([box.Id, cover.Id], All(pdf).Select(s => s.Id));

        pdf = Operations.ChangeShapes(pdf, 0, new Dictionary<string, Shape?> { [box.Id] = All(pdf)[0] }, toFront: true);
        Assert.Equal(Rgb.Parse("green"), Samples.Render(pdf).At(275, 150));
        Assert.Equal([cover.Id, box.Id], All(pdf).Select(s => s.Id));
        Assert.Contains("Page 1", Samples.Text(pdf));
    }

    [Fact]
    public void Deleting_a_shape_removes_all_of_it()
    {
        var arrow = Shape.Drag(ShapeKind.DoubleArrow, new(100, 100), new(200, 200), Outline);
        var pdf = Operations.AddShape(Samples.Blank(1), 0, arrow);
        pdf = Operations.ChangeShapes(pdf, 0, new Dictionary<string, Shape?> { [arrow.Id] = null });
        Assert.Empty(All(pdf));
        Assert.Equal(default, Samples.Ink(Samples.Render(pdf)));
        Assert.DoesNotContain(arrow.Id, Samples.Everything(pdf));
    }

    [Fact]
    public void Changing_a_shape_leaves_the_original_page_content_alone()
    {
        // A gradient, CMYK color and odd spacing, which PDFium would lose if it rewrote them. Also after a text edit.
        const string Content = "q 0 0.8 0.9 0.1 k 50 50 100 40 re f Q q 72 300 200 60 re W n /Sh1 sh Q BT 3 Tc /F1 12 Tf 72 700 Td (Keep) Tj 0 -40 Td (Remove) Tj ET";
        var pdf = Samples.Raw(Content, resources: "/Shading<</Sh1<</ShadingType 2/ColorSpace/DeviceRGB/Coords[72 0 272 0]/Function<</FunctionType 2/Domain[0 1]/C0[1 0 0]/C1[0 0 1]/N 1>>>>>>");
        var shape = Shape.Drag(ShapeKind.Ellipse, new(300, 300), new(400, 380), Filled);
        pdf = Operations.AddShape(pdf, 0, shape);
        pdf = Operations.WhiteOut(pdf, 0, new(60, 120, 120, 20)).Pdf;
        Assert.DoesNotContain("Remove", Samples.Text(pdf));
        pdf = Replace(pdf, Only(pdf).Move(50, 60));
        var all = Samples.Everything(pdf);
        Assert.Contains("0 0.8 0.9 0.1 k", all);
        Assert.Contains("/Sh1 sh", all);
        Assert.Contains("3 Tc", all);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(all, "/PDFToolShape").Cast<object>());
    }

    [Fact]
    public void Shapes_survive_a_merge_and_page_moves()
    {
        var shape = Shape.Drag(ShapeKind.Arrow, new(20, 30), new(120, 130), Outline);
        var pdf = Operations.Merge([(Samples.Blank(1), [0]), (Operations.AddShape(Samples.Blank(1), 0, shape), [0])]);
        pdf = Operations.Change(pdf, d => d.MovePages([1], 0));
        Near(shape.Bounds, Only(pdf).Bounds, 0.01);
        Assert.Single(All(Replace(pdf, Only(pdf).Move(10, 0))));
    }

    [Fact]
    public void White_out_deletes_shapes_it_covers_completely()
    {
        var inside = Shape.Drag(ShapeKind.Square, new(50, 50), new(80, 80), Outline);
        var partly = Shape.Drag(ShapeKind.Square, new(100, 50), new(180, 130), Outline);
        var pdf = Operations.AddShape(Operations.AddShape(Samples.Blank(1), 0, inside), 0, partly);
        var result = Operations.WhiteOut(pdf, 0, new(40, 40, 90, 60));
        Assert.Null(result.Warning);
        Assert.Equal(partly.Id, Only(result.Pdf).Id);
    }

    [Theory]
    [InlineData("nonsense"), InlineData("1;a;Rectangle;NaN;0;1;1;0;0;0;-;1;Solid;-;1"), InlineData("1;a;99;0;0;1;1;0;0;0;-;1;Solid;-;1"), InlineData("1;a;Rectangle;0;0;1;1;0;0;0;zzz;1;Solid;-;1")]
    public void Damaged_tags_are_ignored(string tag)
    {
        var pdf = Samples.Raw($"/PDFToolShape <</Data({tag})>> BDC 0 0 50 50 re f EMC");
        Assert.Empty(All(pdf));
    }

    // ---- Geometry ----

    [Fact]
    public void Shift_makes_regular_shapes()
    {
        var square = Shape.Drag(ShapeKind.Rectangle, new(100, 100), new(40, 130), Outline, regular: true).Box;
        Assert.Equal(new ViewRect(40, 100, 60, 60), square);
        var circle = Shape.Drag(ShapeKind.Circle, new(0, 0), new(10, 50), Outline).Box;
        Assert.Equal((50, 50), (circle.Width, circle.Height));
        Assert.Equal(45, Shape.Drag(ShapeKind.Line, new(0, 100), new(100, 4), Outline, regular: true).Degrees, 3);
    }

    [Fact]
    public void Angles_can_be_set_and_read()
    {
        foreach (var kind in Enum.GetValues<ShapeKind>())
            foreach (double degrees in new[] { 10, 45, 90, 135, 170 })
                Assert.Equal(degrees, Shape.Drag(kind, new(100, 100), new(180, 140), Outline).WithDegrees(degrees).WithDegrees(degrees).Degrees, 2);
    }

    [Theory, InlineData(0), InlineData(30), InlineData(200)]
    public void Resizing_keeps_the_opposite_side_still(double rotation)
    {
        var box = Shape.Drag(ShapeKind.Rectangle, new(100, 100), new(200, 150), Outline).WithDegrees(rotation);
        for (int handle = 0; handle < 8; handle++)
        {
            int opposite = (handle + 4) % 8;
            var to = box.Handles[handle] with { X = box.Handles[handle].X + 9, Y = box.Handles[handle].Y + 5 };
            var after = box.DragHandle(handle, to);
            Assert.Equal(box.Handles[opposite].X, after.Handles[opposite].X, 6);
            Assert.Equal(box.Handles[opposite].Y, after.Handles[opposite].Y, 6);
            if (handle % 2 != 0) continue;
            Assert.Equal(to.X, after.Handles[handle].X, 6);
            Assert.Equal(to.Y, after.Handles[handle].Y, 6);
        }
        Assert.Equal(90, box.RotateTowards(new(400, 125)).Rotation, 3);
    }

    [Fact]
    public void Clicking_finds_borders_and_filled_insides()
    {
        var hollow = Shape.Drag(ShapeKind.Rectangle, new(100, 100), new(200, 200), Outline);
        Assert.True(hollow.IsHit(new(100, 150), 2));
        Assert.False(hollow.IsHit(new(150, 150), 2));
        Assert.True((hollow with { Style = Filled }).IsHit(new(150, 150), 2));
        Assert.False((hollow with { Kind = ShapeKind.Circle, Style = Filled }).IsHit(new(105, 105), 2));
        Assert.True(Shape.Drag(ShapeKind.Line, new(0, 0), new(100, 100), Outline).IsHit(new(51, 49), 2));
    }

    // ---- Lining up ----

    private static Shape Box(double x, double y, double w, double h) => Shape.Drag(ShapeKind.Rectangle, new(x, y), new(x + w, y + h), Outline);

    [Fact]
    public void Aligns_to_each_other_or_to_the_page()
    {
        Shape[] boxes = [Box(10, 10, 20, 20), Box(50, 100, 40, 10), Box(200, 30, 10, 60)];
        var page = new PageSize(612, 792);
        IEnumerable<double> Of(Alignment how, Func<ViewRect, double> value) => ShapeLayout.Align(boxes, how, page).Select(s => Math.Round(value(s.Bounds), 6));
        Assert.All(Of(Alignment.Left, b => b.X), x => Assert.Equal(10, x));
        Assert.All(Of(Alignment.Right, b => b.Right), x => Assert.Equal(210, x));
        Assert.All(Of(Alignment.Center, b => b.X + b.Width / 2), x => Assert.Equal(110, x));
        Assert.All(Of(Alignment.Top, b => b.Y), y => Assert.Equal(10, y));
        Assert.All(Of(Alignment.Middle, b => b.Y + b.Height / 2), y => Assert.Equal(60, y));
        Assert.All(Of(Alignment.Bottom, b => b.Bottom), y => Assert.Equal(110, y));
        Assert.Equal([10, 95, 200], Of(Alignment.SpreadAcross, b => b.X));

        var one = Assert.Single(ShapeLayout.Align([boxes[0]], Alignment.Center, page));
        Assert.Equal(306, one.Center.X, 6);
    }

    [Fact]
    public void Snaps_only_when_close()
    {
        var page = new PageSize(612, 792);
        var near = ShapeLayout.Snap(new(103, 500, 30, 20), [new(100, 100, 50, 50)], page, 5);
        Assert.Equal((-3, 100), (near.X, near.GuideX));
        Assert.Equal((0, null), (near.Y, near.GuideY));
        Assert.Equal(306, ShapeLayout.Snap(new(294, 500, 20, 20), [], page, 5).GuideX);
    }
}
