using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>Unity-free workspace rules: folder names, task ids, the README, and the import trust check.</summary>
    internal static class WorkspaceLayout
    {
        public const string Cards = "cards";
        public const string Checkpoints = "checkpoints";
        public const string Exports = "exports";
        public const string Uv = "uv";
        public const string Imports = "imports";
        public const string Overlays = "overlays";
        public const string Tasks = "tasks";
        public const string Cache = "cache";

        public static readonly string[] Folders = { Cards, Checkpoints, Exports, Uv, Imports, Overlays, Tasks, Cache };

        /// <summary>Sub-folders of one task folder.</summary>
        public const string TaskOriginals = "originals";
        public const string TaskUv = "uv";
        public const string TaskCanvas = "canvas";
        public const string TaskPaint = "paint";
        public const string TaskReference = "reference";
        public static readonly string[] TaskFolders = { TaskOriginals, TaskUv, TaskCanvas, TaskPaint, TaskReference };

        public const string ReadmeFile = "README.md";
        public const string TaskDocFile = "TASK.md";
        public const string TaskManifestFile = "task.json";

        /// <summary>Lower-case ASCII slug: letters and digits, single dashes, never empty.</summary>
        public static string Slug(string text, int maxLength)
        {
            StringBuilder sb = new StringBuilder();
            bool dash = false;
            foreach (char c in text ?? string.Empty)
            {
                char l = char.ToLowerInvariant(c);
                if ((l >= 'a' && l <= 'z') || (l >= '0' && l <= '9'))
                {
                    if (dash && sb.Length > 0)
                    {
                        if (sb.Length + 2 > maxLength) break;
                        sb.Append('-');
                    }
                    dash = false;
                    sb.Append(l);
                }
                else dash = true;
                if (sb.Length >= maxLength) break;
            }
            return sb.Length == 0 ? "task" : sb.ToString().TrimEnd('-');
        }

        /// <summary>yyyyMMdd-HHmmss-slug; a numeric suffix is added when <paramref name="exists"/> says the folder is taken.</summary>
        public static string TaskId(DateTime when, string title, Func<string, bool> exists)
        {
            string baseId = when.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Slug(title, 40);
            string id = baseId;
            for (int n = 2; exists != null && exists(id); n++) id = baseId + "-" + n.ToString(CultureInfo.InvariantCulture);
            return id;
        }

        /// <summary>A task id as given by a client: no separators, no dots, no empty string.</summary>
        public static bool IsValidTaskId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 100) return false;
            foreach (char c in id)
                if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-')) return false;
            return true;
        }

        /// <summary>True when <paramref name="fullPath"/> is inside <paramref name="root"/> (the separator is part of the prefix, so "imports2" is not "imports").</summary>
        public static bool IsUnder(string fullPath, string root)
        {
            string r = root.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            return fullPath.Length > r.Length && fullPath.StartsWith(r, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Only imports/ and tasks/ may feed an import; exports, cards and the game's UserData may not.</summary>
        public static bool ImportAllowed(string workspaceDir, string fullPath)
        {
            return IsUnder(fullPath, Path.Combine(workspaceDir, Imports)) || IsUnder(fullPath, Path.Combine(workspaceDir, Tasks));
        }

        public static string Readme()
        {
            return string.Join("\n", new[]
            {
                "# KoikatuMakerMCP workspace",
                "",
                "This folder belongs to the KoikatuMakerMCP plugin. It is the only place the AI assistant may write files.",
                "Nothing here is ever copied over the game's own files, your character cards or your mods.",
                "",
                "- cards/        disposable test cards saved by the assistant (card.save).",
                "- checkpoints/  character snapshots the assistant can go back to.",
                "- exports/      original and current textures exported for inspection. Safe to delete.",
                "- uv/           UV wireframe images (the outline of a mesh on its texture). Safe to delete.",
                "- imports/      put PNG files here when the assistant asks for artwork and no task folder exists.",
                "- overlays/     overlay images the assistant created or kept.",
                "- tasks/        one folder per painting job. Open TASK.md in the newest folder; it says exactly what to paint.",
                "- cache/        scratch data (asset thumbnails and similar). Safe to delete.",
                "",
                "## Painting a texture for the assistant",
                "1. Open tasks/<newest>/TASK.md.",
                "2. Open the canvas PNG named there in your painting program (Krita, Photoshop, GIMP, Clip Studio...).",
                "   Use the UV wireframe and the original texture as guides; do not paint them into the result.",
                "3. Keep the canvas size exactly. Transparent background. Save as PNG into the task's paint/ folder under the file name TASK.md gives.",
                "4. Tell the assistant the task is ready.",
                "",
                "This file is written once and never changed afterwards."
            }) + "\n";
        }
    }

    /// <summary>One painting target inside a task, as rendered into TASK.md and task.json.</summary>
    internal sealed class TaskTargetSpec
    {
        public string TargetId;
        public string Label;
        public string Mode;
        public string Mechanism;
        public string Notes;
        public int BaseW, BaseH;
        public int[] AllowedWidths;
        public bool FullReplacement;
        public string PaintFile;
        public string CanvasFile;
        public List<string> Originals = new List<string>();
        public List<string> UvFiles = new List<string>();
        public bool UvReadable = true;
        public List<string> Warnings = new List<string>();
    }

    internal static class TaskDocs
    {
        /// <summary>File name a human should save a target's painting under.</summary>
        public static string PaintName(string targetId, string mode)
        {
            return TargetIds.SafeName(targetId) + (mode == null || mode == TargetIds.DefaultMode(targetId) ? string.Empty : "-" + mode);
        }

        /// <summary>The newest "&lt;name&gt;.png" / "&lt;name&gt;_vN.png" among <paramref name="fileNames"/>; null when none.</summary>
        public static string LatestPaintFile(string name, IEnumerable<string> fileNames)
        {
            string best = null;
            int bestVersion = -1;
            foreach (string f in fileNames)
            {
                string file = Path.GetFileName(f);
                if (!file.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;
                string stem = file.Substring(0, file.Length - 4);
                int version;
                if (string.Equals(stem, name, StringComparison.OrdinalIgnoreCase)) version = 1;
                else if (stem.Length > name.Length + 2
                    && stem.StartsWith(name + "_v", StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(stem.Substring(name.Length + 2), NumberStyles.None, CultureInfo.InvariantCulture, out version)) { }
                else continue;
                if (version > bestVersion) { bestVersion = version; best = file; }
            }
            return best;
        }

        public static Dictionary<string, object> Manifest(string id, string title, string goal, DateTime createdUtc,
            bool hiPoly, int coordinate, Dictionary<string, object> plugins, List<TaskTargetSpec> targets)
        {
            List<object> list = new List<object>();
            foreach (TaskTargetSpec t in targets)
            {
                List<object> allowed = new List<object>();
                foreach (int w in t.AllowedWidths) allowed.Add(new object[] { w, w * t.BaseH / Math.Max(1, t.BaseW) });
                list.Add(new Dictionary<string, object>
                {
                    { "id", t.TargetId }, { "label", t.Label }, { "mode", t.Mode }, { "mechanism", t.Mechanism },
                    { "baseSize", new object[] { t.BaseW, t.BaseH } }, { "allowedSizes", allowed },
                    { "fullReplacement", t.FullReplacement },
                    { "paintFile", t.PaintFile }, { "canvas", t.CanvasFile },
                    { "originals", t.Originals }, { "uv", t.UvFiles }, { "uvReadable", t.UvReadable },
                    { "notes", t.Notes }, { "warnings", t.Warnings }
                });
            }
            return new Dictionary<string, object>
            {
                { "schema", 1 }, { "id", id }, { "title", title }, { "goal", goal },
                { "createdUtc", createdUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) },
                { "status", "awaiting_human" },
                { "character", new Dictionary<string, object> { { "hiPoly", hiPoly }, { "coordinate", coordinate } } },
                { "plugins", plugins }, { "targets", list }, { "instructions", WorkspaceLayout.TaskDocFile }
            };
        }

        public static string TaskMd(string id, string title, string goal, List<TaskTargetSpec> targets)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("# Paint task: ").Append(title).Append("\n\n");
            sb.Append("Task id: ").Append(id).Append("\n\n");
            sb.Append("## Goal\n\n").Append(string.IsNullOrEmpty(goal) ? "(no description given)" : goal).Append("\n\n");
            sb.Append("## What to do\n\n");
            sb.Append("Paint ").Append(targets.Count == 1 ? "one image" : targets.Count + " images")
              .Append(" for a Koikatsu character. For each target below: open its canvas, paint, and save a PNG into the paint/ folder under the exact file name given. ")
              .Append("The assistant imports the PNG into the live character, shows you the result, and may ask for changes.\n\n");

            int n = 0;
            foreach (TaskTargetSpec t in targets)
            {
                n++;
                sb.Append("### ").Append(n).Append(". ").Append(t.Label).Append(" (").Append(t.TargetId).Append(")\n\n");
                if (!string.IsNullOrEmpty(t.Notes)) sb.Append("What to paint: ").Append(t.Notes).Append("\n\n");
                sb.Append("- Canvas: ").Append(t.CanvasFile).Append(" (").Append(t.BaseW).Append(" x ").Append(t.BaseH).Append(" px). Do not resize or crop.\n");
                if (t.AllowedWidths.Length > 1)
                    sb.Append("- A ").Append(t.AllowedWidths[t.AllowedWidths.Length - 1]).Append(" x ")
                      .Append(t.AllowedWidths[t.AllowedWidths.Length - 1] * t.BaseH / Math.Max(1, t.BaseW))
                      .Append(" px canvas (same picture, double size) is accepted too, if you need finer detail.\n");
                sb.Append("- Save as: ").Append(t.PaintFile).Append(". For a second attempt use ").Append(VersionName(t.PaintFile, 2)).Append(", then ").Append(VersionName(t.PaintFile, 3)).Append("; the highest number wins. Never overwrite an older file.\n");
                if (t.FullReplacement)
                    sb.Append("- This image REPLACES the original texture completely. Start from the original (canvas file above), keep everything you do not want to change, and keep its transparency meaning (for hair and accessories transparent areas are invisible).\n");
                else if (t.Mode == "under")
                    sb.Append("- Transparent layer that lies UNDER the existing makeup, blush and paint layers of the character. Leave everything you do not want to change transparent.\n");
                else
                    sb.Append("- Transparent layer drawn OVER the existing texture. Leave everything you do not want to change fully transparent.\n");
                if (t.Originals.Count > 0) sb.Append("- Guides (look at them, never paint them into your result): ").Append(string.Join(", ", t.Originals.ToArray())).Append("\n");
                if (t.UvFiles.Count > 0) sb.Append("- UV wireframe (outline of the 3D mesh on the canvas; paint inside the outlined islands): ").Append(string.Join(", ", t.UvFiles.ToArray())).Append("\n");
                else if (!t.UvReadable) sb.Append("- No UV wireframe could be made for this part (the game keeps its mesh unreadable). Use the original texture as the guide.\n");
                foreach (string w in t.Warnings) sb.Append("- Note: ").Append(w).Append("\n");
                sb.Append("\n");
            }

            sb.Append("## Rules for every image\n\n");
            sb.Append("- PNG, RGBA, 8 bit per channel. No layers, no embedded color profile needed. The picture must be exactly the canvas size (or the double size where allowed).\n");
            sb.Append("- Transparent background where nothing should be drawn. Straight (not premultiplied) alpha.\n");
            sb.Append("- Keep the color painted slightly beyond soft edges so no dark outline appears when the picture is shrunk.\n");
            sb.Append("- Mirrored body parts have separate islands on the UV map. Paint both sides if the design is symmetric.\n");
            sb.Append("- Leave the first 8 pixels at the edge of each UV island free of important detail; seams hide there.\n");
            sb.Append("- Do not put the UV wireframe, the original texture or a signature into the result.\n\n");
            sb.Append("## When you are done\n\n");
            sb.Append("Tell the assistant: \"").Append(id).Append(" is ready\". Nothing in the game or in your character cards has been changed by this task.\n");
            return sb.ToString();
        }

        private static string VersionName(string paintFile, int version)
        {
            string dir = Path.GetDirectoryName(paintFile) ?? string.Empty;
            string stem = Path.GetFileNameWithoutExtension(paintFile);
            string file = stem + "_v" + version.ToString(CultureInfo.InvariantCulture) + ".png";
            return dir.Length == 0 ? file : dir.Replace('\\', '/') + "/" + file;
        }
    }
}
