using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Wsi.Domain;
using Xunit;

namespace Wsi.Tests;

public class SearchApiVectorTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public async Task Appendix_A_vectors_hold_through_the_http_api()
    {
        Api api = await server.LoginAsync();
        Guid tag = Guid.NewGuid();
        await api.AppliedAsync(Api.Upsert("tag", tag, JsonX.Parse("{\"name\":\"wifi\"}")));
        Dictionary<string, Guid> ids = new()
        {
            ["I1"] = await api.NewItemAsync("ESP32-C3 SuperMini", extra: JsonX.Parse($"{{\"tagIds\":[\"{tag}\"]}}")),
            ["I2"] = await api.NewItemAsync("ESP8266 NodeMCU"),
            ["I3"] = await api.NewItemAsync("BMS 4S 30A", extra: JsonX.Parse("{\"aliases\":[\"плата захисту акумулятора\"]}")),
            ["I4"] = await api.NewItemAsync("Термоусадка 3 мм чорна", extra: JsonX.Parse("{\"aliases\":[\"heat shrink\"]}")),
            ["I5"] = await api.NewItemAsync("Резистор 10 кОм 0603"),
        };
        Dictionary<Guid, string> byId = ids.ToDictionary(kv => kv.Value, kv => kv.Key);
        (string Query, string Expected)[] cases = new (string Query, string Expected)[]
        {
            ("esp32", "I1"), ("esp", "I1,I2"), ("есп32", "I1"), ("4s 30a", "I3"), ("термоусадка", "I4"), ("termousadka", "I4"),
            ("термоусодка", "I4"), ("heat shrink", "I4"), ("resistor", "I5"), ("esp32 мм", ""), ("захисту", "I3"),
        };
        foreach ((string query, string expected) in cases)
        {
            JsonObject res = await api.PostOkAsync("/api/v1/search/items", JsonX.Parse($"{{\"query\":{{\"text\":\"{query}\"}}}}"));
            string got = string.Join(",", res.Arr("hits")!.Cast<JsonObject>().Select(h => byId[Guid.Parse(h.Str("itemId")!)]));
            Assert.Equal(expected, got);
            Assert.Equal(res.Arr("hits")!.Count, res.Long("total"));
        }
    }

    [Fact]
    public async Task Changes_are_visible_to_search_immediately()
    {
        Api api = await server.LoginAsync();
        Guid id = await api.NewItemAsync("Унікальнийпошуковийтермін");
        JsonObject found = await api.PostOkAsync("/api/v1/search/items", JsonX.Parse("{\"query\":{\"text\":\"унікальнийпошуковийтермін\"}}"));
        Assert.Equal(1, found.Long("total"));
        await api.AppliedAsync(Api.Delete("item", id));
        JsonObject gone = await api.PostOkAsync("/api/v1/search/items", JsonX.Parse("{\"query\":{\"text\":\"унікальнийпошуковийтермін\"}}"));
        Assert.Equal(0, gone.Long("total"));
        await api.AppliedAsync(Api.Restore("item", id));
        Assert.Equal(1, (await api.PostOkAsync("/api/v1/search/items", JsonX.Parse("{\"query\":{\"text\":\"унікальнийпошуковийтермін\"}}"))).Long("total"));
    }
}

public class SearchFilterTests(TestServer server) : IClassFixture<TestServer>
{
    private static JsonObject J(string json) => JsonX.Parse(json);

    private static async Task<List<Guid>> Query(Api api, string queryJson, string extra = "")
    {
        JsonObject res = await api.PostOkAsync("/api/v1/search/items", J($"{{\"query\":{queryJson}{extra}}}"));
        return res.Arr("hits")!.Cast<JsonObject>().Select(h => Guid.Parse(h.Str("itemId")!)).ToList();
    }

    [Fact]
    public async Task Category_filter_includes_subcategories_unless_disabled()
    {
        Api api = await server.LoginAsync();
        Guid root = await api.NewCategoryAsync("Фільтр-корінь");
        Guid child = await api.NewCategoryAsync("Фільтр-дитина", root);
        Guid inRoot = await api.NewItemAsync("Кат корінь", extra: J($"{{\"categoryId\":\"{root}\"}}"));
        Guid inChild = await api.NewItemAsync("Кат дитина", extra: J($"{{\"categoryId\":\"{child}\"}}"));
        Guid none = await api.NewItemAsync("Кат нема");
        List<Guid> all = await Query(api, $"{{\"categoryIds\":[\"{root}\"]}}");
        Assert.Equal(new[] { inRoot, inChild }.OrderBy(x => x), all.OrderBy(x => x));
        List<Guid> only = await Query(api, $"{{\"categoryIds\":[\"{root}\"],\"includeSubcategories\":false}}");
        Assert.Equal(new[] { inRoot }, only);
        Assert.Contains(none, await Query(api, "{\"hasCategory\":false}"));
        Assert.DoesNotContain(inRoot, await Query(api, "{\"hasCategory\":false}"));
    }

