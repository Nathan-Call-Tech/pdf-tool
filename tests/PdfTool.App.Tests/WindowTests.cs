using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Shape = PdfTool.Core.Shape;
using PdfTool.App;
using PdfTool.Core;
using PdfTool.Tests;

namespace PdfTool.App.Tests;

/// <summary>Drives the real window. Pictures of it go to the folder in PDFTOOL_SCREENSHOTS, if set.</summary>
public sealed class WindowTests : IClassFixture<WindowTests.UiThread>, IDisposable
{
    /// <summary>WPF needs one long-lived thread with one Application.</summary>
    public sealed class UiThread : IDisposable
    {
        private readonly Dispatcher _dispatcher;

        public UiThread()
        {
            var ready = new TaskCompletionSource<Dispatcher>();
            var thread = new Thread(() =>
            {
                new App { ShutdownMode = ShutdownMode.OnExplicitShutdown }.InitializeComponent();
                Theme.SettingsPath = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName(), "settings.json"); // not this PC's real one
                Theme.Load();
                ready.SetResult(Dispatcher.CurrentDispatcher);
                Dispatcher.Run();
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            _dispatcher = ready.Task.Result;
        }

        public void Run(Action action) => _dispatcher.Invoke(action);
        public void Dispose() => _dispatcher.InvokeShutdown();
    }

    private readonly UiThread _ui;
    private readonly string _folder = Directory.CreateTempSubdirectory("pdf tool ").FullName;
    private readonly List<string> _messages = [];

    public WindowTests(UiThread ui)
    {
        _ui = ui;
        Dialogs.Error = _messages.Add;
        Dialogs.AskToSave = _ => MessageBoxResult.No;
        Dialogs.Confirm = _ => true;
    }

    public void Dispose() => Directory.Delete(_folder, true);

