using System.Globalization;
using System.Text;

namespace Wsi.Domain;

/// <summary>Normative text search primitives (contract 7.3): N, tokenisation, transliteration, OSA distance.</summary>
public static class SearchText
{
    private static readonly Dictionary<char, string> Translit = new()
    {
        ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "h", ['ґ'] = "g", ['д'] = "d", ['е'] = "e", ['є'] = "e",
        ['ж'] = "zh", ['з'] = "z", ['и'] = "i", ['і'] = "i", ['ї'] = "i", ['й'] = "i", ['к'] = "k", ['л'] = "l",
        ['м'] = "m", ['н'] = "n", ['о'] = "o", ['п'] = "p", ['р'] = "r", ['с'] = "s", ['т'] = "t", ['у'] = "u",
        ['ф'] = "f", ['х'] = "kh", ['ц'] = "ts", ['ч'] = "ch", ['ш'] = "sh", ['щ'] = "sch", ['ь'] = "", ['ъ'] = "",
        ['ы'] = "i", ['э'] = "e", ['ю'] = "yu", ['я'] = "ya", ['ё'] = "e",
    };

    /// <summary>N(s): NFKC, lower case, strip combining marks, drop apostrophes, unify micro/omega, drop degree sign.</summary>
    public static string N(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var t = s.Normalize(NormalizationForm.FormKC).ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(t.Length);
        foreach (var ch in t)
        {
            if (ch >= '\u0300' && ch <= '\u036F') continue;
            switch (ch)
            {
                case '\'': case '’': case 'ʼ': case '°': continue;
                case 'µ': case 'μ': sb.Append('u'); break;
                case 'ω': sb.Append("ohm"); break;
                default: sb.Append(ch); break;
            }
        }
        return sb.ToString();
    }

    /// <summary>Transliteration of Cyrillic letters in a token; everything else is unchanged.</summary>
    public static string T(string token)
    {
        StringBuilder? sb = null;
        for (var i = 0; i < token.Length; i++)
        {
            if (Translit.TryGetValue(token[i], out var rep))
            {
                sb ??= new StringBuilder(token, 0, i, token.Length + 8);
                sb.Append(rep);
            }
            else sb?.Append(token[i]);
        }
        return sb?.ToString() ?? token;
    }

    /// <summary>Tokens of an already normalised text (no part splitting).</summary>
    public static List<string> RawTokens(string normalized)
    {
        var res = new List<string>();
        var sb = new StringBuilder();
        for (var i = 0; i < normalized.Length; i++)
        {
            var c = normalized[i];
            if (char.IsLetterOrDigit(c)) { sb.Append(c); continue; }
            if ((c == '.' || c == ',') && sb.Length > 0 && char.IsDigit(sb[^1]) &&
                i + 1 < normalized.Length && char.IsDigit(normalized[i + 1]))
            {
                sb.Append('.');
                continue;
            }
            if (sb.Length > 0) { res.Add(sb.ToString()); sb.Clear(); }
        }
        if (sb.Length > 0) res.Add(sb.ToString());
        return res;
    }

    /// <summary>Query tokens: N(text) split into tokens without parts.</summary>
    public static List<string> QueryTokens(string? text) => RawTokens(N(text));

    /// <summary>Index token set: tokens plus parts split at letter/digit transitions.</summary>
    public static HashSet<string> IndexTokens(string? text)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tok in RawTokens(N(text)))
        {
            set.Add(tok);
            foreach (var p in Parts(tok)) set.Add(p);
        }
        return set;
    }

    public static IEnumerable<string> Parts(string token)
    {
        var runs = new List<string>();
        var sb = new StringBuilder();
        bool? digit = null;
        foreach (var c in token)
        {
            var d = char.IsDigit(c) || c == '.';
            if (digit is not null && d != digit)
            {
                runs.Add(sb.ToString());
                sb.Clear();
            }
            digit = d;
            sb.Append(c);
        }
        if (sb.Length > 0) runs.Add(sb.ToString());
        return runs.Count > 1 ? runs : [];
    }

    /// <summary>Optimal string alignment (Damerau-Levenshtein restricted) distance; returns max+1 when exceeding max.</summary>
    public static int Osa(string a, string b, int max)
    {
        if (Math.Abs(a.Length - b.Length) > max) return max + 1;
        var n = a.Length;
        var m = b.Length;
        var d = new int[n + 1, m + 1];
        for (var i = 0; i <= n; i++) d[i, 0] = i;
        for (var j = 0; j <= m; j++) d[0, j] = j;
        for (var i = 1; i <= n; i++)
        {
            var rowMin = int.MaxValue;
            for (var j = 1; j <= m; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                var v = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    v = Math.Min(v, d[i - 2, j - 2] + 1);
                d[i, j] = v;
                if (v < rowMin) rowMin = v;
            }
            if (rowMin > max) return max + 1;
        }
        return d[n, m];
    }

    /// <summary>Maximum allowed fuzzy distance for a candidate of the given length (0 = fuzzy not allowed).</summary>
    public static int FuzzyLimit(int length) => length < 4 ? 0 : length <= 7 ? 1 : 2;

    /// <summary>Score multiplier of a match kind.</summary>
    public const double ExactFactor = 1.0, PrefixFactor = 0.7, FuzzyFactor = 0.4;
}
