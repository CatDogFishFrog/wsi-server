using System.Text.Json.Nodes;
using Wsi.Domain;

namespace Wsi.Application;

public sealed record LabelContent(string Kind, string ShortCode, string Name, string? Path);

public sealed class LabelLayout
{
    public const double PaddingMm = 1.5;
    public const double MinQrMm = 12;
    public bool Roll { get; init; }
    public double PageWidthMm { get; init; }
    public double PageHeightMm { get; init; }
    public double LabelWidthMm { get; init; }
    public double LabelHeightMm { get; init; }
    public int Columns { get; init; } = 1;
    public int Rows { get; init; } = 1;
    public double MarginTopMm { get; init; }
    public double MarginLeftMm { get; init; }
    public double GapXMm { get; init; }
    public double GapYMm { get; init; }
    public double QrSizeMm { get; init; }
    public bool ShowName { get; init; } = true;
    public bool ShowPath { get; init; } = true;
    public int PerPage => Roll ? 1 : Columns * Rows;
}

public interface ILabelRenderer
{
    byte[] Render(IReadOnlyList<LabelContent> labels, LabelLayout layout);
}

/// <summary>Resolves label targets and validates the layout (Server API section 12.3); rendering is delegated to <see cref="ILabelRenderer"/>.</summary>
public sealed class LabelService(IStore store, ILabelRenderer renderer)
{
    private const int MaxTargets = 500, MaxCopies = 100, MaxLabels = 2000;

    public static LabelLayout ParseLayout(JsonObject? o)
    {
        Dictionary<string, string> errors = new();
        if (o is null) throw Invalid("layout", "required");
        double Num(string key, double? def = null, double min = 0)
        {
            if (o[key].IsNull()) { if (def is { } d) return d; errors[key] = "required"; return 0; }
            if (o[key] is JsonValue v && v.TryGetValue<double>(out double x) && x >= min && x <= 1000) return x;
            errors[key] = "invalid_number";
            return 0;
        }
        int Int(string key, int def)
        {
            if (o[key].IsNull()) { if (def < 0) errors[key] = "required"; return def; }
            if (o[key] is JsonValue v && v.TryGetValue<int>(out int x) && x >= 1 && x <= 100) return x;
            errors[key] = "invalid_integer";
            return def;
        }
        string? mode = o.Str("mode");
        if (mode is not ("sheet" or "roll")) errors["mode"] = "invalid_value";
        bool roll = mode == "roll";
        string page = o.Str("pageSize") ?? "A4";
        if (!roll && page is not ("A4" or "Letter")) errors["pageSize"] = "invalid_value";
        double w = Num("labelWidthMm", min: 1);
        double h = Num("labelHeightMm", min: 1);
        double qr = Num("qrSizeMm");
        LabelLayout layout = new()
        {
            Roll = roll, PageWidthMm = page == "Letter" ? 215.9 : 210, PageHeightMm = page == "Letter" ? 279.4 : 297,
            LabelWidthMm = w, LabelHeightMm = h, QrSizeMm = qr,
            Columns = roll ? 1 : Int("columns", -1), Rows = roll ? 1 : Int("rows", -1),
            MarginTopMm = roll ? 0 : Num("marginTopMm", 0), MarginLeftMm = roll ? 0 : Num("marginLeftMm", 0),
            GapXMm = roll ? 0 : Num("gapXMm", 0), GapYMm = roll ? 0 : Num("gapYMm", 0),
            ShowName = o["showName"].IsNull() || o.Bool("showName", true), ShowPath = o["showPath"].IsNull() || o.Bool("showPath", true),
        };
        if (errors.Count > 0) throw Invalid("layout", errors);
        if (qr < LabelLayout.MinQrMm) throw Invalid("qrSizeMm", $"must_be_at_least_{LabelLayout.MinQrMm}");
        double need = qr + 2 * LabelLayout.PaddingMm;
        if (need > h || need > w)
            throw Invalid("qrSizeMm", "qr_does_not_fit_label", $"QR code of {qr} mm does not fit a {w}x{h} mm label");
        if (w - need < 8) throw Invalid("qrSizeMm", "no_room_for_text", "No room for text next to the QR code");
        if (!roll)
        {
            double gridW = layout.MarginLeftMm + layout.Columns * w + (layout.Columns - 1) * layout.GapXMm;
            double gridH = layout.MarginTopMm + layout.Rows * h + (layout.Rows - 1) * layout.GapYMm;
            if (gridW > layout.PageWidthMm + 0.01 || gridH > layout.PageHeightMm + 0.01)
                throw Invalid("layout", "grid_does_not_fit_page", $"The label grid ({gridW:0.#}x{gridH:0.#} mm) does not fit the {page} page");
        }
        return layout;
    }