    private string Put(string name, byte[] pdf)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, pdf);
        return path;
    }

    private void WithWindow(Action<MainWindow> test) => _ui.Run(() =>
    {
        var window = new MainWindow();
        window.Show();
        Settle();
        try { test(window); }
        finally { window.Close(); }
    });

    /// <summary>Lets layout, focus changes and background thumbnails finish.</summary>
    private static void Settle(int milliseconds = 250)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(milliseconds), DispatcherPriority.ApplicationIdle, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }

    private static void Picture(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("PDFTOOL_SCREENSHOTS") is not { Length: > 0 } folder) return;
        Settle(700);
        var content = (FrameworkElement)window.Content;
        double width = content.ActualWidth + content.Margin.Left + content.Margin.Right, height = content.ActualHeight + content.Margin.Top + content.Margin.Bottom;
        var image = new RenderTargetBitmap((int)(width * 1.5), (int)(height * 1.5), 144, 144, PixelFormats.Pbgra32);
        var white = new DrawingVisual();
        using (var context = white.RenderOpen()) context.DrawRectangle(window.Background, null, new Rect(0, 0, width, height));
        image.Render(white);
        image.Render(content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        Directory.CreateDirectory(folder);
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        encoder.Save(file);
    }

    private static T Named<T>(FrameworkElement owner, string name) => (T)owner.FindName(name);
    private static List<string> Texts(MainWindow w) => Samples.Texts(w.Session!.Pdf);

    /// <summary>A small invoice, close to what this tool is for.</summary>
    private static byte[] Invoice()
    {
        using var doc = PdfDoc.Create();
        void Text(int page, string text, double x, double y, double size, bool bold = false) =>
            doc.DrawText(page, text, new(x, y), new TextStyle(TextFont.Sans, size, Rgb.Black, bold));
        for (int page = 0; page < 3; page++)
        {
            doc.AddBlankPage(612, 792);
            Text(page, page switch { 0 => "Sample invoice", 1 => "Terms", _ => "Notes" }, 72, 90, 24, true);
        }
        Text(0, "Bill to: Example Client", 72, 130, 12);
        Text(0, "Website setup", 72, 190, 12);
        Text(0, "$1,250.00", 460, 190, 12);
        Text(0, "Hosting, one year", 72, 214, 12);
        Text(0, "$180.00", 460, 214, 12);
        doc.DrawStrokes(0, [[new(72, 640), new(300, 640)]], 0.8, Rgb.Black);
        Text(0, "Approved by", 72, 656, 9);
        return doc.Save();
    }

    [Fact]
    public void Starts_empty()
    {
        WithWindow(w =>
        {
            Picture(w, "1-start");
            Assert.False(Named<Button>(w, "SaveButton").IsEnabled);
            Assert.Equal(Visibility.Visible, Named<FrameworkElement>(w, "Welcome").Visibility);
        });
    }

    [Fact]
    public void Edits_signs_and_saves_an_invoice()
    {
        var path = Put("Invoice.pdf", Invoice());
        WithWindow(w =>
        {
            w.OpenFiles([path]);
            Settle();
            Assert.True(Named<FrameworkElement>(w, "PageArea").Height < Named<ScrollViewer>(w, "Scroller").ActualHeight, "a new document should fit the window");
            Picture(w, "2-open");
            Assert.Equal(3, Named<ListBox>(w, "PagesList").Items.Count);

            // Retype a price.
            Named<RadioButton>(w, "RetypeTool").IsChecked = true;
            w.PageClicked(new(470, 187));
            Assert.Equal("$1,250.00", w.Editor!.Text);
            Picture(w, "3-edit-text");
            w.Editor.Text = "$1,400.00";
            Assert.True(w.FinishEditing());
            Assert.Contains("$1,400.00", Texts(w)[0]);
            Assert.DoesNotContain("$1,250.00", Texts(w)[0]);

            // Add text. The first click away only finishes it.
            Named<RadioButton>(w, "TextTool").IsChecked = true;
            w.PageClicked(new(72, 260));
            Settle();
            Assert.True(w.Editor!.IsKeyboardFocused || !w.IsActive, "the new text box should be ready to type in");
            w.Editor!.Text = "Thank you for your business";
            w.PageClicked(new(300, 500));
            Assert.Null(w.Editor);
            Assert.Contains("Thank you", Texts(w)[0]);

            // White-out.
            Named<RadioButton>(w, "WhiteOutTool").IsChecked = true;
            w.Cover(new(65, 200, 450, 20));
            Assert.DoesNotContain("Hosting", Texts(w)[0]);
            Assert.Empty(_messages);

            // Sign.
            w.UseSignature(new SignatureStamp { Name = "Nathan Call" });
            Named<RadioButton>(w, "SignTool").IsChecked = true;
            w.MoveGhost(new(330, 560));
            Picture(w, "4-sign");
            w.PageClicked(new(76, 640));
            Assert.Contains("Nathan Call", Texts(w)[0]);
            Assert.True(Named<RadioButton>(w, "SelectTool").IsChecked);
            Picture(w, "5-signed");

            // Undo, redo, save.
            Assert.StartsWith("●", w.Title);
            w.Step(s => s.Undo(), "");
            Assert.DoesNotContain("Nathan Call", Texts(w)[0]);
            w.Step(s => s.Redo(), "");
            Assert.True(w.SaveTo(path));
            Assert.StartsWith("Invoice.pdf", w.Title);
            Assert.Contains("Nathan Call", Samples.Text(File.ReadAllBytes(path)));
            Assert.Empty(_messages);
        });
    }

    [Fact]
    public void Moves_merges_rotates_deletes_and_splits_pages()
    {
        var (a, b) = (Put("a.pdf", Samples.Numbered(4)), Put("b.pdf", Samples.Blank(2)));
        WithWindow(w =>
        {
            w.OpenFiles([a]);
            w.SelectPages([0, 1]);
            w.MoveSelected(4);
            Assert.Equal(["Page 3", "Page 4", "Page 1", "Page 2"], Texts(w));
            Assert.Equal([2, 3], w.SelectedPages);

            w.InsertFiles([b], 1);
            Assert.Equal(["Page 3", "", "", "Page 4", "Page 1", "Page 2"], Texts(w));
            Assert.Equal([1, 2], w.SelectedPages);
            w.Rotate_Click(w, new());
            Assert.Equal(300, w.Session!.Doc.GetPageSize(1).Width);
            Picture(w, "6-pages");
            w.Delete_Click(w, new());
            Assert.Equal(["Page 3", "Page 4", "Page 1", "Page 2"], Texts(w));
            w.Step(s => s.Undo(), "");
            Assert.Equal([1, 2, 3, 4, 5, 6], Named<ListBox>(w, "PagesList").Items.Cast<PageItem>().Select(p => p.Number));

            w.SelectPages(Enumerable.Range(0, 6));
            w.Delete_Click(w, new());
            Assert.Contains("at least one page", Assert.Single(_messages));
            _messages.Clear();

            w.SplitInto(_folder, [[0, 3], [4]]);
            Assert.Equal(["Page 3", "Page 4"], Samples.Texts(File.ReadAllBytes(Path.Combine(_folder, "a 01.pdf"))));
            w.SplitInto(_folder, [[0]]);
            Assert.Contains("already exists", Assert.Single(_messages));
        });
    }

    [Fact]
    public void Text_box_sits_where_the_text_will_land()
    {
        var path = Put("a.pdf", Samples.Blank(1, 612, 792));
        WithWindow(w =>
        {
            w.OpenFiles([path]);
            Named<RadioButton>(w, "TextTool").IsChecked = true;
            Named<ComboBox>(w, "SizeBox").Text = "36";
            w.PageClicked(new(100, 200));
            w.Editor!.Text = "HHHH";
            Settle();
            double scale = Named<FrameworkElement>(w, "PageArea").Width / 612;
            // Where WPF draws the first letter, in points, against where the PDF has it.
            var typed = w.Editor.GetRectFromCharacterIndex(0);
            var corner = w.Editor.TranslatePoint(typed.TopLeft, Named<Canvas>(w, "Overlay"));
            w.FinishEditing();
            var ink = Samples.Ink(Samples.Render(w.Session!.Pdf));
            Assert.InRange(ink.X - corner.X / scale, 0, 5);
            double capTop = (0.905 - 0.729 + 0.04) * 36; // Liberation Sans: gap between the line top and a capital's top
            Assert.InRange(ink.Y - corner.Y / scale - capTop, -3, 3);
        });
    }

    [Fact]
    public void Bad_files_leave_the_open_document_alone()
    {
        var (good, bad, locked) = (Put("a.pdf", Samples.Numbered(1)), Put("bad.pdf", [1, 2, 3]), Put("locked.pdf", Samples.Locked));
        WithWindow(w =>
        {
            w.OpenFiles([good]);
            w.OpenFiles([bad]);
            w.InsertFiles([locked], 0);
            Assert.Equal(["Page 1"], Texts(w));
            Assert.Equal(2, _messages.Count);
            Assert.Contains("password-protected", _messages[1]);
        });
    }

    private static void Drag(MainWindow w, ViewPoint from, ViewPoint to, ModifierKeys keys = ModifierKeys.None)
    {
        w.ShapeDown(from, keys);
        w.ShapeMove(new((from.X + to.X) / 2, (from.Y + to.Y) / 2), keys);
        w.ShapeMove(to, keys);
        w.ShapeUp();
    }

    private static void Pick(MainWindow w, string box, string name)
    {
        var list = Named<ComboBox>(w, box);
        list.SelectedItem = list.Items.Cast<ComboBoxItem>().First(i => i.Content as string == name || System.Windows.Automation.AutomationProperties.GetName(i) == name);
    }

    private static void Draw(MainWindow w, string kind, ViewPoint from, ViewPoint to, ModifierKeys keys = ModifierKeys.None)
    {
        Named<RadioButton>(w, "ShapeTool").IsChecked = true;
        Pick(w, "ShapeBox", kind);
        Drag(w, from, to, keys);
    }

    private static List<Shape> Shapes(MainWindow w) => [.. w.Session!.Doc.GetShapes(0)];

    [Fact]
    public void Draws_changes_and_lines_up_shapes()
    {
        var path = Put("Invoice.pdf", Invoice());
        WithWindow(w =>
        {
            w.OpenFiles([path]);
            Settle();
            Draw(w, "Rectangle", new(80, 300), new(200, 360));
            Assert.True(Named<RadioButton>(w, "SelectTool").IsChecked);
            var box = Assert.Single(w.SelectedShapes);
            Assert.Equal(new ViewRect(80, 300, 120, 60), box.Box);

            // Settings change the selected shape.
            Pick(w, "FillBox", "Yellow");
            Pick(w, "BorderBox", "Blue");
            Pick(w, "BorderWidthBox", "4 pt");
            Pick(w, "OpacityBox", "50%");
            Named<TextBox>(w, "AngleBox").Text = "30";
            w.ApplyAngle();
            box = Assert.Single(w.SelectedShapes);
            Assert.Equal((new ShapeStyle(Rgb.Ink, 4, LineDash.Solid, Rgb.Parse("yellow"), 0.5), 30.0), (box.Style, box.Rotation));
            Picture(w, "10-shape-selected");

            Draw(w, "Circle", new(300, 300), new(350, 380));
            Draw(w, "Arrow", new(210, 450), new(300, 380));
            Draw(w, "Angle", new(400, 460), new(500, 460));
            Assert.Equal(4, Shapes(w).Count);
            Picture(w, "11-shapes");

            // Drag, resize and turn. Alt keeps it from snapping.
            var circle = Shapes(w)[1];
            w.Select([]);
            Drag(w, new(circle.Center.X, circle.Center.Y), new(circle.Center.X + 60, circle.Center.Y + 20), ModifierKeys.Alt);
            Assert.Equal(circle.Center.X + 60, Shapes(w)[1].Center.X, 1);
            Drag(w, Shapes(w)[1].Handles[4], new(460, 480));
            Assert.Equal(Shapes(w)[1].Box.Width, Shapes(w)[1].Box.Height, 2);

            // Select with a drag, line up, and undo in one step.
            Drag(w, new(60, 260), new(560, 560));
            Assert.Equal(4, w.SelectedShapes.Count);
            Picture(w, "12-several-selected");
            var before = Shapes(w);
            w.Align(Alignment.Left);
            Assert.Single(Shapes(w).Select(s => Math.Round(s.Bounds.X, 1)).Distinct());
            w.Step(s => s.Undo(), "");
            Assert.Equal(before.Select(s => s.Bounds.X), Shapes(w).Select(s => s.Bounds.X));

            // Duplicate, delete.
            w.Select([Shapes(w)[2].Id]);
            w.DuplicateShapes();
            Assert.Equal(5, Shapes(w).Count);
            Assert.Equal(Shapes(w)[4].Id, Assert.Single(w.SelectedShapes).Id);
            w.DeleteShapes();
            Assert.Equal(4, Shapes(w).Count);

            // Still changeable after saving and opening again.
            Assert.True(w.SaveTo(path));
            w.OpenFiles([path]);
            Assert.Empty(w.SelectedShapes);
            var arrow = Shapes(w)[2];
            w.ShapeDown(arrow.Center, ModifierKeys.None);
            w.ShapeUp();
            Assert.Equal(arrow.Id, Assert.Single(w.SelectedShapes).Id);
            Assert.Contains("$1,250.00", Texts(w)[0]);
            Assert.Empty(_messages);
        });
    }

    [Fact]
    public void Snaps_to_other_shapes_while_dragging()
    {
        var path = Put("a.pdf", Samples.Blank(1, 612, 792));
        WithWindow(w =>
        {
            w.OpenFiles([path]);
            Settle();
            Draw(w, "Square", new(100, 100), new(160, 160));
            Pick(w, "FillBox", "Green");
            Draw(w, "Square", new(200, 300), new(260, 360));
            Pick(w, "FillBox", "Red");
            w.ShapeDown(new(230, 330), ModifierKeys.None);
            w.ShapeMove(new(133, 330), ModifierKeys.None);
            Picture(w, "13-snapping");
            w.ShapeUp();
            Assert.Equal(100, Shapes(w)[1].Box.X, 1);
        });
    }

    [Fact]
    public void Switches_between_dark_and_light()
    {
        var path = Put("Invoice.pdf", Invoice());
        WithWindow(w =>
        {
            Assert.True(Theme.IsDark);
            w.OpenFiles([path]);
            Draw(w, "Rounded rectangle", new(80, 300), new(200, 360));
            w.Theme_Click(w, new());
            Assert.False(Theme.IsDark);
            Settle();
            Picture(w, "14-light");
            Theme.Load();
            Assert.False(Theme.IsDark);
            w.Theme_Click(w, new());
            Theme.Load();
            Assert.True(Theme.IsDark);
        });
    }

    [Fact]
    public void Dialogs_open()
    {
        _ui.Run(() =>
        {
            var strokes = Enumerable.Range(0, 60).Select(i => new ViewPoint(40 + i * 5, 70 + 30 * Math.Sin(i / 3.0) * (1 - i / 80.0))).ToList();
            foreach (var (name, stamp) in new[] { ("7-signature-type", new SignatureStamp { Name = "Nathan Call" }), ("8-signature-draw", new SignatureStamp { Name = "Nathan Call", Strokes = [strokes] }) })
            {
                var dialog = new SignatureDialog(stamp);
                dialog.Show();
                Picture(dialog, name);
                Assert.True(Named<Button>(dialog, "OkButton").IsEnabled);
                Assert.NotNull(Named<Image>(dialog, "Preview").Source);
                Assert.Equal(stamp.IsDrawn, dialog.Stamp.IsDrawn);
                Named<TextBox>(dialog, "NameBox").Text = "";
                Assert.Equal(stamp.IsDrawn, Named<Button>(dialog, "OkButton").IsEnabled);
                dialog.Close();
            }
            var color = new ColorDialog(Rgb.Parse("orange"));
            color.Show();
            Picture(color, "15-color");
            Named<TextBox>(color, "Code").Text = "#12";
            Assert.False(Named<Button>(color, "OkButton").IsEnabled);
            Named<TextBox>(color, "Code").Text = "#123456";
            Assert.Equal(new Rgb(0x12, 0x34, 0x56), color.Color);
            color.Close();
            var split = new SplitDialog(5);
            split.Show();
            Picture(split, "9-split");
            split.Close();
        });
    }
}
