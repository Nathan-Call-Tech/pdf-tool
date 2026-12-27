using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PdfTool.Core;

namespace PdfTool.App;

/// <summary>Showing one page and working on it: zoom, typing, white-out and signing.</summary>
public partial class MainWindow
{
    private double _zoom = 1;
    private bool _fit = true;

    /// <summary>Screen units per PDF point. WPF has 96 units to the inch, PDF has 72.</summary>
    private double Scale => _zoom * 96 / 72;

    // ---- The page ----

    private void ShowPage()
    {
        if (_session is null || _pages.Count == 0) return;
        int page = Math.Min(CurrentPage, _session.Pages.Count - 1);
        PageLabel.Text = $"Page {page + 1} of {_session.Pages.Count}";
        try
        {
            var size = _session.Doc.GetPageSize(page);
            if (_fit && Scroller.ActualHeight > 0)
                _zoom = Math.Clamp(Math.Min((Scroller.ActualWidth - 60) / size.Width, (Scroller.ActualHeight - 60) / size.Height) * 72 / 96, 0.1, 2);
            // Very large pages are drawn smaller and stretched, to keep memory in check.
            double pixels = Scale * VisualTreeHelper.GetDpi(this).DpiScaleX;
            double most = Math.Sqrt(40e6 / (size.Width * size.Height));
            PageImage.Source = _session.Doc.Render(page, Math.Min(pixels, most)).ToImage();
            (PageArea.Width, PageArea.Height) = (size.Width * Scale, size.Height * Scale);
        }
        catch (PdfToolException e)
        {
            PageImage.Source = null;
            Status(e.Message);
        }
        ZoomLabel.Content = _zoom.ToString("P0", CultureInfo.CurrentCulture);
        PlaceEditor();
        RefreshGhost();
        RefreshShapes();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        ShowPage();
    }

    internal void Zoom(double by)
    {
        _fit = false;
        _zoom = Math.Clamp(_zoom * by, 0.1, 6);
        ShowPage();
    }

    private void FitPage()
    {
        _fit = true;
        ShowPage();
    }

    private void ZoomIn_Click(object sender, RoutedEventArgs e) => Zoom(1.25);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => Zoom(0.8);
    private void ZoomFit_Click(object sender, RoutedEventArgs e) => FitPage();

