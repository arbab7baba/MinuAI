using System.Buffers.Binary;

namespace MinuAI.Tools.Pdf;

/// <summary>
/// Minimal TrueType reader: just enough of head/hhea/maxp/hmtx/OS2/cmap to embed
/// the font in a PDF and map characters to glyph ids for the invisible text layer.
/// </summary>
public sealed class TrueTypeFont
{
    private readonly byte[] _data;
    private readonly Dictionary<string, (int Offset, int Length)> _tables = new();
    private readonly int[] _advances;
    private readonly List<(int Start, int End, int Delta, int RangeOffsetPosition)> _segments = new();

    public byte[] Bytes => _data;
    public int UnitsPerEm { get; }
    public int NumGlyphs { get; }
    public int Ascent { get; }
    public int Descent { get; }
    public int CapHeight { get; }
    public int XMin { get; }
    public int YMin { get; }
    public int XMax { get; }
    public int YMax { get; }
    public bool IsBold { get; }

    public TrueTypeFont(byte[] data)
    {
        _data = data;
        if (data.Length < 12) throw new InvalidDataException("font_too_small");
        var numTables = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(4));
        for (var i = 0; i < numTables; i++)
        {
            var entry = 12 + i * 16;
            if (entry + 16 > data.Length) break;
            var tag = System.Text.Encoding.Latin1.GetString(data, entry, 4);
            var offset = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(entry + 8));
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(entry + 12));
            if (offset >= 0 && length >= 0 && offset + length <= data.Length)
                _tables[tag] = (offset, length);
        }

        var head = Table("head");
        UnitsPerEm = U16(head + 18);
        XMin = S16(head + 36);
        YMin = S16(head + 38);
        XMax = S16(head + 40);
        YMax = S16(head + 42);

        var maxp = Table("maxp");
        NumGlyphs = U16(maxp + 4);

        var hhea = Table("hhea");
        Ascent = S16(hhea + 4);
        Descent = S16(hhea + 6);
        var numberOfHMetrics = U16(hhea + 34);

        var hmtx = Table("hmtx");
        _advances = new int[Math.Max(NumGlyphs, 1)];
        var last = 0;
        for (var g = 0; g < _advances.Length; g++)
        {
            if (g < numberOfHMetrics)
            {
                last = U16(hmtx + g * 4);
                _advances[g] = last;
            }
            else
            {
                _advances[g] = last;
            }
        }

        CapHeight = Ascent;
        IsBold = false;
        if (_tables.TryGetValue("OS/2", out var os2))
        {
            var version = U16(os2.Offset);
            if (version >= 2 && os2.Length >= 90)
            {
                var cap = S16(os2.Offset + 88);
                if (cap > 0) CapHeight = cap;
            }
            if (os2.Length >= 6)
            {
                var weight = U16(os2.Offset + 4);
                IsBold = weight >= 600;
            }
        }

        ParseCmap();
    }

    private int Table(string tag) =>
        _tables.TryGetValue(tag, out var value)
            ? value.Offset
            : throw new InvalidDataException("font_table_missing:" + tag);

    private int U16(int offset) => BinaryPrimitives.ReadUInt16BigEndian(_data.AsSpan(offset));
    private int S16(int offset) => BinaryPrimitives.ReadInt16BigEndian(_data.AsSpan(offset));

    private void ParseCmap()
    {
        if (!_tables.TryGetValue("cmap", out var cmap)) return;
        var baseOffset = cmap.Offset;
        var count = U16(baseOffset + 2);
        var chosen = -1;
        for (var i = 0; i < count; i++)
        {
            var record = baseOffset + 4 + i * 8;
            var platform = U16(record);
            var encoding = U16(record + 2);
            var subtable = baseOffset + (int)BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(record + 4));
            var format = U16(subtable);
            if (format != 4) continue;
            if (platform == 3 && encoding == 1) { chosen = subtable; break; }
            if (platform == 0 && chosen < 0) chosen = subtable;
        }
        if (chosen < 0) return;

        var segCount = U16(chosen + 6) / 2;
        var endCodes = chosen + 14;
        var startCodes = endCodes + segCount * 2 + 2;
        var deltas = startCodes + segCount * 2;
        var rangeOffsets = deltas + segCount * 2;
        for (var i = 0; i < segCount; i++)
        {
            var end = U16(endCodes + i * 2);
            var start = U16(startCodes + i * 2);
            var delta = S16(deltas + i * 2);
            var rangeOffsetPosition = rangeOffsets + i * 2;
            var rangeOffset = U16(rangeOffsetPosition);
            _segments.Add((start, end, delta, rangeOffsetPosition));
        }
    }

    /// <summary>Unicode code point to glyph id; 0 means the font has no such glyph.</summary>
    public int GlyphFor(int codePoint)
    {
        if (codePoint < 0 || codePoint > 0xFFFF) return 0;
        foreach (var (start, end, delta, rangeOffsetPosition) in _segments)
        {
            if (codePoint < start || codePoint > end) continue;
            if (start == 0xFFFF) return 0;
            var rangeOffset = U16(rangeOffsetPosition);
            if (rangeOffset == 0) return (codePoint + delta) & 0xFFFF;
            var index = rangeOffsetPosition + rangeOffset + (codePoint - start) * 2;
            if (index + 2 > _data.Length) return 0;
            var glyph = U16(index);
            return glyph == 0 ? 0 : (glyph + delta) & 0xFFFF;
        }
        return 0;
    }

    /// <summary>Advance width of a glyph in 1000-unit PDF text space.</summary>
    public int WidthOf(int glyphId)
    {
        if (glyphId < 0 || glyphId >= _advances.Length) return 0;
        return (int)Math.Round(_advances[glyphId] * 1000.0 / UnitsPerEm);
    }

    public static TrueTypeFont LoadEmbedded()
    {
        using var stream = typeof(TrueTypeFont).Assembly
            .GetManifestResourceStream("MinuAI.Tools.Pdf.Fonts.Vazirmatn-Variable.ttf")
            ?? throw new InvalidOperationException("pdf_font_missing");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return new TrueTypeFont(memory.ToArray());
    }
}