    private static DomainException Invalid(string field, string error, string? message = null) =>
        DomainException.Validation(field, error, message);

    private static DomainException Invalid(string field, Dictionary<string, string> errors)
    {
        JsonObject fe = new();
        foreach (KeyValuePair<string, string> kv in errors) fe[kv.Key] = kv.Value;
        return new DomainException(ErrorCodes.ValidationFailed, "Invalid label layout", new JsonObject { ["fieldErrors"] = fe });
    }

    public async Task<byte[]> RenderAsync(JsonObject request, CancellationToken ct)
    {
        LabelLayout layout = ParseLayout(request.Obj("layout"));
        int copies = 1;
        if (!request["copies"].IsNull())
        {
            if (request["copies"] is not JsonValue cv || !cv.TryGetValue<int>(out copies) || copies < 1 || copies > MaxCopies)
                throw Invalid("copies", "must_be_1_to_100");
        }
        if (request["targets"] is not JsonArray targets || targets.Count == 0 || targets.Count > MaxTargets)
            throw Invalid("targets", "must_have_1_to_500_items");
        if (targets.Count * copies > MaxLabels) throw Invalid("copies", "too_many_labels");

        List<LabelContent> labels = await store.ReadAsync(async tx =>
        {
            List<LabelContent> list = new();
            foreach (JsonNode? t in targets)
            {
                if (t is not JsonObject to) throw Invalid("targets", "must_be_objects");
                string? kind = to.Str("kind");
                string? type = kind switch { "location" => EntityTypes.Location, "project" => EntityTypes.Project, "item" => EntityTypes.Item, _ => null };
                if (type is null) throw Invalid("targets", "invalid_kind");
                Guid id = to.GuidOf("id") ?? throw Invalid("targets", "invalid_id");
                Entity? e = await tx.GetAsync(type, id);
                if (e is null || !e.Live) throw new DomainException(ErrorCodes.ReferenceNotFound, $"{kind} {id} does not exist");
                if (e.ShortCode is null) throw Invalid("targets", "no_short_code", $"{kind} {id} has no shortCode");
                string? path = null;
                if (type == EntityTypes.Location && layout.ShowPath)
                {
                    List<string> parts = new();
                    Guid? cur = e.Data.GuidOf("parentId");
                    int guard = 0;
                    while (cur is not null && guard++ < 1000)
                    {
                        Entity? p = await tx.GetAsync(EntityTypes.Location, cur.Value);
                        if (p is null) break;
                        parts.Add(p.Data.Str("name") ?? "");
                        cur = p.Data.GuidOf("parentId");
                    }
                    parts.Reverse();
                    if (parts.Count > 0) path = string.Join(" / ", parts);
                }
                list.Add(new LabelContent(kind![0] switch { 'l' => "L", 'p' => "P", _ => "I" }, e.ShortCode, e.Data.Str("name") ?? "", path));
            }
            return list;
        }, ct);

        List<LabelContent> all = new();
        foreach (LabelContent l in labels) for (int i = 0; i < copies; i++) all.Add(l);
        return renderer.Render(all, layout);
    }
}
