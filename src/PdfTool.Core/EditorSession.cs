namespace PdfTool.Core;

/// <summary>
/// One open document with undo and redo. After every change the saved bytes are reopened, so what the window
/// shows is always what will be in the file. Each page has an id that changes when its look changes.
/// </summary>
public sealed class EditorSession : IDisposable
{
    private sealed record Snapshot(byte[] Pdf, IReadOnlyList<Guid> Pages);

    private const long UndoMemoryLimit = 512L * 1024 * 1024;

    private readonly List<Snapshot> _undo = [];
    private readonly List<Snapshot> _redo = [];
    private Snapshot _current;
    private byte[]? _saved;

    public PdfDoc Doc { get; private set; }
    public string? FilePath { get; private set; }
    public byte[] Pdf => _current.Pdf;
    public IReadOnlyList<Guid> Pages => _current.Pages;
    public bool IsModified => !ReferenceEquals(_current.Pdf, _saved);
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    /// <summary>True if the file was digitally signed when opened. Any edit breaks that signature.</summary>
    public bool WasDigitallySigned { get; }

    private EditorSession(string? path, byte[] pdf)
    {
        FilePath = path;
        Doc = PdfDoc.Open(pdf);
        WasDigitallySigned = Doc.IsDigitallySigned;
        _current = new(pdf, NewIds(Doc.PageCount));
        _saved = path is null ? null : pdf;
    }

    public static EditorSession Open(string path) => new(Path.GetFullPath(path), Operations.ReadPdf(path));

    /// <summary>A new, unsaved document made of all the files' pages.</summary>
    public static EditorSession Combine(IEnumerable<string> paths) => new(null, Operations.Merge(paths.Select(p =>
    {
        var pdf = Operations.ReadPdf(p);
        using var doc = PdfDoc.Open(pdf);
        return (pdf, (IReadOnlyList<int>)Enumerable.Range(0, doc.PageCount).ToList());
    })));

    public void Save(string path)
    {
        Operations.WritePdf(path, Pdf);
        FilePath = Path.GetFullPath(path);
        _saved = Pdf;
    }

    // ---- Page changes ----

    /// <summary>Moves pages so they sit before the page now at <paramref name="before"/> (or at the end). Returns their new position.</summary>
    public int MovePages(IReadOnlyCollection<int> pages, int before)
    {
        var moving = pages.Distinct().Order().ToList();
        int to = before - moving.Count(p => p < before);
        var ids = Pages.Where((_, i) => !moving.Contains(i)).ToList();
        ids.InsertRange(to, moving.Select(i => Pages[i]));
        if (!ids.SequenceEqual(Pages)) Apply(Operations.Change(Pdf, d => d.MovePages(moving, to)), ids);
        return to;
    }

    public void DeletePages(IReadOnlyCollection<int> pages) =>
        Apply(Operations.Change(Pdf, d => d.DeletePages(pages)), Pages.Where((_, i) => !pages.Contains(i)).ToList());

    public void RotatePages(IReadOnlyCollection<int> pages, int degrees) =>
        Apply(Operations.Change(Pdf, d => d.RotatePages(pages, degrees)), Pages.Select((id, i) => pages.Contains(i) ? Guid.NewGuid() : id).ToList());

    /// <summary>Inserts every page of the given files, in order, before <paramref name="at"/>. Returns how many pages were added.</summary>
    public int InsertFiles(IEnumerable<string> paths, int at)
    {
        var files = paths.Select(Operations.ReadPdf).ToList();
        int added = 0;
        var pdf = Operations.Change(Pdf, d =>
        {
            foreach (var file in files)
            {
                using var source = PdfDoc.Open(file);
                d.Import(source, Enumerable.Range(0, source.PageCount).ToList(), at + added);
                added += source.PageCount;
            }
        });
        Apply(pdf, [.. Pages.Take(at), .. NewIds(added), .. Pages.Skip(at)]);
        return added;
    }

    // ---- Content changes ----

    public void AddText(int page, string text, ViewPoint topLeft, TextStyle style) =>
        ApplyToPage(page, Operations.AddText(Pdf, page, text, topLeft, style));

    public EditResult WhiteOut(int page, ViewRect area) => ApplyToPage(page, Operations.WhiteOut(Pdf, page, area));

    public EditResult Retype(int page, TextLine line, string text, TextStyle style) =>
        ApplyToPage(page, Operations.Retype(Pdf, page, line, text, style));

    public void Sign(int page, SignatureStamp stamp, ViewPoint topLeft, double width, DateTimeOffset time) =>
        ApplyToPage(page, Operations.Sign(Pdf, page, stamp, topLeft, width, time));

    public void AddShape(int page, Shape shape) => ApplyToPage(page, Operations.AddShape(Pdf, page, shape));

    /// <summary>Several at once, as one step to undo.</summary>
    public void AddShapes(int page, IEnumerable<Shape> shapes) => ApplyToPage(page, shapes.Aggregate(Pdf, (pdf, shape) => Operations.AddShape(pdf, page, shape)));

    /// <summary>Changes shapes on a page, matched by id. A null deletes the shape.</summary>
    public void ChangeShapes(int page, IReadOnlyDictionary<string, Shape?> changes, bool toFront = false) =>
        ApplyToPage(page, Operations.ChangeShapes(Pdf, page, changes, toFront));

    private EditResult ApplyToPage(int page, EditResult result)
    {
        ApplyToPage(page, result.Pdf);
        return result;
    }

    private void ApplyToPage(int page, byte[] pdf) => Apply(pdf, Pages.Select((id, i) => i == page ? Guid.NewGuid() : id).ToList());

    // ---- History ----

    private void Apply(byte[] pdf, IReadOnlyList<Guid> pages)
    {
        var previous = _current;
        Show(new(pdf, pages));
        _undo.Add(previous);
        _redo.Clear();
        while (_undo.Count > 1 && _undo.Sum(s => s.Pdf.LongLength) > UndoMemoryLimit) _undo.RemoveAt(0);
    }

    public void Undo() => Step(_undo, _redo);
    public void Redo() => Step(_redo, _undo);

    private void Step(List<Snapshot> from, List<Snapshot> to)
    {
        if (from.Count == 0) return;
        var next = from[^1];
        var previous = _current;
        Show(next);
        from.RemoveAt(from.Count - 1);
        to.Add(previous);
    }

    private void Show(Snapshot snapshot)
    {
        var doc = PdfDoc.Open(snapshot.Pdf);
        Doc.Dispose();
        Doc = doc;
        _current = snapshot;
    }

    private static List<Guid> NewIds(int count) => Enumerable.Range(0, count).Select(_ => Guid.NewGuid()).ToList();

    public void Dispose() => Doc.Dispose();
}
