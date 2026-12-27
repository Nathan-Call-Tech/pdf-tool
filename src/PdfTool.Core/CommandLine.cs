using System.Globalization;
using System.Text.RegularExpressions;

namespace PdfTool.Core;

/// <summary>The command-line side. Exit codes: 0 worked, 1 failed, 2 typed wrong.</summary>
public sealed partial class CommandLine(TextWriter output, TextWriter error)
{
    private sealed class UsageException(string message) : Exception(message);

    public const string Help = """
        PDF Tool - Nathan Call Tech

        pdftool                       open the window
        pdftool file.pdf              open the window with a file
        pdftool <command> ...         run a command, no window

        Commands
          merge a.pdf b.pdf:1-3 ...   join files in order; ":pages" takes only some pages (default output: merged.pdf)
          split in.pdf                one file per page, in a new "<name> pages" folder
                --every N               one file per N pages
                --ranges "1-3;4-6;9"    one file per group
          extract in.pdf 1-3,7        copy pages to a new file
          delete in.pdf 2,5           remove pages
          move in.pdf 3-4 --to 1      move pages so they start at page 1
          rotate in.pdf 1-2 --by 90   turn pages clockwise (90, 180, 270)
          stamp in.pdf                sign with the signature saved in the window
                --name "Jane Doe"       or type a name: --font GreatVibes | Allura | Sacramento | Handwriting
                --page last             page to sign (default: last)
                --at 360,640            top-left corner (default: bottom right)
                --width 180             stamp width
                --no-timestamp          leave out the date line
          text in.pdf "words"         add text: --page 1 --at 72,72 --size 11 --font Sans | Serif | Mono
                                        --bold --italic --color black
          whiteout in.pdf             cover an area and delete its text: --page 1 --area left,top,width,height
                                        --color white (default: match the background)
          shape in.pdf arrow          draw a shape: line, arrow, double-arrow, rectangle, square, rounded-rectangle,
                                        ellipse, circle, triangle, diamond or angle
                --from 72,72            where it starts: a corner, or the end of a line
                --to 200,140            where it ends
                --angle 30              turn it; for a line, its direction; for an angle, how wide it opens
                --border red            border color, or none    --width 2    --dash solid | dashed | dotted
                --fill yellow           fill color (default: none)
                --opacity 50            in percent (default: 100)    --page 1
          find-text in.pdf            print the text of a page: --page 1
          info in.pdf                 page count, page sizes, digital signature
          licenses                    print the license of PDF Tool and of the parts it contains

        Options for every command that writes
          -o, --output                output file (split: output folder)
          -f, --force                 overwrite existing files

        Positions are in points (72 = 1 inch) from the top-left of the page.
        Page lists look like: 3   1-4   1-3,7   5-   last   all
        """;

    private static readonly string[] Flags = ["force", "no-timestamp", "bold", "italic", "help"];
    private static readonly string[] Known = [.. Flags, "output", "every", "ranges", "to", "by", "name", "font", "page", "at", "width", "size", "color", "area", "from", "angle", "border", "dash", "fill", "opacity"];
    private static readonly string[] Common = ["force", "output"];

    private List<string> _args = [];
    private Dictionary<string, string> _options = [];

    /// <summary>Folder to look in after the current one. Set to the program's folder, as the old script did.</summary>
    public string FallbackFolder { get; init; } = AppContext.BaseDirectory;
    public string SignaturePath { get; init; } = SignatureStamp.DefaultPath;
    public TimeProvider Clock { get; init; } = TimeProvider.System;

