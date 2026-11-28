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
        Api api = await server.LoginAsync();
        Guid id = await api.NewItemAsync("Тестовий предмет");
        JsonObject e = (await api.EntityAsync("item", id))!;
        Assert.Equal("Тестовий предмет", e.Str("name"));
        Assert.Equal(8, e.Str("shortCode")!.Length);
        Assert.True(ShortCodes.IsValidCode(e.Str("shortCode")!));
        foreach (string f in new[] { "categoryId", "minStock", "reorderQuantity", "condition", "manufacturer", "mpn", "notes", "lastPrice" })
            Assert.True(e.ContainsKey(f), "missing nullable field " + f);
        Assert.Equal(0, e.Arr("tagIds")!.Count);
        Assert.False(e.Bool("isDraft", true));
        Assert.True(e.Long("rev")!.Value > 0);

        JsonObject h = await api.GetOkAsync($"/api/v1/history?entityType=item&entityId={id}");
        JsonObject entry = (JsonObject)h.Arr("entries")![0]!;
        Assert.Equal("create", entry.Str("action"));
        Assert.Equal("Тестовий ПК", entry.Str("deviceName"));
        Assert.Equal("client", entry.Str("origin"));
    }

    [Fact]
    public async Task Same_mutation_id_is_a_duplicate_with_the_original_result()
    {
        Api api = await server.LoginAsync();
        Guid id = Guid.NewGuid();
        JsonObject m = Api.Upsert("location", id, J("{\"name\":\"Дубль\",\"parentId\":null}"));
        JsonObject first = await api.OneAsync(m);
        JsonObject second = await api.OneAsync(m);
        Assert.Equal("applied", first.Str("status"));
        Assert.Equal("duplicate", second.Str("status"));
        Assert.Equal(first.Long("rev"), second.Long("rev"));
        Assert.Equal(first.Str("id"), second.Str("id"));
    }

    [Fact]
    public async Task Failed_dependency_skips_dependent_mutations_in_the_same_batch()
    {
        Api api = await server.LoginAsync();
        JsonObject bad = Api.Upsert("location", Guid.NewGuid(), J("{\"name\":\"\",\"parentId\":null}"));
        JsonObject dependent = Api.Upsert("location", Guid.NewGuid(), J("{\"name\":\"Залежна\",\"parentId\":null}"), null, null, Guid.Parse(bad.Str("mutationId")!));
        JsonArray results = (await api.PushAsync(bad, dependent)).Arr("results")!;
        Assert.Equal("rejected", ((JsonObject)results[0]!).Str("status"));
        Assert.Equal("skipped", ((JsonObject)results[1]!).Str("status"));
        Assert.Equal("dependency_failed", ((JsonObject)results[1]!).Obj("error")!.Str("code"));
    }

    [Fact]
    public async Task Dependency_on_an_earlier_applied_mutation_works()
    {
        Api api = await server.LoginAsync();
        Guid catId = Guid.NewGuid();
        JsonObject m1 = Api.Upsert("category", catId, J("{\"name\":\"Кат\",\"parentId\":null}"));
        JsonObject m2 = Api.Upsert("category", Guid.NewGuid(), J($"{{\"name\":\"Підкат\",\"parentId\":\"{catId}\"}}"), null, null, Guid.Parse(m1.Str("mutationId")!));
        JsonArray res = (await api.PushAsync(m1, m2)).Arr("results")!;
        Assert.Equal("applied", ((JsonObject)res[1]!).Str("status"));
    }

    [Fact]
    public async Task Creating_an_existing_id_conflicts_with_already_exists()
    {
        Api api = await server.LoginAsync();
        Guid id = await api.NewLocationAsync("Існує");
        JsonObject r = await api.OneAsync(Api.Upsert("location", id, J("{\"name\":\"Знову\",\"parentId\":null}")));
        Assert.Equal("conflict", r.Str("status"));
        Assert.Equal("already_exists", r.Obj("error")!.Str("code"));
    }

    [Fact]
    public async Task Updating_unknown_entity_is_not_found_and_unknown_type_is_validation_failed()
    {
        Api api = await server.LoginAsync();
        JsonObject r = await api.OneAsync(Api.Upsert("location", Guid.NewGuid(), J("{\"name\":\"X\"}"), 1));
        Assert.Equal("rejected", r.Str("status"));
        Assert.Equal("not_found", r.Obj("error")!.Str("code"));
        JsonObject r2 = await api.OneAsync(Api.Upsert("spaceship", Guid.NewGuid(), J("{\"name\":\"X\"}")));
        Assert.Equal("validation_failed", r2.Obj("error")!.Str("code"));
    }

    [Fact]
    public async Task Immutable_fields_are_rejected_unless_unchanged()
    {
        Api api = await server.LoginAsync();
        Guid id = await api.NewItemAsync("Незмінний");
        long? rev = (await api.EntityAsync("item", id))!.Long("rev");
        JsonObject bad = await api.OneAsync(Api.Upsert("item", id, J("{\"trackingMode\":\"unit\"}"), rev));
        Assert.Equal("rejected", bad.Str("status"));
        Assert.Equal("immutable_field", bad.Obj("error")!.Str("code"));
        JsonObject same = await api.OneAsync(Api.Upsert("item", id, J("{\"trackingMode\":\"quantity\",\"manufacturer\":\"ACME\"}"), rev));
        Assert.Equal("applied", same.Str("status"));
    }

    [Fact]
    public async Task Server_managed_entities_cannot_be_written()
    {
        Api api = await server.LoginAsync();
        Guid dim = (await api.LiveAsync("dimension")).First().GuidOf("id")!.Value;
        JsonObject r = await api.OneAsync(Api.Upsert("dimension", dim, J("{\"name\":\"Hack\"}"), 1));
        Assert.Equal("read_only_entity", r.Obj("error")!.Str("code"));
        JsonObject d = await api.OneAsync(Api.Delete("stockEntry", Guid.NewGuid()));
        Assert.Equal("read_only_entity", d.Obj("error")!.Str("code"));
    }

    [Fact]
    public async Task Unknown_references_are_rejected()
    {
        Api api = await server.LoginAsync();
        Guid ghost = Guid.NewGuid();
        Guid uom = await api.UomAsync("шт");
        JsonObject r = await api.OneAsync(Api.Upsert("item", Guid.NewGuid(), J($"{{\"name\":\"X\",\"trackingMode\":\"quantity\",\"uomId\":\"{uom}\",\"categoryId\":\"{ghost}\"}}")));
        Assert.Equal("reference_not_found", r.Obj("error")!.Str("code"));
        JsonObject r2 = await api.OneAsync(Api.Upsert("item", Guid.NewGuid(), J($"{{\"name\":\"X\",\"trackingMode\":\"quantity\",\"uomId\":\"{uom}\",\"tagIds\":[\"{ghost}\"]}}")));
        Assert.Equal("reference_not_found", r2.Obj("error")!.Str("code"));
    }

    [Fact]
    public async Task Validation_errors_list_the_offending_fields()
    {
        Api api = await server.LoginAsync();
        JsonObject r = await api.OneAsync(Api.Upsert("item", Guid.NewGuid(), J("{\"name\":\"\",\"trackingMode\":\"quantity\",\"minStock\":\"abc\",\"bogus\":1}")));
        Assert.Equal("rejected", r.Str("status"));
        JsonObject fe = r.Obj("error")!.Obj("details")!.Obj("fieldErrors")!;
        Assert.Equal("required", fe.Str("name"));
        Assert.Equal("invalid_decimal", fe.Str("minStock"));
        Assert.Equal("unknown_field", fe.Str("bogus"));
    }

    [Fact]
    public async Task Quantity_items_need_a_uom_and_unit_items_must_not_have_one()
    {
        Api api = await server.LoginAsync();
        JsonObject a = await api.OneAsync(Api.Upsert("item", Guid.NewGuid(), J("{\"name\":\"X\",\"trackingMode\":\"quantity\"}")));
        Assert.Equal("rejected", a.Str("status"));
        Guid uom = await api.UomAsync("шт");
        JsonObject b = await api.OneAsync(Api.Upsert("item", Guid.NewGuid(), J($"{{\"name\":\"X\",\"trackingMode\":\"unit\",\"uomId\":\"{uom}\"}}")));
        Assert.Equal("rejected", b.Str("status"));
    }

    [Fact]
    public async Task Disjoint_concurrent_edits_merge_and_overlapping_edits_conflict()
    {
        Api api = await server.LoginAsync();
        Guid id = await api.NewItemAsync("Конфлікт");
        long? r1 = (await api.EntityAsync("item", id))!.Long("rev");
        JsonObject a = await api.AppliedAsync(Api.Upsert("item", id, J("{\"name\":\"Конфлікт A\"}"), r1));
        long? rA = a.Long("rev");
        JsonObject clash = await api.OneAsync(Api.Upsert("item", id, J("{\"name\":\"Конфлікт B\"}"), r1));
        Assert.Equal("conflict", clash.Str("status"));
        Assert.Equal(new[] { "name" }, clash.Arr("conflictingFields")!.Select(x => x!.GetValue<string>()).ToArray());
        Assert.Equal(rA, clash.Obj("current")!.Long("rev"));
        Assert.Equal("Конфлікт A", clash.Obj("current")!.Str("name"));
        JsonObject other = await api.OneAsync(Api.Upsert("item", id, J("{\"manufacturer\":\"ACME\"}"), r1));
        Assert.Equal("applied", other.Str("status"));
        JsonObject e = (await api.EntityAsync("item", id))!;
        Assert.Equal("Конфлікт A", e.Str("name"));
        Assert.Equal("ACME", e.Str("manufacturer"));
    }

    [Fact]
    public async Task Attributes_merge_per_key_compute_base_and_null_removes()
    {
        Api api = await server.LoginAsync();
        Guid cat = await api.NewCategoryAsync("Атрибутна");
        Guid dim = (await api.LiveAsync("dimension")).First(d => d.Str("name") == "Опір").GuidOf("id")!.Value;
        List<JsonObject> units = await api.LiveAsync("measureUnit");
        Guid kohm = units.First(u => u.Str("symbol") == "kΩ").GuidOf("id")!.Value;
        Guid ohm = units.First(u => u.Str("symbol") == "Ω").GuidOf("id")!.Value;
        Guid def1 = Guid.NewGuid();
        Guid def2 = Guid.NewGuid();
        Guid opt = Guid.NewGuid();
        await api.AppliedAsync(Api.Upsert("attributeDef", def1, J($"{{\"categoryId\":\"{cat}\",\"name\":\"Опір\",\"dataType\":\"number\",\"dimensionId\":\"{dim}\",\"sortOrder\":10}}")));
        await api.AppliedAsync(Api.Upsert("attributeDef", def2, J($"{{\"categoryId\":\"{cat}\",\"name\":\"Тип\",\"dataType\":\"enum\",\"options\":[{{\"id\":\"{opt}\",\"label\":\"SMD\",\"sortOrder\":10}}],\"sortOrder\":20}}")));
        Guid item = await api.NewItemAsync("З атрибутами", extra: J($"{{\"categoryId\":\"{cat}\",\"attributes\":{{\"{def1}\":{{\"amount\":\"4.70\",\"unitId\":\"{kohm}\"}}}}}}"));
        JsonObject e = (await api.EntityAsync("item", item))!;
        JsonObject v = e.Obj("attributes")!.Obj(def1.ToString())!;
        Assert.Equal("4.7", v.Str("amount"));
        Assert.Equal(4700.0, v["base"]!.GetValue<double>());

        long? r0 = e.Long("rev");
        await api.AppliedAsync(Api.Upsert("item", item, J($"{{\"attributes\":{{\"{def2}\":{{\"optionId\":\"{opt}\"}}}}}}"), r0));
        // another key changed after r0 -> no conflict for a different key, conflict for the same key
        JsonObject sameKey = await api.OneAsync(Api.Upsert("item", item, J($"{{\"attributes\":{{\"{def2}\":null}}}}"), r0));
        Assert.Equal("conflict", sameKey.Str("status"));
        Assert.Equal($"attributes.{def2}", sameKey.Arr("conflictingFields")![0]!.GetValue<string>());
        JsonObject otherKey = await api.OneAsync(Api.Upsert("item", item, J($"{{\"attributes\":{{\"{def1}\":{{\"amount\":\"220\",\"unitId\":\"{ohm}\"}}}}}}"), r0));
        Assert.Equal("applied", otherKey.Str("status"));
        JsonObject cur = (await api.EntityAsync("item", item))!.Obj("attributes")!;
        Assert.Equal(220.0, cur.Obj(def1.ToString())!["base"]!.GetValue<double>());
        Assert.Equal(opt.ToString(), cur.Obj(def2.ToString())!.Str("optionId"));

        JsonObject cleared = await api.UpdateOkAsync("item", item, J($"{{\"attributes\":{{\"{def2}\":null}}}}"));
        Assert.NotNull(cleared);
        Assert.False((await api.EntityAsync("item", item))!.Obj("attributes")!.ContainsKey(def2.ToString()));

        JsonObject bad = await api.UpdateAsync("item", item, J($"{{\"attributes\":{{\"{def1}\":{{\"amount\":\"5\"}}}}}}"));
        Assert.Equal("rejected", bad.Str("status")); // unit required for a dimensional attribute
        JsonObject badOpt = await api.UpdateAsync("item", item, J($"{{\"attributes\":{{\"{def2}\":{{\"optionId\":\"{Guid.NewGuid()}\"}}}}}}"));
        Assert.Equal("rejected", badOpt.Str("status"));
    }

    [Fact]
    public async Task Removing_a_used_enum_option_is_in_use()
    {
        Api api = await server.LoginAsync();
        Guid cat = await api.NewCategoryAsync("Опційна");
        Guid def = Guid.NewGuid();
        Guid o1 = Guid.NewGuid();
        Guid o2 = Guid.NewGuid();
        await api.AppliedAsync(Api.Upsert("attributeDef", def, J($"{{\"categoryId\":\"{cat}\",\"name\":\"Колір\",\"dataType\":\"enum\",\"options\":[{{\"id\":\"{o1}\",\"label\":\"A\",\"sortOrder\":1}},{{\"id\":\"{o2}\",\"label\":\"B\",\"sortOrder\":2}}],\"sortOrder\":1}}")));
        await api.NewItemAsync("Використовує A", extra: J($"{{\"categoryId\":\"{cat}\",\"attributes\":{{\"{def}\":{{\"optionId\":\"{o1}\"}}}}}}"));
        long? rev = (await api.EntityAsync("attributeDef", def))!.Long("rev");
        JsonObject r = await api.OneAsync(Api.Upsert("attributeDef", def, J($"{{\"options\":[{{\"id\":\"{o2}\",\"label\":\"B\",\"sortOrder\":2}}]}}"), rev));
        Assert.Equal("conflict", r.Str("status"));
        Assert.Equal("in_use", r.Obj("error")!.Str("code"));
        JsonObject ok = await api.OneAsync(Api.Upsert("attributeDef", def, J($"{{\"options\":[{{\"id\":\"{o1}\",\"label\":\"A\",\"sortOrder\":1}}]}}"), rev));
        Assert.Equal("applied", ok.Str("status"));
    }

    [Fact]
    public async Task Related_items_are_mirrored_symmetrically()
    {
        Api api = await server.LoginAsync();
        Guid a = await api.NewItemAsync("Пов'язаний A");
        Guid b = await api.NewItemAsync("Пов'язаний B");
        await api.UpdateOkAsync("item", a, J($"{{\"relatedItemIds\":[\"{b}\"]}}"));
        Assert.Equal(new[] { a.ToString() }, (await api.EntityAsync("item", b))!.Strings("relatedItemIds").ToArray());
        await api.UpdateOkAsync("item", a, J("{\"relatedItemIds\":[]}"));
        Assert.Empty((await api.EntityAsync("item", b))!.Strings("relatedItemIds"));
        JsonObject self = await api.UpdateAsync("item", a, J($"{{\"relatedItemIds\":[\"{a}\"]}}"));
        Assert.Equal("rejected", self.Str("status"));
    }

    [Fact]
    public async Task Tag_names_are_unique_and_deleting_a_tag_removes_it_from_items()
    {
        Api api = await server.LoginAsync();
        Guid tag = Guid.NewGuid();
        await api.AppliedAsync(Api.Upsert("tag", tag, J("{\"name\":\"Паяння\"}")));
        JsonObject dup = await api.OneAsync(Api.Upsert("tag", Guid.NewGuid(), J("{\"name\":\"паяння\"}")));
        Assert.Equal("conflict", dup.Str("status"));
        Assert.Equal("already_exists", dup.Obj("error")!.Str("code"));
        Guid item = await api.NewItemAsync("З тегом", extra: J($"{{\"tagIds\":[\"{tag}\"]}}"));
        await api.AppliedAsync(Api.Delete("tag", tag));
        Assert.Empty((await api.EntityAsync("item", item))!.Strings("tagIds"));
    }

    [Fact]
    public async Task Trees_reject_cycles_and_non_empty_deletes()
    {
        Api api = await server.LoginAsync();
        Guid a = await api.NewCategoryAsync("Корінь");
        Guid b = await api.NewCategoryAsync("Дитина", a);
        JsonObject cycle = await api.OneAsync(Api.Upsert("category", a, J($"{{\"parentId\":\"{b}\"}}"), (await api.EntityAsync("category", a))!.Long("rev")));
        Assert.Equal("rejected", cycle.Str("status"));
        JsonObject notEmpty = await api.OneAsync(Api.Delete("category", a));
        Assert.Equal("conflict", notEmpty.Str("status"));
        Assert.Equal("not_empty", notEmpty.Obj("error")!.Str("code"));

        Guid shelf = await api.NewLocationAsync("Полиця");
        Guid box = await api.NewLocationAsync("Коробка", shelf);
        Assert.Equal("not_empty", (await api.OneAsync(Api.Delete("location", shelf))).Obj("error")!.Str("code"));
        await api.AppliedAsync(Api.Delete("location", box));
        await api.AppliedAsync(Api.Delete("location", shelf));
    }

    [Fact]
    public async Task Used_uom_cannot_be_deleted()
    {
        Api api = await server.LoginAsync();
        Guid uom = Guid.NewGuid();
        await api.AppliedAsync(Api.Upsert("uom", uom, J("{\"symbol\":\"тест\",\"name\":\"Тестова\",\"allowFraction\":false}")));
        Guid item = Guid.NewGuid();
        await api.AppliedAsync(Api.Upsert("item", item, J($"{{\"name\":\"З uom\",\"trackingMode\":\"quantity\",\"uomId\":\"{uom}\"}}")));
        JsonObject r = await api.OneAsync(Api.Delete("uom", uom));
        Assert.Equal("conflict", r.Str("status"));
        Assert.Equal("in_use", r.Obj("error")!.Str("code"));
    }

    [Fact]
    public async Task Push_batch_is_limited_to_200_mutations()
    {
        Api api = await server.LoginAsync();
        JsonArray arr = new();
        for (int i = 0; i < 201; i++) arr.Add(Api.Upsert("tag", Guid.NewGuid(), J("{\"name\":\"x\"}")));
        ApiResponse r = await api.SendAsync(HttpMethod.Post, "/api/v1/sync/push", new JsonObject { ["mutations"] = arr });
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, r.Status);
        Assert.Equal("validation_failed", r.Body!["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task Project_status_sets_started_and_finished_timestamps()
    {
        Api api = await server.LoginAsync();
        Guid p = await api.NewProjectAsync("Проєкт часу");
        JsonObject e0 = (await api.EntityAsync("project", p))!;
        Assert.Equal("planned", e0.Str("status"));
        Assert.Null(e0["startedAt"]);
        await api.UpdateOkAsync("project", p, J("{\"status\":\"active\"}"));
        JsonObject e1 = (await api.EntityAsync("project", p))!;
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
        Api api = await server.LoginAsync();
        JsonObject ok = await api.OneAsync(Api.Upsert("savedView", Guid.NewGuid(), J("{\"name\":\"Закінчується\",\"query\":{\"stock\":\"low\"},\"sortOrder\":1}")));
        Assert.Equal("applied", ok.Str("status"));
        JsonObject bad = await api.OneAsync(Api.Upsert("savedView", Guid.NewGuid(), J("{\"name\":\"Погане\",\"query\":{\"stock\":\"bogus\"}}")));
        Assert.Equal("rejected", bad.Str("status"));
    }

    [Fact]
    public async Task Purchase_lines_follow_the_status_rules()
    {
        Api api = await server.LoginAsync();
        Guid item = await api.NewItemAsync("Закупівля");
        Guid line = Guid.NewGuid();
        await api.AppliedAsync(Api.Upsert("purchaseLine", line, J($"{{\"itemId\":\"{item}\",\"quantity\":\"10\"}}")));
        JsonObject e = (await api.EntityAsync("purchaseLine", line))!;
        Assert.Equal("to_buy", e.Str("status"));
        Assert.Equal("manual", e.Str("source"));
        await api.UpdateOkAsync("purchaseLine", line, J("{\"status\":\"ordered\"}"));
        Assert.NotNull((await api.EntityAsync("purchaseLine", line))!["orderedOn"]);
        JsonObject toReceived = await api.UpdateAsync("purchaseLine", line, J("{\"status\":\"received\"}"));
        Assert.Equal("rejected", toReceived.Str("status"));
        JsonObject both = await api.OneAsync(Api.Upsert("purchaseLine", Guid.NewGuid(), J($"{{\"itemId\":\"{item}\",\"title\":\"x\",\"quantity\":\"1\"}}")));
        Assert.Equal("rejected", both.Str("status"));
        JsonObject neither = await api.OneAsync(Api.Upsert("purchaseLine", Guid.NewGuid(), J("{\"quantity\":\"1\"}")));
        Assert.Equal("rejected", neither.Str("status"));
        JsonObject zero = await api.OneAsync(Api.Upsert("purchaseLine", Guid.NewGuid(), J("{\"title\":\"x\",\"quantity\":\"0\"}")));
        Assert.Equal("rejected", zero.Str("status"));
    }

    [Fact]
    public async Task Invalid_occurredAt_is_rejected()
    {
        Api api = await server.LoginAsync();
        JsonObject m = Api.Upsert("tag", Guid.NewGuid(), J("{\"name\":\"t\"}"));
        m["occurredAt"] = "yesterday";
        JsonObject r = await api.OneAsync(m);
        Assert.Equal("rejected", r.Str("status"));
    }
}
