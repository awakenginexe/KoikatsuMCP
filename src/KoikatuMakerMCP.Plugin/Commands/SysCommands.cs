using System;
using System.Collections.Generic;
using System.Diagnostics;
using BepInEx;
using BepInEx.Bootstrap;
using KoikatuMakerMCP.Core;
using UnityEngine;

namespace KoikatuMakerMCP.Commands
{
    /// <summary>Plugin-level commands that work in every game mode (title, maker, studio...).</summary>
    internal static class SysCommands
    {
        // GUIDs of the mods we integrate with; reported in sys.info so the server can adapt.
        private static readonly string[][] KnownMods =
        {
            new[] { "kkapi", "marco.kkapi" },
            new[] { "extsave", "com.bepis.bepinex.extendedsave" },
            new[] { "sideloader", "com.bepis.bepinex.sideloader" },
            new[] { "abmx", "KKABMX.Core" },
            new[] { "kcox", "KCOX" },
            new[] { "ksox", "KSOX" },
            new[] { "materialeditor", "com.deathweasel.bepinex.materialeditor" },
            new[] { "moreaccessories", "com.joan6694.illusionplugins.moreaccessories" },
            new[] { "sliderunlocker", "com.bepis.bepinex.sliderunlocker" },
            new[] { "screencap", "com.bepis.bepinex.screenshotmanager" },
            new[] { "uncensorselector", "com.deathweasel.bepinex.uncensorselector" },
        };

        public static void Register(Plugin p)
        {
            var r = p.Registry;

            r.Register("sys.ping", "Liveness check. Returns frame counter and uptime.", "{}", false, ctx =>
                new Dictionary<string, object>
                {
                    { "pong", true },
                    { "frame", Time.frameCount },
                    { "uptimeMs", p.Clock.ElapsedMilliseconds },
                    { "queued", p.Dispatcher.QueueLength }
                });

            r.Register("sys.info", "Plugin/game/environment facts: versions, mode, folders, detected integrations.", "{}", false, ctx =>
            {
                var detected = new Dictionary<string, object>();
                foreach (string[] kv in KnownMods)
                {
                    PluginInfo info;
                    if (Chainloader.PluginInfos.TryGetValue(kv[1], out info))
                        detected[kv[0]] = info.Metadata.Version.ToString();
                }

                return new Dictionary<string, object>
                {
                    { "plugin", new Dictionary<string, object> { { "name", Plugin.Name }, { "version", Plugin.Version }, { "protocol", Wire.ProtocolVersion } } },
                    { "game", new Dictionary<string, object>
                        {
                            { "product", Application.productName },
                            { "unity", Application.unityVersion },
                            { "pid", Process.GetCurrentProcess().Id },
                            { "dir", p.Sandbox.GameDir }
                        } },
                    { "mode", p.Gate.ModeName },
                    { "makerReady", p.Gate.MakerReady },
                    { "active", p.Gate.MakerReady ? p.Gate.Active() : null },
                    { "frame", Time.frameCount },
                    { "uptimeMs", p.Clock.ElapsedMilliseconds },
                    { "paths", new Dictionary<string, object>
                        {
                            { "workspace", p.Sandbox.WorkspaceDir },
                            { "readRoots", new List<string>(p.Sandbox.ReadRoots) },
                            { "writeRoots", new List<string>(p.Sandbox.WriteRoots) }
                        } },
                    { "integrations", detected },
                    { "simulatedMissing", SimulatedMissing.List() },
                    { "bepinexPlugins", Chainloader.PluginInfos.Count }
                };
            });

            r.Register("sys.commands", "List every plugin command with its description and argument help.", "{}", false, ctx =>
            {
                var list = new List<object>();
                foreach (CommandInfo c in p.Registry.All())
                    list.Add(new Dictionary<string, object>
                    {
                        { "name", c.Name }, { "description", c.Description }, { "args", c.ArgsHelp }, { "requiresMaker", c.RequiresMaker }
                    });
                return new Dictionary<string, object> { { "commands", list } };
            });

            r.Register("sys.log", "Recent BepInEx log lines (plugin diagnostics without touching files).",
                "{tail?:int=100 (max 1000), contains?:string}", false, ctx =>
                {
                    int tail = Math.Max(1, Math.Min(1000, ctx.Int("tail", 100)));
                    return new Dictionary<string, object> { { "lines", p.Ring.Tail(tail, ctx.Str("contains", null)) } };
                });
        }
    }
}
