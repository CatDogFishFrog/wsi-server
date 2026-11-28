using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using Wsi.Application;
using Wsi.Domain;
using Wsi.Infrastructure;
using Wsi.Infrastructure.Pdf;
using Xunit;

namespace Wsi.Tests;

public sealed class Marker { }

public class DecimalTests
{
    [Theory]
    [InlineData("10", true)]
    [InlineData("-4.7", true)]
    [InlineData("0.000001", true)]
    [InlineData("0.0000001", false)]
    [InlineData("1e5", false)]
    [InlineData("1,5", false)]
    [InlineData("", false)]
    [InlineData("1234567890123456789", false)]
    public void Parse_follows_contract_limits(string text, bool ok) => Assert.Equal(ok, Dec.TryParse(text, out _));

    [Theory]
    [InlineData("4.70", "4.7")]
    [InlineData("10.000", "10")]
    [InlineData("-0.0", "0")]
    [InlineData("0.5", "0.5")]
    public void Format_is_canonical(string input, string expected)
    {
        Dec.TryParse(input, out decimal d);
        Assert.Equal(expected, Dec.Format(d));
    }

    [Fact]
    public void BaseValue_rounds_to_12_significant_digits()
    {
        Assert.Equal(4700.0, Dec.BaseValue(4.7m, 1000m));
        Assert.Equal(4.7e-6, Dec.BaseValue(4.7m, 0.000001m));
        Assert.Equal(0.3, Dec.Round12(0.1 + 0.2));
    }
}

public class IdsAndCodesTests
{
    [Fact]
    public void Uuid5_matches_rfc4122_reference_vector()
    {
        Guid dns = new("6ba7b810-9dad-11d1-80b4-00c04fd430c8");
        Assert.Equal(new Guid("886313e1-3b8a-5372-9b90-0c9aee199e5d"), Ids.V5(dns, "python.org"));
    }

    [Fact]
    public void Stock_entry_id_is_deterministic_per_item_and_place()
    {
        Guid item = Guid.NewGuid();
        Guid loc = Guid.NewGuid();
        Assert.Equal(Ids.StockEntry(item, loc), Ids.StockEntry(item, loc));
        Assert.NotEqual(Ids.StockEntry(item, loc), Ids.StockEntry(item, null));
    }

    [Fact]
    public void Generated_short_codes_use_the_contract_alphabet()
    {
        for (int i = 0; i < 200; i++)
        {
            string c = ShortCodes.Generate();
            Assert.Equal(8, c.Length);
            Assert.True(ShortCodes.IsValidCode(c));
        }
    }

    [Theory]
    [InlineData("abcd-ef12", "ABCDEF12")]
    [InlineData(" o1il 0000", "01110000")]
    public void Normalize_maps_ambiguous_letters(string input, string expected) => Assert.Equal(expected, ShortCodes.Normalize(input));

    [Fact]
    public void Scan_text_recognises_qr_and_bare_codes()
    {
        Assert.True(ShortCodes.TryParseScan("WSI1:L:ABCD2345", out string? kind, out string code));
        Assert.Equal("L", kind);
        Assert.Equal("ABCD2345", code);
        Assert.True(ShortCodes.TryParseScan("abcd-2345", out kind, out code));
        Assert.Null(kind);
        Assert.Equal("ABCD2345", code);
        Assert.False(ShortCodes.TryParseScan("WSI1:X:ABCD2345", out _, out _));
        Assert.False(ShortCodes.TryParseScan("hello world", out _, out _));
        Assert.False(ShortCodes.TryParseScan("ABCD-234", out _, out _));
    }
}

public class NaturalSortTests
{
    [Fact]
    public void Digit_runs_compare_as_numbers_and_case_is_ignored()
    {
        string[] list = new[] { "Полиця 10", "полиця 2", "Полиця 1", "Box 9", "box 10" };
        List<string> sorted = list.OrderBy(x => x, NaturalComparer.Instance).ToList();
        Assert.Equal("Box 9", sorted[0]);
        Assert.Equal("box 10", sorted[1]);
        Assert.Equal("Полиця 1", sorted[2]);
        Assert.Equal("полиця 2", sorted[3]);
        Assert.Equal("Полиця 10", sorted[4]);
    }
}

public class CronTests
{
    [Fact]
    public void Daily_at_three()
    {
        CronExpression c = CronExpression.Parse("0 3 * * *");
        Assert.True(c.Matches(new DateTime(2026, 5, 1, 3, 0, 0)));
        Assert.False(c.Matches(new DateTime(2026, 5, 1, 3, 1, 0)));
        Assert.False(c.Matches(new DateTime(2026, 5, 1, 4, 0, 0)));
    }

