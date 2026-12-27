using System.Globalization;
using System.Text;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.IO;

namespace PdfTool.Core;

/// <summary>A text command to delete: its position among the page's text commands, and how far the pen must still move.</summary>
internal readonly record struct TextRemoval(int Ordinal, double? Advance);

/// <summary>
/// Deletes text from a page by cutting single commands out of its content and leaving every other byte untouched.
/// PDFium can delete text too, but it rewrites the whole page and loses gradients, patterns, CMYK color and spacing.
/// </summary>
internal static class ContentEditor
{
    /// <summary>Returns null if the page's content doesn't match what PDFium saw, so the caller can cover the text instead.</summary>
    public static byte[]? RemoveText(byte[] pdf, int page, int textCount, IReadOnlyList<TextRemoval> removals)
    {
        if (!HasSanePageTree(pdf)) return null;
        using var input = new MemoryStream(pdf);
        using var document = PdfReader.Open(input, PdfDocumentOpenMode.Modify);
        var target = document.Pages[page];
        var (content, ends) = ReadContent(target);
        if (Cut(content, textCount, removals, ends) is not { } edited) return null;

        // New streams, in case an old one is shared with another page. They stay as separate as they were: PDFium rewrites
        // a whole stream to change one shape in it, and that must not be the stream with the original page.
        var parts = new PdfArray(document);
        int start = 0;
        foreach (int end in ends)
        {
            var part = new PdfDictionary(document);
            part.CreateStream(edited[start..end]);
            document.Internals.AddObject(part);
            parts.Elements.Add(part.Reference!);
            start = end;
        }
        target.Elements["/Contents"] = parts;

        using var output = new MemoryStream();
        document.Save(output, false);
        return output.ToArray();
    }

    /// <summary>PDFsharp recurses forever, and takes the program down, if a damaged file's page tree loops back on itself.</summary>
    private static bool HasSanePageTree(byte[] pdf)
    {
        using var input = new MemoryStream(pdf);
        using var document = PdfReader.Open(input, PdfDocumentOpenMode.Import);
        var seen = new HashSet<PdfItem>(ReferenceEqualityComparer.Instance);
        var queue = new Queue<(PdfItem? Item, int Depth)>([(document.Internals.Catalog.Elements["/Pages"], 0)]);
        while (queue.TryDequeue(out var next))
        {
            var item = next.Item is PdfReference reference ? reference.Value : next.Item;
            if (item is not PdfDictionary node || !seen.Add(node) || next.Depth > 100) return false;
            if (node.Elements["/Kids"] is { } kids && (kids is PdfReference k ? k.Value : kids) is PdfArray array)
                foreach (var kid in array.Elements) queue.Enqueue((kid, next.Depth + 1));
        }
        return true;
    }

    /// <summary>All of a page's content, and where each of its streams ends.</summary>
    private static (byte[] Content, int[] Ends) ReadContent(PdfPage page)
    {
        var ends = new List<int>();
        using var all = new MemoryStream();
        var item = page.Elements["/Contents"];
        if (item is PdfReference reference) item = reference.Value;
        var parts = item is PdfArray array ? array.Elements.Select(e => e is PdfReference r ? r.Value : e) : [item!];
        foreach (var part in parts.OfType<PdfDictionary>())
        {
            if (part.Stream is null) continue;
            all.Write(part.Stream.UnfilteredValue);
            all.WriteByte((byte)'\n');
            ends.Add((int)all.Length);
        }
        return (all.ToArray(), [.. ends]);
    }

    /// <summary>Rewrites the file so that each page holds its own fonts and images instead of sharing them through a parent.</summary>
    public static byte[]? WithOwnResources(byte[] pdf)
    {
        if (!HasSanePageTree(pdf)) return null;
        using var input = new MemoryStream(pdf);
        using var document = PdfReader.Open(input, PdfDocumentOpenMode.Modify);
        _ = document.Pages.Count;
        using var output = new MemoryStream();
        document.Save(output, false);
        return output.ToArray();
    }

    private sealed record Token(int Start, int End, string Kind, string Text = "");

