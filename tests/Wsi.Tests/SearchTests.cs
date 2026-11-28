using System.Text.Json.Nodes;
using Wsi.Application.Search;
using Wsi.Domain;
using Xunit;

namespace Wsi.Tests;

/// <summary>Normative vectors of contract Appendix A (search algorithm 7.3).</summary>
public class SearchVectorTests
{
    private static readonly Guid TagWifi = Guid.NewGuid();
    private static readonly Guid[] ItemIds = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToArray();
    private static readonly string[] Names = ["I1", "I2", "I3", "I4", "I5"];

    private static SearchService Build()
    {
        CatalogModel model = new();
        DateTime now = DateTime.UtcNow;
        model.Apply(EntityTypes.Tag, TagWifi, new Entity { Type = EntityTypes.Tag, Id = TagWifi, Data = JsonX.Parse("{\"name\":\"wifi\"}"), CreatedAt = now, UpdatedAt = now });
        void Item(int i, string name, string aliases, string tags)
        {
            JsonObject d = JsonX.Parse($"{{\"name\":\"{name}\",\"aliases\":{aliases},\"tagIds\":{tags},\"trackingMode\":\"quantity\",\"attributes\":{{}}}}");
            model.Apply(EntityTypes.Item, ItemIds[i], new Entity { Type = EntityTypes.Item, Id = ItemIds[i], Data = d, CreatedAt = now, UpdatedAt = now });
        }
        Item(0, "ESP32-C3 SuperMini", "[]", $"[\"{TagWifi}\"]");
        Item(1, "ESP8266 NodeMCU", "[]", "[]");
        Item(2, "BMS 4S 30A", "[\"плата захисту акумулятора\"]", "[]");
        Item(3, "Термоусадка 3 мм чорна", "[\"heat shrink\"]", "[]");
        Item(4, "Резистор 10 кОм 0603", "[]", "[]");
        return new SearchService(model);
    }

    private static string[] Run(SearchService s, string q) =>
        s.SearchItems(new ItemQuery { Text = q }, 50, 0).Hits.Select(h => Names[Array.IndexOf(ItemIds, h.Id)]).ToArray();

    [Theory]
    [InlineData("esp32", "I1")]
    [InlineData("esp", "I1,I2")]
    [InlineData("есп32", "I1")]
    [InlineData("4s 30a", "I3")]
    [InlineData("термоусадка", "I4")]
    [InlineData("termousadka", "I4")]
    [InlineData("термоусодка", "I4")]
    [InlineData("heat shrink", "I4")]
    [InlineData("resistor", "I5")]
    [InlineData("esp32 мм", "")]
    [InlineData("захисту", "I3")]
    public void Appendix_A_query(string query, string expected)
    {
        string got = string.Join(",", Run(Build(), query));
        Assert.Equal(expected, got);
    }

    [Fact]
    public void Normalisation_vectors()
    {
        Assert.Equal("іжак", SearchText.N("Їжак"));
        Assert.Equal("иод", SearchText.N("Йод"));
        Assert.Equal("10 kohm", SearchText.N("10 kΩ"));
        Assert.Equal("4.7uf", SearchText.N("4.7µF"));
    }

    [Fact]
    public void Token_vectors()
    {
        Assert.Equal(new[] { "4.7", "4.7uf", "uf" }, SearchText.IndexTokens("4.7uf").OrderBy(x => x, StringComparer.Ordinal).ToArray());
        Assert.Equal(new[] { "3", "32", "c", "c3", "esp", "esp32" }, SearchText.IndexTokens("ESP32-C3").OrderBy(x => x, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void Transliteration_vectors()
    {
        Assert.Equal("esp32", SearchText.T("есп32"));
        Assert.Equal("termousadka", SearchText.T("термоусадка"));
        Assert.Equal("rezistor", SearchText.T("резистор"));
    }

    [Fact]
    public void Osa_counts_transpositions_as_one_edit()
    {
        Assert.Equal(1, SearchText.Osa("ab", "ba", 2));
        Assert.Equal(1, SearchText.Osa("resistor", "rezistor", 2));
        Assert.True(SearchText.Osa("esp32", "esp8266", 1) > 1);
    }

    [Fact]
    public void Name_prefix_gives_a_bonus_and_exact_beats_fuzzy()
    {
        SearchService s = Build();
        List<Hit> hits = s.SearchItems(new ItemQuery { Text = "esp32" }, 10, 0).Hits;
        Assert.Equal(15.0, hits[0].Score); // 10 (exact in name) + 5 (name starts with the query)
    }

    [Fact]
    public void Global_search_recognises_short_codes()
    {
        CatalogModel model = new();
        Guid id = Guid.NewGuid();
        DateTime now = DateTime.UtcNow;
        model.Apply(EntityTypes.Location, id, new Entity
        {
            Type = EntityTypes.Location, Id = id, ShortCode = "ABCD2345", CreatedAt = now, UpdatedAt = now,
            Data = JsonX.Parse("{\"name\":\"Шухляда 1\",\"parentId\":null}"),
        });
        SearchService s = new(model);
        Assert.Equal("location", s.Global("WSI1:L:ABCD2345", 10).Code!.Value.Kind);
        Assert.Equal(id, s.Global("abcd-2345", 10).Code!.Value.Id);
        Assert.Null(s.Global("WSI1:P:ABCD2345", 10).Code);
        Assert.Single(s.Global("шухляда", 10).Locations);
    }
}