    private void Scroller_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_fit) ShowPage();
    }

    private void Scroller_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            Zoom(e.Delta > 0 ? 1.15 : 1 / 1.15);
            e.Handled = true;
        }
        else if (_editor is null && (e.Delta < 0 && Scroller.VerticalOffset >= Scroller.ScrollableHeight || e.Delta > 0 && Scroller.VerticalOffset <= 0))
        {
            // At the edge of a page, carry on to the next one.
            int next = CurrentPage + (e.Delta < 0 ? 1 : -1);
            if (next < 0 || next >= _pages.Count) return;
            SelectPages([next]);
            if (e.Delta < 0) Scroller.ScrollToTop();
            else Scroller.ScrollToBottom();
            e.Handled = true;
        }
    }

    // ---- Tools ----

    private void Tool_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return;
        FinishEditing();
        if (SignTool.IsChecked == true && _stamp is null && !ChooseSignature()) SelectTool.IsChecked = true;
        if (SelectTool.IsChecked != true) ClearSelection();
        ShowTool();
    }

    private void ShowTool()
    {
        bool text = TextTool.IsChecked == true, retype = RetypeTool.IsChecked == true, cover = WhiteOutTool.IsChecked == true, sign = SignTool.IsChecked == true, shape = ShapeTool.IsChecked == true;
        bool shapeOptions = shape || _selected.Count > 0;
        OptionsBar.Visibility = _session is null ? Visibility.Collapsed : Visibility.Visible; // always there, so the page doesn't jump
        TextOptions.Visibility = text || retype ? Visibility.Visible : Visibility.Collapsed;
        SignOptions.Visibility = sign ? Visibility.Visible : Visibility.Collapsed;
        ShapeOptions.Visibility = shapeOptions ? Visibility.Visible : Visibility.Collapsed;
        ShapeBox.Visibility = shape ? Visibility.Visible : Visibility.Collapsed;
        ArrangeOptions.Visibility = shape ? Visibility.Collapsed : Visibility.Visible;
        if (shape) Status("Drag on the page to draw. Hold Shift for equal sides or straight lines.");
        HintText.Text = text ? "Click where the text should start. Click away to finish, Esc to cancel."
            : retype ? "Click a line of text to change it. Clear it to delete it. The replacement uses the closest matching font."
            : cover ? "Drag over what you want to hide. You'll be warned if anything underneath stays in the file."
            : sign ? "Click where the signature should go."
            : shapeOptions ? ""
            : "Click a shape to change it, or drag across several.";
        Overlay.Cursor = text || retype ? Cursors.IBeam : cover || shape ? Cursors.Cross : sign ? Cursors.None : Cursors.Arrow;
        RefreshGhost();
    }

    private void Overlay_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_editor is { IsMouseOver: true }) return;
        var at = e.GetPosition(Overlay);
        if (WhiteOutTool.IsChecked == true)
        {
            _coverStart = at;
            Overlay.CaptureMouse();
            return;
        }
        var point = new ViewPoint(at.X / Scale, at.Y / Scale);
        if (SelectTool.IsChecked == true || ShapeTool.IsChecked == true)
        {
            Overlay.Focus();
            Overlay.CaptureMouse();
            ShapeDown(point, Keyboard.Modifiers);
            // Selecting can change the height of the options bar, which moves the page under the pointer.
            UpdateLayout();
            at = e.GetPosition(Overlay);
            if (_drag is not null) _drag = _drag with { From = new(at.X / Scale, at.Y / Scale) };
        }
        else PageClicked(point);
        e.Handled = true; // otherwise the click takes the focus away from a new text box
    }

    internal void PageClicked(ViewPoint at)
    {
        if (_session is null) return;
        if (_editor is not null) { FinishEditing(); return; } // the first click away only finishes the text
        if (TextTool.IsChecked == true) StartTyping(at);
        else if (RetypeTool.IsChecked == true) StartRetyping(at);
        else if (SignTool.IsChecked == true) PlaceSignature(at);
    }

    private void ChangePage(int page, Func<EditorSession, string> change) => Try(() =>
    {
        var selected = _selected.ToList();
        var message = change(_session!);
        RefreshDocument();
        SelectPages([page]);
        if (selected.Count > 0) Select(selected.Where(id => _shapes.Any(s => s.Id == id)).ToList()); // redrawing the page dropped it
        Status(message);
    });

    // ---- Typing ----

    private TextBox? _editor;
    private ViewPoint _editorAt; // top-left of the first line
    private TextLine? _retyping;
    private bool _settingStyle;

    internal TextBox? Editor => _editor;

    internal TextStyle CurrentStyle => new((TextFont)Math.Max(0, FontBox.SelectedIndex),
        double.TryParse(SizeBox.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out double size) ? Math.Clamp(size, 1, 500) : 11,
        Colors.Selected(ColorBox) ?? Rgb.Black, BoldBox.IsChecked == true, ItalicBox.IsChecked == true);

    private void StartTyping(ViewPoint at)
    {
        // Center the line on the pointer, which is what clicking on a form's blank line needs.
        var style = CurrentStyle;
        OpenEditor(at with { Y = at.Y - FontFile.For(style.Font, style.Bold, style.Italic).LineHeight * style.Size / 2 }, "", null);
    }

    private void StartRetyping(ViewPoint at)
    {
        TextLine? line = null;
        if (!Try(() => line = _session!.Doc.FindTextLine(CurrentPage, at))) return;
        if (line is null)
        {
            Status("No text there that can be edited. If this is a scan, use White-out, then Add text.");
            return;
        }
        var style = line.Style;
        _settingStyle = true;
        FontBox.SelectedIndex = (int)style.Font;
        SizeBox.Text = style.Size.ToString(CultureInfo.CurrentCulture);
        (BoldBox.IsChecked, ItalicBox.IsChecked) = (style.Bold, style.Italic);
        Colors.Select(ColorBox, style.Color);
        _settingStyle = false;

        var font = FontFile.For(style.Font, style.Bold, style.Italic);
        OpenEditor(new(line.Baseline.X, line.Baseline.Y - font.Ascent * style.Size), line.Text, line);
    }

    private void OpenEditor(ViewPoint at, string text, TextLine? line)
    {
        (_editorAt, _retyping) = (at, line);
        _editor = new TextBox
        {
            Style = (Style)FindResource("OnPage"),
            CaretBrush = Brushes.Black,
            Text = text,
            AcceptsReturn = line is null,
            Padding = new(0),
            BorderThickness = new(1),
            BorderBrush = (Brush)FindResource("Accent"),
            Background = line is null ? new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)) : Brushes.White,
        };
        _editor.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || _editor is null || _editor.AcceptsReturn && Keyboard.Modifiers != ModifierKeys.Control) return;
            e.Handled = true;
            FinishEditing();
        };
        Overlay.Children.Add(_editor);
        PlaceEditor();
        _editor.SelectAll();
        // Wait for the click that opened it to finish before taking the focus.
        var box = _editor;
        Dispatcher.BeginInvoke(() => box.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>Keeps the text box where the text will land, in the font and size it will have.</summary>
    private void PlaceEditor()
    {
        if (_editor is null) return;
        var style = CurrentStyle;
        _editor.FontFamily = style.Font.ToFamily();
        _editor.FontSize = style.Size * Scale;
        _editor.FontWeight = style.Bold ? FontWeights.Bold : FontWeights.Normal;
        _editor.FontStyle = style.Italic ? FontStyles.Italic : FontStyles.Normal;
        _editor.Foreground = style.Color.ToBrush();
        _editor.MinWidth = Math.Max(60, (_retyping?.Bounds.Width ?? 0) * Scale + 6);
        // The text inside a TextBox starts 1 (border) + 2 (fixed margin) units from its left edge.
        Canvas.SetLeft(_editor, _editorAt.X * Scale - 3);
        Canvas.SetTop(_editor, _editorAt.Y * Scale - 1);
    }

    private void Style_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized || _settingStyle) return;
        if (sender == ColorBox && Colors.AskIfOther(ColorBox, e, this)) return;
        PlaceEditor();
    }

    private void CancelEditing()
    {
        if (_editor is not null) Overlay.Children.Remove(_editor);
        (_editor, _retyping) = (null, null);
    }

    /// <summary>Puts typed text into the document. False if that failed, in which case the text box stays open.</summary>
    internal bool FinishEditing(int? page = null)
    {
        if (_editor is not { } box) return true;
        var (text, line, at, style) = (box.Text.TrimEnd(), _retyping, _editorAt, CurrentStyle);
        bool unchanged = line is null ? text.Length == 0 : text == line.Text.TrimEnd() && style == line.Style;
        if (unchanged)
        {
            CancelEditing();
            return true;
        }
        int target = page ?? CurrentPage;
        string? warning = null;
        bool done = Try(() =>
        {
            if (line is null) _session!.AddText(target, text, at, style);
            else warning = _session!.Retype(target, line, text, style).Warning;
        });
        if (!done && page is null) return false;
        CancelEditing();
        RefreshDocument();
        if (page is null) SelectPages([target]);
        if (done) Status(warning ?? (line is null ? "Text added." : text.Length == 0 ? "Text deleted." : "Text changed."));
        return true;
    }

    // ---- White-out ----

    private Point? _coverStart;

    private void Overlay_MouseMove(object sender, MouseEventArgs e)
    {
        var at = e.GetPosition(Overlay);
        if (_coverStart is { } start)
        {
            var box = new Rect(start, new Point(Math.Clamp(at.X, 0, Overlay.ActualWidth), Math.Clamp(at.Y, 0, Overlay.ActualHeight)));
            Canvas.SetLeft(WhiteOutBox, box.X);
            Canvas.SetTop(WhiteOutBox, box.Y);
            (WhiteOutBox.Width, WhiteOutBox.Height) = (box.Width, box.Height);
            WhiteOutBox.Visibility = Visibility.Visible;
        }
        else if (SignTool.IsChecked == true && Ghost.Source is not null) MoveGhost(at);
        else if ((SelectTool.IsChecked == true || ShapeTool.IsChecked == true) && (_drag is null || e.LeftButton == MouseButtonState.Pressed)) ShapeMove(new(at.X / Scale, at.Y / Scale), Keyboard.Modifiers);
    }

    private void Overlay_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_drag is not null)
        {
            Overlay.ReleaseMouseCapture();
            ShapeUp();
        }
        if (_coverStart is null) return;
        _coverStart = null;
        Overlay.ReleaseMouseCapture();
        if (WhiteOutBox.Visibility != Visibility.Visible) return;
        WhiteOutBox.Visibility = Visibility.Collapsed;
        var area = new ViewRect(Canvas.GetLeft(WhiteOutBox) / Scale, Canvas.GetTop(WhiteOutBox) / Scale, WhiteOutBox.Width / Scale, WhiteOutBox.Height / Scale);
        if (area is { Width: > 1, Height: > 1 }) Cover(area);
    }

    internal void Cover(ViewRect area)
    {
        int page = CurrentPage;
        string? warning = null;
        ChangePage(page, s =>
        {
            warning = s.WhiteOut(page, area).Warning;
            return warning ?? "Covered, and the text underneath was deleted.";
        });
        // Someone hiding an account number needs to know it's still there, so this is more than a status line.
        if (warning is not null) Dialogs.Error(warning);
    }

    // ---- Signing ----

    private SignatureStamp? _stamp;

    internal void UseSignature(SignatureStamp stamp)
    {
        _stamp = stamp;
        RefreshGhost();
    }

    private bool ChooseSignature()
    {
        // A saved signature is offered in the dialog rather than used silently.
        var dialog = new SignatureDialog(_stamp ?? SignatureStamp.Load(SignatureStamp.DefaultPath) ?? new SignatureStamp()) { Owner = this };
        if (dialog.ShowDialog() != true) return false;
        UseSignature(dialog.Stamp);
        return true;
    }

    private void ChangeSignature_Click(object sender, RoutedEventArgs e) => ChooseSignature();
    private void SignatureWidth_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => RefreshGhost();
    private void Overlay_MouseLeave(object sender, MouseEventArgs e) => Ghost.Visibility = Visibility.Collapsed;

    private void RefreshGhost()
    {
        if (!IsInitialized || _stamp is null || _session is null || SignTool.IsChecked != true)
        {
            if (Ghost is not null) (Ghost.Source, Ghost.Visibility) = (null, Visibility.Collapsed);
            return;
        }
        var (width, now) = (SignatureWidth.Value, DateTimeOffset.Now);
        var size = _stamp.Measure(width, now);
        Ghost.Source = _stamp.Preview(width, now, Scale * 1.5).ToImage();
        (Ghost.Width, Ghost.Height) = (size.Width * Scale, size.Height * Scale);
    }

    /// <summary>The signature's bottom left follows the pointer, so you can aim at the signature line.</summary>
    internal void MoveGhost(Point at)
    {
        Canvas.SetLeft(Ghost, at.X);
        Canvas.SetTop(Ghost, at.Y - Ghost.Height);
        Ghost.Visibility = Visibility.Visible;
    }

    private void PlaceSignature(ViewPoint bottomLeft)
    {
        if (_stamp is null) return;
        int page = CurrentPage;
        var (width, now) = (SignatureWidth.Value, DateTimeOffset.Now);
        var height = _stamp.Measure(width, now).Height;
        ChangePage(page, s =>
        {
            s.Sign(page, _stamp, new(bottomLeft.X, bottomLeft.Y - height), width, now);
            return "Signed. Undo removes it.";
        });
        SelectTool.IsChecked = true; // one click, one signature
    }
}
