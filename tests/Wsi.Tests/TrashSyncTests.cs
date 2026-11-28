using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Wsi.Application;
using Wsi.Domain;
using Xunit;

namespace Wsi.Tests;

public class TrashTests(TestServer server) : IClassFixture<TestServer>
{
    private static JsonObject J(string json) => JsonX.Parse(json);

    [Fact]
    public async Task Deleting_an_item_cascades_hides_stock_and_restore_brings_everything_back()
    {
        var api = await server.LoginAsync();
        var item = await api.NewItemAsync("Кошиковий");
        var loc = await api.NewLocationAsync("Де лежить");
        var p = await api.NewProjectAsync("Проєкт для кошика");
        await api.AppliedAsync(Api.Stock(item, "in", "8", to: loc, reason: "other"));
        await api.AppliedAsync(Api.Stock(item, "to_project", "3", from: loc, project: p));
        var entryId = Ids.StockEntry(item, loc);
        var lineId = Ids.ProjectLine(p, item);

        await api.AppliedAsync(Api.Delete("item", item));
        Assert.True((await api.ChangeAsync("item", item))!.Bool("deleted"));
        Assert.True((await api.ChangeAsync("stockEntry", entryId))!.Bool("deleted"));
        Assert.True((await api.ChangeAsync("projectLine", lineId))!.Bool("deleted"));

        var trash = await api.GetOkAsync("/api/v1/trash");
        var mine = trash.Arr("entries")!.Cast<JsonObject>().Where(e => e.Str("id") == item.ToString()).ToList();
        Assert.Single(mine);
        Assert.Equal("Кошиковий", mine[0].Str("title"));
        Assert.Equal("Тестовий ПК", mine[0].Str("deviceName"));
        Assert.DoesNotContain("stockEntry", trash.Arr("entries")!.Cast<JsonObject>().Select(e => e.Str("entityType")!).ToList());

        var stockOnDeleted = await api.OneAsync(Api.Stock(item, "in", "1", to: loc, reason: "other"));
        Assert.Equal("reference_not_found", stockOnDeleted.Obj("error")!.Str("code"));

        await api.AppliedAsync(Api.Restore("item", item));
        Assert.Equal(5m, await api.TotalAsync(item));
        Assert.Equal("3", (await api.EntityAsync("projectLine", lineId))!.Str("assignedQuantity"));
        Assert.Empty((await api.GetOkAsync("/api/v1/trash")).Arr("entries")!.Cast<JsonObject>().Where(e => e.Str("id") == item.ToString()));
    }

    [Fact]
    public async Task Delete_is_idempotent_and_restore_requires_the_trash()
    {
        var api = await server.LoginAsync();
        var item = await api.NewItemAsync("Двічі видалений");
        await api.AppliedAsync(Api.Delete("item", item));
        Assert.Equal("applied", (await api.OneAsync(Api.Delete("item", item))).Str("status"));
        await api.AppliedAsync(Api.Restore("item", item));
        var again = await api.OneAsync(Api.Restore("item", item));
        Assert.Equal("rejected", again.Str("status"));
        Assert.Equal("not_found", again.Obj("error")!.Str("code"));
        var ghost = await api.OneAsync(Api.Delete("item", Guid.NewGuid()));
        Assert.Equal("not_found", ghost.Obj("error")!.Str("code"));
    }

    [Fact]
    public async Task Restoring_a_location_whose_parent_is_gone_is_rejected()
    {
        var api = await server.LoginAsync();
        var parent = await api.NewLocationAsync("Батьківська");
        var child = await api.NewLocationAsync("Дочірня", parent);
        await api.AppliedAsync(Api.Delete("location", child));
        await api.AppliedAsync(Api.Delete("location", parent));
        var r = await api.OneAsync(Api.Restore("location", child));
        Assert.Equal("reference_not_found", r.Obj("error")!.Str("code"));
        await api.AppliedAsync(Api.Restore("location", parent));
        await api.AppliedAsync(Api.Restore("location", child));
    }

    [Fact]
    public async Task Purging_removes_the_entry_but_keeps_tombstones_and_cascade_members_go_too()
    {
        var api = await server.LoginAsync();
        var item = await api.NewItemAsync("Назавжди");
        var loc = await api.NewLocationAsync("Місце для purge");
        await api.AppliedAsync(Api.Stock(item, "in", "2", to: loc, reason: "other"));
        await api.AppliedAsync(Api.Delete("item", item));
        var notInTrash = await api.SendAsync(HttpMethod.Delete, $"/api/v1/trash/location/{loc}");
        Assert.Equal(HttpStatusCode.NotFound, notInTrash.Status);

        var r = await api.SendAsync(HttpMethod.Delete, $"/api/v1/trash/item/{item}");
        Assert.Equal(HttpStatusCode.NoContent, r.Status);
        var change = (await api.ChangeAsync("item", item))!;
        Assert.True(change.Bool("deleted"));
        Assert.Null(change["data"]);
        Assert.Empty((await api.GetOkAsync("/api/v1/trash")).Arr("entries")!.Cast<JsonObject>().Where(e => e.Str("id") == item.ToString()));
        var restore = await api.OneAsync(Api.Restore("item", item));
        Assert.Equal("rejected", restore.Str("status"));
        Assert.Equal(HttpStatusCode.NotFound, (await api.SendAsync(HttpMethod.Delete, $"/api/v1/trash/item/{item}")).Status);
    }

