namespace PdfTool.Core;

/// <summary>Parses page lists like "1-3,5,8-" or "last" into zero-based indexes, in the order written.</summary>
public static class PageRanges
{
    public static List<int> Parse(string text, int pageCount)
    {
        var pages = new List<int>();
        foreach (var part in text.Split(',', StringSplitOptions.TrimEntries))
        {
            if (part.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                pages.AddRange(Enumerable.Range(0, pageCount));
                continue;
            }
            int dash = part.IndexOf('-');
            if (dash < 0)
            {
                pages.Add(Page(part, text, pageCount));
                continue;
            }
            var (left, right) = (part[..dash].Trim(), part[(dash + 1)..].Trim());
            if (left.Length == 0 && right.Length == 0) throw Bad(text);
            int from = left.Length == 0 ? 0 : Page(left, text, pageCount);
            int to = right.Length == 0 ? pageCount - 1 : Page(right, text, pageCount);
            int step = from <= to ? 1 : -1;
            for (int i = from; i != to + step; i += step) pages.Add(i);
        }
        return pages;
    }

    private static int Page(string part, string whole, int pageCount)
    {
        if (part.Equals("last", StringComparison.OrdinalIgnoreCase)) return pageCount - 1;
        if (!int.TryParse(part, System.Globalization.NumberStyles.None, null, out int n)) throw Bad(whole);
        if (n < 1 || n > pageCount)
            throw new PdfToolException($"Page {part} doesn't exist: the document has {pageCount} page{(pageCount == 1 ? "" : "s")}.");
        return n - 1;
    }

    private static PdfToolException Bad(string text) =>
        new($"'{text}' is not a page list. Examples: 3   1-4   1-3,7   5-   last   all");
}