    [Fact]
    public void Steps_lists_ranges_and_weekdays()
    {
        CronExpression c = CronExpression.Parse("*/15 8-10 * * 1,5");
        Assert.True(c.Matches(new DateTime(2026, 11, 27, 9, 45, 0))); // Friday
        Assert.False(c.Matches(new DateTime(2026, 11, 28, 9, 45, 0))); // Saturday
        Assert.False(c.Matches(new DateTime(2026, 11, 27, 9, 40, 0)));
    }

    [Fact]
    public void Invalid_expressions_are_rejected()
    {
        Assert.Throws<FormatException>(() => CronExpression.Parse("* * *"));
        Assert.Throws<FormatException>(() => CronExpression.Parse("61 * * * *"));
    }
}

public class CsvTests
{
    [Fact]
    public void Parses_quotes_newlines_and_detects_delimiter()
    {
        string text = "name;qty;note\r\n\"Резистор; 10к\";5;\"line1\nline2\"\r\nКонденсатор;\"1\"\"x\";\r\n";
        Assert.Equal(';', CsvParser.DetectDelimiter(text));
        List<string[]> rows = CsvParser.Parse(text, ';');
        Assert.Equal(3, rows.Count);
        Assert.Equal("Резистор; 10к", rows[1][0]);
        Assert.Equal("line1\nline2", rows[1][2]);
        Assert.Equal("1\"x", rows[2][1]);
    }

    [Fact]
    public void Detects_windows_1251_and_bom()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        byte[] cp = Encoding.GetEncoding(1251).GetBytes("назва;к-сть\nРезистор;5");
        (string text, string enc) = CsvParser.Decode(cp);
        Assert.Equal("windows-1251", enc);
        Assert.Contains("Резистор", text);
        byte[] bom = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("a,b")).ToArray();
        Assert.Equal("utf-8-bom", CsvParser.Decode(bom).Encoding);
    }

    [Fact]
    public void Escape_quotes_only_when_needed()
    {
        Assert.Equal("abc", CsvParser.Escape("abc", ';'));
        Assert.Equal("\"a;b\"", CsvParser.Escape("a;b", ';'));
        Assert.Equal("\"a\"\"b\"", CsvParser.Escape("a\"b", ';'));
    }
}

public class SchemaTests
{
    [Fact]
    public void Create_requires_mandatory_fields_and_rejects_unknown_and_server_fields()
    {
        ValidationResult r = SchemaValidator.Validate(Schemas.Get(EntityTypes.Item), JsonX.Parse("{\"foo\":1,\"shortCode\":\"X\"}"), true);
        Assert.Equal("unknown_field", r.Errors["foo"]);
        Assert.Equal("server_managed", r.Errors["shortCode"]);
        Assert.Equal("required", r.Errors["name"]);
        Assert.Equal("required", r.Errors["trackingMode"]);
    }

    [Fact]
    public void Values_are_normalised()
    {
        ValidationResult r = SchemaValidator.Validate(Schemas.Get(EntityTypes.Item), JsonX.Parse(
            "{\"name\":\"  ESP32  \",\"trackingMode\":\"quantity\",\"minStock\":\"2.50\",\"aliases\":[\"a\",\"a\",\" b \"],\"notes\":\"\"}"), true);
        Assert.True(r.Ok);
        Assert.Equal("ESP32", r.Values.Str("name"));
        Assert.Equal("2.5", r.Values.Str("minStock"));
        Assert.Equal(new[] { "a", "b" }, r.Values.Strings("aliases").ToArray());
        Assert.Null(r.Values["notes"]);
    }

    [Fact]
    public void Limits_are_enforced()
    {
        ValidationResult r = SchemaValidator.Validate(Schemas.Get(EntityTypes.Item), JsonX.Parse(
            "{\"name\":\"" + new string('x', 201) + "\",\"trackingMode\":\"x\",\"minStock\":\"1,5\",\"tagIds\":[\"nope\"]}"), false);
        Assert.Equal("too_long", r.Errors["name"]);
        Assert.Equal("invalid_value", r.Errors["trackingMode"]);
        Assert.Equal("invalid_decimal", r.Errors["minStock"]);
        Assert.Equal("invalid_uuid", r.Errors["tagIds"]);
    }

    [Fact]
    public void Defaults_make_nullable_fields_present()
    {
        JsonObject d = new();
        SchemaValidator.ApplyDefaults(Schemas.Get(EntityTypes.Item), d);
        Assert.True(d.ContainsKey("categoryId"));
        Assert.Null(d["categoryId"]);
        Assert.Equal(0, d.Arr("tagIds")!.Count);
        Assert.False(d.Bool("isDraft", true));
    }
}

