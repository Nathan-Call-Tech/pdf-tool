using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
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
        using (var context = white.RenderOpen()) context.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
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
            var split = new SplitDialog(5);
            split.Show();
            Picture(split, "9-split");
            split.Close();
        });
    }
}
