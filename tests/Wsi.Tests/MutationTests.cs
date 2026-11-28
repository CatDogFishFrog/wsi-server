using System.Text.Json.Nodes;
using Wsi.Domain;
using Xunit;

namespace Wsi.Tests;

public class MutationTests(TestServer server) : IClassFixture<TestServer>
{
    private static JsonObject J(string json) => JsonX.Parse(json);

    [Fact]
    public async Task Create_assigns_server_fields_defaults_short_code_and_history()
    {
        var api = await server.LoginAsync();
        var id = await api.NewItemAsync("Тестовий предмет");
        var e = (await api.EntityAsync("item", id))!;
        Assert.Equal("Тестовий предмет", e.Str("name"));
        Assert.Equal(8, e.Str("shortCode")!.Length);
        Assert.True(ShortCodes.IsValidCode(e.Str("shortCode")!));
        foreach (var f in new[] { "categoryId", "minStock", "reorderQuantity", "condition", "manufacturer", "mpn", "notes", "lastPrice" })
            Assert.True(e.ContainsKey(f), "missing nullable field " + f);
        Assert.Equal(0, e.Arr("tagIds")!.Count);
        Assert.False(e.Bool("isDraft", true));
        Assert.True(e.Long("rev")!.Value > 0);

        var h = await api.GetOkAsync($"/api/v1/history?entityType=item&entityId={id}");
        var entry = (JsonObject)h.Arr("entries")![0]!;
        Assert.Equal("create", entry.Str("action"));
        Assert.Equal("Тестовий ПК", entry.Str("deviceName"));
        Assert.Equal("client", entry.Str("origin"));
    }

    [Fact]
    public async Task Same_mutation_id_is_a_duplicate_with_the_original_result()
    {
        var api = await server.LoginAsync();
        var id = Guid.NewGuid();
        var m = Api.Upsert("location", id, J("{\"name\":\"Дубль\",\"parentId\":null}"));
        var first = await api.OneAsync(m);
        var second = await api.OneAsync(m);
        Assert.Equal("applied", first.Str("status"));
        Assert.Equal("duplicate", second.Str("status"));
        Assert.Equal(first.Long("rev"), second.Long("rev"));
        Assert.Equal(first.Str("id"), second.Str("id"));
    }

    [Fact]
    public async Task Failed_dependency_skips_dependent_mutations_in_the_same_batch()
    {
        var api = await server.LoginAsync();
        var bad = Api.Upsert("location", Guid.NewGuid(), J("{\"name\":\"\",\"parentId\":null}"));
        var dependent = Api.Upsert("location", Guid.NewGuid(), J("{\"name\":\"Залежна\",\"parentId\":null}"), null, null, Guid.Parse(bad.Str("mutationId")!));
        var results = (await api.PushAsync(bad, dependent)).Arr("results")!;
        Assert.Equal("rejected", ((JsonObject)results[0]!).Str("status"));
        Assert.Equal("skipped", ((JsonObject)results[1]!).Str("status"));
        Assert.Equal("dependency_failed", ((JsonObject)results[1]!).Obj("error")!.Str("code"));
    }

    [Fact]
    public async Task Dependency_on_an_earlier_applied_mutation_works()
    {
        var api = await server.LoginAsync();
        var catId = Guid.NewGuid();
        var m1 = Api.Upsert("category", catId, J("{\"name\":\"Кат\",\"parentId\":null}"));
        var m2 = Api.Upsert("category", Guid.NewGuid(), J($"{{\"name\":\"Підкат\",\"parentId\":\"{catId}\"}}"), null, null, Guid.Parse(m1.Str("mutationId")!));
        var res = (await api.PushAsync(m1, m2)).Arr("results")!;
        Assert.Equal("applied", ((JsonObject)res[1]!).Str("status"));
    }

