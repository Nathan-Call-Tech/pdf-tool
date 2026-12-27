using System.Runtime.InteropServices;

namespace PdfTool.Core;

/// <summary>The small part of PDFium's C API this tool uses. PDFium is not thread-safe: hold <see cref="Gate"/>.</summary>
internal static unsafe class Native
{
    private const string Lib = "pdfium";

    public static readonly Lock Gate = new();

    static Native() => FPDF_InitLibrary();

    [StructLayout(LayoutKind.Sequential)]
    public struct RectF { public float Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct Matrix { public float A, B, C, D, E, F; }

    [StructLayout(LayoutKind.Sequential)]
    public struct FileWrite
    {
        public int Version;
        public delegate* unmanaged[Cdecl]<FileWrite*, void*, CULong, int> WriteBlock;
        public IntPtr State;
    }

    // Documents
    [DllImport(Lib)] public static extern void FPDF_InitLibrary();
    [DllImport(Lib)] public static extern CULong FPDF_GetLastError();
    [DllImport(Lib)] public static extern IntPtr FPDF_LoadMemDocument64(byte* data, nuint size, byte* password);
    [DllImport(Lib)] public static extern IntPtr FPDF_CreateNewDocument();
    [DllImport(Lib)] public static extern void FPDF_CloseDocument(IntPtr doc);
    [DllImport(Lib)] public static extern int FPDF_GetPageCount(IntPtr doc);
    [DllImport(Lib)] public static extern CULong FPDF_GetDocPermissions(IntPtr doc);
    [DllImport(Lib)] public static extern int FPDF_GetSignatureCount(IntPtr doc);
    [DllImport(Lib)] public static extern int FPDF_SaveAsCopy(IntPtr doc, FileWrite* writer, CULong flags);
    [DllImport(Lib)] public static extern int FPDF_ImportPagesByIndex(IntPtr dest, IntPtr src, int* indices, CULong count, int at);
    [DllImport(Lib)] public static extern int FPDF_MovePages(IntPtr doc, int* indices, CULong count, int dest);

    // Form fields. Without this module PDFium doesn't draw them.
    [DllImport(Lib)] public static extern IntPtr FPDFDOC_InitFormFillEnvironment(IntPtr doc, void* info);
    [DllImport(Lib)] public static extern void FPDFDOC_ExitFormFillEnvironment(IntPtr form);
    [DllImport(Lib)] public static extern void FORM_OnAfterLoadPage(IntPtr page, IntPtr form);
    [DllImport(Lib)] public static extern void FORM_OnBeforeClosePage(IntPtr page, IntPtr form);
    [DllImport(Lib)] public static extern void FPDF_RemoveFormFieldHighlight(IntPtr form);
    [DllImport(Lib)] public static extern void FPDF_FFLDraw(IntPtr form, IntPtr bitmap, IntPtr page, int x, int y, int w, int h, int rotate, int flags);
    [DllImport(Lib)] public static extern int FPDFAnnot_GetRect(IntPtr annot, RectF* rect);

    // Pages
    [DllImport(Lib)] public static extern IntPtr FPDF_LoadPage(IntPtr doc, int index);
    [DllImport(Lib)] public static extern void FPDF_ClosePage(IntPtr page);
    [DllImport(Lib)] public static extern IntPtr FPDFPage_New(IntPtr doc, int index, double width, double height);
    [DllImport(Lib)] public static extern void FPDFPage_Delete(IntPtr doc, int index);
    [DllImport(Lib)] public static extern float FPDF_GetPageWidthF(IntPtr page);
    [DllImport(Lib)] public static extern float FPDF_GetPageHeightF(IntPtr page);
    [DllImport(Lib)] public static extern int FPDF_GetPageBoundingBox(IntPtr page, RectF* rect);
    [DllImport(Lib)] public static extern int FPDFPage_GetRotation(IntPtr page);
    [DllImport(Lib)] public static extern void FPDFPage_SetRotation(IntPtr page, int rotate);
    [DllImport(Lib)] public static extern int FPDFPage_GenerateContent(IntPtr page);
    [DllImport(Lib)] public static extern int FPDFPage_Flatten(IntPtr page, int flag);
    [DllImport(Lib)] public static extern int FPDFPage_GetAnnotCount(IntPtr page);
    [DllImport(Lib)] public static extern IntPtr FPDFPage_GetAnnot(IntPtr page, int index);
    [DllImport(Lib)] public static extern int FPDFAnnot_GetSubtype(IntPtr annot);
    [DllImport(Lib)] public static extern void FPDFPage_CloseAnnot(IntPtr annot);

    // Rendering
    [DllImport(Lib)] public static extern IntPtr FPDFBitmap_CreateEx(int w, int h, int format, void* scan0, int stride);
    [DllImport(Lib)] public static extern void FPDFBitmap_Destroy(IntPtr bitmap);
    [DllImport(Lib)] public static extern void FPDF_RenderPageBitmap(IntPtr bitmap, IntPtr page, int x, int y, int w, int h, int rotate, int flags);

