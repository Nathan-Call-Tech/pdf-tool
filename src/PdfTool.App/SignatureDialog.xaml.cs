using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using PdfTool.Core;

namespace PdfTool.App;

public partial class SignatureDialog : Window
{
    private readonly bool _ready;

    public SignatureStamp Stamp { get; private set; }

    public SignatureDialog(SignatureStamp current)
    {
        InitializeComponent();
        Stamp = current;
        Pad.DefaultDrawingAttributes = new DrawingAttributes { Width = 2.6, Height = 2.6, FitToCurve = true, Color = Rgb.Parse(current.Color).ToBrush().Color };
        foreach (var font in Enum.GetValues<SignatureFont>())
        {
            var button = new RadioButton { Tag = font, FontFamily = font.ToFamily(), IsChecked = font == current.Font };
            button.Checked += Something_Changed;
            TypePanel.Children.Add(button);
        }
        NameBox.Text = current.Name;
        TimestampBox.IsChecked = current.ShowTimestamp;
        if (current.IsDrawn)
        {
            DrawMode.IsChecked = true;
            foreach (var stroke in current.Strokes!)
                Pad.Strokes.Add(new Stroke(new StylusPointCollection(stroke.Select(p => new Point(p.X, p.Y))), Pad.DefaultDrawingAttributes));
        }
        _ready = true;
        Refresh();
        Loaded += (_, _) => NameBox.Focus();
    }

    private void Something_Changed(object sender, RoutedEventArgs e)
    {
        if (_ready) Refresh();
    }

    private void Pad_StrokeCollected(object sender, InkCanvasStrokeCollectedEventArgs e) => Refresh();

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        Pad.Strokes.Clear();
        Refresh();
    }

    private void Refresh()
    {
        bool draw = DrawMode.IsChecked == true;
        TypePanel.Visibility = draw ? Visibility.Collapsed : Visibility.Visible;
        DrawPanel.Visibility = draw ? Visibility.Visible : Visibility.Collapsed;
        var fonts = TypePanel.Children.OfType<RadioButton>().ToList();
        foreach (var button in fonts) button.Content = string.IsNullOrWhiteSpace(NameBox.Text) ? "Your name" : NameBox.Text;

        Stamp = Stamp with
        {
            Name = NameBox.Text.Trim(),
            Font = (SignatureFont)fonts.First(b => b.IsChecked == true).Tag,
            ShowTimestamp = TimestampBox.IsChecked == true,
            Strokes = draw ? Pad.Strokes.Select(s => (IReadOnlyList<ViewPoint>)s.GetBezierStylusPoints().Select(p => new ViewPoint(p.X, p.Y)).ToList()).ToList() : null,
        };
        bool usable = draw ? Stamp.IsDrawn : !Stamp.IsEmpty;
        try { Preview.Source = usable ? Stamp.Preview(260, DateTimeOffset.Now, 2).ToImage() : null; }
        catch (PdfToolException) { (Preview.Source, usable) = (null, false); } // a character the font can't write
        OkButton.IsEnabled = usable;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (RememberBox.IsChecked == true)
        {
            try { Stamp.Save(SignatureStamp.DefaultPath); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Dialogs.Error($"The signature could not be remembered: {error.Message}"); }
        }
        DialogResult = true;
    }
}