    [Fact]
    public async Task Creating_an_existing_id_conflicts_with_already_exists()
    {
        var api = await server.LoginAsync();
        var id = await api.NewLocationAsync("Існує");
        var r = await api.OneAsync(Api.Upsert("location", id, J("{\"name\":\"Знову\",\"parentId\":null}")));
        Assert.Equal("conflict", r.Str("status"));
        Assert.Equal("already_exists", r.Obj("error")!.Str("code"));
    }

    [Fact]
    public async Task Updating_unknown_entity_is_not_found_and_unknown_type_is_validation_failed()
    {
        var api = await server.LoginAsync();
        var r = await api.OneAsync(Api.Upsert("location", Guid.NewGuid(), J("{\"name\":\"X\"}"), 1));
        Assert.Equal("rejected", r.Str("status"));
        Assert.Equal("not_found", r.Obj("error")!.Str("code"));
        var r2 = await api.OneAsync(Api.Upsert("spaceship", Guid.NewGuid(), J("{\"name\":\"X\"}")));
        Assert.Equal("validation_failed", r2.Obj("error")!.Str("code"));
    }

    [Fact]
    public async Task Immutable_fields_are_rejected_unless_unchanged()
    {
        var api = await server.LoginAsync();
        var id = await api.NewItemAsync("Незмінний");
        var rev = (await api.EntityAsync("item", id))!.Long("rev");
        var bad = await api.OneAsync(Api.Upsert("item", id, J("{\"trackingMode\":\"unit\"}"), rev));
        Assert.Equal("rejected", bad.Str("status"));
        Assert.Equal("immutable_field", bad.Obj("error")!.Str("code"));
        var same = await api.OneAsync(Api.Upsert("item", id, J("{\"trackingMode\":\"quantity\",\"manufacturer\":\"ACME\"}"), rev));
        Assert.Equal("applied", same.Str("status"));
    }

    [Fact]
    public async Task Server_managed_entities_cannot_be_written()
    {
        var api = await server.LoginAsync();
        var dim = (await api.LiveAsync("dimension")).First().GuidOf("id")!.Value;
        var r = await api.OneAsync(Api.Upsert("dimension", dim, J("{\"name\":\"Hack\"}"), 1));
        Assert.Equal("read_only_entity", r.Obj("error")!.Str("code"));
        var d = await api.OneAsync(Api.Delete("stockEntry", Guid.NewGuid()));
        Assert.Equal("read_only_entity", d.Obj("error")!.Str("code"));
    }

    [Fact]
    public async Task Unknown_references_are_rejected()
    {
        var api = await server.LoginAsync();
        var ghost = Guid.NewGuid();
        var uom = await api.UomAsync("шт");
        var r = await api.OneAsync(Api.Upsert("item", Guid.NewGuid(), J($"{{\"name\":\"X\",\"trackingMode\":\"quantity\",\"uomId\":\"{uom}\",\"categoryId\":\"{ghost}\"}}")));
        Assert.Equal("reference_not_found", r.Obj("error")!.Str("code"));
        var r2 = await api.OneAsync(Api.Upsert("item", Guid.NewGuid(), J($"{{\"name\":\"X\",\"trackingMode\":\"quantity\",\"uomId\":\"{uom}\",\"tagIds\":[\"{ghost}\"]}}")));
        Assert.Equal("reference_not_found", r2.Obj("error")!.Str("code"));
    }

    [Fact]
    public async Task Validation_errors_list_the_offending_fields()
    {
        var api = await server.LoginAsync();
        var r = await api.OneAsync(Api.Upsert("item", Guid.NewGuid(), J("{\"name\":\"\",\"trackingMode\":\"quantity\",\"minStock\":\"abc\",\"bogus\":1}")));
        Assert.Equal("rejected", r.Str("status"));
        var fe = r.Obj("error")!.Obj("details")!.Obj("fieldErrors")!;
        Assert.Equal("required", fe.Str("name"));
        Assert.Equal("invalid_decimal", fe.Str("minStock"));
        Assert.Equal("unknown_field", fe.Str("bogus"));
    }

