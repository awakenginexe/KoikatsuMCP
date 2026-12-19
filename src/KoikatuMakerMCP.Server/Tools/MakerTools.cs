using System.ComponentModel;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace KoikatuMakerMCP.Server.Tools;

/// <summary>Chara Maker lifecycle, character cards, camera and screenshots (the visual feedback loop).</summary>
[McpServerToolType]
public sealed class MakerTools(PluginSession session)
{
    [McpServerTool(Name = "maker_open")]
    [Description("Open Chara Maker from the game's title screen with a new default character (sex \"female\" or \"male\"). " +
                 "Slow: 20-60 s with many mods. Does nothing if Maker is already open (check maker_status first). " +
                 "For an existing session use maker_status and continue in place.")]
    public Task<CallToolResult> MakerOpen(
        [Description("\"female\" (default) or \"male\".")] string sex = "female",
        CancellationToken ct = default)
        => session.RunAsync("maker.enter", new JsonObject { ["sex"] = sex }, TimeSpan.FromSeconds(240), ct);

    [McpServerTool(Name = "maker_close", Destructive = true)]
    [Description("Return to title and discard unsaved edits. Leave Maker open unless the user explicitly requested closing it.")]
    public Task<CallToolResult> MakerClose(
        [Description(DiscardHelp)] bool discard_unsaved = false, CancellationToken ct = default)
        => discard_unsaved ? session.RunAsync("maker.exit", null, TimeSpan.FromSeconds(120), ct) : RefuseDiscard();

    internal const string DiscardHelp = "Set true only with explicit permission to discard live edits or in a disposable test.";
    internal static Task<CallToolResult> RefuseDiscard() =>
        Task.FromResult(PluginSession.ErrorResult(new Client.PluginException("CONFLICT",
            "This would discard live edits. Leave Maker open and work on the current character.", DiscardHelp + " (discard_unsaved)")));

    [McpServerTool(Name = "card_load", Destructive = true)]
    [Description("Load a character card PNG into the open Maker, replacing the current character (extended data such as ABMX bones and overlays is restored too). " +
                 "path is relative to the workspace folder or an allowed absolute path; the card's sex must match the open Maker (CONFLICT otherwise). Clears undo history.")]
    public Task<CallToolResult> CardLoad(
        [Description("Card PNG path, e.g. \"cards/base.png\".")] string path,
        [Description(DiscardHelp)] bool discard_unsaved = false,
        CancellationToken ct = default)
        => discard_unsaved ? session.RunAsync("card.load", new JsonObject { ["path"] = path }, TimeSpan.FromSeconds(120), ct) : RefuseDiscard();

    [McpServerTool(Name = "card_save")]
    [Description("Save the live character as a card PNG (with face and body thumbnails) inside the workspace folder. " +
                 "Refuses to replace an existing file unless overwrite=true. Returns the file path, size and the extended-data ids stored (dependency check).")]
    public Task<CallToolResult> CardSave(
        [Description("Card PNG path under the workspace, e.g. \"cards/final.png\".")] string path,
        [Description("Replace an existing file.")] bool overwrite = false,
        CancellationToken ct = default)
    {
        var args = new JsonObject { ["path"] = path };
        if (overwrite) args["overwrite"] = true;
        return session.RunAsync("card.save", args, TimeSpan.FromSeconds(120), ct);
    }

