using System;
using System.Collections.Generic;
using System.IO;

namespace KoikatuMakerMCP.Core
{
    /// <summary>
    /// The file-access trust boundary of the plugin. Every path that comes from a client is resolved here:
    /// canonicalised, confined to allow-listed roots, extension-checked, reparse-point-checked.
    /// Unity-free so it is unit-testable.
    /// </summary>
    public sealed class PathPolicy
    {
        private static readonly string[] ReservedNames =
        {
            "CON", "PRN", "AUX", "NUL", "CLOCK$",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        private readonly List<string> roots = new List<string>();

        /// <param name="allowedRoots">Absolute directories. The first one is the default root for relative client paths.</param>
        public PathPolicy(IEnumerable<string> allowedRoots)
        {
            foreach (string r in allowedRoots)
            {
                if (string.IsNullOrEmpty(r)) continue;
                roots.Add(WithSep(Path.GetFullPath(r)));
            }
            if (roots.Count == 0) throw new ArgumentException("At least one allowed root is required");
        }

        public IList<string> Roots { get { return roots.AsReadOnly(); } }

        public string DefaultRoot { get { return roots[0]; } }

        /// <summary>Resolve a client-supplied path. Throws CommandException(FORBIDDEN_PATH/NOT_FOUND/ALREADY_EXISTS/BAD_ARGS).</summary>
        /// <param name="allowedExtensions">e.g. new[]{".png"}; null = any.</param>
        public string Resolve(string clientPath, string[] allowedExtensions, bool mustExist, bool forWrite, bool allowOverwrite)
        {
            if (string.IsNullOrEmpty(clientPath)) throw new CommandException(ErrorCodes.BadArgs, "Path is empty.");
            if (clientPath.IndexOf('\0') >= 0) throw Forbidden(clientPath, "contains a NUL character");
            if (clientPath.StartsWith("\\\\", StringComparison.Ordinal) || clientPath.StartsWith("//", StringComparison.Ordinal))
                throw Forbidden(clientPath, "UNC / device paths are not allowed");

            // Windows silently strips trailing dots/spaces, so "evil." would alias "evil": judge the raw segments before normalising.
            foreach (string raw in clientPath.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (raw == "." || raw == "..") continue;
                if (raw.EndsWith(" ", StringComparison.Ordinal) || raw.EndsWith(".", StringComparison.Ordinal))
                    throw Forbidden(clientPath, "segment '" + raw + "' ends with a space or dot");
            }

            string candidate = clientPath;
            if (!Path.IsPathRooted(candidate)) candidate = Path.Combine(DefaultRoot, candidate);

            string full;
            try { full = Path.GetFullPath(candidate); }
            catch (Exception e) { throw Forbidden(clientPath, "invalid path (" + e.GetType().Name + ")"); }

            // Alternate data streams: a colon is only legal in the drive designator.
            if (full.IndexOf(':', 2 > full.Length ? full.Length : 2) >= 0) throw Forbidden(clientPath, "alternate data streams are not allowed");

            string root = FindRoot(full);
            if (root == null)
                throw new CommandException(ErrorCodes.ForbiddenPath,
                    "Path is outside the allowed folders: " + clientPath,
                    "Allowed roots: " + string.Join("; ", roots.ToArray()),
                    new Dictionary<string, object> { { "allowedRoots", new List<string>(roots) } });

            foreach (string segment in full.Substring(root.Length).Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (segment.EndsWith(" ", StringComparison.Ordinal) || segment.EndsWith(".", StringComparison.Ordinal))
                    throw Forbidden(clientPath, "segment '" + segment + "' ends with a space or dot");
                string stem = segment;
                int dot = stem.IndexOf('.');
                if (dot >= 0) stem = stem.Substring(0, dot);
                foreach (string reserved in ReservedNames)
                    if (string.Equals(stem, reserved, StringComparison.OrdinalIgnoreCase))
                        throw Forbidden(clientPath, "reserved device name '" + segment + "'");
            }

            if (allowedExtensions != null && allowedExtensions.Length > 0)
            {
                string ext = Path.GetExtension(full);
                bool ok = false;
                foreach (string a in allowedExtensions)
                    if (string.Equals(a, ext, StringComparison.OrdinalIgnoreCase)) { ok = true; break; }
                if (!ok)
                    throw new CommandException(ErrorCodes.ForbiddenPath,
                        "File extension '" + ext + "' is not allowed here.",
                        "Allowed: " + string.Join(", ", allowedExtensions));
            }

            RejectReparsePoints(root, full, clientPath);

            bool exists = File.Exists(full) || Directory.Exists(full);
            if (mustExist && !exists) throw new CommandException(ErrorCodes.NotFound, "File not found: " + full);
            if (forWrite && exists && !allowOverwrite)
                throw new CommandException(ErrorCodes.Exists, "Refusing to overwrite existing file: " + full,
                    "Choose a new file name (overwriting is disabled by default).");
            return full;
        }

        private string FindRoot(string full)
        {
            string withSep = full;
            foreach (string r in roots)
            {
                if (withSep.StartsWith(r, StringComparison.OrdinalIgnoreCase) && withSep.Length > r.Length) return r;
            }
            return null;
        }

        private static void RejectReparsePoints(string root, string full, string original)
        {
            string current = root.TrimEnd('\\', '/');
            string rest = full.Substring(root.Length);
            foreach (string segment in rest.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                current = current + Path.DirectorySeparatorChar + segment;
                FileAttributes attr;
                try
                {
                    if (!File.Exists(current) && !Directory.Exists(current)) break; // nothing deeper exists yet
                    attr = File.GetAttributes(current);
                }
                catch (Exception) { throw Forbidden(original, "could not inspect path"); }
                if ((attr & FileAttributes.ReparsePoint) != 0) throw Forbidden(original, "symbolic links / junctions are not followed");
            }
        }

        private static string WithSep(string p)
        {
            return p.EndsWith("\\", StringComparison.Ordinal) || p.EndsWith("/", StringComparison.Ordinal) ? p : p + Path.DirectorySeparatorChar;
        }

        private static CommandException Forbidden(string path, string why)
        {
            return new CommandException(ErrorCodes.ForbiddenPath, "Path rejected (" + why + "): " + path);
        }
    }
}