    [Fact]
    public async Task Stock_modes_filter_by_derived_totals()
    {
        Api api = await server.LoginAsync();
        Guid loc = await api.NewLocationAsync("Склад фільтрів");
        Guid low = await api.NewItemAsync("Мало", extra: J("{\"minStock\":\"5\"}"));
        Guid plenty = await api.NewItemAsync("Багато", extra: J("{\"minStock\":\"5\"}"));
        Guid empty = await api.NewItemAsync("Порожній");
        Guid negative = await api.NewItemAsync("Мінусовий");
        Guid incoming = await api.NewItemAsync("Очікуваний");
        await api.AppliedAsync(Api.Stock(low, "in", "3", to: loc, reason: "other"));
        await api.AppliedAsync(Api.Stock(plenty, "in", "50", to: loc, reason: "other"));
        await api.AppliedAsync(Api.Stock(negative, "out", "2", from: loc, reason: "lost"));
        await api.AppliedAsync(Api.Upsert("purchaseLine", Guid.NewGuid(), J($"{{\"itemId\":\"{incoming}\",\"quantity\":\"4\",\"status\":\"ordered\"}}")));

        List<Guid> lowHits = await Query(api, "{\"stock\":\"low\"}");
        Assert.Contains(low, lowHits);
        Assert.DoesNotContain(plenty, lowHits);
        Assert.Contains(empty, await Query(api, "{\"stock\":\"out_of_stock\"}")); // no minStock set -> not low
        Assert.DoesNotContain(empty, lowHits);
        List<Guid> inStock = await Query(api, "{\"stock\":\"in_stock\"}");
        Assert.Contains(plenty, inStock);
        Assert.DoesNotContain(negative, inStock);
        Assert.Equal(new[] { negative }, await Query(api, "{\"stock\":\"negative\"}"));
        Assert.Equal(new[] { incoming }, await Query(api, "{\"stock\":\"incoming\"}"));
    }

    [Fact]
    public async Task Location_and_tag_filters()
    {
        Api api = await server.LoginAsync();
        Guid shelf = await api.NewLocationAsync("Полиця фільтр");
        Guid box = await api.NewLocationAsync("Коробка фільтр", shelf);
        Guid t1 = Guid.NewGuid();
        Guid t2 = Guid.NewGuid();
        await api.AppliedAsync(Api.Upsert("tag", t1, J("{\"name\":\"фільтр-тег-1\"}")));
        await api.AppliedAsync(Api.Upsert("tag", t2, J("{\"name\":\"фільтр-тег-2\"}")));
        Guid a = await api.NewItemAsync("Лок A", extra: J($"{{\"tagIds\":[\"{t1}\",\"{t2}\"]}}"));
        Guid b = await api.NewItemAsync("Лок B", extra: J($"{{\"tagIds\":[\"{t1}\"]}}"));
        await api.AppliedAsync(Api.Stock(a, "in", "1", to: box, reason: "other"));
        Assert.Equal(new[] { a }, await Query(api, $"{{\"locationIds\":[\"{shelf}\"]}}"));
        Assert.Empty(await Query(api, $"{{\"locationIds\":[\"{shelf}\"],\"includeSublocations\":false}}"));
        Assert.Contains(b, await Query(api, "{\"hasLocation\":false}"));
        Assert.DoesNotContain(a, await Query(api, "{\"hasLocation\":false}"));
        Assert.Equal(new[] { a }, await Query(api, $"{{\"tagIds\":[\"{t1}\",\"{t2}\"],\"tagMode\":\"all\"}}"));
        Assert.Equal(new[] { a, b }.OrderBy(x => x), (await Query(api, $"{{\"tagIds\":[\"{t1}\",\"{t2}\"],\"tagMode\":\"any\"}}")).OrderBy(x => x));
    }

