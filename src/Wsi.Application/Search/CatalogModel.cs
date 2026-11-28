using System.Text.Json.Nodes;
using Wsi.Domain;

namespace Wsi.Application.Search;

public sealed record CatRec(Guid Id, string Name, Guid? ParentId, string[] Aliases);
public sealed record LocRec(Guid Id, string Name, Guid? ParentId, string? Kind, string? Description, string? ShortCode);
public sealed record TagRec(Guid Id, string Name);
public sealed record DefRec(Guid Id, string DataType, Dictionary<Guid, string> OptionLabels);
public sealed record UnitRec(Guid Id, string Symbol, decimal Factor);
public sealed record ProjRec(Guid Id, string Name, string? Description, Guid[] TagIds, string? ShortCode);
public sealed record StockRec(Guid ItemId, Guid? LocationId, decimal Qty);
public sealed record InstRec(Guid ItemId, Guid? LocationId, Guid? ProjectId, string Status, string? Condition);
public sealed record AttRec(Guid ItemId, string? Mime);
public sealed record PurRec(Guid ItemId, string Status, decimal Qty);
public sealed record LineRec(Guid ItemId, Guid ProjectId, decimal Assigned);

public sealed class ItemRec
{
    public required Guid Id { get; init; }
    public required string Name { get; init; }
    public string[] Aliases { get; init; } = [];
    public Guid? CategoryId { get; init; }
    public Guid[] TagIds { get; init; } = [];
    public string TrackingMode { get; init; } = "quantity";
    public string? Mpn { get; init; }
    public string? Manufacturer { get; init; }
    public string? Notes { get; init; }
    public string? Condition { get; init; }
    public decimal? MinStock { get; init; }
    public (string Name, string Value)[] CustomFields { get; init; } = [];
    public List<(Guid Def, JsonObject Value)> Attrs { get; init; } = [];
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
    public string? ShortCode { get; init; }
    public bool IsDraft { get; init; }
}

/// <summary>Typed in-memory copy of the live catalog data needed for search; updated from committed changes (8).</summary>
public sealed class CatalogModel
{
    private readonly object _gate = new();
    public Dictionary<Guid, ItemRec> Items { get; } = new();
    public Dictionary<Guid, CatRec> Categories { get; } = new();
    public Dictionary<Guid, LocRec> Locations { get; } = new();
    public Dictionary<Guid, TagRec> Tags { get; } = new();
    public Dictionary<Guid, DefRec> Defs { get; } = new();
    public Dictionary<Guid, UnitRec> Units { get; } = new();
    public Dictionary<Guid, ProjRec> Projects { get; } = new();
    public Dictionary<Guid, StockRec> Stock { get; } = new();
    public Dictionary<Guid, InstRec> Instances { get; } = new();
    public Dictionary<Guid, AttRec> Attachments { get; } = new();
    public Dictionary<Guid, PurRec> Purchases { get; } = new();
    public Dictionary<Guid, LineRec> Lines { get; } = new();

    public bool DirtyAll { get; private set; } = true;
    public bool DirtyProjects { get; private set; } = true;
    public HashSet<Guid> DirtyItems { get; } = new();
    public HashSet<Guid> RemovedItems { get; } = new();
    public object Gate => _gate;

    public static readonly string[] TrackedTypes =
    [
        EntityTypes.Item, EntityTypes.Category, EntityTypes.Location, EntityTypes.Tag, EntityTypes.AttributeDef,
        EntityTypes.MeasureUnit, EntityTypes.Project, EntityTypes.StockEntry, EntityTypes.Instance, EntityTypes.Attachment,
        EntityTypes.PurchaseLine, EntityTypes.ProjectLine,
    ];

    public void ClearDirty()
    {
        DirtyAll = false;
        DirtyProjects = false;
        DirtyItems.Clear();
        RemovedItems.Clear();
    }

    /// <summary>Applies the current state of an entity (live or not) to the model.</summary>
    public void Apply(string type, Guid id, Entity? e)
    {
        lock (_gate)
        {
            if (e is null || !e.Live) Remove(type, id);
            else Put(e);
        }
    }

    private void Remove(string type, Guid id)
    {
        switch (type)
        {
            case EntityTypes.Item:
                if (Items.Remove(id)) { DirtyItems.Add(id); RemovedItems.Add(id); }
                break;
            case EntityTypes.Category: if (Categories.Remove(id)) DirtyAll = true; break;
            case EntityTypes.Location: if (Locations.Remove(id)) DirtyAll = true; break;
            case EntityTypes.Tag: if (Tags.Remove(id)) { DirtyAll = true; DirtyProjects = true; } break;
            case EntityTypes.AttributeDef: if (Defs.Remove(id)) DirtyAll = true; break;
            case EntityTypes.MeasureUnit: if (Units.Remove(id)) DirtyAll = true; break;
            case EntityTypes.Project: if (Projects.Remove(id)) DirtyProjects = true; break;
            case EntityTypes.StockEntry: if (Stock.Remove(id, out StockRec? s)) DirtyItems.Add(s.ItemId); break;
            case EntityTypes.Instance: if (Instances.Remove(id, out InstRec? i)) DirtyItems.Add(i.ItemId); break;
            case EntityTypes.Attachment: if (Attachments.Remove(id, out AttRec? a)) DirtyItems.Add(a.ItemId); break;
            case EntityTypes.PurchaseLine: if (Purchases.Remove(id, out PurRec? p)) DirtyItems.Add(p.ItemId); break;
            case EntityTypes.ProjectLine: if (Lines.Remove(id, out LineRec? l)) DirtyItems.Add(l.ItemId); break;
        }
    }

