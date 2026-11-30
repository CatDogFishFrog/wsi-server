using System.Diagnostics;
using System.Net;
using System.Text.Json.Nodes;
using Wsi.Application.Search;
using Wsi.Domain;
using Xunit;

namespace Wsi.Tests;

public class RestartTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public async Task Seed_runs_once_and_data_survives_a_restart()
    {
        Api api = await server.LoginAsync();
        Guid mine = await api.NewItemAsync("Переживе перезапуск");
        List<JsonObject> before = await api.ChangesAsync();
        int Count(IEnumerable<JsonObject> c, string t) => c.Count(x => x.Str("entityType") == t);
        Assert.True(Count(before, "category") > 30);
        Assert.Equal(14, Count(before, "dimension"));
        Assert.Equal(9, Count(before, "uom"));
        long? rev = (await api.EntityAsync("item", mine))!.Long("rev");
        long? latest = (await api.GetOkAsync("/api/v1/status")).Long("latestRev");

        await server.RestartAsync(false);
        Api api2 = await server.LoginAsync();
        List<JsonObject> after = await api2.ChangesAsync();
        Assert.Equal(before.Count, after.Count);
        Assert.Equal(Count(before, "category"), Count(after, "category"));
        Assert.Equal(Count(before, "attributeDef"), Count(after, "attributeDef"));
        Assert.Equal(rev, (await api2.EntityAsync("item", mine))!.Long("rev"));
        Assert.Equal(latest, (await api2.GetOkAsync("/api/v1/status")).Long("latestRev"));
        // search model is rebuilt from the database at start
        JsonObject found = await api2.PostOkAsync("/api/v1/search/items", JsonX.Parse("{\"query\":{\"text\":\"переживе перезапуск\"}}"));
        Assert.Equal(1, found.Long("total"));
    }

    [Fact]
    public async Task Seed_reference_data_matches_the_specification()
    {
        Api api = await server.LoginAsync();
        List<JsonObject> units = await api.LiveAsync("measureUnit");
        List<JsonObject> dims = await api.LiveAsync("dimension");
        JsonObject ohm = dims.First(d => d.Str("name") == "Опір");
        JsonObject baseUnit = units.First(u => u.GuidOf("id") == ohm.GuidOf("baseUnitId"));
        Assert.Equal("Ω", baseUnit.Str("symbol"));
        Assert.Equal("1", baseUnit.Str("factor"));
        Assert.Equal("1000", units.First(u => u.Str("symbol") == "kΩ").Str("factor"));
        Assert.Equal("0.000000000001", units.First(u => u.Str("symbol") == "pF").Str("factor"));
        Assert.Equal("25.4", units.First(u => u.Str("symbol") == "in").Str("factor"));
        List<JsonObject> cats = await api.LiveAsync("category");
        JsonObject esp = cats.First(c => c.Str("name") == "ESP");
        Assert.Contains("ESP32", esp.Strings("aliases"));
        JsonObject parent = cats.First(c => c.GuidOf("id") == esp.GuidOf("parentId"));
        Assert.Equal("Мікроконтролери та плати", parent.Str("name"));
        JsonObject tools = cats.First(c => c.Str("name") == "Інструменти");
        Assert.Equal("unit", tools.Str("defaultTrackingMode"));
        JsonObject wires = cats.First(c => c.Str("name") == "Дроти й кабелі");
        Assert.Equal("м", (await api.LiveAsync("uom")).First(u => u.GuidOf("id") == wires.GuidOf("defaultUomId")).Str("symbol"));
        List<JsonObject> defs = await api.LiveAsync("attributeDef");
        JsonObject chip = defs.First(d => d.GuidOf("categoryId") == esp.GuidOf("id") && d.Str("name") == "Чип");
        Assert.Equal("enum", chip.Str("dataType"));
        Assert.True(chip.Bool("isKey"));
        Assert.Contains("ESP32-C3", chip.Arr("options")!.Cast<JsonObject>().Select(o => o.Str("label")!).ToList());
        Assert.Contains(defs, d => d.GuidOf("categoryId") == parent.GuidOf("id") && d.Str("name") == "Логіка (напруга)");
    }
}

