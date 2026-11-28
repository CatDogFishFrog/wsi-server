using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Wsi.Domain;

namespace Wsi.Application;

/// <summary>Minimal RFC 4180 CSV reader with delimiter and encoding detection (contract 11.2).</summary>
public static class CsvParser
{
    public static (string Text, string Encoding) Decode(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return (new UTF8Encoding(false).GetString(bytes, 3, bytes.Length - 3), "utf-8-bom");
        try
        {
            return (new UTF8Encoding(false, true).GetString(bytes), "utf-8");
        }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return (Encoding.GetEncoding(1251).GetString(bytes), "windows-1251");
        }
    }

    public static char DetectDelimiter(string text)
    {
        char[] candidates = [';', ',', '\t'];
        var best = ';';
        var bestScore = -1;
        foreach (var c in candidates)
        {
            var counts = new List<int>();
            var inQuotes = false;
            var n = 0;
            foreach (var ch in text)
            {
                if (ch == '"') inQuotes = !inQuotes;
                else if (!inQuotes && ch == '\n')
                {
                    counts.Add(n);
                    n = 0;
                    if (counts.Count >= 10) break;
                }
                else if (!inQuotes && ch == c) n++;
            }
            if (n > 0 && counts.Count < 10) counts.Add(n);
            if (counts.Count == 0) continue;
            var min = counts.Min();
            if (min > bestScore) { bestScore = min; best = c; }
        }
        return best;
    }

    public static List<string[]> Parse(string text, char delimiter)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var sb = new StringBuilder();
        var inQuotes = false;
        var any = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { sb.Append('"'); i++; }
                    else inQuotes = false;
                }
                else sb.Append(ch);
                continue;
            }
            if (ch == '"') { inQuotes = true; any = true; }
            else if (ch == delimiter) { row.Add(sb.ToString()); sb.Clear(); any = true; }
            else if (ch is '\r' or '\n')
            {
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                if (any || sb.Length > 0) { row.Add(sb.ToString()); rows.Add(row.ToArray()); }
                row.Clear();
                sb.Clear();
                any = false;
            }
            else { sb.Append(ch); any = true; }
        }
        if (any || sb.Length > 0) { row.Add(sb.ToString()); rows.Add(row.ToArray()); }
        return rows;
    }

    public static string Escape(string? value, char delimiter)
    {
        if (string.IsNullOrEmpty(value)) return "";
        return value.IndexOfAny([delimiter, '"', '\r', '\n']) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }
}