    [Fact]
    public async Task Attribute_range_uses_unit_conversion_and_enum_in_filters()
    {
        Api api = await server.LoginAsync();
        Guid cat = await api.NewCategoryAsync("Резистори фільтр");
        Guid dim = (await api.LiveAsync("dimension")).First(d => d.Str("name") == "Опір").GuidOf("id")!.Value;
        List<JsonObject> units = await api.LiveAsync("measureUnit");
        Guid kohm = units.First(u => u.Str("symbol") == "kΩ").GuidOf("id")!.Value;
        Guid ohm = units.First(u => u.Str("symbol") == "Ω").GuidOf("id")!.Value;
        Guid defR = Guid.NewGuid();
        Guid defT = Guid.NewGuid();
        Guid o1 = Guid.NewGuid();
        Guid o2 = Guid.NewGuid();
        await api.AppliedAsync(Api.Upsert("attributeDef", defR, J($"{{\"categoryId\":\"{cat}\",\"name\":\"Опір\",\"dataType\":\"number\",\"dimensionId\":\"{dim}\",\"sortOrder\":1}}")));
        await api.AppliedAsync(Api.Upsert("attributeDef", defT, J($"{{\"categoryId\":\"{cat}\",\"name\":\"Тип\",\"dataType\":\"enum\",\"options\":[{{\"id\":\"{o1}\",\"label\":\"плівка\",\"sortOrder\":1}},{{\"id\":\"{o2}\",\"label\":\"дріт\",\"sortOrder\":2}}],\"sortOrder\":2}}")));
        Guid r47k = await api.NewItemAsync("R 4.7k", extra: J($"{{\"categoryId\":\"{cat}\",\"attributes\":{{\"{defR}\":{{\"amount\":\"4.7\",\"unitId\":\"{kohm}\"}},\"{defT}\":{{\"optionId\":\"{o1}\"}}}}}}"));
        Guid r220 = await api.NewItemAsync("R 220", extra: J($"{{\"categoryId\":\"{cat}\",\"attributes\":{{\"{defR}\":{{\"amount\":\"220\",\"unitId\":\"{ohm}\"}},\"{defT}\":{{\"optionId\":\"{o2}\"}}}}}}"));
        Guid rNone = await api.NewItemAsync("R без опору", extra: J($"{{\"categoryId\":\"{cat}\"}}"));

        Assert.Equal(new[] { r47k }, await Query(api, $"{{\"categoryIds\":[\"{cat}\"],\"attributes\":[{{\"attributeDefId\":\"{defR}\",\"op\":\"range\",\"min\":\"1\",\"unitId\":\"{kohm}\"}}]}}"));
        Assert.Equal(new[] { r220 }, await Query(api, $"{{\"categoryIds\":[\"{cat}\"],\"attributes\":[{{\"attributeDefId\":\"{defR}\",\"op\":\"range\",\"max\":\"1\",\"unitId\":\"{kohm}\"}}]}}"));
        Assert.Empty(await Query(api, $"{{\"attributes\":[{{\"attributeDefId\":\"{defR}\",\"op\":\"range\",\"min\":\"100\",\"max\":\"5\",\"unitId\":\"{kohm}\"}}]}}"));
        Assert.Equal(new[] { r220 }, await Query(api, $"{{\"attributes\":[{{\"attributeDefId\":\"{defT}\",\"op\":\"in\",\"optionIds\":[\"{o2}\"]}}]}}"));
        Assert.Equal(new[] { r47k }, await Query(api, $"{{\"attributes\":[{{\"attributeDefId\":\"{defR}\",\"op\":\"eq\",\"value\":\"4700\",\"unitId\":\"{ohm}\"}}]}}"));
        // sorting by attribute: numeric by base value, items without the attribute last
        List<Guid> asc = await Query(api, $"{{\"categoryIds\":[\"{cat}\"],\"sort\":[{{\"field\":\"attribute\",\"attributeDefId\":\"{defR}\",\"dir\":\"asc\"}}]}}");
        Assert.Equal(new[] { r220, r47k, rNone }, asc);
        List<Guid> desc = await Query(api, $"{{\"categoryIds\":[\"{cat}\"],\"sort\":[{{\"field\":\"attribute\",\"attributeDefId\":\"{defR}\",\"dir\":\"desc\"}}]}}");
        Assert.Equal(new[] { r47k, r220, rNone }, desc);
    }

    [Fact]
    public async Task Sorting_is_natural_and_paging_reports_the_total()
    {
        Api api = await server.LoginAsync();
        Guid cat = await api.NewCategoryAsync("Сортування");
        Dictionary<string, Guid> ids = new();
        foreach (string n in new[] { "Деталь 10", "Деталь 2", "деталь 1", "Деталь 20" })
            ids[n] = await api.NewItemAsync(n, extra: J($"{{\"categoryId\":\"{cat}\"}}"));
        List<Guid> sorted = await Query(api, $"{{\"categoryIds\":[\"{cat}\"],\"sort\":[{{\"field\":\"name\",\"dir\":\"asc\"}}]}}");
        Assert.Equal(new[] { ids["деталь 1"], ids["Деталь 2"], ids["Деталь 10"], ids["Деталь 20"] }, sorted);
        JsonObject page = await api.PostOkAsync("/api/v1/search/items", J($"{{\"query\":{{\"categoryIds\":[\"{cat}\"],\"sort\":[{{\"field\":\"name\",\"dir\":\"desc\"}}]}},\"limit\":2,\"offset\":1}}"));
        Assert.Equal(4, page.Long("total"));
        Assert.Equal(new[] { ids["Деталь 10"], ids["Деталь 2"] }, page.Arr("hits")!.Cast<JsonObject>().Select(h => Guid.Parse(h.Str("itemId")!)).ToArray());
    }