    // Page objects
    [DllImport(Lib)] public static extern int FPDFPage_CountObjects(IntPtr page);
    [DllImport(Lib)] public static extern IntPtr FPDFPage_GetObject(IntPtr page, int index);
    [DllImport(Lib)] public static extern void FPDFPage_InsertObject(IntPtr page, IntPtr obj);
    [DllImport(Lib)] public static extern int FPDFPageObj_GetType(IntPtr obj);
    [DllImport(Lib)] public static extern int FPDFPageObj_GetBounds(IntPtr obj, float* left, float* bottom, float* right, float* top);
    [DllImport(Lib)] public static extern void FPDFPageObj_Transform(IntPtr obj, double a, double b, double c, double d, double e, double f);
    [DllImport(Lib)] public static extern int FPDFPageObj_SetFillColor(IntPtr obj, uint r, uint g, uint b, uint a);
    [DllImport(Lib)] public static extern int FPDFPageObj_SetStrokeColor(IntPtr obj, uint r, uint g, uint b, uint a);
    [DllImport(Lib)] public static extern int FPDFPageObj_SetStrokeWidth(IntPtr obj, float width);
    [DllImport(Lib)] public static extern int FPDFPageObj_SetLineCap(IntPtr obj, int cap);
    [DllImport(Lib)] public static extern int FPDFPageObj_SetLineJoin(IntPtr obj, int join);
    [DllImport(Lib)] public static extern IntPtr FPDFPageObj_CreateNewPath(float x, float y);
    [DllImport(Lib)] public static extern int FPDFPath_LineTo(IntPtr path, float x, float y);
    [DllImport(Lib)] public static extern int FPDFPath_MoveTo(IntPtr path, float x, float y);
    [DllImport(Lib)] public static extern int FPDFPath_BezierTo(IntPtr path, float x1, float y1, float x2, float y2, float x3, float y3);
    [DllImport(Lib)] public static extern int FPDFPath_Close(IntPtr path);
    [DllImport(Lib)] public static extern int FPDFPath_SetDrawMode(IntPtr path, int fillMode, int stroke);

    [DllImport(Lib)] public static extern int FPDFPageObj_SetDashArray(IntPtr obj, float* dashes, nuint count, float phase);
    [DllImport(Lib)] public static extern int FPDFPage_InsertObjectAtIndex(IntPtr page, IntPtr obj, nuint index);
    [DllImport(Lib)] public static extern int FPDFPage_RemoveObject(IntPtr page, IntPtr obj);
    [DllImport(Lib)] public static extern void FPDFPageObj_Destroy(IntPtr obj);
    [DllImport(Lib)] public static extern int FPDFPageObj_CountMarks(IntPtr obj);
    [DllImport(Lib)] public static extern IntPtr FPDFPageObj_GetMark(IntPtr obj, CULong index);
    [DllImport(Lib)] public static extern IntPtr FPDFPageObj_AddMark(IntPtr obj, [MarshalAs(UnmanagedType.LPStr)] string name);
    [DllImport(Lib)] public static extern int FPDFPageObjMark_SetStringParam(IntPtr doc, IntPtr obj, IntPtr mark, [MarshalAs(UnmanagedType.LPStr)] string key, [MarshalAs(UnmanagedType.LPStr)] string value);
    [DllImport(Lib)] public static extern int FPDFPageObjMark_GetName(IntPtr mark, char* buffer, CULong bytes, CULong* needed);
    [DllImport(Lib)] public static extern int FPDFPageObjMark_GetParamStringValue(IntPtr mark, [MarshalAs(UnmanagedType.LPStr)] string key, char* buffer, CULong bytes, CULong* needed);

    // Text
    [DllImport(Lib)] public static extern IntPtr FPDFText_LoadFont(IntPtr doc, byte* data, uint size, int type, int cid);
    [DllImport(Lib)] public static extern void FPDFFont_Close(IntPtr font);
    [DllImport(Lib)] public static extern IntPtr FPDFPageObj_CreateTextObj(IntPtr doc, IntPtr font, float size);
    [DllImport(Lib, CharSet = CharSet.Unicode)] public static extern int FPDFText_SetText(IntPtr obj, [MarshalAs(UnmanagedType.LPWStr)] string text);
    [DllImport(Lib)] public static extern int FPDFPageObj_GetMatrix(IntPtr obj, Matrix* matrix);
    [DllImport(Lib)] public static extern int FPDFTextObj_GetFontSize(IntPtr obj, float* size);
    [DllImport(Lib)] public static extern int FPDFTextObj_GetTextRenderMode(IntPtr obj);
    [DllImport(Lib)] public static extern IntPtr FPDFText_LoadPage(IntPtr page);
    [DllImport(Lib)] public static extern void FPDFText_ClosePage(IntPtr textPage);
    [DllImport(Lib)] public static extern int FPDFText_CountChars(IntPtr textPage);
    [DllImport(Lib)] public static extern uint FPDFText_GetUnicode(IntPtr textPage, int index);
    [DllImport(Lib)] public static extern int FPDFText_IsGenerated(IntPtr textPage, int index);
    [DllImport(Lib)] public static extern IntPtr FPDFText_GetTextObject(IntPtr textPage, int index);
    [DllImport(Lib)] public static extern double FPDFText_GetFontSize(IntPtr textPage, int index);
    [DllImport(Lib)] public static extern CULong FPDFText_GetFontInfo(IntPtr textPage, int index, byte* buffer, CULong length, int* flags);
    [DllImport(Lib)] public static extern int FPDFText_GetFontWeight(IntPtr textPage, int index);
    [DllImport(Lib)] public static extern int FPDFText_GetFillColor(IntPtr textPage, int index, uint* r, uint* g, uint* b, uint* a);
    [DllImport(Lib)] public static extern int FPDFText_GetLooseCharBox(IntPtr textPage, int index, RectF* rect);
    [DllImport(Lib)] public static extern int FPDFText_GetCharOrigin(IntPtr textPage, int index, double* x, double* y);
    [DllImport(Lib)] public static extern int FPDFText_GetMatrix(IntPtr textPage, int index, Matrix* matrix);
}
