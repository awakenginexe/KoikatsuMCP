using System;
using System.Collections.Generic;
using System.Globalization;
using KoikatuMakerMCP.Core;

namespace KoikatuMakerMCP.Maker.Bones
{
    internal struct V3
    {
        public double X, Y, Z;

        public V3(double x, double y, double z) { X = x; Y = y; Z = z; }

        public static V3 Uniform(double v) { return new V3(v, v, v); }

        public double[] ToArray() { return new[] { X, Y, Z }; }

        public List<object> ToJson() { return new List<object> { Round(X), Round(Y), Round(Z) }; }

        public static double Round(double v) { return Math.Round(v, 4); }

        public bool Is(double v) { return X == v && Y == v && Z == v; }
    }

    /// <summary>The four ABMX channels of one bone for one outfit. Defaults mean "no effect".</summary>
    internal sealed class BoneValues
    {
        public V3 Scale = V3.Uniform(1);
        public double Length = 1;
        public V3 Position;
        public V3 Rotation;

        public BoneValues Clone()
        {
            return new BoneValues { Scale = Scale, Length = Length, Position = Position, Rotation = Rotation };
        }

        public bool IsDefault { get { return Scale.Is(1) && Length == 1 && Position.Is(0) && Rotation.Is(0); } }

        /// <summary>Only channels that differ from the default, so unmodified bones cost no tokens.</summary>
        public Dictionary<string, object> ToJson()
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            if (!Scale.Is(1)) d["scale"] = Scale.ToJson();
            if (Length != 1) d["length"] = V3.Round(Length);
            if (!Position.Is(0)) d["position"] = Position.ToJson();
            if (!Rotation.Is(0)) d["rotation"] = Rotation.ToJson();
            return d;
        }
    }

    /// <summary>One requested change for one concrete bone name. Null channel = leave as is.</summary>
    internal sealed class BoneEdit
    {
        public string Name;
        public BoneEntry Entry;
        public V3? Scale;
        public double? Length;
        public V3? Position;
        public V3? Rotation;
    }

    /// <summary>Which outfit slots a command touches.</summary>
    internal struct CoordSel
    {
        public enum Kind { All, Current, Index }

        public Kind Mode;
        public int Index;

        /// <summary>Outfit order of ChaFileDefine.CoordinateType (the card's coordinate array).</summary>
        public static readonly string[] OutfitNames = { "School01", "School02", "Gym", "Swim", "Club", "Plain", "Pajamas" };

        public static int Single(object value, int count, int active)
        {
            CoordSel selection = Parse(value, count);
            if (selection.Mode == Kind.All)
                throw new CommandException(ErrorCodes.BadArgs, "Choose one outfit: 0..6, current, or an outfit name.");
            return selection.Mode == Kind.Current ? active : selection.Index;
        }

        /// <summary>null / "all" = every outfit (default), "current", an outfit index or name.</summary>
        public static CoordSel Parse(object value, int coordinateCount)
        {
            if (value == null) return new CoordSel { Mode = Kind.All };
            string s = value as string;
            if (s != null)
            {
                string t = s.Trim();
                if (t.Equals("casual", StringComparison.OrdinalIgnoreCase)) t = "Plain";
                if (t.Equals("swimsuit", StringComparison.OrdinalIgnoreCase)) t = "Swim";
                if (t.Equals("all", StringComparison.OrdinalIgnoreCase) || t.Length == 0) return new CoordSel { Mode = Kind.All };
                if (t.Equals("current", StringComparison.OrdinalIgnoreCase)) return new CoordSel { Mode = Kind.Current };
                int named = Array.FindIndex(OutfitNames, delegate(string n) { return n.Equals(t, StringComparison.OrdinalIgnoreCase); });
                if (named >= 0) return Check(named, coordinateCount);
                int parsed;
                if (int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed)) return Check(parsed, coordinateCount);
            }
            else if (value is long || value is int || value is double)
            {
                return Check(CommandContext.ToInt("coordinate", value), coordinateCount);
            }
            throw new CommandException(ErrorCodes.BadArgs,
                "coordinate must be \"all\", \"current\", an outfit index 0.." + (coordinateCount - 1) + " or an outfit name (" + string.Join(", ", OutfitNames) + ").");
        }

        private static CoordSel Check(int index, int coordinateCount)
        {
            if (index < 0 || index >= coordinateCount)
                throw new CommandException(ErrorCodes.BadArgs, "Outfit index " + index + " is outside 0.." + (coordinateCount - 1) + ".");
            return new CoordSel { Mode = Kind.Index, Index = index };
        }

        public override string ToString()
        {
            return Mode == Kind.All ? "all" : Mode == Kind.Current ? "current" : Index.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Slots of a modifier's data array that an edit writes. A single-slot (all-outfits) modifier addressed to one
        /// outfit must first become outfit-specific (<paramref name="makeSpecific"/>), which clones the shared values into every slot.
        /// </summary>
        public int[] PlanSlots(int arrayLength, int currentOutfit, int coordinateCount, out bool makeSpecific)
        {
            makeSpecific = false;
            if (Mode == Kind.All)
            {
                int[] all = new int[arrayLength];
                for (int i = 0; i < all.Length; i++) all[i] = i;
                return all;
            }
            int target = Mode == Kind.Current ? currentOutfit : Index;
            if (target < 0 || target >= coordinateCount) throw new CommandException(ErrorCodes.BadArgs, "Outfit " + target + " does not exist.");
            if (arrayLength <= 1) { makeSpecific = true; return new[] { target }; }
            if (target >= arrayLength) throw new CommandException(ErrorCodes.Conflict, "The bone's data has only " + arrayLength + " outfit slots; outfit " + target + " is not covered.");
            return new[] { target };
        }
    }

    /// <summary>Composition and validation of bone edits. No Unity types, so it is unit-tested directly.</summary>
    internal static class BoneRules
    {
        public const double PositionLimit = 0.3;
        public const double RotationLimit = 180;
        public const double LengthMin = 0.1;
        public const double FaceAdvisedMin = 0.7, FaceAdvisedMax = 1.4, BodyAdvisedMin = 0.6, BodyAdvisedMax = 1.8;

        /// <summary>Absolute: given channels replace the current ones. Relative: scale and length multiply, position and rotation add.</summary>
        public static BoneValues Compose(BoneValues current, BoneEdit e, bool relative)
        {
            BoneValues r = current.Clone();
            if (e.Scale.HasValue)
            {
                V3 s = e.Scale.Value;
                r.Scale = relative ? new V3(current.Scale.X * s.X, current.Scale.Y * s.Y, current.Scale.Z * s.Z) : s;
            }
            if (e.Length.HasValue) r.Length = relative ? current.Length * e.Length.Value : e.Length.Value;
            if (e.Position.HasValue)
            {
                V3 p = e.Position.Value;
                r.Position = relative ? new V3(current.Position.X + p.X, current.Position.Y + p.Y, current.Position.Z + p.Z) : p;
            }
            if (e.Rotation.HasValue)
            {
                V3 q = e.Rotation.Value;
                r.Rotation = relative ? new V3(current.Rotation.X + q.X, current.Rotation.Y + q.Y, current.Rotation.Z + q.Z) : q;
            }
            return r;
        }

        /// <summary>Hard errors for a resulting value set. <paramref name="entry"/> null = a bone outside the curated catalog.</summary>
        public static List<string> Validate(string name, BoneEntry entry, BoneValues v)
        {
            List<string> errors = new List<string>();
            double smin = entry != null ? entry.ScaleMin : BoneCatalog.DefaultScaleMin;
            double smax = entry != null ? entry.ScaleMax : BoneCatalog.ExtraScaleMax;
            double[] sc = v.Scale.ToArray();
            for (int i = 0; i < 3; i++)
                if (double.IsNaN(sc[i]) || sc[i] < smin || sc[i] > smax)
                    errors.Add(name + ": scale " + Axis(i) + "=" + V3.Round(sc[i]) + " is outside " + Fmt(smin) + ".." + Fmt(smax) + ".");

            double lmax = entry != null ? entry.LengthMax : 2;
            if (v.Length != 1)
            {
                if (lmax <= 0) errors.Add(name + ": length is not offered for this bone (ABMX exposes no length slider for it); use scale or position.");
                else if (double.IsNaN(v.Length) || v.Length < LengthMin || v.Length > lmax)
                    errors.Add(name + ": length=" + V3.Round(v.Length) + " is outside " + Fmt(LengthMin) + ".." + Fmt(lmax) + ".");
            }

            double[] p = v.Position.ToArray();
            for (int i = 0; i < 3; i++)
                if (double.IsNaN(p[i]) || Math.Abs(p[i]) > PositionLimit)
                    errors.Add(name + ": position " + Axis(i) + "=" + V3.Round(p[i]) + " is outside -" + Fmt(PositionLimit) + ".." + Fmt(PositionLimit) + " (local units, about metres).");
            double[] r = v.Rotation.ToArray();
            for (int i = 0; i < 3; i++)
                if (double.IsNaN(r[i]) || Math.Abs(r[i]) > RotationLimit)
                    errors.Add(name + ": rotation " + Axis(i) + "=" + V3.Round(r[i]) + " is outside -" + Fmt(RotationLimit) + ".." + Fmt(RotationLimit) + " degrees.");
            return errors;
        }

        /// <summary>Soft findings that are returned next to a successful edit.</summary>
        public static List<string> Warnings(string name, BoneEntry entry, BoneValues v)
        {
            List<string> w = new List<string>();
            bool face = entry != null && (entry.Group == "face" || entry.Group == "head");
            double lo = face ? FaceAdvisedMin : BodyAdvisedMin, hi = face ? FaceAdvisedMax : BodyAdvisedMax;
            bool special = entry != null && entry.Id == "cf_n_height";
            double[] sc = v.Scale.ToArray();
            for (int i = 0; i < 3; i++)
                if (!special && (sc[i] < lo || sc[i] > hi))
                {
                    w.Add(name + ": scale outside the natural-looking range " + Fmt(lo) + ".." + Fmt(hi) + "; check a capture for mesh stretching.");
                    break;
                }
            if (v.Scale.X != v.Scale.Y || v.Scale.Y != v.Scale.Z)
                w.Add(name + ": per-axis scale acts along the bone's local axes, which can differ from the character's axes (UNVERIFIED per bone); capture to confirm.");
            if (entry != null && entry.IsJoint && (!v.Position.Is(0) || !v.Rotation.Is(0)))
                w.Add(name + ": position/rotation on an animated joint pins that part of the pose to the baseline ABMX measured; prefer scale or length.");
            return w;
        }

        private static string Axis(int i) { return i == 0 ? "x" : i == 1 ? "y" : "z"; }

        private static string Fmt(double d) { return d.ToString("0.####", CultureInfo.InvariantCulture); }
    }
}