    [Fact]
    public async Task Tracking_mode_condition_draft_and_project_filters()
    {
        Api api = await server.LoginAsync();
        Guid unit = await api.NewItemAsync("Тестер одиничний", "unit");
        Guid inst = Guid.NewGuid();
        await api.AppliedAsync(Api.Upsert("instance", inst, J($"{{\"itemId\":\"{unit}\",\"condition\":\"faulty\"}}")));
        Guid draft = await api.NewItemAsync("Чернетка пошуку", extra: J("{\"isDraft\":true}"));
        Guid p = await api.NewProjectAsync("Проєкт фільтр");
        Guid qty = await api.NewItemAsync("У проєкті");
        Guid loc = await api.NewLocationAsync("Звідки фільтр");
        await api.AppliedAsync(Api.Stock(qty, "in", "2", to: loc, reason: "other"));
        await api.AppliedAsync(Api.Stock(qty, "to_project", "1", from: loc, project: p));
        Assert.Contains(unit, await Query(api, "{\"trackingMode\":\"unit\"}"));
        Assert.DoesNotContain(qty, await Query(api, "{\"trackingMode\":\"unit\"}"));
        Assert.Contains(unit, await Query(api, "{\"conditions\":[\"faulty\"]}"));
        Assert.DoesNotContain(unit, await Query(api, "{\"conditions\":[\"new\"]}"));
        Assert.Equal(new[] { draft }, await Query(api, "{\"isDraft\":true}"));
        Assert.Equal(new[] { qty }, await Query(api, $"{{\"projectIds\":[\"{p}\"]}}"));
    }

    [Fact]
    public async Task Invalid_queries_are_validation_errors()
    {
        Api api = await server.LoginAsync();
        ApiResponse r = await api.SendAsync(HttpMethod.Post, "/api/v1/search/items", J("{\"query\":{\"stock\":\"bogus\"}}"));
        Assert.Equal(HttpStatusCode.BadRequest, r.Status);
        Assert.Equal("validation_failed", r.Body!["code"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.BadRequest, (await api.SendAsync(HttpMethod.Post, "/api/v1/search/items", J("{\"query\":{},\"limit\":0}"))).Status);
    }

    [Fact]
    public async Task Global_search_finds_locations_and_projects_and_recognises_codes()
    {
        Api api = await server.LoginAsync();
        Guid loc = await api.NewLocationAsync("Глобальна шафа");
        Guid proj = await api.NewProjectAsync("Глобальний проєкт");
        string code = (await api.EntityAsync("location", loc))!.Str("shortCode")!;
        JsonObject r = await api.GetOkAsync("/api/v1/search/global?q=" + Uri.EscapeDataString("глобальна"));
        Assert.Equal(loc.ToString(), ((JsonObject)r.Arr("locations")![0]!).Str("id"));
        JsonObject r2 = await api.GetOkAsync("/api/v1/search/global?q=" + Uri.EscapeDataString("глобальний"));
        Assert.Equal(proj.ToString(), ((JsonObject)r2.Arr("projects")![0]!).Str("id"));

        foreach (string q in new[] { $"WSI1:L:{code}", code, code[..4].ToLowerInvariant() + "-" + code[4..].ToLowerInvariant() })
        {
            JsonObject m = (await api.GetOkAsync("/api/v1/search/global?q=" + Uri.EscapeDataString(q))).Obj("codeMatch")!;
            Assert.Equal("location", m.Str("kind"));
            Assert.Equal(loc.ToString(), m.Str("id"));
        }
        Assert.Null((await api.GetOkAsync($"/api/v1/search/global?q=WSI1:P:{code}"))["codeMatch"]);
        Assert.Null((await api.GetOkAsync("/api/v1/search/global?q=ZZZZ-ZZZZ"))["codeMatch"]);
        JsonObject empty = await api.GetOkAsync("/api/v1/search/global?q=");
        Assert.Empty(empty.Arr("items")!);
    }
}

public class ImportExportTests(TestServer server) : IClassFixture<TestServer>
{
    private static JsonObject J(string json) => JsonX.Parse(json);