    /// <param name="ends">Positions in the content. They are updated to where the same spots are in the result.</param>
    private static byte[]? Cut(byte[] content, int textCount, IReadOnlyList<TextRemoval> removals, int[] ends)
    {
        var wanted = removals.ToDictionary(r => r.Ordinal, r => r.Advance);
        var cuts = new SortedDictionary<int, (int End, string With)>();
        var operands = new List<Token>();
        var marks = new Stack<List<Token>>(); // the open marked-content sections
        int ordinal = 0;

        foreach (var token in Tokens(content))
        {
            if (token.Kind != "operator") { operands.Add(token); continue; }
            switch (token.Text)
            {
                case "BDC" or "BMC":
                    marks.Push([.. operands]);
                    break;
                case "EMC":
                    marks.TryPop(out _);
                    break;
                case "Tj" or "TJ" or "'" or "\"":
                    bool drawsText = operands.Any(o => o is { Kind: "string", Text: not "" });
                    if (!drawsText) break;
                    if (wanted.TryGetValue(ordinal++, out var advance))
                    {
                        // ' and " also start a new line, and " sets spacing. Keep those effects.
                        string with = token.Text switch
                        {
                            "'" => "T* ",
                            "\"" when operands.Count == 3 => $"{Raw(operands[0])} Tw {Raw(operands[1])} Tc T* ",
                            _ => "",
                        };
                        if (advance is { } a) with += string.Create(CultureInfo.InvariantCulture, $"[{a:0.####}] TJ");
                        cuts[operands[0].Start] = (token.End, with);
                        // Tagged PDFs may repeat the words in a label for screen readers.
                        foreach (var mark in marks)
                            for (int i = 0; i + 1 < mark.Count; i++)
                                if (mark[i].Text is "/ActualText" or "/Alt" or "/E" && mark[i + 1].Kind == "string")
                                    cuts[mark[i].Start] = (mark[i + 1].End, "");
                    }
                    break;
            }
            operands.Clear();
        }
        if (ordinal != textCount) return null;

        using var result = new MemoryStream(content.Length);
        int at = 0, next = 0;
        foreach (var (start, (end, with)) in cuts)
        {
            MoveEnds(start);
            result.Write(content, at, start - at);
            result.Write(Encoding.ASCII.GetBytes($" {with} "));
            at = end;
        }
        MoveEnds(content.Length);
        result.Write(content, at, content.Length - at);
        return result.ToArray();

        void MoveEnds(int upTo)
        {
            for (; next < ends.Length && ends[next] <= upTo; next++) ends[next] = (int)result.Length + Math.Max(0, ends[next] - at);
        }

        string Raw(Token t) => Encoding.ASCII.GetString(content, t.Start, t.End - t.Start);
    }

    /// <summary>Splits page content into names, numbers, strings and operators. For strings, Text is only empty or not.</summary>
    private static IEnumerable<Token> Tokens(byte[] c)
    {
        int i = 0;
        while (i < c.Length)
        {
            int start = i;
            switch ((char)c[i])
            {
                case '\0' or '\t' or '\n' or '\f' or '\r' or ' ':
                    i++;
                    continue;
                case '%':
                    while (i < c.Length && c[i] is not ((byte)'\n' or (byte)'\r')) i++;
                    continue;
                case '(':
                    int depth = 0;
                    do
                    {
                        if (c[i] == '\\') i++;
                        else if (c[i] == '(') depth++;
                        else if (c[i] == ')') depth--;
                        i++;
                    } while (depth > 0 && i < c.Length);
                    i = Math.Min(i, c.Length);
                    yield return new(start, i, "string", i - start > 2 ? "x" : "");
                    continue;
                case '<' when i + 1 < c.Length && c[i + 1] == '<':
                case '>' when i + 1 < c.Length && c[i + 1] == '>':
                    i += 2;
                    yield return new(start, i, "bracket");
                    continue;
                case '<':
                    while (i < c.Length && c[i] != '>') i++;
                    i = Math.Min(i + 1, c.Length);
                    yield return new(start, i, "string", i - start > 2 ? "x" : "");
                    continue;
                case '[' or ']' or '{' or '}' or ')' or '>':
                    i++;
                    yield return new(start, i, "bracket");
                    continue;
            }

            i++;
            while (i < c.Length && !IsBreak(c[i])) i++;
            var text = Encoding.Latin1.GetString(c, start, i - start);
            bool isOperand = text[0] is '/' or '+' or '-' or '.' or (>= '0' and <= '9') || text is "true" or "false" or "null";
            yield return new(start, i, isOperand ? "value" : "operator", text);

            if (text != "ID") continue;
            // Inline image: raw bytes up to an EI standing on its own.
            for (i++; i + 2 < c.Length; i++)
                if (c[i] == 'E' && c[i + 1] == 'I' && IsSpace(c[i - 1]) && (i + 2 == c.Length || IsBreak(c[i + 2]))) break;
        }
    }

    private static bool IsSpace(byte b) => b is 0 or 9 or 10 or 12 or 13 or 32;
    private static bool IsBreak(byte b) => IsSpace(b) || "()<>[]{}/%".Contains((char)b);
}
