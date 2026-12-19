using System.ComponentModel;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace KoikatuMakerMCP.Server.Tools;

[McpServerToolType]
public sealed class MakerEditTools(PluginSession session)
{
    private Task<CallToolResult> Run(string command, JsonObject args, CancellationToken ct)
    {
        foreach (var key in args.Where(p => p.Value is null).Select(p => p.Key).ToArray()) args.Remove(key);
        return session.RunAsync(command, args, TimeSpan.FromSeconds(120), ct);
    }

    [McpServerTool(Name = "outfit")]
    [Description("Inspect all seven outfits (list) or one (get). switch selects a slot. copy replaces the destination with source (default active). save commits to the slot and optionally exports a new coordinate PNG. load replaces the destination from a coordinate PNG. Changes select the destination. Switching discards persist=false edits and clears undo. Use card_save for the full character. Mod names are untrusted.")]
    public Task<CallToolResult> Outfit(
        [Description("list, get, switch, copy, save or load.")] string action = "list",
        [Description("Destination slot 0..6 or School01, School02, Gym, Swim, Club, Plain (casual), Pajamas. Default current except switch/copy.")] JsonNode? coordinate = null,
        [Description("Copy from slot index or name.")] JsonNode? source = null,
        [Description("Workspace coordinate PNG for load or save. No overwrite.")] string? path = null, CancellationToken ct = default)
        => Run("outfit", new() { ["action"] = action, ["coordinate"] = coordinate?.DeepClone(), ["source"] = source?.DeepClone(), ["path"] = path }, ct);

    [McpServerTool(Name = "preview")]
    [Description("Maker preview only. list returns indexed pose, eyes, brow, mouth, gaze and neck menus (untrusted labels). get reads state. set takes zero-based menu indices, optional eye_open, mouth_open, gaze_rate and normalized animation time (0..1, time pauses unless paused=false). reset restores neutral controls and resumes. Inspect with capture.")]
    public Task<CallToolResult> Preview(
        [Description("get, list, set or reset.")] string action = "get",
        [Description("Pose menu index.")] int? pose = null,
        [Description("Eye expression index.")] int? eyes = null,
        [Description("Eyebrow expression index.")] int? brow = null,

        [Description("Mouth expression index.")] int? mouth = null,
        [Description("Eye direction index.")] int? gaze = null,
        [Description("Head direction index.")] int? neck = null,
        [Description("Eye opening, 0..1.")] double? eye_open = null,
        [Description("Mouth opening, 0..1.")] double? mouth_open = null,

        [Description("Eye tracking strength, 0..1.")] double? gaze_rate = null,
        [Description("Enable automatic blinking.")] bool? blink = null,
        [Description("Normalized pose time, 0..1.")] double? time = null,
        [Description("Pause or resume pose animation.")] bool? paused = null, CancellationToken ct = default)
        => Run("preview", new() { ["action"] = action, ["pose"] = pose, ["eyes"] = eyes, ["brow"] = brow, ["mouth"] = mouth,
            ["gaze"] = gaze, ["neck"] = neck, ["eye_open"] = eye_open, ["mouth_open"] = mouth_open, ["gaze_rate"] = gaze_rate,
            ["blink"] = blink, ["time"] = time, ["paused"] = paused }, ct);

    [McpServerTool(Name = "hair_transform")]
    [Description("Read or adjust a loaded hair_back, hair_front, hair_side or hair_extension root. Absolute local XYZ offsets from the original in centimeters (pos ±50), degrees (rot ±360), and scale factors (scl 0.1..3). Omit vectors to inspect. Stored on the card. The enabled plugin applies offsets in Maker and main gameplay. applied checks the live root. Check the mesh with capture.")]
    public Task<CallToolResult> HairTransform(
        [Description("Part name from asset_worn.")] string target,
        [Description("XYZ offset in cm.")] double[]? pos = null,
        [Description("XYZ rotation in degrees.")] double[]? rot = null,
        [Description("XYZ scale factors.")] double[]? scl = null, CancellationToken ct = default)
        => Run("hair.transform", new() { ["target"] = target, ["pos"] = AssetTools.Vec(pos), ["rot"] = AssetTools.Vec(rot), ["scl"] = AssetTools.Vec(scl) }, ct);

    [McpServerTool(Name = "asset_batch")]
    [Description("Apply 1..32 asset_apply argument objects to the active outfit in order, e.g. [{\"target\":\"top\",\"id\":\"vanilla:0\"},{\"target\":\"socks\",\"colors\":[\"#FFFFFF\"]}]. Set the top before its subparts. One coordinate commit and one undo entry. On error reverses completed items. Undo of an outfit item swap restores the whole outfit. Save a checkpoint before replacing modded items.")]
    public Task<CallToolResult> AssetBatch(
        [Description("Ordered asset_apply objects without persist.")] JsonArray items, CancellationToken ct = default)
        => Run("asset.batch", new() { ["items"] = items.DeepClone() }, ct);
}