    [McpServerTool(Name = "camera", Idempotent = true)]
    [Description("Move or read the Maker camera. No arguments: current pose (target, rotation, distance, fov). " +
                 "view: front|back|left|right|three_quarter_left|three_quarter_right, or yaw in degrees (positive = camera toward the character's right). " +
                 "focus: full|upper|head|face|eyes (fixed metric frames, so size differences between characters stay visible). pitch: degrees, positive = from above. zoom > 1 closer. " +
                 "capture with views sets its own camera per shot; use this for the Maker's on-screen view only.")]
    public Task<CallToolResult> Camera(
        [Description("Named view or omit.")] string? view = null,
        [Description("full|upper|head|face|eyes.")] string? focus = null,
        [Description("Yaw degrees; overrides view.")] double? yaw = null,
        [Description("Pitch degrees.")] double? pitch = null,
        [Description("Field of view degrees (advanced).")] double? fov = null,
        [Description("Zoom factor, 1 = default framing.")] double? zoom = null,
        CancellationToken ct = default)
    {
        var args = new JsonObject();
        if (!string.IsNullOrEmpty(view)) args["view"] = view;
        if (!string.IsNullOrEmpty(focus)) args["focus"] = focus;
        if (yaw is { } y) args["yaw"] = y;
        if (pitch is { } p) args["pitch"] = p;
        if (fov is { } f) args["fov"] = f;
        if (zoom is { } z) args["zoom"] = z;
        return session.RunAsync(args.Count == 0 ? "camera.get" : "camera.set", args.Count == 0 ? null : args, TimeSpan.FromSeconds(20), ct);
    }

    [McpServerTool(Name = "capture", ReadOnly = true)]
    [Description("Render the live character alone (no UI) and return native images. Use after every batch of edits to compare against the reference. " +
                 "views: up to 9 entries, each \"view\" or \"view:focus\" (e.g. \"front\", \"three_quarter_right:head\", \"left:face\") or an object {view|yaw, focus, pitch, fov, zoom}; default [\"front\"]. " +
                 "Framing is fixed in metres per focus, so a taller or larger character really looks bigger. layout \"grid\" packs all views into one image (cheaper for comparing). " +
                 "Default look is the game's own colour grading (background tinted); look \"neutral\" is flat and ungraded. background \"transparent\" (PNG with alpha) keeps the game look unless look is \"neutral\". " +
                 "Typical: width 512, height 683 for full body, 384x384 for faces. supersample 2 for crisp 1024+ shots.")]
    public Task<CallToolResult> Capture(
        [Description("View specs, see tool description.")] JsonArray? views = null,
        [Description("Pixels (64-2048). Default 640.")] int? width = null,
        [Description("Pixels (64-2048). Default 853.")] int? height = null,
        [Description("\"#rrggbb\" or \"transparent\" (PNG with alpha).")] string? background = null,
        [Description("\"jpg\" (default) or \"png\".")] string? format = null,
        [Description("\"separate\" (default) or \"grid\".")] string? layout = null,
        [Description("\"game\" (default) or \"neutral\".")] string? look = null,
        [Description("1 or 2 (render at 2x and downscale).")] int? supersample = null,
        CancellationToken ct = default)
    {
        var args = new JsonObject();
        if (views is { Count: > 0 }) args["views"] = views.DeepClone();
        if (width is { } w) args["width"] = w;
        if (height is { } h) args["height"] = h;
        if (!string.IsNullOrEmpty(background)) args["background"] = background;
        if (!string.IsNullOrEmpty(format)) args["format"] = format;
        if (!string.IsNullOrEmpty(layout)) args["layout"] = layout;
        if (!string.IsNullOrEmpty(look)) args["look"] = look;
        if (supersample is { } s) args["supersample"] = s;
        return session.RunAsync("capture.shot", args, TimeSpan.FromSeconds(180), ct);
    }

    [McpServerTool(Name = "shape_raw", Idempotent = true)]
    [Description("Low-level: read or set raw face/body shape slider values by index (part \"face\" 0-51, \"body\" 0-43). Prefer param_list / chara_set, which have names and descriptions. " +
                 "Without set: all values of that part. Values 0..1 (-1..2 with SliderUnlocker).")]
    public Task<CallToolResult> ShapeRaw(
        [Description("\"face\" or \"body\".")] string part,
        [Description("Optional {\"<index>\": value} to apply.")] JsonObject? set = null,
        CancellationToken ct = default)
    {
        var args = new JsonObject { ["part"] = part };
        if (set is { Count: > 0 }) args["set"] = set.DeepClone();
        return session.RunAsync("chara.shape", args, TimeSpan.FromSeconds(30), ct);
    }
}
