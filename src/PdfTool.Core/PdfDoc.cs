using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static PdfTool.Core.Native;

namespace PdfTool.Core;

/// <summary>An open PDF. Thin, safe wrapper over PDFium; page numbers are zero-based.</summary>
public sealed unsafe class PdfDoc : IDisposable
{
    private const int ObjectTypeText = 1, ObjectTypeImage = 3, ObjectTypeShading = 4, ObjectTypeForm = 5;
    private const int AnnotWidget = 20;

    private IntPtr _handle;
    private GCHandle _pin;
    private readonly IntPtr _form;
    private readonly void* _formInfo;
    private bool _addedFonts, _imported;

    private PdfDoc(IntPtr handle, GCHandle pin = default)
    {
        (_handle, _pin) = (handle, pin);
        // FPDF_FORMFILLINFO: version 1, then callbacks for interactive use, all left empty. 1 KB is more than its size.
        _formInfo = NativeMemory.AllocZeroed(1024);
        *(int*)_formInfo = 1;
        _form = FPDFDOC_InitFormFillEnvironment(handle, _formInfo);
        FPDF_RemoveFormFieldHighlight(_form);
    }

    internal IntPtr Handle => _handle != 0 ? _handle : throw new ObjectDisposedException(nameof(PdfDoc));

    public static PdfDoc Create()
    {
        lock (Gate) return new PdfDoc(FPDF_CreateNewDocument());
    }

    public static PdfDoc Open(byte[] pdf)
    {
        lock (Gate)
        {
            var pin = GCHandle.Alloc(pdf, GCHandleType.Pinned);
            var handle = FPDF_LoadMemDocument64((byte*)pin.AddrOfPinnedObject(), (nuint)pdf.Length, null);
            if (handle == 0)
            {
                pin.Free();
                throw new PdfToolException((int)FPDF_GetLastError().Value switch
                {
                    4 => "it is password-protected. Remove the password first, then try again.",
                    5 => "it uses a security method this tool doesn't support.",
                    _ => "it is damaged or not a PDF.",
                });
            }
            var doc = new PdfDoc(handle, pin);
            // Bits 4 (change contents) and 11 (assemble pages) of the PDF permission flags.
            var permissions = (ulong)FPDF_GetDocPermissions(handle).Value;
            if ((permissions & 0x8) == 0 || (permissions & 0x400) == 0)
            {
                doc.Dispose();
                throw new PdfToolException("its author locked it against changes. Ask them for an unlocked copy.");
            }
            if (FPDF_GetPageCount(handle) == 0)
            {
                doc.Dispose();
                throw new PdfToolException("it has no pages.");
            }
            return doc;
        }
    }

    public int PageCount { get { lock (Gate) return FPDF_GetPageCount(Handle); } }

    /// <summary>True when the file carries certificate-based signatures, which any change invalidates.</summary>
    public bool IsDigitallySigned { get { lock (Gate) return FPDF_GetSignatureCount(Handle) > 0; } }

    public PageSize GetPageSize(int page)
    {
        lock (Gate)
        {
            using var p = new Page(this, page);
            return p.Size;
        }
    }