    private static byte[] Cp1251(string text)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(1251).GetBytes(text);
    }

    private static Task<ApiResponse> UploadCsv(Api api, byte[] bytes) =>
        api.SendAsync(HttpMethod.Post, "/api/v1/imports", null, r =>
        {
            r.Content = new ByteArrayContent(bytes);
            r.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/csv");
            r.Headers.Add("X-File-Name", Uri.EscapeDataString("склад.csv"));
        });

    [Fact]
    public async Task Cp1251_semicolon_file_is_previewed_mapped_and_imported_with_row_errors()
    {
        Api api = await server.LoginAsync();
        Guid cat = await api.NewCategoryAsync("Імпорт-кат");
        Guid dim = (await api.LiveAsync("dimension")).First(d => d.Str("name") == "Опір").GuidOf("id")!.Value;
        Guid kohm = (await api.LiveAsync("measureUnit")).First(u => u.Str("symbol") == "kΩ").GuidOf("id")!.Value;
        Guid def = Guid.NewGuid();
        await api.AppliedAsync(Api.Upsert("attributeDef", def, J($"{{\"categoryId\":\"{cat}\",\"name\":\"Опір\",\"dataType\":\"number\",\"dimensionId\":\"{dim}\",\"sortOrder\":1}}")));

        string csv = "Назва;Кількість;Од.;Місце;Категорія;Теги;Виробник;MPN;Нотатки;Стан;Мін;Опір\r\n" +
                     "Імп Резистор 4.7к;100;шт;Імп склад > Стелаж 1;Імпорт > Пасивні;smd, імп-тег;Yageo;RC0603;\"рядок;з крапкою з комою\";new;20;4,7\r\n" +
                     "Імп Дріт;2,5;м;Імп склад > Стелаж 2;Імпорт > Дроти;;;;;;;\r\n" +
                     ";;;;;;;;;;;\r\n" +
                     "Імп Погана кількість;abc;шт;;;;;;;;;\r\n" +
                     "Імп Поганий стан;1;шт;;;;;;;broken-state;;\r\n" +
                     "Імп Без кількості;;;;;;;;;;;\r\n";
        ApiResponse up = await UploadCsv(api, Cp1251(csv));
        Assert.Equal(HttpStatusCode.OK, up.Status);
        JsonObject preview = (JsonObject)up.Body!;
        Assert.Equal(";", preview.Str("delimiter"));
        Assert.Equal("windows-1251", preview.Str("encoding"));
        Assert.Equal(7, preview.Long("rowCount"));
        List<JsonObject> columns = preview.Arr("columns")!.Cast<JsonObject>().ToList();
        Assert.Equal(12, columns.Count);
        Assert.Equal("Назва", columns[0].Str("name"));
        Assert.Equal("Імп Резистор 4.7к", columns[0].Arr("samples")![0]!.GetValue<string>());

        string? importId = preview.Str("importId");
        JsonObject body = J($"{{\"firstRowIsHeader\":true,\"mapping\":{{\"name\":0,\"quantity\":1,\"uom\":2,\"location\":3,\"category\":4,\"tags\":5,\"manufacturer\":6,\"mpn\":7,\"notes\":8,\"condition\":9,\"minStock\":10}},\"attributes\":[{{\"column\":11,\"attributeDefId\":\"{def}\",\"unitId\":\"{kohm}\"}}],\"options\":{{\"createMissingCategories\":true,\"createMissingLocations\":true,\"pathSeparator\":\">\",\"tagSeparator\":\",\",\"markAsDraft\":true}}}}");
        JsonObject commit = await api.PostOkAsync($"/api/v1/imports/{importId}/commit", body, HttpStatusCode.Accepted);
        JsonObject job = await api.WaitJobAsync(Guid.Parse(commit.Str("jobId")!));
        Assert.Equal("succeeded", job.Str("status"));
        JsonObject result = job.Obj("result")!;
        Assert.Equal(3, result.Long("created")); // resistor, wire, item without quantity
        Assert.Equal(1, result.Long("skipped")); // empty row
        List<JsonObject> errors = result.Arr("errors")!.Cast<JsonObject>().ToList();
        Assert.Equal(new long[] { 5, 6 }, errors.Select(e => e.Long("row")!.Value).OrderBy(x => x).ToArray());
        Assert.All(errors, e => Assert.True(e.Str("message")!.Length > 5));

        List<JsonObject> items = await api.LiveAsync("item");
        JsonObject r = items.Single(i => i.Str("name") == "Імп Резистор 4.7к");
        Assert.True(r.Bool("isDraft"));
        Assert.Equal("Yageo", r.Str("manufacturer"));
        Assert.Equal("RC0603", r.Str("mpn"));
        Assert.Equal("рядок;з крапкою з комою", r.Str("notes"));
        Assert.Equal("new", r.Str("condition"));
        Assert.Equal("20", r.Str("minStock"));
        Assert.Equal(2, r.Arr("tagIds")!.Count);
        Assert.Equal(4700.0, r.Obj("attributes")!.Obj(def.ToString())!["base"]!.GetValue<double>());
        Assert.Equal(100m, await api.TotalAsync(r.GuidOf("id")!.Value));
        JsonObject wire = items.Single(i => i.Str("name") == "Імп Дріт");
        Assert.Equal(2.5m, await api.TotalAsync(wire.GuidOf("id")!.Value));

        List<JsonObject> cats = await api.LiveAsync("category");
        JsonObject imp = cats.Single(c => c.Str("name") == "Імпорт");
        Assert.Equal(2, cats.Count(c => c.GuidOf("parentId") == imp.GuidOf("id")));
        Assert.Equal(r.GuidOf("categoryId"), cats.Single(c => c.Str("name") == "Пасивні").GuidOf("id"));
        List<JsonObject> locs = await api.LiveAsync("location");
        Assert.Equal(2, locs.Count(l => l.GuidOf("parentId") == locs.Single(x => x.Str("name") == "Імп склад").GuidOf("id")));
        JsonObject op = (await api.ChangesAsync()).Select(c => c.Obj("data")).Where(d => d?.Str("kind") == "in" && d.GuidOf("itemId") == r.GuidOf("id")).Single()!;
        Assert.Equal("system", op.Str("origin"));
        Assert.Equal("import", op.Str("deviceName"));
    }

