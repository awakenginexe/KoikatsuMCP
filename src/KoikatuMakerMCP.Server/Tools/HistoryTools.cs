using System.ComponentModel;
using System.Text.Json.Nodes;
using KoikatuMakerMCP.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace KoikatuMakerMCP.Server.Tools;

[McpServerToolType]
public sealed class HistoryTools(PluginSession session)
{
    [McpServerTool(Name = "undo")]
    [Description("Undo your own recent edits, newest first. action 'list' shows the history (id, label, age) without changing anything; action 'undo' " +
                 "reverts the newest 'steps' edits and reports what was undone and what remains. Works for every edit tool (chara_set, bone_set, asset_apply, asset_batch, hair_transform, accessory_set, texture_import, material): use it when an edit looked wrong instead of editing by hand. If a parameter or bone was changed by hand (or by a later call) after the edit, undo leaves that one alone and lists it under notes. " +
                 "An empty history is a normal answer, not an error. Switching or replacing outfits, loading a card, restoring a checkpoint and leaving the Maker clear the history; " +
                 "for bigger rollbacks use checkpoint.")]
    public Task<CallToolResult> Undo(
        [Description("'list' (default) or 'undo'.")] string action = "list",
        [Description("For 'undo': how many edits to revert, 1-50.")] int steps = 1,
        CancellationToken ct = default)
    {
        switch ((action ?? "list").Trim().ToLowerInvariant())
        {
            case "list":
                return session.RunAsync("history.list", null, TimeSpan.FromSeconds(15), ct);
            case "undo":
                if (steps is < 1 or > 50) return Bad("steps must be 1-50.");
                return session.RunAsync("history.undo", new JsonObject { ["steps"] = steps }, TimeSpan.FromSeconds(30), ct);
            default:
                return Bad("action must be 'list' or 'undo'.");
        }
    }

    [McpServerTool(Name = "checkpoint")]
    [Description("Whole-character rollback points saved as card files in the workspace. action 'create' saves the current character (all sliders, bones, outfits, plugin data) " +
                 "under a name (auto-named when omitted); at most 20 are kept and the oldest are pruned and reported. 'list' shows them. " +
                 "'restore' rolls the character back (same path as card_load, so ABMX data comes back too), clears the undo history and reports whether the result matches what was saved " +
                 "(verified true/false). 'delete' removes one. Create one before a risky series of edits; restore takes about as long as loading a card. Identify one by name or id, not both.")]
    public Task<CallToolResult> Checkpoint(
        [Description("'create', 'list', 'restore' or 'delete'.")] string action,
        [Description("create: the new name (unique, up to 60 characters). restore/delete: the checkpoint to use.")] string? name = null,
        [Description("restore/delete: the checkpoint id from 'list'.")] int? id = null,
        [Description("create: an optional note, e.g. what state this is.")] string? note = null,
        [Description("For restore only. " + MakerTools.DiscardHelp)] bool discard_unsaved = false,
        CancellationToken ct = default)
    {
        string act = (action ?? "").Trim().ToLowerInvariant();
        switch (act)
        {
            case "create":
                if (id is not null) return Bad("id is not used by create; give name and note.");
                var create = new JsonObject();
                if (!string.IsNullOrWhiteSpace(name)) create["name"] = name;
                if (!string.IsNullOrWhiteSpace(note)) create["note"] = note;
                return session.RunAsync("checkpoint.create", create, TimeSpan.FromSeconds(90), ct);
            case "list":
                return session.RunAsync("checkpoint.list", null, TimeSpan.FromSeconds(15), ct);
            case "restore":
            case "delete":
                if ((name is null) == (id is null)) return Bad("Give exactly one of name or id.");
                if (act == "restore" && !discard_unsaved) return MakerTools.RefuseDiscard();
                var args = new JsonObject();
                if (name is not null) args["name"] = name; else args["id"] = id;
                string cmd = "checkpoint." + act;
                return session.RunAsync(cmd, args, TimeSpan.FromSeconds(cmd == "checkpoint.restore" ? 120 : 20), ct);
            default:
                return Bad("action must be 'create', 'list', 'restore' or 'delete'.");
        }
    }

    private static Task<CallToolResult> Bad(string message) =>
        Task.FromResult(PluginSession.ErrorResult(new PluginException("BAD_ARGS", message, null)));
}