    public byte[] Save()
    {
        lock (Gate)
        {
            using var output = new MemoryStream();
            var state = GCHandle.Alloc(output);
            try
            {
                var writer = new FileWrite { Version = 1, WriteBlock = &WriteBlock, State = GCHandle.ToIntPtr(state) };
                // 2: write a fresh file, so removed content is dropped rather than kept as history.
                // 4: no encryption (only files that allow changes get this far).
                // 8: embed only the letters used. Never do this after an import: it corrupts copied fonts.
                if (FPDF_SaveAsCopy(Handle, &writer, new CULong(_addedFonts && !_imported ? 2u | 4 | 8 : 2u | 4)) == 0)
                    throw new PdfToolException("The PDF could not be saved.");
            }
            finally { state.Free(); }
            return output.ToArray();
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int WriteBlock(FileWrite* writer, void* data, CULong size)
    {
        try
        {
            ((MemoryStream)GCHandle.FromIntPtr(writer->State).Target!).Write(new ReadOnlySpan<byte>(data, (int)size.Value));
            return 1;
        }
        catch { return 0; } // exceptions must not cross into native code
    }

    // ---- Pages ----

    /// <summary>Copies pages from another document into this one, before position <paramref name="at"/>.</summary>
    public void Import(PdfDoc source, IReadOnlyList<int> pages, int at)
    {
        lock (Gate)
        {
            foreach (int page in pages.Distinct()) source.PrepareFormFields(page);
            _imported = true;
            var indexes = pages.ToArray();
            fixed (int* p = indexes)
                if (FPDF_ImportPagesByIndex(Handle, source.Handle, p, new CULong((uint)indexes.Length), at) == 0)
                    throw new PdfToolException("The pages could not be copied.");
            // Copied pages lose their link to the source's form, so turn filled-in fields into plain page content.
            // This has to come after copying: doing it in the source loses fonts that pages share.
            for (int i = 0; i < pages.Count; i++) FlattenFormFields(at + i);
        }
    }

    /// <summary>Moves pages, in the order given, so that the first lands at <paramref name="to"/> in the result.</summary>
    public void MovePages(IReadOnlyList<int> pages, int to)
    {
        lock (Gate)
        {
            var indexes = pages.ToArray();
            fixed (int* p = indexes)
                if (FPDF_MovePages(Handle, p, new CULong((uint)indexes.Length), to) == 0)
                    throw new PdfToolException("The pages could not be moved there.");
        }
    }

    public void DeletePages(IEnumerable<int> pages)
    {
        lock (Gate)
        {
            var list = pages.Distinct().OrderDescending().ToList();
            if (list.Count >= PageCount) throw new PdfToolException("A PDF needs at least one page.");
            foreach (int page in list) FPDFPage_Delete(Handle, page);
        }
    }

    public void RotatePages(IEnumerable<int> pages, int degrees)
    {
        if (degrees % 90 != 0) throw new PdfToolException("Pages can only be rotated by 90, 180 or 270 degrees.");
        lock (Gate)
            foreach (int page in pages.Distinct())
            {
                using var p = new Page(this, page);
                FPDFPage_SetRotation(p.Handle, ((p.Rotation + degrees / 90) % 4 + 4) % 4);
            }
    }

    public void AddBlankPage(double width, double height)
    {
        lock (Gate) FPDF_ClosePage(FPDFPage_New(Handle, PageCount, width, height));
    }

    /// <summary>Some programs save a field's value but not how it looks. This fills in the missing looks.</summary>
    internal void PrepareFormFields(int page)
    {
        lock (Gate)
        {
            using var p = new Page(this, page);
            if (!HasFormFields(p, null)) return;
            FORM_OnAfterLoadPage(p.Handle, _form);
            FORM_OnBeforeClosePage(p.Handle, _form);
        }
    }

    /// <summary>Turns a page's form fields into plain page content.</summary>
    internal void FlattenFormFields(int page)
    {
        lock (Gate)
        {
            using var p = new Page(this, page);
            if (HasFormFields(p, null) && FPDFPage_Flatten(p.Handle, 0) == 0)
                throw new PdfToolException($"The form fields on page {page + 1} could not be converted.");
        }
    }

    internal bool HasFormFields(int page, ViewRect touching)
    {
        lock (Gate)
        {
            using var p = new Page(this, page);
            return HasFormFields(p, touching);
        }
    }

    private static bool HasFormFields(Page p, ViewRect? touching)
    {
        for (int i = 0; i < FPDFPage_GetAnnotCount(p.Handle); i++)
        {
            var annot = FPDFPage_GetAnnot(p.Handle, i);
            RectF r;
            bool found = FPDFAnnot_GetSubtype(annot) == AnnotWidget
                && (touching is not { } area || FPDFAnnot_GetRect(annot, &r) != 0 && p.ToView(r.Left, r.Bottom, r.Right, r.Top).Intersects(area));
            FPDFPage_CloseAnnot(annot);
            if (found) return true;
        }
        return false;
    }

    // ---- Rendering ----

    /// <summary>Draws a page as BGRA pixels, 4 bytes each, top row first.</summary>
    public RenderedPage Render(int page, double scale, bool transparent = false)
    {
        lock (Gate)
        {
            using var p = new Page(this, page);
            int w = Math.Max(1, (int)Math.Round(p.Size.Width * scale)), h = Math.Max(1, (int)Math.Round(p.Size.Height * scale));
            var pixels = new byte[checked(w * h * 4)];
            if (!transparent) pixels.AsSpan().Fill(255);
            fixed (byte* data = pixels)
            {
                var bitmap = FPDFBitmap_CreateEx(w, h, 4, data, w * 4);
                if (bitmap == 0) throw new PdfToolException("The page is too large to draw.");
                FPDF_RenderPageBitmap(bitmap, p.Handle, 0, 0, w, h, 0, 1 /* show annotations and fields */);
                FPDF_FFLDraw(_form, bitmap, p.Handle, 0, 0, w, h, 0, 1);
                FPDFBitmap_Destroy(bitmap);
            }
            return new RenderedPage(w, h, pixels);
        }
    }

    // ---- Drawing ----

    public void DrawText(int page, string text, ViewPoint baseline, TextStyle style) =>
        DrawText(page, text, baseline, FontFile.For(style.Font, style.Bold, style.Italic), style.Size, style.Color);

    internal void DrawText(int page, string text, ViewPoint baseline, FontFile font, double size, Rgb color)
    {
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    ").Split('\n');
        foreach (var line in lines) font.RequireCharacters(line);
        lock (Gate)
        {
            using var p = new Page(this, page);
            IntPtr handle;
            fixed (byte* data = font.Data) handle = FPDFText_LoadFont(Handle, data, (uint)font.Data.Length, 2 /* TrueType */, 1);
            _addedFonts = true;
            if (handle == 0) throw new PdfToolException("The font could not be added to the PDF.");
            for (int i = 0; i < lines.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(lines[i])) continue;
                var obj = FPDFPageObj_CreateTextObj(Handle, handle, (float)size);
                FPDFText_SetText(obj, lines[i]);
                FPDFPageObj_SetFillColor(obj, color.R, color.G, color.B, 255);
                p.InsertUpright(obj, baseline with { Y = baseline.Y + i * font.LineHeight * size });
            }
            FPDFFont_Close(handle);
            p.Commit();
        }
    }

    public void DrawRectangle(int page, ViewRect area, Rgb color)
    {
        lock (Gate)
        {
            using var p = new Page(this, page);
            var path = p.CreatePath([new(area.X, area.Y), new(area.Right, area.Y), new(area.Right, area.Bottom), new(area.X, area.Bottom)]);
            FPDFPath_Close(path);
            FPDFPageObj_SetFillColor(path, color.R, color.G, color.B, 255);
            FPDFPath_SetDrawMode(path, 1, 0);
            FPDFPage_InsertObject(p.Handle, path);
            p.Commit();
        }
    }

    public void DrawStrokes(int page, IEnumerable<IReadOnlyList<ViewPoint>> strokes, double width, Rgb color)
    {
        lock (Gate)
        {
            using var p = new Page(this, page);
            foreach (var stroke in strokes.Where(s => s.Count > 0))
            {
                // A tap has no length, and a zero-length line draws nothing in some viewers.
                var path = p.CreatePath(stroke.Count > 1 ? stroke : [stroke[0], stroke[0] with { X = stroke[0].X + 0.1 }]);
                FPDFPageObj_SetStrokeColor(path, color.R, color.G, color.B, 255);
                FPDFPageObj_SetStrokeWidth(path, (float)width);
                FPDFPageObj_SetLineCap(path, 1);
                FPDFPageObj_SetLineJoin(path, 1);
                FPDFPath_SetDrawMode(path, 0, 1);
                FPDFPage_InsertObject(p.Handle, path);
            }
            p.Commit();
        }
    }

    // ---- Shapes ----

    /// <summary>The shapes this tool drew on a page, bottom one first.</summary>
    public IReadOnlyList<Shape> GetShapes(int page)
    {
        lock (Gate)
        {
            using var p = new Page(this, page);
            var shapes = new List<Shape>();
            for (int i = 0; i < FPDFPage_CountObjects(p.Handle); i++)
                if (TagOf(FPDFPage_GetObject(p.Handle, i)) is { } tag && Shape.FromTag(tag, p.ToView, p.Rotation) is { } shape && shapes.All(s => s.Id != shape.Id))
                    shapes.Add(shape);
            return shapes;
        }
    }

    public void DrawShape(int page, Shape shape)
    {
        lock (Gate)
        {
            using var p = new Page(this, page);
            foreach (var obj in CreateShape(p, shape)) FPDFPage_InsertObject(p.Handle, obj);
            p.Commit();
        }
    }

    /// <summary>Replaces shapes by id, or deletes them where the replacement is null. They keep their place in the stack unless brought to the front.</summary>
    internal void ChangeShapes(int page, IReadOnlyDictionary<string, Shape?> changes, bool toFront)
    {
        lock (Gate)
        {
            using var p = new Page(this, page);
            var done = new HashSet<string>();
            var front = new List<Shape>();
            for (int i = 0; i < FPDFPage_CountObjects(p.Handle);)
            {
                var obj = FPDFPage_GetObject(p.Handle, i);
                if (TagOf(obj)?.Split(';') is not { Length: > 1 } tag || !changes.TryGetValue(tag[1], out var shape))
                {
                    i++;
                    continue;
                }
                FPDFPage_RemoveObject(p.Handle, obj);
                FPDFPageObj_Destroy(obj);
                if (!done.Add(tag[1]) || shape is null) continue;
                if (toFront) { front.Add(shape); continue; }
                foreach (var piece in CreateShape(p, shape)) FPDFPage_InsertObjectAtIndex(p.Handle, piece, (nuint)i++);
            }
            foreach (var piece in front.SelectMany(s => CreateShape(p, s))) FPDFPage_InsertObject(p.Handle, piece);
            p.Commit();
        }
    }

    /// <summary>The page objects that make up a shape, each carrying its tag: the outline, and one for solid parts like arrowheads.</summary>
    private List<IntPtr> CreateShape(Page p, Shape shape)
    {
        var tag = shape.ToTag(p.ToPage, p.Rotation);
        uint alpha = (uint)Math.Round(Math.Clamp(shape.Style.Opacity, 0, 1) * 255);
        var pieces = new List<IntPtr>();
        foreach (var part in shape.Outline().GroupBy(f => f.Solid))
        {
            var path = p.CreateOutline([.. part]);
            var fill = part.Key ? shape.LineColor : shape.FillColor;
            var line = part.Key ? null : shape.LineColor;
            if (fill is { } f) FPDFPageObj_SetFillColor(path, f.R, f.G, f.B, alpha);
            if (line is { } l)
            {
                FPDFPageObj_SetStrokeColor(path, l.R, l.G, l.B, alpha);
                FPDFPageObj_SetStrokeWidth(path, (float)shape.Style.Width);
                var dashes = shape.Style.DashLengths.Select(d => (float)d).ToArray();
                if (shape.Style.Dash == LineDash.Dotted) FPDFPageObj_SetLineCap(path, 1);
                fixed (float* d = dashes)
                    if (dashes.Length > 0) FPDFPageObj_SetDashArray(path, d, (nuint)dashes.Length, 0);
            }
            FPDFPath_SetDrawMode(path, fill is null ? 0 : 1, line is null ? 0 : 1);
            var mark = FPDFPageObj_AddMark(path, Shape.TagName);
            FPDFPageObjMark_SetStringParam(Handle, path, mark, "Data", tag);
            pieces.Add(path);
        }
        return pieces;
    }

    private static string? TagOf(IntPtr obj)
    {
        const int Size = 512;
        var buffer = stackalloc char[Size];
        for (int i = 0; i < FPDFPageObj_CountMarks(obj); i++)
        {
            var mark = FPDFPageObj_GetMark(obj, new CULong((uint)i));
            CULong needed;
            if (FPDFPageObjMark_GetName(mark, buffer, new CULong(Size * 2), &needed) == 0 || needed.Value > Size * 2 || new string(buffer) != Shape.TagName) continue;
            if (FPDFPageObjMark_GetParamStringValue(mark, "Data", buffer, new CULong(Size * 2), &needed) != 0 && needed.Value is > 2 and <= Size * 2) return new string(buffer);
        }
        return null;
    }

    // ---- Reading and removing text ----

    /// <summary>Finds the run of text at a point, stopping at wide gaps so table columns stay separate.</summary>
    public TextLine? FindTextLine(int page, ViewPoint at)
    {
        lock (Gate)
        {
            using var p = new Page(this, page);
            using var text = new TextPage(p);
            var chars = text.Chars;
            int hit = chars.FindIndex(c => !c.IsSpace && c.Box.Inflate(1).Contains(at.X, at.Y));
            if (hit < 0) return null;
            if (!chars[hit].Upright) throw new PdfToolException("Rotated text can't be retyped. Use white-out, then add new text.");

            int first = Extend(-1), last = Extend(+1);
            var run = chars.GetRange(first, last - first + 1);
            var bounds = run.Where(c => !c.IsSpace).Select(c => c.Box).Aggregate((a, b) => a.Union(b));
            var c0 = chars[hit];
            return new TextLine(string.Concat(run.Select(c => c.Text)), bounds, new(run[0].Origin.X, c0.Origin.Y), text.StyleOf(c0), text.IsInvisible(c0));

            int Extend(int step)
            {
                int edge = hit;
                for (int i = hit + step; i >= 0 && i < chars.Count; i += step)
                {
                    var (c, from) = (chars[i], chars[edge]);
                    if (c.Text is "\r" or "\n") break;
                    if (c.IsSpace) continue; // only kept if more text follows
                    double gap = step > 0 ? c.Box.X - from.Box.Right : from.Box.X - c.Box.Right;
                    if (!c.Upright || Math.Abs(c.Origin.Y - from.Origin.Y) > 0.35 * c0Size() || gap > c0Size() || gap < -c0Size()) break;
                    edge = i;
                }
                return edge;
            }
            double c0Size() => Math.Max(4, chars[hit].Size);
        }
    }

    /// <summary>All text whose characters are centered inside the area.</summary>
    public string GetText(int page, ViewRect area)
    {
        lock (Gate)
        {
            using var p = new Page(this, page);
            using var text = new TextPage(p);
            return string.Concat(text.Chars.Where(c => c.IsIn(area)).Select(c => c.Text));
        }
    }

    public string GetText(int page) => GetText(page, new ViewRect(-1e6, -1e6, 2e6, 2e6));

    /// <summary>
    /// Deletes the pieces of text that lie entirely inside the area and returns the new file, or null if there were none
    /// that can be deleted. Pieces that stick out of the area, or sit inside a nested graphic, are left alone.
    /// </summary>
    internal byte[]? WithoutText(int page, ViewRect area)
    {
        lock (Gate)
        {
            var removals = new List<TextRemoval>();
            var texts = new List<IntPtr>();
            using (var p = new Page(this, page))
            {
                using var text = new TextPage(p);
                var drawn = text.Chars.Where(c => c.Object != 0 && !c.IsSpace).ToList();
                var remove = drawn.Where(c => c.IsIn(area)).Select(c => c.Object).ToHashSet();
                remove.ExceptWith(drawn.Where(c => !c.IsIn(area)).Select(c => c.Object));

                for (int i = 0; i < FPDFPage_CountObjects(p.Handle); i++)
                    if (FPDFPage_GetObject(p.Handle, i) is var obj && FPDFPageObj_GetType(obj) == ObjectTypeText) texts.Add(obj);
                for (int i = 0; i < texts.Count; i++)
                    if (remove.Contains(texts[i])) removals.Add(new(i, i + 1 < texts.Count ? Advance(texts[i], texts[i + 1]) : null));
            }
            return removals.Count == 0 ? null : ContentEditor.RemoveText(Save(), page, texts.Count, removals);
        }
    }

    /// <summary>
    /// The distance to the next piece of text, in the units of a TJ command. If the next piece is placed relative to
    /// this one, this keeps it where it was. If it has its own position, the extra movement has no effect.
    /// </summary>
    private static double? Advance(IntPtr text, IntPtr next)
    {
        Matrix a, b;
        float size;
        FPDFPageObj_GetMatrix(text, &a);
        FPDFPageObj_GetMatrix(next, &b);
        FPDFTextObj_GetFontSize(text, &size);
        double length = a.A * a.A + a.B * a.B;
        if (length == 0 || size == 0) return null;
        double units = ((b.E - a.E) * a.A + (b.F - a.F) * a.B) / length / size * -1000;
        return double.IsFinite(units) ? units : null;
    }

    internal bool HasPictureIn(int page, ViewRect area)
    {
        lock (Gate)
        {
            using var p = new Page(this, page);
            for (int i = 0; i < FPDFPage_CountObjects(p.Handle); i++)
            {
                var obj = FPDFPage_GetObject(p.Handle, i);
                float l, b, r, t;
                if (FPDFPageObj_GetType(obj) is ObjectTypeImage or ObjectTypeShading or ObjectTypeForm
                    && FPDFPageObj_GetBounds(obj, &l, &b, &r, &t) != 0 && p.ToView(l, b, r, t).Intersects(area)) return true;
            }
            return false;
        }
    }

    public void Dispose()
    {
        lock (Gate)
        {
            if (_handle != 0)
            {
                FPDFDOC_ExitFormFillEnvironment(_form);
                FPDF_CloseDocument(_handle);
                NativeMemory.Free(_formInfo);
            }
            _handle = 0;
            if (_pin.IsAllocated) _pin.Free();
        }
    }

    // ---- Helpers ----

    /// <summary>A loaded page plus the mapping between what you see (top-left origin, rotated) and PDF coordinates.</summary>
    private sealed class Page : IDisposable
    {
        private readonly RectF _box;
        public IntPtr Handle { get; }
        public int Rotation { get; }
        public PageSize Size { get; }

        public Page(PdfDoc doc, int index)
        {
            Handle = FPDF_LoadPage(doc.Handle, index);
            if (Handle == 0) throw new PdfToolException($"Page {index + 1} could not be read.");
            Rotation = FPDFPage_GetRotation(Handle);
            Size = new(FPDF_GetPageWidthF(Handle), FPDF_GetPageHeightF(Handle));
            RectF box;
            FPDF_GetPageBoundingBox(Handle, &box);
            _box = box;
        }

        public (double X, double Y) ToPage(ViewPoint v) => Rotation switch
        {
            1 => (_box.Left + v.Y, _box.Bottom + v.X),
            2 => (_box.Right - v.X, _box.Bottom + v.Y),
            3 => (_box.Right - v.Y, _box.Top - v.X),
            _ => (_box.Left + v.X, _box.Top - v.Y),
        };

        public ViewPoint ToView(double x, double y) => Rotation switch
        {
            1 => new(y - _box.Bottom, x - _box.Left),
            2 => new(_box.Right - x, y - _box.Bottom),
            3 => new(_box.Top - y, _box.Right - x),
            _ => new(x - _box.Left, _box.Top - y),
        };

        public ViewRect ToView(double left, double bottom, double right, double top) =>
            ViewRect.Between(ToView(left, bottom), ToView(right, top));

        /// <summary>Turns a direction in PDF space into one on screen (Y down).</summary>
        public (double X, double Y) DirectionToView(double x, double y)
        {
            var (a, b) = (ToView(0, 0), ToView(x, y));
            return (b.X - a.X, b.Y - a.Y);
        }

        public void InsertUpright(IntPtr obj, ViewPoint at)
        {
            var (x, y) = ToPage(at);
            var (a, b) = Rotation switch { 1 => (0, 1), 2 => (-1, 0), 3 => (0, -1), _ => (1, 0) };
            FPDFPageObj_Transform(obj, a, b, -b, a, x, y);
            FPDFPage_InsertObject(Handle, obj);
        }

        public IntPtr CreatePath(IReadOnlyList<ViewPoint> points)
        {
            var (x, y) = ToPage(points[0]);
            var path = FPDFPageObj_CreateNewPath((float)x, (float)y);
            foreach (var point in points.Skip(1))
            {
                (x, y) = ToPage(point);
                FPDFPath_LineTo(path, (float)x, (float)y);
            }
            return path;
        }

        public IntPtr CreateOutline(IReadOnlyList<Figure> figures)
        {
            var (x, y) = ToPage(figures[0].Start);
            var path = FPDFPageObj_CreateNewPath((float)x, (float)y);
            foreach (var figure in figures)
            {
                (x, y) = ToPage(figure.Start);
                if (!ReferenceEquals(figure, figures[0])) FPDFPath_MoveTo(path, (float)x, (float)y);
                var points = figure.Points.Select(ToPage).Select(q => (X: (float)q.X, Y: (float)q.Y)).ToList();
                if (figure.Curved)
                    for (int i = 0; i + 2 < points.Count; i += 3)
                        FPDFPath_BezierTo(path, points[i].X, points[i].Y, points[i + 1].X, points[i + 1].Y, points[i + 2].X, points[i + 2].Y);
                else
                    foreach (var point in points) FPDFPath_LineTo(path, point.X, point.Y);
                if (figure.Closed) FPDFPath_Close(path);
            }
            return path;
        }

        public void Commit()
        {
            if (FPDFPage_GenerateContent(Handle) == 0) throw new PdfToolException("The page could not be updated.");
        }

        public void Dispose() => FPDF_ClosePage(Handle);
    }

    private sealed record Char(int Index, string Text, ViewRect Box, ViewPoint Origin, double Size, bool Upright, IntPtr Object)
    {
        public bool IsSpace => string.IsNullOrWhiteSpace(Text) || Text == "\0";
        public bool IsIn(ViewRect area) => area.Contains(Box.X + Box.Width / 2, Box.Y + Box.Height / 2);
    }

    private sealed class TextPage : IDisposable
    {
        private readonly IntPtr _handle;
        public List<Char> Chars { get; } = [];

        public TextPage(Page page)
        {
            _handle = FPDFText_LoadPage(page.Handle);
            if (_handle == 0) throw new PdfToolException("The text on this page could not be read.");
            int count = FPDFText_CountChars(_handle);
            for (int i = 0; i < count; i++)
            {
                uint code = FPDFText_GetUnicode(_handle, i);
                bool generated = FPDFText_IsGenerated(_handle, i) == 1;
                RectF box;
                double x, y;
                Matrix m;
                FPDFText_GetLooseCharBox(_handle, i, &box);
                FPDFText_GetCharOrigin(_handle, i, &x, &y);
                if (FPDFText_GetMatrix(_handle, i, &m) == 0) m = new Matrix { A = 1, D = 1 };
                var (dx, dy) = page.DirectionToView(m.A, m.B);
                Chars.Add(new Char(i, code <= 0xFFFF ? ((char)code).ToString() : char.ConvertFromUtf32((int)Math.Min(code, 0x10FFFF)),
                    page.ToView(box.Left, box.Bottom, box.Right, box.Top), page.ToView(x, y),
                    FPDFText_GetFontSize(_handle, i) * Math.Sqrt(m.C * m.C + m.D * m.D),
                    dx > 0 && Math.Abs(dy) < 0.05 * dx,
                    generated ? 0 : FPDFText_GetTextObject(_handle, i)));
            }
        }

        public bool IsInvisible(Char c) => c.Object != 0 && FPDFTextObj_GetTextRenderMode(c.Object) == 3;

        public TextStyle StyleOf(Char c)
        {
            uint r = 0, g = 0, b = 0, a;
            FPDFText_GetFillColor(_handle, c.Index, &r, &g, &b, &a);
            var buffer = stackalloc byte[256];
            int flags = 0;
            FPDFText_GetFontInfo(_handle, c.Index, buffer, new CULong(255), &flags);
            var name = Marshal.PtrToStringUTF8((IntPtr)buffer) ?? "";

            bool Has(params string[] words) => words.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));
            var font = Has("Courier", "Mono", "Consolas") || (flags & 1) != 0 ? TextFont.Mono
                : Has("Sans", "Arial", "Helvetica", "Calibri", "Segoe") ? TextFont.Sans
                : Has("Times", "Serif", "Georgia", "Garamond", "Cambria", "Roman", "Palatino") || (flags & 2) != 0 ? TextFont.Serif
                : TextFont.Sans;
            return new TextStyle(font, Math.Round(c.Size, 1), new Rgb((byte)r, (byte)g, (byte)b),
                Has("Bold", "Black", "Heavy") || FPDFText_GetFontWeight(_handle, c.Index) >= 600,
                Has("Italic", "Oblique") || (flags & 64) != 0);
        }

        public void Dispose() => FPDFText_ClosePage(_handle);
    }
}

public sealed record RenderedPage(int Width, int Height, byte[] Pixels)
{
    public Rgb At(int x, int y)
    {
        int i = (y * Width + x) * 4;
        return new(Pixels[i + 2], Pixels[i + 1], Pixels[i]);
    }
}
