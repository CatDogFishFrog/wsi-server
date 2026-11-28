using System.Reflection;
using QRCoder;
using Wsi.Application;
using Wsi.Domain;

namespace Wsi.Infrastructure.Pdf;

/// <summary>Renders QR labels (contract 12) with an embedded Noto Sans font; no native dependencies.</summary>
public sealed class LabelPdfRenderer : ILabelRenderer
{
    private const double Pt = 72.0 / 25.4;
    private static readonly Lazy<TrueTypeFont> Regular = new(() => Load("fonts.NotoSans-Regular.ttf"));
    private static readonly Lazy<TrueTypeFont> Bold = new(() => Load("fonts.NotoSans-Bold.ttf"));

    private static TrueTypeFont Load(string resource)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
                      ?? throw new InvalidOperationException($"Embedded font {resource} is missing");
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return new TrueTypeFont(ms.ToArray());
    }

    public byte[] Render(IReadOnlyList<LabelContent> labels, LabelLayout layout)
    {
        var doc = new PdfDocument();
        var regular = doc.AddFont(Regular.Value);
        var bold = doc.AddFont(Bold.Value);
        var qrCache = new Dictionary<string, bool[,]>();
        PdfPage? page = null;
        for (var i = 0; i < labels.Count; i++)
        {
            double x0, y0;
            if (layout.Roll)
            {
                page = doc.AddPage(layout.LabelWidthMm * Pt, layout.LabelHeightMm * Pt);
                x0 = 0;
                y0 = 0;
            }
            else
            {
                var pos = i % layout.PerPage;
                if (pos == 0) page = doc.AddPage(layout.PageWidthMm * Pt, layout.PageHeightMm * Pt);
                var col = pos % layout.Columns;
                var row = pos / layout.Columns;
                x0 = layout.MarginLeftMm + col * (layout.LabelWidthMm + layout.GapXMm);
                y0 = layout.MarginTopMm + row * (layout.LabelHeightMm + layout.GapYMm);
            }
            DrawLabel(page!, regular, bold, labels[i], layout, x0, y0, qrCache);
        }
        if (labels.Count == 0) doc.AddPage(layout.PageWidthMm * Pt, layout.PageHeightMm * Pt);
        return doc.Save();
    }

    private static void DrawLabel(PdfPage page, PdfFont regular, PdfFont bold, LabelContent label, LabelLayout l, double x0, double y0,
        Dictionary<string, bool[,]> qrCache)
    {
        var pad = LabelLayout.PaddingMm;
        var top = page.Height; // PDF origin is bottom-left
        double X(double mm) => mm * Pt;
        double Y(double mmFromTop) => top - mmFromTop * Pt;

        var content = ShortCodes.QrContent(label.Kind, label.ShortCode);
        if (!qrCache.TryGetValue(content, out var matrix)) qrCache[content] = matrix = BuildMatrix(content);
        var n = matrix.GetLength(0);
        var module = l.QrSizeMm / (n + 4); // two modules of quiet zone on each side
        var qx = x0 + pad;
        var qy = y0 + (l.LabelHeightMm - l.QrSizeMm) / 2;
        for (var r = 0; r < n; r++)
        {
            var c = 0;
            while (c < n)
            {
                if (!matrix[r, c]) { c++; continue; }
                var start = c;
                while (c < n && matrix[r, c]) c++;
                page.Rect(X(qx + (start + 2) * module), Y(qy + (r + 3) * module), (c - start) * module * Pt, module * Pt);
            }
        }

        var tx = x0 + pad + l.QrSizeMm + pad;
        var tw = (x0 + l.LabelWidthMm - pad) - tx;
        var codeText = ShortCodes.Human(label.ShortCode);
        var codeSize = 8.0;
        var codeBase = y0 + l.LabelHeightMm - pad;
        page.Text(regular, codeSize, X(tx), Y(codeBase) + 0, codeText);

        var cursor = y0 + pad;
        if (l.ShowName)
        {
            var (size, lines) = FitName(bold.Ttf, label.Name, tw * Pt, (l.LabelHeightMm - 2 * pad - 4) * Pt);
            foreach (var line in lines)
            {
                cursor += size / Pt * 0.95;
                page.Text(bold, size, X(tx), Y(cursor), line);
                cursor += size / Pt * 0.25;
            }
        }
        if (l.ShowPath && !string.IsNullOrEmpty(label.Path) && cursor < codeBase - 6)
        {
            cursor += 6.5 / Pt * 1.0;
            page.Text(regular, 6.5, X(tx), Y(cursor), Truncate(regular.Ttf, label.Path, 6.5, tw * Pt));
        }
    }

    /// <summary>Largest size (10 down to 6 pt) at which the name fits into two lines; otherwise truncated at 6 pt.</summary>
    private static (double Size, List<string> Lines) FitName(TrueTypeFont font, string name, double widthPt, double maxHeightPt)
    {
        for (var size = 10.0; size >= 6.0; size -= 0.5)
        {
            var lines = Wrap(font, name, size, widthPt);
            if (lines.Count <= 2 && lines.Count * size * 1.2 <= maxHeightPt) return (size, lines);
        }
        var l = Wrap(font, name, 6.0, widthPt);
        if (l.Count > 2)
        {
            l = l.Take(2).ToList();
            l[1] = Truncate(font, l[1] + "…", 6.0, widthPt);
        }
        return (6.0, l);
    }

    private static List<string> Wrap(TrueTypeFont font, string text, double size, double width)
    {
        var lines = new List<string>();
        var cur = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = cur.Length == 0 ? word : cur + " " + word;
            if (font.Measure(candidate, size) <= width) { cur = candidate; continue; }
            if (cur.Length > 0) { lines.Add(cur); cur = ""; }
            var w = word;
            while (font.Measure(w, size) > width && w.Length > 1)
            {
                var cut = w.Length - 1;
                while (cut > 1 && font.Measure(w[..cut], size) > width) cut--;
                lines.Add(w[..cut]);
                w = w[cut..];
            }
            cur = w;
        }
        if (cur.Length > 0) lines.Add(cur);
        return lines;
    }

    private static string Truncate(TrueTypeFont font, string text, double size, double width)
    {
        if (font.Measure(text, size) <= width) return text;
        var s = text.TrimEnd('…');
        while (s.Length > 1 && font.Measure(s + "…", size) > width) s = s[..^1];
        return s + "…";
    }

    private static bool[,] BuildMatrix(string content)
    {
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(content, QRCodeGenerator.ECCLevel.M);
        var m = data.ModuleMatrix;
        int minR = int.MaxValue, minC = int.MaxValue, maxR = -1, maxC = -1;
        for (var r = 0; r < m.Count; r++)
            for (var c = 0; c < m[r].Length; c++)
                if (m[r][c]) { minR = Math.Min(minR, r); maxR = Math.Max(maxR, r); minC = Math.Min(minC, c); maxC = Math.Max(maxC, c); }
        var size = maxR - minR + 1;
        var res = new bool[size, size];
        for (var r = 0; r < size; r++)
            for (var c = 0; c < size; c++) res[r, c] = m[minR + r][minC + c];
        return res;
    }
}
