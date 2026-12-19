using System;
using System.Collections.Generic;
using KoikatuMakerMCP.Core;

namespace KoikatuMakerMCP.Maker.Bones
{
    /// <summary>Argument parsing for the bone commands: names, selectors and per-channel values. No game access.</summary>
    internal static class BoneArgs
    {
        public const int MaxBonesPerCall = 100;

        private static readonly string[] Channels = { "scale", "length", "position", "rotation" };

        /// <summary>
        /// One client key to concrete bone names. Curated names (and the _LR shorthand) are always accepted; any other name is accepted
        /// only when <paramref name="extraKnown"/> says the character already carries a modifier for it. Everything else fails with suggestions.
        /// </summary>
        public static ResolvedBone ResolveName(string key, ICollection<string> extraKnown)
        {
            ResolvedBone r = BoneCatalog.Find(key);
            if (r != null) return r;
            if (extraKnown != null && extraKnown.Contains(key)) return new ResolvedBone { Entry = null, Names = new[] { key } };

            HashSet<string> distinct = new HashSet<string>(BoneCatalog.AllNames(), StringComparer.Ordinal);
            if (extraKnown != null) distinct.UnionWith(extraKnown); // the character's own modifiers usually repeat curated names
            List<string> pool = new List<string>(distinct);
            List<string> near = BoneCatalog.Suggest(key, pool, 4);
            string hint = near.Count > 0
                ? "Did you mean " + string.Join(", ", near.ToArray()) + "? Use bone_list with a query to search the curated bones."
                : "Use bone_list with a query (for example \"arm\") to search the curated bones.";
            throw new CommandException(ErrorCodes.BadArgs, "Unknown bone \"" + key + "\".", hint,
                new Dictionary<string, object> { { "unknown", key }, { "suggestions", new List<string>(near) } });
        }

        /// <summary>Parse and fully validate the {bone: {channels}} map into one edit per concrete bone name (L/R pairs expanded).</summary>
        public static List<BoneEdit> ParseSet(Dictionary<string, object> bones, ICollection<string> extraKnown)
        {
            if (bones == null || bones.Count == 0)
                throw new CommandException(ErrorCodes.BadArgs, "bones must be a non-empty object {\"<bone>\": {\"scale\": 1.1}}.");
            List<BoneEdit> edits = new List<BoneEdit>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, object> kv in bones)
            {
                Dictionary<string, object> spec = kv.Value as Dictionary<string, object>;
                if (spec == null)
                    throw new CommandException(ErrorCodes.BadArgs, "bones[\"" + kv.Key + "\"] must be an object with scale, length, position and/or rotation.");
                ResolvedBone rb = ResolveName(kv.Key, extraKnown);
                BoneEdit proto = ParseChannels(kv.Key, spec);
                foreach (string n in rb.Names)
                {
                    if (!seen.Add(n))
                        throw new CommandException(ErrorCodes.BadArgs, "Bone \"" + n + "\" is given twice (for example both as _LR and as _L/_R).");
                    edits.Add(new BoneEdit { Name = n, Entry = rb.Entry, Scale = proto.Scale, Length = proto.Length, Position = proto.Position, Rotation = proto.Rotation });
                }
            }
            if (edits.Count > MaxBonesPerCall)
                throw new CommandException(ErrorCodes.BadArgs, "Too many bones in one call (" + edits.Count + "; the limit is " + MaxBonesPerCall + ").", "Split the call.");
            return edits;
        }

        private static BoneEdit ParseChannels(string bone, Dictionary<string, object> spec)
        {
            BoneEdit e = new BoneEdit();
            int given = 0;
            foreach (KeyValuePair<string, object> kv in spec)
            {
                string where = "bones[\"" + bone + "\"]." + kv.Key;
                switch (kv.Key)
                {
                    case "scale": e.Scale = ParseScale(where, kv.Value); break;
                    case "length": e.Length = Number(where, kv.Value); break;
                    case "position": e.Position = Vec(where, kv.Value); break;
                    case "rotation": e.Rotation = Vec(where, kv.Value); break;
                    default:
                        throw new CommandException(ErrorCodes.BadArgs, "Unknown channel \"" + kv.Key + "\" for bone \"" + bone + "\".",
                            "Allowed channels: " + string.Join(", ", Channels) + ".");
                }
                given++;
            }
            if (given == 0)
                throw new CommandException(ErrorCodes.BadArgs, "bones[\"" + bone + "\"] sets nothing.", "Give at least one of: " + string.Join(", ", Channels) + ".");
            return e;
        }

        private static V3 ParseScale(string where, object v)
        {
            if (v is List<object>) return Vec(where, v);
            return V3.Uniform(Number(where, v));
        }

        private static V3 Vec(string where, object v)
        {
            List<object> l = v as List<object>;
            if (l == null || l.Count != 3) throw new CommandException(ErrorCodes.BadArgs, where + " must be an array of 3 numbers [x, y, z].");
            return new V3(Number(where + "[0]", l[0]), Number(where + "[1]", l[1]), Number(where + "[2]", l[2]));
        }

        private static double Number(string where, object v)
        {
            double d;
            if (v is long) d = (long)v;
            else if (v is double) d = (double)v;
            else if (v is int) d = (int)v;
            else throw new CommandException(ErrorCodes.BadArgs, where + " must be a number.");
            if (double.IsNaN(d) || double.IsInfinity(d)) throw new CommandException(ErrorCodes.BadArgs, where + " must be a finite number.");
            return d;
        }

        /// <summary>
        /// names and/or group to a flat list of concrete bone names. Neither given returns null (= "every modified bone").
        /// Names go through <see cref="ResolveName"/>, so typos get suggestions; a group expands to every curated bone in it.
        /// </summary>
        public static List<string> ParseSelector(List<object> names, string group, ICollection<string> extraKnown)
        {
            if (names == null && string.IsNullOrEmpty(group)) return null;
            List<string> r = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            if (names != null)
            {
                if (names.Count > MaxBonesPerCall) throw new CommandException(ErrorCodes.BadArgs, "Too many names (limit " + MaxBonesPerCall + ").");
                foreach (object o in names)
                {
                    string key = o as string;
                    if (string.IsNullOrEmpty(key)) throw new CommandException(ErrorCodes.BadArgs, "names must be an array of bone names (strings).");
                    foreach (string n in ResolveName(key, extraKnown).Names) if (seen.Add(n)) r.Add(n);
                }
            }
            if (!string.IsNullOrEmpty(group))
            {
                if (!BoneCatalog.IsGroup(group))
                    throw new CommandException(ErrorCodes.BadArgs, "Unknown group \"" + group + "\".", "Groups: " + string.Join(", ", BoneCatalog.Groups) + ".");
                foreach (BoneEntry e in BoneCatalog.All)
                    if (e.Group == group) foreach (string n in e.Names()) if (seen.Add(n)) r.Add(n);
            }
            return r;
        }
    }
}
