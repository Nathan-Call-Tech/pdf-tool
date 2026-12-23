using System.Globalization;
using System.IO.Compression;
using System.Text;
using PdfTool.Core;

namespace PdfTool.Tests;

/// <summary>PDFs built in memory, so no real documents live in the repo.</summary>
internal static class Samples
{
    /// <summary>One blank page, needs the password "secret" to open.</summary>
    public static readonly byte[] Locked = Convert.FromBase64String("JVBERi0xLjcKJb/3ov4KMSAwIG9iago8PCAvRXh0ZW5zaW9ucyA8PCAvQURCRSA8PCAvQmFzZVZlcnNpb24gLzEuNyAvRXh0ZW5zaW9uTGV2ZWwgOCA+PiA+PiAvUGFnZXMgMiAwIFIgL1R5cGUgL0NhdGFsb2cgPj4KZW5kb2JqCjIgMCBvYmoKPDwgL0NvdW50IDEgL0tpZHMgWyAzIDAgUiBdIC9UeXBlIC9QYWdlcyA+PgplbmRvYmoKMyAwIG9iago8PCAvTWVkaWFCb3ggWyAwIDAgMjAwIDMwMCBdIC9QYXJlbnQgMiAwIFIgL1R5cGUgL1BhZ2UgPj4KZW5kb2JqCjQgMCBvYmoKPDwgL0NGIDw8IC9TdGRDRiA8PCAvQXV0aEV2ZW50IC9Eb2NPcGVuIC9DRk0gL0FFU1YzIC9MZW5ndGggMzIgPj4gPj4gL0ZpbHRlciAvU3RhbmRhcmQgL0xlbmd0aCAyNTYgL08gPGM3N2NlYzEwM2U0YTcyYjRkZDUzMDIzYmI4NDRjZDQxMWJhMTRiYjZlMmI0NjAwMTlkYjU3NzlhMzc0YTNkYzI5N2QwNGRjN2E1MjM5MTRjZDE2NWMxMDU5MTk2NmFjND4gL09FIDxmZjU5OGJlZjUyNmRkODhkN2M4ZTdlNTliMmY1ZGRiZTZlMDc1NjA2NGI5OGFjZGI4MDc2ZWUzZjQ0ZjlkNzlkPiAvUCAtNCAvUGVybXMgPDEwN2FmZjU0ZTlhMmJiZWExNDJjOTQwYTQ2OTBmMWU0PiAvUiA2IC9TdG1GIC9TdGRDRiAvU3RyRiAvU3RkQ0YgL1UgPGE3NDY2YmM5NmM0Nzg0NzI4NTUwM2NlZWQxZjJkM2EzM2JkY2Q4YmNjY2Q5MjA5YmQzNjJmY2E2OWJmNzBjN2Q5MjJkZmFkNmJkNmIxMjFmY2I1NmUxYjU2ODNhNDk5Zj4gL1VFIDxjNTIzNzQ5MGU4YjU4YWQxZmRhZDhlODAyZmUyNDBkODk2OWZmZDEzNzMyZDgwZThmNTQ4MWM1NzA4MDlkMjVhPiAvViA1ID4+CmVuZG9iagp4cmVmCjAgNQowMDAwMDAwMDAwIDY1NTM1IGYgCjAwMDAwMDAwMTUgMDAwMDAgbiAKMDAwMDAwMDEzMCAwMDAwMCBuIAowMDAwMDAwMTg5IDAwMDAwIG4gCjAwMDAwMDAyNjIgMDAwMDAgbiAKdHJhaWxlciA8PCAvUm9vdCAxIDAgUiAvU2l6ZSA1IC9JRCBbPDEwNDI1OTM5MmMyZDVmNWQ4NTgzYjk1YmM3MDMzZDcxPjwxMDQyNTkzOTJjMmQ1ZjVkODU4M2I5NWJjNzAzM2Q3MT5dIC9FbmNyeXB0IDQgMCBSID4+CnN0YXJ0eHJlZgo4MDkKJSVFT0YK");
    /// <summary>Opens without a password, but its owner disallowed changes.</summary>
    public static readonly byte[] Restricted = Convert.FromBase64String("JVBERi0xLjcKJb/3ov4KMSAwIG9iago8PCAvRXh0ZW5zaW9ucyA8PCAvQURCRSA8PCAvQmFzZVZlcnNpb24gLzEuNyAvRXh0ZW5zaW9uTGV2ZWwgOCA+PiA+PiAvUGFnZXMgMiAwIFIgL1R5cGUgL0NhdGFsb2cgPj4KZW5kb2JqCjIgMCBvYmoKPDwgL0NvdW50IDEgL0tpZHMgWyAzIDAgUiBdIC9UeXBlIC9QYWdlcyA+PgplbmRvYmoKMyAwIG9iago8PCAvTWVkaWFCb3ggWyAwIDAgMjAwIDMwMCBdIC9QYXJlbnQgMiAwIFIgL1R5cGUgL1BhZ2UgPj4KZW5kb2JqCjQgMCBvYmoKPDwgL0NGIDw8IC9TdGRDRiA8PCAvQXV0aEV2ZW50IC9Eb2NPcGVuIC9DRk0gL0FFU1YzIC9MZW5ndGggMzIgPj4gPj4gL0ZpbHRlciAvU3RhbmRhcmQgL0xlbmd0aCAyNTYgL08gPGIyOGVhN2NhNjIwZTY3OGM1YzFkZjMwYTI2OGQ0YWYzMDczODAwZDhlYjBlNTUwNDhiNDRlZTkwNjRkMjJhNTJhOGFlNmViZWJkMjgxOGJlZTZkZmU0MTBkODY2NjlhND4gL09FIDw4ODBjNGUxZDEwZjE5ZTVlYTBiZjFiNjEzYmIyZTUxNDBlNDExMjg5ZWI0YmRhNTRjMDE5OTlkNTdmMTQ2YTAwPiAvUCAtMTMyNCAvUGVybXMgPDU5ZTJkNzUyYWMyZjg5YWQ0MGFiYWQ5MGQwZjIyOGIzPiAvUiA2IC9TdG1GIC9TdGRDRiAvU3RyRiAvU3RkQ0YgL1UgPGM1YmJjODBmZTQ2NDUxZWI5NTYyNWJlYjYwMTJhNDBiN2UwMTM3NDliYTUzNTZkODExMjhiNTYxZTFmZGQyY2U2NmZkMDg0Y2M3YTgxNDIwOTQyMDdlNjI5ZDJiMjFhYz4gL1VFIDwwMjNlMjczMGIxZTY2OTc0NDNjNTQ3ZTk0MmJkNDc1NjU5MDYzNGJmOGUzYTRmZjZkN2U0YjUwOGVjOGFkMDg4PiAvViA1ID4+CmVuZG9iagp4cmVmCjAgNQowMDAwMDAwMDAwIDY1NTM1IGYgCjAwMDAwMDAwMTUgMDAwMDAgbiAKMDAwMDAwMDEzMCAwMDAwMCBuIAowMDAwMDAwMTg5IDAwMDAwIG4gCjAwMDAwMDAyNjIgMDAwMDAgbiAKdHJhaWxlciA8PCAvUm9vdCAxIDAgUiAvU2l6ZSA1IC9JRCBbPDMzODhiMTYwMjkwNjJlODRlZTc1Y2ZmMTljNGRkMWRhPjwzMzg4YjE2MDI5MDYyZTg0ZWU3NWNmZjE5YzRkZDFkYT5dIC9FbmNyeXB0IDQgMCBSID4+CnN0YXJ0eHJlZgo4MTIKJSVFT0YK");

