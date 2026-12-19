using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using KoikatuMakerMCP.Core;

namespace KoikatuMakerMCP.Maker.Bones
{
    internal sealed class CheckpointEntry
    {
        public int Id;
        public string Name;
        public string Slug;
        /// <summary>Bare file name inside the checkpoints folder (never a path).</summary>
        public string File;
        public string CreatedUtc;
        public string Note;
        public long Bytes;
        public string Sex;
        public string ShapesHash;
        public string AbmxHash;
        public int AbmxCount;

        public Dictionary<string, object> ToJson()
        {
            return new Dictionary<string, object>
            {
                { "id", Id }, { "name", Name }, { "slug", Slug }, { "file", File }, { "createdUtc", CreatedUtc }, { "note", Note },
                { "bytes", Bytes }, { "sex", Sex }, { "shapesHash", ShapesHash }, { "abmxHash", AbmxHash }, { "abmxCount", AbmxCount }
            };
        }

        public static CheckpointEntry FromJson(Dictionary<string, object> d)
        {
            return new CheckpointEntry
            {
                Id = CommandContext.ToInt("id", d["id"]),
                Name = (string)d["name"],
                Slug = (string)d["slug"],
                File = (string)d["file"],
                CreatedUtc = Opt(d, "createdUtc"),
                Note = Opt(d, "note"),
                Bytes = d.ContainsKey("bytes") && d["bytes"] is long ? (long)d["bytes"] : 0,
                Sex = Opt(d, "sex"),
                ShapesHash = Opt(d, "shapesHash"),
                AbmxHash = Opt(d, "abmxHash"),
                AbmxCount = d.ContainsKey("abmxCount") ? CommandContext.ToInt("abmxCount", d["abmxCount"]) : 0
            };
        }