    [Fact]
    public async Task Retention_cleanup_purges_old_entries()
    {
        var api = await server.LoginAsync();
        var item = await api.NewItemAsync("Застарілий");
        await api.AppliedAsync(Api.Delete("item", item));
        await using (var c = new NpgsqlConnection(server.ConnectionString))
        {
            await c.OpenAsync();
            await using var cmd = new NpgsqlCommand("UPDATE entities SET deleted_at = now() - interval '40 days' WHERE entity_type = 'item' AND id = $1", c);
            cmd.Parameters.Add(new NpgsqlParameter { Value = item });
            await cmd.ExecuteNonQueryAsync();
        }
        var purged = await server.Services.GetRequiredService<TrashService>().CleanupAsync(CancellationToken.None);
        Assert.True(purged >= 1);
        Assert.Empty((await api.GetOkAsync("/api/v1/trash")).Arr("entries")!.Cast<JsonObject>().Where(e => e.Str("id") == item.ToString()));
        Assert.True((await api.ChangeAsync("item", item))!.Bool("deleted"));
    }

    [Fact]
    public async Task Trash_list_pages_with_a_cursor()
    {
        var api = await server.LoginAsync();
        var ids = new List<Guid>();
        for (var i = 0; i < 5; i++)
        {
            var id = await api.NewLocationAsync("Сторінка " + i);
            await api.AppliedAsync(Api.Delete("location", id));
            ids.Add(id);
        }
        var seen = new List<string>();
        string? cursor = null;
        do
        {
            var page = await api.GetOkAsync("/api/v1/trash?entityType=location&limit=2" + (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor)));
            seen.AddRange(page.Arr("entries")!.Cast<JsonObject>().Select(e => e.Str("id")!));
            cursor = page["nextCursor"]?.GetValue<string>();
        } while (cursor is not null);
        foreach (var id in ids) Assert.Contains(id.ToString(), seen);
        Assert.Equal(seen.Count, seen.Distinct().Count());
    }
}