    public int Run(params string[] args)
    {
        try
        {
            if (args.Length == 0 || args[0] is "help" or "-h" or "--help" or "/?")
            {
                output.WriteLine(Help);
                return 0;
            }
            Parse(args.Skip(1));
            if (_options.ContainsKey("help"))
            {
                output.WriteLine(Help);
                return 0;
            }
            switch (args[0].ToLowerInvariant())
            {
                case "merge": Merge(); break;
                case "split": Split(); break;
                case "extract":
                    Allow();
                    PageCommand("extracted", "Extracted", Operations.Extract);
                    WarnAboutLayers(Find(_args[0]), Read(Find(_args[0])));
                    break;
                case "delete": Allow(); PageCommand("edited", "Deleted", (pdf, pages) => Operations.Change(pdf, d => d.DeletePages(pages))); break;
                case "move": Move(); break;
                case "rotate":
                    Allow("by");
                    int by = Integer("by", 90);
                    PageCommand("rotated", "Rotated", (pdf, pages) => Operations.Change(pdf, d => d.RotatePages(pages, by)));
                    break;
                case "stamp": Stamp(); break;
                case "text": Text(); break;
                case "whiteout": WhiteOut(); break;
                case "shape": DrawShape(); break;
                case "find-text": PrintText(); break;
                case "info": Info(); break;
                case "licenses": PrintLicenses(); break;
                default: throw new UsageException($"'{args[0]}' is not a command or a file that exists.");
            }
            return 0;
        }
        catch (UsageException e)
        {
            error.WriteLine($"Error: {e.Message}");
            error.WriteLine("Run 'pdftool help' to see the commands.");
            return 2;
        }
        catch (PdfToolException e)
        {
            error.WriteLine(e.Message.StartsWith("Error", StringComparison.Ordinal) ? e.Message : $"Error: {e.Message}");
            return 1;
        }
    }

    // ---- Commands ----

    private void PrintLicenses()
    {
        foreach (string name in new[] { "LICENSE", "THIRD-PARTY-LICENSES.txt" })
        {
            using var reader = new StreamReader(typeof(CommandLine).Assembly.GetManifestResourceStream(name)!);
            output.WriteLine(reader.ReadToEnd());
        }
    }

    private void Merge()
    {
        Allow();
        for (int i = _args.Count - 1; i > 0; i--) // PowerShell again: a.pdf:1-3,7 arrives as "a.pdf:1-3" "7"
            if (PageList().IsMatch(_args[i]) && TryFind(_args[i]) is null && _args.Take(i).LastOrDefault(a => !PageList().IsMatch(a)) is { } owner && PagesSuffix().IsMatch(owner))
            {
                _args[i - 1] += "," + _args[i];
                _args.RemoveAt(i);
            }
        if (_args.Count < 2) throw new UsageException("Give at least two PDF files to merge.");
        var inputs = _args.Select(a =>
        {
            // "file.pdf:1-3" picks pages. A file really named that way wins, and "C:\file.pdf" is not a page list.
            var match = PagesSuffix().Match(a);
            return !match.Success || TryFind(a) is not null
                ? (Path: Find(a), Pages: "all")
                : (Path: Find(match.Groups[1].Value), Pages: match.Groups[2].Value);
        }).ToList();
        var target = Output(Path.Combine(Environment.CurrentDirectory, "merged.pdf"), inputs.Select(i => i.Path));

        var parts = new List<(byte[], IReadOnlyList<int>)>();
        var report = new List<string>();
        foreach (var (path, pages) in inputs)
        {
            var pdf = Read(path);
            var picked = Pages(pdf, pages);
            parts.Add((pdf, picked));
            report.Add($"  + {Path.GetFileName(path)} ({Count(picked.Count)})");
        }
        Operations.WritePdf(target, Operations.Merge(parts));
        report.ForEach(output.WriteLine);
        foreach (var i in inputs.Where((_, i) => Operations.HasLayers(parts[i].Item1)))
            error.WriteLine($"Warning: {Path.GetFileName(i.Path)} {Operations.LayersWarning}");
        output.WriteLine($"Merged {inputs.Count} files, {parts.Sum(p => p.Item2.Count)} pages -> {target}");
    }