        private static string Opt(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) ? v as string : null;
        }
    }

    /// <summary>
    /// The list of checkpoints this plugin created (index.json next to the card files). Only entries in this list are ever
    /// pruned, restored or deleted; stray files in the folder are ignored.
    /// </summary>
    internal sealed class CheckpointIndex
    {
        public const int DefaultLimit = 20;
        public const int MaxNameLength = 60;
        public const int MaxNoteLength = 300;
        public const int IndexVersion = 1;

        public int Limit = DefaultLimit;
        public int NextId = 1;
        public readonly List<CheckpointEntry> Entries = new List<CheckpointEntry>();

        /// <summary>Lenient reader: an unreadable index returns null so the caller can set it aside instead of crashing.</summary>
        public static CheckpointIndex TryParse(string json)
        {
            try
            {
                Dictionary<string, object> root = Json.Parse(json) as Dictionary<string, object>;
                if (root == null || !(root.ContainsKey("checkpoints") && root["checkpoints"] is List<object>)) return null;
                CheckpointIndex idx = new CheckpointIndex();
                if (root.ContainsKey("nextId")) idx.NextId = CommandContext.ToInt("nextId", root["nextId"]);
                foreach (object o in (List<object>)root["checkpoints"])
                {
                    CheckpointEntry e = CheckpointEntry.FromJson((Dictionary<string, object>)o);
                    if (!IsBareFileName(e.File)) return null;
                    idx.Entries.Add(e);
                    if (e.Id >= idx.NextId) idx.NextId = e.Id + 1;
                }
                return idx;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public string ToJson()
        {
            List<object> rows = new List<object>();
            foreach (CheckpointEntry e in Entries) rows.Add(e.ToJson());
            return Json.Serialize(new Dictionary<string, object> { { "version", IndexVersion }, { "nextId", NextId }, { "checkpoints", rows } });
        }

        /// <summary>Exactly one of name / id selects an entry. Name matching ignores case.</summary>
        public CheckpointEntry Find(string name, int? id)
        {
            if ((name == null) == (id == null))
                throw new CommandException(ErrorCodes.BadArgs, "Give exactly one of name or id.", "checkpoint list shows both.");
            foreach (CheckpointEntry e in Entries)
                if (id != null ? e.Id == id.Value : string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)) return e;
            List<string> names = new List<string>();
            foreach (CheckpointEntry e in Entries) names.Add(e.Id + ":" + e.Name);
            throw new CommandException(ErrorCodes.NotFound,
                "No checkpoint " + (id != null ? "with id " + id.Value : "named \"" + name + "\"") + ".",
                names.Count == 0 ? "There are no checkpoints yet; create one with checkpoint create." : "Existing: " + string.Join(", ", names.ToArray()));
        }

        public bool NameTaken(string name)
        {
            foreach (CheckpointEntry e in Entries) if (string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>The name to use: the cleaned client name, or "cp&lt;id&gt;" when none was given. Duplicate names are refused.</summary>
        public string ChooseName(string requested)
        {
            if (requested == null) return "cp" + NextId.ToString(CultureInfo.InvariantCulture);
            string n = CleanName(requested);
            if (NameTaken(n))
                throw new CommandException(ErrorCodes.Exists, "A checkpoint named \"" + n + "\" already exists.", "Pick another name, or delete the old one first.");
            return n;
        }

        public CheckpointEntry Add(CheckpointEntry e)
        {
            e.Id = NextId++;
            Entries.Add(e);
            return e;
        }

        /// <summary>Oldest entries beyond <see cref="Limit"/>, removed from the list (the caller deletes their files and reports them).</summary>
        public List<CheckpointEntry> Prune()
        {
            List<CheckpointEntry> removed = new List<CheckpointEntry>();
            while (Entries.Count > Limit)
            {
                removed.Add(Entries[0]);
                Entries.RemoveAt(0);
            }
            return removed;
        }

        // ----- names and files -----

        public static string CleanName(string name)
        {
            string n = (name ?? "").Trim();
            if (n.Length == 0) throw new CommandException(ErrorCodes.BadArgs, "name must not be empty.");
            if (n.Length > MaxNameLength) throw new CommandException(ErrorCodes.BadArgs, "name is longer than " + MaxNameLength + " characters.");
            foreach (char c in n)
                if (c < 32 || c == 127 || c == (char)0x2028 || c == (char)0x2029)
                    throw new CommandException(ErrorCodes.BadArgs, "name must not contain control characters.");
            return n;
        }

        public static string CleanNote(string note)
        {
            if (note == null) return null;
            string n = note.Trim();
            if (n.Length > MaxNoteLength) throw new CommandException(ErrorCodes.BadArgs, "note is longer than " + MaxNoteLength + " characters.");
            foreach (char c in n)
                if ((c < 32 && c != '\n' && c != '\t') || c == 127 || c == (char)0x2028 || c == (char)0x2029)
                    throw new CommandException(ErrorCodes.BadArgs, "note must not contain control characters.");
            return n.Length == 0 ? null : n;
        }

        /// <summary>Lower-case ASCII letters, digits and single hyphens, at most 32 chars; anything else collapses to a hyphen.</summary>
        public static string Slugify(string name)
        {
            StringBuilder sb = new StringBuilder();
            bool dash = false;
            foreach (char c in (name ?? "").ToLowerInvariant())
            {
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')) { if (dash && sb.Length > 0) sb.Append('-'); sb.Append(c); dash = false; }
                else dash = true;
                if (sb.Length >= 32) break;
            }
            return sb.Length == 0 ? "checkpoint" : sb.ToString();
        }

        /// <summary>"yyyyMMdd-HHmmss-slug.png"; a numeric suffix is added when that name is taken.</summary>
        public static string MakeFileName(DateTime utc, string slug, Func<string, bool> exists)
        {
            string stem = utc.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + slug;
            string file = stem + ".png";
            for (int i = 2; exists(file); i++) file = stem + "-" + i.ToString(CultureInfo.InvariantCulture) + ".png";
            return file;
        }

        public static bool IsBareFileName(string file)
        {
            return !string.IsNullOrEmpty(file) && file == Path.GetFileName(file) && file.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
                && file.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>The checkpoints folder and its index, accessed through the sandbox (the plugin's file trust boundary).</summary>
    internal sealed class CheckpointStore
    {
        public const string FolderName = "checkpoints";
        public const string IndexName = "index.json";

        private readonly Sandbox sandbox;

        public CheckpointStore(Sandbox sandbox) { this.sandbox = sandbox; }

        public string Folder { get { return sandbox.Sub(FolderName); } }

        private string IndexPath { get { return Path.Combine(Folder, IndexName); } }

        /// <summary>Reads the index; a missing one is empty, a corrupt one is renamed to index.json.bad and replaced by an empty one.</summary>
        public CheckpointIndex Load(out string warning)
        {
            warning = null;
            string path = sandbox.ResolveWrite(IndexPath, true, ".json");
            if (!File.Exists(path)) return new CheckpointIndex();
            CheckpointIndex idx = CheckpointIndex.TryParse(File.ReadAllText(path, Encoding.UTF8));
            if (idx != null) return idx;
            string bad = path + ".bad";
            if (File.Exists(bad)) File.Delete(bad);
            File.Move(path, bad);
            warning = "The checkpoint index was unreadable and was set aside as index.json.bad; earlier checkpoints are no longer listed (their card files are still in the folder).";
            return new CheckpointIndex();
        }

        public void Save(CheckpointIndex index)
        {
            string path = sandbox.ResolveWrite(IndexPath, true, ".json");
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, index.ToJson(), new UTF8Encoding(false));
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        /// <summary>Full path for a NEW checkpoint card; refuses to overwrite.</summary>
        public string NewCardPath(string file)
        {
            return sandbox.ResolveWrite(Path.Combine(Folder, file), false, ".png");
        }

        public bool CardExists(string file)
        {
            return File.Exists(Path.Combine(Folder, file));
        }

        /// <summary>Full path of an indexed card, re-checked against the sandbox so a hand-edited index cannot point outside it.</summary>
        public string ExistingCardPath(CheckpointEntry e)
        {
            if (!CheckpointIndex.IsBareFileName(e.File))
                throw new CommandException(ErrorCodes.ForbiddenPath, "The checkpoint index holds an invalid file name.");
            return sandbox.ResolveRead(Path.Combine(Folder, e.File), ".png");
        }

        /// <summary>Deletes the card of an indexed checkpoint if it is still there. Returns false when it was already gone.</summary>
        public bool DeleteCard(CheckpointEntry e)
        {
            string path;
            try { path = ExistingCardPath(e); }
            catch (CommandException ex)
            {
                if (ex.Code == ErrorCodes.NotFound) return false;
                throw;
            }
            File.Delete(path);
            return true;
        }
    }
}
