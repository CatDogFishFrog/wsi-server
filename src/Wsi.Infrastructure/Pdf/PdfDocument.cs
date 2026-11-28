using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Wsi.Infrastructure.Pdf;

/// <summary>A TrueType font embedded as a Type0/CIDFontType2 (Identity-H) font; only used glyphs get widths and ToUnicode entries.</summary>
public sealed class PdfFont(string name, TrueTypeFont ttf)
{
    public string ResourceName { get; } = name;
    public TrueTypeFont Ttf { get; } = ttf;
    public Dictionary<int, int> UsedGlyphs { get; } = new(); // glyph -> unicode

    /// <summary>Hex-encoded glyph string for a Tj operator; records used glyphs.</summary>
    public string Encode(string text)
    {
        StringBuilder sb = new("<");
        foreach (Rune r in text.EnumerateRunes())
        {
            int g = Ttf.GlyphFor(r.Value);
            UsedGlyphs[g] = r.Value;
            sb.Append(g.ToString("X4", CultureInfo.InvariantCulture));
        }
        return sb.Append('>').ToString();
    }
}

public sealed class PdfPage(double widthPt, double heightPt)
{
    public double Width { get; } = widthPt;
    public double Height { get; } = heightPt;
    public StringBuilder Content { get; } = new();

    private static string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    public void Rect(double x, double y, double w, double h) => Content.Append($"{N(x)} {N(y)} {N(w)} {N(h)} re f\n");

    public void Text(PdfFont font, double size, double x, double y, string text) =>
        Content.Append($"BT /{font.ResourceName} {N(size)} Tf {N(x)} {N(y)} Td {font.Encode(text)} Tj ET\n");
}

/// <summary>Small PDF 1.4 writer: pages with vector rectangles and embedded TrueType text.</summary>
public sealed class PdfDocument
{
    private readonly List<PdfPage> _pages = [];
    private readonly List<PdfFont> _fonts = [];

    public PdfFont AddFont(TrueTypeFont ttf)
    {
        PdfFont f = new("F" + (_fonts.Count + 1), ttf);
        _fonts.Add(f);
        return f;
    }

    public PdfPage AddPage(double widthPt, double heightPt)
    {
        PdfPage p = new(widthPt, heightPt);
        _pages.Add(p);
        return p;
    }