    private void Split()
    {
        Allow("every", "ranges");
        var path = OneInput(1);
        var pdf = Read(path);
        if (_options.ContainsKey("every") && _options.ContainsKey("ranges")) throw new UsageException("Use --every or --ranges, not both.");
        List<List<int>> groups;
        if (_options.TryGetValue("ranges", out var ranges))
            groups = ranges.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(r => Pages(pdf, r)).ToList();
        else
        {
            int every = Integer("every", 1);
            if (every < 1) throw new UsageException("--every must be 1 or more.");
            groups = Pages(pdf, "all").Chunk(every).Select(c => c.ToList()).ToList();
        }
        if (groups.Count == 0) throw new UsageException("--ranges is empty.");

        var stem = Path.GetFileNameWithoutExtension(path);
        var folder = Path.GetFullPath(_options.GetValueOrDefault("output") ?? Path.Combine(Path.GetDirectoryName(path)!, $"{stem} pages"));
        SplitTo(pdf, groups, folder, stem, _options.ContainsKey("force"));
        WarnAboutLayers(path, pdf);
        output.WriteLine($"Split {Path.GetFileName(path)} into {groups.Count} file{(groups.Count == 1 ? "" : "s")} -> {folder}");
    }

    /// <summary>Writes one file per group of pages. Checks every name first, so it never stops half-way over a clash.</summary>
    public static List<string> SplitTo(byte[] pdf, IReadOnlyList<IReadOnlyList<int>> groups, string folder, string stem, bool overwrite)
    {
        int digits = Math.Max(2, groups.Count.ToString(CultureInfo.InvariantCulture).Length);
        var targets = groups.Select((g, i) => Path.Combine(folder, $"{stem} {(i + 1).ToString($"D{digits}", CultureInfo.InvariantCulture)}.pdf")).ToList();
        if (!overwrite && targets.FirstOrDefault(File.Exists) is { } clash)
            throw new PdfToolException($"'{clash}' already exists. Choose another folder, or allow overwriting (-f).");
        var files = groups.Select(g => Operations.Extract(pdf, g)).ToList();
        try { Directory.CreateDirectory(folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new PdfToolException($"Could not create '{folder}': {e.Message}"); }
        for (int i = 0; i < files.Count; i++) Operations.WritePdf(targets[i], files[i]);
        return targets;
    }

    private void Move()
    {
        Allow("to");
        JoinPages();
        var path = OneInput(2);
        var pdf = Read(path);
        var pages = Pages(pdf, _args[1]);
        if (pages.Distinct().Count() != pages.Count) throw new UsageException("A page is listed twice.");
        if (!_options.TryGetValue("to", out var toText)) throw new UsageException("Say where the pages go, for example --to 1.");
        int total = Pages(pdf, "all").Count;
        int to = Page(pdf, toText);
        if (to + pages.Count > total) to = total - pages.Count; // "--to last" puts a group at the end
        Finish(path, "edited", Operations.Change(pdf, d => d.MovePages(pages, to)), $"Moved {Count(pages.Count)} to page {to + 1}");
    }

    /// <summary>PowerShell splits an unquoted 1-3,7 into separate arguments. Put it back together.</summary>
    private void JoinPages()
    {
        if (_args.Count > 2) _args = [_args[0], string.Join(",", _args.Skip(1))];
    }

    private void PageCommand(string suffix, string verb, Func<byte[], IReadOnlyList<int>, byte[]> run)
    {
        JoinPages();
        var path = OneInput(2);
        var pdf = Read(path);
        var pages = Pages(pdf, _args[1]);
        Finish(path, suffix, run(pdf, pages), $"{verb} {Count(pages.Count)}");
    }

    private void Stamp()
    {
        Allow("name", "font", "page", "at", "width", "no-timestamp", "color");
        var path = OneInput(1);
        SignatureStamp stamp;
        if (_options.TryGetValue("name", out var name)) stamp = new SignatureStamp { Name = name, Font = Choice("font", SignatureFont.GreatVibes) };
        else
        {
            if (_options.ContainsKey("font")) throw new UsageException("--font needs --name.");
            stamp = SignatureStamp.Load(SignaturePath)
                ?? throw new PdfToolException("No saved signature. Use --name \"Your Name\", or save one with Sign in the window.");
        }
        if (_options.ContainsKey("no-timestamp")) stamp = stamp with { ShowTimestamp = false };
        if (_options.TryGetValue("color", out var color)) stamp = stamp with { Color = Rgb.Parse(color).ToString() };

        var pdf = Read(path);
        int page = Page(pdf, _options.GetValueOrDefault("page", "last"));
        double width = Number("width", 180);
        if (width is < 20 or > 2000) throw new UsageException("--width must be between 20 and 2000 points.");
        var now = Clock.GetLocalNow();
        PageSize size, box = stamp.Measure(width, now);
        using (var doc = PdfDoc.Open(pdf)) size = doc.GetPageSize(page);
        var at = _options.ContainsKey("at") ? Point("at") : new ViewPoint(Math.Max(0, size.Width - box.Width - 54), Math.Max(0, size.Height - box.Height - 54));
        RequireOnPage(at, size);
        Finish(path, "signed", Operations.Sign(pdf, page, stamp, at, width, now), $"Stamped page {page + 1}");
    }

    private void Text()
    {
        Allow("page", "at", "size", "font", "bold", "italic", "color");
        var path = OneInput(2);
        var pdf = Read(path);
        int page = Page(pdf, _options.GetValueOrDefault("page", "1"));
        double size = Number("size", 11);
        if (size is < 1 or > 500) throw new UsageException("--size must be between 1 and 500.");
        var at = _options.ContainsKey("at") ? Point("at") : new ViewPoint(72, 72);
        using (var doc = PdfDoc.Open(pdf)) RequireOnPage(at, doc.GetPageSize(page));
        var style = new TextStyle(Choice("font", TextFont.Sans), size, Rgb.Parse(_options.GetValueOrDefault("color", "black")),
            _options.ContainsKey("bold"), _options.ContainsKey("italic"));
        Finish(path, "edited", Operations.AddText(pdf, page, _args[1], at, style), $"Added text to page {page + 1}");
    }

    private void WhiteOut()
    {
        Allow("page", "area", "color");
        var path = OneInput(1);
        var pdf = Read(path);
        int page = Page(pdf, _options.GetValueOrDefault("page", "1"));
        if (!_options.ContainsKey("area")) throw new UsageException("Give the area: --area left,top,width,height");
        var a = Numbers("area", 4);
        if (a[2] <= 0 || a[3] <= 0) throw new UsageException("--area needs a width and height above 0.");
        var result = Operations.WhiteOut(pdf, page, new(a[0], a[1], a[2], a[3]), _options.TryGetValue("color", out var c) ? Rgb.Parse(c) : null);
        Finish(path, "edited", result.Pdf, $"Covered an area on page {page + 1}");
        if (result.Warning is not null) error.WriteLine($"Warning: {result.Warning}");
    }

    private void DrawShape()
    {
        Allow("page", "from", "to", "angle", "border", "width", "dash", "fill", "opacity");
        var path = OneInput(2);
        if (_args[1].Any(char.IsDigit) || !Enum.TryParse(_args[1].Replace("-", ""), ignoreCase: true, out ShapeKind kind))
            throw new UsageException($"'{_args[1]}' is not a shape. Use line, arrow, double-arrow, rectangle, square, rounded-rectangle, ellipse, circle, triangle, diamond or angle.");
        if (!_options.ContainsKey("from") || !_options.ContainsKey("to")) throw new UsageException("Give both ends: --from left,top --to left,top");
        var (from, to) = (Point("from"), Point("to"));
        if (from == to) throw new UsageException("--from and --to can't be the same spot.");
        double width = Number("width", 2), opacity = Number("opacity", 100);
        if (width is <= 0 or > 100) throw new UsageException("--width must be above 0, and at most 100.");
        if (opacity is < 1 or > 100) throw new UsageException("--opacity must be between 1 and 100.");
        var style = new ShapeStyle(Color("border", Rgb.Parse("red")), width, Choice("dash", LineDash.Solid), Color("fill", null), opacity / 100);

        var pdf = Read(path);
        int page = Page(pdf, _options.GetValueOrDefault("page", "1"));
        using (var doc = PdfDoc.Open(pdf)) RequireOnPage(from, doc.GetPageSize(page), "from");
        var shape = Shape.Drag(kind, from, to, style);
        if (_options.ContainsKey("angle")) shape = shape.WithDegrees(Number("angle", 0));
        Finish(path, "edited", Operations.AddShape(pdf, page, shape), $"Drew a shape on page {page + 1}");

        Rgb? Color(string name, Rgb? fallback) => !_options.TryGetValue(name, out var text) ? fallback
            : text.Equals("none", StringComparison.OrdinalIgnoreCase) ? null : Rgb.Parse(text);
    }

    private void PrintText()
    {
        Allow("page");
        var pdf = Read(OneInput(1));
        int page = Page(pdf, _options.GetValueOrDefault("page", "1"));
        using var doc = PdfDoc.Open(pdf);
        output.WriteLine(doc.GetText(page));
    }

    private void Info()
    {
        Allow();
        var path = OneInput(1);
        using var doc = PdfDoc.Open(Read(path));
        output.WriteLine($"{Path.GetFileName(path)}: {Count(doc.PageCount)}{(doc.IsDigitallySigned ? ", digitally signed" : "")}");
        for (int i = 0; i < doc.PageCount; i++)
        {
            var s = doc.GetPageSize(i);
            output.WriteLine(FormattableString.Invariant($"  {i + 1}: {s.Width:0.#} x {s.Height:0.#} pt ({s.Width / 72:0.##} x {s.Height / 72:0.##} in)"));
        }
    }

    // ---- Files ----

    private byte[] Read(string path)
    {
        var pdf = Operations.ReadPdf(path);
        using var doc = PdfDoc.Open(pdf);
        _signed |= doc.IsDigitallySigned;
        return pdf;
    }

    private void WarnAboutLayers(string path, byte[] pdf)
    {
        if (Operations.HasLayers(pdf)) error.WriteLine($"Warning: {Path.GetFileName(path)} {Operations.LayersWarning}");
    }

    private bool _signed;

    private void Finish(string input, string suffix, byte[] pdf, string message)
    {
        var fallback = Path.Combine(Path.GetDirectoryName(input)!, $"{Path.GetFileNameWithoutExtension(input)}-{suffix}.pdf");
        var target = Output(fallback, []);
        Operations.WritePdf(target, pdf);
        output.WriteLine($"{message} -> {target}");
        if (_signed) error.WriteLine("Warning: the original was digitally signed. That signature is not valid in the changed copy.");
    }

    private string Output(string fallback, IEnumerable<string> inputs)
    {
        var target = Path.GetFullPath(_options.GetValueOrDefault("output") ?? fallback);
        if (!target.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) target += ".pdf";
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (inputs.Any(i => i.Equals(target, comparison)))
            throw new PdfToolException($"output '{Path.GetFileName(target)}' is also one of the inputs.");
        if (File.Exists(target) && !_options.ContainsKey("force"))
            throw new PdfToolException($"'{target}' already exists. Use -f to overwrite or -o for a new name.");
        return target;
    }

    private string OneInput(int argumentCount)
    {
        if (_args.Count != argumentCount) throw new UsageException(argumentCount == 1 ? "Give exactly one PDF file." : _args.Count < argumentCount
            ? "Something is missing: this command needs a PDF file and a second value." : "Too many values. Put names with spaces in quotes.");
        return Find(_args[0]);
    }

    private string Find(string name) => TryFind(name)
        ?? throw new PdfToolException($"Could not find '{name}' in {Environment.CurrentDirectory} or {FallbackFolder}");

    private string? TryFind(string name) =>
        (from folder in new[] { Environment.CurrentDirectory, FallbackFolder }
         from file in name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? new[] { name } : [name, name + ".pdf"]
         let path = Path.GetFullPath(file, folder)
         where File.Exists(path)
         select path).FirstOrDefault();

    // ---- Arguments ----

    private void Parse(IEnumerable<string> args)
    {
        (_args, _options, _signed) = ([], [], false);
        var queue = new Queue<string>(args);
        bool onlyValues = false;
        while (queue.TryDequeue(out var arg))
        {
            if (arg == "--" && !onlyValues) { onlyValues = true; continue; }
            if (onlyValues || !arg.StartsWith('-') || arg.Length < 2) { _args.Add(arg); continue; }
            var (name, value) = arg.Split('=', 2) is [var n, var v] ? (n, v) : (arg, null);
            name = name switch { "-o" => "output", "-f" => "force", "-h" => "help", _ => name.StartsWith("--", StringComparison.Ordinal) ? name[2..] : name };
            if (!Known.Contains(name)) throw new UsageException($"'{arg}' is not an option.");
            if (Flags.Contains(name)) _options[name] = "";
            else _options[name] = value ?? (queue.TryDequeue(out var next) ? next : throw new UsageException($"{arg} needs a value."));

            // PowerShell splits an unquoted 360,640 into separate arguments. Put it back together.
            while (name is "at" or "area" && queue.TryPeek(out var more) && double.TryParse(more, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                _options[name] += "," + queue.Dequeue();
        }
    }

    private void Allow(params string[] names)
    {
        if (_options.Keys.FirstOrDefault(k => !names.Contains(k) && !Common.Contains(k)) is { } extra)
            throw new UsageException($"--{extra} doesn't apply to this command.");
    }

    private static List<int> Pages(byte[] pdf, string list)
    {
        using var doc = PdfDoc.Open(pdf);
        return PageRanges.Parse(list, doc.PageCount);
    }

    private static int Page(byte[] pdf, string text) => Pages(pdf, text) is [var page] ? page : throw new UsageException($"'{text}' should be a single page.");

    private static void RequireOnPage(ViewPoint at, PageSize size, string option = "at")
    {
        if (at.X < 0 || at.Y < 0 || at.X >= size.Width || at.Y >= size.Height)
            throw new PdfToolException(FormattableString.Invariant($"--{option} {at.X},{at.Y} is off the page, which is {size.Width:0.#} x {size.Height:0.#} points."));
    }

    private int Integer(string name, int fallback) => !_options.TryGetValue(name, out var text) ? fallback
        : int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int n) ? n : throw new UsageException($"--{name} needs a whole number.");

    private double Number(string name, double fallback) => _options.ContainsKey(name) ? Numbers(name, 1)[0] : fallback;

    private ViewPoint Point(string name) => Numbers(name, 2) is [var x, var y] ? new(x, y) : default;

    private double[] Numbers(string name, int count)
    {
        var parts = _options[name].Split(',');
        var values = parts.Select(p => double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) && double.IsFinite(n) ? n
            : throw new UsageException($"--{name} needs {count} number{(count == 1 ? "" : "s separated by commas, no spaces")}.")).ToArray();
        return values.Length == count ? values : throw new UsageException($"--{name} needs {count} number{(count == 1 ? "" : "s separated by commas, no spaces")}.");
    }

    private T Choice<T>(string name, T fallback) where T : struct, Enum => !_options.TryGetValue(name, out var text) ? fallback
        : Enum.TryParse<T>(text, true, out var value) && Enum.IsDefined(value) ? value
        : throw new UsageException($"--{name} must be one of: {string.Join(", ", Enum.GetNames<T>())}.");

    private static string Count(int pages) => $"{pages} page{(pages == 1 ? "" : "s")}";

    [GeneratedRegex(@"^(.{2,}):([\d,\- ]+|last|all)$", RegexOptions.IgnoreCase)]
    private static partial Regex PagesSuffix();

    [GeneratedRegex(@"^[\d,\- ]+$")]
    private static partial Regex PageList();
}
