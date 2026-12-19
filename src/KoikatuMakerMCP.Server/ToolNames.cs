using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace KoikatuMakerMCP.Server;

/// <summary>
/// The plugin talks in its own command names (chara.set, maker.enter, ...). The model only knows the MCP tool names, so every
/// hint, note and message that goes back to it is rewritten here once instead of keeping two vocabularies in 100+ plugin strings.
/// </summary>
public static class ToolNames
{
    private static readonly Dictionary<string, string> Map = new()
    {
        ["maker.status"] = "maker_status", ["sys.info"] = "maker_status", ["sys.log"] = "plugin_log",
        ["maker.enter"] = "maker_open", ["maker.exit"] = "maker_close",
        ["card.load"] = "card_load", ["card.save"] = "card_save",
        ["camera.get"] = "camera", ["camera.set"] = "camera", ["capture.shot"] = "capture",
        ["chara.get"] = "chara_get", ["chara.set"] = "chara_set", ["chara.reset"] = "chara_reset", ["chara.shape"] = "shape_raw",
        ["asset.search"] = "asset_search", ["asset.categories"] = "asset_search", ["asset.sheet"] = "asset_sheet", ["asset.worn"] = "asset_worn",
        ["asset.batch"] = "asset_batch", ["hair.transform"] = "hair_transform",
        ["asset.apply"] = "asset_apply", ["asset.color"] = "asset_apply", ["accessory.set"] = "accessory_set",
        ["deps.list"] = "deps", ["deps.card"] = "deps", ["catalog.refresh"] = "catalog_refresh",
        ["bone.list"] = "bone_list", ["bone.get"] = "bone_get", ["bone.set"] = "bone_set", ["bone.reset"] = "bone_set",
        ["history.undo"] = "undo", ["history.list"] = "undo", ["texture.undo"] = "undo",
        ["checkpoint.create"] = "checkpoint", ["checkpoint.list"] = "checkpoint", ["checkpoint.restore"] = "checkpoint",
        ["texture.targets"] = "texture_targets", ["overlay.list"] = "texture_targets",
        ["texture.export"] = "texture_export", ["uv.export"] = "texture_export",
        ["texture.check"] = "texture_import", ["texture.import"] = "texture_import", ["texture.restore"] = "texture_import",
        ["material.list"] = "material", ["material.get"] = "material", ["material.set"] = "material",
        ["workspace.info"] = "workspace_info", ["task.create"] = "paint_task", ["task.status"] = "paint_task",
        ["sys.commands"] = "the tool list"
    };

    private static readonly Regex Names = new(
        @"(?<![A-Za-z0-9_.])(" + string.Join("|", Map.Keys.OrderByDescending(k => k.Length).Select(Regex.Escape)) + @")(?![A-Za-z0-9_])",
        RegexOptions.Compiled);

    public static string Rewrite(string text) => Names.Replace(text, m => Map[m.Value]);

    /// <summary>Rewrites sentences (string values containing a space) anywhere in a result; bare values such as a command echoed as data stay as they are.</summary>
    public static JsonNode? RewriteStrings(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (string key in o.Select(p => p.Key).ToList())
                {
                    if (o[key] is JsonValue v) { string? r = Sentence(v); if (r != null) o[key] = r; }
                    else RewriteStrings(o[key]);
                }
                return o;
            case JsonArray a:
                for (int i = 0; i < a.Count; i++)
                {
                    if (a[i] is JsonValue v) { string? r = Sentence(v); if (r != null) a[i] = r; }
                    else RewriteStrings(a[i]);
                }
                return a;
            case JsonValue v:
                string? s = Sentence(v);
                return s == null ? v : JsonValue.Create(s);
            default:
                return node;
        }
    }

    private static string? Sentence(JsonValue v) => v.TryGetValue(out string? s) && s.Contains(' ') ? Rewrite(s) : null;
}