public class PasswordChangeTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public async Task Changing_the_password_invalidates_every_token()
    {
        Api api = await server.LoginAsync();
        Assert.Equal(HttpStatusCode.OK, (await api.SendAsync(HttpMethod.Get, "/api/v1/status")).Status);
        string oldToken = api.Http.DefaultRequestHeaders.Authorization!.Parameter!;
        await server.RestartAsync(false, "another-password");
        Api stale = new(server.BaseUrl);
        stale.SetToken(oldToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await stale.SendAsync(HttpMethod.Get, "/api/v1/status")).Status);
        Api anon = new(server.BaseUrl);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.SendAsync(HttpMethod.Post, "/api/v1/auth/login", JsonX.Parse($"{{\"password\":\"{TestServer.Password}\"}}"))).Status);
        Api fresh = await server.LoginAsync();
        Assert.Equal(HttpStatusCode.OK, (await fresh.SendAsync(HttpMethod.Get, "/api/v1/status")).Status);
    }
}

public class ConvergenceTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public async Task Two_clients_writing_at_once_end_up_with_the_same_state()
    {
        Api a = await server.LoginAsync();
        Api b = await server.LoginAsync();
        Guid shared = await a.NewItemAsync("Спільний предмет");
        List<Guid> locsA = new();
        List<Guid> locsB = new();
        Task workA = Task.Run(async () =>
        {
            for (int i = 0; i < 15; i++)
            {
                locsA.Add(await a.NewLocationAsync("A-" + i));
                await a.UpdateOkAsync("item", shared, JsonX.Parse($"{{\"manufacturer\":\"A{i}\"}}"));
            }
        }, TestContext.Current.CancellationToken);
        Task workB = Task.Run(async () =>
        {
            for (int i = 0; i < 15; i++)
            {
                locsB.Add(await b.NewLocationAsync("B-" + i));
                await b.UpdateOkAsync("item", shared, JsonX.Parse($"{{\"mpn\":\"B{i}\"}}"));
            }
        }, TestContext.Current.CancellationToken);
        await Task.WhenAll(workA, workB);
        List<JsonObject> fromA = await a.ChangesAsync();
        List<JsonObject> fromB = await b.ChangesAsync();
        Assert.Equal(fromA.Select(c => c.ToJsonString()).ToList(), fromB.Select(c => c.ToJsonString()).ToList());
        HashSet<string> live = fromA.Where(c => c.Str("entityType") == "location" && !c.Bool("deleted")).Select(c => c.Str("id")!).ToHashSet();
        foreach (Guid id in locsA.Concat(locsB)) Assert.Contains(id.ToString(), live);
        JsonObject item = (await a.EntityAsync("item", shared))!;
        Assert.Equal("A14", item.Str("manufacturer"));
        Assert.Equal("B14", item.Str("mpn"));
    }
}