    private void Put(Entity e)
    {
        JsonObject d = e.Data;
        switch (e.Type)
        {
            case EntityTypes.Item:
                Items[e.Id] = ToItem(e);
                DirtyItems.Add(e.Id);
                break;
            case EntityTypes.Category:
                Categories[e.Id] = new CatRec(e.Id, d.Str("name") ?? "", d.GuidOf("parentId"), d.Strings("aliases").ToArray());
                DirtyAll = true;
                break;
            case EntityTypes.Location:
                Locations[e.Id] = new LocRec(e.Id, d.Str("name") ?? "", d.GuidOf("parentId"), d.Str("kind"), d.Str("description"), e.ShortCode);
                DirtyAll = true;
                break;
            case EntityTypes.Tag:
                Tags[e.Id] = new TagRec(e.Id, d.Str("name") ?? "");
                DirtyAll = true;
                DirtyProjects = true;
                break;
            case EntityTypes.AttributeDef:
            {
                Dictionary<Guid, string> labels = new();
                if (d["options"] is JsonArray opts)
                    foreach (JsonObject o in opts.OfType<JsonObject>())
                        if (o.GuidOf("id") is { } oid) labels[oid] = o.Str("label") ?? "";
                Defs[e.Id] = new DefRec(e.Id, d.Str("dataType") ?? "text", labels);
                DirtyAll = true;
                break;
            }
            case EntityTypes.MeasureUnit:
                Units[e.Id] = new UnitRec(e.Id, d.Str("symbol") ?? "", d.Dec("factor") ?? 1m);
                DirtyAll = true;
                break;
            case EntityTypes.Project:
                Projects[e.Id] = new ProjRec(e.Id, d.Str("name") ?? "", d.Str("description"), d.Guids("tagIds").ToArray(), e.ShortCode);
                DirtyProjects = true;
                break;
            case EntityTypes.StockEntry:
                Stock[e.Id] = new StockRec(d.GuidOf("itemId")!.Value, d.GuidOf("locationId"), d.Dec("quantity") ?? 0m);
                DirtyItems.Add(Stock[e.Id].ItemId);
                break;
            case EntityTypes.Instance:
                Instances[e.Id] = new InstRec(d.GuidOf("itemId")!.Value, d.GuidOf("locationId"), d.GuidOf("projectId"),
                    d.Str("status") ?? "active", d.Str("condition"));
                DirtyItems.Add(Instances[e.Id].ItemId);
                break;
            case EntityTypes.Attachment:
                if (d.Str("ownerType") == "item" && d.GuidOf("ownerId") is { } owner)
                {
                    Attachments[e.Id] = new AttRec(owner, d.Str("mimeType"));
                    DirtyItems.Add(owner);
                }
                break;
            case EntityTypes.PurchaseLine:
                if (d.GuidOf("itemId") is { } pi)
                {
                    Purchases[e.Id] = new PurRec(pi, d.Str("status") ?? "to_buy", d.Dec("quantity") ?? 0m);
                    DirtyItems.Add(pi);
                }
                break;
            case EntityTypes.ProjectLine:
                Lines[e.Id] = new LineRec(d.GuidOf("itemId")!.Value, d.GuidOf("projectId")!.Value, d.Dec("assignedQuantity") ?? 0m);
                DirtyItems.Add(Lines[e.Id].ItemId);
                break;
        }
    }

    private static ItemRec ToItem(Entity e)
    {
        JsonObject d = e.Data;
        List<(Guid, JsonObject)> attrs = new();
        if (d["attributes"] is JsonObject ao)
            foreach (KeyValuePair<string, JsonNode?> kv in ao)
                if (kv.Value is JsonObject v && Guid.TryParse(kv.Key, out Guid g)) attrs.Add((g, (JsonObject)v.DeepClone()));
        List<(string, string)> cf = new();
        if (d["customFields"] is JsonArray ca)
            foreach (JsonObject o in ca.OfType<JsonObject>()) cf.Add((o.Str("name") ?? "", o.Str("value") ?? ""));
        return new ItemRec
        {
            Id = e.Id, Name = d.Str("name") ?? "", Aliases = d.Strings("aliases").ToArray(), CategoryId = d.GuidOf("categoryId"),
            TagIds = d.Guids("tagIds").ToArray(), TrackingMode = d.Str("trackingMode") ?? "quantity", Mpn = d.Str("mpn"),
            Manufacturer = d.Str("manufacturer"), Notes = d.Str("notes"), Condition = d.Str("condition"), MinStock = d.Dec("minStock"),
            CustomFields = cf.ToArray(), Attrs = attrs, CreatedAt = e.CreatedAt, UpdatedAt = e.UpdatedAt, ShortCode = e.ShortCode,
            IsDraft = d.Bool("isDraft"),
        };
    }

    public async Task LoadAllAsync(IStore store, CancellationToken ct)
    {
        foreach (string type in TrackedTypes)
        {
            IReadOnlyList<Entity> list = await store.ReadAsync(tx => tx.ListAsync(type), ct);
            foreach (Entity e in list) Apply(type, e.Id, e);
        }
    }
}