public class SyncTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public async Task Changes_are_paged_ordered_by_unique_revisions()
    {
        var api = await server.LoginAsync();
        for (var i = 0; i < 6; i++) await api.NewLocationAsync("Сторінка синхронізації " + i);
        var revs = new List<long>();
        long since = 0;
        var pages = 0;
        while (true)
        {
            var page = await api.GetOkAsync($"/api/v1/sync/changes?since={since}&limit=50");
            pages++;
            var changes = page.Arr("changes")!.Cast<JsonObject>().ToList();
            revs.AddRange(changes.Select(c => c.Long("rev")!.Value));
            if (changes.Count > 0) Assert.Equal(changes[^1].Long("rev"), page.Long("nextRev"));
            Assert.Equal(page.Long("latestRev") > page.Long("nextRev"), page.Bool("hasMore"));
            if (!page.Bool("hasMore")) break;
            since = page.Long("nextRev")!.Value;
        }
        Assert.True(pages > 1);
        Assert.Equal(revs.OrderBy(x => x).ToList(), revs);
        Assert.Equal(revs.Count, revs.Distinct().Count());
        var last = await api.GetOkAsync($"/api/v1/sync/changes?since={revs.Max()}");
        Assert.Equal(0, last.Arr("changes")!.Count);
        Assert.Equal(revs.Max(), last.Long("nextRev"));
    }

    [Fact]
    public async Task Resync_is_demanded_for_a_foreign_epoch_instance_or_future_revision()
    {
        var api = await server.LoginAsync();
        var meta = (await new Api(server.BaseUrl).SendAsync(HttpMethod.Get, "/api/v1/meta")).Body!;
        var ok = await api.SendAsync(HttpMethod.Get, $"/api/v1/sync/changes?since=0&limit=1&epoch={meta["epoch"]!.GetValue<string>()}&instanceId={meta["instanceId"]!.GetValue<string>()}");
        Assert.Equal(HttpStatusCode.OK, ok.Status);
        Assert.Equal(HttpStatusCode.Gone, (await api.SendAsync(HttpMethod.Get, $"/api/v1/sync/changes?since=0&epoch={Guid.NewGuid()}")).Status);
        Assert.Equal(HttpStatusCode.Gone, (await api.SendAsync(HttpMethod.Get, $"/api/v1/sync/changes?since=0&instanceId={Guid.NewGuid()}")).Status);
        var future = await api.SendAsync(HttpMethod.Get, "/api/v1/sync/changes?since=99999999");
        Assert.Equal(HttpStatusCode.Gone, future.Status);
        Assert.Equal("resync_required", future.Body!["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task Invalid_paging_parameters_are_bad_requests_and_limit_is_clamped()
    {
        var api = await server.LoginAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await api.SendAsync(HttpMethod.Get, "/api/v1/sync/changes?since=-1")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.SendAsync(HttpMethod.Get, "/api/v1/sync/changes?since=0&limit=0")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.SendAsync(HttpMethod.Get, "/api/v1/sync/changes?since=abc")).Status);
        var big = await api.GetOkAsync("/api/v1/sync/changes?since=0&limit=100000");
        Assert.True(big.Arr("changes")!.Count <= 2000);
    }

    [Fact]
    public async Task Tombstones_carry_no_data()
    {
        var api = await server.LoginAsync();
        var id = await api.NewLocationAsync("Зникне");
        await api.AppliedAsync(Api.Delete("location", id));
        var c = (await api.ChangeAsync("location", id))!;
        Assert.True(c.Bool("deleted"));
        Assert.Null(c["data"]);
    }

    [Fact]
    public async Task Sse_announces_the_latest_revision_after_a_commit()
    {
        var api = await server.LoginAsync();
        using var http = new HttpClient { BaseAddress = new Uri(server.BaseUrl), Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.Authorization = api.Http.DefaultRequestHeaders.Authorization;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var resp = await http.GetAsync("/api/v1/sync/stream", HttpCompletionOption.ResponseHeadersRead, cts.Token);
        Assert.Equal("text/event-stream", resp.Content.Headers.ContentType!.MediaType);
        using var reader = new StreamReader(await resp.Content.ReadAsStreamAsync(cts.Token));
        var first = await reader.ReadLineAsync(cts.Token);
        Assert.Equal(": connected", first);

        var rev = (await api.AppliedAsync(Api.Upsert("tag", Guid.NewGuid(), JsonX.Parse("{\"name\":\"sse-" + Guid.NewGuid().ToString("N")[..6] + "\"}")))).Long("rev")!.Value;
        string? line;
        long seen = 0;
        while (seen < rev && (line = await reader.ReadLineAsync(cts.Token)) is not null)
        {
            if (line.StartsWith("data: ", StringComparison.Ordinal))
                seen = JsonNode.Parse(line[6..])!["latestRev"]!.GetValue<long>();
        }
        Assert.True(seen >= rev);
    }

    [Fact]
    public async Task Parallel_pushes_serialise_without_losing_updates_or_reusing_revisions()
    {
        var api = await server.LoginAsync();
        var item = await api.NewItemAsync("Паралельний");
        var loc = await api.NewLocationAsync("Спільне місце");
        var before = await api.ChangesAsync();
        await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            var client = await server.LoginAsync();
            for (var i = 0; i < 10; i++) await client.AppliedAsync(Api.Stock(item, "in", "1", to: loc, reason: "other"));
        }));
        Assert.Equal(80m, await api.TotalAsync(item));
        var all = await api.ChangesAsync();
        var revs = all.Select(c => c.Long("rev")!.Value).ToList();
        Assert.Equal(revs.Count, revs.Distinct().Count());
        Assert.True(all.Count > before.Count);
        var ops = all.Count(c => c.Str("entityType") == "stockOperation" && c.Obj("data")!.GuidOf("itemId") == item);
        Assert.Equal(80, ops);
    }

    [Fact]
    public async Task The_same_mutation_sent_concurrently_is_applied_exactly_once()
    {
        var api = await server.LoginAsync();
        var item = await api.NewItemAsync("Гонка");
        var m = Api.Stock(item, "in", "5", reason: "other");
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ => (await (await server.LoginAsync()).OneAsync(m)).Str("status")));
        Assert.Equal(1, results.Count(r => r == "applied"));
        Assert.Equal(5, results.Count(r => r == "duplicate"));
        Assert.Equal(5m, await api.TotalAsync(item));
    }

    [Fact]
    public async Task History_pages_newest_first()
    {
        var api = await server.LoginAsync();
        var id = await api.NewLocationAsync("Історія 0");
        for (var i = 1; i <= 4; i++) await api.UpdateOkAsync("location", id, JsonX.Parse($"{{\"name\":\"Історія {i}\"}}"));
        var p1 = await api.GetOkAsync($"/api/v1/history?entityType=location&entityId={id}&limit=2");
        Assert.Equal(2, p1.Arr("entries")!.Count);
        var cursor = p1["nextCursor"]!.GetValue<string>();
        var p2 = await api.GetOkAsync($"/api/v1/history?entityType=location&entityId={id}&limit=10&before={cursor}");
        Assert.Equal(3, p2.Arr("entries")!.Count);
        Assert.Null(p2["nextCursor"]);
        var newest = (JsonObject)p1.Arr("entries")![0]!;
        Assert.Equal("update", newest.Str("action"));
        var change = (JsonObject)newest.Arr("changes")![0]!;
        Assert.Equal("name", change.Str("field"));
        Assert.Equal("Історія 3", change.Str("old"));
        Assert.Equal("Історія 4", change.Str("new"));
        Assert.Equal(HttpStatusCode.BadRequest, (await api.SendAsync(HttpMethod.Get, "/api/v1/history?entityType=location")).Status);
    }
}
