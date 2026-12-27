using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PdfTool.Core;

namespace PdfTool.App;

public partial class App : Application
{
    public App()
    {
        // A bug should cost one action, not the whole document.
        DispatcherUnhandledException += (_, e) =>
        {
            Dialogs.Error($"Something went wrong, and that action was not completed. Your document is still open.\n\n{e.Exception.Message}");
            e.Handled = true;
        };
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Theme.Load();
    }
}

/// <summary>Message boxes, replaceable so tests can run without anyone to click them.</summary>
internal static class Dialogs
{
    public static Action<string> Error { get; set; } = text => MessageBox.Show(text, "PDF Tool", MessageBoxButton.OK, MessageBoxImage.Warning);
    public static Func<string, MessageBoxResult> AskToSave { get; set; } = text => MessageBox.Show(text, "PDF Tool", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
    public static Func<string, bool> Confirm { get; set; } = text => MessageBox.Show(text, "PDF Tool", MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK;
}

/// <summary>Conversions between the PDF side and WPF.</summary>
internal static class Wpf
{
    private static readonly Uri Base = new("pack://application:,,,/pdftool;component/");

    public static BitmapSource ToImage(this RenderedPage page)
    {
        var image = BitmapSource.Create(page.Width, page.Height, 96, 96, PixelFormats.Bgra32, null, page.Pixels, page.Width * 4);
        image.Freeze();
        return image;
    }

    /// <summary>The same bundled font files that go into the PDF, so typing on screen matches the result.</summary>
    public static FontFamily ToFamily(this TextFont font) => new(Base, $"./Fonts/#Liberation {font}");

    public static FontFamily ToFamily(this SignatureFont font) => new(Base, "./Fonts/#" + font switch
    {
        SignatureFont.Allura => "Allura",
        SignatureFont.Sacramento => "Sacramento",
        SignatureFont.Handwriting => "Nothing You Could Do",
        _ => "Great Vibes",
    });

    public static SolidColorBrush ToBrush(this Rgb c) => new(Color.FromRgb(c.R, c.G, c.B));
}