    public static byte[] Blank(int pages, double width = 200, double height = 300)
    {
        using var doc = PdfDoc.Create();
        for (int i = 0; i < pages; i++) doc.AddBlankPage(width, height);
        return doc.Save();
    }

    /// <summary>Letter pages reading "Page 1", "Page 2" and so on.</summary>
    public static byte[] Numbered(int pages)
    {
        using var doc = PdfDoc.Create();
        for (int i = 0; i < pages; i++)
        {
            doc.AddBlankPage(612, 792);
            doc.DrawText(i, $"Page {i + 1}", new(72, 100), new TextStyle(TextFont.Sans, 24, Rgb.Black));
        }
        return doc.Save();
    }

    /// <summary>A one-page PDF from raw content, the way other programs write them. F1 is Helvetica, F2 Times-Bold.</summary>
    public static byte[] Raw(string content, string pageExtras = "", string resources = "", string box = "0 0 612 792", params string[] moreObjects)
    {
        string[] objects =
        [
            "<</Type/Catalog/Pages 2 0 R>>",
            "<</Type/Pages/Kids[3 0 R]/Count 1>>",
            $"<</Type/Page/Parent 2 0 R/MediaBox[{box}]/Contents 4 0 R/Resources<</Font<</F1 5 0 R/F2 6 0 R>>{resources}>>{pageExtras}>>",
            Stream("", content),
            "<</Type/Font/Subtype/Type1/BaseFont/Helvetica/Encoding/WinAnsiEncoding>>",
            "<</Type/Font/Subtype/Type1/BaseFont/Times-Bold/Encoding/WinAnsiEncoding>>",
            .. moreObjects, // numbered from 7
        ];
        var pdf = new StringBuilder("%PDF-1.7\n");
        var offsets = new List<int>();
        for (int i = 0; i < objects.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        int xref = pdf.Length;
        pdf.Append(CultureInfo.InvariantCulture, $"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (int o in offsets) pdf.Append(CultureInfo.InvariantCulture, $"{o:D10} 00000 n \n");
        pdf.Append(CultureInfo.InvariantCulture, $"trailer\n<</Size {objects.Length + 1}/Root 1 0 R>>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(pdf.ToString());
    }

    public static string Stream(string dictionary, string content) => $"<<{dictionary}/Length {content.Length}>>\nstream\n{content}\nendstream";

    /// <summary>The whole file with every stream decompressed, to prove that something is or isn't in there.</summary>
    public static string Everything(byte[] pdf)
    {
        var raw = Encoding.Latin1.GetString(pdf);
        var all = new StringBuilder(raw);
        for (int at = 0; (at = raw.IndexOf("stream", at, StringComparison.Ordinal)) >= 0; at += 6)
        {
            if (at >= 3 && raw.AsSpan(at - 3, 3).SequenceEqual("end")) continue;
            int start = at + 6 + (raw[at + 6] == '\r' ? 2 : 1);
            try
            {
                using var unzip = new ZLibStream(new MemoryStream(pdf, start, pdf.Length - start), CompressionMode.Decompress);
                using var text = new StreamReader(unzip, Encoding.Latin1);
                all.Append(text.ReadToEnd());
            }
            catch (InvalidDataException) { } // not compressed
        }
        return all.ToString();
    }

    public static string Text(byte[] pdf, int page = 0)
    {
        using var doc = PdfDoc.Open(pdf);
        return doc.GetText(page).Trim();
    }

    public static List<string> Texts(byte[] pdf)
    {
        using var doc = PdfDoc.Open(pdf);
        return Enumerable.Range(0, doc.PageCount).Select(i => doc.GetText(i).Trim()).ToList();
    }

    public static List<double> Widths(byte[] pdf)
    {
        using var doc = PdfDoc.Open(pdf);
        return Enumerable.Range(0, doc.PageCount).Select(i => Math.Round(doc.GetPageSize(i).Width)).ToList();
    }

    public static RenderedPage Render(byte[] pdf, int page = 0)
    {
        using var doc = PdfDoc.Open(pdf);
        return doc.Render(page, 1);
    }

    /// <summary>The area of the page, in points, that isn't white.</summary>
    public static ViewRect Ink(RenderedPage image)
    {
        int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
        for (int y = 0; y < image.Height; y++)
            for (int x = 0; x < image.Width; x++)
                if (image.At(x, y) != Rgb.White)
                    (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
        return right < 0 ? default : new(left, top, right - left + 1, bottom - top + 1);
    }
}