    [Fact]
    public async Task Quantity_items_need_a_uom_and_unit_items_must_not_have_one()
    {
        var api = await server.LoginAsync();
        var a = await api.OneAsync(Api.Upsert("item", Guid.NewGuid(), J("{\"name\":\"X\",\"trackingMode\":\"quantity\"}")));
        Assert.Equal("rejected", a.Str("status"));
        var uom = await api.UomAsync("шт");
        var b = await api.OneAsync(Api.Upsert("item", Guid.NewGuid(), J($"{{\"name\":\"X\",\"trackingMode\":\"unit\",\"uomId\":\"{uom}\"}}")));
        Assert.Equal("rejected", b.Str("status"));
    }

    [Fact]
    public async Task Disjoint_concurrent_edits_merge_and_overlapping_edits_conflict()
    {
        var api = await server.LoginAsync();
        var id = await api.NewItemAsync("Конфлікт");
        var r1 = (await api.EntityAsync("item", id))!.Long("rev");
        var a = await api.AppliedAsync(Api.Upsert("item", id, J("{\"name\":\"Конфлікт A\"}"), r1));
        var rA = a.Long("rev");
        var clash = await api.OneAsync(Api.Upsert("item", id, J("{\"name\":\"Конфлікт B\"}"), r1));
        Assert.Equal("conflict", clash.Str("status"));
        Assert.Equal(new[] { "name" }, clash.Arr("conflictingFields")!.Select(x => x!.GetValue<string>()).ToArray());
        Assert.Equal(rA, clash.Obj("current")!.Long("rev"));
        Assert.Equal("Конфлікт A", clash.Obj("current")!.Str("name"));
        var other = await api.OneAsync(Api.Upsert("item", id, J("{\"manufacturer\":\"ACME\"}"), r1));
        Assert.Equal("applied", other.Str("status"));
        var e = (await api.EntityAsync("item", id))!;
        Assert.Equal("Конфлікт A", e.Str("name"));
        Assert.Equal("ACME", e.Str("manufacturer"));
    }

