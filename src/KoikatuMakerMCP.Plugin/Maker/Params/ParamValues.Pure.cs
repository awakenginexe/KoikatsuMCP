#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace KoikatuMakerMCP.Maker
{
    internal static class Colors
    {
        /// <summary>"#RRGGBB", "#RRGGBBAA" (the # is optional) or an array of 3-4 numbers in 0..1. Result: float[4] RGBA.</summary>
        public static bool TryParse(object raw, out float[] rgba, out string error)
        {
            rgba = null;
            error = null;
            string s = raw as string;
            if (s != null)
            {
                string h = s.Trim();
                if (h.StartsWith("#", StringComparison.Ordinal)) h = h.Substring(1);
                if (h.Length != 6 && h.Length != 8) { error = "colour text must be #RRGGBB or #RRGGBBAA, got \"" + s + "\"."; return false; }
                float[] c = new float[4];
                c[3] = 1f;
                for (int i = 0; i < h.Length / 2; i++)
                {
                    int b;
                    if (!int.TryParse(h.Substring(i * 2, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out b))
                    {
                        error = "colour text must be hexadecimal, got \"" + s + "\".";
                        return false;
                    }
                    c[i] = b / 255f;
                }
                rgba = c;
                return true;
            }
            List<object> l = raw as List<object>;
            if (l != null)
            {
                if (l.Count != 3 && l.Count != 4) { error = "a colour array needs 3 or 4 numbers (r,g,b[,a]) in 0..1."; return false; }
                float[] c = new float[4];
                c[3] = 1f;
                for (int i = 0; i < l.Count; i++)
                {
                    double v;
                    if (l[i] is long) v = (long)l[i];
                    else if (l[i] is double) v = (double)l[i];
                    else { error = "colour array entries must be numbers."; return false; }
                    if (double.IsNaN(v) || v < 0 || v > 1)
                    {
                        error = "colour array entries are floats in 0..1 (got " + v.ToString(CultureInfo.InvariantCulture) + "); use \"#RRGGBB\" for 0-255 values.";
                        return false;
                    }
                    c[i] = (float)v;
                }
                rgba = c;
                return true;
            }
            error = "a colour is \"#RRGGBB\", \"#RRGGBBAA\" or [r,g,b,a] with 0..1 floats.";
            return false;
        }

        public static string Format(float[] c)
        {
            StringBuilder sb = new StringBuilder("#");
            for (int i = 0; i < 4; i++) sb.Append(To8(c[i]).ToString("X2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        public static int To8(float v)
        {
            int b = (int)Math.Round(v * 255.0, MidpointRounding.AwayFromZero);
            return b < 0 ? 0 : (b > 255 ? 255 : b);
        }
    }

    internal sealed class PlanItem
    {
        public ParamDef Def;
        /// <summary>Canonical value: double, long, bool or float[4].</summary>
        public object Value;
    }

    internal static class ParamValues
    {
        public const double Eps = 1e-4;

        /// <summary>The range a float row accepts: the unlocked range only when SliderUnlocker is present AND the row is unlockable.</summary>
        public static void Range(ParamDef d, bool unlocked, out double lo, out double hi)
        {
            if (unlocked && d.Unlockable) { lo = d.ExtMin; hi = d.ExtMax; }
            else { lo = d.Min; hi = d.Max; }
        }

        public static string RangeText(ParamDef d, bool unlocked)
        {
            switch (d.Type)
            {
                case ParamType.Float:
                case ParamType.Int:
                    double lo, hi;
                    Range(d, unlocked, out lo, out hi);
                    return N(lo) + ".." + N(hi);
                case ParamType.Bool: return "true|false";
                case ParamType.Color: return "#RRGGBB[AA]";
                case ParamType.Enum:
                    List<string> o = new List<string>();
                    foreach (EnumOption e in d.Enum) o.Add(e.Value.ToString(CultureInfo.InvariantCulture) + "=" + e.Name);
                    return string.Join(", ", o.ToArray());
                default:
                    return "list id of category " + d.Category;
            }
        }

        /// <summary>Validates one requested value and returns its canonical form. Throws ParamException naming the key and the valid values.</summary>
        public static object Coerce(ParamDef d, object raw, bool unlocked, Func<ParamDef, object, long> resolveAsset)
        {
            if (raw == null) throw new ParamException(d.Key + ": value must not be null.");
            switch (d.Type)
            {
                case ParamType.Float:
                    {
                        double v = Number(d, raw);
                        double lo, hi;
                        Range(d, unlocked, out lo, out hi);
                        if (v < lo - 1e-9 || v > hi + 1e-9)
                            throw new ParamException(d.Key + ": " + N(v) + " is outside " + N(lo) + ".." + N(hi) + ".",
                                d.Unlockable && !unlocked ? "SliderUnlocker is not installed, so only " + N(d.Min) + ".." + N(d.Max) + " is valid." : null);
                        return Math.Max(lo, Math.Min(hi, v));
                    }
                case ParamType.Int:
                    {
                        double v = Number(d, raw);
                        if (Math.Floor(v) != v) throw new ParamException(d.Key + ": " + N(v) + " is not an integer.");
                        if (v < d.Min || v > d.Max) throw new ParamException(d.Key + ": " + N(v) + " is outside " + N(d.Min) + ".." + N(d.Max) + ".");
                        return (long)v;
                    }
                case ParamType.Bool:
                    if (raw is bool) return raw;
                    throw new ParamException(d.Key + ": expected true or false.");
                case ParamType.Enum:
                    return EnumValue(d, raw);
                case ParamType.Color:
                    {
                        float[] c;
                        string err;
                        if (!Colors.TryParse(raw, out c, out err)) throw new ParamException(d.Key + ": " + err);
                        return c;
                    }
                default:
                    return resolveAsset(d, raw);
            }
        }

        private static double Number(ParamDef d, object raw)
        {
            double v;
            if (raw is long) v = (long)raw;
            else if (raw is double) v = (double)raw;
            else throw new ParamException(d.Key + ": expected a number (" + RangeText(d, true) + "), got " + raw.GetType().Name.ToLowerInvariant() + ".");
            if (double.IsNaN(v) || double.IsInfinity(v)) throw new ParamException(d.Key + ": the number is not finite.");
            return v;
        }

        private static long EnumValue(ParamDef d, object raw)
        {
            string s = raw as string;
            if (s != null)
            {
                foreach (EnumOption e in d.Enum)
                    if (string.Equals(e.Name, s.Trim(), StringComparison.OrdinalIgnoreCase)) return e.Value;
            }
            else if (raw is long || (raw is double && Math.Floor((double)raw) == (double)raw))
            {
                long v = raw is long ? (long)raw : (long)(double)raw;
                if (d.FindOption(v) != null) return v;
            }
            throw new ParamException(d.Key + ": " + Convert.ToString(raw, CultureInfo.InvariantCulture) + " is not one of: " + RangeText(d, true) + ".");
        }

        /// <summary>JSON-ready form: floats rounded to 4 places, colours as #RRGGBBAA, enums/ids as integers.</summary>
        public static object ToJson(ParamDef d, object canonical)
        {
            if (canonical is double) return Math.Round((double)canonical, 4);
            if (canonical is float[]) return Colors.Format((float[])canonical);
            return canonical;
        }

        public static bool Same(ParamDef d, object a, object b)
        {
            if (a is double && b is double) return Math.Abs((double)a - (double)b) <= Eps;
            float[] ca = a as float[], cb = b as float[];
            if (ca != null && cb != null)
            {
                for (int i = 0; i < 4; i++) if (Colors.To8(ca[i]) != Colors.To8(cb[i])) return false;
                return true;
            }
            return object.Equals(a, b);
        }

        public static string N(double v)
        {
            return Math.Round(v, 4).ToString("0.####", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Validates the whole request before anything is touched. All problems are collected into one exception so a
        /// model can fix a batch in one round trip. The result is ordered by apply order (head, presets, the rest).
        /// </summary>
        public static List<PlanItem> BuildPlan(ParamRegistry reg, IDictionary<string, object> values, bool unlocked, Func<ParamDef, object, long> resolveAsset)
        {
            List<PlanItem> items = new List<PlanItem>();
            List<string> errors = new List<string>();
            string hint = null;
            foreach (KeyValuePair<string, object> kv in values)
            {
                try
                {
                    ParamDef d = reg.Get(kv.Key);
                    items.Add(new PlanItem { Def = d, Value = Coerce(d, kv.Value, unlocked, resolveAsset) });
                }
                catch (ParamException e)
                {
                    errors.Add(e.Message);
                    if (hint == null) hint = e.Hint;
                }
            }
            if (errors.Count > 0)
            {
                int shown = Math.Min(errors.Count, 12);
                string msg = (errors.Count == 1 ? "" : errors.Count + " invalid values, nothing was changed: ") + string.Join(" ", errors.GetRange(0, shown).ToArray())
                             + (errors.Count > shown ? " ... (" + (errors.Count - shown) + " more)" : "");
                throw new ParamException(msg, hint);
            }
            SortByApplyOrder(items);
            return items;
        }

        /// <summary>
        /// Rows whose old value must be kept for undo/rollback: the requested rows plus, for a placement preset id, the four
        /// layout numbers of that slot (the preset write overwrites them).
        /// </summary>
        public static List<ParamDef> RestoreSet(ParamRegistry reg, IList<ParamDef> requested)
        {
            List<ParamDef> res = new List<ParamDef>(requested);
            foreach (ParamDef d in requested)
                foreach (ApplyOp op in d.Ops)
                {
                    if (op.Kind != ApplyKind.LayoutPreset) continue;
                    string prefix = "B.paintLayout[" + op.Slot + "].";
                    foreach (ParamDef other in reg.Params)
                        if (other.Target.StartsWith(prefix, StringComparison.Ordinal) && !res.Contains(other)) res.Add(other);
                }
            return res;
        }

        /// <summary>Plan that writes <paramref name="values"/> (already canonical, e.g. a snapshot) in apply order.</summary>
        public static List<PlanItem> PlanFromSnapshot(IList<ParamDef> defs, IDictionary<string, object> values)
        {
            List<PlanItem> items = new List<PlanItem>();
            foreach (ParamDef d in defs) items.Add(new PlanItem { Def = d, Value = values[d.Key] });
            SortByApplyOrder(items);
            return items;
        }

        private static void SortByApplyOrder(List<PlanItem> items)
        {
            items.Sort(delegate (PlanItem a, PlanItem b) { return a.Def.Order != b.Def.Order ? a.Def.Order.CompareTo(b.Def.Order) : a.Def.Index.CompareTo(b.Def.Index); });
        }
    }
}