    [Fact]
    public async Task Utf8_comma_file_with_unknown_category_reports_row_errors_when_creation_is_off()
    {
        Api api = await server.LoginAsync();
        string csv = "\uFEFFname,qty\nКомовий предмет,3\n\"Предмет, з комою\",1\n";
        ApiResponse up = await UploadCsv(api, Encoding.UTF8.GetBytes(csv));
        JsonObject preview = (JsonObject)up.Body!;
        Assert.Equal(",", preview.Str("delimiter"));
        Assert.Equal("utf-8-bom", preview.Str("encoding"));
        JsonObject commit = await api.PostOkAsync($"/api/v1/imports/{preview.Str("importId")}/commit", J("{\"firstRowIsHeader\":true,\"mapping\":{\"name\":0,\"quantity\":1,\"category\":0}}"), HttpStatusCode.Accepted);
        JsonObject job = await api.WaitJobAsync(Guid.Parse(commit.Str("jobId")!));
        Assert.Equal("succeeded", job.Str("status"));
        Assert.Equal(0, job.Obj("result")!.Long("created"));
        Assert.Equal(2, job.Obj("result")!.Arr("errors")!.Count);
    }

    [Fact]
    public async Task Invalid_mapping_and_unknown_imports_are_rejected()
    {
        Api api = await server.LoginAsync();
        ApiResponse up = await UploadCsv(api, Encoding.UTF8.GetBytes("a;b\n1;2\n"));
        string? id = ((JsonObject)up.Body!).Str("importId");
        ApiResponse noName = await api.SendAsync(HttpMethod.Post, $"/api/v1/imports/{id}/commit", J("{\"mapping\":{\"quantity\":1}}"));
        Assert.Equal(HttpStatusCode.BadRequest, noName.Status);
        ApiResponse badCol = await api.SendAsync(HttpMethod.Post, $"/api/v1/imports/{id}/commit", J("{\"mapping\":{\"name\":7}}"));
        Assert.Equal(HttpStatusCode.BadRequest, badCol.Status);
        ApiResponse unknownKey = await api.SendAsync(HttpMethod.Post, $"/api/v1/imports/{id}/commit", J("{\"mapping\":{\"name\":0,\"colour\":1}}"));
        Assert.Equal(HttpStatusCode.BadRequest, unknownKey.Status);
        ApiResponse missing = await api.SendAsync(HttpMethod.Post, $"/api/v1/imports/{Guid.NewGuid()}/commit", J("{\"mapping\":{\"name\":0}}"));
        Assert.Equal(HttpStatusCode.NotFound, missing.Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadCsv(api, [])).Status);
    }

    [Fact]
    public async Task Items_csv_export_has_bom_semicolons_and_derived_columns()
    {
        Api api = await server.LoginAsync();
        Guid shelf = await api.NewLocationAsync("Експорт полиця");
        Guid box = await api.NewLocationAsync("Експорт коробка", shelf);
        Guid tag = Guid.NewGuid();
        await api.AppliedAsync(Api.Upsert("tag", tag, J("{\"name\":\"експорт-тег\"}")));
        Guid cat = await api.NewCategoryAsync("Експорт-кат");
        Guid item = await api.NewItemAsync("Експорт; \"складний\" рядок", extra: J($"{{\"categoryId\":\"{cat}\",\"tagIds\":[\"{tag}\"],\"aliases\":[\"al1\",\"al2\"],\"minStock\":\"3\",\"manufacturer\":\"ACME\"}}"));
        await api.AppliedAsync(Api.Stock(item, "in", "7", to: box, reason: "other"));

        HttpResponseMessage resp = await api.Http.GetAsync("/api/v1/export/items.csv", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("text/csv", resp.Content.Headers.ContentType!.MediaType);
        byte[] bytes = await resp.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3).ToArray());
        string text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        List<string[]> rows = Application.CsvParser.Parse(text, ';');
        Assert.Equal("id;name;aliases;category;tags;trackingMode;total;uom;locations;minStock;condition;manufacturer;mpn;notes;shortCode",
            string.Join(";", rows[0]));
        string[] row = rows.Single(r => r[0] == item.ToString());
        Assert.Equal("Експорт; \"складний\" рядок", row[1]);
        Assert.Equal("al1, al2", row[2]);
        Assert.Equal("Експорт-кат", row[3]);
        Assert.Equal("експорт-тег", row[4]);
        Assert.Equal("7", row[6]);
        Assert.Equal("шт", row[7]);
        Assert.Equal("Експорт полиця > Експорт коробка: 7", row[8]);
        Assert.Equal(8, row[14].Length);
    }

    [Fact]
    public async Task Snapshot_contains_every_entity_type()
    {
        Api api = await server.LoginAsync();
        Guid id = await api.NewLocationAsync("Знімок");
        JsonObject snap = await api.GetOkAsync("/api/v1/export/snapshot.json");
        foreach (string t in EntityTypes.All) Assert.True(snap.ContainsKey(t), "missing " + t);
        Assert.Contains(id.ToString(), snap.Arr("location")!.Cast<JsonObject>().Select(o => o.Str("id")!).ToList());
        Assert.True(snap.Arr("uom")!.Count >= 9);
    }
}

