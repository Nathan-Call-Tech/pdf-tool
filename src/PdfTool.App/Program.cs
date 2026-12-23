using System.IO;
using System.Runtime.InteropServices;
using PdfTool.Core;

namespace PdfTool.App;

public static partial class Program
{
    /// <summary>No arguments, or just a PDF (double-click, "Open with"), opens the window. Anything else is a command.</summary>
    [STAThread]
    public static int Main(string[] args)
    {
        bool openWindow = args.Length == 0
            || args.Length == 1 && args[0].EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) && File.Exists(args[0]);
        if (!openWindow)
        {
            try { Console.OutputEncoding = System.Text.Encoding.UTF8; }
            catch (IOException) { } // no console attached
            return new CommandLine(Console.Out, Console.Error).Run(args);
        }

        // Older Windows gives a double-clicked program its own console. Close it, but never one the user is typing in.
        if (GetConsoleProcessList(new uint[2], 2) == 1) FreeConsole();

        var app = new App();
        app.InitializeComponent();
        var window = new MainWindow();
        if (args.Length == 1) window.Loaded += (_, _) => window.OpenFiles([args[0]]);
        return app.Run(window);
    }

    [LibraryImport("kernel32.dll")]
    private static partial uint GetConsoleProcessList([Out] uint[] processes, uint count);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FreeConsole();
}
