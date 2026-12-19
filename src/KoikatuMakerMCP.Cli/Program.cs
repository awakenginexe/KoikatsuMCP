using System.Text.Json;
using System.Text.Json.Nodes;
using KoikatuMakerMCP.Client;

// Developer CLI for driving the plugin without an MCP client (used for runtime tests).
//   kkmcp [--game-dir DIR] [--timeout SEC] [--save-images DIR] call <command> [json-args | @file.json]
//   kkmcp [...] info | commands | wait-ready [sec]
// Any base64 image found in a result ("b64" next to "mime") is written to --save-images and elided from the printout.

string? gameDir = null;
string? saveImages = null;
int imageCounter = 0;
double timeoutSec = 60;
var rest = new List<string>();
for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--game-dir": gameDir = args[++i]; break;
        case "--timeout": timeoutSec = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;
        case "--save-images": saveImages = args[++i]; break;
        default: rest.Add(args[i]); break;
    }
}

if (rest.Count == 0)
{
    Console.Error.WriteLine("usage: kkmcp [--game-dir DIR] [--timeout SEC] [--save-images DIR] call <command> [json|@file] | info | commands | wait-ready [sec]");
    return 2;
}

using var conn = new PluginConnection(new PluginConnectionOptions { GameDir = gameDir, Log = s => Console.Error.WriteLine("# " + s) });
var opts = new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

try
{
    switch (rest[0])
    {
        case "info": return await Run("sys.info", null);
        case "commands": return await Run("sys.commands", null);
        case "call":
        {
            if (rest.Count < 2) { Console.Error.WriteLine("call needs a command name"); return 2; }
            JsonObject? a = null;
            if (rest.Count > 2)
            {
                string raw = rest[2].StartsWith('@') ? File.ReadAllText(rest[2][1..]) : rest[2];
                a = JsonNode.Parse(raw) as JsonObject ?? throw new ArgumentException("args must be a JSON object");
            }
            return await Run(rest[1], a);
        }
        case "wait-ready":
        {
            double secs = rest.Count > 1 ? double.Parse(rest[1], System.Globalization.CultureInfo.InvariantCulture) : 180;
            var deadline = DateTime.UtcNow.AddSeconds(secs);
            while (DateTime.UtcNow < deadline)
            {
                try
                {
                    var st = await conn.CallAsync("maker.status", null, TimeSpan.FromSeconds(10));
                    Console.WriteLine(st?.ToJsonString());
                    if ((bool?)st?["ready"] == true) return 0;
                }
                catch (PluginException e) { Console.Error.WriteLine("# " + e.Code); }
                await Task.Delay(2000);
            }
            Console.Error.WriteLine("timed out waiting for maker readiness");
            return 1;
        }
        default:
            Console.Error.WriteLine("unknown verb " + rest[0]);
            return 2;
    }
}
catch (PluginException e)
{
    Console.Error.WriteLine(e.ToString());
    if (e.Payload is not null) Console.Error.WriteLine(e.Payload.ToJsonString());
    return 1;
}

async Task<int> Run(string cmd, JsonObject? a)
{
    var res = await conn.CallAsync(cmd, a, TimeSpan.FromSeconds(timeoutSec));
    if (res is not null) SaveAndElideImages(res, cmd);
    Console.WriteLine(res?.ToJsonString(opts) ?? "null");
    return 0;
}

void SaveAndElideImages(JsonNode node, string tag)
{
    if (node is JsonObject o)
    {
        if (o["b64"] is JsonValue v && v.TryGetValue<string>(out var b64) && b64.Length > 256)
        {
            string ext = ((string?)o["mime"])?.EndsWith("jpeg") == true ? "jpg" : "png";
            if (saveImages is not null)
            {
                Directory.CreateDirectory(saveImages);
                string file = Path.Combine(saveImages, $"{tag.Replace('.', '_')}_{++imageCounter:000}.{ext}");
                File.WriteAllBytes(file, Convert.FromBase64String(b64));
                o["file"] = file;
            }
            o["b64"] = $"<{b64.Length} base64 chars elided>";
        }
        foreach (var kv in o.ToList()) if (kv.Value is not null) SaveAndElideImages(kv.Value, tag);
    }
    else if (node is JsonArray arr)
        foreach (var item in arr) if (item is not null) SaveAndElideImages(item, tag);
}