public class LabelAndBackupTests(TestServer server) : IClassFixture<TestServer>
{
    private static JsonObject J(string json) => JsonX.Parse(json);
    private const string Sheet = "{\"mode\":\"sheet\",\"pageSize\":\"A4\",\"labelWidthMm\":63.5,\"labelHeightMm\":38.1,\"columns\":3,\"rows\":7,\"marginTopMm\":15,\"marginLeftMm\":7,\"gapXMm\":2.5,\"gapYMm\":0,\"qrSizeMm\":24,\"showName\":true,\"showPath\":true}";

    private async Task<(byte[] Pdf, string Code)> CreateLocationLabelPdfAsync()
    {
        Api api = await server.LoginAsync();
        Guid shelf = await api.NewLocationAsync("Майстерня");
        Guid box = await api.NewLocationAsync("Коробка з резисторами", shelf);
        string code = (await api.EntityAsync("location", box))!.Str("shortCode")!;
        JsonObject req = J($"{{\"layout\":{Sheet},\"targets\":[{{\"kind\":\"location\",\"id\":\"{box}\"}}],\"copies\":25}}");
        HttpResponseMessage resp = await api.Http.PostAsync("/api/v1/labels/pdf", new StringContent(req.ToJsonString(), Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("application/pdf", resp.Content.Headers.ContentType!.MediaType);
        return (await resp.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken), code);
    }

    [Fact]
    public async Task Labels_pdf_is_generated_with_the_expected_page_count()
    {
        (byte[] pdf, _) = await CreateLocationLabelPdfAsync();
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(pdf, 0, 5));
        Assert.Contains("/Count 2", Encoding.Latin1.GetString(pdf));
    }