    [Fact]
    public async Task Attributes_merge_per_key_compute_base_and_null_removes()
    {
        var api = await server.LoginAsync();
        var cat = await api.NewCategoryAsync("Атрибутна");
        var dim = (await api.LiveAsync("dimension")).First(d => d.Str("name") == "Опір").GuidOf("id")!.Value;
        var units = await api.LiveAsync("measureUnit");
        var kohm = units.First(u => u.Str("symbol") == "kΩ").GuidOf("id")!.Value;
        var ohm = units.First(u => u.Str("symbol") == "Ω").GuidOf("id")!.Value;
        var def1 = Guid.NewGuid();
        var def2 = Guid.NewGuid();
        var opt = Guid.NewGuid();
        await api.AppliedAsync(Api.Upsert("attributeDef", def1, J($"{{\"categoryId\":\"{cat}\",\"name\":\"Опір\",\"dataType\":\"number\",\"dimensionId\":\"{dim}\",\"sortOrder\":10}}")));
        await api.AppliedAsync(Api.Upsert("attributeDef", def2, J($"{{\"categoryId\":\"{cat}\",\"name\":\"Тип\",\"dataType\":\"enum\",\"options\":[{{\"id\":\"{opt}\",\"label\":\"SMD\",\"sortOrder\":10}}],\"sortOrder\":20}}")));
        var item = await api.NewItemAsync("З атрибутами", extra: J($"{{\"categoryId\":\"{cat}\",\"attributes\":{{\"{def1}\":{{\"amount\":\"4.70\",\"unitId\":\"{kohm}\"}}}}}}"));
        var e = (await api.EntityAsync("item", item))!;
        var v = e.Obj("attributes")!.Obj(def1.ToString())!;
        Assert.Equal("4.7", v.Str("amount"));
        Assert.Equal(4700.0, v["base"]!.GetValue<double>());

        var r0 = e.Long("rev");
        await api.AppliedAsync(Api.Upsert("item", item, J($"{{\"attributes\":{{\"{def2}\":{{\"optionId\":\"{opt}\"}}}}}}"), r0));
        // another key changed after r0 -> no conflict for a different key, conflict for the same key
        var sameKey = await api.OneAsync(Api.Upsert("item", item, J($"{{\"attributes\":{{\"{def2}\":null}}}}"), r0));
        Assert.Equal("conflict", sameKey.Str("status"));
        Assert.Equal($"attributes.{def2}", sameKey.Arr("conflictingFields")![0]!.GetValue<string>());
        var otherKey = await api.OneAsync(Api.Upsert("item", item, J($"{{\"attributes\":{{\"{def1}\":{{\"amount\":\"220\",\"unitId\":\"{ohm}\"}}}}}}"), r0));
        Assert.Equal("applied", otherKey.Str("status"));
        var cur = (await api.EntityAsync("item", item))!.Obj("attributes")!;
        Assert.Equal(220.0, cur.Obj(def1.ToString())!["base"]!.GetValue<double>());
        Assert.Equal(opt.ToString(), cur.Obj(def2.ToString())!.Str("optionId"));

        var cleared = await api.UpdateOkAsync("item", item, J($"{{\"attributes\":{{\"{def2}\":null}}}}"));
        Assert.NotNull(cleared);
        Assert.False((await api.EntityAsync("item", item))!.Obj("attributes")!.ContainsKey(def2.ToString()));

        var bad = await api.UpdateAsync("item", item, J($"{{\"attributes\":{{\"{def1}\":{{\"amount\":\"5\"}}}}}}"));
        Assert.Equal("rejected", bad.Str("status")); // unit required for a dimensional attribute
        var badOpt = await api.UpdateAsync("item", item, J($"{{\"attributes\":{{\"{def2}\":{{\"optionId\":\"{Guid.NewGuid()}\"}}}}}}"));
        Assert.Equal("rejected", badOpt.Str("status"));
    }

    [Fact]
    public async Task Removing_a_used_enum_option_is_in_use()
    {
        var api = await server.LoginAsync();
        var cat = await api.NewCategoryAsync("Опційна");
        var def = Guid.NewGuid();
        var o1 = Guid.NewGuid();
        var o2 = Guid.NewGuid();
        await api.AppliedAsync(Api.Upsert("attributeDef", def, J($"{{\"categoryId\":\"{cat}\",\"name\":\"Колір\",\"dataType\":\"enum\",\"options\":[{{\"id\":\"{o1}\",\"label\":\"A\",\"sortOrder\":1}},{{\"id\":\"{o2}\",\"label\":\"B\",\"sortOrder\":2}}],\"sortOrder\":1}}")));
        await api.NewItemAsync("Використовує A", extra: J($"{{\"categoryId\":\"{cat}\",\"attributes\":{{\"{def}\":{{\"optionId\":\"{o1}\"}}}}}}"));
        var rev = (await api.EntityAsync("attributeDef", def))!.Long("rev");
        var r = await api.OneAsync(Api.Upsert("attributeDef", def, J($"{{\"options\":[{{\"id\":\"{o2}\",\"label\":\"B\",\"sortOrder\":2}}]}}"), rev));
        Assert.Equal("conflict", r.Str("status"));
        Assert.Equal("in_use", r.Obj("error")!.Str("code"));
        var ok = await api.OneAsync(Api.Upsert("attributeDef", def, J($"{{\"options\":[{{\"id\":\"{o1}\",\"label\":\"A\",\"sortOrder\":1}}]}}"), rev));
        Assert.Equal("applied", ok.Str("status"));
    }

