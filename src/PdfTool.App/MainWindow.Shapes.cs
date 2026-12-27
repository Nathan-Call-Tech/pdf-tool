using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using PdfTool.Core;
using Shape = PdfTool.Core.Shape;

namespace PdfTool.App;

/// <summary>Drawing shapes, and selecting, moving, changing and lining up the ones on the page.</summary>
public partial class MainWindow
{
    private enum DragMode { Draw, Move, Handle, Rotate, Marquee }

    /// <param name="Before">The shapes as they were when the drag started.</param>
    /// <param name="Now">What they would become if it ended here.</param>
    private sealed record ShapeDrag(DragMode Mode, ViewPoint From, IReadOnlyList<Shape> Before, IReadOnlyList<Shape> Now, int Handle = 0, ViewPoint To = default, bool Started = false);

    private IReadOnlyList<Shape> _shapes = []; // on the current page, bottom one first
    private readonly HashSet<string> _selected = [];
    private ShapeDrag? _drag;
    private double? _guideX, _guideY;
    private bool _settingShape;

    internal IReadOnlyList<Shape> SelectedShapes => _shapes.Where(s => _selected.Contains(s.Id)).ToList();

    // ---- Options ----

    private void SetUpShapeOptions()
    {
        _settingShape = true;
        foreach (var (kind, name) in new[]
        {
            (ShapeKind.Rectangle, "Rectangle"), (ShapeKind.Square, "Square"), (ShapeKind.RoundedRectangle, "Rounded rectangle"),
            (ShapeKind.Ellipse, "Ellipse"), (ShapeKind.Circle, "Circle"), (ShapeKind.Triangle, "Triangle"), (ShapeKind.Diamond, "Diamond"),
            (ShapeKind.Line, "Line"), (ShapeKind.Arrow, "Arrow"), (ShapeKind.DoubleArrow, "Double arrow"), (ShapeKind.Angle, "Angle"),
        }) ShapeBox.Items.Add(new ComboBoxItem { Content = name, Tag = kind });
        ShapeBox.SelectedIndex = 0;
        Colors.Fill(BorderBox, Rgb.Parse("red"), "No border");
        Colors.Fill(FillBox, null, "No fill");
        foreach (double width in new[] { 0.5, 1, 2, 3, 4, 6, 8, 12 }) BorderWidthBox.Items.Add(new ComboBoxItem { Content = $"{width} pt", Tag = width });
        foreach (var dash in Enum.GetValues<LineDash>()) DashBox.Items.Add(new ComboBoxItem { Content = dash.ToString(), Tag = dash });
        foreach (int percent in new[] { 100, 75, 50, 25, 10 }) OpacityBox.Items.Add(new ComboBoxItem { Content = $"{percent}%", Tag = percent / 100.0 });
        Pick(BorderWidthBox, 2.0, w => $"{w} pt");
        Pick(DashBox, LineDash.Solid, d => d.ToString());
        Pick(OpacityBox, 1.0, o => $"{o:P0}");
        _settingShape = false;
    }