    [Fact]
    public async Task Labels_pdf_contains_the_expected_text()
    {
        if (RunTool("pdftotext", "-v") is null)
            Assert.Skip("pdftotext is unavailable in the test host PATH; PDF text validation requires Poppler.");

        (byte[] pdf, string code) = await CreateLocationLabelPdfAsync();
        string path = Path.Combine(Path.GetTempPath(), "wsi-labels-" + Guid.NewGuid().ToString("N") + ".pdf");
        await File.WriteAllBytesAsync(path, pdf, TestContext.Current.CancellationToken);
        try
        {
            string? text = RunTool("pdftotext", $"-layout \"{path}\" -");
            Assert.NotNull(text);
            Assert.Contains("Коробка", text);
            Assert.Contains("резисторами", text);
            Assert.Contains("Майстерня", text);
            Assert.Contains(code[..4] + "-" + code[4..], text);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task Roll_mode_makes_one_page_per_label_and_all_target_kinds_work()
    {
        Api api = await server.LoginAsync();
        Guid loc = await api.NewLocationAsync("Рулон-місце");
        Guid proj = await api.NewProjectAsync("Рулон-проєкт");
        Guid item = await api.NewItemAsync("Рулон-предмет");
        JsonObject req = J($"{{\"layout\":{{\"mode\":\"roll\",\"labelWidthMm\":50,\"labelHeightMm\":30,\"qrSizeMm\":24}},\"targets\":[{{\"kind\":\"location\",\"id\":\"{loc}\"}},{{\"kind\":\"project\",\"id\":\"{proj}\"}},{{\"kind\":\"item\",\"id\":\"{item}\"}}]}}");
        HttpResponseMessage resp = await api.Http.PostAsync("/api/v1/labels/pdf", new StringContent(req.ToJsonString(), Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Contains("/Count 3", Encoding.Latin1.GetString(await resp.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task Invalid_label_requests_are_rejected_with_clear_errors()
    {
        Api api = await server.LoginAsync();
        Guid loc = await api.NewLocationAsync("Етикетка перевірка");
        string target = $"[{{\"kind\":\"location\",\"id\":\"{loc}\"}}]";
        async Task<ApiResponse> Post(string layout, string targets, string extra = "") =>
            await api.SendAsync(HttpMethod.Post, "/api/v1/labels/pdf", J($"{{\"layout\":{layout},\"targets\":{targets}{extra}}}"));

        ApiResponse small = await Post(Sheet.Replace("\"qrSizeMm\":24", "\"qrSizeMm\":10"), target);
        Assert.Equal(HttpStatusCode.BadRequest, small.Status);
        Assert.Equal("validation_failed", small.Body!["code"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(Sheet.Replace("\"qrSizeMm\":24", "\"qrSizeMm\":37"), target)).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(Sheet.Replace("\"columns\":3", "\"columns\":4"), target)).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(Sheet, "[]")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(Sheet, target, ",\"copies\":0")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(Sheet, target, ",\"copies\":101")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post("{\"mode\":\"fold\"}", target)).Status);
        ApiResponse ghost = await Post(Sheet, $"[{{\"kind\":\"location\",\"id\":\"{Guid.NewGuid()}\"}}]");
        Assert.Equal(HttpStatusCode.NotFound, ghost.Status);
        Assert.Equal("reference_not_found", ghost.Body!["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task Manual_backup_creates_a_restorable_dump_and_is_listed()
    {
        if (RunTool("pg_dump", "--version") is null)
            Assert.Skip("pg_dump is unavailable in the test host PATH; a PostgreSQL container does not expose its client tools to the Windows test process.");
        if (RunTool("pg_restore", "--version") is null)
            Assert.Skip("pg_restore is unavailable in the test host PATH; a PostgreSQL container does not expose its client tools to the Windows test process.");

        Api api = await server.LoginAsync();
        await api.NewLocationAsync("Для бекапу");
        ApiResponse start = await api.SendAsync(HttpMethod.Post, "/api/v1/backups");
        Assert.Equal(HttpStatusCode.Accepted, start.Status);
        JsonObject job = await api.WaitJobAsync(Guid.Parse(start.Body!["jobId"]!.GetValue<string>()));
        Assert.True(job.Str("status") == "succeeded", job.ToJsonString());
        string file = job.Obj("result")!.Str("fileName")!;
        Assert.Contains("wsi-", file);
        Assert.EndsWith(".dump", file, StringComparison.Ordinal);
        string path = Path.Combine(server.BackupsDir, file);
        Assert.True(File.Exists(path));
        List<JsonObject> list = (await api.GetOkAsync("/api/v1/backups")).Arr("backups")!.Cast<JsonObject>().ToList();
        Assert.Single(list, b => b.Str("kind") == "manual");
        Assert.True(list[0].Long("sizeBytes") > 0);
        string? toc = RunTool("pg_restore", $"--list \"{path}\"");
        Assert.NotNull(toc);
        Assert.Contains("entities", toc);
        JsonObject status = await api.GetOkAsync("/api/v1/status");
        Assert.NotNull(status["lastBackupAt"]);
    }

    private static string? RunTool(string tool, string args)
    {
        try
        {
            ProcessStartInfo psi = new(tool, args) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            using Process p = Process.Start(psi)!;
            string output = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return p.ExitCode == 0 ? output : null;
        }
        catch (System.ComponentModel.Win32Exception) { return null; }
    }
}
