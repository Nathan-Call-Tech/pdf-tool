using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text;

namespace PdfTool.Core;

public enum TextFont { Sans, Serif, Mono }

public enum SignatureFont { GreatVibes, Allura, Sacramento, Handwriting }

/// <summary>
/// The bundled fonts, with just enough TrueType parsing to measure text and to catch characters a font lacks.
/// Bundling them means a document looks the same whichever PC it was edited on.
/// </summary>
public sealed class FontFile
{
    private static readonly ConcurrentDictionary<string, FontFile> Cache = new();

    private readonly Dictionary<int, int> _glyphs = [];
    private readonly ushort[] _advances;
    private readonly double _unitsPerEm;

    public byte[] Data { get; }
    /// <summary>Distance from the top of a line to its baseline, for size 1.</summary>
    public double Ascent { get; }
    /// <summary>Distance from one baseline to the next, for size 1.</summary>
    public double LineHeight { get; }

    public static FontFile For(TextFont font, bool bold, bool italic) =>
        Load($"Liberation{font}-{(bold, italic) switch { (true, true) => "BoldItalic", (true, false) => "Bold", (false, true) => "Italic", _ => "Regular" }}.ttf");

    public static FontFile For(SignatureFont font) => Load(font switch
    {
        SignatureFont.Allura => "Allura-Regular.ttf",
        SignatureFont.Sacramento => "Sacramento-Regular.ttf",
        SignatureFont.Handwriting => "NothingYouCouldDo.ttf",
        _ => "GreatVibes-Regular.ttf",
    });

    private static FontFile Load(string resource) => Cache.GetOrAdd(resource, static name =>
    {
        using var stream = typeof(FontFile).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Font {name} is missing from the build.");
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return new FontFile(data);
    });

    private FontFile(byte[] data)
    {
        Data = data;
        var tables = new Dictionary<string, int>();
        for (int i = 0, at = 12; i < U16(4); i++, at += 16)
            tables[Encoding.ASCII.GetString(data, at, 4)] = (int)U32(at + 8);

        _unitsPerEm = U16(tables["head"] + 18);
        int hhea = tables["hhea"];
        double ascent = (short)U16(hhea + 4), descent = (short)U16(hhea + 6), gap = (short)U16(hhea + 8);
        Ascent = ascent / _unitsPerEm;
        LineHeight = (ascent - descent + gap) / _unitsPerEm;

        _advances = new ushort[U16(hhea + 34)];
        for (int i = 0; i < _advances.Length; i++) _advances[i] = U16(tables["hmtx"] + 4 * i);
        ReadCharacterMap(tables["cmap"]);
    }

    private void ReadCharacterMap(int cmap)
    {
        for (int i = 0; i < U16(cmap + 2); i++)
        {
            int table = cmap + (int)U32(cmap + 4 + 8 * i + 4);
            if (U16(table) != 4) continue; // format 4 covers every character these fonts have
            int segments = U16(table + 6) / 2;
            int ends = table + 14, starts = ends + 2 * segments + 2, deltas = starts + 2 * segments, offsets = deltas + 2 * segments;
            for (int s = 0; s < segments; s++)
            {
                int start = U16(starts + 2 * s), end = U16(ends + 2 * s), offset = U16(offsets + 2 * s);
                for (int c = start; c <= end && c != 0xFFFF; c++)
                {
                    int glyph = offset == 0 ? c : U16(offsets + 2 * s + offset + 2 * (c - start));
                    if (offset == 0 || glyph != 0) glyph = (glyph + U16(deltas + 2 * s)) & 0xFFFF;
                    if (glyph != 0) _glyphs[c] = glyph;
                }
            }
            return;
        }
        throw new InvalidOperationException("Font has no usable character map.");
    }

    public double Measure(string text, double size)
    {
        double units = 0;
        foreach (var rune in text.EnumerateRunes())
            if (_glyphs.TryGetValue(rune.Value, out int g)) units += _advances[Math.Min(g, _advances.Length - 1)];
        return units / _unitsPerEm * size;
    }

    /// <summary>Fails loudly rather than letting a character silently vanish from a document.</summary>
    public void RequireCharacters(string text)
    {
        var missing = text.EnumerateRunes().Where(r => !_glyphs.ContainsKey(r.Value)).Distinct().ToList();
        if (missing.Count > 0)
            throw new PdfToolException($"This font can't write: {string.Join(" ", missing)}");
    }

    private ushort U16(int at) => BinaryPrimitives.ReadUInt16BigEndian(Data.AsSpan(at));
    private uint U32(int at) => BinaryPrimitives.ReadUInt32BigEndian(Data.AsSpan(at));
}
