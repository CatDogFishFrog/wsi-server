using System.Buffers.Binary;
using System.Text;

namespace Wsi.Infrastructure.Pdf;

/// <summary>Minimal TrueType reader: cmap (formats 4 and 12), advance widths and vertical metrics for PDF embedding.</summary>
public sealed class TrueTypeFont
{
    private readonly byte[] _data;
    private readonly Dictionary<string, (int Offset, int Length)> _tables = new();
    private readonly int _numHMetrics;
    private readonly int _hmtx;
    private readonly int _cmapOffset;
    private readonly int _cmapFormat;

    public byte[] Data => _data;
    public int UnitsPerEm { get; }
    public int NumGlyphs { get; }
    public int Ascent { get; }
    public int Descent { get; }
    public int CapHeight { get; }
    public (int X1, int Y1, int X2, int Y2) BBox { get; }

    public TrueTypeFont(byte[] data)
    {
        _data = data;
        int numTables = U16(4);
        for (int i = 0; i < numTables; i++)
        {
            int rec = 12 + i * 16;
            string tag = Encoding.ASCII.GetString(data, rec, 4);
            _tables[tag] = ((int)U32(rec + 8), (int)U32(rec + 12));
        }
        int head = Table("head");
        UnitsPerEm = U16(head + 18);
        BBox = (S16(head + 36), S16(head + 38), S16(head + 40), S16(head + 42));
        int hhea = Table("hhea");
        Ascent = S16(hhea + 4);
        Descent = S16(hhea + 6);
        _numHMetrics = U16(hhea + 34);
        _hmtx = Table("hmtx");
        NumGlyphs = U16(Table("maxp") + 4);
        CapHeight = Ascent;
        if (_tables.TryGetValue("OS/2", out (int Offset, int Length) os2) && U16(os2.Offset) >= 2 && os2.Length >= 90) CapHeight = S16(os2.Offset + 88);

        int cmap = Table("cmap");
        int n = U16(cmap + 2);
        (int off, int fmt, int rank) best = (-1, 0, -1);
        for (int i = 0; i < n; i++)
        {
            int rec = cmap + 4 + i * 8;
            int platform = U16(rec), encoding = U16(rec + 2);
            int off = cmap + (int)U32(rec + 4);
            int fmt = U16(off);
            if (fmt is not (4 or 12)) continue;
            int rank = platform == 3 && encoding == 10 ? 3 : platform == 3 && encoding == 1 ? 2 : platform == 0 ? 1 : 0;
            if (rank > best.rank) best = (off, fmt, rank);
        }
        if (best.off < 0) throw new InvalidDataException("Font has no usable Unicode cmap");
        _cmapOffset = best.off;
        _cmapFormat = best.fmt;
    }

    public int GlyphFor(int codePoint) => _cmapFormat == 12 ? Format12(codePoint) : Format4(codePoint);

    /// <summary>Advance width in 1/1000 em.</summary>
    public int Advance1000(int glyph)
    {
        int idx = Math.Min(glyph, _numHMetrics - 1);
        return U16(_hmtx + idx * 4) * 1000 / UnitsPerEm;
    }

    /// <summary>Width of the text in points at the given size.</summary>
    public double Measure(string text, double size)
    {
        double w = 0;
        foreach (Rune r in text.EnumerateRunes()) w += Advance1000(GlyphFor(r.Value));
        return w * size / 1000.0;
    }

    private int Table(string tag) => _tables.TryGetValue(tag, out (int Offset, int Length) t) ? t.Offset : throw new InvalidDataException($"Font table {tag} is missing");

    private int Format4(int cp)
    {
        if (cp > 0xFFFF) return 0;
        int segX2 = U16(_cmapOffset + 6);
        int seg = segX2 / 2;
        int endCodes = _cmapOffset + 14;
        int startCodes = endCodes + segX2 + 2;
        int deltas = startCodes + segX2;
        int rangeOffsets = deltas + segX2;
        int lo = 0, hi = seg - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (U16(endCodes + mid * 2) < cp) lo = mid + 1;
            else if (U16(startCodes + mid * 2) > cp) hi = mid - 1;
            else
            {
                int ro = U16(rangeOffsets + mid * 2);
                int delta = S16(deltas + mid * 2);
                if (ro == 0) return (cp + delta) & 0xFFFF;
                int addr = rangeOffsets + mid * 2 + ro + (cp - U16(startCodes + mid * 2)) * 2;
                int g = U16(addr);
                return g == 0 ? 0 : (g + delta) & 0xFFFF;
            }
        }
        return 0;
    }

    private int Format12(int cp)
    {
        int nGroups = (int)U32(_cmapOffset + 12);
        int lo = 0, hi = nGroups - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            int g = _cmapOffset + 16 + mid * 12;
            int start = (int)U32(g);
            int end = (int)U32(g + 4);
            if (cp < start) hi = mid - 1;
            else if (cp > end) lo = mid + 1;
            else return (int)U32(g + 8) + (cp - start);
        }
        return 0;
    }

    private int U16(int o) => BinaryPrimitives.ReadUInt16BigEndian(_data.AsSpan(o));
    private int S16(int o) => BinaryPrimitives.ReadInt16BigEndian(_data.AsSpan(o));
    private uint U32(int o) => BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(o));
}