    /// <summary>Selects a value, adding it to the list if it isn't there.</summary>
    private static void Pick<T>(ComboBox box, T value, Func<T, string> name) where T : struct
    {
        var item = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => value.Equals(i.Tag));
        if (item is null) box.Items.Add(item = new ComboBoxItem { Content = name(value), Tag = value });
        box.SelectedItem = item;
    }

    private static T Picked<T>(ComboBox box, T fallback) => box.SelectedItem is ComboBoxItem { Tag: T value } ? value : fallback;

    private ShapeKind CurrentKind => Picked(ShapeBox, ShapeKind.Rectangle);

    private ShapeStyle CurrentShapeStyle => new(Colors.Selected(BorderBox), Picked(BorderWidthBox, 2.0), Picked(DashBox, LineDash.Solid), Colors.Selected(FillBox), Picked(OpacityBox, 1.0));

    private void ShapeKind_Changed(object sender, SelectionChangedEventArgs e) => FillBox.IsEnabled = CurrentKind is not (ShapeKind.Line or ShapeKind.Arrow or ShapeKind.DoubleArrow or ShapeKind.Angle);

    private void ShapeStyle_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsInitialized || _settingShape) return;
        if ((sender == BorderBox || sender == FillBox) && Colors.AskIfOther((ComboBox)sender, e, this)) return;
        // Only what was changed, so a mixed selection keeps its other differences.
        var style = CurrentShapeStyle;
        ChangeSelected(s => s with
        {
            Style = sender == BorderBox ? s.Style with { Border = style.Border }
                : sender == BorderWidthBox ? s.Style with { Width = style.Width }
                : sender == DashBox ? s.Style with { Dash = style.Dash }
                : sender == FillBox ? s.Style with { Fill = style.Fill }
                : s.Style with { Opacity = style.Opacity },
        }, "Shape changed.");
    }

    private void AngleBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) ApplyAngle();
    }

    private void AngleBox_LostFocus(object sender, KeyboardFocusChangedEventArgs e) => ApplyAngle();

    internal void ApplyAngle()
    {
        if (_settingShape || SelectedShapes.Count == 0) return;
        if (double.TryParse(AngleBox.Text.Trim('°', ' '), NumberStyles.Float, CultureInfo.CurrentCulture, out double degrees) && Math.Abs(degrees) <= 3600)
            ChangeSelected(s => Math.Abs(s.Degrees - degrees) < 0.05 ? s : s.WithDegrees(s.Kind == ShapeKind.Angle ? Math.Clamp(Math.Abs(degrees), 1, 180) : degrees), "Angle changed.");
        ShowSelectedStyle();
    }

    private void ShowSelectedStyle()
    {
        if (SelectedShapes is not [var first, ..] shapes) return;
        _settingShape = true;
        Colors.Select(BorderBox, first.Style.Border);
        Colors.Select(FillBox, first.Style.Fill);
        Pick(BorderWidthBox, first.Style.Width, w => $"{w} pt");
        Pick(DashBox, first.Style.Dash, d => d.ToString());
        Pick(OpacityBox, first.Style.Opacity, o => $"{o:P0}");
        FillBox.IsEnabled = shapes.Any(s => s.IsBox);
        AngleBox.Text = shapes.All(s => Math.Abs(s.Degrees - first.Degrees) < 0.05) ? first.Degrees.ToString("0.#", CultureInfo.CurrentCulture) : "";
        _settingShape = false;
    }

    // ---- Selection ----

    private void ClearSelection() => Select([]);

    internal void Select(IEnumerable<string> ids)
    {
        _selected.Clear();
        _selected.UnionWith(ids);
        SelectionChanged();
    }

    private void SelectionChanged()
    {
        ShowSelectedStyle();
        if (_selected.Count == 0) ShapeKind_Changed(this, null!);
        ShowTool();
        DrawShapeLayer();
    }

    /// <summary>Reads the shapes again after the page or the document changed.</summary>
    private void RefreshShapes()
    {
        _shapes = [];
        try { if (_session is not null) _shapes = _session.Doc.GetShapes(Math.Min(CurrentPage, _session.Pages.Count - 1)); }
        catch (PdfToolException) { } // a page that can't be read has nothing to select
        int before = _selected.Count;
        _selected.IntersectWith(_shapes.Select(s => s.Id));
        if (before > 0)
        {
            ShowSelectedStyle();
            if (_selected.Count == 0) ShowTool();
        }
        DrawShapeLayer();
    }

    // ---- Mouse ----

    private double Reach => 6 / Scale; // how close counts as touching, in points
    private const double RotateStem = 24; // screen units

    internal void ShapeDown(ViewPoint at, ModifierKeys keys)
    {
        if (_session is null) return;
        if (ShapeTool.IsChecked == true)
        {
            _drag = new(DragMode.Draw, at, [], []);
            return;
        }

        if (SelectedShapes is [var only])
        {
            if (only.IsBox && Near(RotateHandle(only), at)) { _drag = new(DragMode.Rotate, at, [only], [only]); return; }
            // Handles of a tiny shape overlap. The last one is the bottom right, or a line's end.
            for (int i = only.Handles.Count - 1; i >= 0; i--)
                if (Near(only.Handles[i], at)) { _drag = new(DragMode.Handle, at, [only], [only], i); return; }
        }

        var hit = _shapes.LastOrDefault(s => s.IsHit(at, Reach));
        bool adding = (keys & (ModifierKeys.Shift | ModifierKeys.Control)) != 0;
        if (hit is null)
        {
            if (!adding) ClearSelection();
            _drag = new(DragMode.Marquee, at, [], []);
            return;
        }
        if (adding)
        {
            Select(_selected.Contains(hit.Id) ? _selected.Except([hit.Id]).ToList() : [.. _selected, hit.Id]);
            return;
        }
        if (!_selected.Contains(hit.Id)) Select([hit.Id]);
        _drag = new(DragMode.Move, at, SelectedShapes, SelectedShapes);
    }

    private bool Near(ViewPoint a, ViewPoint b) => Math.Abs(a.X - b.X) <= Reach && Math.Abs(a.Y - b.Y) <= Reach;

    internal void ShapeMove(ViewPoint to, ModifierKeys keys)
    {
        if (_drag is not { } drag)
        {
            if (SelectTool.IsChecked == true) Overlay.Cursor = CursorAt(to);
            return;
        }
        // A click that wobbles a little is still a click.
        if (!drag.Started && Math.Abs(to.X - drag.From.X) * Scale < 4 && Math.Abs(to.Y - drag.From.Y) * Scale < 4) return;
        bool regular = keys.HasFlag(ModifierKeys.Shift), snap = !keys.HasFlag(ModifierKeys.Alt);
        (_guideX, _guideY) = (null, null);
        IReadOnlyList<Shape> now = drag.Mode switch
        {
            DragMode.Draw => [Shape.Drag(CurrentKind, drag.From, to, CurrentShapeStyle, regular)],
            DragMode.Handle => [drag.Before[0].DragHandle(drag.Handle, to, regular)],
            DragMode.Rotate => [drag.Before[0].RotateTowards(to, regular)],
            DragMode.Move => Moved(drag, to, regular, snap),
            _ => [],
        };
        _drag = drag with { To = to, Now = now, Started = true };
        if (now is [var one] && drag.Mode != DragMode.Move) Status(Describe(one));
        DrawShapeLayer();
    }

    private IReadOnlyList<Shape> Moved(ShapeDrag drag, ViewPoint to, bool straight, bool snap)
    {
        double x = to.X - drag.From.X, y = to.Y - drag.From.Y;
        if (straight && Math.Abs(x) > Math.Abs(y)) y = 0;
        else if (straight) x = 0;
        if (snap)
        {
            var bounds = drag.Before.Select(s => s.Bounds).Aggregate((a, b) => a.Union(b));
            var others = _shapes.Where(s => !_selected.Contains(s.Id)).Select(s => s.Bounds);
            var nudge = ShapeLayout.Snap(bounds with { X = bounds.X + x, Y = bounds.Y + y }, others, _session!.Doc.GetPageSize(CurrentPage), Reach);
            if (!straight || x != 0) (x, _guideX) = (x + nudge.X, nudge.GuideX);
            if (!straight || y != 0) (y, _guideY) = (y + nudge.Y, nudge.GuideY);
        }
        return drag.Before.Select(s => s.Move(x, y)).ToList();
    }

    private static string Describe(Shape s) => s.IsBox && s.Rotation == 0 ? $"{s.Box.Width / 72:0.00} × {s.Box.Height / 72:0.00} in"
        : s.IsBox ? $"{s.Box.Width / 72:0.00} × {s.Box.Height / 72:0.00} in, turned {s.Rotation:0.#}°" : $"{s.Degrees:0.#}°";

    private Cursor CursorAt(ViewPoint at) =>
        SelectedShapes is [var only] && (only.Handles.Any(h => Near(h, at)) || only.IsBox && Near(RotateHandle(only), at)) ? Cursors.Hand
        : _shapes.Any(s => s.IsHit(at, Reach)) ? Cursors.SizeAll : Cursors.Arrow;

    internal void ShapeUp()
    {
        if (_drag is not { } drag) return;
        CancelDrag();
        switch (drag.Mode)
        {
            case DragMode.Draw:
                // A click without dragging gives a shape of a handy size.
                AddShape(drag.Started ? drag.Now[0] : Shape.Drag(CurrentKind, drag.From, new(drag.From.X + 110, drag.From.Y + 70), CurrentShapeStyle));
                break;
            case DragMode.Marquee when drag.Started:
                var area = ViewRect.Between(drag.From, drag.To);
                Select(_selected.Union(_shapes.Where(s => area.Contains(s.Bounds)).Select(s => s.Id)).ToList());
                break;
            case not DragMode.Marquee when drag.Started:
                var now = drag.Now.ToDictionary(s => s.Id);
                ChangeSelected(s => now.GetValueOrDefault(s.Id, s), "Shape changed.");
                break;
        }
    }

    private void CancelDrag()
    {
        if (_drag is null) return;
        _drag = null;
        (_guideX, _guideY) = (null, null);
        DrawShapeLayer();
    }

    // ---- Changes ----

    internal void AddShape(Shape shape)
    {
        int page = CurrentPage;
        ChangePage(page, s =>
        {
            s.AddShape(page, shape);
            return "Shape added. Drag it to move it, or its handles to change it.";
        });
        // Back to selecting, with the new shape ready to adjust.
        SelectTool.IsChecked = true;
        if (_shapes.Any(s => s.Id == shape.Id)) Select([shape.Id]);
        Overlay.Focus();
    }

    private void ChangeSelected(Func<Shape, Shape> change, string message) => ChangeSelected(shapes => shapes.Select(change).ToList(), message);

    private void ChangeSelected(Func<IReadOnlyList<Shape>, IReadOnlyList<Shape>> change, string message, bool toFront = false)
    {
        var before = SelectedShapes;
        if (before.Count == 0) return;
        var after = change(before);
        if (!toFront && after.SequenceEqual(before)) return;
        int page = CurrentPage;
        ChangePage(page, s =>
        {
            s.ChangeShapes(page, after.ToDictionary(x => x.Id, x => (Shape?)x), toFront);
            return message;
        });
        ShowSelectedStyle();
    }

    internal void DeleteShapes()
    {
        var shapes = SelectedShapes;
        if (shapes.Count == 0) return;
        int page = CurrentPage;
        ChangePage(page, s =>
        {
            s.ChangeShapes(page, shapes.ToDictionary(x => x.Id, _ => (Shape?)null));
            return $"Deleted {shapes.Count} shape{(shapes.Count == 1 ? "" : "s")}. Undo brings {(shapes.Count == 1 ? "it" : "them")} back.";
        });
    }

    internal void DuplicateShapes()
    {
        var copies = SelectedShapes.Select(s => s.Move(12, 12) with { Id = Guid.NewGuid().ToString("N") }).ToList();
        if (copies.Count == 0) return;
        int page = CurrentPage;
        ChangePage(page, s =>
        {
            s.AddShapes(page, copies);
            return "Duplicated.";
        });
        Select(copies.Select(c => c.Id).Where(id => _shapes.Any(s => s.Id == id)).ToList());
    }

    private void Nudge(Key key)
    {
        double by = Keyboard.Modifiers == ModifierKeys.Shift ? 10 : 1;
        var (x, y) = key switch { Key.Left => (-by, 0.0), Key.Right => (by, 0), Key.Up => (0, -by), _ => (0, by) };
        ChangeSelected(s => s.Move(x, y), "Moved.");
        Overlay.Focus();
    }

    internal void Align(Alignment how)
    {
        int count = SelectedShapes.Count;
        if (how is Alignment.SpreadAcross or Alignment.SpreadDown && count < 3) { Status("Select three or more shapes to space them evenly."); return; }
        var size = _session!.Doc.GetPageSize(CurrentPage);
        ChangeSelected(shapes => ShapeLayout.Align(shapes, how, size), count == 1 ? "Lined up with the page." : "Lined up.");
    }

    private void Arrange_Click(object sender, RoutedEventArgs e)
    {
        ArrangeButton.ContextMenu.PlacementTarget = ArrangeButton;
        ArrangeButton.ContextMenu.IsOpen = true;
    }

    private void Align_Click(object sender, RoutedEventArgs e) => Align((Alignment)((MenuItem)sender).Tag);
    private void ToFront_Click(object sender, RoutedEventArgs e) => ChangeSelected(shapes => shapes, "Brought to the front.", toFront: true);
    private void Duplicate_Click(object sender, RoutedEventArgs e) => DuplicateShapes();
    private void DeleteShapes_Click(object sender, RoutedEventArgs e) => DeleteShapes();

    // ---- Drawing on top of the page: previews, handles and guides ----

    private ViewPoint RotateHandle(Shape s)
    {
        var top = s.Handles[1]; // the middle of the top side
        double angle = (s.Rotation - 90) * Math.PI / 180;
        return new(top.X + Math.Cos(angle) * RotateStem / Scale, top.Y + Math.Sin(angle) * RotateStem / Scale);
    }

    private void DrawShapeLayer()
    {
        if (!IsInitialized) return;
        ShapeLayer.Children.Clear();
        var drag = _drag is { Started: true } ? _drag : null;
        if (drag is not null)
            foreach (var shape in drag.Now) DrawPreview(shape);
        if (drag?.Mode == DragMode.Marquee)
        {
            var area = ViewRect.Between(drag.From, drag.To);
            var box = new Rectangle { Width = area.Width * Scale, Height = area.Height * Scale, Stroke = Accent, StrokeThickness = 1, Fill = new SolidColorBrush(Color.FromArgb(40, 31, 79, 191)) };
            Canvas.SetLeft(box, area.X * Scale);
            Canvas.SetTop(box, area.Y * Scale);
            ShapeLayer.Children.Add(box);
        }
        var shown = drag is { Mode: DragMode.Move or DragMode.Handle or DragMode.Rotate } ? drag.Now : SelectedShapes;
        foreach (var shape in shown)
        {
            if (shape.IsBox)
            {
                var corners = new[] { 0, 2, 4, 6 }.Select(i => OnScreen(shape.Handles[i]));
                ShapeLayer.Children.Add(new Polygon { Points = [.. corners], Stroke = Accent, StrokeThickness = 1, StrokeDashArray = [3, 3] });
            }
            if (shown.Count > 1)
            {
                if (!shape.IsBox) foreach (var h in shape.Handles) DrawHandle(h, round: false);
                continue;
            }
            if (shape.IsBox)
            {
                var (from, to) = (OnScreen(shape.Handles[1]), OnScreen(RotateHandle(shape)));
                ShapeLayer.Children.Add(new Line { X1 = from.X, Y1 = from.Y, X2 = to.X, Y2 = to.Y, Stroke = Accent, StrokeThickness = 1 });
                DrawHandle(RotateHandle(shape), round: true);
            }
            foreach (var h in shape.Handles) DrawHandle(h, round: false);
        }
        if (_guideX is { } x) ShapeLayer.Children.Add(new Line { X1 = x * Scale, X2 = x * Scale, Y2 = PageArea.Height, Stroke = Brushes.DeepPink, StrokeThickness = 1 });
        if (_guideY is { } y) ShapeLayer.Children.Add(new Line { Y1 = y * Scale, Y2 = y * Scale, X2 = PageArea.Width, Stroke = Brushes.DeepPink, StrokeThickness = 1 });
    }

    /// <summary>The page is white in both themes, so what goes on it has one color.</summary>
    private static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(31, 79, 191));

    private Point OnScreen(ViewPoint p) => new(p.X * Scale, p.Y * Scale);

    private void DrawHandle(ViewPoint at, bool round)
    {
        const double Size = 9;
        System.Windows.Shapes.Shape handle = round ? new Ellipse() : new Rectangle();
        (handle.Width, handle.Height, handle.Fill, handle.Stroke, handle.StrokeThickness) = (Size, Size, Brushes.White, Accent, 1.5);
        var p = OnScreen(at);
        Canvas.SetLeft(handle, p.X - Size / 2);
        Canvas.SetTop(handle, p.Y - Size / 2);
        ShapeLayer.Children.Add(handle);
    }

    /// <summary>The same outline that goes into the PDF.</summary>
    private void DrawPreview(Shape shape)
    {
        foreach (var part in shape.Outline().GroupBy(f => f.Solid))
        {
            var geometry = new PathGeometry();
            foreach (var figure in part)
            {
                var points = figure.Points.Select(OnScreen).ToList();
                geometry.Figures.Add(new PathFigure(OnScreen(figure.Start), [figure.Curved ? new PolyBezierSegment(points, true) : new PolyLineSegment(points, true)], figure.Closed));
            }
            var line = part.Key ? null : shape.LineColor;
            var fill = part.Key ? shape.LineColor : shape.FillColor;
            var path = new Path { Data = geometry, Stroke = line?.ToBrush(), Fill = fill?.ToBrush(), StrokeThickness = shape.Style.Width * Scale, Opacity = shape.Style.Opacity };
            // WPF measures dashes in line widths.
            if (shape.Style.Width > 0) path.StrokeDashArray = [.. shape.Style.DashLengths.Select(d => d / shape.Style.Width)];
            if (shape.Style.Dash == LineDash.Dotted) path.StrokeDashCap = PenLineCap.Round;
            ShapeLayer.Children.Add(path);
        }
    }
}