public sealed class ImportService(IStore store, IImportStore files, IJobQueue jobs, UpsertCommand upsert, StockCommand stock,
    EntityWriter writer, RulesRegistry rules) : IJobHandler
{
    private const long MaxBytes = 64L * 1024 * 1024;
    private static readonly string[] MappingKeys = ["name", "quantity", "uom", "location", "category", "tags", "manufacturer", "mpn", "notes", "condition", "minStock"];

    public string Kind => "import";

    public async Task<JsonObject> UploadAsync(Stream body, string? fileName, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        var buffer = new byte[81920];
        int n;
        while ((n = await body.ReadAsync(buffer, ct)) > 0)
        {
            ms.Write(buffer, 0, n);
            if (ms.Length > MaxBytes) throw new DomainException(ErrorCodes.PayloadTooLarge, "CSV file is too large");
        }
        if (ms.Length == 0) throw new DomainException(ErrorCodes.BadRequest, "Empty body");
        var bytes = ms.ToArray();
        var (text, encoding) = CsvParser.Decode(bytes);
        var delimiter = CsvParser.DetectDelimiter(text);
        var rows = CsvParser.Parse(text, delimiter);
        if (rows.Count == 0) throw new DomainException(ErrorCodes.ValidationFailed, "The file contains no rows");
        var id = await files.SaveAsync(bytes, fileName ?? "import.csv", ct);
        var width = rows.Max(r => r.Length);
        var columns = new JsonArray();
        for (var i = 0; i < width; i++)
        {
            var samples = rows.Skip(1).Select(r => i < r.Length ? r[i] : "").Where(s => s.Length > 0).Take(3);
            columns.Add(new JsonObject
            {
                ["index"] = i, ["name"] = rows[0].ElementAtOrDefault(i) ?? "", ["samples"] = JsonX.ArrayOf(samples),
            });
        }
        return new JsonObject
        {
            ["importId"] = Fmt.G(id),
            ["delimiter"] = delimiter == '\t' ? "\t" : delimiter.ToString(),
            ["encoding"] = encoding, ["columns"] = columns, ["rowCount"] = rows.Count,
        };
    }

    public async Task<Guid> CommitAsync(Guid importId, JsonObject body, CancellationToken ct)
    {
        var bytes = await files.LoadAsync(importId, ct) ?? throw new DomainException(ErrorCodes.NotFound, "Import session not found");
        var (text, _) = CsvParser.Decode(bytes);
        var width = CsvParser.Parse(text, CsvParser.DetectDelimiter(text)).Max(r => r.Length);
        var errors = new Dictionary<string, string>();
        if (body["mapping"] is not JsonObject mapping) errors["mapping"] = "required";
        else
        {
            foreach (var (k, v) in mapping)
            {
                if (!MappingKeys.Contains(k)) errors[$"mapping.{k}"] = "unknown_key";
                else if (v is not JsonValue jv || !jv.TryGetValue<int>(out var idx) || idx < 0 || idx >= width) errors[$"mapping.{k}"] = "invalid_column";
            }
            if (!mapping.ContainsKey("name")) errors["mapping.name"] = "required";
        }
        if (body["attributes"] is JsonArray attrs)
            foreach (var a in attrs)
                if (a is not JsonObject ao || ao.Long("column") is not { } col || col < 0 || col >= width || ao.GuidOf("attributeDefId") is null)
                    errors["attributes"] = "invalid_entry";
        if (errors.Count > 0)
        {
            var fe = new JsonObject();
            foreach (var kv in errors) fe[kv.Key] = kv.Value;
            throw new DomainException(ErrorCodes.ValidationFailed, "Invalid import mapping", new JsonObject { ["fieldErrors"] = fe });
        }
        var payload = (JsonObject)body.DeepClone();
        payload["importId"] = Fmt.G(importId);
        return await jobs.EnqueueAsync(Kind, payload, ct);
    }

    public async Task<JsonObject?> RunAsync(JobContext job, CancellationToken ct)
    {
        var p = job.Payload;
        var importId = p.GuidOf("importId")!.Value;
        var bytes = await files.LoadAsync(importId, ct) ?? throw new InvalidOperationException("Import file is missing");
        var (text, _) = CsvParser.Decode(bytes);
        var rows = CsvParser.Parse(text, CsvParser.DetectDelimiter(text));
        var header = p.Bool("firstRowIsHeader", true);
        var mapping = p.Obj("mapping")!;
        var opts = p.Obj("options") ?? new JsonObject();
        var sep = opts.Str("pathSeparator") ?? ">";
        var tagSep = opts.Str("tagSeparator") ?? ",";
        var createCats = opts.Bool("createMissingCategories");
        var createLocs = opts.Bool("createMissingLocations");
        var draft = opts.Bool("markAsDraft");
        var attrCols = p.Arr("attributes")?.OfType<JsonObject>().ToList() ?? [];

        int? Col(string key) => mapping[key] is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;
        string Cell(string[] r, int? col) => col is { } c && c < r.Length ? r[c].Trim() : "";

        var created = 0;
        var skipped = 0;
        var errors = new JsonArray();
        var start = header ? 1 : 0;
        var total = rows.Count - start;
        for (var i = start; i < rows.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var r = rows[i];
            var rowNo = i + 1;
            if (r.All(string.IsNullOrWhiteSpace)) { skipped++; continue; }
            try
            {
                await store.WriteAsync(async tx =>
                {
                    var c = new OpContext
                    {
                        Tx = tx, Actor = new ActorContext(null, "import", "system"), OccurredAt = tx.Now, MutationId = Ids.New(),
                        Writer = writer, Rules = rules,
                    };
                    await ImportRowAsync(c, r, Cell, Col, sep, tagSep, createCats, createLocs, draft, attrCols);
                    return 0;
                }, ct);
                created++;
            }
            catch (MutationException ex)
            {
                errors.Add(new JsonObject { ["row"] = rowNo, ["message"] = Describe(ex) });
            }
            catch (FormatException ex)
            {
                errors.Add(new JsonObject { ["row"] = rowNo, ["message"] = ex.Message });
            }
            if ((i - start) % 20 == 0) await job.ReportProgress(i - start + 1, total);
        }
        await job.ReportProgress(total, total);
        return new JsonObject { ["created"] = created, ["skipped"] = skipped, ["errors"] = errors };
    }

    private static string Describe(MutationException ex)
    {
        if (ex.Details?["fieldErrors"] is JsonObject fe && fe.Count > 0)
            return ex.Message + " (" + string.Join(", ", fe.Select(kv => $"{kv.Key}: {kv.Value}")) + ")";
        return ex.Message;
    }

    private async Task ImportRowAsync(OpContext c, string[] r, Func<string[], int?, string> cell, Func<string, int?> col, string sep,
        string tagSep, bool createCats, bool createLocs, bool draft, List<JsonObject> attrCols)
    {
        var name = cell(r, col("name"));
        if (name.Length == 0) throw new FormatException("Name is empty");
        var fields = new JsonObject { ["name"] = name, ["trackingMode"] = "quantity", ["isDraft"] = draft };

        var catText = cell(r, col("category"));
        Entity? category = null;
        if (catText.Length > 0)
        {
            category = await ResolvePathAsync(c, EntityTypes.Category, catText, sep, createCats, "category");
            fields["categoryId"] = Fmt.G(category.Id);
        }

        var uomText = cell(r, col("uom"));
        var uoms = await c.Tx.ListAsync(EntityTypes.Uom);
        Entity? uom = null;
        if (uomText.Length > 0)
        {
            var key = NaturalComparer.Key(uomText);
            uom = uoms.FirstOrDefault(u => NaturalComparer.Key(u.Data.Str("symbol") ?? "") == key || NaturalComparer.Key(u.Data.Str("name") ?? "") == key)
                  ?? throw new FormatException($"Unknown unit of measure '{uomText}'");
        }
        else if (category?.Data.GuidOf("defaultUomId") is { } d) uom = uoms.FirstOrDefault(u => u.Id == d);
        uom ??= uoms.FirstOrDefault(u => u.Data.Str("symbol") == "шт") ?? throw new FormatException("No unit of measure given and the default 'шт' does not exist");
        fields["uomId"] = Fmt.G(uom.Id);

        var qtyText = cell(r, col("quantity"));
        decimal qty = 0;
        if (qtyText.Length > 0 && !Dec.TryParse(qtyText.Replace(',', '.'), out qty)) throw new FormatException($"Invalid quantity '{qtyText}'");
        var minText = cell(r, col("minStock"));
        if (minText.Length > 0)
        {
            if (!Dec.TryParse(minText.Replace(',', '.'), out var min)) throw new FormatException($"Invalid minStock '{minText}'");
            fields["minStock"] = Dec.Format(min);
        }
        var cond = cell(r, col("condition"));
        if (cond.Length > 0)
        {
            var match = Enums.Conditions.FirstOrDefault(x => string.Equals(x, cond, StringComparison.OrdinalIgnoreCase))
                        ?? throw new FormatException($"Unknown condition '{cond}'");
            fields["condition"] = match;
        }
        foreach (var (key, f) in new[] { ("manufacturer", "manufacturer"), ("mpn", "mpn"), ("notes", "notes") })
        {
            var v = cell(r, col(key));
            if (v.Length > 0) fields[f] = v;
        }

        var tagText = cell(r, col("tags"));
        if (tagText.Length > 0)
        {
            var tags = await c.Tx.ListAsync(EntityTypes.Tag);
            var ids = new List<Guid>();
            foreach (var t in tagText.Split(tagSep, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                var key = NaturalComparer.Key(t);
                var tag = tags.FirstOrDefault(x => NaturalComparer.Key(x.Data.Str("name") ?? "") == key);
                if (tag is null)
                {
                    var id = Ids.New();
                    tag = await upsert.ExecuteAsync(c, EntityTypes.Tag, id, null, new JsonObject { ["name"] = t });
                    tags = [.. tags, tag];
                }
                if (!ids.Contains(tag.Id)) ids.Add(tag.Id);
            }
            fields["tagIds"] = JsonX.ArrayOf(ids);
        }

        var attributes = new JsonObject();
        foreach (var a in attrCols)
        {
            var colIdx = (int)a.Long("column")!.Value;
            var raw = colIdx < r.Length ? r[colIdx].Trim() : "";
            if (raw.Length == 0) continue;
            var defId = a.GuidOf("attributeDefId")!.Value;
            var def = await c.Tx.GetAsync(EntityTypes.AttributeDef, defId);
            if (def is null || !def.Live) throw new FormatException($"Attribute {defId} does not exist");
            attributes[Fmt.G(defId)] = ToAttributeValue(def, raw, a.GuidOf("unitId"), tagSep);
        }
        if (attributes.Count > 0) fields["attributes"] = attributes;

        var itemId = Ids.New();
        await upsert.ExecuteAsync(c, EntityTypes.Item, itemId, null, fields);

        if (qty > 0)
        {
            Guid? locId = null;
            var locText = cell(r, col("location"));
            if (locText.Length > 0)
                locId = (await ResolvePathAsync(c, EntityTypes.Location, locText, sep, createLocs, "location")).Id;
            await stock.ExecuteAsync(c, new JsonObject
            {
                ["itemId"] = Fmt.G(itemId), ["kind"] = "in", ["quantity"] = Dec.Format(qty), ["toLocationId"] = JsonX.FromGuid(locId),
                ["reason"] = "other",
            });
        }
    }

    private static JsonObject ToAttributeValue(Entity def, string raw, Guid? unitId, string listSep)
    {
        switch (def.Data.Str("dataType"))
        {
            case "text": return new JsonObject { ["text"] = raw };
            case "url": return new JsonObject { ["url"] = raw };
            case "date": return new JsonObject { ["date"] = raw };
            case "number" or "integer":
                if (!Dec.TryParse(raw.Replace(',', '.'), out var d)) throw new FormatException($"Invalid number '{raw}'");
                return new JsonObject { ["amount"] = Dec.Format(d), ["unitId"] = JsonX.FromGuid(unitId) };
            case "boolean":
                return raw.ToLowerInvariant() switch
                {
                    "true" or "1" or "yes" or "так" or "y" => new JsonObject { ["bool"] = true },
                    "false" or "0" or "no" or "ні" or "n" => new JsonObject { ["bool"] = false },
                    _ => throw new FormatException($"Invalid boolean '{raw}'"),
                };
            case "enum":
                return new JsonObject { ["optionId"] = Fmt.G(FindOption(def, raw)) };
            case "multi_enum":
                return new JsonObject
                {
                    ["optionIds"] = JsonX.ArrayOf(raw.Split(listSep, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                        .Select(x => FindOption(def, x)).Distinct()),
                };
            default: throw new FormatException("Unsupported attribute type");
        }
    }

    private static Guid FindOption(Entity def, string label)
    {
        var key = NaturalComparer.Key(label);
        foreach (var o in def.Data.Arr("options")?.OfType<JsonObject>() ?? [])
            if (NaturalComparer.Key(o.Str("label") ?? "") == key) return o.GuidOf("id")!.Value;
        throw new FormatException($"Unknown option '{label}'");
    }

    private async Task<Entity> ResolvePathAsync(OpContext c, string type, string path, string sep, bool create, string what)
    {
        var parts = path.Split(sep, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) throw new FormatException($"Empty {what} path");
        var all = (await c.Tx.ListAsync(type)).ToList();
        Entity? current = null;
        foreach (var part in parts)
        {
            var parentId = current?.Id;
            var key = NaturalComparer.Key(part);
            var next = all.FirstOrDefault(e => e.Data.GuidOf("parentId") == parentId && NaturalComparer.Key(e.Data.Str("name") ?? "") == key);
            if (next is null)
            {
                if (!create) throw new FormatException($"Unknown {what} '{part}' (path '{path}')");
                next = await upsert.ExecuteAsync(c, type, Ids.New(), null,
                    new JsonObject { ["name"] = part, ["parentId"] = JsonX.FromGuid(parentId) });
                all.Add(next);
            }
            current = next;
        }
        return current!;
    }
}

/// <summary>CSV and JSON snapshot export (contract 11.3).</summary>
public sealed class ExportService(IStore store)
{
    public async Task WriteItemsCsvAsync(Stream output, CancellationToken ct)
    {
        const char D = ';';
        var data = await store.ReadAsync(async tx => new
        {
            Items = await tx.ListAsync(EntityTypes.Item),
            Cats = (await tx.ListAsync(EntityTypes.Category)).ToDictionary(e => e.Id),
            Tags = (await tx.ListAsync(EntityTypes.Tag)).ToDictionary(e => e.Id),
            Uoms = (await tx.ListAsync(EntityTypes.Uom)).ToDictionary(e => e.Id),
            Locs = (await tx.ListAsync(EntityTypes.Location)).ToDictionary(e => e.Id),
            Stock = (await tx.ListAsync(EntityTypes.StockEntry)).ToLookup(e => e.Data.GuidOf("itemId")),
            Inst = (await tx.ListAsync(EntityTypes.Instance)).Where(i => i.Data.Str("status") == "active").ToLookup(e => e.Data.GuidOf("itemId")),
        }, ct);

        string PathOf(Dictionary<Guid, Entity> all, Guid? id, string sep)
        {
            var parts = new List<string>();
            var guard = 0;
            while (id is not null && all.TryGetValue(id.Value, out var e) && guard++ < 1000)
            {
                parts.Add(e.Data.Str("name") ?? "");
                id = e.Data.GuidOf("parentId");
            }
            parts.Reverse();
            return string.Join(sep, parts);
        }

        await using var w = new StreamWriter(output, new UTF8Encoding(true), 65536, leaveOpen: true);
        w.NewLine = "\r\n";
        string[] header = ["id", "name", "aliases", "category", "tags", "trackingMode", "total", "uom", "locations", "minStock", "condition",
            "manufacturer", "mpn", "notes", "shortCode"];
        await w.WriteLineAsync(string.Join(D, header));
        foreach (var item in data.Items.OrderBy(i => i.Data.Str("name"), NaturalComparer.Instance))
        {
            var d = item.Data;
            var unit = d.Str("trackingMode") == "unit";
            var places = new List<string>();
            decimal total;
            if (unit)
            {
                var inst = data.Inst[item.Id].ToList();
                total = inst.Count;
                foreach (var g in inst.GroupBy(i => i.Data.GuidOf("locationId")))
                    places.Add($"{(g.Key is null ? "—" : PathOf(data.Locs, g.Key, " > "))}: {g.Count()}");
            }
            else
            {
                var entries = data.Stock[item.Id].ToList();
                total = entries.Sum(e => e.Data.Dec("quantity") ?? 0);
                foreach (var e in entries)
                    places.Add($"{(e.Data.GuidOf("locationId") is { } l ? PathOf(data.Locs, l, " > ") : "—")}: {e.Data.Str("quantity")}");
            }
            var cells = new[]
            {
                Fmt.G(item.Id), d.Str("name"), string.Join(", ", d.Strings("aliases")),
                d.GuidOf("categoryId") is { } cid ? PathOf(data.Cats, cid, " > ") : "",
                string.Join(", ", d.Guids("tagIds").Where(data.Tags.ContainsKey).Select(t => data.Tags[t].Data.Str("name"))),
                d.Str("trackingMode"), Dec.Format(total),
                d.GuidOf("uomId") is { } u && data.Uoms.TryGetValue(u, out var ue) ? ue.Data.Str("symbol") : "",
                string.Join(" | ", places), d.Str("minStock"), d.Str("condition"), d.Str("manufacturer"), d.Str("mpn"), d.Str("notes"),
                item.ShortCode,
            };
            await w.WriteLineAsync(string.Join(D, cells.Select(x => CsvParser.Escape(x, D))));
        }
        await w.FlushAsync(ct);
    }

    public async Task WriteSnapshotAsync(Stream output, CancellationToken ct)
    {
        await using var w = new System.Text.Json.Utf8JsonWriter(output, new System.Text.Json.JsonWriterOptions { Indented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        w.WriteStartObject();
        foreach (var type in EntityTypes.All)
        {
            var list = await store.ReadAsync(tx => tx.ListAsync(type), ct);
            w.WriteStartArray(type);
            foreach (var e in list) e.ToSyncData().WriteTo(w);
            w.WriteEndArray();
        }
        w.WriteEndObject();
        await w.FlushAsync(ct);
    }
}
