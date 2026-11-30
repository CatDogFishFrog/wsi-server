using System.Text.Json.Nodes;
using Wsi.Domain;
using Xunit;

namespace Wsi.Tests;

public class StockTests(TestServer server) : IClassFixture<TestServer>
{
    private static JsonObject J(string json) => JsonX.Parse(json);

    private static async Task<List<JsonObject>> OpsAsync(Api api, Guid item) =>
        (await api.ChangesAsync()).Where(c => c.Str("entityType") == "stockOperation" && !c.Bool("deleted") && c.Obj("data")!.GuidOf("itemId") == item)
            .OrderBy(c => c.Long("rev")).Select(c => c.Obj("data")!).ToList();

    private static async Task<decimal?> EntryAsync(Api api, Guid item, Guid? loc)
    {
        JsonObject? e = await api.EntityAsync("stockEntry", Ids.StockEntry(item, loc));
        return e?.Dec("quantity");
    }

    [Fact]
    public async Task In_out_move_count_maintain_entries_and_journal()
    {
        Api api = await server.LoginAsync();
        Guid item = await api.NewItemAsync("Резистор 10к");
        Guid a = await api.NewLocationAsync("Шухляда A");
        Guid b = await api.NewLocationAsync("Шухляда B");

        await api.AppliedAsync(Api.Stock(item, "in", "10", to: a, reason: "purchase"));
        Assert.Equal(10m, await EntryAsync(api, item, a));
        await api.AppliedAsync(Api.Stock(item, "out", "3", from: a, reason: "used"));
        Assert.Equal(7m, await EntryAsync(api, item, a));
        await api.AppliedAsync(Api.Stock(item, "move", "2", from: a, to: b));
        Assert.Equal(5m, await EntryAsync(api, item, a));
        Assert.Equal(2m, await EntryAsync(api, item, b));
        await api.AppliedAsync(Api.Stock(item, "count", "10", loc: b));
        Assert.Equal(10m, await EntryAsync(api, item, b));
        Assert.Equal(15m, await api.TotalAsync(item));

        List<JsonObject> ops = await OpsAsync(api, item);
        Assert.Equal(new[] { "in", "out", "move", "count" }, ops.Select(o => o.Str("kind")!).ToArray());
        Assert.Equal("2", ops[3].Str("previousQuantity"));
        Assert.Equal("purchase", ops[0].Str("reason"));
        Assert.Equal("client", ops[0].Str("origin"));
        Assert.Equal("Тестовий ПК", ops[0].Str("deviceName"));
        Assert.NotNull(ops[0]["recordedAt"]);

        JsonObject hist = await api.GetOkAsync($"/api/v1/history?entityType=item&entityId={item}");
        Assert.Contains(hist.Arr("entries")!, e => ((JsonObject)e!).Str("action") == "stock");
    }

    [Fact]
    public async Task Zero_quantity_tombstones_the_entry_and_it_is_revived_with_the_same_id()
    {
        Api api = await server.LoginAsync();
        Guid item = await api.NewItemAsync("Тимчасовий");
        Guid a = await api.NewLocationAsync("Місце");
        await api.AppliedAsync(Api.Stock(item, "in", "5", to: a, reason: "found"));
        Guid id = Ids.StockEntry(item, a);
        await api.AppliedAsync(Api.Stock(item, "out", "5", from: a, reason: "used"));
        JsonObject gone = (await api.ChangeAsync("stockEntry", id))!;
        Assert.True(gone.Bool("deleted"));
        Assert.Null(gone["data"]);
        await api.AppliedAsync(Api.Stock(item, "in", "4", to: a, reason: "found"));
        JsonObject back = (await api.ChangeAsync("stockEntry", id))!;
        Assert.False(back.Bool("deleted"));
        Assert.Equal("4", back.Obj("data")!.Str("quantity"));
    }

    [Fact]
    public async Task Stock_without_a_place_and_negative_quantities_are_allowed()
    {
        Api api = await server.LoginAsync();
        Guid item = await api.NewItemAsync("Без місця");
        await api.AppliedAsync(Api.Stock(item, "in", "2", reason: "other"));
        Assert.Equal(2m, await EntryAsync(api, item, null));
        await api.AppliedAsync(Api.Stock(item, "out", "5", reason: "lost"));
        Assert.Equal(-3m, await EntryAsync(api, item, null));
    }