    [Fact]
    public async Task Related_items_are_mirrored_symmetrically()
    {
        var api = await server.LoginAsync();
        var a = await api.NewItemAsync("Пов'язаний A");
        var b = await api.NewItemAsync("Пов'язаний B");
        await api.UpdateOkAsync("item", a, J($"{{\"relatedItemIds\":[\"{b}\"]}}"));
        Assert.Equal(new[] { a.ToString() }, (await api.EntityAsync("item", b))!.Strings("relatedItemIds").ToArray());
        await api.UpdateOkAsync("item", a, J("{\"relatedItemIds\":[]}"));
        Assert.Empty((await api.EntityAsync("item", b))!.Strings("relatedItemIds"));
        var self = await api.UpdateAsync("item", a, J($"{{\"relatedItemIds\":[\"{a}\"]}}"));
        Assert.Equal("rejected", self.Str("status"));
    }

    [Fact]
    public async Task Tag_names_are_unique_and_deleting_a_tag_removes_it_from_items()
    {
        var api = await server.LoginAsync();
        var tag = Guid.NewGuid();
        await api.AppliedAsync(Api.Upsert("tag", tag, J("{\"name\":\"Паяння\"}")));
        var dup = await api.OneAsync(Api.Upsert("tag", Guid.NewGuid(), J("{\"name\":\"паяння\"}")));
        Assert.Equal("conflict", dup.Str("status"));
        Assert.Equal("already_exists", dup.Obj("error")!.Str("code"));
        var item = await api.NewItemAsync("З тегом", extra: J($"{{\"tagIds\":[\"{tag}\"]}}"));
        await api.AppliedAsync(Api.Delete("tag", tag));
        Assert.Empty((await api.EntityAsync("item", item))!.Strings("tagIds"));
    }

    [Fact]
    public async Task Trees_reject_cycles_and_non_empty_deletes()
    {
        var api = await server.LoginAsync();
        var a = await api.NewCategoryAsync("Корінь");
        var b = await api.NewCategoryAsync("Дитина", a);
        var cycle = await api.OneAsync(Api.Upsert("category", a, J($"{{\"parentId\":\"{b}\"}}"), (await api.EntityAsync("category", a))!.Long("rev")));
        Assert.Equal("rejected", cycle.Str("status"));
        var notEmpty = await api.OneAsync(Api.Delete("category", a));
        Assert.Equal("conflict", notEmpty.Str("status"));
        Assert.Equal("not_empty", notEmpty.Obj("error")!.Str("code"));

        var shelf = await api.NewLocationAsync("Полиця");
        var box = await api.NewLocationAsync("Коробка", shelf);
        Assert.Equal("not_empty", (await api.OneAsync(Api.Delete("location", shelf))).Obj("error")!.Str("code"));
        await api.AppliedAsync(Api.Delete("location", box));
        await api.AppliedAsync(Api.Delete("location", shelf));
    }

    [Fact]
    public async Task Used_uom_cannot_be_deleted()
    {
        var api = await server.LoginAsync();
        var uom = Guid.NewGuid();
        await api.AppliedAsync(Api.Upsert("uom", uom, J("{\"symbol\":\"тест\",\"name\":\"Тестова\",\"allowFraction\":false}")));
        var item = Guid.NewGuid();
        await api.AppliedAsync(Api.Upsert("item", item, J($"{{\"name\":\"З uom\",\"trackingMode\":\"quantity\",\"uomId\":\"{uom}\"}}")));
        var r = await api.OneAsync(Api.Delete("uom", uom));
        Assert.Equal("conflict", r.Str("status"));
        Assert.Equal("in_use", r.Obj("error")!.Str("code"));
    }