    public byte[] Save()
    {
        List<byte[]> objs = new(); // index i -> object number i+1
        int Reserve() { objs.Add([]); return objs.Count; }
        void Set(int num, byte[] body) => objs[num - 1] = body;
        static byte[] B(string s) => Encoding.Latin1.GetBytes(s);

        int catalog = Reserve();
        int pagesRoot = Reserve();
        Dictionary<PdfFont, int> fontObjs = new();
        foreach (PdfFont f in _fonts)
        {
            int fontFile = Reserve();
            int descriptor = Reserve();
            int cid = Reserve();
            int toUnicode = Reserve();
            int type0 = Reserve();
            fontObjs[f] = type0;
            TrueTypeFont ttf = f.Ttf;
            Set(fontFile, Stream($"/Length1 {ttf.Data.Length}", Deflate(ttf.Data), true));
            (int X1, int Y1, int X2, int Y2) bb = ttf.BBox;
            double k = 1000.0 / ttf.UnitsPerEm;
            Set(descriptor, B($"<< /Type /FontDescriptor /FontName /{Safe(f.ResourceName)}+NotoSans /Flags 32 /FontBBox [{(int)(bb.X1 * k)} {(int)(bb.Y1 * k)} {(int)(bb.X2 * k)} {(int)(bb.Y2 * k)}] /ItalicAngle 0 /Ascent {(int)(ttf.Ascent * k)} /Descent {(int)(ttf.Descent * k)} /CapHeight {(int)(ttf.CapHeight * k)} /StemV 80 /FontFile2 {fontFile} 0 R >>"));
            StringBuilder w = new("[");
            foreach (int g in f.UsedGlyphs.Keys.Order()) w.Append($"{g} [{ttf.Advance1000(g)}] ");
            w.Append(']');
            Set(cid, B($"<< /Type /Font /Subtype /CIDFontType2 /BaseFont /NotoSans /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> /FontDescriptor {descriptor} 0 R /DW 1000 /W {w} /CIDToGIDMap /Identity >>"));
            Set(toUnicode, Stream("", Deflate(B(ToUnicodeCMap(f))), true));
            Set(type0, B($"<< /Type /Font /Subtype /Type0 /BaseFont /NotoSans /Encoding /Identity-H /DescendantFonts [{cid} 0 R] /ToUnicode {toUnicode} 0 R >>"));
        }

        List<int> pageObjs = new();
        string fontRes = string.Join(" ", fontObjs.Select(kv => $"/{kv.Key.ResourceName} {kv.Value} 0 R"));
        foreach (PdfPage p in _pages)
        {
            int content = Reserve();
            int page = Reserve();
            Set(content, Stream("", Deflate(B(p.Content.ToString())), true));
            Set(page, B($"<< /Type /Page /Parent {pagesRoot} 0 R /MediaBox [0 0 {p.Width.ToString("0.###", CultureInfo.InvariantCulture)} {p.Height.ToString("0.###", CultureInfo.InvariantCulture)}] /Resources << /Font << {fontRes} >> >> /Contents {content} 0 R >>"));
            pageObjs.Add(page);
        }
        Set(pagesRoot, B($"<< /Type /Pages /Kids [{string.Join(" ", pageObjs.Select(o => $"{o} 0 R"))}] /Count {pageObjs.Count} >>"));
        Set(catalog, B($"<< /Type /Catalog /Pages {pagesRoot} 0 R >>"));

        using MemoryStream ms = new();
        void W(byte[] b) => ms.Write(b, 0, b.Length);
        W(B("%PDF-1.4\n%\u00e2\u00e3\u00cf\u00d3\n"));
        long[] offsets = new long[objs.Count];
        for (int i = 0; i < objs.Count; i++)
        {
            offsets[i] = ms.Position;
            W(B($"{i + 1} 0 obj\n"));
            W(objs[i]);
            W(B("\nendobj\n"));
        }
        long xref = ms.Position;
        StringBuilder sb = new($"xref\n0 {objs.Count + 1}\n0000000000 65535 f \n");
        foreach (long o in offsets) sb.Append(o.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        sb.Append($"trailer\n<< /Size {objs.Count + 1} /Root {catalog} 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        W(B(sb.ToString()));
        return ms.ToArray();
    }

    private static string Safe(string s) => new(s.Where(char.IsLetterOrDigit).ToArray());

    private static byte[] Deflate(byte[] data)
    {
        using MemoryStream ms = new();
        using (ZLibStream z = new(ms, CompressionLevel.Optimal, true)) z.Write(data, 0, data.Length);
        return ms.ToArray();
    }

    private static byte[] Stream(string extraDict, byte[] data, bool flate)
    {
        byte[] head = Encoding.Latin1.GetBytes($"<< {extraDict} /Filter /FlateDecode /Length {data.Length} >>\nstream\n");
        byte[] tail = Encoding.Latin1.GetBytes("\nendstream");
        byte[] r = new byte[head.Length + data.Length + tail.Length];
        Buffer.BlockCopy(head, 0, r, 0, head.Length);
        Buffer.BlockCopy(data, 0, r, head.Length, data.Length);
        Buffer.BlockCopy(tail, 0, r, head.Length + data.Length, tail.Length);
        return r;
    }

    private static string ToUnicodeCMap(PdfFont f)
    {
        StringBuilder sb = new();
        sb.Append("/CIDInit /ProcSet findresource begin 12 dict begin begincmap\n/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n/CMapName /Adobe-Identity-UCS def /CMapType 2 def\n1 begincodespacerange <0000> <FFFF> endcodespacerange\n");
        List<KeyValuePair<int, int>> entries = f.UsedGlyphs.Where(kv => kv.Key != 0).OrderBy(kv => kv.Key).ToList();
        for (int i = 0; i < entries.Count; i += 100)
        {
            List<KeyValuePair<int, int>> chunk = entries.Skip(i).Take(100).ToList();
            sb.Append($"{chunk.Count} beginbfchar\n");
            foreach ((int glyph, int cp) in chunk) sb.Append($"<{glyph:X4}> <{Utf16Hex(cp)}>\n");
            sb.Append("endbfchar\n");
        }
        sb.Append("endcmap CMapName currentdict /CMap defineresource pop end end");
        return sb.ToString();
    }

    private static string Utf16Hex(int cp)
    {
        string s = char.ConvertFromUtf32(cp);
        return string.Concat(s.Select(c => ((int)c).ToString("X4", CultureInfo.InvariantCulture)));
    }
}