    [Fact]
    public async Task Invalid_stock_operations_are_rejected_with_precise_codes()
    {
        Api api = await server.LoginAsync();
        Guid item = await api.NewItemAsync("Цілий");
        Guid meters = await api.NewItemAsync("Дріт", uom: "м");
        Guid unit = await api.NewItemAsync("Паяльник", "unit");
        Guid a = await api.NewLocationAsync("Куток");

        Assert.Equal("wrong_tracking_mode", (await api.OneAsync(Api.Stock(unit, "in", "1", to: a, reason: "other"))).Obj("error")!.Str("code"));
        Assert.Equal("rejected", (await api.OneAsync(Api.Stock(item, "in", "1.5", to: a, reason: "other"))).Str("status"));
        Assert.Equal("applied", (await api.OneAsync(Api.Stock(meters, "in", "1.5", to: a, reason: "other"))).Str("status"));
        Assert.Equal("rejected", (await api.OneAsync(Api.Stock(item, "in", "0", to: a, reason: "other"))).Str("status"));
        Assert.Equal("rejected", (await api.OneAsync(Api.Stock(item, "in", "1", to: a, reason: "bogus"))).Str("status"));
        Assert.Equal("rejected", (await api.OneAsync(Api.Stock(item, "in", "1", to: a))).Str("status")); // reason is required for in
        Assert.Equal("rejected", (await api.OneAsync(Api.Stock(item, "move", "1", from: a, to: a, reason: null))).Str("status"));
        Assert.Equal("rejected", (await api.OneAsync(Api.Stock(item, "move", "1", from: a, to: Guid.NewGuid()))).Str("status"));
        Assert.Equal("rejected", (await api.OneAsync(Api.Stock(item, "to_project", "1", from: a))).Str("status")); // projectId required
        Assert.Equal("rejected", (await api.OneAsync(Api.Stock(Guid.NewGuid(), "in", "1", to: a, reason: "other"))).Str("status"));
        Assert.Equal("applied", (await api.OneAsync(Api.Stock(item, "count", "0", loc: a))).Str("status")); // counted zero is valid
    }

    [Fact]
    public async Task Moving_to_and_from_a_project_tracks_the_project_line()
    {
        Api api = await server.LoginAsync();
        Guid item = await api.NewItemAsync("Конденсатор");
        Guid a = await api.NewLocationAsync("Склад");
        Guid p = await api.NewProjectAsync("Робот");
        await api.AppliedAsync(Api.Stock(item, "in", "10", to: a, reason: "purchase"));
        await api.AppliedAsync(Api.Stock(item, "to_project", "4", from: a, project: p));
        Assert.Equal(6m, await EntryAsync(api, item, a));
        JsonObject line = (await api.EntityAsync("projectLine", Ids.ProjectLine(p, item)))!;
        Assert.Equal("4", line.Str("assignedQuantity"));
        Assert.Null(line["plannedQuantity"]);
        await api.AppliedAsync(Api.Stock(item, "from_project", "1", to: a, project: p));
        Assert.Equal("3", (await api.EntityAsync("projectLine", Ids.ProjectLine(p, item)))!.Str("assignedQuantity"));
        Assert.Equal(7m, await EntryAsync(api, item, a));

        JsonObject del = await api.OneAsync(Api.Delete("project", p));
        Assert.Equal("not_empty", del.Obj("error")!.Str("code"));
        JsonObject delLine = await api.OneAsync(Api.Delete("projectLine", Ids.ProjectLine(p, item)));
        Assert.Equal("not_empty", delLine.Obj("error")!.Str("code"));
    }

    [Fact]
    public async Task Client_created_project_line_blocks_a_duplicate_for_the_same_pair()
    {
        Api api = await server.LoginAsync();
        Guid item = await api.NewItemAsync("Планований");
        Guid p = await api.NewProjectAsync("План");
        Guid line = Guid.NewGuid();
        await api.AppliedAsync(Api.Upsert("projectLine", line, J($"{{\"projectId\":\"{p}\",\"itemId\":\"{item}\",\"plannedQuantity\":\"5\"}}")));
        Assert.Equal("0", (await api.EntityAsync("projectLine", line))!.Str("assignedQuantity"));
        JsonObject dup = await api.OneAsync(Api.Upsert("projectLine", Guid.NewGuid(), J($"{{\"projectId\":\"{p}\",\"itemId\":\"{item}\"}}")));
        Assert.Equal("conflict", dup.Str("status"));
        JsonObject assigned = await api.OneAsync(Api.Upsert("projectLine", line, J("{\"assignedQuantity\":\"9\"}"), (await api.EntityAsync("projectLine", line))!.Long("rev")));
        Assert.Equal("rejected", assigned.Str("status")); // server-managed
        // moving stock into the project reuses the client created line
        Guid a = await api.NewLocationAsync("Звідки");
        await api.AppliedAsync(Api.Stock(item, "in", "3", to: a, reason: "other"));
        await api.AppliedAsync(Api.Stock(item, "to_project", "2", from: a, project: p));
        Assert.Equal("2", (await api.EntityAsync("projectLine", line))!.Str("assignedQuantity"));
    }