public class SearchPerformanceTests
{
    [Fact]
    public void Text_search_over_20000_items_stays_under_100_ms()
    {
        Random rnd = new(42);
        string[] words = ["резистор", "конденсатор", "транзистор", "діод", "світлодіод", "ESP32", "ESP8266", "Arduino", "Nano", "плата", "модуль",
            "датчик", "температури", "вологості", "реле", "контактор", "батарея", "акумулятор", "зарядка", "кабель", "USB", "Type-C", "роз'єм",
            "термоусадка", "гвинт", "гайка", "шайба", "стійка", "радіатор", "вентилятор", "MOSFET", "IRF540", "LM7805", "NE555", "STM32F103",
            "BMS", "4S", "30A", "LiFePO4", "18650", "10кОм", "100нФ", "4.7µF", "0603", "0805", "SMD", "THT", "чорний", "червоний", "синій"];
        CatalogModel model = new();
        DateTime now = DateTime.UtcNow;
        Guid[] cats = Enumerable.Range(0, 60).Select(_ => Guid.NewGuid()).ToArray();
        foreach ((Guid c, int i) in cats.Select((c, i) => (c, i)))
            model.Apply(EntityTypes.Category, c, new Entity { Type = EntityTypes.Category, Id = c, CreatedAt = now, UpdatedAt = now, Data = JsonX.Parse($"{{\"name\":\"Категорія {i}\",\"parentId\":null,\"aliases\":[\"cat{i}\"]}}") });
        for (int i = 0; i < 20_000; i++)
        {
            Guid id = Guid.NewGuid();
            string name = string.Join(' ', Enumerable.Range(0, 3).Select(_ => words[rnd.Next(words.Length)])) + " " + rnd.Next(1000);
            JsonObject d = JsonX.Parse($"{{\"name\":\"{name}\",\"aliases\":[\"{words[rnd.Next(words.Length)]} {words[rnd.Next(words.Length)]}\"],\"categoryId\":\"{cats[rnd.Next(cats.Length)]}\",\"tagIds\":[],\"trackingMode\":\"quantity\",\"mpn\":\"M{rnd.Next(100000)}\",\"attributes\":{{}}}}");
            model.Apply(EntityTypes.Item, id, new Entity { Type = EntityTypes.Item, Id = id, CreatedAt = now, UpdatedAt = now, Data = d });
            Guid se = Guid.NewGuid();
            model.Apply(EntityTypes.StockEntry, se, new Entity { Type = EntityTypes.StockEntry, Id = se, CreatedAt = now, UpdatedAt = now, Data = JsonX.Parse($"{{\"itemId\":\"{id}\",\"locationId\":null,\"quantity\":\"{rnd.Next(1, 100)}\"}}") });
        }
        SearchService svc = new(model);
        Stopwatch sw = Stopwatch.StartNew();
        svc.SearchItems(new ItemQuery { Text = "warmup" }, 50, 0);
        long build = sw.ElapsedMilliseconds;

        string[] queries = ["резистор", "esp32", "есп32 плата", "термоусадка чорний", "resistor 10", "4s 30a bms", "конденсатр", "акумулятор 18650",
            "usb type", "mosfet irf", "датчк темп", "100нф 0603", "радіатор", "m5", "cat7", "led"];
        List<double> times = new();
        foreach (string q in queries.Concat(queries).Concat(queries))
        {
            sw.Restart();
            (int total, List<Hit> hits) = svc.SearchItems(new ItemQuery { Text = q }, 50, 0);
            times.Add(sw.Elapsed.TotalMilliseconds);
            Assert.True(hits.Count <= 50);
        }
        // a single change makes the next query rebuild only the affected document and the postings
        Guid changed = Guid.NewGuid();
        model.Apply(EntityTypes.Item, changed, new Entity { Type = EntityTypes.Item, Id = changed, CreatedAt = now, UpdatedAt = now, Data = JsonX.Parse("{\"name\":\"Новий предмет після змін\",\"trackingMode\":\"quantity\"}") });
        sw.Restart();
        (int Total, List<Hit> Hits) afterChange = svc.SearchItems(new ItemQuery { Text = "новий предмет після" }, 50, 0);
        long rebuild = sw.ElapsedMilliseconds;
        Assert.Equal(changed, afterChange.Hits[0].Id);
        Console.WriteLine($"    first query after a change (incremental rebuild): {rebuild} ms");
        Assert.True(rebuild < 1500, "rebuild after a single change must stay well below two seconds");
        times.Sort();
        Console.WriteLine($"    index build {build} ms; query avg {times.Average():0.0} ms, p95 {times[(int)(times.Count * 0.95)]:0.0} ms, max {times[^1]:0.0} ms");
        Assert.True(times[(int)(times.Count * 0.95)] < 100, "p95 query time must stay below 100 ms");
    }
}