    [Fact]
    public async Task Push_batch_is_limited_to_200_mutations()
    {
        var api = await server.LoginAsync();
        var arr = new JsonArray();
        for (var i = 0; i < 201; i++) arr.Add(Api.Upsert("tag", Guid.NewGuid(), J("{\"name\":\"x\"}")));
        var r = await api.SendAsync(HttpMethod.Post, "/api/v1/sync/push", new JsonObject { ["mutations"] = arr });
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, r.Status);
        Assert.Equal("validation_failed", r.Body!["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task Project_status_sets_started_and_finished_timestamps()
    {
        var api = await server.LoginAsync();
        var p = await api.NewProjectAsync("Проєкт часу");
        var e0 = (await api.EntityAsync("project", p))!;
        Assert.Equal("planned", e0.Str("status"));
        Assert.Null(e0["startedAt"]);
        await api.UpdateOkAsync("project", p, J("{\"status\":\"active\"}"));
        var e1 = (await api.EntityAsync("project", p))!;
        Assert.NotNull(e1["startedAt"]);
        Assert.Null(e1["finishedAt"]);
        await api.UpdateOkAsync("project", p, J("{\"status\":\"done\"}"));
        Assert.NotNull((await api.EntityAsync("project", p))!["finishedAt"]);
        await api.UpdateOkAsync("project", p, J("{\"status\":\"active\"}"));
        Assert.Null((await api.EntityAsync("project", p))!["finishedAt"]);
        Assert.Equal(8, e1.Str("shortCode")!.Length);
    }

    [Fact]
    public async Task Saved_view_query_is_validated()
    {
        var api = await server.LoginAsync();
        var ok = await api.OneAsync(Api.Upsert("savedView", Guid.NewGuid(), J("{\"name\":\"Закінчується\",\"query\":{\"stock\":\"low\"},\"sortOrder\":1}")));
        Assert.Equal("applied", ok.Str("status"));
        var bad = await api.OneAsync(Api.Upsert("savedView", Guid.NewGuid(), J("{\"name\":\"Погане\",\"query\":{\"stock\":\"bogus\"}}")));
        Assert.Equal("rejected", bad.Str("status"));
    }

    [Fact]
    public async Task Purchase_lines_follow_the_status_rules()
    {
        var api = await server.LoginAsync();
        var item = await api.NewItemAsync("Закупівля");
        var line = Guid.NewGuid();
        await api.AppliedAsync(Api.Upsert("purchaseLine", line, J($"{{\"itemId\":\"{item}\",\"quantity\":\"10\"}}")));
        var e = (await api.EntityAsync("purchaseLine", line))!;
        Assert.Equal("to_buy", e.Str("status"));
        Assert.Equal("manual", e.Str("source"));
        await api.UpdateOkAsync("purchaseLine", line, J("{\"status\":\"ordered\"}"));
        Assert.NotNull((await api.EntityAsync("purchaseLine", line))!["orderedOn"]);
        var toReceived = await api.UpdateAsync("purchaseLine", line, J("{\"status\":\"received\"}"));
        Assert.Equal("rejected", toReceived.Str("status"));
        var both = await api.OneAsync(Api.Upsert("purchaseLine", Guid.NewGuid(), J($"{{\"itemId\":\"{item}\",\"title\":\"x\",\"quantity\":\"1\"}}")));
        Assert.Equal("rejected", both.Str("status"));
        var neither = await api.OneAsync(Api.Upsert("purchaseLine", Guid.NewGuid(), J("{\"quantity\":\"1\"}")));
        Assert.Equal("rejected", neither.Str("status"));
        var zero = await api.OneAsync(Api.Upsert("purchaseLine", Guid.NewGuid(), J("{\"title\":\"x\",\"quantity\":\"0\"}")));
        Assert.Equal("rejected", zero.Str("status"));
    }

    [Fact]
    public async Task Invalid_occurredAt_is_rejected()
    {
        var api = await server.LoginAsync();
        var m = Api.Upsert("tag", Guid.NewGuid(), J("{\"name\":\"t\"}"));
        m["occurredAt"] = "yesterday";
        var r = await api.OneAsync(m);
        Assert.Equal("rejected", r.Str("status"));
    }
}