    [Fact]
    public async Task Unit_instances_write_automatic_journal_records_and_project_counts()
    {
        Api api = await server.LoginAsync();
        Guid item = await api.NewItemAsync("Осцилограф", "unit");
        Guid a = await api.NewLocationAsync("Стіл");
        Guid b = await api.NewLocationAsync("Шафа");
        Guid p = await api.NewProjectAsync("Ремонт");
        Guid inst = Guid.NewGuid();
        await api.AppliedAsync(Api.Upsert("instance", inst, J($"{{\"itemId\":\"{item}\",\"locationId\":\"{a}\",\"serialNumber\":\"SN1\"}}")));
        Assert.Equal("active", (await api.EntityAsync("instance", inst))!.Str("status"));
        await api.UpdateOkAsync("instance", inst, J($"{{\"locationId\":\"{b}\"}}"));
        await api.UpdateOkAsync("instance", inst, J($"{{\"locationId\":null,\"projectId\":\"{p}\"}}"));
        Assert.Equal("1", (await api.EntityAsync("projectLine", Ids.ProjectLine(p, item)))!.Str("assignedQuantity"));
        JsonObject both = await api.UpdateAsync("instance", inst, J($"{{\"locationId\":\"{a}\"}}"));
        Assert.Equal("rejected", both.Str("status")); // location and project are exclusive
        await api.UpdateOkAsync("instance", inst, J($"{{\"projectId\":null,\"locationId\":\"{a}\"}}"));
        await api.UpdateOkAsync("instance", inst, J("{\"status\":\"retired\"}"));

        List<JsonObject> ops = await OpsAsync(api, item);
        Assert.Equal(new[] { "unit_in", "unit_move", "unit_to_project", "unit_from_project", "unit_out" }, ops.Select(o => o.Str("kind")!).ToArray());
        Assert.All(ops, o => Assert.Equal(inst.ToString(), o.Str("instanceId")));
        Assert.Equal(b.ToString(), ops[2].Str("fromLocationId"));
        Assert.Equal(p.ToString(), ops[2].Str("projectId"));
        Assert.Equal("0", (await api.EntityAsync("projectLine", Ids.ProjectLine(p, item)))!.Str("assignedQuantity"));
    }

    [Fact]
    public async Task Instances_exist_only_for_unit_items()
    {
        Api api = await server.LoginAsync();
        Guid qty = await api.NewItemAsync("Кількісний");
        JsonObject r = await api.OneAsync(Api.Upsert("instance", Guid.NewGuid(), J($"{{\"itemId\":\"{qty}\"}}")));
        Assert.Equal("wrong_tracking_mode", r.Obj("error")!.Str("code"));
        Guid unit = await api.NewItemAsync("Одиничний", "unit");
        JsonObject stock = await api.OneAsync(Api.Stock(unit, "in", "1", reason: "other"));
        Assert.Equal("wrong_tracking_mode", stock.Obj("error")!.Str("code"));
    }