public class ItemQueryTests
{
    [Fact]
    public void Defaults_and_errors()
    {
        (ItemQuery q, Dictionary<string, string> err) = ItemQuery.Parse(null);
        Assert.Empty(err);
        Assert.True(q.IncludeSubcategories);
        Assert.Equal("relevance", q.Sort[0].Field);
        (_, Dictionary<string, string> e2) = ItemQuery.Parse(JsonX.Parse("{\"stock\":\"zzz\",\"attributes\":[{\"attributeDefId\":\"" + Guid.NewGuid() + "\",\"op\":\"range\"}]}"));
        Assert.Equal("invalid_value", e2["stock"]);
        Assert.Equal("min_or_max_required", e2["attributes"]);
    }
}

public class LabelLayoutTests
{
    private static JsonObject Layout(string patch = "") => JsonX.Parse(
        "{\"mode\":\"sheet\",\"pageSize\":\"A4\",\"labelWidthMm\":63.5,\"labelHeightMm\":38.1,\"columns\":3,\"rows\":7,\"marginTopMm\":15,\"marginLeftMm\":7,\"gapXMm\":2.5,\"gapYMm\":0,\"qrSizeMm\":24" + patch + "}");

    [Fact]
    public void Contract_example_is_valid() => Assert.Equal(21, LabelService.ParseLayout(Layout()).PerPage);

    [Fact]
    public void Too_small_qr_is_rejected()
    {
        DomainException ex = Assert.Throws<DomainException>(() => LabelService.ParseLayout(Layout().Also(o => o["qrSizeMm"] = 10)));
        Assert.Equal(ErrorCodes.ValidationFailed, ex.Code);
    }

    [Fact]
    public void Qr_larger_than_label_is_rejected()
    {
        JsonObject o = Layout();
        o["qrSizeMm"] = 36;
        Assert.Throws<DomainException>(() => LabelService.ParseLayout(o));
    }

    [Fact]
    public void Grid_must_fit_the_page()
    {
        JsonObject o = Layout();
        o["columns"] = 4;
        Assert.Throws<DomainException>(() => LabelService.ParseLayout(o));
    }

    [Fact]
    public void Roll_ignores_grid_fields()
    {
        LabelLayout l = LabelService.ParseLayout(JsonX.Parse("{\"mode\":\"roll\",\"labelWidthMm\":50,\"labelHeightMm\":30,\"qrSizeMm\":20}"));
        Assert.True(l.Roll);
        Assert.Equal(1, l.PerPage);
    }
}

public static class JsonTestExtensions
{
    public static T Also<T>(this T o, Action<T> a) { a(o); return o; }
}

public class PdfTests
{
    [Fact]
    public void Font_covers_cyrillic_and_latin()
    {
        Assembly asm = typeof(LabelPdfRenderer).Assembly;
        using Stream s = asm.GetManifestResourceStream("fonts.NotoSans-Regular.ttf")!;
        using MemoryStream ms = new();
        s.CopyTo(ms);
        TrueTypeFont font = new(ms.ToArray());
        foreach (Rune r in "Резистор 10 кОм ЄЇІҐ є ESP32-C3 µΩ".EnumerateRunes().Where(r => r.Value != ' '))
            Assert.True(font.GlyphFor(r.Value) != 0, $"missing glyph for {r}");
        Assert.True(font.Measure("Резистор", 10) > 20);
    }

    [Fact]
    public void Labels_render_to_a_valid_looking_pdf_with_embedded_font()
    {
        LabelLayout layout = LabelService.ParseLayout(JsonX.Parse("{\"mode\":\"sheet\",\"labelWidthMm\":63.5,\"labelHeightMm\":38.1,\"columns\":3,\"rows\":7,\"qrSizeMm\":24,\"marginTopMm\":15,\"marginLeftMm\":7}"));
        List<LabelContent> labels = Enumerable.Range(0, 25).Select(i => new LabelContent("L", ShortCodes.Generate(), $"Шухляда {i} — дуже довга назва для перевірки переносу рядків", "Майстерня / Стелаж 2")).ToList();
        byte[] pdf = new LabelPdfRenderer().Render(labels, layout);
        string head = Encoding.Latin1.GetString(pdf, 0, 8);
        string text = Encoding.Latin1.GetString(pdf);
        Assert.StartsWith("%PDF-1.4", head);
        Assert.Contains("/FontFile2", text);
        Assert.Contains("/Subtype /Type0", text);
        Assert.Contains("%%EOF", text);
        Assert.Contains("/Count 2", text); // 25 labels, 21 per page
    }
}
