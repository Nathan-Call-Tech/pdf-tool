using System.Windows;
using System.Windows.Controls;
using PdfTool.Core;

namespace PdfTool.App;

public partial class ColorDialog : Window
{
    private bool _updating;

    public Rgb Color { get; private set; }

    public ColorDialog(Rgb color)
    {
        InitializeComponent();
        Show(color, showCode: true);
    }

    private void Show(Rgb color, bool showCode)
    {
        _updating = true;
        Color = color;
        (Red.Value, Green.Value, Blue.Value) = (color.R, color.G, color.B);
        if (showCode) Code.Text = color.ToString();
        Swatch.Background = color.ToBrush();
        OkButton.IsEnabled = true;
        _updating = false;
    }

    private void Slider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (IsInitialized && !_updating) Show(new((byte)Red.Value, (byte)Green.Value, (byte)Blue.Value), showCode: true);
    }

    private void Code_Changed(object sender, TextChangedEventArgs e)
    {
        if (!IsInitialized || _updating) return;
        try { Show(Rgb.Parse(Code.Text.Trim()), showCode: false); }
        catch (PdfToolException) { OkButton.IsEnabled = false; } // still typing
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
