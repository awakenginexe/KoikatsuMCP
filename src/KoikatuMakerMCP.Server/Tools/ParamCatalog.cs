using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace KoikatuMakerMCP.Server.Tools;

/// <summary>Read-only view of the embedded data/params.json for param_list. Validation of values stays in the plugin.</summary>
public sealed class ParamCatalog
{
    private sealed record Group(string Id, string Label);

    private sealed record Row(string Key, string Group, string Type, string Range, string Default, string Text, string Measured, string Haystack);

    private const string MeasuredMarker = " Measured in the game: ";
    private const int DetailRows = 8;

    private readonly List<Group> groups = [];
    private readonly List<Row> rows = [];

    public int Count => rows.Count;

    public static ParamCatalog Load()
    {
        using var s = typeof(ParamCatalog).Assembly.GetManifestResourceStream("params.json")
                      ?? throw new InvalidOperationException("params.json is not embedded in the server assembly.");
        using var doc = JsonDocument.Parse(s);
        var cat = new ParamCatalog();
        var root = doc.RootElement;
        foreach (var g in root.GetProperty("groups").EnumerateArray())
            cat.groups.Add(new Group(g.GetProperty("id").GetString()!, g.GetProperty("label").GetString()!));
        foreach (var p in root.GetProperty("params").EnumerateArray())
            cat.rows.Add(MakeRow(p));
        return cat;
    }

    private static Row MakeRow(JsonElement p)
    {
        string key = p.GetProperty("key").GetString()!;
        string type = p.GetProperty("type").GetString()!;
        string desc = p.GetProperty("desc").GetString()!;
        var inv = CultureInfo.InvariantCulture;
        string Num(JsonElement e) => e.GetDouble().ToString("0.####", inv);

        string range = type switch
        {
            "float" => Num(p.GetProperty("min")) + ".." + Num(p.GetProperty("max"))
                       + (p.GetProperty("unlockable").GetBoolean() ? $" (unlocked {Num(p.GetProperty("ext_min"))}..{Num(p.GetProperty("ext_max"))})" : ""),
            "bool" => "true|false",
            "color" => "#RRGGBB[AA]",
            "enum" => string.Join(", ", p.GetProperty("enum").EnumerateArray().Select(e => $"{e.GetProperty("v").GetInt64()}={e.GetProperty("name").GetString()}")),
            "asset_id" => "list id, category " + p.GetProperty("category").GetInt32(),
            _ => "?"
        };
        var def = p.GetProperty("default");
        string defText = def.ValueKind switch
        {
            JsonValueKind.Number => def.GetDouble().ToString("0.####", inv),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => def.GetString() ?? ""
        };
        string tags = p.TryGetProperty("tags", out var t) ? string.Join(' ', t.EnumerateArray().Select(x => x.GetString())) : "";
        string note = p.TryGetProperty("note", out var n) ? " " + n.GetString() : "";
        int m = desc.IndexOf(MeasuredMarker, StringComparison.Ordinal);
        string brief = m < 0 ? desc : desc[..m];
        return new Row(key, p.GetProperty("group").GetString()!, type, range, defText, brief + note, m < 0 ? "" : desc[m..],
            (key + " " + p.GetProperty("label").GetString() + " " + desc + " " + tags).ToLowerInvariant());
    }

    /// <summary>One line per group: id, parameter count, label.</summary>
    public string GroupSummary()
    {
        var sb = new StringBuilder("group | params | what\n");
        foreach (var g in groups)
            sb.Append(g.Id).Append(" | ").Append(rows.Count(r => r.Group == g.Id)).Append(" | ").Append(g.Label).Append('\n');
        sb.Append("Total ").Append(rows.Count).Append(" parameters. Pass group (prefix ok, e.g. \"face.eye\", \"body\") and/or query to list rows.");
        return sb.ToString();
    }

    /// <summary>Rows matching group (dotted prefix) and all query words, paged. Throws ArgumentException for an unknown group.</summary>
    public string List(string? group, string? query, int limit, int offset)
    {
        if (!string.IsNullOrWhiteSpace(group) && !groups.Any(g => Matches(g.Id, group)))
            throw new ArgumentException($"Unknown group \"{group}\". Groups: {string.Join(", ", groups.Select(g => g.Id))}.");
        var words = (query ?? "").ToLowerInvariant().Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
        var hits = rows.Where(r => (string.IsNullOrWhiteSpace(group) || Matches(r.Group, group)) && words.All(w => r.Haystack.Contains(w))).ToList();

        limit = Math.Clamp(limit, 1, 200);
        offset = Math.Max(0, offset);
        var sb = new StringBuilder("key | type | range | default | description\n");
        int shown = Math.Max(0, Math.Min(limit, hits.Count - offset));
        bool detail = shown <= DetailRows; // long measured notes only for focused lookups, to keep wide listings short
        foreach (var r in hits.Skip(offset).Take(limit))
            sb.Append(r.Key).Append(" | ").Append(r.Type).Append(" | ").Append(r.Range).Append(" | ").Append(r.Default).Append(" | ").Append(r.Text).Append(detail ? r.Measured : "").Append('\n');
        sb.Append(hits.Count == 0 ? "No match." : $"Showing {shown} of {hits.Count} from offset {offset}." + (offset + shown < hits.Count ? $" Next: offset={offset + shown}." : ""));
        if (!detail && hits.Skip(offset).Take(limit).Any(r => r.Measured.Length > 0))
            sb.Append($" How far a slider really moves the face or body (measured in the game) is shown when {DetailRows} or fewer rows match: query one key or a narrow group.");
        return sb.ToString();
    }

    private static bool Matches(string groupId, string spec) =>
        groupId == spec || groupId.StartsWith(spec + ".", StringComparison.Ordinal);
}
