using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using KoikatuMakerMCP.Core;
using UnityEngine;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>workspace.info, task.create, task.status: the human-assisted painting workspace on the Desktop.</summary>
    internal static class WorkspaceCommands
    {
        private const int MaxTargets = 6;

        public static void Register(Plugin p)
        {
            var r = p.Registry;

            r.Register("workspace.info",
                "Workspace folder layout, free disk space, file counts, open painting tasks and what the human should do next.",
                "{}", false, ctx => Info(p));

            r.Register("task.create",
                "Create a painting task folder for a human painter: exports the original textures and UV wireframes of each target, blank canvases, TASK.md (instructions) and task.json. targets: target ids or {target, mode?, notes?, scale?:1|2}.",
                "{title, goal?, targets:[\"face\"|{target,mode?,notes?,scale?}]}", true, ctx => Create(p, ctx));

            r.Register("task.status",
                "Which painted files have arrived for a task (latest version per target), with PNG validity and size checks.",
                "{task?: id, default newest}", false, ctx => Status(p, ctx));
        }

        /// <summary>Creates the folder layout and, once, the README. Safe to call before every file write.</summary>
        public static void EnsureLayout(Plugin p)
        {
            foreach (string f in WorkspaceLayout.Folders) p.Sandbox.Sub(f);
            string readme = Path.Combine(p.Sandbox.WorkspaceDir, WorkspaceLayout.ReadmeFile);
            if (!File.Exists(readme)) File.WriteAllText(readme, WorkspaceLayout.Readme(), new UTF8Encoding(false));
        }

        private static int CountFiles(string dir)
        {
            return Directory.Exists(dir) ? Directory.GetFiles(dir).Length : 0;
        }

        // ---------- workspace.info ----------

        private static object Info(Plugin p)
        {
            EnsureLayout(p);
            string ws = p.Sandbox.WorkspaceDir;
            Dictionary<string, object> folders = new Dictionary<string, object>();
            foreach (string f in WorkspaceLayout.Folders)
            {
                string dir = Path.Combine(ws, f);
                folders[f] = new Dictionary<string, object>
                {
                    { "path", dir }, { f == WorkspaceLayout.Tasks ? "folders" : "files", f == WorkspaceLayout.Tasks ? Directory.GetDirectories(dir).Length : CountFiles(dir) }
                };
            }

            object free = null;
            try { free = new DriveInfo(Path.GetPathRoot(ws)).AvailableFreeSpace; } catch (Exception) { }

            List<string> ids = new List<string>(Directory.GetDirectories(Path.Combine(ws, WorkspaceLayout.Tasks)));
            ids.Sort(StringComparer.Ordinal);
            ids.Reverse();
            List<object> tasks = new List<object>();
            List<object> next = new List<object>();
            foreach (string dir in ids)
            {
                string id = Path.GetFileName(dir);
                if (!WorkspaceLayout.IsValidTaskId(id) || !File.Exists(Path.Combine(dir, WorkspaceLayout.TaskManifestFile))) continue;
                if (tasks.Count >= 10) break;
                Dictionary<string, object> s = Evaluate(p, id, false);
                tasks.Add(s);
                string state = (string)s["state"];
                if (state == "awaiting_human" || state == "partial")
                    next.Add("Human: open tasks/" + id + "/" + WorkspaceLayout.TaskDocFile + ", paint the missing pictures and save them into tasks/" + id + "/" + WorkspaceLayout.TaskPaint + "/.");
                else if (state == "ready_to_import")
                    next.Add("Assistant: task " + id + " has all pictures; import them with texture_import {target, task:\"" + id + "\"}.");
            }
            if (next.Count == 0) next.Add(tasks.Count == 0
                ? "No painting task yet. Prefer existing assets (asset_search); if the look needs custom artwork, create a task with paint_task."
                : "All tasks are imported or done. Create a new one with paint_task when more artwork is needed.");

            return new Dictionary<string, object>
            {
                { "workspace", ws }, { "readme", Path.Combine(ws, WorkspaceLayout.ReadmeFile) }, { "folders", folders },
                { "freeBytes", free }, { "tasks", tasks }, { "next", next },
                { "note", "Only this folder is written to. Originals of the game, mods and the user's cards are never overwritten." }
            };
        }

        // ---------- task.status ----------

        private static object Status(Plugin p, CommandContext ctx)
        {
            string id = ctx.Str("task", null);
            if (string.IsNullOrEmpty(id)) id = LatestTaskId(p);
            if (!WorkspaceLayout.IsValidTaskId(id)) throw new CommandException(ErrorCodes.BadArgs, "Invalid task id \"" + id + "\".", "Task ids look like 20261214-153000-body-tattoo; workspace.info lists them.");
            return Evaluate(p, id, true);
        }

        /// <summary>Newest task folder (ids start with a timestamp, so the last name sorts newest); throws NOT_FOUND when there is none.</summary>
        private static string LatestTaskId(Plugin p)
        {
            string root = p.Sandbox.ResolveRead(WorkspaceLayout.Tasks);
            string best = null;
            if (Directory.Exists(root))
                foreach (string d in Directory.GetDirectories(root))
                {
                    string n = Path.GetFileName(d);
                    if (WorkspaceLayout.IsValidTaskId(n) && (best == null || string.CompareOrdinal(n, best) > 0)) best = n;
                }
            if (best == null) throw new CommandException(ErrorCodes.NotFound, "No painting tasks exist yet.", "Create one with task.create (paint_task).");
            return best;
        }

        /// <summary>Reads task.json and checks which painted files exist. <paramref name="deep"/> also validates each file's PNG header and size rule.</summary>
        private static Dictionary<string, object> Evaluate(Plugin p, string id, bool deep)
        {
            string rel = WorkspaceLayout.Tasks + "/" + id;
            string dir = p.Sandbox.ResolveRead(rel);
            string manifestPath = Path.Combine(dir, WorkspaceLayout.TaskManifestFile);
            if (!File.Exists(manifestPath)) throw new CommandException(ErrorCodes.NotFound, "Task " + id + " has no task.json.", "workspace.info lists the tasks.");
            Dictionary<string, object> manifest = Json.Parse(File.ReadAllText(manifestPath, Encoding.UTF8)) as Dictionary<string, object>;
            List<object> targets = manifest == null ? null : manifest["targets"] as List<object>;
            if (targets == null) throw new CommandException(ErrorCodes.Failed, "task.json of " + id + " is damaged.");

            string paintDir = Path.Combine(dir, WorkspaceLayout.TaskPaint);
            List<string> names = Directory.Exists(paintDir) ? new List<string>(Directory.GetFiles(paintDir)) : new List<string>();
            List<object> rows = new List<object>();
            int arrived = 0, valid = 0;
            foreach (object o in targets)
            {
                Dictionary<string, object> t = (Dictionary<string, object>)o;
                string paintFile = (string)t["paintFile"];
                string name = Path.GetFileNameWithoutExtension(paintFile);
                string latest = TaskDocs.LatestPaintFile(name, names);
                Dictionary<string, object> row = new Dictionary<string, object>
                {
                    { "target", t["id"] }, { "mode", t["mode"] }, { "expected", paintFile }, { "arrived", latest != null }
                };
                if (latest != null)
                {
                    arrived++;
                    string full = Path.Combine(paintDir, latest);
                    row["file"] = WorkspaceLayout.TaskPaint + "/" + latest;
                    row["bytes"] = new FileInfo(full).Length;
                    bool ok = true;
                    if (deep)
                    {
                        string err = null;
                        PngInfo info = new FileInfo(full).Length > PngInfo.MaxBytes ? null : PngInfo.Parse(File.ReadAllBytes(full), out err);
                        if (info == null) { ok = false; row["problem"] = err ?? "file too large"; }
                        else
                        {
                            row["size"] = new object[] { info.Width, info.Height };
                            row["hasAlpha"] = info.HasAlpha;
                            List<object> bs = (List<object>)t["baseSize"];
                            SizeVerdict v = ImportRules.Check((Mechanism)Enum.Parse(typeof(Mechanism), (string)t["mechanism"]),
                                (int)Convert.ToInt64(bs[0]), (int)Convert.ToInt64(bs[1]), info.Width, info.Height, false);
                            if (!v.Ok) { ok = false; row["problem"] = v.Reason; }
                        }
                    }
                    row["valid"] = ok;
                    if (ok) valid++;
                }
                rows.Add(row);
            }
            string state = arrived == 0 ? "awaiting_human" : (arrived < targets.Count ? "partial" : (deep && valid < arrived ? "needs_repaint" : "ready_to_import"));
            return new Dictionary<string, object>
            {
                { "task", id }, { "title", manifest["title"] }, { "state", state },
                { "targets", rows }, { "folder", dir },
                { "instructions", rel + "/" + WorkspaceLayout.TaskDocFile }
            };
        }

        // ---------- task.create ----------

        private sealed class Request
        {
            public LiveTarget Target;
            public string Mode;
            public string Notes;
            public int Scale;
        }

        private static List<Request> ParseTargets(ChaControl cc, CommandContext ctx)
        {
            List<object> list = ctx.List("targets");
            if (list == null || list.Count == 0) throw new CommandException(ErrorCodes.BadArgs, "targets must list at least one target id (texture_targets shows them).");
            if (list.Count > MaxTargets) throw new CommandException(ErrorCodes.BadArgs, "At most " + MaxTargets + " targets per task; create several tasks.");
            List<Request> reqs = new List<Request>();
            foreach (object o in list)
            {
                string id, modeArg = null, notes = null;
                int scale = 1;
                Dictionary<string, object> d = o as Dictionary<string, object>;
                if (o is string) id = (string)o;
                else if (d != null && d.ContainsKey("target") && d["target"] is string)
                {
                    id = (string)d["target"];
                    if (d.ContainsKey("mode")) modeArg = d["mode"] as string;
                    if (d.ContainsKey("notes")) notes = d["notes"] as string;
                    if (d.ContainsKey("scale")) scale = CommandContext.ToInt("scale", d["scale"]);
                }
                else throw new CommandException(ErrorCodes.BadArgs, "Each target is an id string or {target, mode?, notes?, scale?}.");
                if (scale != 1 && scale != 2) throw new CommandException(ErrorCodes.BadArgs, "scale must be 1 or 2.");

                LiveTarget t = TextureTargets.Require(cc, id);
                string err;
                string mode = TargetIds.ResolveMode(t.Ref.Kind, modeArg, out err, t.DirectTexture);
                if (mode == null) throw new CommandException(ErrorCodes.BadArgs, t.Id + ": " + err);
                foreach (Request q in reqs)
                    if (q.Target.Id == t.Id && q.Mode == mode) throw new CommandException(ErrorCodes.BadArgs, "Target " + t.Id + " (" + mode + ") is listed twice.");
                if (t.BaseW <= 0 || t.BaseH <= 0) throw new CommandException(ErrorCodes.NotReady, "The texture size of " + t.Id + " is not known yet.", "Wait for the character to finish loading.");
                if (t.Mechanism == Mechanism.Me && scale != 1) throw new CommandException(ErrorCodes.BadArgs, t.Id + ": scale 2 is only offered for overlays.");
                reqs.Add(new Request { Target = t, Mode = mode, Notes = notes, Scale = scale });
            }
            return reqs;
        }

        private static object Create(Plugin p, CommandContext ctx)
        {
            ChaControl cc = TextureTargets.Character();
            string title = ctx.ReqStr("title").Trim();
            if (title.Length > 120) throw new CommandException(ErrorCodes.BadArgs, "title is limited to 120 characters.");
            string goal = ctx.Str("goal", string.Empty);
            if (goal != null && goal.Length > 2000) throw new CommandException(ErrorCodes.BadArgs, "goal is limited to 2000 characters.");
            List<Request> reqs = ParseTargets(cc, ctx);

            EnsureLayout(p);
            string tasksDir = Path.Combine(p.Sandbox.WorkspaceDir, WorkspaceLayout.Tasks);
            DateTime now = DateTime.Now;
            string id = WorkspaceLayout.TaskId(now, title, delegate(string s) { return Directory.Exists(Path.Combine(tasksDir, s)); });
            string rel = WorkspaceLayout.Tasks + "/" + id;
            foreach (string f in WorkspaceLayout.TaskFolders) p.Sandbox.Sub(rel + "/" + f);

            List<TaskTargetSpec> specs = new List<TaskTargetSpec>();
            List<object> previews = new List<object>();
            List<object> created = new List<object>();
            foreach (Request q in reqs)
            {
                LiveTarget t = q.Target;
                string safe = TargetIds.SafeName(t.Id);
                string paintName = TaskDocs.PaintName(t.Id, q.Mode);
                bool replace = t.Mechanism == Mechanism.Me;
                int cw = t.BaseW * q.Scale, ch = t.BaseH * q.Scale;
                TaskTargetSpec spec = new TaskTargetSpec
                {
                    TargetId = t.Id, Label = t.Label, Mode = q.Mode, Mechanism = t.Mechanism.ToString(), Notes = q.Notes,
                    BaseW = t.BaseW, BaseH = t.BaseH, FullReplacement = replace,
                    AllowedWidths = replace ? new[] { t.BaseW } : new[] { t.BaseW, t.BaseW * 2 },
                    PaintFile = WorkspaceLayout.TaskPaint + "/" + paintName + ".png"
                };

                List<TexSlot> slots = TextureTargets.Slots(t);
                TexSlot main = TextureTargets.PickSlot(slots, null);
                string orig = rel + "/" + WorkspaceLayout.TaskOriginals;
                if (main != null)
                {
                    TextureExport.Exported e = TryExport(p, t, main, "original", orig, previews, spec);
                    if (e != null) { spec.Originals.Add(e.Rel.Substring(rel.Length + 1)); if (replace) spec.CanvasFile = e.Rel.Substring(rel.Length + 1); }
                    if (main.Current != null && main.Original != main.Current)
                    {
                        TextureExport.Exported c = TryExport(p, t, main, "current", orig, previews, spec);
                        if (c != null) spec.Originals.Add(c.Rel.Substring(rel.Length + 1));
                    }
                }
                foreach (TexSlot s in slots)
                    if (s.Property == "ColorMask" && (replace || t.Mechanism == Mechanism.Kcox))
                    {
                        TextureExport.Exported e = TryExport(p, t, s, "original", orig, null, spec);
                        if (e != null) spec.Originals.Add(e.Rel.Substring(rel.Length + 1));
                        break;
                    }

                int uvH = Math.Max(64, cw * t.BaseH / t.BaseW);
                TextureExport.UvResult uv = TextureExport.ExportUv(p, t, rel + "/" + WorkspaceLayout.TaskUv, cw, uvH, 0, false, previews, 3);
                foreach (TextureExport.Exported f in uv.Files) spec.UvFiles.Add(f.Rel.Substring(rel.Length + 1));
                spec.UvReadable = uv.Files.Count > 0;
                if (uv.UnreadableRenderers > 0 && uv.Files.Count > 0) spec.Warnings.Add(uv.UnreadableRenderers + " mesh part(s) could not be drawn in the UV wireframe.");

                if (!replace)
                {
                    string canvas = rel + "/" + WorkspaceLayout.TaskCanvas + "/" + safe + "__blank__" + cw + "x" + ch + ".png";
                    TextureExport.WriteBlankCanvas(p, canvas, cw, ch);
                    spec.CanvasFile = canvas.Substring(rel.Length + 1);
                }
                else if (spec.CanvasFile == null) spec.Warnings.Add("The original texture could not be exported; ask the assistant for another export before painting.");

                if (t.Mechanism == Mechanism.Ksox && (t.Ref.Kind == TexTargetKind.Eyebrow || t.Ref.Kind == TexTargetKind.Eyeline))
                    spec.Warnings.Add("This picture replaces the whole " + (t.Ref.Kind == TexTargetKind.Eyebrow ? "eyebrow" : "eyeliner") + " texture, so paint the complete shape.");
                specs.Add(spec);
                created.Add(new Dictionary<string, object> { { "target", t.Id }, { "mode", q.Mode }, { "canvas", spec.CanvasFile }, { "paintFile", spec.PaintFile }, { "originals", spec.Originals }, { "uv", spec.UvFiles } });
            }

            Dictionary<string, object> plugins = new Dictionary<string, object>
            {
                { "ksox", OverlayMods.Version(OverlayMods.KsoxGuid) }, { "kcox", OverlayMods.Version(OverlayMods.KcoxGuid) }, { "materialEditor", OverlayMods.Version(OverlayMods.MeGuid) }
            };
            Dictionary<string, object> manifest = TaskDocs.Manifest(id, title, goal, now.ToUniversalTime(), cc.hiPoly, cc.fileStatus.coordinateType, plugins, specs);
            string dir = Path.Combine(tasksDir, id);
            File.WriteAllText(p.Sandbox.ResolveWrite(rel + "/" + WorkspaceLayout.TaskManifestFile, false), Json.Serialize(manifest), new UTF8Encoding(false));
            File.WriteAllText(p.Sandbox.ResolveWrite(rel + "/" + WorkspaceLayout.TaskDocFile, false), TaskDocs.TaskMd(id, title, goal, specs), new UTF8Encoding(false));

            Dictionary<string, object> result = new Dictionary<string, object>
            {
                { "task", id }, { "folder", dir }, { "instructions", rel + "/" + WorkspaceLayout.TaskDocFile }, { "manifest", rel + "/" + WorkspaceLayout.TaskManifestFile },
                { "targets", created },
                { "tellTheUser", "Open " + Path.Combine(dir, WorkspaceLayout.TaskDocFile) + ", paint the canvas file(s) named there, save the PNG(s) into " + Path.Combine(dir, WorkspaceLayout.TaskPaint) + " under the exact file names listed, then say \"" + id + " is ready\"." },
                { "afterwards", "paint_task status to check arrival, texture_import {target, task} to apply, capture to compare." }
            };
            if (previews.Count > 0) result["images"] = previews;
            return result;
        }

        private static TextureExport.Exported TryExport(Plugin p, LiveTarget t, TexSlot s, string kind, string folderRel, List<object> previews, TaskTargetSpec spec)
        {
            try { return TextureExport.ExportSlot(p, t, s, kind, folderRel, previews, 3); }
            catch (CommandException e)
            {
                spec.Warnings.Add("Could not export " + kind + " " + s.Id + ": " + e.Message);
                return null;
            }
        }
    }
}