    [Fact]
    public async Task Receiving_an_order_partially_then_fully_updates_lines_and_stock()
    {
        Api api = await server.LoginAsync();
        Guid item = await api.NewItemAsync("Замовлений");
        Guid loc = await api.NewLocationAsync("Приймання");
        Guid line = Guid.NewGuid();
        await api.AppliedAsync(Api.Upsert("purchaseLine", line, J($"{{\"itemId\":\"{item}\",\"quantity\":\"10\",\"status\":\"ordered\",\"unitPrice\":{{\"amount\":\"2.5\",\"currency\":\"UAH\"}}}}")));

        Assert.Equal("rejected", (await api.OneAsync(Receive(line, "11", loc))).Str("status"));
        JsonObject part = await api.AppliedAsync(Receive(line, "4", loc));
        Assert.Equal("purchaseLine", part.Str("entityType"));
        Assert.Equal(4m, await api.TotalAsync(item));
        JsonObject original = (await api.EntityAsync("purchaseLine", line))!;
        Assert.Equal("6", original.Str("quantity"));
        Assert.Equal("ordered", original.Str("status"));
        JsonObject received = (await api.LiveAsync("purchaseLine")).Single(l => l.Str("status") == "received" && l.GuidOf("itemId") == item);
        Assert.Equal("4", received.Str("quantity"));
        Assert.NotNull(received["receivedOn"]);
        JsonObject op = (await OpsAsync(api, item)).Single();
        Assert.Equal("purchase", op.Str("reason"));
        Assert.Equal(received.Str("id"), op.Str("purchaseLineId"));

        await api.AppliedAsync(Receive(line, "6", loc));
        Assert.Equal(10m, await api.TotalAsync(item));
        Assert.Equal("received", (await api.EntityAsync("purchaseLine", line))!.Str("status"));
        Assert.Equal("rejected", (await api.OneAsync(Receive(line, "1", loc))).Str("status")); // no longer ordered
    }

    [Fact]
    public async Task Receiving_requires_an_item_and_the_ordered_status()
    {
        Api api = await server.LoginAsync();
        Guid line = Guid.NewGuid();
        await api.AppliedAsync(Api.Upsert("purchaseLine", line, J("{\"title\":\"Невідомий товар\",\"quantity\":\"2\",\"status\":\"ordered\"}")));
        JsonObject r = await api.OneAsync(Receive(line, "2", null));
        Assert.Equal("item_required", r.Obj("error")!.Str("code"));
        Guid item = await api.NewItemAsync("Ще не замовлений");
        Guid l2 = Guid.NewGuid();
        await api.AppliedAsync(Api.Upsert("purchaseLine", l2, J($"{{\"itemId\":\"{item}\",\"quantity\":\"2\"}}")));
        Assert.Equal("rejected", (await api.OneAsync(Receive(l2, "2", null))).Str("status"));
    }

    [Fact]
    public async Task Receiving_a_unit_item_creates_instances()
    {
        Api api = await server.LoginAsync();
        Guid item = await api.NewItemAsync("Мультиметр", "unit");
        Guid loc = await api.NewLocationAsync("Полиця приймання");
        Guid line = Guid.NewGuid();
        await api.AppliedAsync(Api.Upsert("purchaseLine", line, J($"{{\"itemId\":\"{item}\",\"quantity\":\"3\",\"status\":\"ordered\",\"unitPrice\":{{\"amount\":\"450\",\"currency\":\"UAH\"}}}}")));
        await api.AppliedAsync(Receive(line, "3", loc));
        List<JsonObject> instances = (await api.LiveAsync("instance")).Where(i => i.GuidOf("itemId") == item).ToList();
        Assert.Equal(3, instances.Count);
        Assert.All(instances, i =>
        {
            Assert.Equal(loc.ToString(), i.Str("locationId"));
            Assert.Equal("450", i.Obj("price")!.Str("amount"));
            Assert.NotNull(i["acquiredOn"]);
        });
        Assert.Equal(3, (await OpsAsync(api, item)).Count(o => o.Str("kind") == "unit_in"));
    }

    [Fact]
    public async Task Receiving_twice_with_the_same_mutation_id_changes_stock_once()
    {
        Api api = await server.LoginAsync();
        Guid item = await api.NewItemAsync("Ідемпотентний");
        Guid line = Guid.NewGuid();
        await api.AppliedAsync(Api.Upsert("purchaseLine", line, J($"{{\"itemId\":\"{item}\",\"quantity\":\"5\",\"status\":\"ordered\"}}")));
        JsonObject m = Receive(line, "5", null);
        Assert.Equal("applied", (await api.OneAsync(m)).Str("status"));
        Assert.Equal("duplicate", (await api.OneAsync(m)).Str("status"));
        Assert.Equal(5m, await api.TotalAsync(item));
    }

    private static JsonObject Receive(Guid line, string qty, Guid? loc) => new()
    {
        ["mutationId"] = Fmt.G(Guid.NewGuid()), ["type"] = "purchase.receive", ["occurredAt"] = Api.Now(),
        ["lineId"] = Fmt.G(line), ["quantity"] = qty, ["locationId"] = JsonX.FromGuid(loc),
    };
}
